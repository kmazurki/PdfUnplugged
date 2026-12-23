// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using System.Globalization;
using System.Text;

namespace PdfUnplugged.Core;

/// <summary>A character (Unicode code point) and its box in PDF points from the page's top-left corner. Boxes are as
/// high as the line; characters that are not drawn, such as line breaks, have an empty one.</summary>
public readonly record struct PageChar(int Code, RectangleF Box);

/// <summary>
/// The characters of a page in reading order, and what selecting text needs to know about them: which one is at a
/// point, where words and lines begin and end, what to highlight and what to copy. A "caret" is a place between
/// characters, 0 to <see cref="Count"/>; ranges run from one caret to another.
/// </summary>
public sealed class PageChars
{
    /// <summary>PDFium's mark for a hyphen at the end of a line. No line break follows it.</summary>
    public const int LineEndHyphen = 2;

    /// <summary>Characters [Start, End) without the line break, and the box around them.</summary>
    sealed record Line(int Start, int End, RectangleF Box, bool Sideways);
    /// <summary>Lines directly below one another: a paragraph or a column.</summary>
    sealed record Block(List<Line> Lines, RectangleF Box);

    readonly IReadOnlyList<PageChar> _chars;
    readonly List<Line> _lines = [];
    readonly List<Block> _blocks = [];

    public int Count => _chars.Count;

    public PageChars(IReadOnlyList<PageChar> chars)
    {
        _chars = chars;
        for (int i = 0, start = 0; i <= chars.Count; i++)
        {
            bool hyphen = i < chars.Count && chars[i].Code == LineEndHyphen;
            if (i < chars.Count && !hyphen && !IsBreak(chars[i].Code)) continue;
            AddLine(start, hyphen ? i + 1 : i);
            start = i + 1;
        }
    }

    void AddLine(int start, int end)
    {
        if (Around(start, end) is not { } box) return;
        int first = start, last = end - 1;
        while (_chars[first].Box.IsEmpty) first++;
        while (_chars[last].Box.IsEmpty) last--;
        PointF a = Centre(_chars[first].Box), b = Centre(_chars[last].Box);
        var line = new Line(start, end, box, Sideways: Math.Abs(b.Y - a.Y) > Math.Abs(b.X - a.X));
        _lines.Add(line);

        if (_blocks.Count > 0 && Continues(_blocks[^1].Lines[^1], line))
        {
            _blocks[^1].Lines.Add(line);
            _blocks[^1] = _blocks[^1] with { Box = RectangleF.Union(_blocks[^1].Box, box) };
        }
        else _blocks.Add(new Block([line], box));
    }

    static bool Continues(Line above, Line line)
        => !above.Sideways && !line.Sideways
           && Centre(line.Box).Y > Centre(above.Box).Y
           && line.Box.Top - above.Box.Bottom <= Math.Max(line.Box.Height, above.Box.Height)
           && line.Box.Left < above.Box.Right && above.Box.Left < line.Box.Right;

