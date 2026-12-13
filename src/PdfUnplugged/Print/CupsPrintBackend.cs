// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Drawing;
using Avalonia.Controls;
using PdfUnplugged.Core.Printing;

namespace PdfUnplugged.Print;

/// <summary>macOS and Linux printing through CUPS command-line tools (lpstat, lpoptions, lp).</summary>
sealed class CupsPrintBackend : IPrintBackend
{
    // Most drivers cannot print the outermost ~4 mm; CUPS does not report it through the CLI.
    const float AssumedMargin = 12;
    static readonly HashSet<string> HandledByDialog = new(StringComparer.OrdinalIgnoreCase)
        { "PageSize", "PageRegion", "Duplex", "sides", "ColorModel", "print-color-mode", "Collate", "MediaType" };

    public IReadOnlyList<string> Printers()
    {
        var (ok, output) = Run("lpstat", "-e");
        if (!ok || string.IsNullOrWhiteSpace(output)) (_, output) = Run("lpstat", "-p");
        return Cups.ParsePrinters(output);
    }

    public string? DefaultPrinter() => Cups.ParseDefault(Run("lpstat", "-d").Output);

    IReadOnlyList<CupsOption> Options(string printer) => Cups.ParseOptions(Run("lpoptions", "-p", printer, "-l").Output);

    public PrinterCaps Caps(string printer)
    {
        var opts = Options(printer);
        var papers = new List<PaperInfo>();
        string? def = null;
        if (opts.FirstOrDefault(o => o.Key == "PageSize") is { } size)
        {
            foreach (var c in size.Choices)
                if (Cups.PaperSize(c) is { } s)
                    papers.Add(new PaperInfo(c, Pretty(c), new SizeF(Math.Min(s.Width, s.Height), Math.Max(s.Width, s.Height))));
            def = size.Default;
        }
        if (papers.Count == 0)
        {
            papers.Add(new PaperInfo("A4", "A4", new SizeF(595, 842)));
            papers.Add(new PaperInfo("Letter", "Letter", new SizeF(612, 792)));
            def = Units.Metric ? "A4" : "Letter";
        }
        bool duplex = opts.Any(o => (o.Key is "Duplex" or "sides") && o.Choices.Count > 1);
        bool color = opts.FirstOrDefault(o => o.Key == "ColorModel") is not { } cm || cm.Choices.Any(c => !c.Contains("Gray", StringComparison.OrdinalIgnoreCase) && !c.Contains("Mono", StringComparison.OrdinalIgnoreCase) && !c.Contains("Black", StringComparison.OrdinalIgnoreCase));
        var media = opts.FirstOrDefault(o => o.Key == "MediaType"); // the standard PPD paper-type option
        return new PrinterCaps(papers, def, duplex, color, (AssumedMargin, AssumedMargin, AssumedMargin, AssumedMargin),
            media?.Choices ?? [], media?.Default);
    }

    static string Pretty(string name)
    {
        // "iso_a4_210x297mm" → "A4 (210x297mm)", "na_letter_8.5x11in" → "Letter (8.5x11in)"
        var parts = name.Split('_');
        if (parts.Length >= 3)
        {
            var label = parts[1].Length <= 3 ? parts[1].ToUpperInvariant() : char.ToUpperInvariant(parts[1][0]) + parts[1][1..];
            return $"{label} ({parts[^1]})";
        }
        return name;
    }

    // Duplex, colour and paper are left to the print dialog (HandledByDialog), so nothing comes back changed.
    public async Task<DriverSettings?> ShowProperties(Window owner, string printer, DriverSettings current)
    {
        var opts = Options(printer).Where(o => !HandledByDialog.Contains(o.Key)).ToList();
        if (!App.Settings.DriverOptions.TryGetValue(printer, out var chosen))
            App.Settings.DriverOptions[printer] = chosen = new();
        var dlg = new DriverOptionsWindow(printer, opts, chosen);
        return await dlg.ShowDialog<bool>(owner) ? current : null;
    }

    public async Task Print(PrintRequest req)
    {
        var tmp = req.ReadyFile ?? Path.Combine(Path.GetTempPath(), $"pdfunplugged-{Guid.NewGuid():N}.pdf");
        try
        {
            if (req.ReadyFile == null) await Task.Run(() => req.Composed.SaveAs(tmp));
            if (App.Settings.DriverOptions.TryGetValue(req.Job.Printer, out var extra))
                foreach (var (k, v) in extra) req.Job.DriverOptions[k] = v;
            var (ok, output) = await Task.Run(() => Run("lp", Cups.LpArgs(req.Job, tmp)));
            if (!ok) throw new IOException($"The print system refused the job.\n\n{output.Trim()}");
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* lp has already copied it into the spool */ }
        }
    }

    static (bool Ok, string Output) Run(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["LC_ALL"] = "C"; // parse English output
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return (false, "timed out"); }
            return (p.ExitCode == 0, stdout.Result + stderr.Result);
        }
        catch (Exception ex)
        {
            return (false, ex is System.ComponentModel.Win32Exception ? $"'{file}' was not found. Is CUPS installed?" : ex.Message);
        }
    }
}
