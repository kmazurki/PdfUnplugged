using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using PdfUnplugged.Core;
using PdfUnplugged.Core.Printing;

namespace PdfUnplugged.Print;

/// <summary>Windows printing through the printer driver (GDI). PDFium draws vector output onto the printer DC.</summary>
[SupportedOSPlatform("windows")]
sealed class WindowsPrintBackend : IPrintBackend
{
    // One PrinterSettings per printer for the session, so driver Properties choices stick until the app closes.
    readonly Dictionary<string, PrinterSettings> _settings = new();

    PrinterSettings For(string printer)
    {
        lock (_settings)
        {
            if (!_settings.TryGetValue(printer, out var ps))
                _settings[printer] = ps = new PrinterSettings { PrinterName = printer };
            return ps;
        }
    }

    public IReadOnlyList<string> Printers() => PrinterSettings.InstalledPrinters.Cast<string>().ToList();

    public string? DefaultPrinter()
    {
        var ps = new PrinterSettings();
        return ps.IsValid ? ps.PrinterName : null;
    }

    public PrinterCaps Caps(string printer)
    {
        var ps = For(printer);
        var papers = new List<PaperInfo>();
        try
        {
            foreach (PaperSize p in ps.PaperSizes)
                if (p.Width > 0 && p.Height > 0)
                    papers.Add(new PaperInfo(p.PaperName, p.PaperName, new SizeF(Math.Min(p.Width, p.Height) * 0.72f, Math.Max(p.Width, p.Height) * 0.72f)));
        }
        catch (InvalidPrinterException) { }
        var dp = ps.DefaultPageSettings;
        (float, float, float, float) margins = (12, 12, 12, 12);
        try
        {
            var pa = dp.PrintableArea; // hundredths of an inch, portrait
            float pw = dp.PaperSize.Width, ph = dp.PaperSize.Height;
            margins = (pa.X * 0.72f, pa.Y * 0.72f, Math.Max(0, pw - pa.Right) * 0.72f, Math.Max(0, ph - pa.Bottom) * 0.72f);
        }
        catch { }
        bool duplex = false, color = true;
        try { duplex = ps.CanDuplex; color = ps.SupportsColor; } catch { }
        string? def = null;
        try { def = dp.PaperSize.PaperName; } catch { }
        return new PrinterCaps(papers, def, duplex, color, margins);
    }

    public Task<DriverSettings?> ShowProperties(Window owner, string printer, DriverSettings current)
    {
        var ps = For(printer);
        IntPtr hwnd = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (!OpenPrinter(printer, out var hPrinter, IntPtr.Zero)) return Task.FromResult<DriverSettings?>(null);
        IntPtr hDevMode = IntPtr.Zero, outBuf = IntPtr.Zero;
        try
        {
            lock (ps)
            {
                // Preload the driver dialog with what the print dialog shows now.
                try
                {
                    ps.Duplex = current.Duplex switch { DuplexMode.LongEdge => Duplex.Vertical, DuplexMode.ShortEdge => Duplex.Horizontal, _ => Duplex.Simplex };
                    ps.Copies = (short)Math.Clamp(current.Copies, 1, short.MaxValue);
                    ps.Collate = current.Collate;
                }
                catch (Exception) { /* a driver may reject a value; its own default stays */ }
                var pg = ps.DefaultPageSettings; // a fresh copy each time it is read
                pg.Color = current.Color;
                pg.Landscape = current.Landscape;
                if (ps.PaperSizes.Cast<PaperSize>().FirstOrDefault(x => x.PaperName == current.PaperName) is { } paper) pg.PaperSize = paper;
                hDevMode = ps.GetHdevmode(pg);
            }
            IntPtr inPtr = GlobalLock(hDevMode);
            int size = DocumentProperties(hwnd, hPrinter, printer, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) return Task.FromResult<DriverSettings?>(null);
            outBuf = Marshal.AllocHGlobal(size);
            int r = DocumentProperties(hwnd, hPrinter, printer, outBuf, inPtr, DM_IN_BUFFER | DM_IN_PROMPT | DM_OUT_BUFFER);
            GlobalUnlock(hDevMode);
            if (r != IDOK) return Task.FromResult<DriverSettings?>(null);
            lock (ps)
            {
                ps.SetHdevmode(outBuf); // keeps the driver's private settings for printing
                var pg = ps.DefaultPageSettings;
                string? paperName = null;
                try { paperName = pg.PaperSize.PaperName; } catch (Exception) { }
                return Task.FromResult<DriverSettings?>(new DriverSettings(
                    ps.Duplex switch { Duplex.Vertical => DuplexMode.LongEdge, Duplex.Horizontal => DuplexMode.ShortEdge, _ => DuplexMode.Off },
                    ps.Copies, ps.Collate, pg.Color, pg.Landscape, paperName));
            }
        }
        finally
        {
            if (hDevMode != IntPtr.Zero) GlobalFree(hDevMode);
            if (outBuf != IntPtr.Zero) Marshal.FreeHGlobal(outBuf);
            ClosePrinter(hPrinter);
        }
    }

    public Task Print(PrintRequest req) => Task.Run(() => PrintNow(req));

