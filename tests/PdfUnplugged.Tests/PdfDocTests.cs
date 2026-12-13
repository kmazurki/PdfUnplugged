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
}
