// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Content.PM;
using Android.Text.Format;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.AppBar;
using Google.Android.Material.Dialog;
using Google.Android.Material.FloatingActionButton;
using Google.Android.Material.Snackbar;
using PdfUnplugged.Mobile.Logic;
using Uri = Android.Net.Uri;

namespace PdfUnplugged.Mobile;

/// <summary>Start screen: open a PDF, or one of those opened lately.</summary>
[Activity(Name = "pdfunplugged.mobile.HomeActivity", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop)]
public sealed class HomeActivity : BaseActivity
{
    const int PickFile = 1, ClearItem = 1, AboutItem = 2;
    readonly Adapter _adapter;
    MaterialToolbar _toolbar = null!;
    RecyclerView _list = null!;
    View _empty = null!;

    public HomeActivity() => _adapter = new Adapter(this);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_home);
        _toolbar = Get<MaterialToolbar>(Resource.Id.toolbar);
        _list = Get<RecyclerView>(Resource.Id.recent);
        _empty = Get<View>(Resource.Id.empty);
        _list.SetLayoutManager(new LinearLayoutManager(this));
        _list.SetAdapter(_adapter);

        _toolbar.Menu!.Add(0, ClearItem, 0, Resource.String.clear_recent);
        _toolbar.Menu.Add(0, AboutItem, 1, Resource.String.about);
        _toolbar.MenuItemClick += (_, e) =>
        {
            if (e.Item!.ItemId == AboutItem) StartActivity(new Intent(this, typeof(AboutActivity)));
            else AskClear();
        };

        var open = Get<ExtendedFloatingActionButton>(Resource.Id.open);
        open.Click += (_, _) => Pick();
        int gap = Resources!.DisplayMetrics!.Density is var dp ? (int)(16 * dp) : 0;
        OnInsets(open, (bars, _) =>
        {
            var lp = (ViewGroup.MarginLayoutParams)open.LayoutParameters!;
            lp.BottomMargin = gap + bars.Bottom;
            lp.MarginEnd = gap + (open.LayoutDirection == LayoutDirection.Rtl ? bars.Left : bars.Right);
            open.LayoutParameters = lp;
            _list.SetPadding(bars.Left, 0, bars.Right, bars.Bottom + (int)(96 * dp)); // the last file is not under the button
        });
    }

    protected override void OnResume()
    {
        base.OnResume();
        Reload();
    }

    void Reload()
    {
        _adapter.Items = Settings.Recent.Items;
        _adapter.NotifyDataSetChanged();
        bool any = _adapter.Items.Count > 0;
        _list.Visibility = any ? ViewStates.Visible : ViewStates.Gone;
        _empty.Visibility = any ? ViewStates.Gone : ViewStates.Visible;
        _toolbar.Menu!.FindItem(ClearItem)!.SetVisible(any);
    }

    void Pick()
    {
        var pick = new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("application/pdf")!;
        try { StartActivityForResult(pick, PickFile); }
        catch (ActivityNotFoundException) { Snackbar.Make(_list, Resource.String.no_file_picker, Snackbar.LengthLong).Show(); }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == PickFile && resultCode == Result.Ok && data?.Data is { } uri) Read(uri, data.Flags);
    }

    void Read(Uri uri, ActivityFlags granted = 0) => StartActivity(new Intent(Intent.ActionView, uri, this, typeof(ReaderActivity))
        .AddFlags(ActivityFlags.GrantReadUriPermission | (granted & ActivityFlags.GrantPersistableUriPermission)));

    void Remove(RecentFile file)
    {
        var recent = Settings.Recent;
        recent.Remove(file.Uri);
        Settings.Recent = recent;
        Forget(this, file.Uri);
        Reload();
        Snackbar.Make(_list, Resource.String.removed_from_list, Snackbar.LengthShort).Show();
    }

    void AskClear() => new MaterialAlertDialogBuilder(this).SetTitle(Resource.String.clear_recent)!.SetMessage(Resource.String.clear_recent_text)!
        .SetNegativeButton(Resource.String.cancel, (_, _) => { })!
        .SetPositiveButton(Resource.String.clear, (_, _) =>
        {
            var recent = Settings.Recent;
            foreach (var f in recent.Items) Forget(this, f.Uri);
            recent.Clear();
            Settings.Recent = recent;
            Reload();
        })!.Show();

    /// <summary>Gives back the lasting permission to read a file that is no longer on the list.</summary>
    internal static void Forget(Context context, string uri)
    {
        try { context.ContentResolver!.ReleasePersistableUriPermission(Uri.Parse(uri)!, ActivityFlags.GrantReadUriPermission); }
        catch (Java.Lang.SecurityException) { /* there was none */ }
    }

    sealed class Adapter(HomeActivity home) : RecyclerView.Adapter
    {
        public IReadOnlyList<RecentFile> Items = [];
        public override int ItemCount => Items.Count == 0 ? 0 : Items.Count + 1;
        public override int GetItemViewType(int position) => position == 0 ? Resource.Layout.item_header : Resource.Layout.item_recent;

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var v = LayoutInflater.From(parent.Context)!.Inflate(viewType, parent, false)!;
            var holder = new Holder(v);
            if (viewType != Resource.Layout.item_recent) return holder;
            RecentFile? Item() => holder.BindingAdapterPosition is > 0 and var p && p <= Items.Count ? Items[p - 1] : null;
            v.Click += (_, _) => { if (Item() is { } f) home.Read(Uri.Parse(f.Uri)!); };
            v.FindViewById(Resource.Id.remove)!.Click += (_, _) => { if (Item() is { } f) home.Remove(f); };
            return holder;
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (position == 0) return;
            var f = Items[position - 1];
            var v = holder.ItemView;
            v.FindViewById<TextView>(Resource.Id.name)!.Text = f.Name;
            long when = new DateTimeOffset(DateTime.SpecifyKind(f.Opened, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            v.FindViewById<TextView>(Resource.Id.opened)!.Text = DateUtils.GetRelativeTimeSpanString(when,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), DateUtils.MinuteInMillis);
            v.FindViewById(Resource.Id.remove)!.ContentDescription = home.Text(Resource.String.remove_from_list, f.Name);
        }
    }

    sealed class Holder(View v) : RecyclerView.ViewHolder(v);
}