    static PointF Centre(RectangleF r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>The box around the characters [start, end), or null when none of them is drawn.</summary>
    RectangleF? Around(int start, int end)
    {
        RectangleF? box = null;
        for (int i = start; i < end; i++)
            if (!_chars[i].Box.IsEmpty) box = box is { } b ? RectangleF.Union(b, _chars[i].Box) : _chars[i].Box;
        return box;
    }

    static double Outside(double v, double from, double to) => Math.Max(0, Math.Max(from - v, v - to));

    static double Distance(RectangleF r, double x, double y)
    {
        double dx = Outside(x, r.Left, r.Right), dy = Outside(y, r.Top, r.Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // ------------------------------------------------------------------ from a point to the text

    /// <summary>The character at a point, or the nearest one at most <paramref name="reach"/> points away, or -1.</summary>
    public int CharAt(double x, double y, double reach)
    {
        int best = -1;
        double least = reach;
        for (int i = 0; i < _chars.Count && (best < 0 || least > 0); i++)
        {
            if (_chars[i].Box.IsEmpty) continue;
            double d = Distance(_chars[i].Box, x, y);
            if (d > least || (d == least && best >= 0)) continue;
            (best, least) = (i, d);
        }
        return best;
    }

    /// <summary>The caret nearest to a point anywhere on the page, for dragging a selection.</summary>
    public int CaretAt(double x, double y) => Nearest(x, y).Caret;

    /// <summary>The character nearest to a point anywhere on the page, or -1 on a page without text.</summary>
    public int CharNear(double x, double y) => Nearest(x, y).Char;

    (int Char, int Caret) Nearest(double x, double y)
    {
        // First the block, then the line at that height, then the letter: beside a short line the text above or
        // below may be nearer, but it is not what the reader points at.
        Line? line = null;
        double toBlock = double.MaxValue, toLine = double.MaxValue;
        foreach (var block in _blocks)
        {
            double d = Distance(block.Box, x, y);
            if (d > toBlock) continue;
            foreach (var l in block.Lines)
            {
                double dl = block.Lines.Count == 1 ? Distance(l.Box, x, y) : Outside(y, l.Box.Top, l.Box.Bottom);
                if (d == toBlock && dl >= toLine) continue;
                (line, toBlock, toLine) = (l, d, dl);
            }
        }
        if (line == null) return (-1, 0);

        double Along(RectangleF r) => line.Sideways ? Centre(r).Y : Centre(r).X;
        double p = line.Sideways ? y : x, least = double.MaxValue;
        int at = -1;
        for (int i = line.Start; i < line.End; i++)
        {
            var b = _chars[i].Box;
            if (b.IsEmpty) continue;
            double d = line.Sideways ? Outside(y, b.Top, b.Bottom) : Outside(x, b.Left, b.Right);
            if (d < least) (at, least) = (i, d);
        }
        // Which way the text runs here: Hebrew and Arabic run to the left, text on its side up or down.
        int next = at + 1, before = at - 1;
        while (next < line.End && _chars[next].Box.IsEmpty) next++;
        while (before >= line.Start && _chars[before].Box.IsEmpty) before--;
        double here = Along(_chars[at].Box);
        bool backwards = next < line.End ? Along(_chars[next].Box) < here : before >= line.Start && Along(_chars[before].Box) > here;
        return (at, (backwards ? p < here : p > here) ? at + 1 : at);
    }

    /// <summary>Where a selection starting or ending at a caret has its corner: at the foot of the first or last selected character.</summary>
    public PointF? EdgeOf(int caret, bool end)
    {
        int i = Math.Min(caret, _chars.Count) - (end ? 1 : 0);
        while (i >= 0 && i < _chars.Count && _chars[i].Box.IsEmpty) i += end ? -1 : 1;
        if (i < 0 || i >= _chars.Count) return null;
        var b = _chars[i].Box;
        return new PointF(end ? b.Right : b.Left, b.Bottom);
    }

    // ------------------------------------------------------------------ words and lines

    static bool IsBreak(int code) => code is '\r' or '\n';

    static bool IsSpace(int code) => code <= 0xFFFF && (char.IsWhiteSpace((char)code) || code == 0);

    static bool IsLetter(int code)
    {
        if (code == '_') return true;
        if (!Rune.TryCreate(code, out var rune)) return false;
        return Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    }

    /// <summary>Chinese and Japanese are written without spaces: where a word ends takes a dictionary.</summary>
    static bool IsUnspaced(int code) => code is >= 0x3040 and <= 0x30FF or >= 0x3400 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;

    bool InWord(int i)
    {
        if (i < 0 || i >= _chars.Count) return false;
        int c = _chars[i].Code;
        if (c is LineEndHyphen or '\'' or '\u2019') // only between letters: exam-⏎ple, don't
            return i > 0 && i + 1 < _chars.Count && IsLetter(_chars[i - 1].Code) && IsLetter(_chars[i + 1].Code);
        return IsLetter(c) && !IsUnspaced(c);
    }

    /// <summary>The word a character belongs to; for a space the word before it, for other signs just the sign.</summary>
    public (int Start, int End) WordAt(int index)
    {
        if (index < 0 || index >= _chars.Count) return (0, 0);
        while (index > 0 && IsSpace(_chars[index].Code) && !IsBreak(_chars[index - 1].Code)) index--;
        if (!InWord(index)) return (index, index + 1);
        int start = index, end = index + 1;
        while (InWord(start - 1)) start--;
        while (InWord(end)) end++;
        return (start, end);
    }

    /// <summary>The line a character belongs to, without its line break.</summary>
    public (int Start, int End) LineAt(int index)
    {
        var line = _lines.Find(l => index < l.End) ?? _lines.LastOrDefault();
        return line == null ? (0, 0) : (line.Start, line.End);
    }

    // ------------------------------------------------------------------ what a range looks like and says

    /// <summary>One rectangle per line for the characters [start, end).</summary>
    public IReadOnlyList<RectangleF> Rects(int start, int end)
    {
        var rects = new List<RectangleF>();
        foreach (var l in _lines)
            if (Around(Math.Max(start, l.Start), Math.Min(end, l.End)) is { } box) rects.Add(box);
        return rects;
    }

    /// <summary>The characters [start, end) as text, line by line as on the page.</summary>
    public string Text(int start, int end)
    {
        end = Math.Min(end, _chars.Count);
        var text = new StringBuilder();
        for (int i = Math.Max(0, start); i < end; i++)
        {
            int c = _chars[i].Code;
            if (c == '\n' && i > start && _chars[i - 1].Code == '\r') continue;
            if (IsBreak(c)) text.Append(Environment.NewLine);
            else if (c == LineEndHyphen) text.Append('-').Append(i + 1 < end ? Environment.NewLine : "");
            else if (c >= ' ' || c == '\t')
            {
                if (c > 0xFFFF && Rune.TryCreate(c, out var rune)) text.Append(rune.ToString());
                else text.Append((char)c);
            }
        }
        return text.ToString();
    }
}
