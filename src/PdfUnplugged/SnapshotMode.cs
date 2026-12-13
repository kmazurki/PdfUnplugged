// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace PdfUnplugged;

/// <summary>
/// Developer aid for checking the UI on machines without screen capture (CI, WSL):
/// PDFUNPLUGGED_SNAPSHOT=out.png runs the ';'-separated steps in PDFUNPLUGGED_STEPS,
/// saves an image of the focused window and exits. Inactive unless the variable is set.
/// </summary>
static class SnapshotMode
{
    public static string? Target => Environment.GetEnvironmentVariable("PDFUNPLUGGED_SNAPSHOT");

    public static async void Run(MainWindow main)
    {
        var target = Target!;
        await Task.Delay(1500);
        Window shot = main;
        foreach (var step in (Environment.GetEnvironmentVariable("PDFUNPLUGGED_STEPS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (cmd, arg) = step.Split(':', 2) is { Length: 2 } p ? (p[0], p[1]) : (step, "");
            try
            {
                var w = await main.RunSnapshotStep(cmd, arg);
                if (w != null) shot = w;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"SNAPSHOT STEP FAILED: {step}: {ex.GetType().Name}: {ex.Message}");
                Dispatcher.UIThread.Post(() => Environment.Exit(3));
                return;
            }
            await Task.Delay(1200);
        }
        Save(Topmost(shot), target);
        var me = System.Diagnostics.Process.GetCurrentProcess();
        Console.Error.WriteLine($"SNAPSHOT MEMORY: peak working set {me.PeakWorkingSet64 >> 20} MB, now {me.WorkingSet64 >> 20} MB, managed {GC.GetTotalMemory(false) >> 20} MB");
        App.Settings.Save(); // writes only when a test named its own file (PDFUNPLUGGED_SETTINGS)
        Dispatcher.UIThread.Post(() => Environment.Exit(0));
    }

    /// <summary>The newest dialog open on top of w (e.g. a message box), or w itself.</summary>
    static Window Topmost(Window w) => w.OwnedWindows.Count > 0 ? Topmost(w.OwnedWindows[^1]) : w;

    static void Save(Window w, string path)
    {
        double scale = w.RenderScaling;
        var size = new PixelSize((int)(w.Bounds.Width * scale), (int)(w.Bounds.Height * scale));
        using var rtb = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
        rtb.Render(w);
        using var fs = File.Create(path);
#pragma warning disable CS0618 // the replacement overload is not needed for a dev-only PNG
        rtb.Save(fs);
#pragma warning restore CS0618
    }
}
