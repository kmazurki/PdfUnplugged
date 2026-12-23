// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core;
using Xunit;

namespace PdfUnplugged.Tests;

public class PdfDocTests
{
    [Fact]
    public void Open_ReturnsPageCount3()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3));
        Assert.Equal(3, d.PageCount);
    }

    [Fact]
    public void PageSize_Page2IsLandscape()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3, 1));
        Assert.Equal(new SizeF(595, 842), d.PageSize(0));
        Assert.Equal(new SizeF(842, 595), d.PageSize(1));
    }

    [Fact]
    public void Render_ReturnsNonBlankBitmap()
    {
        using var d = PdfDoc.Open(TestPdf.Create(1));
        var bmp = d.Render(0, 300, 424);
        Assert.Equal(300, bmp.Width);
        Assert.Equal(424, bmp.Height);
        bool dark = false;
        for (int y = 0; y < bmp.Height && !dark; y += 2)
            for (int x = 0; x < bmp.Width && !dark; x += 2)
                dark = bmp.GetPixel(x, y).GetBrightness() < 0.5f;
        Assert.True(dark, "expected rendered text pixels");
    }

    [Fact]
    public void Render_Grayscale_HasNoColour()
    {
        using var d = PdfDoc.Open(TestPdf.CreateNoText()); // blue square
        var bmp = d.Render(0, 200, 283, grayscale: true);
        var c = bmp.GetPixel(60, 200);
        Assert.True(Math.Abs(c.R - c.B) < 8 && Math.Abs(c.G - c.B) < 8, $"pixel {c}");
    }

    [Fact]
    public unsafe void RenderRegionInto_Rgba_SwapsRedAndBlue()
    {
        using var d = PdfDoc.Open(TestPdf.CreateNoText()); // blue square
        const int w = 200, h = 283;
        var px = new byte[w * h * 4];
        fixed (byte* p = px)
            d.RenderRegionInto((IntPtr)p, w * 4, 0, w, h, 0, 0, w, h, order: PixelOrder.Rgba);
        int i = (200 * w + 60) * 4;
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, px[i..(i + 4)]); // R, G, B, A
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, px[..4]);    // white paper
    }

    [Fact]
    public void Find_HelloPage2_ReturnsOneHitOnPage1()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3));
        var hits = d.Find("Hello page 2", matchCase: false);
        var h = Assert.Single(hits);
        Assert.Equal(1, h.Page);
        Assert.NotEmpty(h.Rects);
        var r = h.Rects[0];
        Assert.InRange(r.X, 60, 90);       // text starts at x=72pt
        Assert.InRange(r.Y, 60, 110);      // baseline at 750pt from bottom => ~92pt from top minus ascent
    }

    [Fact]
    public void Find_MatchesAcrossALineBreak_WithOneRectPerLine()
    {
        using var d = PdfDoc.Open(TestPdf.CreateLines("the quick brown", "fox jumps over"));
        var hit = Assert.Single(d.Find("brown fox", matchCase: false));
        Assert.Equal(2, hit.Rects.Length);
        Assert.True(hit.Rects[1].Top > hit.Rects[0].Bottom - 1, "second rect is on the next line");
    }

    [Fact]
    public void Find_MatchesAWordHyphenatedAcrossLines()
    {
        using var d = PdfDoc.Open(TestPdf.CreateLines("a typical exam-", "ple of text"));
        Assert.Single(d.Find("example", matchCase: false));
        Assert.Single(d.Find("exam-", matchCase: false)); // the literal text still matches
    }

    [Fact]
    public void Find_ExtraSpacesInTheQueryStillMatch()
    {
        using var d = PdfDoc.Open(TestPdf.CreateLines("the quick brown", "fox jumps over"));
        Assert.Single(d.Find("quick   brown", matchCase: false));
        Assert.Single(d.Find("over", matchCase: false));
    }

    [Fact]
    public void Find_IsCaseInsensitiveByDefault()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3));
        Assert.Equal(3, d.Find("hello", matchCase: false).Count);
        Assert.Empty(d.Find("hello", matchCase: true));
    }

    [Fact]
    public void Find_NoText_ReturnsEmpty()
    {
        using var d = PdfDoc.Open(TestPdf.CreateNoText());
        Assert.Empty(d.Find("anything", false));
    }

    [Fact]
    public void RenderRegion_OffsetShowsLowerPart()
    {
        using var d = PdfDoc.Open(TestPdf.CreateNoText()); // blue square at 100..300pt from left, 542..742pt from top
        var full = d.Render(0, 595, 842);
        var part = d.RenderRegion(0, 595, 842, 0, 500, 595, 342);
        Assert.Equal(full.GetPixel(150, 600), part.GetPixel(150, 100));
    }

    [Fact]
    public void Open_WithPassword_Works_AndWrongPasswordFlagsNeedsPassword()
    {
        var path = TestPdf.CreateEncrypted("secret");
        var ex = Assert.Throws<PdfOpenException>(() => PdfDoc.Open(path));
        Assert.True(ex.NeedsPassword);
        var ex2 = Assert.Throws<PdfOpenException>(() => PdfDoc.Open(path, "nope"));
        Assert.True(ex2.NeedsPassword);
        using var d = PdfDoc.Open(path, "secret");
        Assert.Equal(1, d.PageCount);
        Assert.Contains("Secret page", d.PageText(0));
    }

    [Fact]
    public void Open_GarbageFile_ThrowsPdfOpenException()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "this is not a pdf");
        Assert.Throws<PdfOpenException>(() => PdfDoc.Open(path));
    }

    [Fact]
    public void Open_EmptyFile_ThrowsPdfOpenException()
    {
        var path = Path.GetTempFileName();
        Assert.Throws<PdfOpenException>(() => PdfDoc.Open(path));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 0)]
    [InlineData(180, 0)]
    [InlineData(270, 0)]
    [InlineData(0, 100)]
    [InlineData(90, 100)]
    public void Find_HighlightCoversRenderedText_OnRotatedAndOffsetPages(int rotate, int origin)
    {
        using var d = PdfDoc.Open(TestPdf.CreateFull(1, rotate, origin));
        var size = d.PageSize(0);
        var hit = Assert.Single(d.Find("Hello page 1", matchCase: false));
        var r = hit.Rects.Aggregate(RectangleF.Union);
        Assert.True(r.Left >= 0 && r.Top >= 0 && r.Right <= size.Width && r.Bottom <= size.Height, $"rect {r} outside page {size}");

        // Rendered at 1 px per point: the highlight must cover most of the dark (text) pixels.
        var img = d.Render(0, (int)size.Width, (int)size.Height);
        int dark = 0, inside = 0;
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
                if (img.GetPixel(x, y).GetBrightness() < 0.5f)
                {
                    dark++;
                    if (RectangleF.Inflate(r, 2, 2).Contains(x + 0.5f, y + 0.5f)) inside++;
                }
        Assert.True(dark > 50, "no text rendered");
        Assert.True(inside > dark * 0.9, $"only {inside} of {dark} text pixels inside highlight {r}");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 0)]
    [InlineData(180, 100)]
    [InlineData(270, 0)]
    public void Chars_SitWhereTheLettersAreDrawn(int rotate, int origin)
    {
        using var d = PdfDoc.Open(TestPdf.CreateFull(1, rotate, origin));
        var chars = d.Chars(0);
        Assert.Equal("Hello page 1", chars.Text(0, chars.Count));
        var found = d.Find("Hello page 1", matchCase: true)[0].Rects.Aggregate(RectangleF.Union);
        var all = Assert.Single(chars.Rects(0, chars.Count));
        Assert.True(RectangleF.Inflate(all, 1, 1).Contains(found), $"{all} does not cover {found}");
        Assert.True(all.Width * all.Height < 3 * found.Width * found.Height, $"{all} is much larger than {found}");
        if (rotate == 0) Assert.Equal((0, 5), chars.WordAt(chars.CharAt(found.X + 5, found.Y + found.Height / 2, 2)));
    }

    [Fact]
    public void Chars_LineEndHyphen_ReadsAsPrinted()
    {
        using var d = PdfDoc.Open(TestPdf.CreateLines("an exam-", "ple two"));
        var chars = d.Chars(0);
        Assert.Equal("an exam-" + Environment.NewLine + "ple two", chars.Text(0, chars.Count));
        Assert.Equal("exam-" + Environment.NewLine + "ple", chars.WordAt(5) is var (a, b) ? chars.Text(a, b) : "");
    }

    [Fact]
    public void Chars_ScanWithoutText_IsEmpty()
    {
        using var d = PdfDoc.Open(TestPdf.CreateNoText());
        Assert.Equal(0, d.Chars(0).Count);
    }

    [Fact]
    public void TextBetween_JoinsPages()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3));
        string nl = Environment.NewLine;
        Assert.Equal($"page 1{nl}Hello page 2{nl}Hello", d.TextBetween(new(0, 6), new(2, 5)));
        Assert.Equal("Hello page 3", d.TextBetween(new(2, 0), new(2, int.MaxValue)));
        Assert.Equal("", d.TextBetween(new(1, 4), new(1, 4)));
    }

    [Fact]
    public void TextBetween_GivesUpOnMoreThanAskedFor()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3));
        Assert.Null(d.TextBetween(new(0, 0), new(2, int.MaxValue), maxLength: 20));
        Assert.NotNull(d.TextBetween(new(0, 0), new(0, int.MaxValue), maxLength: 20));
    }
}
