// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PdfUnplugged.Core;
using PdfUnplugged.Print;

namespace PdfUnplugged;

sealed class MainWindow : Window
{
    readonly PdfViewer _view = new();
    readonly Sidebar _sidebar;
    readonly Border _sidebarHost = new() { BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)), BorderThickness = new Thickness(0, 0, 1, 0) };
    readonly FindBar _find;
    readonly TextBox _pageBox = new() { Width = 52, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _pageCount = new() { Text = "/ 0", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
    readonly ComboBox _zoomBox = new() { Width = 110, VerticalAlignment = VerticalAlignment.Center };
    readonly List<Control> _needsDoc = new();
    PdfDoc? _doc;
    readonly string? _startupFile;
    static readonly string[] ZoomPresets = { "Fit width", "Fit page", "50%", "75%", "100%", "125%", "150%", "200%", "300%", "400%", "800%" };

    public MainWindow(string? startupFile)
    {
        _startupFile = startupFile;
        Title = App.ProductName;
        MinWidth = 480;
        MinHeight = 360;
        var s = App.Settings;
        if (s.Window is { Length: 4 } w && w[2] > 200 && w[3] > 150)
        {
            Position = new PixelPoint(w[0], w[1]);
            Width = w[2];
            Height = w[3];
            WindowStartupLocation = WindowStartupLocation.Manual;
        }
        else
        {
            Width = 1100;
            Height = 900;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (s.Maximized) WindowState = WindowState.Maximized;
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PdfUnplugged/Assets/app.png"))); } catch { }

        _find = new FindBar(_view);
        _sidebar = new Sidebar(_view);
        _sidebarHost.Child = _sidebar;
        _sidebarHost.IsVisible = false; // shown once a document is open, if the user wants it
        var bar = BuildToolbar();
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_sidebarHost, Dock.Left);
        DockPanel.SetDock(_find, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(_sidebarHost);
        dock.Children.Add(_find);
        dock.Children.Add(_view);
        Content = dock;

        _view.PageChanged += (_, _) => UpdatePageUi();
        _view.ZoomChanged += (_, _) => UpdateZoomUi();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var file = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p != null);
            if (file != null) OpenFile(file);
        });
        Opened += (_, _) =>
        {
            if (_startupFile != null) OpenFile(_startupFile);
            _view.FocusView();
            if (SnapshotMode.Target != null) SnapshotMode.Run(this);
        };
        UpdatePageUi();
        UpdateZoomUi();
    }

    Control BuildToolbar()
    {
        Button Btn(string glyph, string tip, Action a, bool needsDoc = true)
        {
            var b = Ui.IconButton(glyph, tip, a);
            if (needsDoc) _needsDoc.Add(b);
            return b;
        }
        string k = Ui.CommandKey;

        _zoomBox.ItemsSource = ZoomPresets;
        _zoomBox.SelectionChanged += (_, _) =>
        {
            if (_zoomBox.SelectedItem is string sel) ApplyZoomText(sel);
        };
        _needsDoc.Add(_zoomBox);

        _pageBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (int.TryParse(_pageBox.Text, out int n)) _view.GoToPage(n - 1);
            UpdatePageUi();
            e.Handled = true;
            _view.FocusView();
        };
        _pageBox.LostFocus += (_, _) => UpdatePageUi();
        _needsDoc.Add(_pageBox);

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children =
            {
                Btn(Ui.Glyph.Sidebar, $"Show or hide pages and contents ({k}B)", ToggleSidebar),
                Sep(),
                Btn(Ui.Glyph.Open, $"Open ({k}O)", () => _ = ShowOpenDialog(), needsDoc: false),
                Btn(Ui.Glyph.Print, $"Print ({k}P)", () => _ = ShowPrint()),
                Sep(),
                Btn(Ui.Glyph.Up, "Previous page (Page Up)", () => _view.GoToPage(_view.CurrentPage - 1)),
                Btn(Ui.Glyph.Down, "Next page (Page Down)", () => _view.GoToPage(_view.CurrentPage + 1)),
                _pageBox, _pageCount,
                Sep(),
                Btn(Ui.Glyph.ZoomOut, $"Zoom out ({k}-)", () => _view.ZoomStep(-1)),
                _zoomBox,
                Btn(Ui.Glyph.ZoomIn, $"Zoom in ({k}+)", () => _view.ZoomStep(+1)),
                Btn(Ui.Glyph.FitWidth, $"Fit width ({k}2)", _view.FitWidth),
                Btn(Ui.Glyph.FitPage, $"Fit page ({k}0)", _view.FitPage),
            },
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children =
            {
                Btn(Ui.Glyph.Find, $"Find ({k}F)", () => _find.OpenBar()),
                Btn(Ui.Glyph.Info, "About " + App.ProductName, () => _ = ShowAbout(), needsDoc: false),
            },
        };
        var dock = new DockPanel { Margin = new Thickness(6, 3) };
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        dock.Children.Add(left);
        return new Border
        {
            Child = dock,
            Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };

        static Control Sep() => new Border { Width = 1, Margin = new Thickness(6, 6), Background = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)) };
    }

    void ApplyZoomText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.StartsWith("Fit w", StringComparison.OrdinalIgnoreCase)) _view.FitWidth();
        else if (text.StartsWith("Fit p", StringComparison.OrdinalIgnoreCase)) _view.FitPage();
        else if (double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
            _view.SetZoom(pct / 100);
        UpdateZoomUi();
    }

    void UpdatePageUi()
    {
        bool has = _doc != null;
        foreach (var c in _needsDoc) c.IsEnabled = has;
        _pageCount.Text = $"/ {_view.PageCount}";
        if (!_pageBox.IsFocused) _pageBox.Text = has ? (_view.CurrentPage + 1).ToString() : "";
    }

    void UpdateZoomUi()
    {
        // Show the live percentage as the placeholder; the list keeps the presets.
        _zoomBox.PlaceholderText = $"{Math.Round(_view.Zoom * 100)}%";
        if (_zoomBox.SelectedItem is string sel && !sel.StartsWith("Fit")) _zoomBox.SelectedItem = null;
        else if (_view.Mode == ZoomMode.Custom) _zoomBox.SelectedItem = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        bool cmd = Ui.IsCommand(e.KeyModifiers), shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool handled = true;
        if (cmd && e.Key == Key.O) _ = ShowOpenDialog();
        else if (cmd && e.Key == Key.P && _doc != null) _ = ShowPrint();
        else if (cmd && e.Key == Key.F && _doc != null) _find.OpenBar();
        else if (e.Key == Key.F3 && _doc != null) _find.Step(shift ? -1 : +1);
        else if (cmd && e.Key == Key.G && _doc != null) { _pageBox.Focus(); _pageBox.SelectAll(); }
        else if (cmd && e.Key == Key.C && _view.HasSelection) _ = _view.CopySelection();
        else if (cmd && e.Key == Key.A && _doc != null) _view.SelectAll();
        else if (cmd && e.Key is Key.OemPlus or Key.Add) _view.ZoomStep(+1);
        else if (cmd && e.Key is Key.OemMinus or Key.Subtract) _view.ZoomStep(-1);
        else if (cmd && e.Key is Key.D0 or Key.NumPad0) _view.FitPage();
        else if (cmd && e.Key is Key.D1 or Key.NumPad1) _view.SetZoom(1);
        else if (cmd && e.Key is Key.D2 or Key.NumPad2) _view.FitWidth();
        else if (cmd && e.Key == Key.W) CloseDocument();
        else if (cmd && e.Key == Key.B && _doc != null) ToggleSidebar();
        else handled = false;
        e.Handled = handled;
        if (!handled) base.OnKeyDown(e);
    }

    async Task ShowOpenDialog()
    {
        var start = App.Settings.LastFolder is { } lf && Directory.Exists(lf) ? await StorageProvider.TryGetFolderFromPathAsync(lf) : null;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open PDF",
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = new[] { new FilePickerFileType("PDF files") { Patterns = new[] { "*.pdf", "*.PDF" }, AppleUniformTypeIdentifiers = new[] { "com.adobe.pdf" }, MimeTypes = new[] { "application/pdf" } }, FilePickerFileTypes.All },
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) OpenFile(path);
    }

    public async void OpenFile(string path)
    {
        PdfDoc? doc = null;
        string? password = null;
        while (doc == null)
        {
            try
            {
                doc = await Task.Run(() => PdfDoc.Open(path, password));
            }
            catch (PdfOpenException ex) when (ex.NeedsPassword)
            {
                password = _snapshotPassword != null && password == null
                    ? _snapshotPassword
                    : await Ui.AskPassword(this, Path.GetFileName(path), retry: password != null);
                if (password == null) return;
            }
            catch (Exception ex)
            {
                await Ui.Message(this, $"Couldn't open \"{Path.GetFileName(path)}\".\n\n{ex.Message}");
                return;
            }
        }

        var old = _doc;
        _doc = doc;
        _find.Reset();
        _view.Document = doc;
        _sidebar.SetDocument(doc);
        _sidebarHost.IsVisible = App.Settings.Sidebar;
        _view.SetZoom(1.0); // every document opens at actual size (100%), top of page 1
        old?.Dispose();
        App.Settings.LastFolder = Path.GetDirectoryName(path);
        Title = $"{Path.GetFileName(path)} — {App.ProductName}";
        UpdatePageUi();
        _view.FocusView();
    }

    void ToggleSidebar()
    {
        App.Settings.Sidebar = !App.Settings.Sidebar;
        _sidebarHost.IsVisible = App.Settings.Sidebar && _doc != null;
    }

    void CloseDocument()
    {
        if (_doc == null) return;
        _find.CloseBar();
        _view.Document = null;
        _sidebar.SetDocument(null);
        _sidebarHost.IsVisible = false;
        _doc.Dispose();
        _doc = null;
        Title = App.ProductName;
        UpdatePageUi();
    }

    async Task ShowPrint()
    {
        if (_doc == null) return;
        var dlg = new PrintWindow(_doc, _view.CurrentPage);
        await dlg.ShowDialog(this);
    }

    Task ShowAbout() => AboutWindow.Show(this);

    /// <summary>Scripted steps for <see cref="SnapshotMode"/>. Returns a window to capture instead of this one.</summary>
    internal async Task<Window?> RunSnapshotStep(string cmd, string arg)
    {
        switch (cmd)
        {
            case "zoom": ApplyZoomText(arg); break;
            case "page": _view.GoToPage(int.Parse(arg) - 1); break;
            case "find": _find.OpenBar(); await Task.Delay(300); _find.SetQuery(arg); break;
            case "next": _find.Step(+1); break;
            case "wait": await Task.Delay(int.Parse(arg)); break;
            case "sidebar": ToggleSidebar(); await Task.Delay(500); break;
            case "tab": _sidebar.Choose(contents: arg == "contents"); await Task.Delay(300); break;
            case "max": WindowState = WindowState.Maximized; await Task.Delay(1500); break;
            case "end": _view.ScrollBy(0, 1e9); break;
            case "scroll": // scroll:x/y in DIPs from the top-left; renders settle before the next step
                var xy = arg.Split('/');
                _view.ScrollTo(new Vector(double.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture)));
                await Task.Delay(700);
                break;
            case "select": // select:x1/y1/x2/y2 in DIPs of the page view, like a drag with the mouse
                var at = arg.Split('/').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                for (int i = 0; i < 40 && !_view.BeginSelection(new Point(at[0], at[1]), 1, extend: false); i++) await Task.Delay(50);
                _view.ExtendSelection(new Point(at[2], at[3]));
                break;
            case "password": _snapshotPassword = arg; break;
            case "open": OpenFile(arg); await Task.Delay(800); break;
            case "about" when arg == "licence": _ = AboutWindow.ShowLicence(this); await Task.Delay(800); return null;
            case "about": _ = ShowAbout(); await Task.Delay(800); return null; // captured as the topmost owned window
            case "print":
                if (_doc == null) return null;
                var dlg = new PrintWindow(_doc, _view.CurrentPage);
                _ = dlg.ShowDialog(this);
                await Task.Delay(1500);
                foreach (var s in arg.Split(',', StringSplitOptions.RemoveEmptyEntries)) await dlg.ApplySnapshotSetting(s);
                return dlg;
        }
        return null;
    }

    string? _snapshotPassword;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var s = App.Settings;
        s.Maximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
            s.Window = new[] { Position.X, Position.Y, (int)Width, (int)Height };
        s.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _view.Document = null;
        _doc?.Dispose();
        base.OnClosed(e);
    }
}
