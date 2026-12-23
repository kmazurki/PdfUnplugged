// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Google.Android.Material.Color;
using PdfUnplugged.Core.Printing;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;

namespace PdfUnplugged.Mobile;

/// <summary>One sheet of paper as it will be printed, with a dotted line on the edge it turns over on.</summary>
[Register("pdfunplugged.mobile.SheetPreview")]
public sealed class SheetPreview : View
{
    readonly float _dp;
    readonly Paint _paper = new() { Color = Color.White };
    readonly Paint _edge = new(PaintFlags.AntiAlias) { StrokeWidth = 1 };
    readonly Paint _image = new(PaintFlags.FilterBitmap);
    readonly Paint _dots = new(PaintFlags.AntiAlias);
    readonly TextPaintLabel _label;
    readonly GestureDetector _gestures;
    Bitmap? _bitmap;
    System.Drawing.SizeF _sheet;
    FlipSide _flip;

    /// <summary>The view got its size, or another one.</summary>
    public event Action? Resized;
    /// <summary>Swiped to the previous (-1) or next (+1) sheet.</summary>
    public event Action<int>? Swiped;

    sealed record TextPaintLabel(Android.Text.TextPaint Paint, string Text);

    public SheetPreview(Context context, IAttributeSet? attrs) : base(context, attrs)
    {
        _dp = context.Resources!.DisplayMetrics!.Density;
        var ink = new Color(MaterialColors.GetColor(this, Resource.Attribute.colorOnSurfaceVariant));
        _edge.SetStyle(Paint.Style.Stroke);
        _edge.Color = new Color(MaterialColors.GetColor(this, Resource.Attribute.colorOutline));
        _dots.SetStyle(Paint.Style.Stroke);
        _dots.StrokeWidth = 1.5f * _dp;
        _dots.Color = ink;
        _dots.SetPathEffect(new DashPathEffect([3 * _dp, 3 * _dp], 0));
        _label = new(new Android.Text.TextPaint(PaintFlags.AntiAlias)
        {
            Color = ink, TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 11, context.Resources.DisplayMetrics), TextAlign = Paint.Align.Center,
        }, context.GetString(Resource.String.flip_here));
        _gestures = new GestureDetector(context, new Swipe(this));
    }

    float Room => 28 * _dp; // around the paper, for the flip line

    /// <summary>The size in pixels at which a sheet (points) is shown.</summary>
    public (int W, int H) Fit(System.Drawing.SizeF sheet)
    {
        float k = Math.Min((Width - 2 * Room) / sheet.Width, (Height - 2 * Room) / sheet.Height);
        return k <= 0 ? (0, 0) : (Math.Max(1, (int)(sheet.Width * k)), Math.Max(1, (int)(sheet.Height * k)));
    }

    /// <summary>Shows a rendered sheet; takes over the bitmap. Null clears the preview.</summary>
    public void Show(Bitmap? bitmap, System.Drawing.SizeF sheet, FlipSide flip, bool grayscale, bool economy)
    {
        if (_bitmap != null) PdfView.Free(_bitmap);
        (_bitmap, _sheet, _flip) = (bitmap, sheet, flip);
        _image.SetColorFilter(Effects(grayscale, economy));
        Invalidate();
    }

    /// <summary>The same arithmetic as ImageOps, which the printed pages go through.</summary>
    static ColorMatrixColorFilter? Effects(bool grayscale, bool economy)
    {
        if (!grayscale && !economy) return null;
        var m = new ColorMatrix();
        if (grayscale)
        {
            float r = 77 / 256f, g = 150 / 256f, b = 29 / 256f;
            m.Set([r, g, b, 0, 0, r, g, b, 0, 0, r, g, b, 0, 0, 0, 0, 0, 1, 0]);
        }
        if (economy) m.PostConcat(new ColorMatrix([.45f, 0, 0, 0, 140.25f, 0, .45f, 0, 0, 140.25f, 0, 0, .45f, 0, 140.25f, 0, 0, 0, 1, 0]));
        return new ColorMatrixColorFilter(m);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        Resized?.Invoke();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (_bitmap == null) return;
        var (w, h) = Fit(_sheet);
        var at = new RectF((Width - w) / 2, (Height - h) / 2, (Width - w) / 2 + w, (Height - h) / 2 + h);
        canvas.DrawRect(at, _paper);
        canvas.DrawBitmap(_bitmap, null, at, _image);
        canvas.DrawRect(at, _edge);
        if (_flip == FlipSide.None) return;

        canvas.Save();
        float length = w;
        if (_flip == FlipSide.Top) canvas.Translate(at.CenterX(), at.Top - 12 * _dp);
        else
        {
            canvas.Translate(at.Left - 12 * _dp, at.CenterY());
            canvas.Rotate(-90);
            length = h;
        }
        float text = _label.Paint.MeasureText(_label.Text) / 2 + 6 * _dp;
        if (length / 2 > text)
        {
            canvas.DrawLine(-length / 2, 0, -text, 0, _dots);
            canvas.DrawLine(text, 0, length / 2, 0, _dots);
        }
        canvas.DrawText(_label.Text, 0, 4 * _dp, _label.Paint);
        canvas.Restore();
    }

    public override bool OnTouchEvent(MotionEvent? e) => e != null && _gestures.OnTouchEvent(e) || base.OnTouchEvent(e);

    sealed class Swipe(SheetPreview v) : GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(MotionEvent e) => true;
        public override bool OnFling(MotionEvent? e1, MotionEvent e2, float vx, float vy)
        {
            if (Math.Abs(vx) < Math.Abs(vy)) return false;
            v.Swiped?.Invoke(vx < 0 ? +1 : -1);
            return true;
        }
    }
}
