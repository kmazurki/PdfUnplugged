// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core.Printing;

/// <summary>Where the sheet turns over, as seen on the preview: along its left edge or its top edge.</summary>
public enum FlipSide { None, Left, Top }

public static class DuplexRules
{
    /// <summary>Landscape sheets turn over on the short edge, portrait ones on the long edge (both read like a book).</summary>
    public static DuplexMode DefaultEdge(bool landscape) => landscape ? DuplexMode.ShortEdge : DuplexMode.LongEdge;

    /// <summary>The long edge of a portrait sheet, and the short edge of a landscape one, are its left side.</summary>
    public static FlipSide FlipSideOf(bool landscape, DuplexMode edge) => edge switch
    {
        DuplexMode.Off => FlipSide.None,
        DuplexMode.LongEdge => landscape ? FlipSide.Top : FlipSide.Left,
        _ => landscape ? FlipSide.Left : FlipSide.Top,
    };
}
