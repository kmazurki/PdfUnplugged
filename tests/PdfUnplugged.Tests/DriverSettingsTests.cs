// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core.Printing;
using Xunit;

namespace PdfUnplugged.Tests;

public class DriverSettingsTests
{
    static readonly DriverSettings Before = new(DuplexMode.LongEdge, Copies: 1, Collate: true, Color: true, Landscape: false, PaperName: "A4");

    [Fact]
    public void FromOptions_CarriesDialogChoices()
    {
        var o = new PrintOptions { Duplex = DuplexMode.ShortEdge, Copies = 3, Collate = false, Grayscale = true, Orientation = Orient.Landscape };
        var d = DriverSettings.FromOptions(o, "Letter");
        Assert.Equal(new DriverSettings(DuplexMode.ShortEdge, 3, false, false, true, "Letter"), d);
    }

    [Fact]
    public void Apply_OneSidedChosenInDriver_ClearsDuplex()
    {
        var o = new PrintOptions { Duplex = DuplexMode.LongEdge };
        var paper = DriverSettings.Apply(o, Before, Before with { Duplex = DuplexMode.Off });
        Assert.Equal(DuplexMode.Off, o.Duplex);
        Assert.Null(paper);
    }

    [Fact]
    public void Apply_CopiesCollateColourOrientationPaper_AllPropagate()
    {
        var o = new PrintOptions { Duplex = DuplexMode.LongEdge, Copies = 1, Collate = true, Grayscale = false, Orientation = Orient.Auto };
        var paper = DriverSettings.Apply(o, Before, new DriverSettings(DuplexMode.ShortEdge, 4, false, false, true, "A3"));
        Assert.Equal(DuplexMode.ShortEdge, o.Duplex);
        Assert.Equal(4, o.Copies);
        Assert.False(o.Collate);
        Assert.True(o.Grayscale);
        Assert.Equal(Orient.Landscape, o.Orientation);
        Assert.Equal("A3", paper);
    }

    [Fact]
    public void Apply_NothingChanged_KeepsAutoOrientationAndEverythingElse()
    {
        var o = new PrintOptions { Duplex = DuplexMode.LongEdge, Copies = 1, Collate = true, Orientation = Orient.Auto, SaveInk = true };
        var paper = DriverSettings.Apply(o, Before, Before);
        Assert.Equal(Orient.Auto, o.Orientation);
        Assert.Equal(DuplexMode.LongEdge, o.Duplex);
        Assert.True(o.SaveInk);
        Assert.Null(paper);
    }

    [Fact]
    public void Apply_ColourTurnedBackOn_ClearsGrayscale()
    {
        var o = new PrintOptions { Grayscale = true };
        DriverSettings.Apply(o, Before with { Color = false }, Before with { Color = true });
        Assert.False(o.Grayscale);
    }

    [Fact]
    public void Apply_PaperTypeChosenInDriver_Propagates()
    {
        var o = new PrintOptions();
        DriverSettings.Apply(o, Before with { MediaType = "Plain" }, Before with { MediaType = "Heavy 1" });
        Assert.Equal("Heavy 1", o.MediaType);
    }

    [Fact]
    public void FromOptions_CarriesPaperType()
        => Assert.Equal("Coated", DriverSettings.FromOptions(new PrintOptions { MediaType = "Coated" }, "A4").MediaType);
}