    void PrintNow(PrintRequest req)
    {
        var job = req.Job;
        var ps = (PrinterSettings)For(job.Printer).Clone();
        ps.Copies = (short)Math.Clamp(job.Copies, 1, short.MaxValue);
        ps.Collate = job.Collate;
        ps.Duplex = job.Duplex switch
        {
            DuplexMode.LongEdge => Duplex.Vertical,
            DuplexMode.ShortEdge => Duplex.Horizontal,
            _ => Duplex.Simplex,
        };
        if (Environment.GetEnvironmentVariable("PDFUNPLUGGED_PRINT_TO_FILE") is { Length: > 0 } toFile)
        {
            ps.PrintToFile = true;          // used by tests with "Microsoft Print to PDF"
            ps.PrintFileName = toFile;
        }

        var papers = ps.PaperSizes.Cast<PaperSize>().ToList();
        PaperSize? fixedPaper = job.Media == null ? null : papers.FirstOrDefault(p => p.PaperName == job.Media);
        bool raster = req.Options.PrintAsImage || req.Options.SaveInk;
        var composed = req.Composed;
        int index = 0;

        using var doc = new PrintDocument { PrinterSettings = ps, DocumentName = job.Title, PrintController = new StandardPrintController() };
        doc.DefaultPageSettings.Color = !job.Grayscale && ps.SupportsColor;
        if (fixedPaper != null) doc.DefaultPageSettings.PaperSize = fixedPaper;

        doc.QueryPageSettings += (_, e) =>
        {
            var sheet = req.Sheets[index];
            e.PageSettings.Landscape = sheet.Landscape;
            e.PageSettings.Color = !job.Grayscale && ps.SupportsColor;
            if (fixedPaper != null) e.PageSettings.PaperSize = fixedPaper;
            else if (Closest(papers, sheet.Size) is { } p) e.PageSettings.PaperSize = p; // paper (and tray) by PDF page size
        };
        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            var size = composed.PageSize(index);
            if (raster)
            {
                int dpi = Math.Clamp(req.Options.PrintAsImage ? req.Options.Dpi : 300, 72, 1200);
                int w = (int)Math.Round(size.Width / 72f * dpi), h = (int)Math.Round(size.Height / 72f * dpi);
                var img = composed.Render(index, w, h, job.Grayscale, forPrint: true);
                if (req.Options.SaveInk) ImageOps.SaveInk(img.Pixels);
                var pin = GCHandle.Alloc(img.Pixels, GCHandleType.Pinned);
                try
                {
                    using var bmp = new Bitmap(img.Width, img.Height, img.Stride, PixelFormat.Format32bppPArgb, pin.AddrOfPinnedObject());
                    // Graphics units are 1/100 inch with the origin at the printable area; the image covers the whole sheet.
                    g.DrawImage(bmp, new RectangleF(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY, size.Width / 0.72f, size.Height / 0.72f));
                }
                finally { pin.Free(); }
            }
            else
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    int dpiX = GetDeviceCaps(hdc, LOGPIXELSX), dpiY = GetDeviceCaps(hdc, LOGPIXELSY);
                    int offX = GetDeviceCaps(hdc, PHYSICALOFFSETX), offY = GetDeviceCaps(hdc, PHYSICALOFFSETY);
                    composed.RenderToDeviceContext(index, hdc, -offX, -offY,
                        (int)Math.Round(size.Width / 72f * dpiX), (int)Math.Round(size.Height / 72f * dpiY), job.Grayscale);
                }
                finally { g.ReleaseHdc(hdc); }
            }
            index++;
            e.HasMorePages = index < req.Sheets.Count;
        };
        try { doc.Print(); }
        catch (Exception ex) when (ex is InvalidPrinterException or System.ComponentModel.Win32Exception)
        {
            throw new IOException($"The printer \"{job.Printer}\" refused the job: {ex.Message}", ex);
        }
    }

    static PaperSize? Closest(List<PaperSize> papers, SizeF sheetPts)
    {
        float w = Math.Min(sheetPts.Width, sheetPts.Height) / 0.72f, h = Math.Max(sheetPts.Width, sheetPts.Height) / 0.72f;
        PaperSize? best = null;
        float bestErr = float.MaxValue;
        foreach (var p in papers)
        {
            if (p.Width <= 0 || p.Height <= 0) continue;
            float pw = Math.Min(p.Width, p.Height), ph = Math.Max(p.Width, p.Height);
            float err = Math.Abs(pw - w) + Math.Abs(ph - h);
            if (err < bestErr) { best = p; bestErr = err; }
        }
        return bestErr < 15 ? best : null; // within ~2 mm per side
    }

    const int DM_IN_BUFFER = 8, DM_IN_PROMPT = 4, DM_OUT_BUFFER = 2, IDOK = 1;
    const int LOGPIXELSX = 88, LOGPIXELSY = 90, PHYSICALOFFSETX = 112, PHYSICALOFFSETY = 113;

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool OpenPrinter(string name, out IntPtr hPrinter, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int DocumentProperties(IntPtr hwnd, IntPtr hPrinter, string deviceName, IntPtr devModeOutput, IntPtr devModeInput, int mode);

    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr hdc, int index);
}
