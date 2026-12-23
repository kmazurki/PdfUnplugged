// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Views.Accessibility;
using Android.Views.Animations;
using Google.Android.Material.Color;
using PdfUnplugged.Core;
using PdfUnplugged.Mobile.Logic;
using Action = System.Action;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;

namespace PdfUnplugged.Mobile;

/// <summary>
/// Continuous page view for touch: drag, fling, pinch, double tap, a scroll handle for long documents, mouse and keyboard.
/// Everything here runs on the UI thread except the drawing of page images, one at a time, in the background.
/// </summary>
[Register("pdfunplugged.mobile.PdfView")]
public sealed partial class PdfView : View
{
    const long MaxFullPagePixels = 4_000_000;  // above this (and the screen's own size) only the visible part is rendered
    const long CacheBytes = 128L << 20;        // rendered page images kept in memory

    sealed record Rendered(int Page, double Scale, PxRect Region, Bitmap Bitmap) { public long LastDrawn { get; set; } }
    readonly record struct Job(int Page, double Scale, PxRect Region);

    readonly float _dp;
    readonly ViewerLayout _layout;
    readonly GestureDetector _gestures;
    readonly ScaleGestureDetector _pinch;
    readonly OverScroller _scroller;
    readonly List<Rendered> _cache = [];
    readonly List<Job> _wanted = [];
    readonly HashSet<int> _failed = [];        // pages that could not be drawn: not tried again and again
    readonly Paint _paper = new() { Color = Color.White };
    readonly Paint _hit = new() { Color = Color.Argb(90, 255, 220, 0) };
    readonly Paint _activeHit = new() { Color = Color.Argb(120, 255, 120, 0) };
    readonly Paint _activeEdge = new(PaintFlags.AntiAlias) { Color = Color.Argb(220, 230, 90, 0) };
    readonly Paint _smooth = new(PaintFlags.FilterBitmap);
    readonly Paint _handle = new(PaintFlags.AntiAlias);
    readonly Rect _src = new();
    readonly RectF _dst = new();

    PdfDoc? _doc;
    long _frame;
    bool _rendering, _pinching, _pinchedSinceDown;
    float _focusX, _focusY;
    ValueAnimator? _zoomAnimation;
    IReadOnlyList<SearchHit> _hits = [];
    int _active = -1;
    int _shownPage = -1;
    int _top, _bottom;

    public event Action? PageChanged;
    /// <summary>A single tap on the page (not a double tap, drag or pinch).</summary>
    public event Action? Tapped;

    public PdfView(Context context, IAttributeSet? attrs) : base(context, attrs)
    {
        _dp = context.Resources!.DisplayMetrics!.Density;
        _layout = new ViewerLayout(gap: Math.Round(8 * _dp), actualSizeScale: 160 * _dp / 72);
        var listener = new Gestures(this);
        _gestures = new GestureDetector(context, listener);
        _gestures.SetOnDoubleTapListener(listener);
        _pinch = new ScaleGestureDetector(context, new Pinch(this));
        _scroller = new OverScroller(context);
        _activeEdge.SetStyle(Paint.Style.Stroke);
        _activeEdge.StrokeWidth = 1.5f * _dp;
        _handle.Color = new Color(MaterialColors.GetColor(this, Resource.Attribute.colorPrimary));
    }

    // ------------------------------------------------------------------ document

    public PdfDoc? Document
    {
        get => _doc;
        set
        {
            _doc = value;
            _scroller.ForceFinished(true);
            _zoomAnimation?.Cancel();
            foreach (var c in _cache) Free(c.Bitmap);
            _cache.Clear();
            _wanted.Clear();
            _failed.Clear();
            _hits = [];
            _active = -1;
            _shownPage = -1;
            ResetSelection();
            _layout.SetPages(value == null ? [] : Enumerable.Range(0, value.PageCount).Select(value.PageSize).ToArray());
            Moved();
        }
    }

    public int PageCount => _layout.PageCount;
    public int CurrentPage => _layout.CurrentPage;
    internal ViewPosition Position { get => _layout.Position; set { _layout.Position = value; Moved(); } }

    /// <summary>How much of the view the bars cover; pages can still be scrolled out from under them.</summary>
    public void SetBars(int top, int bottom)
    {
        (_top, _bottom) = (top, bottom);
        _layout.SetViewport(Width, Height, top, bottom);
        Moved();
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        _scroller.ForceFinished(true);
        _zoomAnimation?.Cancel();
        _layout.SetViewport(w, h, _top, _bottom);
        Moved();
    }

