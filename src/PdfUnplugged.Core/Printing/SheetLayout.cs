// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;

namespace PdfUnplugged.Core.Printing;

/// <summary>One PDF page (or part of it, for posters) drawn on a sheet.</summary>
/// <param name="Page">0-based page index; -1 = blank (booklet padding).</param>
/// <param name="Dest">Where it goes on the sheet, points, sheet top-left origin.</param>
/// <param name="SourceClip">Region of the page to draw, points, page top-left origin.</param>
public sealed record Placement(int Page, RectangleF Dest, RectangleF SourceClip, bool Border = false, string? Label = null);

/// <summary>One physical sheet side.</summary>
/// <param name="Size">Sheet size in points as oriented (landscape = wider than tall).</param>
/// <param name="Lines">Extra lines to stroke (poster cut marks), sheet coordinates.</param>
public sealed record Sheet(bool Landscape, SizeF Size, IReadOnlyList<Placement> Items, IReadOnlyList<(PointF A, PointF B)> Lines);

public static class SheetLayout
{
    static readonly IReadOnlyList<(PointF, PointF)> NoLines = Array.Empty<(PointF, PointF)>();

    /// <param name="paper">Paper size in points, portrait.</param>
    /// <param name="printable">Printable area in points on the portrait paper.</param>
    public static IReadOnlyList<Sheet> Build(PrintOptions o, int pageCount, Func<int, SizeF> pageSize, SizeF paper, RectangleF printable)
    {
        paper = new SizeF(Math.Min(paper.Width, paper.Height), Math.Max(paper.Width, paper.Height));
        var pages = PageSelector.Select(o, pageCount);
        if (pages.Count == 0) return Array.Empty<Sheet>();

        return o.Mode switch
        {
            SizingMode.Multiple => BuildMultiple(o, pages, pageSize, paper, printable),
            SizingMode.Poster => BuildPoster(o, pages, pageSize, paper, printable),
            SizingMode.Booklet => BuildBooklet(o, PageSelector.Select(BookletSelection(o), pageCount), pageSize, paper, printable),
            _ => BuildSize(o, pages, pageSize, paper, printable),
        };
    }

    // Booklets ignore odd/even and reverse: only the page range counts.
    static PrintOptions BookletSelection(PrintOptions o)
    {
        var c = o.Clone();
        c.Subset = PageSubset.All;
        c.Reverse = false;
        return c;
    }

    /// <summary>Sheet size and printable rectangle for the requested orientation.</summary>
    /// <summary>How large pages print relative to their original size: "71%", or "48–100%" when pages differ.</summary>
    public static string? ScaleText(IReadOnlyList<Sheet> sheets)
    {
        var scales = sheets.SelectMany(s => s.Items).Where(p => p.SourceClip.Width > 0)
            .Select(p => (int)Math.Round(p.Dest.Width / p.SourceClip.Width * 100, MidpointRounding.AwayFromZero)).ToList();
        if (scales.Count == 0) return null;
        int lo = scales.Min(), hi = scales.Max();
        return lo == hi ? $"{lo}%" : $"{lo}–{hi}%";
    }

    public static (SizeF Size, RectangleF Printable) Orientate(SizeF paper, RectangleF pr, bool landscape)
    {
        if (!landscape) return (paper, pr);
        // Rotating the portrait sheet 90° counter-clockwise: its right margin becomes the top margin.
        float l = pr.Left, t = pr.Top, r = paper.Width - pr.Right, b = paper.Height - pr.Bottom;
        var size = new SizeF(paper.Height, paper.Width);
        return (size, RectangleF.FromLTRB(t, r, size.Width - b, size.Height - l));
    }

    static bool AutoLandscape(Orient o, SizeF page) => o switch
    {
        Orient.Landscape => true,
        Orient.Portrait => false,
        _ => page.Width > page.Height,
    };

    static float FitScale(SizeF page, SizeF box) => Math.Min(box.Width / page.Width, box.Height / page.Height);

    static RectangleF Centre(SizeF content, RectangleF box) =>
        new(box.X + (box.Width - content.Width) / 2, box.Y + (box.Height - content.Height) / 2, content.Width, content.Height);

    static RectangleF FullPage(SizeF page) => new(0, 0, page.Width, page.Height);

    // ---- Size ----------------------------------------------------------------------------

