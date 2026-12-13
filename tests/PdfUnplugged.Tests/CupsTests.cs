// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core.Printing;
using Xunit;

namespace PdfUnplugged.Tests;

public class CupsTests
{
    [Fact]
    public void ParsePrinters_FromLpstatE()
        => Assert.Equal(new[] { "Canon_Generic", "HP_LaserJet" }, Cups.ParsePrinters("Canon_Generic\nHP_LaserJet\n\n"));

    [Fact]
    public void ParsePrinters_FromLpstatP_Fallback()
        => Assert.Equal(new[] { "Canon", "PDF" },
            Cups.ParsePrinters("printer Canon is idle.  enabled since Mon 1 Jan\nprinter PDF disabled since Tue\n\tReason unknown\n"));

    [Theory]
    [InlineData("system default destination: Canon_Generic\n", "Canon_Generic")]
    [InlineData("no system default destination\n", null)]
    public void ParseDefault(string output, string? expected)
        => Assert.Equal(expected, Cups.ParseDefault(output));

    [Fact]
    public void ParseOptions_ReadsChoicesAndDefaults()
    {
        var opts = Cups.ParseOptions(
            "PageSize/Media Size: Letter *A4 Legal Custom.WIDTHxHEIGHT\n" +
            "Duplex/2-Sided Printing: *None DuplexNoTumble DuplexTumble\n" +
            "ColorModel/Color Mode: Gray *RGB\n" +
            "InputSlot/Media Source: *Auto Tray1 Tray2\n");
        Assert.Equal(4, opts.Count);
        var ps = opts[0];
        Assert.Equal("PageSize", ps.Key);
        Assert.Equal("Media Size", ps.Label);
        Assert.Equal(new[] { "Letter", "A4", "Legal" }, ps.Choices); // custom size entry dropped
        Assert.Equal("A4", ps.Default);
        Assert.Equal("RGB", opts[2].Default);
    }

    [Theory]
    [InlineData("A4", 595, 842)]
    [InlineData("Letter", 612, 792)]
    [InlineData("iso_a5_148x210mm", 420, 595)]
    [InlineData("na_legal_8.5x14in", 612, 1008)]
    [InlineData("Custom.200x300", 200, 300)]
    public void PaperSize_KnownNames(string name, float w, float h)
    {
        var s = Cups.PaperSize(name);
        Assert.NotNull(s);
        Assert.InRange(s!.Value.Width, w - 1, w + 1);
        Assert.InRange(s.Value.Height, h - 1, h + 1);
    }

    [Fact]
    public void PaperSize_Unknown_IsNull() => Assert.Null(Cups.PaperSize("Weird"));

    [Fact]
    public void LpArgs_FullJob()
    {
        var job = new PrintJob
        {
            Printer = "Canon", Copies = 3, Collate = true, Duplex = DuplexMode.ShortEdge, Grayscale = true,
            Media = "A4", Title = "doc.pdf",
            DriverOptions = new() { ["InputSlot"] = "Tray2" },
        };
        var args = Cups.LpArgs(job, "/tmp/x.pdf");
        Assert.Equal(new[]
        {
            "-d", "Canon", "-n", "3", "-t", "doc.pdf",
            "-o", "collate=true", "-o", "sides=two-sided-short-edge", "-o", "print-color-mode=monochrome",
            "-o", "media=A4", "-o", "print-scaling=none", "-o", "InputSlot=Tray2", "--", "/tmp/x.pdf",
        }, args);
    }

    [Fact]
    public void LpArgs_PerPageMedia_OmitsMedia()
    {
        var args = Cups.LpArgs(new PrintJob { Printer = "P", Media = null }, "f.pdf");
        Assert.DoesNotContain(args, a => a.StartsWith("media="));
        Assert.Contains("sides=one-sided", args);
        Assert.DoesNotContain("print-color-mode=monochrome", args);
    }

    [Fact]
    public void LpArgs_MediaType_IsSentAsPpdOption()
    {
        var args = Cups.LpArgs(new PrintJob { Printer = "P", Media = "A4", MediaType = "Coated" }, "f.pdf");
        int i = Array.IndexOf(args, "MediaType=Coated");
        Assert.True(i > 0 && args[i - 1] == "-o");
    }

    [Fact]
    public void LpArgs_NoMediaType_LeavesPrinterDefault()
        => Assert.DoesNotContain(Cups.LpArgs(new PrintJob { Printer = "P" }, "f.pdf"), a => a.StartsWith("MediaType="));
}
