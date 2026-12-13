// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core;
using Xunit;

namespace PdfUnplugged.Tests;

public class TileLayoutTests
{
    static readonly PxRect Visible = new(1000, 1000, 800, 600);

    [Fact]
    public void Pick_ATileThatCoversTheView_IsDrawnAlone()
    {
        var tiles = new[] { new Tile(2.0, 0, 0, 500, 500), new Tile(8.0, 600, 600, 1600, 1200), new Tile(8.0, 900, 900, 1000, 800) };
        Assert.Equal(new[] { 2 }, TileLayout.Pick(tiles, 8.0, Visible).Draw);
        Assert.False(TileLayout.Pick(tiles, 8.0, Visible).NeedsRender);
    }

    [Fact]
    public void Pick_WhileScrolling_DrawsAFallbackUnderEveryOverlappingSharpTile()
    {
        var tiles = new[]
        {
            new Tile(8.0, 0, 0, 1200, 1200),       // overlaps the top-left of the view
            new Tile(8.0, 1400, 1000, 600, 600),   // overlaps the right part
            new Tile(8.0, 5000, 5000, 100, 100),   // off screen
            new Tile(1.0, 0, 0, 600, 800),         // whole page at 1 px/pt: covers the view (125..225 x 125..200 pt)
            new Tile(4.0, 0, 0, 100, 100),         // sharper but does not cover the view
        };
        var plan = TileLayout.Pick(tiles, 8.0, Visible);
        Assert.Equal(new[] { 3, 0, 1 }, plan.Draw); // fallback first (underneath), then the sharp ones
        Assert.True(plan.NeedsRender);
    }

    [Fact]
    public void Pick_WithNothingCovering_UsesTheClosestScaleAsFallback()
    {
        var tiles = new[] { new Tile(2.0, 0, 0, 10, 10), new Tile(6.0, 0, 0, 10, 10) };
        Assert.Equal(new[] { 1 }, TileLayout.Pick(tiles, 8.0, Visible).Draw);
    }

    [Theory]
    [InlineData(1.25, 10.3, 7.9)]
    [InlineData(1.5, 0.37, 123.21)]
    [InlineData(1.0, 5.5, 5.5)]
    public void Place_SharpTilesLandOnWholeDevicePixelsAndMeetWithoutAGap(double renderScaling, double left, double top)
    {
        var a = new Tile(8.0, 0, 0, 100, 50);
        var b = new Tile(8.0, 100, 0, 100, 50); // right neighbour
        var c = new Tile(8.0, 0, 50, 100, 50);  // neighbour below
        double pageWidthDip = 595 * 8.0 / renderScaling;
        var ra = TileLayout.Place(a, 8.0, left, top, pageWidthDip, 595, renderScaling);
        var rb = TileLayout.Place(b, 8.0, left, top, pageWidthDip, 595, renderScaling);
        var rc = TileLayout.Place(c, 8.0, left, top, pageWidthDip, 595, renderScaling);
        Assert.Equal(ra.X + ra.Width, rb.X, 9);
        Assert.Equal(ra.Y + ra.Height, rc.Y, 9);
        foreach (var v in new[] { ra.X, ra.Y, rb.X, rc.Y, ra.Width })
            Assert.Equal(Math.Round(v * renderScaling), v * renderScaling, 6); // one bitmap pixel = one device pixel
        Assert.Equal(100 / renderScaling, ra.Width, 9);
    }

    [Fact]
    public void Place_AnOtherScaleTileIsStretchedOverItsPartOfThePage()
    {
        var t = new Tile(1.0, 0, 100, 595, 100); // full width, 100..200 pt
        var r = TileLayout.Place(t, 8.0, 10, 20, 1000, 595, 1.25);
        Assert.Equal(10, r.X, 6);
        Assert.Equal(1000, r.Width, 6);
        Assert.Equal(20 + 100 * 1000.0 / 595, r.Y, 6);
    }

    [Theory]
    [InlineData(1.6667, 0.0, 0.0, 595.2, 841.92)]   // whole page in view: must not exceed the page by a rounding pixel
    [InlineData(1.25, 10.7, 3.3, 400.1, 300.9)]
    [InlineData(1.5, 0.3, 700.2, 595.2, 141.72)]
    public void VisiblePixels_NeverExceedsThePage(double pxPerDip, double x, double y, double w, double h)
    {
        int fullW = 992, fullH = 1403;
        var v = TileLayout.VisiblePixels(x, y, w, h, pxPerDip, fullW, fullH);
        Assert.True(v.X >= 0 && v.Y >= 0 && v.Right <= fullW && v.Bottom <= fullH, $"{v} outside {fullW}x{fullH}");
        Assert.True(v.Width > 0 && v.Height > 0);
    }

    [Fact]
    public void Pick_AFullPageTileCoversAViewOfTheWholePage()
    {
        var v = TileLayout.VisiblePixels(0, 0, 595.2, 841.92, 1.6667, 992, 1403);
        var plan = TileLayout.Pick(new[] { new Tile(1.6667, 0, 0, 992, 1403) }, 1.6667, v);
        Assert.False(plan.NeedsRender);
    }

    [Fact]
    public void Pick_SkipsSharpTilesThatAnotherSharpTileAlreadyCovers()
    {
        var tiles = new[]
        {
            new Tile(8.0, 900, 900, 400, 400),    // inside the next one: redundant
            new Tile(8.0, 0, 0, 1500, 1500),
            new Tile(8.0, 0, 0, 1500, 1500),      // exact duplicate: draw only one of the pair
            new Tile(8.0, 1500, 1000, 600, 600),
        };
        var plan = TileLayout.Pick(tiles, 8.0, Visible);
        Assert.Equal(new[] { 2, 3 }, plan.Draw);
    }
}
