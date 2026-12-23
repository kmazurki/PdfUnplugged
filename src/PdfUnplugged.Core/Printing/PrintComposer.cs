// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using System.Runtime.InteropServices;
using PDFiumCore;

namespace PdfUnplugged.Core.Printing;

/// <summary>
/// Turns laid-out sheets into a new PDF, one page per sheet side. Source pages are embedded as
/// vector form XObjects, so the result prints as sharply as the original.
/// </summary>
public static class PrintComposer
{
    public static PdfDoc Compose(PdfDoc src, IReadOnlyList<Sheet> sheets)
    {
        lock (PdfDoc.Gate)
        {
            PdfDoc.EnsureInit();
            var dst = fpdf_edit.FPDF_CreateNewDocument();
            var xobjects = new Dictionary<int, FpdfXobjectT>();
            try
            {
                for (int si = 0; si < sheets.Count; si++)
                {
                    var sheet = sheets[si];
                    float H = sheet.Size.Height;
                    var page = fpdf_edit.FPDFPageNew(dst, si, sheet.Size.Width, sheet.Size.Height);
                    try
                    {
                        bool clip = false;
                        foreach (var it in sheet.Items)
                        {
                            if (it.Page < 0) continue;
                            if (!xobjects.TryGetValue(it.Page, out var xo))
                                xobjects[it.Page] = xo = fpdf_ppo.FPDF_NewXObjectFromPage(dst, src.Handle, it.Page);
                            var obj = fpdf_ppo.FPDF_NewFormObjectFromXObject(xo);

                            // The XObject already carries the page's /Rotate (verified by RotatedPage_* tests)
                            // and its media box origin: no extra transform needed.
                            // Scale + place: SourceClip (top-left coords on the displayed page) → Dest (top-left coords on the sheet).
                            var ps = src.PageSize(it.Page);
                            var sc = it.SourceClip;
                            var d = it.Dest;
                            float s = d.Width / sc.Width;
                            fpdf_edit.FPDFPageObjTransform(obj, s, 0, 0, s, d.X - sc.X * s, H - d.Y - (ps.Height - sc.Y) * s);
                            fpdf_edit.FPDFPageInsertObject(page, obj);

                            if (it.Border) AddRect(page, d, H, 0.75f);
                            if (it.Label != null) AddText(dst, page, it.Label, d.X + 4, H - d.Bottom + 4, 7);
                            bool partial = sc.Width < ps.Width - 0.5f || sc.Height < ps.Height - 0.5f;
                            clip |= partial;
                        }
                        foreach (var (a, b) in sheet.Lines) AddLine(page, a, b, H, 0.5f);
                        fpdf_edit.FPDFPageGenerateContent(page);

                        if (clip)
                        {
                            // Posters: hide the parts of the page outside this tile.
                            var d = sheet.Items[0].Dest;
                            var cp = fpdf_transformpage.FPDF_CreateClipPath(d.Left, H - d.Bottom, d.Right, H - d.Top);
                            fpdf_transformpage.FPDFPageInsertClipPath(page, cp);
                            fpdf_transformpage.FPDF_DestroyClipPath(cp);
                        }
                    }
                    finally { fpdfview.FPDF_ClosePage(page); }
                }
            }
            finally
            {
                foreach (var xo in xobjects.Values) fpdf_ppo.FPDF_CloseXObject(xo);
            }
            return new PdfDoc(null, dst);
        }
    }

    static void AddRect(FpdfPageT page, RectangleF r, float H, float width)
    {
        var p = fpdf_edit.FPDFPageObjCreateNewRect(r.X, H - r.Bottom, r.Width, r.Height);
        Stroke(page, p, width);
    }

    static void AddLine(FpdfPageT page, PointF a, PointF b, float H, float width)
    {
        var p = fpdf_edit.FPDFPageObjCreateNewPath(a.X, H - a.Y);
        fpdf_edit.FPDFPathLineTo(p, b.X, H - b.Y);
        Stroke(page, p, width);
    }

    static void Stroke(FpdfPageT page, FpdfPageobjectT p, float width)
    {
        fpdf_edit.FPDFPageObjSetStrokeColor(p, 0, 0, 0, 255);
        fpdf_edit.FPDFPageObjSetStrokeWidth(p, width);
        fpdf_edit.FPDFPathSetDrawMode(p, 0, 1);
        fpdf_edit.FPDFPageInsertObject(page, p);
    }

