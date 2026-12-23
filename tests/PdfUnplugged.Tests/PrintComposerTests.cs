// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core;
using PdfUnplugged.Core.Printing;
using Xunit;

namespace PdfUnplugged.Tests;

public class PrintComposerTests
{
    static readonly SizeF A4 = new(595, 842);
    static RectangleF Full => new(0, 0, 595, 842);

    static (PdfDoc Src, PdfDoc Out) Compose(PrintOptions o, int pages = 3, params int[] landscape)
    {
        var src = PdfDoc.Open(TestPdf.Create(pages, landscape));
        var sheets = SheetLayout.Build(o, src.PageCount, src.PageSize, A4, Full);
        return (src, PrintComposer.Compose(src, sheets));
    }

    [Fact]
    public void RasterizeToFile_StopsWhenCancelled()
    {
        using var d = PdfDoc.Open(TestPdf.Create(3));
        var path = Path.Combine(Path.GetTempPath(), $"pdfunplugged-cancel-{Guid.NewGuid():N}.pdf");
        Assert.Throws<OperationCanceledException>(() =>
            PrintComposer.RasterizeToFile(d, path, 72, false, false, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void TurnPage_SwapsTheSize_TurnsClockwise_AndIsSaved()
    {
        using var d = PdfDoc.Open(TestPdf.CreateNoText()); // A4 with a blue square low on the left
        d.TurnPage(0, 1);
        Assert.Equal(new System.Drawing.SizeF(842, 595), d.PageSize(0));
        var path = Path.Combine(Path.GetTempPath(), $"pdfunplugged-turn-{Guid.NewGuid():N}.pdf");
        d.SaveAs(path);
        using var again = PdfDoc.Open(path);
        Assert.Equal(new System.Drawing.SizeF(842, 595), again.PageSize(0));
        var img = again.Render(0, 842, 595);
        Assert.True(img.GetPixel(200, 200).B > 200 && img.GetPixel(200, 200).R < 50, "bottom left goes to top left");
        Assert.Equal(255, img.GetPixel(200, 500).R);
    }

    [Fact]
    public void OneSheetPerPage_SameSizeAndText()
    {
        var (src, outDoc) = Compose(new PrintOptions());
        using (src) using (outDoc)
        {
            Assert.Equal(3, outDoc.PageCount);
            Assert.Equal(A4, outDoc.PageSize(0));
            Assert.Contains("Hello page 2", outDoc.PageText(1));
            // Text stays where it was: actual-size A4 on A4 is an identity mapping.
            var h = Assert.Single(outDoc.Find("Hello page 1", false));
            var o = Assert.Single(src.Find("Hello page 1", false));
            Assert.InRange(Math.Abs(h.Rects[0].X - o.Rects[0].X), 0, 1);
            Assert.InRange(Math.Abs(h.Rects[0].Y - o.Rects[0].Y), 0, 1);
        }
    }

    [Fact]
    public void LandscapeSheet_HasLandscapeSize()
    {
        var (src, outDoc) = Compose(new PrintOptions(), 2, 1);
        using (src) using (outDoc)
            Assert.Equal(new SizeF(842, 595), outDoc.PageSize(1));
    }

    [Fact]
    public void Multiple_TwoUp_BothTextsOnOneSheet_LeftThenRight()
    {
        var (src, outDoc) = Compose(new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 1 }, 2);
        using (src) using (outDoc)
        {
            Assert.Equal(1, outDoc.PageCount);
            var a = Assert.Single(outDoc.Find("Hello page 1", false)).Rects[0];
            var b = Assert.Single(outDoc.Find("Hello page 2", false)).Rects[0];
            Assert.True(b.X > a.X + 300, $"{a} {b}");
            Assert.InRange(Math.Abs(a.Y - b.Y), 0, 1);
        }
    }

    [Fact]
    public void Multiple_Border_DrawsDarkPixelsAtCellEdge()
    {
        var (src, outDoc) = Compose(new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 2, MultiBorder = true }, 4);
        using (src) using (outDoc)
        {
            var sheet = SheetLayout.Build(new PrintOptions { Mode = SizingMode.Multiple, MultiCols = 2, MultiRows = 2, MultiBorder = true }, 4, src.PageSize, A4, Full)[0];
            var d = sheet.Items[0].Dest;
            var img = outDoc.Render(0, 595, 842);
            int x = (int)Math.Round(d.Left), y = (int)(d.Top + d.Height / 2);
            bool dark = Enumerable.Range(x - 1, 3).Any(xx => img.GetPixel(xx, y).GetBrightness() < 0.7f);
            Assert.True(dark);
        }
    }

    [Fact]
    public void Poster_SecondTile_DoesNotShowFirstTileText_AndHasLabel()
    {
        var o = new PrintOptions { Mode = SizingMode.Poster, PosterScale = 200, PosterLabels = true };
        var (src, outDoc) = Compose(o, 1);
        using (src) using (outDoc)
        {
            Assert.Equal(4, outDoc.PageCount);
            // "Hello page 1" sits top-left, so only tile 1 renders ink in its text area; tile 2 must be clipped.
            Assert.Contains("(1,1) p.1", outDoc.PageText(0));
            Assert.Contains("(2,1) p.1", outDoc.PageText(1));
            var tile1 = outDoc.Render(0, 595, 842);
            var tile2 = outDoc.Render(1, 595, 842);
            Assert.True(CountDark(tile1, 0, 0, 595, 300) > 50);
            Assert.True(CountDark(tile2, 0, 0, 595, 300) < 5);
        }
    }

    [Fact]
    public void Booklet_BlankPagesStayBlank()
    {
        var (src, outDoc) = Compose(new PrintOptions { Mode = SizingMode.Booklet }, 2);
        using (src) using (outDoc)
        {
            Assert.Equal(2, outDoc.PageCount);
            Assert.Contains("Hello page 1", outDoc.PageText(0));
            Assert.DoesNotContain("Hello page 2", outDoc.PageText(0));
        }
    }

    static PdfDoc RasterFile(PdfDoc vec, int dpi, bool gray, bool ink)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pu-ras-{Guid.NewGuid():N}.pdf");
        PrintComposer.RasterizeToFile(vec, path, dpi, gray, ink);
        return PdfDoc.Open(path);
    }

