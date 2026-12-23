// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using PdfUnplugged.Core;

namespace PdfUnplugged;

/// <summary>Selecting and copying text.</summary>
public sealed partial class PdfViewer
{
    const double TextReach = 2; // DIPs from a letter at which the pointer still counts as on it

    static readonly IBrush SelectionBrush = new SolidColorBrush(Color.FromArgb(85, 0, 110, 230));

    TextSelection? _selection;
    PageCharsCache? _chars;

    public bool HasSelection => _selection is { IsEmpty: false };

    void ResetSelection()
    {
        _selection = null;
        _chars = null;
        if (_doc == null) return;
        var chars = new PageCharsCache(_doc, a => Dispatcher.UIThread.Post(a));
        var selection = new TextSelection(chars.Get);
        chars.Loaded += selection.PageLoaded;
        selection.Changed += _surface.InvalidateVisual;
        (_chars, _selection) = (chars, selection);
    }

    /// <summary>The page at a point of the view and the point on it; beyond the last page, that one.</summary>
    (int Page, Point Pt) PageUnder(Point view)
    {
        var (page, pt) = ViewToPage(view);
        if (page >= 0) return (page, pt);
        var r = _pages[^1];
        var c = view + _offset;
        return (_pages.Length - 1, new Point((c.X - r.X) / DipPerPt, (c.Y - r.Y) / DipPerPt));
    }

    internal bool IsOverText(Point view)
    {
        if (_chars == null || _pages.Length == 0) return false;
        var (page, pt) = PageUnder(view);
        return _chars.Get(page)?.CharAt(pt.X, pt.Y, TextReach / DipPerPt) >= 0;
    }

    /// <summary>A press of the mouse button: false when there is no text here.</summary>
    internal bool BeginSelection(Point view, int clicks, bool extend)
    {
        if (_selection == null || _pages.Length == 0) return false;
        if (extend && _selection.CanExtend) { ExtendSelection(view); return true; }
        var (page, pt) = PageUnder(view);
        return _selection.Begin(page, pt.X, pt.Y, TextReach / DipPerPt,
            clicks switch { 1 => SelectBy.Character, 2 => SelectBy.Word, _ => SelectBy.Line });
    }

    internal void ExtendSelection(Point view)
    {
        if (_selection == null || _pages.Length == 0) return;
        var (page, pt) = PageUnder(view);
        _selection.ExtendTo(page, pt.X, pt.Y);
    }

    public void SelectAll() => _selection?.SelectAll(PageCount);
    public void ClearSelection() => _selection?.Clear();

    /// <summary>Puts the selected text on the clipboard.</summary>
    public async Task CopySelection()
    {
        if (_doc is not { } doc || _selection is not { IsEmpty: false } s) return;
        var top = TopLevel.GetTopLevel(this);
        if (top?.Clipboard is not { } clipboard) return;
        var (start, end) = (s.Start, s.End);
        try
        {
            var text = await Task.Run(() => doc.TextBetween(start, end));
            if (string.IsNullOrEmpty(text)) return; // a scan: keep what is on the clipboard
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync(); // so that it outlives the app
        }
        catch (ObjectDisposedException) { } // closed meanwhile
        catch (Exception ex) when (top is Window w) { await Ui.Message(w, $"Couldn't copy the text.\n\n{ex.Message}"); }
    }

    ContextMenu BuildContextMenu()
    {
        var copy = new MenuItem { Header = "Copy", InputGesture = new KeyGesture(Key.C, CommandModifier) };
        var all = new MenuItem { Header = "Select all", InputGesture = new KeyGesture(Key.A, CommandModifier) };
        copy.Click += (_, _) => _ = CopySelection();
        all.Click += (_, _) => SelectAll();
        var menu = new ContextMenu { ItemsSource = new[] { copy, all } };
        menu.Opening += (_, e) =>
        {
            e.Cancel = _doc == null;
            copy.IsEnabled = HasSelection;
        };
        return menu;
    }

    static KeyModifiers CommandModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    void DrawSelection(DrawingContext ctx, int page, Rect screen, double s)
    {
        if (_selection == null) return;
        var rects = _selection.Rects(page);
        if (rects.Count == 0) return;
        // As one shape: lines that overlap a little would show darker stripes.
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.SetFillRule(FillRule.NonZero);
            foreach (var r in rects)
            {
                double l = screen.X + r.Left * s, t = screen.Y + r.Top * s, right = screen.X + r.Right * s, b = screen.Y + r.Bottom * s;
                g.BeginFigure(new Point(l, t), isFilled: true);
                g.LineTo(new Point(right, t));
                g.LineTo(new Point(right, b));
                g.LineTo(new Point(l, b));
                g.EndFigure(isClosed: true);
            }
        }
        using (ctx.PushClip(screen)) ctx.DrawGeometry(SelectionBrush, null, shape);
    }
}