    public void GoToPage(int page) { Stop(); _layout.GoToPage(page); Moved(); }
    public void FitWidth() { Stop(); _layout.FitWidth(); Moved(); }
    public void FitPage() { Stop(); _layout.FitPage(); Moved(); }
    public void ActualSize() { Stop(); _layout.ZoomTo(_layout.ActualSizeScale, Width / 2f, _top); Moved(); }

    public void SetHits(IReadOnlyList<SearchHit> hits, int active)
    {
        (_hits, _active) = (hits, active);
        if (active >= 0 && active < hits.Count)
        {
            Stop();
            var h = hits[active];
            if (h.Rects.Length > 0) _layout.Reveal(h.Page, h.Rects[0]); else _layout.GoToPage(h.Page);
        }
        Moved();
    }

    void Stop()
    {
        _scroller.ForceFinished(true);
        _zoomAnimation?.Cancel();
    }

    /// <summary>The view shows something else now: redraw, and tell the screen when the page number changed.</summary>
    void Moved()
    {
        PostInvalidateOnAnimation();
        _actions?.InvalidateContentRect();
        if (_layout.CurrentPage == _shownPage && _shownPage >= 0) return;
        _shownPage = _layout.CurrentPage;
        Describe();
        PageChanged?.Invoke();
    }

