// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using PdfUnplugged.Core;
using Action = System.Action;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Path = Android.Graphics.Path;

namespace PdfUnplugged.Mobile;

/// <summary>Selecting text: a long press takes a word, dragging on or moving the two handles takes more.</summary>
public sealed partial class PdfView
{
    static readonly Color SelectionColor = Color.Rgb(0, 110, 230); // on white paper in dark mode too

    readonly Paint _selected = new() { Color = Color.Argb(85, 0, 110, 230) };
    readonly Path _selectedArea = new();
    Drawable? _startHandle, _endHandle;

    TextSelection? _selection;
    PageCharsCache? _chars;
    ActionMode? _actions;
    (int Page, double X, double Y)? _pressed;  // a long press on a page whose text is still being read
    bool _fingerDown, _dragging, _byHandle, _scrolling;
    float _dragX, _dragY, _grabX, _grabY;      // where the drag points at, and how far that is from the finger

    /// <summary>The selection appeared, changed or went away.</summary>
    public event Action? SelectionChanged;
    /// <summary>"Copy" was chosen.</summary>
    public event Action? CopyRequested;
    /// <summary>A long press on a page that has no text, such as a scan.</summary>
    public event Action? NoTextPressed;

    public bool HasSelection => _selection is { IsEmpty: false };
    public (TextPlace Start, TextPlace End) SelectedRange => _selection is { } s ? (s.Start, s.End) : default;

    void ResetSelection()
    {
        HideActions();
        bool had = HasSelection;
        (_selection, _chars, _pressed, _dragging) = (null, null, null, false);
        if (_doc != null)
        {
            var chars = new PageCharsCache(_doc, a => Post(a));
            var selection = new TextSelection(chars.Get);
            chars.Loaded += page =>
            {
                if (chars != _chars) return; // another document by now
                selection.PageLoaded(page);
                if (_pressed is { } p && p.Page == page) SelectWord(p.Page, p.X, p.Y);
            };
            selection.Changed += OnSelectionChanged;
            (_chars, _selection) = (chars, selection);
        }
        if (had) SelectionChanged?.Invoke();
    }

    void OnSelectionChanged()
    {
        if (_dragging && OperatingSystem.IsAndroidVersionAtLeast(27)) PerformHapticFeedback(FeedbackConstants.TextHandleMove);
        if (!HasSelection) HideActions();
        else _actions?.InvalidateContentRect();
        Invalidate();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection() => _selection?.Clear();

    public void SelectAll()
    {
        _selection?.SelectAll(PageCount);
        ShowActions();
    }

    // ------------------------------------------------------------------ fingers

    void OnLongPress(float x, float y)
    {
        if (_chars == null || _pinching) return;
        var (page, px, py) = _layout.ToPage(x, y);
        (_dragX, _dragY) = (x, y);
        _pressed = (page, px, py);
        if (_chars.Get(page) != null) SelectWord(page, px, py); // else when its text has been read
    }

    void SelectWord(int page, double x, double y)
    {
        _pressed = null;
        if (_selection!.Begin(page, x, y, reach: 16 * _dp / _layout.Scale, SelectBy.Word))
        {
            Stop();
            PerformHapticFeedback(FeedbackConstants.LongPress);
            (_grabX, _grabY, _byHandle) = (0, 0, false);
            _dragging = _fingerDown;
            if (_dragging) HideActions(); else ShowActions();
        }
        else if (_chars!.Get(page) is { Count: 0 }) NoTextPressed?.Invoke();
    }

    /// <summary>Handles a touch that belongs to the selection; false for all others.</summary>
    bool TouchSelection(MotionEvent e)
    {
        float x = e.GetX(), y = e.GetY();
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _fingerDown = true;
                _pressed = null;
                if (HandleUnder(x, y) is not { } start || Corner(start) is not { } corner) return false;
                Stop();
                _selection!.Grab(start);
                (_dragging, _byHandle) = (true, true);
                (_grabX, _grabY) = (corner.X - x, corner.Y - 4 * _dp - y); // the text above the handle, not below the finger
                HideActions();
                return true;
            case MotionEventActions.Move when _dragging:
                DragTo(x + _grabX, y + _grabY);
                return true;
            case MotionEventActions.Up or MotionEventActions.Cancel:
                _fingerDown = false;
                if (!_dragging) return false;
                _dragging = false;
                if (!_byHandle) _gestures.OnTouchEvent(e); // it saw the finger come down
                ShowActions();
                return true;
            default:
                return _dragging;
        }
    }

    void DragTo(float x, float y)
    {
        (_dragX, _dragY) = (x, y);
        var (page, px, py) = _layout.ToPage(x, y);
        _selection?.ExtendTo(page, px, py);
        if (_scrolling || EdgePull() == 0) return;
        _scrolling = true;
        PostOnAnimation(new Java.Lang.Runnable(ScrollOn));
    }

    /// <summary>Pixels to scroll per frame while the drag is close to the top or bottom edge.</summary>
    double EdgePull()
    {
        double zone = 32 * _dp, above = _top + zone - _dragY, below = _dragY - (Height - _bottom - zone);
        return Math.Clamp(above > 0 ? -above : Math.Max(0, below), -zone, zone) * 0.3;
    }

    void ScrollOn()
    {
        _scrolling = false;
        if (!_dragging || EdgePull() is var pull && pull == 0) return;
        _layout.ScrollBy(0, pull);
        Moved();
        DragTo(_dragX, _dragY);
    }

