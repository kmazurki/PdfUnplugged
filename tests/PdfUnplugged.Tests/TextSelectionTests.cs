// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core;
using Xunit;

namespace PdfUnplugged.Tests;

public class TextSelectionTests
{
    // Every page: "one two" at the top, "three" below. Characters are 10 x 12.
    static readonly PageChars Chars = PageCharsTests.Page((100, 100, "one two"), (100, 115, "three"));

    readonly HashSet<int> _loaded = [0, 1, 2];
    readonly TextSelection _s;
    int _changes;

    public TextSelectionTests()
    {
        _s = new TextSelection(p => _loaded.Contains(p) ? Chars : null);
        _s.Changed += () => _changes++;
    }

    static TextPlace At(int page, int index) => new(page, index);
    void Is(TextPlace start, TextPlace end) => Assert.Equal((start, end), (_s.Start, _s.End));

    [Fact]
    public void Drag_SelectsFromLetterToLetter_InEitherDirection()
    {
        Assert.True(_s.Begin(0, 141, 106, reach: 2, SelectBy.Character));
        Assert.True(_s.IsEmpty);
        _s.ExtendTo(0, 121, 120);
        Is(At(0, 4), At(0, 11));
        _s.ExtendTo(0, 101, 106);
        Is(At(0, 0), At(0, 4));
        Assert.Equal(2, _changes);
    }

    [Fact]
    public void Begin_AwayFromText_LeavesTheSelectionAlone()
    {
        _s.Begin(0, 105, 106, 2, SelectBy.Word);
        Assert.False(_s.Begin(0, 500, 500, 2, SelectBy.Character));
        Is(At(0, 0), At(0, 3));
        Assert.False(_s.Begin(7, 105, 106, 2, SelectBy.Character)); // not loaded
    }

    [Fact]
    public void Drag_ByWord_AlwaysHoldsWholeWords()
    {
        _s.Begin(0, 145, 106, 2, SelectBy.Word);
        Is(At(0, 4), At(0, 7));
        _s.ExtendTo(0, 111, 106);
        Is(At(0, 0), At(0, 7));
        _s.ExtendTo(0, 111, 120);
        Is(At(0, 4), At(0, 14));
    }

    [Fact]
    public void Drag_ByLine_AlwaysHoldsWholeLines()
    {
        _s.Begin(0, 145, 106, 2, SelectBy.Line);
        Is(At(0, 0), At(0, 7));
        _s.ExtendTo(0, 111, 120);
        Is(At(0, 0), At(0, 14));
    }

    [Fact]
    public void Drag_OverPages_SelectsEverythingBetween()
    {
        _s.Begin(0, 141, 106, 2, SelectBy.Character);
        _s.ExtendTo(2, 111, 106);
        Is(At(0, 4), At(2, 1));
        Assert.Equal((4, 14), _s.On(0));
        Assert.Equal((0, 14), _s.On(1));
        Assert.Equal((0, 1), _s.On(2));
        Assert.Null(_s.On(3));
        Assert.Equal(2, _s.Rects(1).Count);
        Assert.Equal([new RectangleF(100, 100, 10, 12)], _s.Rects(2));
    }

    [Fact]
    public void Drag_OntoAPageStillBeingRead_CatchesUpWhenItArrives()
    {
        _loaded.Remove(1);
        _s.Begin(0, 141, 106, 2, SelectBy.Character);
        _s.ExtendTo(1, 111, 106);
        Assert.True(_s.IsEmpty);
        _loaded.Add(1);
        _s.PageLoaded(1);
        Is(At(0, 4), At(1, 1));
        _s.ExtendTo(0, 161, 106);
        _s.PageLoaded(1); // the pointer is elsewhere by now
        Is(At(0, 4), At(0, 6));
    }

    [Fact]
    public void PageLoaded_RedrawsASelectionThatCoversIt()
    {
        _s.SelectAll(3);
        _changes = 0;
        _s.PageLoaded(1);
        Assert.Equal(1, _changes);
        _s.Clear();
        _changes = 0;
        _s.PageLoaded(1);
        Assert.Equal(0, _changes);
    }

    [Fact]
    public void Handles_MoveOneEnd_CanCross_AndNeverSelectNothing()
    {
        _s.Begin(0, 145, 106, 2, SelectBy.Word);   // "two"
        _s.Grab(start: false);
        _s.ExtendTo(0, 121, 120);
        Is(At(0, 4), At(0, 11));
        _s.ExtendTo(0, 140, 106);                  // onto the other end
        Is(At(0, 4), At(0, 11));
        _s.ExtendTo(0, 101, 106);                  // past it
        Is(At(0, 0), At(0, 4));
        _s.Grab(start: true);
        _s.ExtendTo(0, 121, 106);
        Is(At(0, 2), At(0, 4));
    }

    [Fact]
    public void SelectAll_ReachesTheEndOfTheLastPage()
    {
        _s.SelectAll(3);
        Assert.Equal((0, 14), _s.On(0));
        Assert.Equal((0, 14), _s.On(2));
        Assert.Null(_s.On(3));
        Assert.False(_s.IsEmpty);
    }

    [Fact]
    public void SelectPage_StaysOnThePage()
    {
        _s.SelectPage(1);
        Assert.Null(_s.On(0));
        Assert.Equal((0, 14), _s.On(1));
        Assert.Null(_s.On(2));
    }

    [Fact]
    public void Clear_ForgetsEverything()
    {
        _s.Begin(0, 105, 106, 2, SelectBy.Word);
        _s.Clear();
        Assert.True(_s.IsEmpty);
        Assert.False(_s.CanExtend);
        _s.ExtendTo(0, 161, 106); // nothing to extend
        Assert.True(_s.IsEmpty);
        _changes = 0;
        _s.Clear();
        Assert.Equal(0, _changes);
    }

    [Fact]
    public void EndPoints_AreOnTheFirstAndLastPage()
    {
        _s.Begin(0, 141, 106, 2, SelectBy.Character);
        _s.ExtendTo(1, 111, 106);
        Assert.Equal((0, new PointF(140, 112)), _s.EndPoint(start: true));
        Assert.Equal((1, new PointF(110, 112)), _s.EndPoint(start: false));
        _s.Clear();
        Assert.Null(_s.EndPoint(start: true));
    }
}
