// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PdfUnplugged.Core;

namespace PdfUnplugged;

/// <summary>
/// The left bar: page thumbnails and, when the document has one, its table of contents.
/// Thumbnails are rendered only for rows on screen (the list is virtualized) and freed when scrolled away.
/// </summary>
sealed class Sidebar : DockPanel
{
    public const double ThumbWidth = 120;

    readonly PdfViewer _view;
    readonly ToggleButton _pagesTab = Tab("Pages"), _contentsTab = Tab("Contents");
    readonly ListBox _pages = new() { Background = Brushes.Transparent };
    readonly TreeView _contents = new() { Background = Brushes.Transparent };
    readonly ContentControl _body = new();
    readonly UniformGrid _tabs = new() { Rows = 1, Margin = new Thickness(6, 6, 6, 4) };
    PdfDoc? _doc;
    bool _syncing;

    /// <summary>One thumbnail render at a time; ones scrolled away before their turn are skipped.</summary>
    static readonly SemaphoreSlim RenderGate = new(1, 1);

    public Sidebar(PdfViewer view)
    {
        _view = view;
        Width = ThumbWidth + 70;
        Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));

        var tabs = _tabs;
        tabs.Children.Add(_pagesTab);
        tabs.Children.Add(_contentsTab);
        SetDock(tabs, Dock.Top);
        Children.Add(tabs);
        Children.Add(_body);

        _pages.ItemTemplate = new FuncDataTemplate<int>((page, _) => new Thumb(this, page), supportsRecycling: false);
        _pages.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _pages.SelectedIndex >= 0) _view.GoToPage(_pages.SelectedIndex);
        };
        _contents.ItemTemplate = new FuncTreeDataTemplate<OutlineItem>(
            (item, _) => new TextBlock
            {
                Text = item.Title.Length > 0 ? item.Title : "(untitled)",
                TextWrapping = TextWrapping.Wrap, MaxWidth = ThumbWidth + 30,
                Foreground = item.Page >= 0 ? Brushes.Black : Brushes.Gray,
            },
            item => item.Children);
        _contents.SelectionChanged += (_, _) =>
        {
            if (_contents.SelectedItem is OutlineItem { Page: >= 0 } it) _view.GoToPage(it.Page);
        };

        // A tab the user picks is remembered and used for the next documents too.
        _pagesTab.Click += (_, _) => Choose(contents: false);
        _contentsTab.Click += (_, _) => Choose(contents: true);
        _view.PageChanged += (_, _) => SyncToView();
        Show(contents: false);
    }

    static ToggleButton Tab(string text) => new()
    {
        Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
        Padding = new Thickness(0, 4), Margin = new Thickness(1, 0),
    };

    /// <summary>The user picks a tab: show it and remember the choice.</summary>
    internal void Choose(bool contents)
    {
        App.Settings.SidebarContents = contents;
        Show(contents);
    }

    void Show(bool contents)
    {
        _pagesTab.IsChecked = !contents;
        _contentsTab.IsChecked = contents;
        _body.Content = contents ? _contents : _pages;
        if (!contents) SyncToView();
    }

    /// <summary>Shows a document (or none). The table of contents tab appears only when there is one.</summary>
    public void SetDocument(PdfDoc? doc)
    {
        _doc = doc;
        _syncing = true;
        _pages.ItemsSource = doc == null ? null : Enumerable.Range(0, doc.PageCount).ToList();
        IReadOnlyList<OutlineItem> outline = [];
        try { if (doc != null) outline = doc.Outline(); } catch (ObjectDisposedException) { }
        _contents.ItemsSource = outline;
        _syncing = false;
        _tabs.IsVisible = outline.Count > 0; // just thumbnails: no tabs needed
        // Thumbnails unless the user last chose the contents and this document has one. A document
        // without contents leaves that choice alone, so the next one with contents opens on them again.
        Show(contents: outline.Count > 0 && App.Settings.SidebarContents);
    }

    void SyncToView()
    {
        if (_doc == null || _body.Content != _pages) return;
        int page = _view.CurrentPage;
        if (page < 0 || page >= _doc.PageCount || _pages.SelectedIndex == page) return;
        _syncing = true;
        _pages.SelectedIndex = page;
        _pages.ScrollIntoView(page);
        _syncing = false;
    }

    /// <summary>A page thumbnail: rendered when shown, freed when scrolled out of view.</summary>
    sealed class Thumb : StackPanel
    {
        readonly Sidebar _owner;
        readonly int _page;
        readonly Image _image = new() { Stretch = Stretch.Uniform };
        CancellationTokenSource? _cts;

        public Thumb(Sidebar owner, int page)
        {
            _owner = owner;
            _page = page;
            Spacing = 3;
            Margin = new Thickness(4, 6);
            HorizontalAlignment = HorizontalAlignment.Center;
            double h = ThumbWidth * 1.414;
            try
            {
                var size = owner._doc?.PageSize(page);
                if (size is { Width: > 0 } s) h = ThumbWidth * s.Height / s.Width;
            }
            catch (ObjectDisposedException) { }
            Children.Add(new Border
            {
                Width = ThumbWidth, Height = Math.Clamp(h, 20, ThumbWidth * 3), Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0xC4, 0xCC)), BorderThickness = new Thickness(1),
                Child = _image,
            });
            Children.Add(new TextBlock { Text = (page + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 });
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _ = Load();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _cts?.Cancel();
            var old = _image.Source as Bitmap;
            _image.Source = null;
            old?.Dispose();
        }

        async Task Load()
        {
            var doc = _owner._doc;
            if (doc == null || _image.Source != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            WriteableBitmap? bmp = null;
            try
            {
                await RenderGate.WaitAsync(ct);
                try
                {
                    if (ct.IsCancellationRequested) return;
                    bmp = await Task.Run(() =>
                    {
                        var ps = doc.PageSize(_page);
                        int w = Math.Max(1, (int)(ThumbWidth * scale)), h = Math.Max(1, (int)(ThumbWidth * scale * ps.Height / ps.Width));
                        h = Math.Min(h, w * 3);
                        var b = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                        using (var fb = b.Lock()) doc.RenderRegionInto(fb.Address, fb.RowBytes, _page, w, h, 0, 0, w, h);
                        return b;
                    }, ct);
                }
                finally { RenderGate.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            if (bmp == null) return;
            if (ct.IsCancellationRequested || _owner._doc != doc || VisualRoot == null) { bmp.Dispose(); return; }
            _image.Source = bmp;
        }
    }
}