    [Fact]
    public void RasterizeToFile_ProducesImageOnlyGrayPages()
    {
        using var src = PdfDoc.Open(TestPdf.CreateNoText()); // blue square
        using var vec = PrintComposer.Compose(src, SheetLayout.Build(new PrintOptions(), 1, src.PageSize, A4, Full));
        using var ras = RasterFile(vec, 72, gray: true, ink: false);
        Assert.Equal(1, ras.PageCount);
        Assert.Equal(A4, ras.PageSize(0));
        var c = ras.Render(0, 595, 842).GetPixel(150, 650);
        Assert.True(Math.Abs(c.R - c.B) < 8 && c.R < 200, $"{c}");
    }

    [Fact]
    public void RasterizeToFile_Colour_KeepsColour()
    {
        using var src = PdfDoc.Open(TestPdf.CreateNoText());
        using var vec = PrintComposer.Compose(src, SheetLayout.Build(new PrintOptions(), 1, src.PageSize, A4, Full));
        using var ras = RasterFile(vec, 72, gray: false, ink: false);
        var c = ras.Render(0, 595, 842).GetPixel(150, 650);
        Assert.True(c.B > 150 && c.R < 100, $"{c}");
    }

    [Fact]
    public void RasterizeToFile_SaveInk_Lightens()
    {
        using var src = PdfDoc.Open(TestPdf.CreateNoText());
        using var vec = PrintComposer.Compose(src, SheetLayout.Build(new PrintOptions(), 1, src.PageSize, A4, Full));
        using var normal = RasterFile(vec, 72, gray: true, ink: false);
        using var light = RasterFile(vec, 72, gray: true, ink: true);
        Assert.True(light.Render(0, 595, 842).GetPixel(150, 650).R > normal.Render(0, 595, 842).GetPixel(150, 650).R + 40);
    }

    [Fact]
    public void RasterizeToFile_300Dpi_IsCompressed_AllPagesPresent()
    {
        using var src = PdfDoc.Open(TestPdf.Create(5));
        using var vec = PrintComposer.Compose(src, SheetLayout.Build(new PrintOptions(), 5, src.PageSize, A4, Full));
        var path = Path.Combine(Path.GetTempPath(), $"pu-ras-{Guid.NewGuid():N}.pdf");
        PrintComposer.RasterizeToFile(vec, path, 300, grayscale: false, saveInk: false);
        // Raw RGB at 300 dpi is ~26 MB per A4 page; mostly white text pages must compress far below that.
        Assert.True(new FileInfo(path).Length < 2_000_000, $"{new FileInfo(path).Length} bytes");
        using var ras = PdfDoc.Open(path);
        Assert.Equal(5, ras.PageCount);
        Assert.Empty(ras.PageText(0)); // image only
        Assert.Contains(ras.Render(2, 595, 842).Pixels, b => b < 100); // page 3 has its text drawn
    }

    [Theory]
    [InlineData(90, 0)]
    [InlineData(180, 0)]
    [InlineData(270, 0)]
    [InlineData(0, 100)]
    [InlineData(90, 100)]
    public void RotatedPage_TextLandsWhereViewerShowsIt(int rotate, int origin)
    {
        using var src = PdfDoc.Open(TestPdf.CreateFull(1, rotate, origin));
        var size = src.PageSize(0);
        var sheets = SheetLayout.Build(new PrintOptions { Fit = FitMode.Actual, Orientation = Orient.Auto }, 1, src.PageSize, A4, Full);
        using var outDoc = PrintComposer.Compose(src, sheets);
        Assert.Equal(size, outDoc.PageSize(0));
        // Compare ink position in the viewer's render of the source with the composed sheet.
        var a = src.Render(0, (int)size.Width, (int)size.Height);
        var b = outDoc.Render(0, (int)size.Width, (int)size.Height);
        int same = 0, ink = 0;
        for (int y = 0; y < a.Height; y += 3)
            for (int x = 0; x < a.Width; x += 3)
            {
                bool da = a.GetPixel(x, y).GetBrightness() < 0.5f, db = b.GetPixel(x, y).GetBrightness() < 0.5f;
                if (da) ink++;
                if (da && db) same++;
            }
        Assert.True(ink > 20 && same > ink * 0.8, $"ink {ink}, matching {same}");
    }

    [Fact]
    public void SaveAs_RoundTrips()
    {
        var (src, outDoc) = Compose(new PrintOptions(), 2);
        using (src) using (outDoc)
        {
            var path = Path.Combine(Path.GetTempPath(), $"pu-{Guid.NewGuid():N}.pdf");
            outDoc.SaveAs(path);
            using var back = PdfDoc.Open(path);
            Assert.Equal(2, back.PageCount);
            Assert.Contains("Hello page 2", back.PageText(1));
        }
    }

    static int CountDark(RenderedImage img, int x0, int y0, int x1, int y1)
    {
        int n = 0;
        for (int y = y0; y < y1; y += 2)
            for (int x = x0; x < x1; x += 2)
                if (img.GetPixel(x, y).GetBrightness() < 0.5f) n++;
        return n;
    }
}
