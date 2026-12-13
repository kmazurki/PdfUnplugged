using System.Drawing;
using System.Drawing.Imaging;
using PDFiumCore;

namespace PdfUnplugged.Core;

public sealed class PdfOpenException(string message, bool needsPassword = false) : Exception(message)
{
    public bool NeedsPassword { get; } = needsPassword;
}

/// <summary>A search match: rectangles in PDF points, top-left page origin.</summary>
public sealed record SearchHit(int Page, RectangleF[] Rects);

/// <summary>Thin, thread-safe wrapper over PDFium. PDFium is not re-entrant, so every call holds one global lock.</summary>
public sealed class PdfDoc : IDisposable
{
    static readonly object Gate = new();
    static bool _initialised;

    const int FPDF_ANNOT = 0x01, FPDF_LCD_TEXT = 0x02, FPDF_GRAYSCALE = 0x08, FPDF_PRINTING = 0x800;
    const int FPDFBitmap_BGRA = 4;

    FpdfDocumentT? _doc;
    readonly SizeF[] _sizes;
    readonly string?[] _textCache;

    public string Path { get; }
    public int PageCount => _sizes.Length;

    PdfDoc(string path, FpdfDocumentT doc, SizeF[] sizes)
    {
        Path = path;
        _doc = doc;
        _sizes = sizes;
        _textCache = new string?[sizes.Length];
    }

    static void EnsureInit()
    {
        if (_initialised) return;
        fpdfview.FPDF_InitLibrary();
        _initialised = true;
    }

    public static PdfDoc Open(string path, string? password = null)
    {
        if (!File.Exists(path)) throw new PdfOpenException($"File not found:\n{path}");
        lock (Gate)
        {
            EnsureInit();
            var doc = fpdfview.FPDF_LoadDocument(path, password);
            if (doc == null || doc.__Instance == IntPtr.Zero)
            {
                ulong err = fpdfview.FPDF_GetLastError();
                if (err == 4)
                    throw new PdfOpenException(password == null ? "This PDF is password protected." : "Wrong password.", needsPassword: true);
                throw new PdfOpenException(err switch
                {
                    2 => "The file could not be found or opened.",
                    3 => "This is not a PDF file, or the file is damaged.",
                    4 => "This PDF is password protected.",
                    5 => "This PDF uses an unsupported security handler.",
                    _ => "The file could not be opened as a PDF.",
                });
            }
            int n = fpdfview.FPDF_GetPageCount(doc);
            if (n <= 0)
            {
                fpdfview.FPDF_CloseDocument(doc);
                throw new PdfOpenException("This PDF has no pages.");
            }
            var sizes = new SizeF[n];
            for (int i = 0; i < n; i++)
            {
                double w = 0, h = 0;
                fpdfview.FPDF_GetPageSizeByIndex(doc, i, ref w, ref h);
                sizes[i] = new SizeF((float)w, (float)h);
            }
            return new PdfDoc(path, doc, sizes);
        }
    }

    /// <summary>Page size in points, as displayed (page rotation applied).</summary>
    public SizeF PageSize(int index) => _sizes[index];

    /// <summary>Renders the whole page scaled to pxWidth x pxHeight.</summary>
    public Bitmap Render(int index, int pxWidth, int pxHeight, bool grayscale = false, bool forPrint = false)
        => RenderRegion(index, pxWidth, pxHeight, 0, 0, pxWidth, pxHeight, grayscale, forPrint);

