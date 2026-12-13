// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core.Printing;
using Xunit;

namespace PdfUnplugged.Tests;

public class SheetLayoutTests
{
    static readonly SizeF A4 = new(595, 842);
    static readonly SizeF A4L = new(842, 595);
    static readonly SizeF Letter = new(612, 792);
    static RectangleF Full(SizeF p) => new(0, 0, p.Width, p.Height);

    static IReadOnlyList<Sheet> Build(PrintOptions o, int n, SizeF page, SizeF paper, RectangleF? printable = null)
        => SheetLayout.Build(o, n, _ => page, paper, printable ?? Full(paper));

    static void Near(float expected, float actual) => Assert.InRange(actual, expected - 0.5f, expected + 0.5f);

    [Fact]
    public void Fit_A4OnLetter_CentredAndAspectKept()
    {
        var s = Build(new PrintOptions { Fit = FitMode.Fit }, 1, A4, Letter);
        var d = Assert.Single(Assert.Single(s).Items).Dest;
        Near(792f / 842 * 595, d.Width);
        Near(792, d.Height);
        Near((612 - d.Width) / 2, d.X);
        Near(0, d.Y);
    }

    [Fact]
    public void Actual_NoScale()
    {
        var d = Build(new PrintOptions { Fit = FitMode.Actual }, 1, A4, Letter)[0].Items[0].Dest;
        Near(595, d.Width);
        Near(842, d.Height);
        Near((612 - 595) / 2f, d.X);
    }

    [Fact]
    public void Shrink_SmallPageNotEnlarged()
    {
        var d = Build(new PrintOptions { Fit = FitMode.ShrinkOversized }, 1, new SizeF(200, 300), A4)[0].Items[0].Dest;
        Near(200, d.Width);
        Near(300, d.Height);
    }

    [Fact]
    public void Shrink_BigPageShrunk()
    {
        var d = Build(new PrintOptions { Fit = FitMode.ShrinkOversized }, 1, new SizeF(1190, 1684), A4)[0].Items[0].Dest;
        Near(595, d.Width);
    }

    [Fact]
    public void Custom_Scale50()
    {
        var d = Build(new PrintOptions { Fit = FitMode.Custom, CustomScale = 50 }, 1, A4, A4)[0].Items[0].Dest;
        Near(297.5f, d.Width);
    }

    [Fact]
    public void Margins_Respected()
    {
        var pr = new RectangleF(20, 30, 555, 782);
        var d = Build(new PrintOptions { Fit = FitMode.Fit }, 1, A4, A4, pr)[0].Items[0].Dest;
        Assert.True(d.Left >= 19.5f && d.Top >= 29.5f && d.Right <= 575.5f && d.Bottom <= 812.5f);
    }

    [Fact]
    public void Auto_LandscapePage_LandscapeSheet()
    {
        var s = Build(new PrintOptions { Orientation = Orient.Auto }, 1, A4L, A4);
        Assert.True(s[0].Landscape);
        Near(842, s[0].Size.Width);
    }

    [Fact]
    public void Portrait_LandscapePage_StaysPortraitAndShrinks()
    {
        var s = Build(new PrintOptions { Orientation = Orient.Portrait, Fit = FitMode.Fit }, 1, A4L, A4);
        Assert.False(s[0].Landscape);
        Near(595, s[0].Items[0].Dest.Width);
    }

    [Fact]
    public void MixedSizes_EachPageGetsOwnOrientation()
    {
        var s = SheetLayout.Build(new PrintOptions(), 2, i => i == 0 ? A4 : A4L, A4, Full(A4));
        Assert.False(s[0].Landscape);
        Assert.True(s[1].Landscape);
    }

    [Fact]
    public void Selection_IsApplied()
    {
        var s = Build(new PrintOptions { Scope = PageScope.Range, RangeText = "2,4" }, 5, A4, A4);
        Assert.Equal(new[] { 1, 3 }, s.Select(x => x.Items[0].Page));
    }

