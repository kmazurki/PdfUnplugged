// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core;

/// <summary>A rectangle in whole pixels.</summary>
public readonly record struct PxRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>A cached rendering of part of a page: <see cref="Scale"/> pixels per point, region in pixels at that scale.</summary>
public readonly record struct Tile(double Scale, int X, int Y, int Width, int Height);

/// <summary>A rectangle in device-independent units.</summary>
public readonly record struct DipRect(double X, double Y, double Width, double Height);

/// <summary>Which cached renderings to draw for the visible part of a page, and exactly where.</summary>
public static class TileLayout
{
    const double Same = 1e-6;

    /// <param name="Draw">Tile indexes, back to front.</param>
    /// <param name="NeedsRender">True when no single sharp tile covers the view.</param>
    public readonly record struct Plan(int[] Draw, bool NeedsRender);

    /// <summary>
    /// If one tile at <paramref name="scale"/> covers <paramref name="visible"/> (pixels at that scale), just that one.
    /// Otherwise a fallback from another zoom (the sharpest that covers the view, else the closest in scale) underneath,
    /// then every sharp tile that overlaps the view: scrolling past a tile shows a blurry stand-in, never blank paper.
    /// </summary>
    public static Plan Pick(IReadOnlyList<Tile> tiles, double scale, PxRect visible)
    {
        for (int i = tiles.Count - 1; i >= 0; i--)
            if (IsSharp(tiles[i], scale) && Contains(tiles[i], visible)) return new Plan([i], false);

        // The view in points, to compare against tiles rendered at other scales.
        double vx = visible.X / scale, vy = visible.Y / scale, vr = visible.Right / scale, vb = visible.Bottom / scale;
        int fallback = -1;
        bool fallbackCovers = false;
        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            if (IsSharp(t, scale)) continue;
            bool covers = t.X / t.Scale <= vx + 1e-9 && t.Y / t.Scale <= vy + 1e-9 &&
                          (t.X + t.Width) / t.Scale >= vr - 1e-9 && (t.Y + t.Height) / t.Scale >= vb - 1e-9;
            bool better = fallback < 0
                || (covers && !fallbackCovers)
                || (covers == fallbackCovers && (covers ? t.Scale > tiles[fallback].Scale
                                                        : Math.Abs(t.Scale - scale) < Math.Abs(tiles[fallback].Scale - scale)));
            if (better) { fallback = i; fallbackCovers = covers; }
        }

        var draw = new List<int>();
        if (fallback >= 0) draw.Add(fallback);
        for (int i = 0; i < tiles.Count; i++)
            if (IsSharp(tiles[i], scale) && Overlaps(tiles[i], visible) && !CoveredByAnother(tiles, i, scale)) draw.Add(i);
        return new Plan(draw.ToArray(), true);
    }

    /// <summary>
    /// Where a tile goes, in DIPs. Tiles at the current <paramref name="scale"/> are placed on whole device pixels,
    /// from the page origin rounded to a device pixel: one bitmap pixel per screen pixel, so they stay crisp and
    /// neighbouring tiles meet exactly (no faint seam from resampled edges). Others are stretched over their part of the page.
    /// </summary>
    public static DipRect Place(Tile t, double scale, double pageLeft, double pageTop, double pageWidthDip, double pageWidthPt, double renderScaling)
    {
        if (IsSharp(t, scale))
        {
            double ox = Math.Round(pageLeft * renderScaling), oy = Math.Round(pageTop * renderScaling);
            return new DipRect((ox + t.X) / renderScaling, (oy + t.Y) / renderScaling, t.Width / renderScaling, t.Height / renderScaling);
        }
        double k = pageWidthDip / (pageWidthPt * t.Scale);
        return new DipRect(pageLeft + t.X * k, pageTop + t.Y * k, t.Width * k, t.Height * k);
    }

    /// <summary>The visible part of a page (DIPs from the page's top-left) in pixels of its rendering.</summary>
    /// Rounded outwards, then clamped to the page: rounding must never make the view look bigger than any rendering
    /// of the whole page (that made every frame re-render the page, filling memory with copies).
    public static PxRect VisiblePixels(double x, double y, double w, double h, double pxPerDip, int fullW, int fullH)
    {
        int l = Math.Clamp((int)Math.Floor(x * pxPerDip), 0, fullW), t = Math.Clamp((int)Math.Floor(y * pxPerDip), 0, fullH);
        int r = Math.Clamp((int)Math.Ceiling((x + w) * pxPerDip), l, fullW), b = Math.Clamp((int)Math.Ceiling((y + h) * pxPerDip), t, fullH);
        return new PxRect(l, t, r - l, b - t);
    }

    /// <summary>Another sharp tile holds all of tile i (for identical tiles, the later one wins).</summary>
    static bool CoveredByAnother(IReadOnlyList<Tile> tiles, int i, double scale)
    {
        var a = tiles[i];
        for (int j = 0; j < tiles.Count; j++)
        {
            if (j == i || !IsSharp(tiles[j], scale)) continue;
            var b = tiles[j];
            bool contains = b.X <= a.X && b.Y <= a.Y && b.X + b.Width >= a.X + a.Width && b.Y + b.Height >= a.Y + a.Height;
            bool same = contains && b.X == a.X && b.Y == a.Y && b.Width == a.Width && b.Height == a.Height;
            if (contains && (!same || j > i)) return true;
        }
        return false;
    }

    static bool IsSharp(Tile t, double scale) => Math.Abs(t.Scale - scale) < Same;
    static bool Contains(Tile t, PxRect v) => t.X <= v.X && t.Y <= v.Y && t.X + t.Width >= v.Right && t.Y + t.Height >= v.Bottom;
    static bool Overlaps(Tile t, PxRect v) => t.X < v.Right && v.X < t.X + t.Width && t.Y < v.Bottom && v.Y < t.Y + t.Height;
}
