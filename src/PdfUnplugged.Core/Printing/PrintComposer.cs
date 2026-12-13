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
    /// Image-only copy of <paramref name="composed"/> at <paramref name="dpi"/>, optionally gray and
    /// lightened. Used for "Print as image", "Save ink/toner" and printers that ignore color settings.
    /// </summary>
    public static PdfDoc Rasterize(PdfDoc composed, int dpi, bool grayscale, bool saveInk)
    {
        dpi = Math.Clamp(dpi, 36, 1200);
        FpdfDocumentT dst;
        lock (PdfDoc.Gate)
        {
            PdfDoc.EnsureInit();
            dst = fpdf_edit.FPDF_CreateNewDocument();
        }
        for (int i = 0; i < composed.PageCount; i++)
        {
            var size = composed.PageSize(i);
            int w = Math.Max(1, (int)Math.Round(size.Width * dpi / 72f)), h = Math.Max(1, (int)Math.Round(size.Height * dpi / 72f));
            var img = composed.Render(i, w, h, grayscale, forPrint: true);
            if (saveInk) ImageOps.SaveInk(img.Pixels);

            lock (PdfDoc.Gate)
            {
                // Gray pages are stored as 8-bit images: a quarter of the size.
                byte[] data;
                int format, stride;
                if (grayscale)
                {
                    stride = (w + 3) & ~3;
                    data = new byte[stride * h];
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            data[y * stride + x] = img.Pixels[y * img.Stride + x * 4];
                    format = PdfDoc.FPDFBitmap_Gray;
                }
                else
                {
                    data = img.Pixels;
                    stride = img.Stride;
                    format = PdfDoc.FPDFBitmap_BGRA;
                }
                var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                try
                {
                    var bmp = fpdfview.FPDFBitmapCreateEx(w, h, format, pin.AddrOfPinnedObject(), stride);
                    var page = fpdf_edit.FPDFPageNew(dst, i, size.Width, size.Height);
                    var obj = fpdf_edit.FPDFPageObjNewImageObj(dst);
                    fpdf_edit.FPDFImageObjSetBitmap(null, 0, obj, bmp);
                    fpdf_edit.FPDFImageObjSetMatrix(obj, size.Width, 0, 0, size.Height, 0, 0);
                    fpdf_edit.FPDFPageInsertObject(page, obj);
                    fpdf_edit.FPDFPageGenerateContent(page);
                    fpdfview.FPDF_ClosePage(page);
                    fpdfview.FPDFBitmapDestroy(bmp);
                }
                finally { pin.Free(); }
            }
        }
        lock (PdfDoc.Gate) return new PdfDoc(null, dst);
    }
}
