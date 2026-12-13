// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core.Printing;
using Xunit;

namespace PdfUnplugged.Tests;

public class PageSelectorTests
{
    static PrintOptions Range(string text) => new() { Scope = PageScope.Range, RangeText = text };

    [Fact]
    public void Range_ListAndSpan()
        => Assert.Equal(new[] { 0, 1, 2, 6 }, PageSelector.Select(Range("1-3, 7"), 10));

    [Fact]
    public void Range_Descending()
        => Assert.Equal(new[] { 2, 1, 0 }, PageSelector.Select(Range("3-1"), 10));

    [Fact]
    public void Range_OpenEnded()
        => Assert.Equal(new[] { 4, 5, 6, 7, 8, 9 }, PageSelector.Select(Range("5-"), 10));

    [Fact]
    public void Range_OpenStart()
        => Assert.Equal(new[] { 0, 1 }, PageSelector.Select(Range("-2"), 10));

    [Fact]
    public void Range_OverEndIsClamped()
        => Assert.Equal(new[] { 7, 8, 9 }, PageSelector.Select(Range("8-15"), 10));

    [Fact]
    public void Range_OutOfBoundsOnly_IsEmptyAndInvalid()
    {
        Assert.False(PageSelector.TryParse("0,99,,", 10, out var pages));
        Assert.Empty(pages);
        Assert.Empty(PageSelector.Select(Range("0,99,,"), 10));
    }

    [Fact]
    public void Range_Garbage_IsInvalid()
        => Assert.False(PageSelector.TryParse("1-3, abc", 10, out _));

    [Fact]
    public void Odd_OnAll()
        => Assert.Equal(new[] { 0, 2, 4, 6, 8 },
            PageSelector.Select(new PrintOptions { Subset = PageSubset.Odd }, 10));

    [Fact]
    public void Even_Reversed()
        => Assert.Equal(new[] { 9, 7, 5, 3, 1 },
            PageSelector.Select(new PrintOptions { Subset = PageSubset.Even, Reverse = true }, 10));

    [Fact]
    public void Current_IsSinglePage()
        => Assert.Equal(new[] { 3 },
            PageSelector.Select(new PrintOptions { Scope = PageScope.Current, CurrentPage = 3 }, 10));

    [Fact]
    public void Current_OutOfRange_IsEmpty()
        => Assert.Empty(PageSelector.Select(new PrintOptions { Scope = PageScope.Current, CurrentPage = 12 }, 10));

    [Theory]
    [InlineData("1 3")]
    [InlineData("1--3")]
    [InlineData("-+2")]
    [InlineData("+3")]
    public void TryParse_Typos_AreRejectedNotGuessed(string text)
        => Assert.False(PageSelector.TryParse(text, 20, out _));

    [Fact]
    public void TryParse_SpacesAroundNumbersAndDashes_AreFine()
    {
        Assert.True(PageSelector.TryParse(" 1 - 3 , 7 ", 10, out var pages));
        Assert.Equal(new[] { 0, 1, 2, 6 }, pages);
    }
}

public class PrintOptionsTests
{
    [Fact]
    public void Defaults_AreWhatTheDialogShowsAtEveryAppStart()
    {
        var o = new PrintOptions();
        Assert.Null(o.PrinterName); // → the system default printer
        Assert.Equal(PageScope.All, o.Scope);
        Assert.Equal(SizingMode.Size, o.Mode);
        Assert.Equal(FitMode.Fit, o.Fit);
        Assert.Equal(DuplexMode.LongEdge, o.Duplex);
        Assert.Equal(Orient.Auto, o.Orientation);
        Assert.Equal(1, o.Copies);
        Assert.Null(o.MediaType); // → the printer's own default paper type
    }

    [Fact]
    public void ForNextTime_ResetsPerJobChoices_KeepsPreferences()
    {
        var o = new PrintOptions
        {
            Copies = 10, Scope = PageScope.Range, RangeText = "3-5", CurrentPage = 4, BookletSheetFrom = 2, BookletSheetTo = 3,
            Grayscale = true, Mode = SizingMode.Multiple, Duplex = DuplexMode.LongEdge, PrinterName = "P",
        };
        var n = o.ForNextTime();
        Assert.Equal(1, n.Copies);
        Assert.Equal(PageScope.All, n.Scope);
        Assert.Equal(1, n.BookletSheetFrom);
        Assert.Equal(0, n.BookletSheetTo);
        Assert.True(n.Grayscale);
        Assert.Equal(SizingMode.Multiple, n.Mode);
        Assert.Equal(DuplexMode.LongEdge, n.Duplex);
        Assert.Equal("P", n.PrinterName);
        Assert.Equal(10, o.Copies); // the original is untouched
    }
}