    static IReadOnlyList<Sheet> BuildSize(PrintOptions o, IReadOnlyList<int> pages, Func<int, SizeF> pageSize, SizeF paper, RectangleF printable)
    {
        var list = new List<Sheet>(pages.Count);
        foreach (int p in pages)
        {
            var ps = pageSize(p);
            bool land = AutoLandscape(o.Orientation, ps);
            var (sheetPaper, sheetPr) = (paper, printable);
            if (o.PaperSourceByPdfSize)
            {
                // Each page gets paper of its own size; the printer picks the tray holding it.
                sheetPaper = new SizeF(Math.Min(ps.Width, ps.Height), Math.Max(ps.Width, ps.Height));
                sheetPr = RectangleF.FromLTRB(printable.Left, printable.Top,
                    sheetPaper.Width - (paper.Width - printable.Right), sheetPaper.Height - (paper.Height - printable.Bottom));
            }
            var (size, pr) = Orientate(sheetPaper, sheetPr, land);
            float fit = FitScale(ps, pr.Size);
            float s = o.Fit switch
            {
                FitMode.Actual => 1f,
                FitMode.ShrinkOversized => Math.Min(1f, fit),
                FitMode.Custom => Math.Clamp(o.CustomScale, 1, 1000) / 100f,
                _ => fit,
            };
            var dest = Centre(new SizeF(ps.Width * s, ps.Height * s), pr);
            list.Add(new Sheet(land, size, new[] { new Placement(p, dest, FullPage(ps)) }, NoLines));
        }
        return list;
    }

    // ---- Multiple pages per sheet ---------------------------------------------------------

    static IReadOnlyList<Sheet> BuildMultiple(PrintOptions o, IReadOnlyList<int> pages, Func<int, SizeF> pageSize, SizeF paper, RectangleF printable)
    {
        int major = Math.Max(1, Math.Max(o.MultiCols, o.MultiRows));
        int minor = Math.Max(1, Math.Min(o.MultiCols, o.MultiRows));

        bool land = o.Orientation switch
        {
            Orient.Landscape => true,
            Orient.Portrait => false,
            _ => CellScale(pageSize(pages[0]), paper, printable, true, major, minor)
               > CellScale(pageSize(pages[0]), paper, printable, false, major, minor),
        };
        // The larger grid count runs along the sheet's long side.
        int cols = land ? major : minor, rows = land ? minor : major;
        var (size, pr) = Orientate(paper, printable, land);
        float cw = pr.Width / cols, ch = pr.Height / rows;
        int perSheet = cols * rows;

        var list = new List<Sheet>();
        for (int start = 0; start < pages.Count; start += perSheet)
        {
            var items = new List<Placement>();
            for (int k = 0; k < perSheet && start + k < pages.Count; k++)
            {
                int p = pages[start + k];
                var (c, r) = o.Order switch
                {
                    MultiOrder.HorizontalReversed => (cols - 1 - k % cols, k / cols),
                    MultiOrder.Vertical => (k / rows, k % rows),
                    MultiOrder.VerticalReversed => (cols - 1 - k / rows, k % rows),
                    _ => (k % cols, k / cols),
                };
                var cell = new RectangleF(pr.X + c * cw, pr.Y + r * ch, cw, ch);
                cell.Inflate(-3, -3); // small gutter so borders don't touch
                var ps = pageSize(p);
                float s = FitScale(ps, cell.Size);
                items.Add(new Placement(p, Centre(new SizeF(ps.Width * s, ps.Height * s), cell), FullPage(ps), o.MultiBorder));
            }
            list.Add(new Sheet(land, size, items, NoLines));
        }
        return list;
    }

    static float CellScale(SizeF page, SizeF paper, RectangleF printable, bool land, int major, int minor)
    {
        var (_, pr) = Orientate(paper, printable, land);
        int cols = land ? major : minor, rows = land ? minor : major;
        return FitScale(page, new SizeF(pr.Width / cols, pr.Height / rows));
    }

    // ---- Poster ---------------------------------------------------------------------------

