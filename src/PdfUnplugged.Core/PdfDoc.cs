// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using System.Runtime.InteropServices;
using PDFiumCore;

namespace PdfUnplugged.Core;

public sealed class PdfOpenException(string message, bool needsPassword = false) : Exception(message)
{
    public bool NeedsPassword { get; } = needsPassword;
}

/// <summary>A search match: rectangles in PDF points, top-left page origin.</summary>
public sealed record SearchHit(int Page, RectangleF[] Rects);

/// <summary>A table-of-contents entry; <see cref="Page"/> is -1 when it has no target in this document.</summary>
public sealed record OutlineItem(string Title, int Page, IReadOnlyList<OutlineItem> Children);

public readonly record struct Bgra(byte B, byte G, byte R, byte A)
{
    public float GetBrightness() => (Math.Max(R, Math.Max(G, B)) + Math.Min(R, Math.Min(G, B))) / 510f;
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>A rendered page: 32-bit BGRA, premultiplied, opaque (white background).</summary>
public sealed record RenderedImage(int Width, int Height, int Stride, byte[] Pixels)
{
    public Bgra GetPixel(int x, int y)
    {
        int i = y * Stride + x * 4;
        return new Bgra(Pixels[i], Pixels[i + 1], Pixels[i + 2], Pixels[i + 3]);
    }
}

/// <summary>Byte order of rendered pixels. <see cref="Rgba"/> is what Android bitmaps hold; it is drawn without
/// sub-pixel (LCD) text, which shows coloured fringes on phone screens and when the phone is turned.</summary>
public enum PixelOrder { Bgra, Rgba }

/// <summary>Thin wrapper over PDFium. PDFium is not re-entrant, so every call holds one global lock.</summary>
public sealed class PdfDoc : IDisposable
{
    internal static readonly object Gate = new();
    static bool _initialised;

    internal const int FPDF_ANNOT = 0x01, FPDF_LCD_TEXT = 0x02, FPDF_GRAYSCALE = 0x08, FPDF_REVERSE_BYTE_ORDER = 0x10, FPDF_PRINTING = 0x800;
    internal const int FPDFBitmap_Gray = 1, FPDFBitmap_BGRA = 4;

    FpdfDocumentT? _doc;
    SizeF[] _sizes;
    string?[] _textCache;

    /// <summary>File the document came from; null for documents built in memory.</summary>
    public string? Path { get; }
    public int PageCount => _sizes.Length;

    internal PdfDoc(string? path, FpdfDocumentT doc)
    {
        Path = path;
        _doc = doc;
        _sizes = Array.Empty<SizeF>();
        _textCache = Array.Empty<string?>();
        RefreshSizes();
    }

    internal FpdfDocumentT Handle => _doc ?? throw new ObjectDisposedException(nameof(PdfDoc));

    void RefreshSizes()
    {
        int n = fpdfview.FPDF_GetPageCount(Handle);
        var sizes = new SizeF[Math.Max(0, n)];
        for (int i = 0; i < sizes.Length; i++)
        {
            double w = 0, h = 0;
            fpdfview.FPDF_GetPageSizeByIndex(Handle, i, ref w, ref h);
            sizes[i] = new SizeF((float)w, (float)h);
        }
        _sizes = sizes;
        _textCache = new string?[sizes.Length];
    }

    internal static void EnsureInit()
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
                    5 => "This PDF uses an unsupported security handler.",
                    _ => "The file could not be opened as a PDF.",
                });
            }
            if (fpdfview.FPDF_GetPageCount(doc) <= 0)
            {
                fpdfview.FPDF_CloseDocument(doc);
                throw new PdfOpenException("This PDF has no pages.");
            }
            return new PdfDoc(path, doc);
        }
    }

    /// <summary>Page size in points, as displayed (page rotation applied).</summary>
    public SizeF PageSize(int index) => _sizes[index];

    /// <summary>Renders the whole page scaled to pxWidth x pxHeight.</summary>
    public RenderedImage Render(int index, int pxWidth, int pxHeight, bool grayscale = false, bool forPrint = false)
        => RenderRegion(index, pxWidth, pxHeight, 0, 0, pxWidth, pxHeight, grayscale, forPrint);

    /// <summary>
    /// Renders part of a page. The full page is laid out at fullW x fullH pixels and the
    /// image (bmpW x bmpH) shows the window starting at (offX, offY) of that layout.
    /// </summary>
    public RenderedImage RenderRegion(int index, int fullW, int fullH, int offX, int offY, int bmpW, int bmpH,
        bool grayscale = false, bool forPrint = false)
    {
        bmpW = Math.Max(1, bmpW);
        bmpH = Math.Max(1, bmpH);
        int stride = bmpW * 4;
        var pixels = new byte[(long)stride * bmpH];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { RenderRegionInto(pin.AddrOfPinnedObject(), stride, index, fullW, fullH, offX, offY, bmpW, bmpH, grayscale, forPrint); }
        finally { pin.Free(); }
        if (grayscale) ImageOps.ToGray(pixels); // FPDF_GRAYSCALE does not cover every content type
        return new RenderedImage(bmpW, bmpH, stride, pixels);
    }

    /// <summary>Renders part of a page straight into caller-owned 32-bit memory (e.g. a locked bitmap): no extra copy.</summary>
    public void RenderRegionInto(IntPtr buffer, int stride, int index, int fullW, int fullH, int offX, int offY, int bmpW, int bmpH,
        bool grayscale = false, bool forPrint = false, PixelOrder order = PixelOrder.Bgra)
    {
        lock (Gate)
        {
            var pb = fpdfview.FPDFBitmapCreateEx(bmpW, bmpH, FPDFBitmap_BGRA, buffer, stride);
            try
            {
                fpdfview.FPDFBitmapFillRect(pb, 0, 0, bmpW, bmpH, 0xFFFFFFFF);
                var page = fpdfview.FPDF_LoadPage(Handle, index);
                try
                {
                    int flags = FPDF_ANNOT | (grayscale ? FPDF_GRAYSCALE : 0)
                        | (order == PixelOrder.Rgba ? FPDF_REVERSE_BYTE_ORDER : 0)
                        | (forPrint ? FPDF_PRINTING : order == PixelOrder.Bgra ? FPDF_LCD_TEXT : 0);
                    fpdfview.FPDF_RenderPageBitmap(pb, page, -offX, -offY, Math.Max(1, fullW), Math.Max(1, fullH), 0, flags);
                }
                finally { fpdfview.FPDF_ClosePage(page); }
            }
            finally { fpdfview.FPDFBitmapDestroy(pb); }
        }
    }

    /// <summary>The document's table of contents (bookmarks), or an empty list. Cached.</summary>
    public IReadOnlyList<OutlineItem> Outline() => _outline ??= ReadOutline();

    IReadOnlyList<OutlineItem>? _outline;

    IReadOnlyList<OutlineItem> ReadOutline()
    {
        lock (Gate)
        {
            var seen = new HashSet<IntPtr>(); // malformed files can loop
            List<OutlineItem> Level(FpdfBookmarkT? parent, int depth)
            {
                var items = new List<OutlineItem>();
                if (depth > 32) return items;
                for (var b = fpdf_doc.FPDFBookmarkGetFirstChild(Handle, parent); b != null && b.__Instance != IntPtr.Zero && items.Count < 10_000;
                     b = fpdf_doc.FPDFBookmarkGetNextSibling(Handle, b))
                {
                    if (!seen.Add(b.__Instance)) break;
                    items.Add(new OutlineItem(Title(b), Target(b), Level(b, depth + 1)));
                }
                return items;
            }
            return Level(null, 0);
        }
    }

    string Title(FpdfBookmarkT b)
    {
        uint bytes = (uint)fpdf_doc.FPDFBookmarkGetTitle(b, IntPtr.Zero, 0);
        if (bytes <= 2) return "";
        var buf = Marshal.AllocHGlobal((int)bytes);
        try
        {
            fpdf_doc.FPDFBookmarkGetTitle(b, buf, bytes);
            return Marshal.PtrToStringUni(buf, (int)bytes / 2 - 1).Trim();
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    int Target(FpdfBookmarkT b)
    {
        var dest = fpdf_doc.FPDFBookmarkGetDest(Handle, b);
        if (dest == null || dest.__Instance == IntPtr.Zero)
        {
            var action = fpdf_doc.FPDFBookmarkGetAction(b);
            if (action != null && action.__Instance != IntPtr.Zero) dest = fpdf_doc.FPDFActionGetDest(Handle, action);
        }
        return dest == null || dest.__Instance == IntPtr.Zero ? -1 : fpdf_doc.FPDFDestGetDestPageIndex(Handle, dest);
    }

    /// <summary>Plain text of a page (cached).</summary>
    public string PageText(int index)
    {
        if (_textCache[index] is { } cached) return cached;
        lock (Gate)
        {
            var page = fpdfview.FPDF_LoadPage(Handle, index);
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

    /// <summary>The characters of a page and where they are, for selecting text. Not cached: see <see cref="PageCharsCache"/>.</summary>
    public PageChars Chars(int index)
    {
        lock (Gate)
        {
            var page = fpdfview.FPDF_LoadPage(Handle, index);
            var tp = fpdf_text.FPDFTextLoadPage(page);
            try
            {
                // Where three points of PDF user space land on the displayed page gives the way there for all others.
                const int K = 64;
                const double Far = 1000;
                int w = (int)Math.Round(_sizes[index].Width * K), h = (int)Math.Round(_sizes[index].Height * K);
                (double X, double Y) ToView(double x, double y)
                {
                    int dx = 0, dy = 0;
                    fpdfview.FPDF_PageToDevice(page, 0, 0, w, h, 0, x, y, ref dx, ref dy);
                    return (dx / (double)K, dy / (double)K);
                }
                var o = ToView(0, 0);
                var px = ToView(Far, 0);
                var py = ToView(0, Far);
                PointF Map(double x, double y) => new(
                    (float)(o.X + (px.X - o.X) * x / Far + (py.X - o.X) * y / Far),
                    (float)(o.Y + (px.Y - o.Y) * x / Far + (py.Y - o.Y) * y / Far));

                int n = Math.Max(0, fpdf_text.FPDFTextCountChars(tp));
                var chars = new List<PageChar>(n);
                using var r = new FS_RECTF_();
                for (int i = 0; i < n; i++)
                {
                    int code = (int)fpdf_text.FPDFTextGetUnicode(tp, i);
                    if (code == 0xFFFE || fpdf_text.FPDFTextIsHyphen(tp, i) == 1) code = PageChars.LineEndHyphen;
                    var box = RectangleF.Empty;
                    if (code is not ('\r' or '\n') && fpdf_text.FPDFTextGetLooseCharBox(tp, i, r) != 0)
                    {
                        PointF a = Map(r.Left, r.Top), b = Map(r.Right, r.Bottom);
                        box = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                    }
                    // Windows builds report a character beyond 16 bits as its two halves.
                    if (code is >= 0xDC00 and <= 0xDFFF && chars.Count > 0 && chars[^1].Code is >= 0xD800 and <= 0xDBFF)
                        chars[^1] = chars[^1] with { Code = char.ConvertToUtf32((char)chars[^1].Code, (char)code) };
                    else chars.Add(new PageChar(code, box));
                }
                return new PageChars(chars);
            }
            finally
            {
                fpdf_text.FPDFTextClosePage(tp);
                fpdfview.FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>The text between two places, or null when it is longer than <paramref name="maxLength"/>.</summary>
    public string? TextBetween(TextPlace start, TextPlace end, int maxLength = int.MaxValue, CancellationToken ct = default)
    {
        var text = new System.Text.StringBuilder();
        for (int p = start.Page; p <= Math.Min(end.Page, PageCount - 1); p++)
        {
            ct.ThrowIfCancellationRequested();
            var chars = Chars(p);
            if (p > start.Page) text.Append(Environment.NewLine);
            text.Append(chars.Text(p == start.Page ? start.Index : 0, p == end.Page ? end.Index : chars.Count));
            if (text.Length > maxLength) return null;
        }
        return text.ToString();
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
            var matches = TextMatcher.Find(text, query, cmp); // spans line breaks and line-end hyphens
            if (matches.Count == 0) continue;

            lock (Gate)
            {
                var page = fpdfview.FPDF_LoadPage(Handle, p);
                var tp = fpdf_text.FPDFTextLoadPage(page);
                try
                {
                    // PDFium maps PDF user space (bottom-up, any origin, /Rotate) to the displayed page.
                    // It returns whole device units, so map onto a 64x canvas and scale back for sub-point accuracy.
                    const int K = 64;
                    int w = (int)Math.Round(_sizes[p].Width * K), h = (int)Math.Round(_sizes[p].Height * K);
                    PointF ToView(double x, double y)
                    {
                        int dx = 0, dy = 0;
                        fpdfview.FPDF_PageToDevice(page, 0, 0, w, h, 0, x, y, ref dx, ref dy);
                        return new PointF(dx / (float)K, dy / (float)K);
                    }
                    foreach (var (s, len) in matches)
                    {
                        int rc = fpdf_text.FPDFTextCountRects(tp, s, len);
                        var rects = new RectangleF[Math.Max(0, rc)];
                        for (int r = 0; r < rc; r++)
                        {
                            double l = 0, t = 0, rr = 0, b = 0;
                            fpdf_text.FPDFTextGetRect(tp, r, ref l, ref t, ref rr, ref b);
                            var a = ToView(l, t);
                            var c = ToView(rr, b);
                            rects[r] = RectangleF.FromLTRB(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), Math.Max(a.X, c.X), Math.Max(a.Y, c.Y));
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

    // ---------------------------------------------------------------- Windows printing

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    static extern void FPDF_RenderPage(IntPtr dc, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    /// <summary>
    /// Windows only: draws a page straight onto a device context (a printer), so text and vector
    /// art stay vector. Coordinates are device pixels.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void RenderToDeviceContext(int index, IntPtr hdc, int x, int y, int width, int height, bool grayscale)
    {
        lock (Gate)
        {
            var page = fpdfview.FPDF_LoadPage(Handle, index);
            try
            {
                FPDF_RenderPage(hdc, page.__Instance, x, y, width, height, 0, FPDF_ANNOT | FPDF_PRINTING | (grayscale ? FPDF_GRAYSCALE : 0));
            }
            finally { fpdfview.FPDF_ClosePage(page); }
        }
    }

    /// <summary>Turns a page clockwise by quarter turns, on top of any rotation it already has.</summary>
    public void TurnPage(int index, int quarters)
    {
        if (quarters % 4 == 0) return;
        lock (Gate)
        {
            var page = fpdfview.FPDF_LoadPage(Handle, index);
            try { fpdf_edit.FPDFPageSetRotation(page, ((fpdf_edit.FPDFPageGetRotation(page) + quarters) % 4 + 4) % 4); }
            finally { fpdfview.FPDF_ClosePage(page); }
            RefreshSizes();
        }
    }

    // ---------------------------------------------------------------- saving

    [StructLayout(LayoutKind.Sequential)]
    struct FileWrite
    {
        public int Version;
        public IntPtr WriteBlock;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int WriteBlockFn(IntPtr self, IntPtr data, uint size);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    static extern int FPDF_SaveAsCopy(IntPtr document, ref FileWrite fileWrite, uint flags);

    /// <summary>Writes the document to <paramref name="path"/>.</summary>
    public void SaveAs(string path)
    {
        using var fs = File.Create(path);
        var buffer = new byte[64 * 1024];
        Exception? failure = null;
        WriteBlockFn fn = (_, data, size) =>
        {
            try
            {
                long left = size, offset = 0;
                while (left > 0)
                {
                    int chunk = (int)Math.Min(left, buffer.Length);
                    Marshal.Copy(data + (nint)offset, buffer, 0, chunk);
                    fs.Write(buffer, 0, chunk);
                    left -= chunk;
                    offset += chunk;
                }
                return 1;
            }
            catch (Exception ex) { failure = ex; return 0; }
        };
        var fw = new FileWrite { Version = 1, WriteBlock = Marshal.GetFunctionPointerForDelegate(fn) };
        int ok;
        lock (Gate) ok = FPDF_SaveAsCopy(Handle.__Instance, ref fw, 0);
        GC.KeepAlive(fn);
        if (failure != null) throw new IOException("Could not write the PDF.", failure);
        if (ok == 0) throw new IOException("PDFium could not save the document.");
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

public static class ImageOps
{
    /// <summary>In-place BGRA → luminance gray.</summary>
    public static void ToGray(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            byte y = (byte)((bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8);
            bgra[i] = bgra[i + 1] = bgra[i + 2] = y;
        }
    }

    /// <summary>In-place "save ink": pulls every colour 55% of the way towards white.</summary>
    public static void SaveInk(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
            for (int c = 0; c < 3; c++)
                bgra[i + c] = (byte)(255 - (255 - bgra[i + c]) * 45 / 100);
    }
}
