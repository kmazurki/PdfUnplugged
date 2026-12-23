// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core;
using Xunit;

namespace PdfUnplugged.Tests;

public class PageCharsTests
{
    static readonly string NL = Environment.NewLine;

    /// <summary>Lines of characters 10 wide and 12 high, each line at its own place, as PDFium reports them: CR LF between
    /// lines, but only its hyphen mark (written "~" here) when a word goes on in the next line.</summary>
    internal static PageChars Page(params (float X, float Y, string Text)[] lines)
    {
        var chars = new List<PageChar>();
        for (int n = 0; n < lines.Length; n++)
        {
            var (x, y, text) = lines[n];
            foreach (var rune in text.EnumerateRunes())
            {
                chars.Add(new PageChar(rune.Value == '~' ? PageChars.LineEndHyphen : rune.Value, new RectangleF(x, y, 10, 12)));
                x += 10;
            }
            if (n == lines.Length - 1 || text.EndsWith('~')) continue;
            chars.Add(new PageChar('\r', default));
            chars.Add(new PageChar('\n', default));
        }
        return new PageChars(chars);
    }

    static readonly PageChars Two = Page((100, 100, "one two"), (100, 115, "three")); // 7 + CR LF + 5

    [Fact]
    public void CharAt_FindsTheLetterUnderAPoint_AndNothingFarFromText()
    {
        Assert.Equal(0, Two.CharAt(105, 106, reach: 2));
        Assert.Equal(4, Two.CharAt(145, 106, reach: 2));
        Assert.Equal(9, Two.CharAt(101, 120, reach: 2));
        Assert.Equal(0, Two.CharAt(99, 106, reach: 2));      // just beside it
        Assert.Equal(-1, Two.CharAt(90, 106, reach: 2));
        Assert.Equal(-1, Two.CharAt(300, 300, reach: 20));
        Assert.Equal(-1, new PageChars([]).CharAt(0, 0, reach: 1000));
    }

    [Theory]
    [InlineData(101, 106, 0)]    // left half of the first letter
    [InlineData(109, 106, 1)]    // right half
    [InlineData(20, 106, 0)]     // left of the line
    [InlineData(400, 106, 7)]    // right of the line: its end, not the start of the next
    [InlineData(400, 121, 14)]
    [InlineData(400, 900, 14)]   // below everything
    [InlineData(101, 10, 0)]     // above everything
    public void CaretAt_IsTheNearestGapBetweenLetters(double x, double y, int caret) => Assert.Equal(caret, Two.CaretAt(x, y));

    [Fact]
    public void CaretAt_RightOfAShortLastLine_StaysOnThatLine()
    {
        var p = Page((100, 100, "a much longer line of text"), (100, 115, "end"));
        Assert.Equal(p.Count, p.CaretAt(300, 116)); // the long line above is nearer, but this is the height of "end"
    }

    [Fact]
    public void CaretAt_KeepsToTheColumnUnderThePointer()
    {
        var p = Page((100, 100, "left one"), (100, 115, "left two"), (300, 107, "right one"), (300, 122, "right two"));
        int right = 8 + 2 + 8 + 2;
        Assert.InRange(p.CaretAt(320, 120.5), right, p.Count);   // between two lines of the right column
        Assert.InRange(p.CaretAt(130, 113.5), 0, right - 2);     // between two lines of the left one
    }

    [Fact]
    public void CaretAt_RightToLeftText_CountsFromTheRight()
    {
        var p = new PageChars(Enumerable.Range(0, 4).Select(i => new PageChar(0x05D0 + i, new RectangleF(130 - 10 * i, 100, 10, 12))).ToList());
        Assert.Equal(0, p.CaretAt(139, 105));
        Assert.Equal(1, p.CaretAt(131, 105));
        Assert.Equal(4, p.CaretAt(90, 105));
    }