    [Fact]
    public void Multiple_2x2_Horizontal_5Pages_Gives2Sheets_OrderCorrect()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 2, Order = MultiOrder.Horizontal };
        var s = Build(o, 5, A4, A4);
        Assert.Equal(2, s.Count);
        Assert.Equal(new[] { 0, 1, 2, 3 }, s[0].Items.Select(i => i.Page));
        Assert.Equal(new[] { 4 }, s[1].Items.Select(i => i.Page));
        var it = s[0].Items;
        Assert.True(it[1].Dest.X > it[0].Dest.X && Math.Abs(it[1].Dest.Y - it[0].Dest.Y) < 1); // page 2 right of 1
        Assert.True(it[2].Dest.Y > it[0].Dest.Y);                                              // page 3 below 1
    }

    [Fact]
    public void Multiple_VerticalOrder()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 2, Order = MultiOrder.Vertical };
        var it = Build(o, 4, A4, A4)[0].Items;
        Assert.True(it[1].Dest.Y > it[0].Dest.Y && Math.Abs(it[1].Dest.X - it[0].Dest.X) < 1); // page 2 below 1
    }

    [Fact]
    public void Multiple_HorizontalReversed_FirstPageTopRight()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 2, Order = MultiOrder.HorizontalReversed };
        var it = Build(o, 4, A4, A4)[0].Items;
        Assert.True(it[0].Dest.X > it[1].Dest.X);
    }

    [Fact]
    public void Multiple_TwoUp_Auto_IsLandscapeSideBySide()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 1 };
        var s = Build(o, 2, A4, A4);
        Assert.True(s[0].Landscape);
        Assert.True(s[0].Items[1].Dest.X > s[0].Items[0].Dest.X);
    }

    [Fact]
    public void Multiple_TwoUp_ForcedPortrait_Stacks()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 1, Orientation = Orient.Portrait };
        var s = Build(o, 2, A4, A4);
        Assert.False(s[0].Landscape);
        Assert.True(s[0].Items[1].Dest.Y > s[0].Items[0].Dest.Y);
    }

    [Fact]
    public void Multiple_BorderFlagPropagates()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 2, MultiBorder = true };
        Assert.All(Build(o, 4, A4, A4)[0].Items, i => Assert.True(i.Border));
    }

    [Fact]
    public void Poster_200pct_NoOverlap_4Tiles()
    {
        var o = new PrintOptions { Mode = SizingMode.Poster, PosterScale = 200, PosterOverlap = 0 };
        var s = Build(o, 1, A4, A4);
        Assert.Equal(4, s.Count);
        Near(297.5f, s[1].Items[0].SourceClip.X);   // second tile in first row
        Near(0, s[1].Items[0].SourceClip.Y);
        Near(421, s[2].Items[0].SourceClip.Y);      // first tile of second row
    }

    [Fact]
    public void Poster_200pct_WithOverlap_9TilesAndLabels()
    {
        var o = new PrintOptions { Mode = SizingMode.Poster, PosterScale = 200, PosterOverlap = 20, PosterLabels = true, PosterCutMarks = true };
        var s = Build(o, 1, A4, A4);
        Assert.Equal(9, s.Count);
        Near(575f / 2, s[1].Items[0].SourceClip.X);
        Assert.Equal("(2,1) p.1", s[1].Items[0].Label);
        Assert.NotEmpty(s[1].Lines);
    }

    [Fact]
    public void Poster_TileOnlyLargePages_SmallPagePrintsWhole()
    {
        var o = new PrintOptions { Mode = SizingMode.Poster, PosterScale = 100, PosterOnlyLarge = true };
        var s = SheetLayout.Build(o, 2, i => i == 0 ? new SizeF(300, 400) : new SizeF(1190, 1684), A4, Full(A4));
        Assert.Equal(1 + 4, s.Count);
        Near(300, s[0].Items[0].Dest.Width);
        Near(300, s[0].Items[0].SourceClip.Width);
    }

    [Fact]
    public void Booklet_6Pages_PadsTo8()
    {
        var s = Build(new PrintOptions { Mode = SizingMode.Booklet }, 6, A4, A4);
        Assert.Equal(4, s.Count);
        Assert.All(s, x => Assert.True(x.Landscape));
        Assert.Equal(new[] { -1, 0 }, s[0].Items.Select(i => i.Page)); // sheet 1 front
        Assert.Equal(new[] { 1, -1 }, s[1].Items.Select(i => i.Page)); // sheet 1 back
        Assert.Equal(new[] { 5, 2 }, s[2].Items.Select(i => i.Page));  // sheet 2 front
        Assert.Equal(new[] { 3, 4 }, s[3].Items.Select(i => i.Page));  // sheet 2 back
    }

    [Fact]
    public void Booklet_LandscapePages_StackOnPortraitSheet()
    {
        var s = Build(new PrintOptions { Mode = SizingMode.Booklet }, 4, A4L, A4);
        Assert.False(s[0].Landscape);
        var it = s[0].Items;
        Assert.Equal(new[] { 3, 0 }, it.Select(i => i.Page));
        Assert.True(it[1].Dest.Y > it[0].Dest.Y);           // second page below the first
        Near(595, it[0].Dest.Width);                          // full sheet width used
    }

    [Fact]
    public void Booklet_BindingRight_Swaps()
    {
        var s = Build(new PrintOptions { Mode = SizingMode.Booklet, BindingRight = true }, 4, A4, A4);
        Assert.Equal(new[] { 0, 3 }, s[0].Items.Select(i => i.Page));
    }

    [Fact]
    public void Booklet_FrontOnly_HalvesSides()
    {
        var s = Build(new PrintOptions { Mode = SizingMode.Booklet, Booklet = BookletSubset.FrontOnly }, 8, A4, A4);
        Assert.Equal(2, s.Count);
        Assert.Equal(new[] { 7, 0 }, s[0].Items.Select(i => i.Page));
        Assert.Equal(new[] { 5, 2 }, s[1].Items.Select(i => i.Page));
    }

    [Fact]
    public void Booklet_SheetRange()
    {
        var s = Build(new PrintOptions { Mode = SizingMode.Booklet, BookletSheetFrom = 2, BookletSheetTo = 2 }, 8, A4, A4);
        Assert.Equal(2, s.Count);
        Assert.Equal(new[] { 5, 2 }, s[0].Items.Select(i => i.Page));
    }

    [Fact]
    public void PaperSourceByPdfSize_SheetMatchesEachPage()
    {
        var o = new PrintOptions { PaperSourceByPdfSize = true, Fit = FitMode.Actual };
        var s = SheetLayout.Build(o, 2, i => i == 0 ? new SizeF(420, 595) : Letter, A4, new RectangleF(10, 10, 575, 822));
        Assert.Equal(new SizeF(420, 595), s[0].Size);
        Assert.Equal(Letter, s[1].Size);
        Near(0, s[0].Items[0].Dest.X); // actual size, centred on its own paper
    }

    [Fact]
    public void EmptySelection_NoSheets()
        => Assert.Empty(Build(new PrintOptions { Scope = PageScope.Range, RangeText = "99" }, 5, A4, A4));

    static readonly SizeF A3 = new(842, 1191);

    [Fact]
    public void ScaleText_FitA3OnA4_Is71Percent()
        => Assert.Equal("71%", SheetLayout.ScaleText(Build(new PrintOptions { Fit = FitMode.Fit }, 1, A3, A4)));

    [Fact]
    public void ScaleText_ActualSize_Is100Percent()
        => Assert.Equal("100%", SheetLayout.ScaleText(Build(new PrintOptions { Fit = FitMode.Actual }, 2, A3, A4)));

    [Fact]
    public void ScaleText_ShrinkMixedSizes_ShowsRange()
    {
        var s = SheetLayout.Build(new PrintOptions { Fit = FitMode.ShrinkOversized }, 2, i => i == 0 ? A4 : A3, A4, Full(A4));
        Assert.Equal("71–100%", SheetLayout.ScaleText(s));
    }

    [Fact]
    public void ScaleText_TwoUp_ShowsReducedScale()
    {
        var o = new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 1 };
        Assert.Equal("70%", SheetLayout.ScaleText(Build(o, 2, A4, A4))); // cell 842/2 = 421 minus 3pt each side: 415 / 595 = 69.7%
    }

    [Fact]
    public void ScaleText_NoSheets_IsNull() => Assert.Null(SheetLayout.ScaleText([]));
}
