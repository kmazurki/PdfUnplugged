// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Core.Printing;

namespace PdfUnplugged.Mobile.Logic;

/// <summary>Margins in points.</summary>
public readonly record struct Margins(float Left, float Top, float Right, float Bottom);

/// <summary>A paper size (points, portrait) with its margins.</summary>
public sealed record PaperSpec(SizeF Size, Margins Margins)
{
    /// <summary>The area pages may use. Never empty, whatever the margins say.</summary>
    public RectangleF Printable
    {
        get
        {
            const float least = 36;
            float l = Math.Clamp(Margins.Left, 0, Size.Width - least), t = Math.Clamp(Margins.Top, 0, Size.Height - least);
            return RectangleF.FromLTRB(l, t, Math.Max(l + least, Size.Width - Math.Max(0, Margins.Right)),
                Math.Max(t + least, Size.Height - Math.Max(0, Margins.Bottom)));
        }
    }

    /// <summary>The unprintable edge of the printer always counts, even when the chosen margins are smaller.</summary>
    public PaperSpec WithPrinterMargins(Margins m) => this with
    {
        Margins = new(Math.Max(Margins.Left, m.Left), Math.Max(Margins.Top, m.Top),
                      Math.Max(Margins.Right, m.Right), Math.Max(Margins.Bottom, m.Bottom)),
    };

    /// <summary>Paper as Android describes it, which may be lying on its side; turned the way SheetLayout turns sheets.</summary>
    public static PaperSpec FromMedia(float width, float height, Margins m) => width <= height
        ? new(new SizeF(width, height), m)
        : new(new SizeF(height, width), new Margins(Left: m.Bottom, Top: m.Left, Right: m.Top, Bottom: m.Right));
}

/// <summary>The sheets of a print job, and how each is turned so that all of them match the paper as it is fed.</summary>
/// <param name="Quarters">Clockwise quarter turns per sheet.</param>
public sealed record PrintPlan(IReadOnlyList<Sheet> Sheets, IReadOnlyList<int> Quarters, bool Landscape)
{
    /// <param name="mediaLandscape">Orientation chosen in Android's print screen; null = whatever suits the document.</param>
    public static PrintPlan Build(PrintOptions o, int pageCount, Func<int, SizeF> pageSize, PaperSpec paper, bool? mediaLandscape = null)
    {
        IReadOnlyList<Sheet> Lay(PrintOptions x) => SheetLayout.Build(x, pageCount, pageSize, paper.Size, paper.Printable);

        var sheets = Lay(o);
        bool landscape = sheets.Count(s => s.Landscape) * 2 > sheets.Count;
        if (mediaLandscape is { } wanted && wanted != landscape)
        {
            // The user turned the paper in Android's screen: lay the pages out for it. A booklet only works one way
            // round, so its sheets are fed turned instead.
            if (o.Mode != SizingMode.Booklet)
            {
                var turned = o.Clone();
                turned.Orientation = wanted ? Orient.Landscape : Orient.Portrait;
                sheets = Lay(turned);
            }
            landscape = wanted;
        }
        return new(sheets, sheets.Select(s => s.Landscape == landscape ? 0 : s.Landscape ? 1 : 3).ToList(), landscape);
    }

    /// <summary>Sheet numbers (0-based, ascending) in the inclusive ranges Android asks for; "all" ends at int.MaxValue.</summary>
    public static IReadOnlyList<int> Requested(IEnumerable<(int Start, int End)> ranges, int sheetCount)
    {
        var wanted = new SortedSet<int>();
        foreach (var (start, end) in ranges)
            for (int i = Math.Max(0, start); i <= Math.Min(end, sheetCount - 1); i++) wanted.Add(i);
        return wanted.ToList();
    }
}
