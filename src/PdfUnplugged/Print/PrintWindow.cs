// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using RectangleF = System.Drawing.RectangleF;
using SizeF = System.Drawing.SizeF;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PdfUnplugged.Core;
using PdfUnplugged.Core.Printing;
using AvBitmap = Avalonia.Media.Imaging.Bitmap;
using AvColor = Avalonia.Media.Color;
using AvSize = Avalonia.Size;

namespace PdfUnplugged.Print;

/// <summary>The print dialog: printer, pages, sizing, two-sided, orientation, with a live preview.</summary>
sealed class PrintWindow : Window
{
    readonly PdfDoc _doc;
    readonly PrintOptions _o;
    readonly IPrintBackend _backend = IPrintBackend.Create();
    PrinterCaps _caps = new(Array.Empty<PaperInfo>(), null, false, true, (12, 12, 12, 12));
    IReadOnlyList<Sheet> _sheets = Array.Empty<Sheet>();
    int _previewIndex;
    int _previewGen;
    bool? _lastLandscape;            // sheet orientation the flip edge was last defaulted for
    Control? _flipMarker;
    bool _loading = true;

    // ---- controls ----
    readonly ComboBox _printer = new() { MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly Button _props = new() { Content = "Properties" };
    readonly Button _advanced = new() { Content = "Advanced" };
    readonly NumericUpDown _copies = Dlg.Number(1, 1, 999, 1, "0");
    readonly CheckBox _collate = new() { Content = "Collate" };
    readonly ComboBox _mediaType = new() { MinWidth = 170, MaxWidth = 260 };
    readonly StackPanel _mediaRow = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(18, 0, 0, 0), IsVisible = false };
    readonly CheckBox _gray = new() { Content = "Print in grayscale (black and white)" };
    readonly CheckBox _saveInk = new() { Content = "Save ink/toner" };

    readonly RadioButton _all = new() { Content = "All", GroupName = "pages" };
    readonly RadioButton _current = new() { Content = "Current page", GroupName = "pages" };
    readonly RadioButton _range = new() { Content = "Pages", GroupName = "pages" };
    readonly TextBox _rangeText = new() { Width = 190 };
    readonly ComboBox _subset = new() { ItemsSource = new[] { "All pages in range", "Odd pages only", "Even pages only" }, Width = 190 };
    readonly CheckBox _reverse = new() { Content = "Reverse pages" };

    readonly ToggleButton[] _modeButtons;
    /// <summary>Remembered while the app runs; every app start begins from the defaults (system printer,
    /// all pages, Size/Fit, two-sided, auto orientation, 1 copy).</summary>
    static PrintOptions SessionOptions = new();

    readonly ContentControl _modePanel = new();
    Control? _sizePanel, _posterPanel, _multiplePanel, _bookletPanel;
    Action? _moreToggle;
    readonly TextBlock _scaleLine = new() { Foreground = new SolidColorBrush(AvColor.FromRgb(0x55, 0x55, 0x55)) };
    // Size
    readonly RadioButton _fit = new() { Content = "Fit", GroupName = "fit" };
    readonly RadioButton _actual = new() { Content = "Actual size", GroupName = "fit" };
    readonly RadioButton _shrink = new() { Content = "Shrink oversized pages", GroupName = "fit" };
    readonly RadioButton _custom = new() { Content = "Custom Scale:", GroupName = "fit" };
    readonly NumericUpDown _customScale = Dlg.Number(100, 1, 1000, 5, "0");
    readonly CheckBox _paperBySize = new() { Content = "Choose paper source by PDF page size" };
    // Poster
    readonly NumericUpDown _tileScale = Dlg.Number(100, 1, 10000, 10, "0");
    readonly NumericUpDown _overlap = Dlg.Number(0, 0, 200, Units.Metric ? 1 : 0.05, Units.Metric ? "0.#" : "0.00");
    readonly CheckBox _cutMarks = new() { Content = "Cut marks" };
    readonly CheckBox _labels = new() { Content = "Labels" };
    readonly CheckBox _onlyLarge = new() { Content = "Tile only large pages" };
    // Multiple
    readonly ComboBox _perSheet = new() { ItemsSource = new[] { "2", "4", "6", "9", "16", "Custom" }, Width = 100 };
    readonly NumericUpDown _cols = Dlg.Number(2, 1, 10, 1, "0");
    readonly NumericUpDown _rows = Dlg.Number(2, 1, 10, 1, "0");
    readonly ComboBox _order = new() { ItemsSource = new[] { "Horizontal", "Horizontal Reversed", "Vertical", "Vertical Reversed" }, Width = 190 };
    readonly CheckBox _border = new() { Content = "Print page border" };
    // Booklet
    readonly ComboBox _bookletSubset = new() { ItemsSource = new[] { "Both sides", "Front side only", "Back side only" }, Width = 190 };
    readonly NumericUpDown _sheetFrom = Dlg.Number(1, 1, 9999, 1, "0");
    readonly NumericUpDown _sheetTo = Dlg.Number(9999, 1, 9999, 1, "0");
    int _bookletSheets;
    readonly ComboBox _binding = new() { ItemsSource = new[] { "Left", "Right" }, Width = 100 };