    /// <summary>
    /// Renders part of a page. The full page is laid out at fullW x fullH pixels and the
    /// bitmap (bmpW x bmpH) shows the window starting at (offX, offY) of that layout.
    /// </summary>
    public Bitmap RenderRegion(int index, int fullW, int fullH, int offX, int offY, int bmpW, int bmpH,
        bool grayscale = false, bool forPrint = false)
    {
        bmpW = Math.Max(1, bmpW);
        bmpH = Math.Max(1, bmpH);
        var bmp = new Bitmap(bmpW, bmpH, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, bmpW, bmpH), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            lock (Gate)
            {
                var doc = _doc ?? throw new ObjectDisposedException(nameof(PdfDoc));
                var pb = fpdfview.FPDFBitmapCreateEx(bmpW, bmpH, FPDFBitmap_BGRA, data.Scan0, data.Stride);
                try
                {
                    fpdfview.FPDFBitmapFillRect(pb, 0, 0, bmpW, bmpH, 0xFFFFFFFF);
                    var page = fpdfview.FPDF_LoadPage(doc, index);
                    try
                    {
                        int flags = FPDF_ANNOT | (grayscale ? FPDF_GRAYSCALE : 0) | (forPrint ? FPDF_PRINTING : FPDF_LCD_TEXT);
                        fpdfview.FPDF_RenderPageBitmap(pb, page, -offX, -offY, Math.Max(1, fullW), Math.Max(1, fullH), 0, flags);
                    }
                    finally { fpdfview.FPDF_ClosePage(page); }
                }
                finally { fpdfview.FPDFBitmapDestroy(pb); }
            }
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    /// <summary>Plain text of a page (cached).</summary>
    public string PageText(int index)
    {
        if (_textCache[index] is { } cached) return cached;
        lock (Gate)
        {
            var doc = _doc ?? throw new ObjectDisposedException(nameof(PdfDoc));
            var page = fpdfview.FPDF_LoadPage(doc, index);
            var tp = fpdf_text.FPDFTextLoadPage(page);
            try
            {
                int n = fpdf_text.FPDFTextCountChars(tp);
                string text = "";
                if (n > 0)
                {
                    var buf = new ushort[n + 1];
                    fpdf_text.FPDFTextGetText(tp, 0, n, ref buf[0]);
                    var chars = new char[n];
                    for (int i = 0; i < n; i++) chars[i] = (char)buf[i];
                    text = new string(chars);
                }
                return _textCache[index] = text;
            }
            finally
            {
                fpdf_text.FPDFTextClosePage(tp);
                fpdfview.FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>Finds every occurrence of <paramref name="query"/> in the document.</summary>
    public IReadOnlyList<SearchHit> Find(string query, bool matchCase, CancellationToken ct = default)
    {
        var hits = new List<SearchHit>();
        if (string.IsNullOrEmpty(query)) return hits;
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (int p = 0; p < PageCount; p++)
        {
            ct.ThrowIfCancellationRequested();
            string text = PageText(p);
            var starts = new List<int>();
            for (int at = text.IndexOf(query, cmp); at >= 0; at = text.IndexOf(query, at + query.Length, cmp))
                starts.Add(at);
            if (starts.Count == 0) continue;

            lock (Gate)
            {
                var doc = _doc ?? throw new ObjectDisposedException(nameof(PdfDoc));
                var page = fpdfview.FPDF_LoadPage(doc, p);
                var tp = fpdf_text.FPDFTextLoadPage(page);
                try
                {
                    float pageH = _sizes[p].Height;
                    foreach (int s in starts)
                    {
                        int rc = fpdf_text.FPDFTextCountRects(tp, s, query.Length);
                        var rects = new RectangleF[Math.Max(0, rc)];
                        for (int r = 0; r < rc; r++)
                        {
                            double l = 0, t = 0, rr = 0, b = 0;
                            fpdf_text.FPDFTextGetRect(tp, r, ref l, ref t, ref rr, ref b);
                            // PDF space is bottom-up; flip to top-left origin.
                            rects[r] = RectangleF.FromLTRB((float)l, pageH - (float)t, (float)rr, pageH - (float)b);
                        }
                        hits.Add(new SearchHit(p, rects));
                    }
                }
                finally
                {
                    fpdf_text.FPDFTextClosePage(tp);
                    fpdfview.FPDF_ClosePage(page);
                }
            }
        }
        return hits;
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_doc != null) fpdfview.FPDF_CloseDocument(_doc);
            _doc = null;
        }
    }
}
