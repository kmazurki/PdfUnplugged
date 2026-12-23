// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Globalization;
using Android.Content;
using Android.Print;
using Android.Text;
using Android.Views;
using Google.Android.Material.AppBar;
using Google.Android.Material.Button;
using Google.Android.Material.MaterialSwitch;
using Google.Android.Material.TextField;
using PdfUnplugged.Core.Printing;
using PdfUnplugged.Mobile.Logic;
using DuplexMode = PdfUnplugged.Core.Printing.DuplexMode;
using Margins = PdfUnplugged.Mobile.Logic.Margins;
using PrintJob = Android.Print.PrintJob;

namespace PdfUnplugged.Mobile;

/// <summary>
/// How to print: pages, layout, colour, both sides, paper, with a live preview. Android's own print screen follows, where
/// the user picks the printer and the number of copies.
/// </summary>
[Activity(Name = "pdfunplugged.mobile.PrintActivity", Exported = false, WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class PrintActivity : BaseActivity
{
    /// <summary>Remembered while the app runs, as on the desktop; every start begins with the defaults.</summary>
    static PrintOptions LastUsed = new();

    /// <summary>The paper sizes offered here; Android's print screen has whatever the printer takes.</summary>
    static readonly (string Name, PrintAttributes.MediaSize Media)[] Papers =
    [
        ("A4", PrintAttributes.MediaSize.IsoA4!), ("A3", PrintAttributes.MediaSize.IsoA3!), ("A5", PrintAttributes.MediaSize.IsoA5!),
        ("A6", PrintAttributes.MediaSize.IsoA6!), ("B5", PrintAttributes.MediaSize.IsoB5!), ("Letter", PrintAttributes.MediaSize.NaLetter!),
        ("Legal", PrintAttributes.MediaSize.NaLegal!), ("Tabloid", PrintAttributes.MediaSize.NaTabloid!),
    ];

    DocumentSession _session = null!;
    PrintOptions _o = null!;
    LinearLayout _options = null!;
    SheetPreview _preview = null!;
    TextView _label = null!;
    View _previous = null!, _next = null!, _print = null!;
    TextInputLayout? _rangeField;
    TextInputEditText? _toSheet;
    PrintPlan? _plan;
    int _index, _generation;
    bool? _lastLandscape;
    bool _building;
    CancellationTokenSource? _debounce;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (DocumentSession.Find(Intent?.GetStringExtra("session")) is not { } session) { Finish(); return; } // Android restarted the app meanwhile
        _session = session;
        if (savedInstanceState == null || session.Printing == null)
        {
            var o = LastUsed.Clone();
            o.Scope = PageScope.All;
            o.CurrentPage = Intent!.GetIntExtra("page", 0);
            o.RangeText = session.Doc.PageCount > 1 ? $"1-{session.Doc.PageCount}" : "1";
            session.Printing = o;
            session.PrintingShown = false;
        }
        _o = session.Printing!;
        _index = savedInstanceState?.GetInt("sheet") ?? 0;

        SetContentView(Resource.Layout.activity_print);
        var toolbar = Get<MaterialToolbar>(Resource.Id.toolbar);
        toolbar.Subtitle = session.Name;
        toolbar.NavigationClick += (_, _) => Finish();
        _options = Get<LinearLayout>(Resource.Id.options);
        _options.SaveFromParentEnabled = false; // rebuilt from the options: the fields share their ids
        _preview = Get<SheetPreview>(Resource.Id.preview);
        _label = Get<TextView>(Resource.Id.sheet_label);
        _previous = Get<View>(Resource.Id.previous_sheet);
        _next = Get<View>(Resource.Id.next_sheet);
        _print = Get<View>(Resource.Id.print);
        _previous.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(+1);
        _preview.Swiped += Step;
        _preview.Resized += () => _preview.Post(ShowSheet);
        _print.Click += (_, _) => Print();
        OnInsets(Get<View>(Resource.Id.root), (bars, keyboard) =>
            Get<View>(Resource.Id.root).SetPadding(bars.Left, bars.Top, bars.Right, Math.Max(bars.Bottom, keyboard.Bottom)));

        BuildOptions();
        LayOut();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutInt("sheet", _index);
    }

    protected override void OnDestroy()
    {
        _debounce?.Cancel();
        _generation++;
        _preview?.Show(null, default, FlipSide.None, false, false);
        base.OnDestroy();
    }

    // ------------------------------------------------------------------ options

    void BuildOptions()
    {
        _building = true;
        int focusScroll = Get<View>(Resource.Id.scroll).ScrollY;
        _options.RemoveAllViews();
        _rangeField = null;
        _toSheet = null;
        string unit = Units.Name;

        Heading(Resource.String.pages);
        Choice([Resource.String.pages_all, Resource.String.pages_current, Resource.String.pages_range], (int)_o.Scope, i => { _o.Scope = (PageScope)i; BuildOptions(); });
        if (_o.Scope == PageScope.Range)
            _rangeField = TextField(GetString(Resource.String.range_label), _o.RangeText, InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
                (t, _) => { _o.RangeText = t.Trim(); return true; }).Field;
        if (_o.Mode != SizingMode.Booklet) // booklets ignore both
        {
            Dropdown(Resource.String.which_pages, Resource.Array.which_pages_items, (int)_o.Subset, i => _o.Subset = (PageSubset)i);
            Switch(Resource.String.last_page_first, 0, _o.Reverse, on => _o.Reverse = on);
        }

        Heading(Resource.String.layout);
        Dropdown(Resource.String.arrangement, Resource.Array.layout_items, (int)_o.Mode, i =>
        {
            _o.Mode = (SizingMode)i;
            if (_o.Mode == SizingMode.Booklet) MatchBookletSides();
            BuildOptions();
        });
        switch (_o.Mode)
        {
            case SizingMode.Size:
                Dropdown(Resource.String.scaling, Resource.Array.scaling_items, (int)_o.Fit, i => { _o.Fit = (FitMode)i; BuildOptions(); });
                if (_o.Fit == FitMode.Custom) Number(GetString(Resource.String.scale_percent), _o.CustomScale, 1, 1000, v => _o.CustomScale = v);
                break;
            case SizingMode.Poster:
                Number(GetString(Resource.String.enlarge_to), _o.PosterScale, 1, 1000, v => _o.PosterScale = v);
                Number(this.Text(Resource.String.overlap, unit), Units.ToUser(_o.PosterOverlap), 0, Units.Metric ? 100 : 4, v => _o.PosterOverlap = Units.FromUser(v));
                Switch(Resource.String.trim_marks, 0, _o.PosterCutMarks, on => _o.PosterCutMarks = on);
                Switch(Resource.String.sheet_numbers, 0, _o.PosterLabels, on => _o.PosterLabels = on);
                Switch(Resource.String.only_large, 0, _o.PosterOnlyLarge, on => _o.PosterOnlyLarge = on);
                break;
            case SizingMode.Multiple:
                (int C, int R)[] grids = [(2, 1), (2, 2), (3, 2), (3, 3), (4, 4)];
                int grid = _customGrid ? -1 : Array.IndexOf(grids, (_o.MultiCols, _o.MultiRows));
                Dropdown(Resource.String.per_sheet, Resource.Array.per_sheet_items, grid < 0 ? grids.Length : grid, i =>
                {
                    _customGrid = i == grids.Length;
                    if (!_customGrid) (_o.MultiCols, _o.MultiRows) = grids[i];
                    BuildOptions();
                });
                if (grid < 0)
                {
                    Number(GetString(Resource.String.columns), _o.MultiCols, 1, 10, v => _o.MultiCols = (int)v, whole: true);
                    Number(GetString(Resource.String.rows), _o.MultiRows, 1, 10, v => _o.MultiRows = (int)v, whole: true);
                }
                Dropdown(Resource.String.order, Resource.Array.order_items, (int)_o.Order, i => _o.Order = (MultiOrder)i);
                Switch(Resource.String.frame_pages, 0, _o.MultiBorder, on => _o.MultiBorder = on);
                break;
            case SizingMode.Booklet:
                Dropdown(Resource.String.sides, Resource.Array.booklet_items, (int)_o.Booklet, i => { _o.Booklet = (BookletSubset)i; MatchBookletSides(); BuildOptions(); });
                Number(GetString(Resource.String.from_sheet), _o.BookletSheetFrom, 1, 9999, v => _o.BookletSheetFrom = (int)v, whole: true);
                _toSheet = Number(GetString(Resource.String.to_sheet), _o.BookletSheetTo > 0 ? _o.BookletSheetTo : BookletSheets(), 1, 9999,
                    v => _o.BookletSheetTo = v >= BookletSheets() ? 0 : (int)v, whole: true);
                Dropdown(Resource.String.spine, Resource.Array.spine_items, _o.BindingRight ? 1 : 0, i => _o.BindingRight = i == 1);
                break;
        }

        Heading(Resource.String.colour);
        Switch(Resource.String.black_and_white, 0, _o.Grayscale, on => _o.Grayscale = on);
        Switch(Resource.String.economy, Resource.String.economy_text, _o.SaveInk, on => _o.SaveInk = on);

        Heading(Resource.String.both_sides);
        Switch(Resource.String.print_both_sides, 0, _o.Duplex != DuplexMode.Off, on =>
        {
            _o.Duplex = !on ? DuplexMode.Off : _o.Mode == SizingMode.Booklet ? DuplexMode.ShortEdge : DuplexRules.DefaultEdge(_lastLandscape == true);
            BuildOptions();
        });
        if (_o.Duplex != DuplexMode.Off)
            Dropdown(Resource.String.flip_on, Resource.Array.flip_items, _o.Duplex == DuplexMode.ShortEdge ? 1 : 0, i => _o.Duplex = i == 1 ? DuplexMode.ShortEdge : DuplexMode.LongEdge);

        if (_o.Mode != SizingMode.Booklet) // a booklet only works one way round
        {
            Heading(Resource.String.orientation);
            Choice([Resource.String.orient_auto, Resource.String.orient_portrait, Resource.String.orient_landscape], (int)_o.Orientation, i => _o.Orientation = (Orient)i);
        }

        Heading(Resource.String.paper);
        Dropdown(GetString(Resource.String.paper_size), Papers.Select(p => $"{p.Name} ({Units.Size(SizeOf(p.Media))})").ToArray(),
            Array.FindIndex(Papers, p => p.Name == Paper.Name), i => Settings.Paper = Papers[i].Name);
        Number(this.Text(Resource.String.margins, unit), Units.ToUser(Settings.Margin), 0, Units.Metric ? 100 : 4, v => Settings.Margin = Units.FromUser(v));

        Heading(Resource.String.troubleshooting);
        Switch(Resource.String.print_as_image, Resource.String.print_as_image_text, _o.PrintAsImage, on => { _o.PrintAsImage = on; BuildOptions(); });
        int[] dpi = [150, 300, 600];
        if (_o.PrintAsImage)
            Dropdown(GetString(Resource.String.resolution), dpi.Select(d => d.ToString()).ToArray(), Math.Max(0, Array.IndexOf(dpi, _o.Dpi)), i => _o.Dpi = dpi[i]);

        Inflate(Resource.Layout.option_note);
        _building = false;
        Get<View>(Resource.Id.scroll).Post(() => Get<View>(Resource.Id.scroll).ScrollTo(0, focusScroll));
    }

    bool _customGrid;

    /// <summary>A booklet needs both sides, flipped on the short edge; one side at a time needs neither.</summary>
    void MatchBookletSides() => _o.Duplex = _o.Booklet == BookletSubset.BothSides ? DuplexMode.ShortEdge : DuplexMode.Off;

    int BookletSheets()
    {
        var pages = PageSelector.Select(new PrintOptions { Scope = _o.Scope, RangeText = _o.RangeText, CurrentPage = _o.CurrentPage }, _session.Doc.PageCount);
        return Math.Max(1, (pages.Count + 3) / 4);
    }

    View Inflate(int layout)
    {
        var v = LayoutInflater.Inflate(layout, _options, false)!;
        _options.AddView(v);
        return v;
    }

    void Heading(int text) => ((TextView)Inflate(Resource.Layout.option_heading)).SetText(text);

    void Choice(int[] labels, int selected, Action<int> set)
    {
        var group = (MaterialButtonToggleGroup)Inflate(Resource.Layout.option_choice);
        int[] ids = [Resource.Id.choice_0, Resource.Id.choice_1, Resource.Id.choice_2];
        for (int i = 0; i < ids.Length; i++) group.FindViewById<Button>(ids[i])!.SetText(labels[i]);
        group.Check(ids[selected]);
        group.ButtonChecked += (_, e) => { if (e.P2) Changed(() => set(Array.IndexOf(ids, e.P1))); };
    }

    void Switch(int title, int details, bool on, Action<bool> set)
    {
        var row = Inflate(Resource.Layout.option_switch);
        var toggle = row.FindViewById<MaterialSwitch>(Resource.Id.toggle)!;
        row.FindViewById<TextView>(Resource.Id.title)!.SetText(title);
        toggle.ContentDescription = GetString(title);
        var more = row.FindViewById<TextView>(Resource.Id.details)!;
        if (details == 0) more.Visibility = ViewStates.Gone; else more.SetText(details);
        toggle.Checked = on;
        row.Click += (_, _) => toggle.Toggle();
        toggle.CheckedChange += (_, e) => Changed(() => set(e.IsChecked));
    }

    void Dropdown(int label, int items, int selected, Action<int> set) => Dropdown(GetString(label), Resources!.GetStringArray(items)!, selected, set);

    void Dropdown(string label, string[] items, int selected, Action<int> set)
    {
        var field = (TextInputLayout)Inflate(Resource.Layout.option_dropdown);
        field.Hint = label;
        var box = field.FindViewById<MaterialAutoCompleteTextView>(Resource.Id.text)!;
        box.SetSimpleItems(items);
        box.SetText(items[Math.Clamp(selected, 0, items.Length - 1)], false);
        box.ItemClick += (_, e) => Changed(() => set(e.Position));
    }

    /// <param name="take">Takes the new text; false marks it as wrong.</param>
    (TextInputLayout Field, TextInputEditText Box) TextField(string label, string text, InputTypes type, Func<string, TextInputLayout, bool> take)
    {
        var field = (TextInputLayout)Inflate(Resource.Layout.option_number);
        field.Hint = label;
        var box = field.FindViewById<TextInputEditText>(Resource.Id.text)!;
        box.InputType = type;
        box.Text = text;
        box.TextChanged += (_, _) =>
        {
            field.Error = null;
            if (!_building && take(box.Text ?? "", field)) Changed(() => { });
        };
        return (field, box);
    }

    TextInputEditText Number(string label, float value, float min, float max, Action<float> set, bool whole = false)
    {
        var type = InputTypes.ClassNumber | (whole ? 0 : InputTypes.NumberFlagDecimal);
        return TextField(label, value.ToString(whole ? "0" : "0.##", CultureInfo.InvariantCulture), type, (text, field) =>
        {
            bool ok = float.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float v) && v >= min && v <= max;
            if (ok) set(v); else field.Error = $"{min:0.##} – {max:0.##}";
            return ok;
        }).Box;
    }

    /// <summary>Applies a change the user made and lays the sheets out again, a moment later in case more follow.</summary>
    async void Changed(Action apply)
    {
        if (_building) return;
        apply();
        _debounce?.Cancel();
        var ct = (_debounce = new CancellationTokenSource()).Token;
        try { await Task.Delay(120, ct); } catch (System.OperationCanceledException) { return; }
        LayOut();
    }

    // ------------------------------------------------------------------ paper and preview

    static (string Name, PrintAttributes.MediaSize Media) Paper =>
        Papers.FirstOrDefault(p => p.Name == Settings.Paper) is { Name: not null } chosen ? chosen : Papers.First(p => p.Name == (Units.Metric ? "A4" : "Letter"));

    static System.Drawing.SizeF SizeOf(PrintAttributes.MediaSize m) => new(PdfPrintAdapter.Points(m.WidthMils), PdfPrintAdapter.Points(m.HeightMils));

    void LayOut()
    {
        var doc = _session.Doc;
        bool rangeOk = _o.Scope != PageScope.Range || PageSelector.TryParse(_o.RangeText, doc.PageCount, out _);
        if (_rangeField != null) _rangeField.Error = rangeOk ? null : GetString(Resource.String.check_range);
        float m = Settings.Margin;
        _plan = PrintPlan.Build(_o, doc.PageCount, doc.PageSize, new PaperSpec(SizeOf(Paper.Media), new Margins(m, m, m, m)));

        if (_toSheet is { IsFocused: false } to && _o.BookletSheetTo == 0 && to.Text != BookletSheets().ToString())
        {
            _building = true;
            to.Text = BookletSheets().ToString(); // "to" follows the last sheet unless the user picked an earlier one
            _building = false;
        }

        // Landscape sheets turn on the short edge, portrait ones on the long edge: set that whenever the orientation
        // changes, keeping what the user picks until it changes again.
        if (_plan.Sheets.Count > 0 && _plan.Landscape != _lastLandscape)
        {
            bool first = _lastLandscape == null;
            _lastLandscape = _plan.Landscape;
            if (_o.Mode != SizingMode.Booklet && _o.Duplex != DuplexMode.Off && _o.Duplex != DuplexRules.DefaultEdge(_plan.Landscape) && !(first && _session.PrintingShown))
            {
                _o.Duplex = DuplexRules.DefaultEdge(_plan.Landscape);
                BuildOptions();
            }
        }
        _session.PrintingShown = true;
        _print.Enabled = _plan.Sheets.Count > 0 && rangeOk;
        ShowSheet();
    }

    void Step(int by)
    {
        if (_plan == null || _index + by < 0 || _index + by >= _plan.Sheets.Count) return;
        _index += by;
        ShowSheet();
    }

    async void ShowSheet()
    {
        int generation = ++_generation;
        if (_plan == null || _preview.Width == 0) return;
        int count = _plan.Sheets.Count;
        _index = Math.Clamp(_index, 0, Math.Max(0, count - 1));
        _previous.Enabled = _index > 0;
        _next.Enabled = _index < count - 1;
        if (count == 0)
        {
            _label.SetText(Resource.String.nothing_to_print);
            _preview.Show(null, default, FlipSide.None, false, false);
            return;
        }
        var sheet = _plan.Sheets[_index];
        var scale = SheetLayout.ScaleText([sheet]);
        _label.Text = this.Text(Resource.String.sheet_of, _index + 1, count) + (scale == null ? "" : "\n" + this.Text(Resource.String.prints_at, scale));
        var (w, h) = _preview.Fit(sheet.Size);
        if (w == 0) return;
        var doc = _session.Doc;
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var one = PrintComposer.Compose(doc, [sheet]);
                return PdfView.Render(one, 0, w, h, new Core.PxRect(0, 0, w, h));
            });
            if (generation != _generation) { PdfView.Free(bitmap); return; }
            _preview.Show(bitmap, sheet.Size, DuplexRules.FlipSideOf(sheet.Landscape, _o.Duplex), _o.Grayscale, _o.SaveInk);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("PdfUnplugged", "No print preview: " + ex.Message);
            if (generation == _generation) _label.SetText(Resource.String.preview_failed);
        }
    }

    // ------------------------------------------------------------------ on to Android's print screen

    void Print()
    {
        _debounce?.Cancel();
        LayOut(); // with whatever was typed last
        if (_plan!.Sheets.Count == 0) return;
        var media = Paper.Media;
        var wishes = new PrintAttributes.Builder()
            .SetMediaSize((_plan.Landscape ? media.AsLandscape() : media.AsPortrait())!)!
            .SetColorMode(_o.Grayscale ? PrintColorMode.Monochrome : PrintColorMode.Color)!
            .SetDuplexMode(_o.Duplex switch
            {
                DuplexMode.Off => Android.Print.DuplexMode.None,
                DuplexMode.ShortEdge => Android.Print.DuplexMode.ShortEdge,
                _ => Android.Print.DuplexMode.LongEdge,
            })!.Build();
        PrintJob? job = null;
        var manager = (PrintManager)GetSystemService(PrintService)!;
        job = manager.Print(_session.Name, new PdfPrintAdapter(_session.Doc, _session.Name, _o.Clone(), Settings.Margin, CacheDir!.AbsolutePath, () =>
        {
            LastUsed = _o.ForNextTime();
            // Back to the document once the job is on its way; stay here if the user came back to change something.
            if (job is { IsCancelled: false } && job.Info?.State is not (null or PrintJobState.Created)) Finish();
        }), wishes);
    }
}
