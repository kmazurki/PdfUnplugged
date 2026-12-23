// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PdfUnplugged.Core;
using PdfRect = System.Drawing.RectangleF;

namespace PdfUnplugged;

public enum ZoomMode { Custom, FitWidth, FitPage }

/// <summary>Continuous vertical page view with its own scroll bars. Pages render on a background thread.</summary>
public sealed partial class PdfViewer : Grid
{
    public const double MinZoom = 0.1, MaxZoom = 8;
    const double Gap = 12;                       // DIPs between pages and around the edges
    const long MaxFullPagePixels = 4_000_000;    // above this (and the window's own size) only the visible part is rendered
    const long CacheBytes = 128L << 20;          // rendered page images kept in memory (the GPU holds a copy of each too)
    static readonly double[] ZoomSteps = { 0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5, 6, 8 };

    readonly Surface _surface;
    readonly ScrollBar _v = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    readonly ScrollBar _h = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };

    PdfDoc? _doc;
    double _zoom = 1;
    ZoomMode _mode = ZoomMode.Custom;
    Rect[] _pages = Array.Empty<Rect>();   // DIPs, content coordinates
    Size _extent;
    Vector _offset;
    int _current;
    IReadOnlyList<SearchHit> _hits = Array.Empty<SearchHit>();
    int _activeHit = -1;
    bool _syncingBars;

    sealed record CacheEntry(int Page, double Scale, PixelRect Region, Bitmap Bitmap) // Region in page pixels at Scale
    {
        public long LastDrawn { get; set; } // paint frame that last used it
    }
    long _frame;
    readonly List<CacheEntry> _cache = new();
    readonly ConcurrentDictionary<int, (double Scale, PixelRect Region)> _pending = new();
    readonly BlockingCollection<(int Page, double Scale, PixelRect Region, int Gen)> _queue = new();
    int _generation;

    public event EventHandler? PageChanged;
    public event EventHandler? ZoomChanged;

    public PdfViewer()
    {
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        RowDefinitions = new RowDefinitions("*,Auto");
        _surface = new Surface(this) { ContextMenu = BuildContextMenu() };
        Children.Add(_surface);
        SetColumn(_v, 1);
        SetRow(_h, 1);
        Children.Add(_v);
        Children.Add(_h);
        _v.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty && !_syncingBars) ScrollTo(new Vector(_offset.X, _v.Value)); };
        _h.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty && !_syncingBars) ScrollTo(new Vector(_h.Value, _offset.Y)); };
        new Thread(RenderLoop) { IsBackground = true, Name = "PDF render" }.Start();
    }

    public PdfDoc? Document
    {
        get => _doc;
        set
        {
            _doc = value;
            Interlocked.Increment(ref _generation);
            ClearCache();
            _hits = Array.Empty<SearchHit>();
            _activeHit = -1;
            ResetSelection();
            _current = 0;
            _offset = default;
            Relayout();
            if (_mode != ZoomMode.Custom) ApplyFit();
            PageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int PageCount => _doc?.PageCount ?? 0;
    public int CurrentPage => _current;
    public double Zoom => _zoom;
    public ZoomMode Mode => _mode;
    public void FocusView() => _surface.Focus();

    double DipPerPt => _zoom * 96.0 / 72.0;
    double RenderScale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
    Size Viewport => _surface.Bounds.Size;

    // ------------------------------------------------------------------ zoom

    public void SetZoom(double zoom, Point? anchor = null) { _mode = ZoomMode.Custom; ApplyZoom(zoom, anchor); }
    public void FitWidth() { _mode = ZoomMode.FitWidth; ApplyFit(); }
    public void FitPage() { _mode = ZoomMode.FitPage; ApplyFit(); }

    public void ZoomStep(int direction, Point? anchor = null)
    {
        double next = direction > 0
            ? ZoomSteps.FirstOrDefault(s => s > _zoom + 0.001, MaxZoom)
            : ZoomSteps.LastOrDefault(s => s < _zoom - 0.001, MinZoom);
        SetZoom(next, anchor);
    }

    void ApplyFit()
    {
        if (_doc == null || Viewport.Width < 10) return;
        var ps = _doc.PageSize(Math.Min(_current, _doc.PageCount - 1));
        double k = 96.0 / 72.0;
        double availW = Math.Max(50, Viewport.Width - 2 * Gap);
        double availH = Math.Max(50, Viewport.Height - 2 * Gap);
        double z = _mode == ZoomMode.FitPage
            ? Math.Min(availW / (ps.Width * k), availH / (ps.Height * k))
            : availW / (Enumerable.Range(0, _doc.PageCount).Max(i => _doc.PageSize(i).Width) * k);
        ApplyZoom(z, null, keepPageTop: _mode == ZoomMode.FitPage);
    }

    void ApplyZoom(double zoom, Point? anchor, bool keepPageTop = false)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (_doc == null) { _zoom = zoom; ZoomChanged?.Invoke(this, EventArgs.Empty); return; }

        var a = anchor ?? new Point(Viewport.Width / 2, Viewport.Height / 2);
        var (page, pt) = ViewToPage(a);
        int target = _current;
        // At the very top (a freshly opened document, or the user scrolled there), fitting and the
        // zoom buttons keep the top in view; only a zoom at the mouse pointer moves around that point.
        bool stayAtTop = anchor == null && _offset.Y <= 0.5;
        _zoom = zoom;
        Relayout();
        if (stayAtTop) ScrollTo(new Vector(_offset.X, 0));
        else if (keepPageTop) ScrollToPageTop(target);
        else if (page >= 0)
        {
            var r = _pages[page];
            ScrollTo(new Vector(r.X + pt.X * DipPerPt - a.X, r.Y + pt.Y * DipPerPt - a.Y));
        }
        _surface.InvalidateVisual();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ layout & scrolling

    void Relayout()
    {
        if (_doc == null)
        {
            _pages = Array.Empty<Rect>();
            _extent = default;
            SyncBars();
            _surface.InvalidateVisual();
            return;
        }
        double s = DipPerPt, y = Gap, maxW = 0;
        var rects = new Rect[_doc.PageCount];
        for (int i = 0; i < rects.Length; i++)
        {
            var ps = _doc.PageSize(i);
            double w = Math.Max(1, Math.Round(ps.Width * s)), h = Math.Max(1, Math.Round(ps.Height * s));
            rects[i] = new Rect(0, y, w, h);
            y += h + Gap;
            maxW = Math.Max(maxW, w);
        }
        double totalW = maxW + 2 * Gap;
        double viewW = Math.Max(totalW, Viewport.Width);
        for (int i = 0; i < rects.Length; i++)
            rects[i] = rects[i].WithX(Math.Round((viewW - rects[i].Width) / 2));
        _pages = rects;
        _extent = new Size(totalW, y);
        ScrollTo(_offset);
    }

    internal void OnViewportChanged()
    {
        if (_doc == null) Relayout();
        else if (_mode != ZoomMode.Custom) ApplyFit();
        else Relayout();
    }

    internal void ScrollTo(Vector o)
    {
        double maxX = Math.Max(0, _extent.Width - Viewport.Width), maxY = Math.Max(0, _extent.Height - Viewport.Height);
        _offset = new Vector(Math.Clamp(o.X, 0, maxX), Math.Clamp(o.Y, 0, maxY));
        SyncBars();
        UpdateCurrentPage();
        _surface.InvalidateVisual();
    }

    void SyncBars()
    {
        _syncingBars = true;
        try
        {
            double maxY = Math.Max(0, _extent.Height - Viewport.Height), maxX = Math.Max(0, _extent.Width - Viewport.Width);
            _v.Maximum = maxY; _v.ViewportSize = Viewport.Height; _v.Value = _offset.Y;
            _v.SmallChange = 50; _v.LargeChange = Math.Max(50, Viewport.Height - 50);
            _v.IsVisible = maxY > 0;
            _h.Maximum = maxX; _h.ViewportSize = Viewport.Width; _h.Value = _offset.X;
            _h.SmallChange = 50; _h.LargeChange = Math.Max(50, Viewport.Width - 50);
            _h.IsVisible = maxX > 0;
        }
        finally { _syncingBars = false; }
    }

    (int Page, Point Pt) ViewToPage(Point view)
    {
        var c = view + _offset;
        for (int i = 0; i < _pages.Length; i++)
        {
            var r = _pages[i];
            if (c.Y < r.Bottom + Gap) return (i, new Point((c.X - r.X) / DipPerPt, (c.Y - r.Y) / DipPerPt));
        }
        return (-1, default);
    }

    public void GoToPage(int index)
    {
        if (_doc == null) return;
        index = Math.Clamp(index, 0, _doc.PageCount - 1);
        if (_mode == ZoomMode.FitPage && index != _current)
        {
            _current = index;
            ApplyFit();
        }
        ScrollToPageTop(index);
    }

    void ScrollToPageTop(int index)
    {
        if (index < 0 || index >= _pages.Length) return;
        ScrollTo(new Vector(_offset.X, _pages[index].Y - Gap));
    }

    /// <summary>Makes a rectangle (points) on a page visible, centring it if it was off screen.</summary>
    public void Reveal(int page, PdfRect pts)
    {
        if (page < 0 || page >= _pages.Length) return;
        double s = DipPerPt;
        var pr = _pages[page];
        var r = new Rect(pr.X + pts.X * s, pr.Y + pts.Y * s, Math.Max(1, pts.Width * s), Math.Max(1, pts.Height * s));
        var view = new Rect(new Point(_offset.X, _offset.Y), Viewport).Deflate(20);
        if (!view.Contains(r))
            ScrollTo(new Vector(r.Center.X - Viewport.Width / 2, r.Center.Y - Viewport.Height / 2));
        _surface.InvalidateVisual();
    }

    void UpdateCurrentPage()
    {
        if (_pages.Length == 0) return;
        double probe = _offset.Y + Viewport.Height / 3;
        int page = _pages.Length - 1;
        for (int i = 0; i < _pages.Length; i++)
            if (probe < _pages[i].Bottom + Gap / 2) { page = i; break; }
        if (_offset.Y + Viewport.Height >= _extent.Height - 2) page = _pages.Length - 1;
        if (page != _current)
        {
            _current = page;
            PageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void ScrollBy(double dx, double dy) => ScrollTo(_offset + new Vector(dx, dy));

    internal bool HandleKey(KeyEventArgs e)
    {
        if (_doc == null || Ui.IsCommand(e.KeyModifiers)) return false;
        double line = 60, pageStep = Math.Max(40, Viewport.Height - 60);
        switch (e.Key)
        {
            case Key.Down: ScrollBy(0, line); break;
            case Key.Up: ScrollBy(0, -line); break;
            case Key.Right: ScrollBy(line, 0); break;
            case Key.Left: ScrollBy(-line, 0); break;
            case Key.Space when (e.KeyModifiers & KeyModifiers.Shift) != 0:
            case Key.PageUp: ScrollBy(0, -pageStep); break;
            case Key.Space:
            case Key.PageDown: ScrollBy(0, pageStep); break;
            case Key.Home: GoToPage(0); break;
            case Key.End: ScrollTo(new Vector(_offset.X, _extent.Height)); break;
            case Key.Escape when HasSelection: ClearSelection(); break;
            default: return false;
        }
        return true;
    }

    public void SetHighlights(IReadOnlyList<SearchHit> hits, int active)
    {
        _hits = hits;
        _activeHit = active;
        _surface.InvalidateVisual();
    }

    // ------------------------------------------------------------------ drawing

    static readonly IBrush Backdrop = new SolidColorBrush(Color.FromRgb(0x52, 0x56, 0x59));
    static readonly IBrush Shadow = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    static readonly IBrush HitBrush = new SolidColorBrush(Color.FromArgb(90, 255, 220, 0));
    static readonly IBrush ActiveBrush = new SolidColorBrush(Color.FromArgb(120, 255, 120, 0));
    static readonly IPen ActivePen = new Pen(new SolidColorBrush(Color.FromArgb(220, 230, 90, 0)), 1.5);

    void Draw(DrawingContext ctx)
    {
        var bounds = new Rect(Viewport);
        ctx.FillRectangle(Backdrop, bounds);
        if (_doc == null)
        {
            var text = new FormattedText($"Open a PDF ({Ui.CommandKey}O) or drop one here.\n{App.Tagline}",
                System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 15, Brushes.Gainsboro)
            { TextAlignment = TextAlignment.Center, MaxTextWidth = Math.Max(10, bounds.Width - 40) };
            ctx.DrawText(text, new Point(20, Math.Max(10, (bounds.Height - text.Height) / 2)));
            return;
        }

        _frame++;
        double scale = RenderScale, s = DipPerPt;
        var view = new Rect(new Point(_offset.X, _offset.Y), Viewport);
        for (int i = 0; i < _pages.Length; i++)
        {
            var r = _pages[i];
            if (r.Bottom < view.Top) continue;
            if (r.Top > view.Bottom) break;

            var screen = r.Translate(-_offset);
            ctx.FillRectangle(Shadow, screen.Translate(new Vector(3, 3)));
            ctx.FillRectangle(Brushes.White, screen);

            // Visible part of the page, in device pixels of the page bitmap.
            var visDip = r.Intersect(view).Translate(-new Vector(r.X, r.Y));
            DrawPage(ctx, i, screen, visDip, s * scale);
            DrawHits(ctx, i, screen, s);
            DrawSelection(ctx, i, screen, s);
            if (!_pending.ContainsKey(i)) _chars?.Get(i); // drawn: have its text ready before the pointer gets there
        }
    }

    void DrawPage(DrawingContext ctx, int page, Rect screen, Rect visDip, double pxPerPt)
    {
        var ps = _doc!.PageSize(page);
        int fullW = Math.Max(1, (int)Math.Round(ps.Width * pxPerPt)), fullH = Math.Max(1, (int)Math.Round(ps.Height * pxPerPt));
        var vis = TileLayout.VisiblePixels(visDip.X, visDip.Y, visDip.Width, visDip.Height, fullW / screen.Width, fullW, fullH);
        var visible = new PixelRect(vis.X, vis.Y, vis.Width, vis.Height);
        double rs = RenderScale;
        long viewPx = (long)(Viewport.Width * rs * Viewport.Height * rs);
        bool partial = (long)fullW * fullH > Math.Max(MaxFullPagePixels, viewPx * 3 / 2);
        var full = new PixelRect(0, 0, fullW, fullH);
        var wanted = partial ? Expand(visible, full) : full;

        var entries = _cache.Where(c => c.Page == page).ToList();
        var plan = TileLayout.Pick(
            entries.Select(c => new Tile(c.Scale, c.Region.X, c.Region.Y, c.Region.Width, c.Region.Height)).ToList(),
            pxPerPt, new PxRect(visible.X, visible.Y, visible.Width, visible.Height));
        if (!plan.NeedsRender) { var hit = entries[plan.Draw[0]]; _cache.Remove(hit); _cache.Add(hit); } // LRU touch

        double renderScaling = RenderScale;
        using (ctx.PushClip(screen))
            foreach (int d in plan.Draw)
            {
                var c = entries[d];
                c.LastDrawn = _frame;
                // Sharp tiles sit on whole device pixels; others are stretched until the sharp one arrives.
                var r = TileLayout.Place(new Tile(c.Scale, c.Region.X, c.Region.Y, c.Region.Width, c.Region.Height),
                    pxPerPt, screen.X, screen.Y, screen.Width, ps.Width, renderScaling);
                ctx.DrawImage(c.Bitmap, new Rect(0, 0, c.Region.Width, c.Region.Height), new Rect(r.X, r.Y, r.Width, r.Height));
            }
        bool exact = !plan.NeedsRender;
        if (!exact) Request(page, pxPerPt, wanted);
    }

    static PixelRect Expand(PixelRect v, PixelRect bounds)
    {
        // A quarter of the view extra on each side: small scrolls stay sharp without rendering 4x the screen.
        var r = new PixelRect(v.X - v.Width / 4, v.Y - v.Height / 4, v.Width * 3 / 2, v.Height * 3 / 2);
        return r.Intersect(bounds);
    }

    void DrawHits(DrawingContext ctx, int page, Rect screen, double s)
    {
        for (int h = 0; h < _hits.Count; h++)
        {
            var hit = _hits[h];
            if (hit.Page != page) continue;
            foreach (var rc in hit.Rects)
            {
                var r = new Rect(screen.X + rc.X * s - 1, screen.Y + rc.Y * s - 1, rc.Width * s + 2, rc.Height * s + 2);
                ctx.FillRectangle(h == _activeHit ? ActiveBrush : HitBrush, r);
                if (h == _activeHit) ctx.DrawRectangle(ActivePen, r);
            }
        }
    }

    // ------------------------------------------------------------------ background rendering

    void Request(int page, double scale, PixelRect region)
    {
        if (region.Width <= 0 || region.Height <= 0) return;
        if (_pending.TryGetValue(page, out var p) && Math.Abs(p.Scale - scale) < 1e-6 && p.Region.Contains(region)) return;
        _pending[page] = (scale, region);
        _queue.Add((page, scale, region, _generation));
    }

    void RenderLoop()
    {
        foreach (var job in _queue.GetConsumingEnumerable())
        {
            try
            {
                if (job.Gen != _generation) continue;
                if (!_pending.TryGetValue(job.Page, out var want) || Math.Abs(want.Scale - job.Scale) > 1e-6 || want.Region != job.Region) continue;
                var doc = _doc;
                if (doc == null || job.Page >= doc.PageCount) continue;

                var ps = doc.PageSize(job.Page);
                int fullW = Math.Max(1, (int)Math.Round(ps.Width * job.Scale)), fullH = Math.Max(1, (int)Math.Round(ps.Height * job.Scale));
                var region = job.Region.Intersect(new PixelRect(0, 0, fullW, fullH));
                if (region.Width <= 0 || region.Height <= 0) continue;
                // PDFium draws straight into the bitmap's memory: no managed pixel array per render.
                var bmp = new WriteableBitmap(new PixelSize(region.Width, region.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                using (var fb = bmp.Lock())
                    doc.RenderRegionInto(fb.Address, fb.RowBytes, job.Page, fullW, fullH, region.X, region.Y, region.Width, region.Height);
                int gen = job.Gen;
                Dispatcher.UIThread.Post(() =>
                {
                    _pending.TryRemove(new KeyValuePair<int, (double, PixelRect)>(job.Page, want));
                    if (gen != _generation) { bmp.Dispose(); return; }
                    _cache.Add(new CacheEntry(job.Page, job.Scale, region, bmp));
                    // Stay under the memory budget; images on screen now (and the new one) are kept.
                    var entries = _cache.Select((c, i) => new CacheBudget.Entry(
                        CacheBudget.Bytes(c.Bitmap.PixelSize.Width, c.Bitmap.PixelSize.Height),
                        Math.Abs(c.Scale - job.Scale) > 1e-6,
                        c.LastDrawn == _frame || i == _cache.Count - 1)).ToList();
                    foreach (int i in CacheBudget.Victims(entries, CacheBytes).Reverse())
                    {
                        _cache[i].Bitmap.Dispose();
                        _cache.RemoveAt(i);
                    }
                    _surface.InvalidateVisual();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }
    }

    internal static Bitmap ToBitmap(RenderedImage img)
    {
        var pin = GCHandle.Alloc(img.Pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pin.AddrOfPinnedObject(),
                new PixelSize(img.Width, img.Height), new Vector(96, 96), img.Stride);
        }
        finally { pin.Free(); }
    }

    void ClearCache()
    {
        foreach (var c in _cache) c.Bitmap.Dispose();
        _cache.Clear();
        _pending.Clear();
    }

    // ------------------------------------------------------------------ the drawing surface

    sealed class Surface : Control
    {
        static readonly Cursor Hand = new(StandardCursorType.Hand), IBeam = new(StandardCursorType.Ibeam);

        readonly PdfViewer _owner;
        readonly DispatcherTimer _autoScroll = new() { Interval = TimeSpan.FromMilliseconds(30) };
        Point? _dragFrom;      // dragging the page
        bool _dragged;
        bool _selecting;       // dragging over text
        Point _pointer;

        public Surface(PdfViewer owner)
        {
            _owner = owner;
            Focusable = true;
            ClipToBounds = true;
            Cursor = Hand;
            _autoScroll.Tick += (_, _) => AutoScroll();
        }

        public override void Render(DrawingContext context) => _owner.Draw(context);

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            _owner.OnViewportChanged();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (Ui.IsCommand(e.KeyModifiers))
            {
                if (e.Delta.Y != 0) _owner.ZoomStep(e.Delta.Y > 0 ? 1 : -1, e.GetPosition(this));
            }
            else if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && e.Delta.X == 0)
                _owner.ScrollBy(-e.Delta.Y * 60, 0);
            else
                _owner.ScrollBy(-e.Delta.X * 60, -e.Delta.Y * 60);
            if (_selecting) _owner.ExtendSelection(_pointer);
            e.Handled = true;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Focus();
            var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
            if (kind is not (PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.MiddleButtonPressed)) return;
            _pointer = e.GetPosition(this);
            // The left button selects text; beside text, with a finger and with the middle button the page moves.
            _selecting = kind == PointerUpdateKind.LeftButtonPressed && e.Pointer.Type != PointerType.Touch
                         && _owner.BeginSelection(_pointer, e.ClickCount, extend: (e.KeyModifiers & KeyModifiers.Shift) != 0);
            _dragFrom = _selecting ? null : _pointer;
            _dragged = false;
            e.Pointer.Capture(this);
        }

        /// <summary>Dragging a selection past the edge of the view scrolls, faster the further out the pointer is.</summary>
        void AutoScroll()
        {
            static double Step(double v, double size) => Math.Clamp((v < 0 ? v : v > size ? v - size : 0) * 0.4, -80, 80);
            double dx = Step(_pointer.X, Bounds.Width), dy = Step(_pointer.Y, Bounds.Height);
            if (!_selecting || (dx == 0 && dy == 0)) { _autoScroll.Stop(); return; }
            _owner.ScrollBy(dx, dy);
            _owner.ExtendSelection(_pointer);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var p = _pointer = e.GetPosition(this);
            if (_selecting)
            {
                _owner.ExtendSelection(p);
                if (!new Rect(Bounds.Size).Contains(p)) _autoScroll.Start();
            }
            else if (_dragFrom is { } from)
            {
                _dragged |= p != from;
                _owner.ScrollBy(from.X - p.X, from.Y - p.Y);
                _dragFrom = p;
            }
            else Cursor = _owner.IsOverText(p) ? IBeam : Hand;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_selecting) _owner.ExtendSelection(e.GetPosition(this));
            if (_dragFrom != null && !_dragged && e.InitialPressMouseButton == MouseButton.Left) _owner.ClearSelection(); // a click beside text
            Release();
            e.Pointer.Capture(null);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            Release();
        }

        void Release()
        {
            _dragFrom = null;
            _selecting = false;
            _autoScroll.Stop();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_owner.HandleKey(e)) e.Handled = true;
            else base.OnKeyDown(e);
        }
    }
}
