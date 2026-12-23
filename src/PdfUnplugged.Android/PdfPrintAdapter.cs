// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.OS;
using Android.Print;
using Android.Runtime;
using PdfUnplugged.Core;
using PdfUnplugged.Core.Printing;
using PdfUnplugged.Mobile.Logic;
using File = System.IO.File;
using Path = System.IO.Path;

namespace PdfUnplugged.Mobile;

/// <summary>
/// Feeds Android's print screen. Whenever the user picks another printer, paper or orientation there, the sheets are laid
/// out again for it; the pages Android asks for are then composed into a new PDF.
/// </summary>
sealed class PdfPrintAdapter(PdfDoc doc, string name, PrintOptions options, float margin, string tempFolder, Action finished) : PrintDocumentAdapter
{
    PrintPlan? _plan;
    (PaperSpec Paper, bool Landscape)? _laidOutFor;

    /// <summary>Android measures paper in thousandths of an inch.</summary>
    internal static float Points(int mils) => mils * 72 / 1000f;

    public override void OnLayout(PrintAttributes? oldAttributes, PrintAttributes? newAttributes, CancellationSignal? cancel,
        LayoutResultCallback? callback, Bundle? extras)
    {
        var media = newAttributes!.GetMediaSize() ?? PrintAttributes.MediaSize.IsoA4!;
        var least = newAttributes.MinMargins;
        var printer = PaperSpec.FromMedia(Points(media.WidthMils), Points(media.HeightMils), least == null ? default
            : new Margins(Points(least.LeftMils), Points(least.TopMils), Points(least.RightMils), Points(least.BottomMils)));
        var paper = new PaperSpec(printer.Size, new Margins(margin, margin, margin, margin)).WithPrinterMargins(printer.Margins);
        bool landscape = !media.IsPortrait;

        Task.Run(() =>
        {
            try
            {
                bool changed = _laidOutFor != (paper, landscape);
                if (changed) _plan = PrintPlan.Build(options, doc.PageCount, doc.PageSize, paper, landscape);
                _laidOutFor = (paper, landscape);
                if (cancel?.IsCanceled == true) { callback!.OnLayoutCancelled(); return; }
                if (_plan!.Sheets.Count == 0) { callback!.OnLayoutFailed(Application.Context.GetString(Resource.String.nothing_to_print)); return; }
                callback!.OnLayoutFinished(new PrintDocumentInfo.Builder(name).SetContentType(PrintContentType.Document)!
                    .SetPageCount(_plan.Sheets.Count)!.Build(), changed);
            }
            catch (Exception ex) { callback!.OnLayoutFailed(ex.Message); }
        });
    }

    public override void OnWrite(PageRange[]? pages, ParcelFileDescriptor? destination, CancellationSignal? cancel, WriteResultCallback? callback)
    {
        var plan = _plan!;
        var stop = new CancellationTokenSource();
        cancel?.SetOnCancelListener(new OnCancel(stop));
        Task.Run(() =>
        {
            var file = Path.Combine(tempFolder, $"print-{Guid.NewGuid():N}.pdf");
            try
            {
                var wanted = PrintPlan.Requested(pages!.Select(p => (p.Start, p.End)), plan.Sheets.Count);
                using (var composed = PrintComposer.Compose(doc, wanted.Select(i => plan.Sheets[i]).ToList()))
                {
                    for (int i = 0; i < wanted.Count; i++) composed.TurnPage(i, plan.Quarters[wanted[i]]);
                    // Colour changes need the pages as images; otherwise text and drawings stay sharp at any resolution.
                    if (options.PrintAsImage || options.Grayscale || options.SaveInk)
                        PrintComposer.RasterizeToFile(composed, file, options.PrintAsImage ? options.Dpi : 300, options.Grayscale, options.SaveInk, stop.Token);
                    else composed.SaveAs(file);
                }
                stop.Token.ThrowIfCancellationRequested();
                using (var from = File.OpenRead(file))
                using (var to = new OutputStreamInvoker(new ParcelFileDescriptor.AutoCloseOutputStream(destination)))
                    from.CopyTo(to, 1 << 17);
                callback!.OnWriteFinished(Ranges(wanted));
            }
            catch (System.OperationCanceledException) { callback!.OnWriteCancelled(); }
            catch (Exception ex) { callback!.OnWriteFailed(ex.Message); }
            finally { try { File.Delete(file); } catch (IOException) { } }
        });
    }

    /// <summary>Ascending sheet numbers as the shortest list of ranges.</summary>
    static PageRange[] Ranges(IReadOnlyList<int> sheets)
    {
        var ranges = new List<PageRange>();
        for (int i = 0, start = 0; i < sheets.Count; i++)
        {
            if (i + 1 < sheets.Count && sheets[i + 1] == sheets[i] + 1) continue;
            ranges.Add(new PageRange(sheets[start], sheets[i]));
            start = i + 1;
        }
        return [.. ranges];
    }

    public override void OnFinish() => finished();

    sealed class OnCancel(CancellationTokenSource stop) : Java.Lang.Object, CancellationSignal.IOnCancelListener
    {
        void CancellationSignal.IOnCancelListener.OnCancel() => stop.Cancel();
    }
}
