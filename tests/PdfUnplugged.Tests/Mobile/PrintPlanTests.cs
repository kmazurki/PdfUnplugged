// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core.Printing;
using PdfUnplugged.Mobile.Logic;
using Xunit;

namespace PdfUnplugged.Tests.Mobile;

public class PrintPlanTests
{
    static readonly SizeF P = new(595, 842), L = new(842, 595);
    static readonly PaperSpec A4 = new(P, new Margins(18, 18, 18, 18));

    static PrintPlan Plan(PrintOptions o, SizeF[] pages, bool? mediaLandscape = null, PaperSpec? paper = null) =>
        PrintPlan.Build(o, pages.Length, i => pages[i], paper ?? A4, mediaLandscape);

    [Fact]
    public void PortraitDocument_AsksForPortrait_NothingTurned()
    {
        var p = Plan(new PrintOptions(), new[] { P, P });
        Assert.False(p.Landscape);
        Assert.Equal(2, p.Sheets.Count);
        Assert.All(p.Quarters, q => Assert.Equal(0, q));
    }

    [Fact]
    public void LandscapeDocument_AsksForLandscape()
    {
        var p = Plan(new PrintOptions(), new[] { L, L, P });
        Assert.True(p.Landscape);
        Assert.Equal(new[] { 0, 0, 3 }, p.Quarters); // the portrait sheet is turned the other way
    }

    [Fact]
    public void MixedDocument_TheOddSheetIsTurnedToMatchThePaper()
    {
        var p = Plan(new PrintOptions(), new[] { P, L, P }, mediaLandscape: false);
        Assert.Equal(new[] { 0, 1, 0 }, p.Quarters);
        Assert.True(p.Sheets[1].Landscape); // still laid out as landscape, just fed sideways
    }

    [Fact]
    public void ChangingOrientationInTheSystemScreen_LaysThePagesOutAgain()
    {
        var p = Plan(new PrintOptions(), new[] { P, P }, mediaLandscape: true);
        Assert.All(p.Sheets, s => Assert.True(s.Landscape));
        Assert.All(p.Quarters, q => Assert.Equal(0, q));
    }

    [Fact]
    public void ABooklet_KeepsItsLayout_AndIsTurnedInstead()
    {
        var o = new PrintOptions { Mode = SizingMode.Booklet };
        var natural = Plan(o, new[] { P, P, P, P });
        Assert.True(natural.Landscape);
        var forced = Plan(o, new[] { P, P, P, P }, mediaLandscape: false);
        Assert.All(forced.Sheets, s => Assert.True(s.Landscape));
        Assert.All(forced.Quarters, q => Assert.Equal(1, q));
    }

    [Fact]
    public void PrinterMargins_WinOverSmallerOnes()
    {
        var paper = new PaperSpec(P, new Margins(5, 5, 5, 5)).WithPrinterMargins(new Margins(12, 20, 12, 3));
        Assert.Equal(new Margins(12, 20, 12, 5), paper.Margins);
        Assert.Equal(RectangleF.FromLTRB(12, 20, 583, 837), paper.Printable);
    }

    [Fact]
    public void AbsurdMargins_StillLeaveSomethingToPrintOn()
    {
        var pr = new PaperSpec(P, new Margins(500, 700, 500, 700)).Printable;
        Assert.True(pr.Width >= 36 && pr.Height >= 36, $"{pr}");
    }

    [Fact]
    public void LandscapePaperFromTheSystem_IsNormalisedToPortrait()
    {
        // Android reports landscape A4 as 842 x 595, with margins for that orientation.
        var paper = PaperSpec.FromMedia(842, 595, new Margins(10, 20, 30, 40));
        Assert.Equal(P, paper.Size);
        // SheetLayout turns the portrait sheet: its right margin becomes the top one.
        var (size, pr) = SheetLayout.Orientate(paper.Size, paper.Printable, true);
        Assert.Equal(L, size);
        Assert.Equal(RectangleF.FromLTRB(10, 20, 812, 555), pr);
    }

    [Theory]
    [InlineData(new[] { 0, 2 }, 10, new[] { 0, 1, 2 })]
    [InlineData(new[] { 1, 1, 4, 5 }, 10, new[] { 1, 4, 5 })]
    [InlineData(new[] { 0, int.MaxValue }, 3, new[] { 0, 1, 2 })]
    [InlineData(new[] { 8, 12 }, 10, new[] { 8, 9 })]
    public void RequestedRanges_BecomeSheetNumbers(int[] flat, int count, int[] expected) =>
        Assert.Equal(expected, PrintPlan.Requested(flat.Chunk(2).Select(c => (c[0], c[1])), count));

    [Fact]
    public void NothingSelected_GivesNoSheets()
    {
        var p = Plan(new PrintOptions { Scope = PageScope.Range, RangeText = "9" }, new[] { P });
        Assert.Empty(p.Sheets);
        Assert.False(p.Landscape);
    }
}
