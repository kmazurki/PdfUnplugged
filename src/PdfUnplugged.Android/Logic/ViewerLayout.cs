// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;

namespace PdfUnplugged.Mobile.Logic;

public enum ViewFit { None, Width, Page }

/// <summary>Where the reader is: the page point (PDF points) in the middle of the line just below the top bar.</summary>
public readonly record struct ViewPosition(int Page, double X, double Y, double Scale, ViewFit Fit);

/// <summary>A rectangle on the screen, in pixels.</summary>
public readonly record struct ScreenRect(double X, double Y, double Width, double Height)
{
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// Geometry of the continuous page view: a column of pages, a zoom and a scroll offset. Knows nothing about Android.
/// Lengths are pixels; <see cref="Scale"/> is pixels per PDF point. The bars may cover the top and bottom of the
/// view: pages scroll beneath them, but the first page starts below the top bar and the last ends above the bottom one.
/// </summary>
/// <param name="gap">Pixels between pages.</param>
/// <param name="actualSizeScale">Pixels per point at which a page has its real size on this screen (100 %).</param>
public sealed class ViewerLayout(double gap, double actualSizeScale)
{
    public const double MinZoom = 0.1, MaxZoom = 8, DoubleTapFactor = 2.5;

    SizeF[] _sizes = [];
    double[] _tops = [0];          // points above page i, without the gaps
    double _widest = 1;            // points
    double _viewW, _viewH, _topInset, _bottomInset;
    double _x, _y;                 // content pixel at the view's top-left corner
    int _fitPage;
    ViewPosition? _pending;        // set before the view had a size

    public ViewFit Fit { get; private set; } = ViewFit.Width;
    public double Scale { get; private set; } = 1;
    public double Zoom => Scale / actualSizeScale;
    public double ActualSizeScale => actualSizeScale;
    public int PageCount => _sizes.Length;
    public int CurrentPage { get; private set; }

    bool Ready => _sizes.Length > 0 && _viewW > 0 && _viewH > 0;
    double UsableHeight => Math.Max(1, _viewH - _topInset - _bottomInset);
    double PageTop(int i) => _tops[i] * Scale + gap * i;
    double ContentWidth => _widest * Scale;
    double ContentHeight => _tops[^1] * Scale + gap * Math.Max(0, _sizes.Length - 1);

    public void SetPages(IReadOnlyList<SizeF> sizes)
    {
        _sizes = sizes.Select(s => new SizeF(Math.Max(1, s.Width), Math.Max(1, s.Height))).ToArray();
        _tops = new double[_sizes.Length + 1];
        for (int i = 0; i < _sizes.Length; i++) _tops[i + 1] = _tops[i] + _sizes[i].Height;
        _widest = _sizes.Length == 0 ? 1 : _sizes.Max(s => s.Width);
        Fit = ViewFit.Width;
        CurrentPage = 0;
        _pending = null;
        if (!Ready) return;
        Scale = FitWidthScale;
        MoveTo(0, -_topInset);
    }

    /// <summary>The view's size and how much of it the bars cover. The reader keeps their place.</summary>
    public void SetViewport(double width, double height, double topInset, double bottomInset)
    {
        if (width == _viewW && height == _viewH && topInset == _topInset && bottomInset == _bottomInset) return;
        ViewPosition? keep = _pending ?? (Ready ? Position : null);
        (_viewW, _viewH, _topInset, _bottomInset) = (width, height, topInset, bottomInset);
        if (!Ready) return;
        _pending = null;
        if (keep is { } p) Position = p;
        else
        {
            Scale = FitWidthScale;
            MoveTo(0, -_topInset);
        }
    }

    // ------------------------------------------------------------------ zoom

    public double FitWidthScale => _viewW / _widest;

    double FitPageScale(int page) => Math.Min(_viewW / _sizes[page].Width, UsableHeight / _sizes[page].Height);

    double Limit(double scale)
    {
        double min = Math.Min(MinZoom * actualSizeScale, Math.Min(FitWidthScale, FitPageScale(CurrentPage)));
        double max = Math.Max(MaxZoom * actualSizeScale, FitWidthScale);
        return Math.Clamp(scale, min, max);
    }

    /// <summary>Changes the zoom, keeping the page point at (focusX, focusY) where it is.</summary>
    public void ZoomTo(double scale, double focusX, double focusY)
    {
        if (!Ready) return;
        Fit = ViewFit.None;
        Rescale(Limit(scale), focusX, focusY);
    }

    void Rescale(double scale, double focusX, double focusY)
    {
        var at = ToPage(focusX, focusY);
        Scale = scale;
        Pin(at.Page, at.X, at.Y, focusX, focusY);
    }

    public void FitWidth()
    {
        if (!Ready) return;
        bool atTop = _y <= -_topInset + 0.5;
        Fit = ViewFit.Width;
        Rescale(FitWidthScale, _viewW / 2, _topInset);
        if (atTop) MoveTo(_x, -_topInset);
    }

    public void FitPage()
    {
        if (!Ready) return;
        Fit = ViewFit.Page;
        ShowWholePage(CurrentPage);
    }

    void ShowWholePage(int page)
    {
        _fitPage = page;
        Scale = FitPageScale(page);
        MoveTo(_x, PageTop(page) - _topInset);
        CurrentPage = page;
    }

    /// <summary>What a double tap zooms to: closer when the page is about as wide as the screen, else back to that.</summary>
    public double DoubleTapScale() => Scale < FitWidthScale * 1.2 && Scale > FitWidthScale * 0.8 ? Limit(FitWidthScale * DoubleTapFactor) : FitWidthScale;

    // ------------------------------------------------------------------ scrolling

    public void ScrollBy(double dx, double dy) => MoveTo(_x + dx, _y + dy);

    /// <summary>The offset limits as (minX, maxX, minY, maxY), for fling animations and scroll bars.</summary>
    public (double MinX, double MaxX, double MinY, double MaxY) Bounds
    {
        get
        {
            double spareX = _viewW - ContentWidth;
            var (minX, maxX) = spareX >= 0 ? (-spareX / 2, -spareX / 2) : (0, -spareX); // narrower than the view: centred
            double minY = -_topInset, maxY = Math.Max(minY, ContentHeight - _viewH + _bottomInset);
            return (minX, maxX, minY, maxY);
        }
    }

    public (double X, double Y) Offset => (_x, _y);

    public void MoveTo(double x, double y)
    {
        if (!Ready) return;
        var b = Bounds;
        _x = Math.Clamp(x, b.MinX, b.MaxX);
        _y = Math.Clamp(y, b.MinY, b.MaxY);
        CurrentPage = _y >= b.MaxY - 1 && b.MaxY > b.MinY + 1 ? _sizes.Length - 1 : PageAt(_y + _topInset + UsableHeight / 3);
    }

    public void GoToPage(int page)
    {
        if (!Ready) return;
        page = Math.Clamp(page, 0, _sizes.Length - 1);
        if (Fit == ViewFit.Page) ShowWholePage(page);
        else MoveTo(_x, PageTop(page) - _topInset);
    }

    /// <summary>Brings a rectangle (points) into view, in the middle, unless it already is in view.</summary>
    public void Reveal(int page, RectangleF rect)
    {
        if (!Ready || page < 0 || page >= _sizes.Length) return;
        var p = OnScreen(page);
        double l = p.X + rect.Left * Scale, t = p.Y + rect.Top * Scale, r = p.X + rect.Right * Scale, b = p.Y + rect.Bottom * Scale;
        bool seen = l >= 0 && r <= _viewW && t >= _topInset && b <= _viewH - _bottomInset;
        if (!seen) ScrollBy((l + r) / 2 - _viewW / 2, (t + b) / 2 - (_topInset + UsableHeight / 2));
    }

    // ------------------------------------------------------------------ where things are

    /// <summary>The page at a content height; the gap below a page belongs to it.</summary>
    int PageAt(double contentY)
    {
        int lo = 0, hi = _sizes.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (contentY < PageTop(mid + 1)) hi = mid; else lo = mid + 1;
        }
        return lo;
    }

    public ScreenRect OnScreen(int page)
    {
        double w = _sizes[page].Width * Scale;
        return new((ContentWidth - w) / 2 - _x, PageTop(page) - _y, w, _sizes[page].Height * Scale);
    }

    /// <summary>The page at a screen point and the point on it, in PDF points (outside the page in a margin or gap).</summary>
    public (int Page, double X, double Y) ToPage(double screenX, double screenY)
    {
        int page = PageAt(screenY + _y);
        var r = OnScreen(page);
        return (page, (screenX - r.X) / Scale, (screenY - r.Y) / Scale);
    }

    void Pin(int page, double ptX, double ptY, double screenX, double screenY)
    {
        double left = (ContentWidth - _sizes[page].Width * Scale) / 2;
        MoveTo(left + ptX * Scale - screenX, PageTop(page) + ptY * Scale - screenY);
    }

    /// <summary>First and last page touching the view, bars included; (0, -1) without a document.</summary>
    public (int First, int Last) VisiblePages() => Ready ? (PageAt(_y), PageAt(_y + _viewH)) : (0, -1);

    public ViewPosition Position
    {
        get
        {
            if (!Ready) return _pending ?? new(0, 0, 0, Scale, Fit);
            var (page, x, y) = ToPage(_viewW / 2, _topInset);
            return Fit == ViewFit.Page ? new(_fitPage, x, y, Scale, Fit) : new(page, x, y, Scale, Fit);
        }
        set
        {
            if (!Ready) { _pending = value; return; }
            int page = Math.Clamp(value.Page, 0, _sizes.Length - 1);
            Fit = value.Fit;
            if (Fit == ViewFit.Page) { ShowWholePage(page); return; }
            Scale = Fit == ViewFit.Width ? FitWidthScale : Limit(value.Scale);
            Pin(page, value.X, value.Y, _viewW / 2, _topInset);
        }
    }
}
