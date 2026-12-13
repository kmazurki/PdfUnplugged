// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core.Printing;
using Xunit;

namespace PdfUnplugged.Tests;

public class DuplexRulesTests
{
    [Fact]
    public void LandscapeSheetsDefaultToShortEdge_PortraitToLongEdge()
    {
        Assert.Equal(DuplexMode.ShortEdge, DuplexRules.DefaultEdge(landscape: true));
        Assert.Equal(DuplexMode.LongEdge, DuplexRules.DefaultEdge(landscape: false));
    }

    [Theory]
    [InlineData(false, DuplexMode.LongEdge, FlipSide.Left)]   // portrait book
    [InlineData(true, DuplexMode.ShortEdge, FlipSide.Left)]   // landscape, turned like a book
    [InlineData(false, DuplexMode.ShortEdge, FlipSide.Top)]   // portrait calendar
    [InlineData(true, DuplexMode.LongEdge, FlipSide.Top)]     // landscape flip-chart
    public void TheFlipHappensAlongTheChosenEdge(bool landscape, DuplexMode edge, FlipSide side) =>
        Assert.Equal(side, DuplexRules.FlipSideOf(landscape, edge));

    [Fact]
    public void NoFlipWhenOneSided() => Assert.Equal(FlipSide.None, DuplexRules.FlipSideOf(true, DuplexMode.Off));
}