    static IReadOnlyList<Sheet> BuildPoster(PrintOptions o, IReadOnlyList<int> pages, Func<int, SizeF> pageSize, SizeF paper, RectangleF printable)
    {
        var list = new List<Sheet>();
        float s = Math.Clamp(o.PosterScale, 1, 10000) / 100f;
        foreach (int p in pages)
        {
            var ps = pageSize(p);
            bool land = AutoLandscape(o.Orientation, ps);
            var (size, pr) = Orientate(paper, printable, land);
            float ov = Math.Clamp(o.PosterOverlap, 0, Math.Min(pr.Width, pr.Height) / 2);
            float sw = ps.Width * s, sh = ps.Height * s;
            if (o.PosterOnlyLarge && sw <= pr.Width + 0.5f && sh <= pr.Height + 0.5f)
            {
                list.Add(new Sheet(land, size, new[] { new Placement(p, Centre(new SizeF(sw, sh), pr), FullPage(ps)) }, NoLines));
                continue;
            }
            float stepX = pr.Width - ov, stepY = pr.Height - ov;
            int nx = Math.Max(1, (int)Math.Ceiling((sw - ov) / stepX - 1e-4));
            int ny = Math.Max(1, (int)Math.Ceiling((sh - ov) / stepY - 1e-4));

            for (int iy = 0; iy < ny; iy++)
            for (int ix = 0; ix < nx; ix++)
            {
                float x0 = ix * stepX, y0 = iy * stepY;
                float w = Math.Min(pr.Width, sw - x0), h = Math.Min(pr.Height, sh - y0);
                var dest = new RectangleF(pr.X, pr.Y, w, h);
                var src = new RectangleF(x0 / s, y0 / s, w / s, h / s);
                string? label = o.PosterLabels ? $"({ix + 1},{iy + 1}) p.{p + 1}" : null;

                var lines = new List<(PointF, PointF)>();
                if (o.PosterCutMarks)
                {
                    // Trim box: the part not repeated on the previous tile.
                    var trim = RectangleF.FromLTRB(dest.Left + (ix > 0 ? ov : 0), dest.Top + (iy > 0 ? ov : 0), dest.Right, dest.Bottom);
                    AddCornerMarks(lines, trim, 14);
                }
                list.Add(new Sheet(land, size, new[] { new Placement(p, dest, src, false, label) }, lines));
            }
        }
        return list;
    }

    static void AddCornerMarks(List<(PointF, PointF)> lines, RectangleF r, float len)
    {
        foreach (var (x, y, dx, dy) in new[] { (r.Left, r.Top, 1, 1), (r.Right, r.Top, -1, 1), (r.Left, r.Bottom, 1, -1), (r.Right, r.Bottom, -1, -1) })
        {
            lines.Add((new PointF(x, y), new PointF(x + dx * len, y)));
            lines.Add((new PointF(x, y), new PointF(x, y + dy * len)));
        }
    }

    // ---- Booklet --------------------------------------------------------------------------

    static IReadOnlyList<Sheet> BuildBooklet(PrintOptions o, IReadOnlyList<int> selected, Func<int, SizeF> pageSize, SizeF paper, RectangleF printable)
    {
        var p = selected.ToList();
        while (p.Count % 4 != 0) p.Add(-1);
        int n = p.Count, sheets = n / 4;
        int from = Math.Clamp(o.BookletSheetFrom, 1, sheets);
        int to = o.BookletSheetTo <= 0 ? sheets : Math.Clamp(o.BookletSheetTo, from, sheets);

        // Portrait pages sit side by side on a landscape sheet; landscape pages stack on a portrait sheet.
        var fallback = p.FirstOrDefault(x => x >= 0);
        var first = pageSize(fallback);
        bool stacked = first.Width > first.Height;
        var (size, pr) = Orientate(paper, printable, !stacked);
        var left = stacked ? new RectangleF(pr.X, pr.Y, pr.Width, pr.Height / 2) : new RectangleF(pr.X, pr.Y, pr.Width / 2, pr.Height);
        var right = stacked ? new RectangleF(pr.X, pr.Y + pr.Height / 2, pr.Width, pr.Height / 2) : new RectangleF(pr.X + pr.Width / 2, pr.Y, pr.Width / 2, pr.Height);

        Placement Place(int page, RectangleF half, bool towardsSpineIsAfter)
        {
            var ps = pageSize(page >= 0 ? page : fallback);
            float s = FitScale(ps, half.Size);
            var sz = new SizeF(ps.Width * s, ps.Height * s);
            // Pages sit against the spine (the centre fold).
            var dest = stacked
                ? new RectangleF(half.X + (half.Width - sz.Width) / 2, towardsSpineIsAfter ? half.Bottom - sz.Height : half.Top, sz.Width, sz.Height)
                : new RectangleF(towardsSpineIsAfter ? half.Right - sz.Width : half.Left, half.Y + (half.Height - sz.Height) / 2, sz.Width, sz.Height);
            return new Placement(page, dest, FullPage(ps));
        }

        Sheet Side(int l, int r)
        {
            if (o.BindingRight) (l, r) = (r, l);
            return new Sheet(!stacked, size, new[] { Place(l, left, true), Place(r, right, false) }, NoLines);
        }

        var list = new List<Sheet>();
        for (int i = from - 1; i < to; i++)
        {
            if (o.Booklet != BookletSubset.BackOnly) list.Add(Side(p[n - 1 - 2 * i], p[2 * i]));
            if (o.Booklet != BookletSubset.FrontOnly) list.Add(Side(p[2 * i + 1], p[n - 2 - 2 * i]));
        }
        return list;
    }
}
