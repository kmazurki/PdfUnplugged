// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;

namespace PdfUnplugged.Core;

/// <summary>A place between two characters of a page.</summary>
public readonly record struct TextPlace(int Page, int Index) : IComparable<TextPlace>
{
    public int CompareTo(TextPlace other) => Page != other.Page ? Page.CompareTo(other.Page) : Index.CompareTo(other.Index);
}

public enum SelectBy { Character, Word, Line }

/// <summary>
/// Selected text, possibly over many pages, and how pointers and fingers change it. Points are PDF points on a page.
/// </summary>
/// <param name="chars">The characters of a page, or null while they are being read: report them with <see cref="PageLoaded"/>.</param>
public sealed class TextSelection(Func<int, PageChars?> chars)
{
    (TextPlace Start, TextPlace End) _anchor;   // what the selection grew from; always stays selected
    (int Page, double X, double Y)? _waiting;   // the pointer is on a page that is still being read
    SelectBy _by;
    bool _handle;

    public TextPlace Start { get; private set; }
    public TextPlace End { get; private set; }
    public bool IsEmpty => Start == End;
    /// <summary>There is a place to extend a selection from, even if nothing is selected yet.</summary>
    public bool CanExtend { get; private set; }

    public event Action? Changed;

    void Set(TextPlace start, TextPlace end)
    {
        if ((start, end) == (Start, End)) return;
        bool visible = !IsEmpty || start != end;
        (Start, End) = (start, end);
        if (visible) Changed?.Invoke();
    }

    /// <summary>Starts a new selection at a point. False, and nothing changes, when there is no text within reach.</summary>
    public bool Begin(int page, double x, double y, double reach, SelectBy by)
    {
        if (chars(page) is not { } text || text.CharAt(x, y, reach) is var at && at < 0) return false;
        int caret = text.CaretAt(x, y);
        var (start, end) = by switch
        {
            SelectBy.Word => text.WordAt(at),
            SelectBy.Line => text.LineAt(at),
            _ => (caret, caret),
        };
        _anchor = (new(page, start), new(page, end));
        (_by, _handle, _waiting, CanExtend) = (by, false, null, true);
        Set(_anchor.Start, _anchor.End);
        return true;
    }

    /// <summary>The pointer moved: selects from where the selection began to here.</summary>
    public void ExtendTo(int page, double x, double y)
    {
        if (!CanExtend) return;
        if (chars(page) is not { } text) { _waiting = (page, x, y); return; }
        _waiting = null;
        int near = text.CharNear(x, y), caret = text.CaretAt(x, y);
        var (start, end) = near < 0 ? (0, 0) : _by switch
        {
            SelectBy.Word => text.WordAt(near),
            SelectBy.Line => text.LineAt(near),
            _ => (caret, caret),
        };
        TextPlace from = new(page, start), to = new(page, end);
        if (from.CompareTo(_anchor.Start) > 0) from = _anchor.Start;
        if (to.CompareTo(_anchor.End) < 0) to = _anchor.End;
        if (_handle && from == to) return; // a handle never selects nothing
        Set(from, to);
    }

    /// <summary>Takes hold of one end; <see cref="ExtendTo"/> then moves it, also past the other end.</summary>
    public void Grab(bool start)
    {
        var fixedEnd = start ? End : Start;
        _anchor = (fixedEnd, fixedEnd);
        (_by, _handle, _waiting) = (SelectBy.Character, true, null);
    }

    /// <summary>The characters of a page can be had now.</summary>
    public void PageLoaded(int page)
    {
        if (_waiting is { } w && w.Page == page) ExtendTo(w.Page, w.X, w.Y);
        else if (!IsEmpty && page >= Start.Page && page <= End.Page) Changed?.Invoke();
    }

    public void SelectAll(int pages) => SelectPages(0, pages - 1);
    public void SelectPage(int page) => SelectPages(page, page);

    void SelectPages(int first, int last)
    {
        if (last < first) return;
        _anchor = (new(first, 0), new(first, 0));
        (_by, _handle, _waiting, CanExtend) = (SelectBy.Character, false, null, true);
        Set(_anchor.Start, new(last, int.MaxValue));
    }

    public void Clear()
    {
        (_anchor, _waiting, CanExtend) = (default, null, false);
        Set(default, default);
    }

    /// <summary>The selected characters of a page, or null when there are none or the page is still being read.</summary>
    public (int Start, int End)? On(int page)
    {
        if (IsEmpty || page < Start.Page || page > End.Page || chars(page) is not { } text) return null;
        int from = page == Start.Page ? Start.Index : 0, to = page == End.Page ? Math.Min(End.Index, text.Count) : text.Count;
        return from < to ? (from, to) : null;
    }

    /// <summary>What to highlight on a page.</summary>
    public IReadOnlyList<RectangleF> Rects(int page) => On(page) is var (from, to) ? chars(page)!.Rects(from, to) : [];

    /// <summary>The corner of the first or last selected character, where a handle goes.</summary>
    public (int Page, PointF Point)? EndPoint(bool start)
    {
        if (IsEmpty) return null;
        var at = start ? Start : End;
        if (chars(at.Page) is not { } text) return null;
        return (text.EdgeOf(at.Index, end: !start) ?? text.EdgeOf(at.Index, end: start)) is { } p ? (at.Page, p) : null;
    }
}

/// <summary>Reads the characters of pages in the background and keeps those used lately. Belongs to the UI thread.</summary>
/// <param name="onUi">Runs an action on the UI thread.</param>
public sealed class PageCharsCache(PdfDoc doc, Action<Action> onUi)
{
    const int Kept = 64; // more than are ever on screen together
    readonly Dictionary<int, (PageChars Chars, long Used)> _pages = [];
    readonly HashSet<int> _reading = [];
    long _clock;

    public event Action<int>? Loaded;

    /// <summary>The characters of a page, or null while they are being read; <see cref="Loaded"/> then follows.</summary>
    public PageChars? Get(int page)
    {
        if (page < 0 || page >= doc.PageCount) return null;
        if (_pages.TryGetValue(page, out var known))
        {
            _pages[page] = (known.Chars, ++_clock);
            return known.Chars;
        }
        if (_reading.Add(page))
            Task.Run(() =>
            {
                PageChars chars;
                try { chars = doc.Chars(page); }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { chars = new PageChars([]); } // a damaged page: nothing to select on it
                onUi(() =>
                {
                    _reading.Remove(page);
                    if (_pages.Count >= Kept) _pages.Remove(_pages.MinBy(p => p.Value.Used).Key);
                    _pages[page] = (chars, ++_clock);
                    Loaded?.Invoke(page);
                });
            });
        return null;
    }
}
