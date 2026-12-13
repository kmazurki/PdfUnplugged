// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core.Printing;

public enum PageScope { All, Current, Range }
public enum PageSubset { All, Odd, Even }
public enum SizingMode { Size, Poster, Multiple, Booklet }
public enum FitMode { Fit, Actual, ShrinkOversized, Custom }
public enum Orient { Auto, Portrait, Landscape }
public enum MultiOrder { Horizontal, HorizontalReversed, Vertical, VerticalReversed }
public enum BookletSubset { BothSides, FrontOnly, BackOnly }
public enum DuplexMode { Off, LongEdge, ShortEdge }

/// <summary>Everything the print dialog can set. Lengths are PDF points (1/72 in).</summary>
public sealed class PrintOptions
{
    public string? PrinterName { get; set; }
    public int Copies { get; set; } = 1;
    public bool Collate { get; set; } = true;
    public bool Grayscale { get; set; }
    public bool SaveInk { get; set; }

    public PageScope Scope { get; set; } = PageScope.All;
    public string RangeText { get; set; } = "";
    /// <summary>0-based index of the page shown in the viewer.</summary>
    public int CurrentPage { get; set; }
    public PageSubset Subset { get; set; } = PageSubset.All;
    public bool Reverse { get; set; }

    public SizingMode Mode { get; set; } = SizingMode.Size;
    public FitMode Fit { get; set; } = FitMode.Fit;
    public float CustomScale { get; set; } = 100;
    public bool PaperSourceByPdfSize { get; set; }

    public float PosterScale { get; set; } = 100;
    public float PosterOverlap { get; set; } = 0;
    public bool PosterCutMarks { get; set; }
    public bool PosterLabels { get; set; }
    /// <summary>Pages that already fit on one sheet at the tile scale print whole instead of tiled.</summary>
    public bool PosterOnlyLarge { get; set; }

    public int MultiCols { get; set; } = 2;
    public int MultiRows { get; set; } = 1;
    public MultiOrder Order { get; set; } = MultiOrder.Horizontal;
    public bool MultiBorder { get; set; }

    public BookletSubset Booklet { get; set; } = BookletSubset.BothSides;
    /// <summary>1-based first booklet sheet to print.</summary>
    public int BookletSheetFrom { get; set; } = 1;
    /// <summary>1-based last booklet sheet; 0 = last sheet.</summary>
    public int BookletSheetTo { get; set; } = 0;
    public bool BindingRight { get; set; }

    public DuplexMode Duplex { get; set; } = DuplexMode.LongEdge;
    /// <summary>Paper type as the printer names it (e.g. "Coated", "Heavy 1"); null = the printer's default.</summary>
    public string? MediaType { get; set; }
    public Orient Orientation { get; set; } = Orient.Auto;

    public bool PrintAsImage { get; set; }
    public int Dpi { get; set; } = 300;

    public PrintOptions Clone() => (PrintOptions)MemberwiseClone();

    /// <summary>What the dialog remembers: preferences stay, per-job choices reset (copies go back to 1).</summary>
    public PrintOptions ForNextTime()
    {
        var n = Clone();
        n.Copies = 1;
        n.Scope = PageScope.All;
        n.CurrentPage = 0;
        n.BookletSheetFrom = 1;
        n.BookletSheetTo = 0;
        return n;
    }
}
