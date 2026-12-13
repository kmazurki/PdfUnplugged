// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core.Printing;

/// <summary>
/// The settings the print dialog and the printer's own Properties dialog share. The print dialog hands
/// its choices to the driver dialog, and afterwards takes back only what the user changed there.
/// </summary>
public sealed record DriverSettings(DuplexMode Duplex, int Copies, bool Collate, bool Color, bool Landscape, string? PaperName, string? MediaType = null)
{
    public static DriverSettings FromOptions(PrintOptions o, string? paperName) =>
        new(o.Duplex, o.Copies, o.Collate, !o.Grayscale, o.Orientation == Orient.Landscape, paperName, o.MediaType);

    /// <summary>Applies what changed between <paramref name="before"/> and <paramref name="after"/> to
    /// <paramref name="o"/>. Returns the new paper name if the paper changed, else null.</summary>
    public static string? Apply(PrintOptions o, DriverSettings before, DriverSettings after)
    {
        if (after.Duplex != before.Duplex) o.Duplex = after.Duplex;
        if (after.Copies != before.Copies) o.Copies = Math.Max(1, after.Copies);
        if (after.Collate != before.Collate) o.Collate = after.Collate;
        if (after.Color != before.Color) o.Grayscale = !after.Color;
        if (after.MediaType != before.MediaType && !string.IsNullOrEmpty(after.MediaType)) o.MediaType = after.MediaType;
        if (after.Landscape != before.Landscape) o.Orientation = after.Landscape ? Orient.Landscape : Orient.Portrait;
        return after.PaperName != before.PaperName && !string.IsNullOrEmpty(after.PaperName) ? after.PaperName : null;
    }
}