    [Fact]
    public void CaretAt_TextRunningUpwards_CountsFromTheBottom()
    {
        var p = new PageChars("side".Select((c, i) => new PageChar(c, new RectangleF(20, 400 - 10 * i, 12, 10))).ToList());
        Assert.Equal(0, p.CaretAt(26, 409));
        Assert.Equal(2, p.CaretAt(26, 389.9));
        Assert.Equal(4, p.CaretAt(26, 300));
    }

    [Fact]
    public void WordAt_TakesTheWholeWord()
    {
        Assert.Equal((0, 3), Two.WordAt(1));
        Assert.Equal((4, 7), Two.WordAt(6));
        Assert.Equal((0, 3), Two.WordAt(3));   // a space: the word before it
        Assert.Equal((9, 14), Two.WordAt(9));
    }

    [Theory]
    [InlineData("don't stop", 1, 0, 5)]
    [InlineData("(quoted)", 3, 1, 7)]
    [InlineData("(quoted)", 0, 0, 1)]
    [InlineData("zażółć gęślą", 2, 0, 6)]
    [InlineData("snake_case2 x", 4, 0, 11)]
    [InlineData("漢字かな", 1, 1, 2)]           // no spaces between words: one character
    public void WordAt_KnowsWhatBelongsToAWord(string text, int at, int start, int end) => Assert.Equal((start, end), Page((0, 0, text)).WordAt(at));

    [Fact]
    public void WordAt_FollowsAWordOverALineEnd()
    {
        var p = Page((100, 100, "an exam~"), (100, 115, "ple two"));
        Assert.Equal((3, 11), p.WordAt(4));
        Assert.Equal((3, 11), p.WordAt(9));
        Assert.Equal((3, 11), p.WordAt(7)); // the hyphen itself
    }

    [Fact]
    public void LineAt_IsTheLineWithoutItsBreak()
    {
        Assert.Equal((0, 7), Two.LineAt(2));
        Assert.Equal((9, 14), Two.LineAt(13));
        var p = Page((100, 100, "an exam~"), (100, 115, "ple two"));
        Assert.Equal((0, 8), p.LineAt(2));
        Assert.Equal((8, 15), p.LineAt(8));
    }

    [Fact]
    public void Rects_AreOnePerLine()
    {
        Assert.Equal([new RectangleF(140, 100, 30, 12), new RectangleF(100, 115, 20, 12)], Two.Rects(4, 11));
        Assert.Empty(Two.Rects(3, 3));
        Assert.Empty(Two.Rects(7, 9)); // only the line break
    }

    [Fact]
    public void Text_KeepsLinesAndShowsLineEndHyphens()
    {
        Assert.Equal("one two" + NL + "three", Two.Text(0, Two.Count));
        Assert.Equal("two" + NL + "th", Two.Text(4, 11));
        Assert.Equal("", Two.Text(5, 5));
        var p = Page((100, 100, "an exam~"), (100, 115, "ple"));
        Assert.Equal("exam-" + NL + "ple", p.Text(3, p.Count));
        Assert.Equal("exam-", p.Text(3, 8));
    }

    [Fact]
    public void Text_DropsControlCharacters_AndKeepsCharactersBeyond16Bits()
    {
        var p = new PageChars(new[] { 'a', 0, 7, '\t', 0x1F600, 'b' }.Select(c => new PageChar(c, new RectangleF(0, 0, 1, 1))).ToList());
        Assert.Equal("a\t😀b", p.Text(0, p.Count));
    }

    [Fact]
    public void EdgeOf_IsWhereASelectionStartsAndEnds()
    {
        Assert.Equal(new PointF(140, 112), Two.EdgeOf(4, end: false));
        Assert.Equal(new PointF(170, 112), Two.EdgeOf(7, end: true));
        Assert.Equal(new PointF(100, 127), Two.EdgeOf(7, end: false));  // starts in the line break: at the next letter
        Assert.Equal(new PointF(170, 112), Two.EdgeOf(9, end: true));   // ends after the line break: at the letter before
        Assert.Null(new PageChars([]).EdgeOf(0, end: true));
    }
}