    static void AddText(FpdfDocumentT doc, FpdfPageT page, string text, float x, float yFromBottom, float size)
    {
        var t = fpdf_edit.FPDFPageObjNewTextObj(doc, "Helvetica", size);
        var buf = text.Select(c => (ushort)c).Append((ushort)0).ToArray();
        fpdf_edit.FPDFTextSetText(t, ref buf[0]);
        fpdf_edit.FPDFPageObjSetFillColor(t, 0, 0, 0, 255);
        fpdf_edit.FPDFPageObjTransform(t, 1, 0, 0, 1, x, yFromBottom);
        fpdf_edit.FPDFPageInsertObject(page, t);
    }

    /// <summary>
    /// Writes <paramref name="composed"/> as an image-only PDF to <paramref name="path"/>, one page at a time:
    /// each page is rendered, compressed (zlib) and written before the next, so memory holds a single page.
    /// Used where the job must travel as a file (CUPS) with grayscale / save-ink / print-as-image applied.
    /// </summary>
    public static void RasterizeToFile(PdfDoc composed, string path, int dpi, bool grayscale, bool saveInk,
        CancellationToken ct = default)
    {
        dpi = Math.Clamp(dpi, 36, 1200);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string F(float v) => v.ToString("0.###", inv);
        var offsets = new SortedDictionary<int, long>();
        var kids = new List<int>();
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        void Raw(string text) { var b = System.Text.Encoding.ASCII.GetBytes(text); file.Write(b); }
        void Obj(int n, string body) { offsets[n] = file.Position; Raw($"{n} 0 obj\n{body}\nendobj\n"); }

        Raw("%PDF-1.4\n%");
        file.Write([0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']); // marks the file as binary for transfer tools
        Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        int next = 3;
        for (int i = 0; i < composed.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            var size = composed.PageSize(i);
            int w = Math.Max(1, (int)Math.Round(size.Width * dpi / 72f)), h = Math.Max(1, (int)Math.Round(size.Height * dpi / 72f));
            var img = composed.Render(i, w, h, grayscale, forPrint: true);
            if (saveInk) ImageOps.SaveInk(img.Pixels);

            // BGRA rows → DeviceGray (one byte) or DeviceRGB (three), zlib-compressed.
            var packed = new MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            {
                var row = new byte[w * (grayscale ? 1 : 3)];
                for (int y = 0; y < h; y++)
                {
                    int src = y * img.Stride;
                    if (grayscale)
                        for (int x = 0; x < w; x++) row[x] = img.Pixels[src + x * 4];
                    else
                        for (int x = 0; x < w; x++)
                        {
                            row[x * 3] = img.Pixels[src + x * 4 + 2];
                            row[x * 3 + 1] = img.Pixels[src + x * 4 + 1];
                            row[x * 3 + 2] = img.Pixels[src + x * 4];
                        }
                    z.Write(row);
                }
            }
            img = null;

            int imageObj = next++, contentObj = next++, pageObj = next++;
            offsets[imageObj] = file.Position;
            Raw($"{imageObj} 0 obj\n<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /{(grayscale ? "DeviceGray" : "DeviceRGB")} " +
                $"/BitsPerComponent 8 /Filter /FlateDecode /Length {packed.Length} >>\nstream\n");
            packed.Position = 0;
            packed.CopyTo(file);
            Raw("\nendstream\nendobj\n");
            string content = $"q {F(size.Width)} 0 0 {F(size.Height)} 0 0 cm /Im0 Do Q";
            Obj(contentObj, $"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
            Obj(pageObj, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(size.Width)} {F(size.Height)}] " +
                $"/Resources << /XObject << /Im0 {imageObj} 0 R >> >> /Contents {contentObj} 0 R >>");
            kids.Add(pageObj);
        }
        Obj(2, $"<< /Type /Pages /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] /Count {kids.Count} >>");

        long xref = file.Position;
        Raw($"xref\n0 {next}\n0000000000 65535 f \n");
        for (int n = 1; n < next; n++) Raw($"{offsets[n]:D10} 00000 n \n");
        Raw($"trailer\n<< /Size {next} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
