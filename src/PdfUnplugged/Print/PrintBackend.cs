// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using Avalonia.Controls;
using PdfUnplugged.Core;
using PdfUnplugged.Core.Printing;

namespace PdfUnplugged.Print;

/// <summary>A paper size a printer offers. Size in points, portrait.</summary>
public sealed record PaperInfo(string Name, string Display, SizeF Size);

/// <summary>What the print dialog needs to know about a printer.</summary>
public sealed record PrinterCaps(
    IReadOnlyList<PaperInfo> Papers,
    string? DefaultPaper,
    bool CanDuplex,
    bool SupportsColor,
    /// <summary>Unprintable edge of the default paper in points: left, top, right, bottom.</summary>
    (float L, float T, float R, float B) HardMargins,
    /// <summary>Paper types the driver offers (Plain, Coated, Heavy…); empty when it lists none.</summary>
    IReadOnlyList<string>? MediaTypes = null,
    string? DefaultMediaType = null);

/// <summary>Everything needed to send one composed document to a printer.</summary>
/// <param name="ReadyFile">A finished PDF to send as is (CUPS raster jobs); the backend deletes it when done.</param>
public sealed record PrintRequest(PdfDoc Composed, IReadOnlyList<Sheet> Sheets, PrintJob Job, PrintOptions Options, string? ReadyFile = null);

public interface IPrintBackend
{
    IReadOnlyList<string> Printers();
    string? DefaultPrinter();
    PrinterCaps Caps(string printer);
    /// <summary>Shows the printer's own settings. Returns false if nothing changed.</summary>
    /// <summary>Shows the printer's own settings, preloaded with <paramref name="current"/>.
    /// Returns the settings as the user left them, or null if cancelled.</summary>
    Task<DriverSettings?> ShowProperties(Window owner, string printer, DriverSettings current);
    /// <summary>Sends the job; throws with a readable message on failure.</summary>
    Task Print(PrintRequest request);

    static IPrintBackend Create() =>
        OperatingSystem.IsWindows() ? new WindowsPrintBackend() : new CupsPrintBackend();
}

public static class Units
{
    public static bool Metric => System.Globalization.RegionInfo.CurrentRegion.IsMetric;
    public static string Name => Metric ? "mm" : "in";
    public static float ToUser(float points) => Metric ? points / 72f * 25.4f : points / 72f;
    public static float FromUser(float v) => Metric ? v / 25.4f * 72f : v * 72f;
    public static string Size(SizeF pts) => Metric
        ? $"{pts.Width / 72f * 25.4f:0} x {pts.Height / 72f * 25.4f:0} mm"
        : $"{pts.Width / 72f:0.##} x {pts.Height / 72f:0.##} in";
}