    // ------------------------------------------------------------------ handles

    /// <summary>The foot of the first or last selected letter on the screen.</summary>
    PointF? Corner(bool start)
    {
        if (_selection?.EndPoint(start) is not { } end) return null;
        var page = _layout.OnScreen(end.Page);
        return new PointF((float)(page.X + end.Point.X * _layout.Scale), (float)(page.Y + end.Point.Y * _layout.Scale));
    }

    Drawable? HandleOf(bool start)
    {
        if (_startHandle == null)
        {
            using var a = Context!.ObtainStyledAttributes([Android.Resource.Attribute.TextSelectHandleLeft, Android.Resource.Attribute.TextSelectHandleRight]);
            (_startHandle, _endHandle) = (a.GetDrawable(0)?.Mutate(), a.GetDrawable(1)?.Mutate());
            a.Recycle();
            _startHandle?.SetTint(SelectionColor);
            _endHandle?.SetTint(SelectionColor);
        }
        return start ? _startHandle : _endHandle;
    }

    /// <summary>Android's own handles point at the text with their inner corner, a quarter of their width in.</summary>
    bool PlaceHandle(bool start)
    {
        if (HandleOf(start) is not { } d || Corner(start) is not { } c) return false;
        int w = d.IntrinsicWidth, left = (int)(c.X - w * (start ? 0.75f : 0.25f));
        d.SetBounds(left, (int)c.Y, left + w, (int)c.Y + d.IntrinsicHeight);
        return true;
    }

    /// <summary>True for the start handle, false for the end handle, null when neither is under the finger.</summary>
    bool? HandleUnder(float x, float y)
    {
        if (!HasSelection) return null;
        double Distance(bool start)
        {
            if (!PlaceHandle(start)) return double.MaxValue;
            var b = HandleOf(start)!.Bounds;
            double dx = Math.Abs(x - b.ExactCenterX()), dy = Math.Abs(y - b.ExactCenterY());
            return dx <= Math.Max(24 * _dp, b.Width() / 2f) && dy <= Math.Max(24 * _dp, b.Height() / 2f) ? dx + dy : double.MaxValue;
        }
        double toStart = Distance(true), toEnd = Distance(false);
        return toStart == double.MaxValue && toEnd == double.MaxValue ? null : toStart < toEnd;
    }

    void DrawSelection(Canvas canvas, int page, Logic.ScreenRect at)
    {
        if (_selection == null) return;
        var rects = _selection.Rects(page);
        if (rects.Count == 0) return;
        double s = _layout.Scale;
        _selectedArea.Rewind(); // as one shape: lines that overlap a little would show darker stripes
        foreach (var r in rects)
            _selectedArea.AddRect((float)(at.X + r.Left * s), (float)(at.Y + r.Top * s), (float)(at.X + r.Right * s), (float)(at.Y + r.Bottom * s), Path.Direction.Cw!);
        canvas.DrawPath(_selectedArea, _selected);
    }

    void DrawHandles(Canvas canvas)
    {
        if (!HasSelection) return;
        foreach (bool start in new[] { true, false })
            if (PlaceHandle(start)) HandleOf(start)!.Draw(canvas);
    }

    // ------------------------------------------------------------------ the floating menu

    void ShowActions()
    {
        if (HasSelection) _actions ??= StartActionMode(new Actions(this), ActionModeType.Floating);
    }

    void HideActions()
    {
        var actions = _actions;
        _actions = null;
        actions?.Finish();
    }

    sealed class Actions(PdfView v) : ActionMode.Callback2
    {
        const int Copy = 1, SelectPage = 2;

        public override bool OnCreateActionMode(ActionMode? mode, IMenu? menu)
        {
            menu!.Add(0, Copy, 0, Resource.String.copy);
            menu.Add(0, SelectPage, 1, Resource.String.select_page);
            return true;
        }

        public override bool OnPrepareActionMode(ActionMode? mode, IMenu? menu) => false;

        public override bool OnActionItemClicked(ActionMode? mode, IMenuItem? item)
        {
            if (item!.ItemId == Copy) v.CopyRequested?.Invoke();
            else v._selection?.SelectPage(v._selection.Start.Page);
            return true;
        }

        public override void OnDestroyActionMode(ActionMode? mode)
        {
            if (v._actions == mode) v._actions = null;
        }

        /// <summary>The menu keeps clear of the selected text and its handles.</summary>
        public override void OnGetContentRect(ActionMode? mode, View? view, Rect? outRect)
        {
            var area = new RectF();
            double s = v._layout.Scale;
            var (first, last) = v._layout.VisiblePages();
            for (int p = first; p <= last; p++)
            {
                var at = v._layout.OnScreen(p);
                foreach (var r in v._selection?.Rects(p) ?? [])
                    area.Union((float)(at.X + r.Left * s), (float)(at.Y + r.Top * s), (float)(at.X + r.Right * s), (float)(at.Y + r.Bottom * s));
            }
            if (area.IsEmpty) area.Set(0, -2, 1, -1); // scrolled out of view: Android hides the menu
            else if (v.PlaceHandle(start: false)) area.Bottom = Math.Max(area.Bottom, v.HandleOf(start: false)!.Bounds.Bottom);
            outRect!.Set((int)area.Left, (int)area.Top, (int)area.Right, (int)area.Bottom);
        }
    }
}
