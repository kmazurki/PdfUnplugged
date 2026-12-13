// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PdfUnplugged.Core;

namespace PdfUnplugged;

/// <summary>Search strip: type to search, Enter/F3 next, Shift+Enter/Shift+F3 previous, Esc closes.</summary>
sealed class FindBar : Border
{
    readonly TextBox _box = new() { Width = 260, PlaceholderText = "Find in document" };
    readonly CheckBox _case = new() { Content = "Match case" };
    readonly TextBlock _status = new() { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, MinWidth = 90 };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly PdfViewer _view;
    CancellationTokenSource? _cts;
    IReadOnlyList<SearchHit> _hits = Array.Empty<SearchHit>();
    int _index = -1;
    string _searched = "";
    bool _searchedCase;

    public FindBar(PdfViewer view)
    {
        _view = view;
        IsVisible = false;
        Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3));
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0));
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(8, 4);

        var close = Ui.IconButton(Ui.Glyph.Close, "Close (Esc)", CloseBar);
        var dock = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        dock.Children.Add(close);
        dock.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children =
            {
                _box,
                Ui.IconButton(Ui.Glyph.Up, "Previous match (Shift+F3)", () => Step(-1)),
                Ui.IconButton(Ui.Glyph.Down, "Next match (F3)", () => Step(+1)),
                _case, _status,
            },
        });
        Child = dock;

        _box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _case.IsCheckedChanged += (_, _) => Search();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Search(); };
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Step((e.KeyModifiers & KeyModifiers.Shift) != 0 ? -1 : +1); e.Handled = true; }
            else if (e.Key == Key.Escape) { CloseBar(); e.Handled = true; }
        };
    }

    public void OpenBar()
    {
        IsVisible = true;
        Dispatcher.UIThread.Post(() => { _box.Focus(); _box.SelectAll(); }, DispatcherPriority.Input);
    }

    internal void SetQuery(string text) => _box.Text = text;

    public void CloseBar()
    {
        _cts?.Cancel();
        IsVisible = false;
        _view.SetHighlights(Array.Empty<SearchHit>(), -1);
        _searched = "";
        _view.FocusView();
    }

    public void Reset()
    {
        _cts?.Cancel();
        _hits = Array.Empty<SearchHit>();
        _index = -1;
        _searched = "";
        _status.Text = "";
        _view.SetHighlights(_hits, -1);
    }

    public void Step(int dir)
    {
        if (!IsVisible) { OpenBar(); return; }
        if ((_box.Text ?? "") != _searched || _case.IsChecked == true != _searchedCase) { Search(); return; }
        if (_hits.Count == 0) return;
        _index = (_index + dir + _hits.Count) % _hits.Count;
        ShowHit(_index);
    }

    async void Search()
    {
        _cts?.Cancel();
        var doc = _view.Document;
        string q = _box.Text ?? "";
        bool mc = _case.IsChecked == true;
        _searched = q;
        _searchedCase = mc;
        if (doc == null || q.Length == 0)
        {
            _hits = Array.Empty<SearchHit>();
            _status.Text = "";
            _view.SetHighlights(_hits, -1);
            return;
        }
        var cts = _cts = new CancellationTokenSource();
        _status.Text = "Searching…";
        try
        {
            var hits = await Task.Run(() => doc.Find(q, mc, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            _hits = hits;
            if (hits.Count == 0)
            {
                _status.Text = "No matches";
                _view.SetHighlights(hits, -1);
                return;
            }
            int start = 0;
            for (int i = 0; i < hits.Count; i++)
                if (hits[i].Page >= _view.CurrentPage) { start = i; break; }
            _index = start;
            ShowHit(_index);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    void ShowHit(int i)
    {
        _status.Text = $"{i + 1} of {_hits.Count}";
        _view.SetHighlights(_hits, i);
        var h = _hits[i];
        _view.Reveal(h.Page, h.Rects.Length > 0 ? h.Rects[0] : default);
    }
}