    // ------------------------------------------------------------------ drawing

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        _wanted.Clear();
        if (_doc == null) return;
        _frame++;
        var (first, last) = _layout.VisiblePages();
        for (int i = first; i <= last; i++) DrawPage(canvas, i);
        DrawHandles(canvas);
        DrawHandle(canvas);
        // Everything on screen is sharp: get the next page ready before the reader reaches it.
        if (_wanted.Count == 0 && !_pinching && last >= 0)
            foreach (int next in new[] { last + 1, first - 1 })
                if (next >= 0 && next < _layout.PageCount && !_failed.Contains(next) && WholePage(next) is { } job && !_cache.Exists(c => c.Page == next && Same(c.Scale, job.Scale)))
                {
                    _wanted.Add(job);
                    break;
                }
        RenderNext();
    }

    static bool Same(double a, double b) => Math.Abs(a - b) < 1e-6;

    long FullPageLimit => Math.Max(MaxFullPagePixels, (long)Width * Height * 3 / 2);

    (int W, int H) PixelSize(int page)
    {
        var ps = _doc!.PageSize(page);
        return (Math.Max(1, (int)Math.Round(ps.Width * _layout.Scale)), Math.Max(1, (int)Math.Round(ps.Height * _layout.Scale)));
    }

    Job? WholePage(int page)
    {
        var (w, h) = PixelSize(page);
        return (long)w * h <= FullPageLimit ? new Job(page, _layout.Scale, new PxRect(0, 0, w, h)) : null;
    }

    void DrawPage(Canvas canvas, int page)
    {
        var r = _layout.OnScreen(page);
        double l = Math.Max(0, r.X), t = Math.Max(0, r.Y), right = Math.Min(Width, r.Right), bottom = Math.Min(Height, r.Bottom);
        if (right <= l || bottom <= t) return;
        canvas.DrawRect((float)l, (float)t, (float)right, (float)bottom, _paper);

        double scale = _layout.Scale;
        var (fullW, fullH) = PixelSize(page);
        var visible = TileLayout.VisiblePixels(l - r.X, t - r.Y, right - l, bottom - t, fullW / r.Width, fullW, fullH);
        var mine = _cache.Where(c => c.Page == page).ToList();
        var plan = TileLayout.Pick(mine.Select(c => new Tile(c.Scale, c.Region.X, c.Region.Y, c.Region.Width, c.Region.Height)).ToList(), scale, visible);

        canvas.Save();
        canvas.ClipRect((float)l, (float)t, (float)right, (float)bottom);
        foreach (int i in plan.Draw)
        {
            var c = mine[i];
            c.LastDrawn = _frame;
            var at = TileLayout.Place(new Tile(c.Scale, c.Region.X, c.Region.Y, c.Region.Width, c.Region.Height),
                scale, r.X, r.Y, r.Width, _doc!.PageSize(page).Width, renderScaling: 1);
            _src.Set(0, 0, c.Region.Width, c.Region.Height);
            _dst.Set((float)at.X, (float)at.Y, (float)(at.X + at.Width), (float)(at.Y + at.Height));
            canvas.DrawBitmap(c.Bitmap, _src, _dst, Same(c.Scale, scale) ? null : _smooth);
        }
        DrawHits(canvas, page, r);
        DrawSelection(canvas, page, r);
        canvas.Restore();

        // While fingers are changing the zoom every frame has another scale: stretch what there is, render at the end.
        if (plan.NeedsRender && !_failed.Contains(page) && (!_pinching || plan.Draw.Length == 0))
            _wanted.Add(WholePage(page) ?? new Job(page, scale, Around(visible, fullW, fullH)));
    }

    /// <summary>The visible part plus a quarter on each side, so short drags stay sharp.</summary>
    static PxRect Around(PxRect v, int fullW, int fullH)
    {
        int l = Math.Max(0, v.X - v.Width / 4), t = Math.Max(0, v.Y - v.Height / 4);
        return new(l, t, Math.Min(fullW, v.Right + v.Width / 4) - l, Math.Min(fullH, v.Bottom + v.Height / 4) - t);
    }

    void DrawHits(Canvas canvas, int page, ScreenRect at)
    {
        double s = _layout.Scale;
        float pad = _dp;
        for (int i = 0; i < _hits.Count; i++)
        {
            if (_hits[i].Page != page) continue;
            foreach (var h in _hits[i].Rects)
            {
                _dst.Set((float)(at.X + h.Left * s) - pad, (float)(at.Y + h.Top * s) - pad, (float)(at.X + h.Right * s) + pad, (float)(at.Y + h.Bottom * s) + pad);
                canvas.DrawRect(_dst, i == _active ? _activeHit : _hit);
                if (i == _active) canvas.DrawRect(_dst, _activeEdge);
            }
        }
    }

    // ------------------------------------------------------------------ rendering

    void RenderNext()
    {
        if (_rendering || _wanted.Count == 0 || _doc is not { } doc) return;
        var job = _wanted[0];
        _rendering = true;
        Task.Run(() =>
        {
            Bitmap? bitmap = null;
            try { bitmap = Render(doc, job); }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Warn("PdfUnplugged", $"Page {job.Page + 1} could not be drawn: {ex.Message}"); }
            Post(() =>
            {
                _rendering = false;
                if (bitmap == null || doc != _doc)
                {
                    if (bitmap != null) Free(bitmap);
                    else if (doc == _doc) _failed.Add(job.Page);
                }
                else Keep(new Rendered(job.Page, job.Scale, job.Region, bitmap) { LastDrawn = _frame });
                Invalidate();
            });
        });
    }

    internal static Bitmap Render(PdfDoc doc, int page, int fullW, int fullH, PxRect part)
    {
        var bitmap = Bitmap.CreateBitmap(part.Width, part.Height, Bitmap.Config.Argb8888!)!;
        try
        {
            var pixels = bitmap.LockPixels();
            try { doc.RenderRegionInto(pixels, bitmap.RowBytes, page, fullW, fullH, part.X, part.Y, part.Width, part.Height, order: PixelOrder.Rgba); }
            finally { bitmap.UnlockPixels(); }
            bitmap.HasAlpha = false;
            bitmap.PrepareToDraw();
            return bitmap;
        }
        catch { Free(bitmap); throw; }
    }

    static Bitmap Render(PdfDoc doc, Job job)
    {
        var ps = doc.PageSize(job.Page);
        return Render(doc, job.Page, Math.Max(1, (int)Math.Round(ps.Width * job.Scale)), Math.Max(1, (int)Math.Round(ps.Height * job.Scale)), job.Region);
    }

    void Keep(Rendered r)
    {
        _cache.Add(r);
        var entries = _cache.Select((c, i) => new CacheBudget.Entry(CacheBudget.Bytes(c.Region.Width, c.Region.Height),
            !Same(c.Scale, _layout.Scale), c.LastDrawn == _frame || i == _cache.Count - 1)).ToList();
        foreach (int i in CacheBudget.Victims(entries, CacheBytes).Reverse())
        {
            Free(_cache[i].Bitmap);
            _cache.RemoveAt(i);
        }
    }

    internal static void Free(Bitmap b)
    {
        b.Recycle();
        b.Dispose();
    }

    /// <summary>Gives back everything that is not on screen (Android is short of memory).</summary>
    public void TrimCache()
    {
        _failed.Clear(); // it may have been for want of memory
        for (int i = _cache.Count - 1; i >= 0; i--)
            if (_cache[i].LastDrawn != _frame)
            {
                Free(_cache[i].Bitmap);
                _cache.RemoveAt(i);
            }
    }

    // ------------------------------------------------------------------ touch

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null || _doc == null) return false;
        if (TouchHandle(e) || TouchSelection(e)) return true;
        if (e.ActionMasked == MotionEventActions.Down) _pinchedSinceDown = false;
        _pinch.OnTouchEvent(e);
        _gestures.OnTouchEvent(e);
        return true;
    }

    public override void ComputeScroll()
    {
        if (!_scroller.ComputeScrollOffset()) return;
        _layout.MoveTo(_scroller.CurrX, _scroller.CurrY);
        ShowHandle();
        Moved();
    }

    void ZoomSmoothly(double target, float x, float y)
    {
        Stop();
        bool fit = Same(target, _layout.FitWidthScale);
        var a = ValueAnimator.OfFloat((float)_layout.Scale, (float)target)!;
        a.SetDuration(220);
        a.SetInterpolator(new DecelerateInterpolator());
        a.Update += (_, u) => { _layout.ZoomTo((float)u.Animation!.AnimatedValue!, x, y); Moved(); };
        a.AnimationStart += (_, _) => _pinching = true;
        a.AnimationEnd += (_, _) => // also after a cancel
        {
            _pinching = false;
            if (fit && Math.Abs(_layout.Scale - target) < 1e-3) _layout.FitWidth(); // so that turning the phone fits again
            Moved();
        };
        _zoomAnimation = a;
        a.Start();
    }

    sealed class Gestures(PdfView v) : GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(MotionEvent e) { v.Stop(); return true; }

        public override bool OnScroll(MotionEvent? e1, MotionEvent e2, float dx, float dy)
        {
            if (v._pinching) return false;
            v._layout.ScrollBy(dx, dy);
            v.ShowHandle();
            v.Moved();
            return true;
        }

        public override bool OnFling(MotionEvent? e1, MotionEvent e2, float vx, float vy)
        {
            if (v._pinchedSinceDown) return false;
            var (x, y) = v._layout.Offset;
            var b = v._layout.Bounds;
            v._scroller.Fling((int)x, (int)y, (int)-vx, (int)-vy, (int)b.MinX, (int)b.MaxX, (int)Math.Floor(b.MinY), (int)Math.Ceiling(b.MaxY));
            v.PostInvalidateOnAnimation();
            return true;
        }

        public override void OnLongPress(MotionEvent e) => v.OnLongPress(e.GetX(), e.GetY());

        public override bool OnSingleTapConfirmed(MotionEvent e)
        {
            if (v.HasSelection) v.ClearSelection(); else v.Tapped?.Invoke();
            return true;
        }

        // On the finger's way up: holding the second tap and dragging is a one-finger zoom.
        public override bool OnDoubleTapEvent(MotionEvent e)
        {
            if (e.ActionMasked == MotionEventActions.Up && !v._pinchedSinceDown) v.ZoomSmoothly(v._layout.DoubleTapScale(), e.GetX(), e.GetY());
            return true;
        }
    }

    sealed class Pinch(PdfView v) : ScaleGestureDetector.SimpleOnScaleGestureListener
    {
        public override bool OnScaleBegin(ScaleGestureDetector d)
        {
            v._pinching = v._pinchedSinceDown = true;
            (v._focusX, v._focusY) = (d.FocusX, d.FocusY);
            return true;
        }

        public override bool OnScale(ScaleGestureDetector d)
        {
            v._layout.ScrollBy(v._focusX - d.FocusX, v._focusY - d.FocusY); // two fingers also drag
            (v._focusX, v._focusY) = (d.FocusX, d.FocusY);
            v._layout.ZoomTo(v._layout.Scale * d.ScaleFactor, d.FocusX, d.FocusY);
            v.Moved();
            return true;
        }

        public override void OnScaleEnd(ScaleGestureDetector d)
        {
            v._pinching = false;
            v.Moved();
        }
    }

    // ------------------------------------------------------------------ the scroll handle

    long _handleUntil;
    float _handleGrab = -1; // where on the handle the finger is; -1 = not dragging it

    void ShowHandle() => _handleUntil = SystemClock.UptimeMillis() + 1500;

    /// <summary>The handle's rectangle, or null when the document is at most a few screens long.</summary>
    RectF? HandleRect()
    {
        var b = _layout.Bounds;
        double range = b.MaxY - b.MinY, track = Height - _top - _bottom;
        if (range < 3 * track || track < 100 * _dp) return null;
        float h = 48 * _dp, w = 6 * _dp;
        float y = _top + (float)((track - h) * (_layout.Offset.Y - b.MinY) / range);
        return new RectF(Width - w - 4 * _dp, y, Width - 4 * _dp, y + h);
    }

    void DrawHandle(Canvas canvas)
    {
        long left = _handleUntil - SystemClock.UptimeMillis();
        if ((left <= 0 && _handleGrab < 0) || HandleRect() is not { } r) return;
        _handle.Alpha = _handleGrab >= 0 ? 255 : (int)Math.Clamp(left * 255 / 400, 0, 220);
        canvas.DrawRoundRect(r, r.Width() / 2, r.Width() / 2, _handle);
        if (_handleGrab < 0) PostInvalidateDelayed(left > 400 ? left - 400 : 16);
    }

    bool TouchHandle(MotionEvent e)
    {
        float y = e.GetY();
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                if (SystemClock.UptimeMillis() > _handleUntil || HandleRect() is not { } r) return false;
                if (e.GetX() < Width - 40 * _dp || y < r.Top - 8 * _dp || y > r.Bottom + 8 * _dp) return false;
                Stop();
                _handleGrab = Math.Clamp(y - r.Top, 0, r.Height());
                Invalidate();
                return true;
            case MotionEventActions.Move when _handleGrab >= 0:
                var b = _layout.Bounds;
                double track = Height - _top - _bottom - 48 * _dp;
                _layout.MoveTo(_layout.Offset.X, b.MinY + (y - _handleGrab - _top) / track * (b.MaxY - b.MinY));
                Moved();
                return true;
            case MotionEventActions.Up or MotionEventActions.Cancel when _handleGrab >= 0:
                _handleGrab = -1;
                ShowHandle();
                Invalidate();
                return true;
            default:
                return _handleGrab >= 0;
        }
    }

    // ------------------------------------------------------------------ mouse, keyboard

    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (e?.ActionMasked != MotionEventActions.Scroll) return base.OnGenericMotionEvent(e);
        float v = e.GetAxisValue(Axis.Vscroll), h = e.GetAxisValue(Axis.Hscroll), step = 64 * _dp;
        if ((e.MetaState & MetaKeyStates.CtrlOn) != 0) _layout.ZoomTo(_layout.Scale * Math.Pow(1.2, v), e.GetX(), e.GetY());
        else if ((e.MetaState & MetaKeyStates.ShiftOn) != 0) _layout.ScrollBy(-v * step, 0);
        else _layout.ScrollBy(h * step, -v * step);
        ShowHandle();
        Moved();
        return true;
    }

    public override bool OnKeyDown(Keycode key, KeyEvent? e)
    {
        double screen = Math.Max(1, Height - _top - _bottom) * 0.9, line = 60 * _dp;
        switch (key)
        {
            case Keycode.PageDown or Keycode.Space when e?.IsShiftPressed != true: _layout.ScrollBy(0, screen); break;
            case Keycode.PageUp or Keycode.Space: _layout.ScrollBy(0, -screen); break;
            case Keycode.DpadDown: _layout.ScrollBy(0, line); break;
            case Keycode.DpadUp: _layout.ScrollBy(0, -line); break;
            case Keycode.DpadLeft: _layout.ScrollBy(-line, 0); break;
            case Keycode.DpadRight: _layout.ScrollBy(line, 0); break;
            case Keycode.MoveHome: _layout.GoToPage(0); break;
            case Keycode.MoveEnd: _layout.MoveTo(_layout.Offset.X, double.MaxValue); break;
            default: return base.OnKeyDown(key, e);
        }
        ShowHandle();
        Moved();
        return true;
    }

    // ------------------------------------------------------------------ screen readers

    /// <summary>Tells a screen reader the page number and, when one is in use, the text on the page.</summary>
    async void Describe()
    {
        if (_doc is not { } doc || _shownPage < 0) { ContentDescription = null; return; }
        int page = _shownPage;
        var context = Context!;
        string title = context.Text(Resource.String.page_of_spoken, page + 1, doc.PageCount);
        ContentDescription = title;
        if (context.GetSystemService(Context.AccessibilityService) is not AccessibilityManager { IsTouchExplorationEnabled: true }) return;
        try
        {
            var text = await Task.Run(() => doc.PageText(page));
            if (doc == _doc && page == _shownPage) ContentDescription = $"{title}. {text}";
        }
        catch (Exception) { /* no text to read out */ }
    }

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info == null || _doc == null) return;
        info.Scrollable = true;
        if (CurrentPage < PageCount - 1) info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionScrollForward!);
        if (CurrentPage > 0) info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionScrollBackward!);
    }

    public override bool PerformAccessibilityAction(Android.Views.Accessibility.Action action, Bundle? arguments)
    {
        if (action == Android.Views.Accessibility.Action.ScrollForward) { GoToPage(CurrentPage + 1); return true; }
        if (action == Android.Views.Accessibility.Action.ScrollBackward) { GoToPage(CurrentPage - 1); return true; }
        return base.PerformAccessibilityAction(action, arguments);
    }
}