    readonly CheckBox _duplex = new() { Content = "Print on both sides of paper" };
    readonly RadioButton _longEdge = new() { Content = "Flip on long edge", GroupName = "flip" };
    readonly RadioButton _shortEdge = new() { Content = "Flip on short edge", GroupName = "flip" };
    readonly RadioButton _oAuto = new() { Content = "Auto portrait/landscape", GroupName = "orient" };
    readonly RadioButton _oPortrait = new() { Content = "Portrait", GroupName = "orient" };
    readonly RadioButton _oLandscape = new() { Content = "Landscape", GroupName = "orient" };

    readonly TextBlock _docSize = new() { HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock _paperSize = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 15 };
    readonly Avalonia.Controls.Image _preview = new() { Stretch = Stretch.Uniform };
    readonly Grid _previewHost = new() { Height = 400, ClipToBounds = false };
    readonly Border _previewPaper = new() { Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Slider _slider = new() { Minimum = 1, Maximum = 1, IsSnapToTickEnabled = true, TickFrequency = 1, Width = 200 };
    readonly TextBlock _sheetLabel = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly Button _print = new() { Content = "Print", IsDefault = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly Button _cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly TextBlock _status = new() { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(120) };

    public PrintWindow(PdfDoc doc, int currentPage)
    {
        _doc = doc;
        _o = SessionOptions.Clone();
        _o.Scope = PageScope.All;
        _o.CurrentPage = currentPage;
        _o.RangeText = doc.PageCount > 1 ? $"1 - {doc.PageCount}" : "1";

        Title = "Print";
        Width = 1060;
        Height = 760;
        MinWidth = 900;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _modeButtons = new[] { "Size", "Poster", "Multiple", "Booklet" }
            .Select(t => new ToggleButton { Content = t, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(0, 10) }).ToArray();

        Content = BuildLayout();
        LoadOptionsIntoControls();
        WireEvents();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Rebuild(); };
        Opened += async (_, _) => await LoadPrinters();
    }

    // ================================================================== layout

    static Border Group(string title, Control content, Control? titleExtra = null) => new()
    {
        BorderBrush = new SolidColorBrush(AvColor.FromRgb(0xC8, 0xC8, 0xC8)),
        BorderThickness = new Thickness(1),
        Background = new SolidColorBrush(AvColor.FromRgb(0xF7, 0xF7, 0xF7)),
        Padding = new Thickness(14, 8, 14, 10),
        Child = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15 }, titleExtra ?? new Panel() },
                },
                content,
            },
        },
    };

    static Control Info(string tip)
    {
        var c = new Border { Width = 18, Height = 18, Child = Ui.Icon(Ui.Glyph.Info, 18), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(c, tip);
        return c;
    }

    static StackPanel H(double spacing, params Control[] c)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var x in c) p.Children.Add(x);
        return p;
    }

    static StackPanel V(double spacing, params Control[] c)
    {
        var p = new StackPanel { Spacing = spacing };
        foreach (var x in c) p.Children.Add(x);
        return p;
    }

    static TextBlock L(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center };

    Control BuildLayout()
    {
        var help = new Button { Content = "Help", Foreground = Brushes.RoyalBlue, Background = Brushes.Transparent, Padding = new Thickness(2), Cursor = new Cursor(StandardCursorType.Hand) };
        help.Click += async (_, _) => await Ui.Message(this, HelpText, "Print Help");

        var top = new Border
        {
            BorderBrush = new SolidColorBrush(AvColor.FromRgb(0xC8, 0xC8, 0xC8)), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(AvColor.FromRgb(0xF7, 0xF7, 0xF7)), Padding = new Thickness(14, 10),
            Child = V(10,
                new DockPanel
                {
                    Children =
                    {
                        Dlg.Docked(H(4, help, Info("What each option does: see Help.")), Dock.Right),
                        Dlg.Docked(L("Printer:"), Dock.Left),
                        Dlg.Docked(H(8, _props, _advanced), Dock.Right),
                        new Border { Margin = new Thickness(8, 0, 8, 0), Child = _printer },
                    },
                },
                new DockPanel
                {
                    Children =
                    {
                        Dlg.Docked(H(14, _gray, _saveInk, Info("Save ink/toner prints colours lighter. Grayscale prints everything in shades of grey.")), Dock.Right),
                        H(8, L("Copies:"), _copies, _collate, _mediaRow),
                    },
                }),
        };

        _mediaRow.Children.Add(L("Paper type:"));
        _mediaRow.Children.Add(_mediaType);
        ToolTip.SetTip(_mediaType, "The kind of paper loaded (plain, coated, heavy…), as your printer's driver names it.");

        var pages = Group("Pages to Print", V(8,
            H(18, _all, _current, H(8, _range, _rangeText)),
            MoreOptions(V(6, Dlg.Row("Odd or Even Pages:", _subset, 140), _reverse))));

        var modeGrid = new UniformGrid { Columns = 4, Rows = 1 };
        foreach (var b in _modeButtons) { b.Margin = new Thickness(0, 0, 6, 0); modeGrid.Children.Add(b); }
        var sizing = Group("Page Sizing & Handling", V(10, modeGrid, _modePanel, _scaleLine),
            Info("Size: one page per sheet. Poster: one page across several sheets. Multiple: several pages per sheet. Booklet: fold-and-staple order."));

        var duplex = Group("Two-Sided Printing", V(6, _duplex, H(24, _longEdge, _shortEdge)));
        var orient = Group("Orientation", H(24, _oAuto, _oPortrait, _oLandscape));

        var left = V(8, pages, sizing, duplex, orient);

        // Preview column
        _previewPaper.Child = _preview;
        var prev = Ui.IconButton(Ui.Glyph.Left, "Previous sheet", () => StepPreview(-1));
        var next = Ui.IconButton(Ui.Glyph.Right, "Next sheet", () => StepPreview(+1));
        var previewHost = _previewHost;
        previewHost.Children.Add(_previewPaper);
        var right = new Border
        {
            BorderBrush = new SolidColorBrush(AvColor.FromRgb(0xC8, 0xC8, 0xC8)), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(AvColor.FromRgb(0xF7, 0xF7, 0xF7)), Padding = new Thickness(14, 10),
            Child = V(8,
                _docSize,
                _paperSize,
                previewHost,
                new DockPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { Dlg.Docked(prev, Dock.Left), Dlg.Docked(next, Dock.Right), new Border { Margin = new Thickness(10, 0), Child = _slider } },
                },
                _sheetLabel),
        };

        var pageSetup = new Button { Content = "Page Setup..." };
        pageSetup.Click += async (_, _) => await ShowPageSetup();
        var bottom = new DockPanel
        {
            Margin = new Thickness(0, 10, 0, 0),
            Children =
            {
                Dlg.Docked(pageSetup, Dock.Left),
                Dlg.Docked(H(8, _print, _cancel), Dock.Right),
                new Border { Margin = new Thickness(14, 0), Child = _status },
            },
        };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,380") };
        Grid.SetColumn(right, 2);
        body.Children.Add(new ScrollViewer { Content = left, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        body.Children.Add(right);

        return new DockPanel
        {
            Margin = new Thickness(10),
            Children =
            {
                Dlg.Docked(top, Dock.Top),
                Dlg.Docked(new Border { Height = 8 }, Dock.Top),
                Dlg.Docked(bottom, Dock.Bottom),
                body,
            },
        };
    }

    Control SizePanel() => V(8,
        new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,24,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            Children = { At(_fit, 0, 0), At(_actual, 0, 2), At(_shrink, 1, 0), At(H(6, _custom, _customScale, L("%")), 1, 2) },
        },
        _paperBySize);

    Control PosterPanel() => V(6,
        Dlg.Row("Tile Scale:", H(6, _tileScale, L("%")), 110),
        Dlg.Row("Overlap:", H(6, _overlap, L(Units.Name)), 110),
        H(24, _cutMarks, _labels, _onlyLarge));

    Control MultiplePanel() => V(6,
        Dlg.Row("Pages per sheet:", H(8, _perSheet, _cols, L("by"), _rows), 130),
        Dlg.Row("Page order:", _order, 130),
        _border);

    Control BookletPanel() => V(6,
        Dlg.Row("Booklet subset:", _bookletSubset, 130),
        Dlg.Row("Sheets from:", H(8, _sheetFrom, L("to"), _sheetTo), 130),
        Dlg.Row("Binding:", _binding, 130));

    /// <summary>A small "More Options ⌄" link that shows or hides <paramref name="body"/> (compact, not a big expander box).</summary>
    Control MoreOptions(Control body)
    {
        body.IsVisible = false;
        body.Margin = new Thickness(4, 2, 0, 0);
        var chevron = new ContentControl { Content = Ui.Icon(Ui.Glyph.Down, 14), VerticalAlignment = VerticalAlignment.Center };
        var link = new Button
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = H(4, new TextBlock { Text = "More Options", Foreground = new SolidColorBrush(AvColor.FromRgb(0x1A, 0x5F, 0xB4)) }, chevron),
        };
        _moreToggle = () =>
        {
            body.IsVisible = !body.IsVisible;
            chevron.Content = Ui.Icon(body.IsVisible ? Ui.Glyph.Up : Ui.Glyph.Down, 14);
        };
        link.Click += (_, _) => _moreToggle();
        return V(2, link, body);
    }

    static Control At(Control c, int row, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); return c; }

    static string NoPrinters => OperatingSystem.IsWindows()
        ? "No printers found. Add one in Windows Settings › Printers & scanners."
        : "No printers found. Is CUPS installed and a printer added?";

    const string HelpText =
        "Printer — choose a printer. Properties opens the printer's own settings; Advanced lets you print as an image.\n\n" +
        "Pages to Print — all pages, the page you are looking at, or a list such as 1-3, 7, 10-. More Options prints only odd or even pages, or in reverse order.\n\n" +
        "Size — Fit scales each page to the paper, Actual size prints at 100%, Shrink only scales pages that are too large, Custom Scale uses your percentage.\n\n" +
        "Poster — enlarges a page across several sheets. Overlap repeats a strip on neighbouring sheets; cut marks and labels help assembly.\n\n" +
        "Multiple — prints several pages on each sheet in the order you choose.\n\n" +
        "Booklet — orders pages so the stack can be folded in half and stapled. Print both sides, flipped on the short edge.\n\n" +
        "Two-Sided Printing — flip on the long edge for book-style, short edge for calendar-style.";

    // ================================================================== options <-> controls

    void LoadOptionsIntoControls()
    {
        _copies.Value = _o.Copies;
        _collate.IsChecked = _o.Collate;
        _collate.IsEnabled = _o.Copies > 1;
        _gray.IsChecked = _o.Grayscale;
        _saveInk.IsChecked = _o.SaveInk;
        _all.IsChecked = true;
        _rangeText.Text = _o.RangeText;
        _rangeText.IsEnabled = false;
        _subset.SelectedIndex = (int)_o.Subset;
        _reverse.IsChecked = _o.Reverse;

        (_o.Fit switch { FitMode.Actual => _actual, FitMode.ShrinkOversized => _shrink, FitMode.Custom => _custom, _ => _fit }).IsChecked = true;
        _customScale.Value = (decimal)_o.CustomScale;
        _paperBySize.IsChecked = _o.PaperSourceByPdfSize;
        _tileScale.Value = (decimal)_o.PosterScale;
        _overlap.Value = (decimal)Units.ToUser(_o.PosterOverlap);
        _cutMarks.IsChecked = _o.PosterCutMarks;
        _labels.IsChecked = _o.PosterLabels;
        _onlyLarge.IsChecked = _o.PosterOnlyLarge;
        int per = _o.MultiCols * _o.MultiRows;
        _perSheet.SelectedItem = per switch { 2 => "2", 4 => "4", 6 => "6", 9 => "9", 16 => "16", _ => "Custom" };
        _cols.Value = _o.MultiCols;
        _rows.Value = _o.MultiRows;
        _order.SelectedIndex = (int)_o.Order;
        _border.IsChecked = _o.MultiBorder;
        _bookletSubset.SelectedIndex = (int)_o.Booklet;
        _sheetFrom.Value = Math.Max(1, _o.BookletSheetFrom);
        _binding.SelectedIndex = _o.BindingRight ? 1 : 0;
        _duplex.IsChecked = _o.Duplex != DuplexMode.Off;
        (_o.Duplex == DuplexMode.ShortEdge ? _shortEdge : _longEdge).IsChecked = true;
        (_o.Orientation switch { Orient.Portrait => _oPortrait, Orient.Landscape => _oLandscape, _ => _oAuto }).IsChecked = true;
        SetMode(_o.Mode);
    }

    void SetMode(SizingMode m)
    {
        _o.Mode = m;
        for (int i = 0; i < _modeButtons.Length; i++) _modeButtons[i].IsChecked = i == (int)m;
        // Each panel is built once: its controls are shared fields and can have only one parent.
        _modePanel.Content = m switch
        {
            SizingMode.Poster => _posterPanel ??= PosterPanel(),
            SizingMode.Multiple => _multiplePanel ??= MultiplePanel(),
            SizingMode.Booklet => _bookletPanel ??= BookletPanel(),
            _ => _sizePanel ??= SizePanel(),
        };
        if (m == SizingMode.Booklet) SyncBookletDuplex();
        UpdateEnablement();
        Changed();
    }

    void ReadControls()
    {
        _o.Copies = (int)(_copies.Value ?? 1);
        _o.Collate = _collate.IsChecked == true;
        _o.MediaType = _mediaRow.IsVisible ? _mediaType.SelectedItem as string : null;
        _o.Grayscale = _gray.IsChecked == true;
        _o.SaveInk = _saveInk.IsChecked == true;
        _o.Scope = _current.IsChecked == true ? PageScope.Current : _range.IsChecked == true ? PageScope.Range : PageScope.All;
        _o.RangeText = (_rangeText.Text ?? "").Trim(); // spaces between numbers must not merge "1 3" into 13
        _o.Subset = (PageSubset)Math.Max(0, _subset.SelectedIndex);
        _o.Reverse = _reverse.IsChecked == true;
        _o.Fit = _actual.IsChecked == true ? FitMode.Actual : _shrink.IsChecked == true ? FitMode.ShrinkOversized : _custom.IsChecked == true ? FitMode.Custom : FitMode.Fit;
        _o.CustomScale = (float)(_customScale.Value ?? 100);
        _o.PaperSourceByPdfSize = _paperBySize.IsChecked == true;
        _o.PosterScale = (float)(_tileScale.Value ?? 100);
        _o.PosterOverlap = Units.FromUser((float)(_overlap.Value ?? 0));
        _o.PosterCutMarks = _cutMarks.IsChecked == true;
        _o.PosterLabels = _labels.IsChecked == true;
        _o.PosterOnlyLarge = _onlyLarge.IsChecked == true;
        if (_perSheet.SelectedItem is string per && per != "Custom")
        {
            (_o.MultiCols, _o.MultiRows) = per switch { "2" => (2, 1), "4" => (2, 2), "6" => (3, 2), "9" => (3, 3), _ => (4, 4) };
        }
        else
        {
            _o.MultiCols = (int)(_cols.Value ?? 2);
            _o.MultiRows = (int)(_rows.Value ?? 2);
        }
        _o.Order = (MultiOrder)Math.Max(0, _order.SelectedIndex);
        _o.MultiBorder = _border.IsChecked == true;
        _o.Booklet = (BookletSubset)Math.Max(0, _bookletSubset.SelectedIndex);
        _o.BookletSheetFrom = (int)(_sheetFrom.Value ?? 1);
        _o.BookletSheetTo = (int)(_sheetTo.Value ?? 0);
        _o.BindingRight = _binding.SelectedIndex == 1;
        _o.Duplex = _duplex.IsChecked != true ? DuplexMode.Off : _shortEdge.IsChecked == true ? DuplexMode.ShortEdge : DuplexMode.LongEdge;
        _o.Orientation = _oPortrait.IsChecked == true ? Orient.Portrait : _oLandscape.IsChecked == true ? Orient.Landscape : Orient.Auto;
    }

    void UpdateEnablement()
    {
        _collate.IsEnabled = (_copies.Value ?? 1) > 1;
        _rangeText.IsEnabled = _range.IsChecked == true;
        _customScale.IsEnabled = _custom.IsChecked == true;
        bool custom = _perSheet.SelectedItem as string == "Custom";
        _cols.IsEnabled = _rows.IsEnabled = custom;
        // Windows drivers often under-report duplex units (e.g. optional duplexers), so let the driver decide there.
        bool duplexOk = _caps.CanDuplex || OperatingSystem.IsWindows();
        _duplex.IsEnabled = duplexOk;
        _longEdge.IsEnabled = _shortEdge.IsEnabled = duplexOk && _duplex.IsChecked == true;
        bool booklet = _o.Mode == SizingMode.Booklet;
        _oAuto.IsEnabled = _oPortrait.IsEnabled = _oLandscape.IsEnabled = !booklet;
        _gray.IsEnabled = true;
    }

    void WireEvents()
    {
        for (int i = 0; i < _modeButtons.Length; i++)
        {
            int m = i;
            _modeButtons[i].Click += (_, _) => SetMode((SizingMode)m);
        }
        foreach (var c in new Control[] { _gray, _saveInk, _collate, _all, _current, _range, _reverse, _fit, _actual, _shrink, _custom, _paperBySize,
                     _cutMarks, _labels, _onlyLarge, _border, _duplex, _longEdge, _shortEdge, _oAuto, _oPortrait, _oLandscape })
            if (c is ToggleButton t) t.IsCheckedChanged += (_, _) => { UpdateEnablement(); Changed(); };
        foreach (var n in new[] { _copies, _customScale, _tileScale, _overlap, _cols, _rows, _sheetFrom, _sheetTo })
            n.ValueChanged += (_, _) => { UpdateEnablement(); Changed(); };
        foreach (var cb in new[] { _subset, _perSheet, _order, _bookletSubset, _binding })
            cb.SelectionChanged += (_, _) => { UpdateEnablement(); Changed(); };
        _bookletSubset.SelectionChanged += (_, _) => SyncBookletDuplex();
        _perSheet.SelectionChanged += (_, _) =>
        {
            if (_perSheet.SelectedItem is not string per || per == "Custom") return;
            var (c, r) = per switch { "2" => (2, 1), "4" => (2, 2), "6" => (3, 2), "9" => (3, 3), _ => (4, 4) };
            _cols.Value = c;
            _rows.Value = r;
        };
        _rangeText.TextChanged += (_, _) => Changed();
        _mediaType.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _o.MediaType = _mediaType.SelectedItem as string; // kept at once, so a list refresh can't drop the pick
            Changed();
        };
        _printer.SelectionChanged += async (_, _) => { if (!_loading) await PrinterChanged(); };
        _props.Click += async (_, _) =>
        {
            if (_printer.SelectedItem is not string p) return;
            ReadControls();
            var before = DriverSettings.FromOptions(_o, Paper.Name);
            var after = await _backend.ShowProperties(this, p, before);
            if (after == null) return;
            // Take back whatever the user changed in the printer's own dialog (e.g. one-sided, copies, paper).
            if (DriverSettings.Apply(_o, before, after) is { } paper && _caps.Papers.Any(x => x.Name == paper)) Setup.Paper = paper;
            _loading = true;
            _copies.Value = _o.Copies;
            _collate.IsChecked = _o.Collate;
            _gray.IsChecked = _o.Grayscale;
            _duplex.IsChecked = _o.Duplex != DuplexMode.Off;
            (_o.Duplex == DuplexMode.ShortEdge ? _shortEdge : _longEdge).IsChecked = true;
            (_o.Orientation switch { Orient.Portrait => _oPortrait, Orient.Landscape => _oLandscape, _ => _oAuto }).IsChecked = true;
            _loading = false;
            FillMediaTypes();
            UpdateEnablement();
            Changed();
        };
        _advanced.Click += async (_, _) => { await new AdvancedWindow(_o).ShowDialog<bool>(this); Changed(); };
        _slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_loading) { _previewIndex = (int)_slider.Value - 1; _ = RenderPreview(); }
        };
        _print.Click += async (_, _) => await DoPrint();
        _cancel.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Booklets need both sides flipped on the short edge; set that up when the printer can do it.</summary>
    void SyncBookletDuplex()
    {
        if (_o.Mode != SizingMode.Booklet || !(_caps.CanDuplex || OperatingSystem.IsWindows())) return;
        bool both = _bookletSubset.SelectedIndex == 0;
        _duplex.IsChecked = both;
        if (both) _shortEdge.IsChecked = true;
    }

    // ================================================================== printers & paper

    async Task LoadPrinters()
    {
        _status.Text = "Looking for printers…";
        var (printers, def) = await Task.Run(() => (_backend.Printers(), _backend.DefaultPrinter()));
        _printer.ItemsSource = printers;
        if (printers.Count == 0)
        {
            _status.Text = NoPrinters;
            _print.IsEnabled = false;
        }
        var want = _o.PrinterName is { } last && printers.Contains(last) ? last : def ?? printers.FirstOrDefault();
        _printer.SelectedItem = want;
        _loading = false;
        await PrinterChanged();
    }

    string? _capsFor;

    async Task PrinterChanged(bool force = false)
    {
        if (_printer.SelectedItem is not string p || (p == _capsFor && !force)) return;
        _capsFor = p;
        _o.PrinterName = p;
        _status.Text = "";
        try { _caps = await Task.Run(() => _backend.Caps(p)); }
        catch (Exception ex) { _status.Text = $"Couldn't read the printer's settings: {ex.Message}"; }
        if (_printer.SelectedItem as string != p) return; // another printer was picked meanwhile
        FillMediaTypes();
        if (!_caps.CanDuplex && !OperatingSystem.IsWindows()) _duplex.IsChecked = false;
        if (_o.Mode == SizingMode.Booklet) SyncBookletDuplex();
        UpdateEnablement();
        Changed();
    }

    /// <summary>Lists the printer's paper types; keeps the chosen one if this printer has it, else its default.</summary>
    void FillMediaTypes()
    {
        var types = _caps.MediaTypes ?? [];
        bool was = _loading;
        _loading = true;
        _mediaType.ItemsSource = types;
        _mediaType.SelectedItem = types.Contains(_o.MediaType ?? "") ? _o.MediaType
            : types.Contains(_caps.DefaultMediaType ?? "") ? _caps.DefaultMediaType : types.FirstOrDefault();
        _mediaRow.IsVisible = types.Count > 0;
        _loading = was;
    }

    AppSettings.PageSetup Setup
    {
        get
        {
            var key = _o.PrinterName ?? "";
            if (!App.Settings.PageSetups.TryGetValue(key, out var s)) App.Settings.PageSetups[key] = s = new AppSettings.PageSetup();
            return s;
        }
    }

    PaperInfo Paper
    {
        get
        {
            var name = Setup.Paper ?? _caps.DefaultPaper;
            return _caps.Papers.FirstOrDefault(p => p.Name == name)
                ?? _caps.Papers.FirstOrDefault()
                ?? new PaperInfo("A4", "A4", new SizeF(595, 842));
        }
    }

    RectangleF Printable()
    {
        var s = Paper.Size;
        var hm = _caps.HardMargins;
        var su = Setup;
        float l = Math.Max(su.Left, hm.L), t = Math.Max(su.Top, hm.T), r = Math.Max(su.Right, hm.R), b = Math.Max(su.Bottom, hm.B);
        return RectangleF.FromLTRB(l, t, Math.Max(l + 36, s.Width - r), Math.Max(t + 36, s.Height - b));
    }

    async Task ShowPageSetup()
    {
        if (_caps.Papers.Count == 0) return;
        if (await new PageSetupWindow(_caps, Setup).ShowDialog<bool>(this)) Changed();
    }

    // ================================================================== preview

    void Changed()
    {
        if (_loading) return;
        _debounce.Stop();
        _debounce.Start();
    }

    void Rebuild()
    {
        ReadControls();
        bool rangeOk = _o.Scope != PageScope.Range || PageSelector.TryParse(_o.RangeText, _doc.PageCount, out _);
        _rangeText.BorderBrush = rangeOk ? null : Brushes.Red;
        _sheets = SheetLayout.Build(_o, _doc.PageCount, _doc.PageSize, Paper.Size, Printable());

        if (_o.Mode == SizingMode.Booklet)
        {
            int total = (int)Math.Ceiling(Math.Max(1, PageSelector.Select(new PrintOptions { Scope = _o.Scope, RangeText = _o.RangeText, CurrentPage = _o.CurrentPage }, _doc.PageCount).Count) / 4.0);
            if (total != _bookletSheets)
            {
                // "To" follows the last sheet unless the user picked an earlier one.
                bool wasLast = _bookletSheets == 0 || (int)(_sheetTo.Value ?? 0) >= _bookletSheets;
                _bookletSheets = total;
                _loading = true;
                _sheetFrom.Maximum = total;
                _sheetTo.Maximum = total;
                if (wasLast) _sheetTo.Value = total;
                _loading = false;
                ReadControls();
                _sheets = SheetLayout.Build(_o, _doc.PageCount, _doc.PageSize, Paper.Size, Printable());
            }
        }

        // Landscape sheets turn on the short edge, portrait on the long edge: set that whenever the orientation
        // changes (explicitly or because of the pages), keeping any manual choice until it changes again.
        bool landscape = _sheets.Count > 0 && _sheets.Count(x => x.Landscape) * 2 > _sheets.Count;
        if (landscape != _lastLandscape)
        {
            _lastLandscape = landscape;
            if (_o.Mode != SizingMode.Booklet && _duplex.IsChecked == true)
            {
                _loading = true;
                (DuplexRules.DefaultEdge(landscape) == DuplexMode.ShortEdge ? _shortEdge : _longEdge).IsChecked = true;
                _loading = false;
                _o.Duplex = DuplexRules.DefaultEdge(landscape);
            }
        }

        _scaleLine.Text = SheetLayout.ScaleText(_sheets) is { } scale ? $"Pages print at {scale} of their original size." : "";

        var ps = _doc.PageSize(Math.Clamp(_o.CurrentPage, 0, _doc.PageCount - 1));
        _docSize.Text = $"Document: {Units.Size(ps)}";
        _paperSize.Text = $"{Paper.Display}: {Units.Size(Paper.Size)}";
        _print.IsEnabled = _sheets.Count > 0 && _printer.SelectedItem != null;
        _status.Text = _printer.ItemCount == 0 && !_loading ? NoPrinters
            : _sheets.Count == 0 ? (rangeOk ? "Nothing to print with these settings." : "Check the page range.") : "";

        _loading = true;
        _slider.Maximum = Math.Max(1, _sheets.Count);
        _previewIndex = Math.Clamp(_previewIndex, 0, Math.Max(0, _sheets.Count - 1));
        _slider.Value = _previewIndex + 1;
        _loading = false;
        _ = RenderPreview();
    }

    void StepPreview(int d)
    {
        if (_sheets.Count == 0) return;
        _previewIndex = Math.Clamp(_previewIndex + d, 0, _sheets.Count - 1);
        _loading = true;
        _slider.Value = _previewIndex + 1;
        _loading = false;
        _ = RenderPreview();
    }

    async Task RenderPreview()
    {
        int gen = ++_previewGen;
        _sheetLabel.Text = _sheets.Count == 0 ? "No pages" : $"Page {_previewIndex + 1} of {_sheets.Count}";
        if (_sheets.Count == 0) { _preview.Source = null; return; }

        var sheet = _sheets[_previewIndex];
        const double boxW = 300, boxH = 350; // room around the paper for the flip marker
        double k = Math.Min(boxW / sheet.Size.Width, boxH / sheet.Size.Height);
        double w = sheet.Size.Width * k, h = sheet.Size.Height * k;
        _previewPaper.Width = w + 4;
        _previewPaper.Height = h + 4;
        ShowFlipMarker(DuplexRules.FlipSideOf(sheet.Landscape, _o.Duplex), w + 4, h + 4);

        double scale = RenderScaling;
        int pw = Math.Max(1, (int)(w * scale)), ph = Math.Max(1, (int)(h * scale));
        bool gray = _o.Grayscale, ink = _o.SaveInk;
        var img = await Task.Run(() =>
        {
            using var one = PrintComposer.Compose(_doc, new[] { sheet });
            var r = one.Render(0, pw, ph, gray, forPrint: true);
            if (ink) ImageOps.SaveInk(r.Pixels);
            return r;
        });
        if (gen != _previewGen) return;
        var old = _preview.Source as AvBitmap;
        _preview.Source = PdfViewer.ToBitmap(img);
        _preview.Width = w;
        _preview.Height = h;
        old?.Dispose();
    }

    /// <summary>A dotted "flip goes here" line beside the preview paper, on the edge the sheet turns over.</summary>
    void ShowFlipMarker(FlipSide side, double paperW, double paperH)
    {
        if (_flipMarker != null) _previewHost.Children.Remove(_flipMarker);
        _flipMarker = null;
        if (side == FlipSide.None) return;

        var ink = new SolidColorBrush(AvColor.FromRgb(0x60, 0x60, 0x60));
        Control Dots() => new Border
        {
            ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
            Child = new Avalonia.Controls.Shapes.Line
            {
                StartPoint = new Point(0, 1), EndPoint = new Point(2000, 1), Stroke = ink, StrokeThickness = 1.5,
                StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 2, 2 },
            },
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        var label = new TextBlock { Text = "flip goes here", FontSize = 11, Foreground = ink, Margin = new Thickness(6, 0) };
        Grid.SetColumn(label, 1);
        var right = Dots();
        Grid.SetColumn(right, 2);
        row.Children.Add(Dots());
        row.Children.Add(label);
        row.Children.Add(right);
        ToolTip.SetTip(row, "Two-sided: the sheet turns over along this edge.");

        if (side == FlipSide.Top)
        {
            row.Width = paperW;
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(0, 0, 0, paperH + 26); // centred, then lifted to just above the paper
            _flipMarker = row;
        }
        else
        {
            row.Width = paperH;
            _flipMarker = new LayoutTransformControl
            {
                LayoutTransform = new RotateTransform(-90), Child = row,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, paperW + 26, 0), // just left of the paper
            };
        }
        _previewHost.Children.Add(_flipMarker);
    }

    // ================================================================== printing

    async Task DoPrint()
    {
        ReadControls();
        if (_printer.SelectedItem is not string printer || _sheets.Count == 0) return;
        _print.IsEnabled = false;
        _status.Text = "Preparing…";
        try
        {
            var sheets = SheetLayout.Build(_o, _doc.PageCount, _doc.PageSize, Paper.Size, Printable());
            bool cups = !OperatingSystem.IsWindows();
            var o = _o.Clone();
            // On CUPS the job travels as a PDF; image-only variants carry grayscale/save-ink reliably.
            // They are written page by page to a file, so long documents don't fill memory.
            string? rasterFile = cups && (o.PrintAsImage || o.SaveInk || o.Grayscale)
                ? Path.Combine(Path.GetTempPath(), $"pdfunplugged-{Guid.NewGuid():N}.pdf") : null;
            var composed = await Task.Run(() =>
            {
                var vec = PrintComposer.Compose(_doc, sheets);
                if (rasterFile != null) PrintComposer.RasterizeToFile(vec, rasterFile, o.PrintAsImage ? o.Dpi : 300, o.Grayscale, o.SaveInk);
                return vec;
            });
            using (composed)
            {
                var job = new PrintJob
                {
                    Printer = printer,
                    Copies = o.Copies,
                    Collate = o.Collate,
                    Duplex = o.Duplex,
                    Grayscale = o.Grayscale,
                    MediaType = o.MediaType,
                    Media = o.PaperSourceByPdfSize && o.Mode == SizingMode.Size ? null : Paper.Name,
                    Title = Path.GetFileName(_doc.Path ?? "PDF"),
                };
                _status.Text = "Sending to printer…";
                await _backend.Print(new PrintRequest(composed, sheets, job, o, rasterFile));
            }
            SessionOptions = _o.ForNextTime();
            App.Settings.Save();
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = "";
            _print.IsEnabled = true;
            await Ui.Message(this, "Printing failed.\n\n" + ex.Message);
        }
    }

    // ================================================================== snapshot test hooks

    internal async Task ApplySnapshotSetting(string s)
    {
        var (k, v) = s.Split('=', 2) is { Length: 2 } p ? (p[0], p[1]) : (s, "");
        switch (k)
        {
            case "mode": SetMode(Enum.Parse<SizingMode>(v, true)); break;
            case "per": _perSheet.SelectedItem = v; break;
            case "order": _order.SelectedIndex = int.Parse(v); break;
            case "border": _border.IsChecked = true; break;
            case "tile": _tileScale.Value = decimal.Parse(v); break;
            case "overlap": _overlap.Value = decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
            case "labels": _labels.IsChecked = true; break;
            case "cutmarks": _cutMarks.IsChecked = true; break;
            case "gray": _gray.IsChecked = true; break;
            case "ink": _saveInk.IsChecked = true; break;
            case "actual": _actual.IsChecked = true; break;
            case "range": _range.IsChecked = true; _rangeText.Text = v; break;
            case "sheet": _previewIndex = int.Parse(v) - 1; break;
            case "printer": _printer.SelectedItem = v; await PrinterChanged(force: true); break;
            case "landscape": _oLandscape.IsChecked = true; break;
            case "edge": (v == "short" ? _shortEdge : _longEdge).IsChecked = true; break;
            case "help": _ = Ui.Message(this, HelpText, "Print Help"); break;
            case "fit": _fit.IsChecked = true; break;
            case "paper": _mediaType.SelectedItem = v; break;
            case "more": _moreToggle?.Invoke(); break;
            case "copies":
                _copies.Value = decimal.Parse(v);
                if (Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(_copies).OfType<TextBox>().FirstOrDefault() is { } tb) { tb.Focus(); tb.SelectAll(); }
                break;
            case "go": await DoPrint(); return;
        }
        Rebuild();
    }
}
