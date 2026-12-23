// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Content.PM;
using Android.Views;
using AndroidX.Activity;
using AndroidX.Core.View;
using Google.Android.Material.AppBar;
using Google.Android.Material.Snackbar;
using PdfUnplugged.Core;
using PdfUnplugged.Mobile.Logic;
using ActivityFlags = Android.Content.ActivityFlags;
using Uri = Android.Net.Uri;

namespace PdfUnplugged.Mobile;

/// <summary>Shows one document. Opened from the start screen, or by any app that offers a PDF.</summary>
[Activity(Name = "pdfunplugged.mobile.ReaderActivity", Exported = true, WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout
                           | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "content", DataMimeType = "application/pdf")]
public sealed class ReaderActivity : BaseActivity
{
    const int FindItem = 1, ShareItem = 2, PrintItem = 3, GoToItem = 4, FitWidthItem = 5, FitPageItem = 6, ActualSizeItem = 7, AboutItem = 8;

    PdfView _view = null!;
    MaterialToolbar _toolbar = null!;
    View _topBar = null!, _pill = null!, _busy = null!;
    Button _pageNumber = null!;
    FindController _find = null!;
    BackHandler _closeFind = null!, _clearSelection = null!;
    PagesSheet? _pages;
    DocumentSession? _session;
    bool _barsShown = true;
    int _barsTop, _barsBottom, _keyboard;

    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_reader);
        _view = Get<PdfView>(Resource.Id.pdf);
        _toolbar = Get<MaterialToolbar>(Resource.Id.toolbar);
        _topBar = Get<View>(Resource.Id.top_bar);
        _pill = Get<View>(Resource.Id.pill);
        _busy = Get<View>(Resource.Id.busy);
        _pageNumber = Get<Button>(Resource.Id.page_number);
        _find = new FindController(this, _view, Get<View>(Resource.Id.find_bar), _toolbar);
        _closeFind = new BackHandler(() => _find.Close());
        OnBackPressedDispatcher.AddCallback(this, _closeFind);
        _find.Toggled += open => { _closeFind.Enabled = open; ShowPill(); };
        _clearSelection = new BackHandler(() => _view.ClearSelection());
        OnBackPressedDispatcher.AddCallback(this, _clearSelection);
        _view.SelectionChanged += () => _clearSelection.Enabled = _view.HasSelection;
        _view.CopyRequested += Copy;
        _view.NoTextPressed += () => Say(Resource.String.no_text);

        BuildMenu();
        _toolbar.NavigationClick += (_, _) => Finish();
        Get<View>(Resource.Id.show_pages).Click += (_, _) => ShowPages();
        _pageNumber.Click += (_, _) => AskPage();
        _view.PageChanged += ShowPageNumber;
        _view.Tapped += () => { if (!_find.IsOpen) ShowBars(!_barsShown); };

        OnInsets(Get<View>(Resource.Id.root), (bars, keyboard) =>
        {
            _topBar.SetPadding(bars.Left, bars.Top, bars.Right, 0);
            _barsBottom = bars.Bottom;
            _keyboard = keyboard.Bottom;
            var lp = (ViewGroup.MarginLayoutParams)_pill.LayoutParameters!;
            lp.BottomMargin = bars.Bottom + Dp(12);
            _pill.LayoutParameters = lp;
            PlaceBars();
        });
        _topBar.LayoutChange += (_, e) => { if (e.Bottom - e.Top != _barsTop) { _barsTop = e.Bottom - e.Top; _view.Post(PlaceBars); } };

        try { await Load(savedInstanceState); }
        catch (Exception ex)
        {
            if (IsDestroyed) return;
            if (ex is FileNotFoundException && Intent?.Data is { } gone) Drop(gone); // no use offering it again
            await Dialogs.Message(this, GetString(Resource.String.cannot_open), ex.Message);
            Finish();
        }
    }

    int Dp(double v) => (int)(v * Resources!.DisplayMetrics!.Density);

    void PlaceBars() => _view.SetBars(_barsTop, Math.Max(_keyboard, _barsBottom + (_find.IsOpen ? 0 : Dp(80))));

    // ------------------------------------------------------------------ the document

    async Task Load(Bundle? saved)
    {
        Task<string?> Ask(string file, bool retry) => IsDestroyed ? Task.FromResult<string?>(null) : Dialogs.AskPassword(this, file, retry);

        var id = saved?.GetString("session");
        var session = DocumentSession.Find(id);
        bool kept = session != null;
        if (session == null && id != null) session = await DocumentSession.Reopen(id, Ask);
        if (session == null && Intent?.Data is { } uri)
        {
            session = await DocumentSession.Open(this, uri, Ask);
            if (session != null) Remember(uri, session.Name);
        }
        if (IsDestroyed) // replaced while loading (dark mode switched, say): the new screen loads it for itself
        {
            if (!kept) session?.Close();
            return;
        }
        if (session == null) { Finish(); return; }

        _session = session;
        _toolbar.Title = session.Name;
        Title = session.Name;
        _busy.Visibility = ViewStates.Gone;
        _view.Document = session.Doc;
        if (saved?.GetDoubleArray("position") is { Length: 5 } p)
            _view.Position = new ViewPosition((int)p[0], p[1], p[2], p[3], (ViewFit)(int)p[4]);
        foreach (int item in new[] { FindItem, ShareItem, PrintItem, GoToItem, FitWidthItem, FitPageItem, ActualSizeItem })
            _toolbar.Menu!.FindItem(item)!.SetEnabled(true);
        ShowPageNumber();
        ShowPill();
        _view.RequestFocus();
    }

    /// <summary>Puts the file on the recent list, if Android lets the app read it again later.</summary>
    void Remember(Uri uri, string name)
    {
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); }
        catch (Java.Lang.SecurityException) { return; } // a one-time link, such as a mail attachment
        var recent = Settings.Recent;
        foreach (var dropped in recent.Add(uri.ToString()!, name, DateTime.UtcNow)) HomeActivity.Forget(this, dropped.Uri);
        Settings.Recent = recent;
    }

    void Drop(Uri uri)
    {
        var recent = Settings.Recent;
        recent.Remove(uri.ToString()!);
        Settings.Recent = recent;
        HomeActivity.Forget(this, uri.ToString()!);
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (_session == null) return;
        outState.PutString("session", _session.Id);
        var p = _view.Position;
        outState.PutDoubleArray("position", [p.Page, p.X, p.Y, p.Scale, (int)p.Fit]);
    }

    protected override void OnDestroy()
    {
        _find.Cancel();
        _pages?.Dismiss();
        _view.Document = null;
        if (IsFinishing) _session?.Close();
        base.OnDestroy();
    }

    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        if (level >= TrimMemory.UiHidden) _view.TrimCache();
    }

    // ------------------------------------------------------------------ bars

    void BuildMenu()
    {
        var m = _toolbar.Menu!;
        void Add(int id, int title, int icon = 0)
        {
            var item = m.Add(0, id, id, title)!;
            if (icon != 0) item.SetIcon(icon)!.SetShowAsAction(ShowAsAction.Always);
            item.SetEnabled(id == AboutItem);
        }
        Add(FindItem, Resource.String.find, Resource.Drawable.ic_find);
        Add(ShareItem, Resource.String.share, Resource.Drawable.ic_share);
        Add(PrintItem, Resource.String.print);
        Add(GoToItem, Resource.String.go_to_page);
        Add(FitWidthItem, Resource.String.fit_width);
        Add(FitPageItem, Resource.String.fit_page);
        Add(ActualSizeItem, Resource.String.actual_size);
        Add(AboutItem, Resource.String.about);
        _toolbar.MenuItemClick += (_, e) =>
        {
            switch (e.Item!.ItemId)
            {
                case FindItem: _find.Open(); break;
                case ShareItem: Share(); break;
                case PrintItem: Print(); break;
                case GoToItem: AskPage(); break;
                case FitWidthItem: _view.FitWidth(); break;
                case FitPageItem: _view.FitPage(); break;
                case ActualSizeItem: _view.ActualSize(); break;
                case AboutItem: StartActivity(new Intent(this, typeof(AboutActivity))); break;
            }
        };
    }

    /// <summary>Full-screen reading: a tap on the page hides the bars and the status bar, another brings them back.</summary>
    void ShowBars(bool show)
    {
        _barsShown = show;
        _topBar.Animate()!.TranslationY(show ? 0 : -_topBar.Height)!.SetDuration(200)!.Start();
        _topBar.ImportantForAccessibility = show ? ImportantForAccessibility.Auto : ImportantForAccessibility.NoHideDescendants;
        ShowPill();
        var system = WindowCompat.GetInsetsController(Window!, _view)!;
        system.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        if (show) system.Show(WindowInsetsCompat.Type.StatusBars()); else system.Hide(WindowInsetsCompat.Type.StatusBars());
    }

    void ShowPill()
    {
        _pill.Visibility = _session != null && _barsShown && !_find.IsOpen ? ViewStates.Visible : ViewStates.Gone;
        PlaceBars();
    }

    void ShowPageNumber()
    {
        if (_view.PageCount == 0) return;
        _pageNumber.Text = this.Text(Resource.String.page_of, _view.CurrentPage + 1, _view.PageCount);
        _pageNumber.ContentDescription = this.Text(Resource.String.page_of_spoken, _view.CurrentPage + 1, _view.PageCount) + ". " + GetString(Resource.String.go_to_page);
    }

    // ------------------------------------------------------------------ actions

    async void AskPage()
    {
        var text = await Dialogs.AskText(this, GetString(Resource.String.go_to_page), null, this.Text(Resource.String.page_range_hint, _view.PageCount),
            Resource.String.go, Android.Text.InputTypes.ClassNumber);
        if (int.TryParse(text, out int n)) _view.GoToPage(n - 1);
    }

    void ShowPages()
    {
        if (_session == null || _pages != null) return;
        _pages = new PagesSheet(this, _session.Doc, _view.CurrentPage, page => _view.GoToPage(page));
        _pages.DismissEvent += (_, _) => _pages = null;
        _pages.Show();
    }

    void Share()
    {
        if (_session == null) return;
        try
        {
            var uri = _session.ShareUri(this);
            var send = new Intent(Intent.ActionSend).SetType("application/pdf")!
                .PutExtra(Intent.ExtraStream, uri)!
                .PutExtra(Intent.ExtraSubject, _session.Name)!
                .AddFlags(ActivityFlags.GrantReadUriPermission)!;
            send.ClipData = ClipData.NewRawUri(_session.Name, uri); // lets the share sheet show the file, and grants access to it
            StartActivity(Intent.CreateChooser(send, (string?)null));
        }
        catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.IllegalArgumentException or IOException)
        {
            Say(Resource.String.cannot_share);
        }
    }

    void Say(int text)
    {
        var bar = Snackbar.Make(_view, text, Snackbar.LengthLong);
        if (_pill.Visibility == ViewStates.Visible) bar.SetAnchorView(_pill);
        bar.Show();
    }

    /// <summary>Puts the selected text on the clipboard.</summary>
    async void Copy()
    {
        if (_session?.Doc is not { } doc || !_view.HasSelection) return;
        var (start, end) = _view.SelectedRange;
        const int Limit = 200_000; // characters: Android's clipboard takes less than a megabyte
        try
        {
            var text = await Task.Run(() => doc.TextBetween(start, end, Limit));
            if (IsDestroyed) return;
            if (text == null) { Say(Resource.String.too_much_text); return; }
            if (text.Length == 0) { Say(Resource.String.no_text); return; }
            ((ClipboardManager)GetSystemService(ClipboardService)!).PrimaryClip = ClipData.NewPlainText(_session?.Name, text);
            _view.ClearSelection();
            if (!OperatingSystem.IsAndroidVersionAtLeast(33)) Say(Resource.String.copied); // newer ones show what was copied
        }
        catch (ObjectDisposedException) { } // closed meanwhile
    }

    void Print()
    {
        if (_session == null) return;
        StartActivity(new Intent(this, typeof(PrintActivity)).PutExtra("session", _session.Id)!.PutExtra("page", _view.CurrentPage));
    }

    public override bool OnKeyShortcut(Keycode keyCode, KeyEvent? e)
    {
        if (_session == null) return base.OnKeyShortcut(keyCode, e);
        switch (keyCode)
        {
            case Keycode.F: _find.Open(); return true;
            case Keycode.G: AskPage(); return true;
            case Keycode.P: Print(); return true;
            case Keycode.C when _view.HasSelection: Copy(); return true;
            case Keycode.A when CurrentFocus is not EditText: _view.SelectAll(); return true; // an empty search box passes it on
            case Keycode.Num0: _view.FitPage(); return true;
            case Keycode.Num1: _view.ActualSize(); return true;
            case Keycode.Num2: _view.FitWidth(); return true;
            default: return base.OnKeyShortcut(keyCode, e);
        }
    }

    sealed class BackHandler(Action back) : OnBackPressedCallback(false)
    {
        public override void HandleOnBackPressed() => back();
    }
}
