// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Card;
using Google.Android.Material.Color;
using Google.Android.Material.Tabs;
using PdfUnplugged.Core;
using PdfUnplugged.Mobile.Logic;

namespace PdfUnplugged.Mobile;

/// <summary>A sheet with page thumbnails and, when the document has one, its table of contents.</summary>
sealed class PagesSheet : BottomSheetDialog
{
    readonly PdfDoc _doc;
    readonly int _current;
    readonly Action<int> _go;
    readonly RecyclerView _list;
    readonly TabLayout _tabs;
    readonly float _dp;
    readonly int _columns;
    OutlineRows? _outline;

    public PagesSheet(Context context, PdfDoc doc, int current, Action<int> go) : base(context)
    {
        (_doc, _current) = (doc, current);
        _go = page => { Dismiss(); go(page); };
        var metrics = context.Resources!.DisplayMetrics!;
        _dp = metrics.Density;
        _columns = Math.Clamp((int)(Math.Min(metrics.WidthPixels, 640 * _dp) / (116 * _dp)), 2, 6); // sheets are at most 640 dp wide

        var view = LayoutInflater.Inflate(Resource.Layout.sheet_pages, null)!;
        _list = view.FindViewById<RecyclerView>(Resource.Id.list)!;
        _tabs = view.FindViewById<TabLayout>(Resource.Id.tabs)!;
        SetContentView(view);
        view.LayoutParameters!.Height = (int)(metrics.HeightPixels * 0.9);
        Behavior.SkipCollapsed = false;
        Behavior.PeekHeight = (int)(metrics.HeightPixels * 0.6);

        _tabs.Visibility = ViewStates.Gone; // just thumbnails: no tabs needed
        _tabs.AddTab(_tabs.NewTab().SetText(Resource.String.pages)!);
        _tabs.AddTab(_tabs.NewTab().SetText(Resource.String.contents)!);
        ShowPages();
        LoadOutline();
    }

    async void LoadOutline()
    {
        IReadOnlyList<OutlineItem> items;
        try { items = await Task.Run(_doc.Outline); }
        catch (ObjectDisposedException) { return; }
        if (items.Count == 0 || !IsShowing && Window == null) return;
        _outline = new OutlineRows(items);
        _tabs.Visibility = ViewStates.Visible;
        if (Settings.ShowContents) { _tabs.GetTabAt(1)!.Select(); ShowContents(); }
        _tabs.TabSelected += (_, e) =>
        {
            // A tab the user picks is remembered and used for the next documents too.
            Settings.ShowContents = e.Tab!.Position == 1;
            if (e.Tab.Position == 1) ShowContents(); else ShowPages();
        };
    }

    void ShowPages()
    {
        var grid = new GridLayoutManager(Context, _columns);
        _list.SetLayoutManager(grid);
        _list.SetAdapter(new Thumbs(this));
        grid.ScrollToPositionWithOffset(_current, (int)(40 * _dp));
    }

    void ShowContents()
    {
        _list.SetLayoutManager(new LinearLayoutManager(Context));
        _list.SetAdapter(new Rows(this, _outline!));
    }

    // ------------------------------------------------------------------ thumbnails

    /// <summary>One thumbnail at a time; those scrolled away before their turn are skipped.</summary>
    static readonly SemaphoreSlim OneAtATime = new(1, 1);

    sealed class Thumbs(PagesSheet sheet) : RecyclerView.Adapter
    {
        public override int ItemCount => sheet._doc.PageCount;

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var h = new Thumb(LayoutInflater.From(parent.Context)!.Inflate(Resource.Layout.item_thumb, parent, false)!);
            h.ItemView.Click += (_, _) => { if (h.BindingAdapterPosition >= 0) sheet._go(h.BindingAdapterPosition); };
            return h;
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int page)
        {
            var h = (Thumb)holder;
            var ps = sheet._doc.PageSize(page);
            int w = (int)(100 * sheet._dp), height = (int)Math.Clamp(w * ps.Height / Math.Max(1, ps.Width), 40 * sheet._dp, 180 * sheet._dp);
            h.Frame.LayoutParameters!.Height = height;
            bool current = page == sheet._current;
            h.Frame.StrokeWidth = (int)((current ? 3 : 1) * sheet._dp);
            h.Frame.StrokeColor = MaterialColors.GetColor(h.Frame, current ? Resource.Attribute.colorPrimary : Resource.Attribute.colorOutlineVariant);
            h.Number.Text = (page + 1).ToString();
            h.ItemView.ContentDescription = sheet.Context.Text(Resource.String.page_n, page + 1);
            h.Load(sheet._doc, page, w, height);
        }

        public override void OnViewRecycled(Java.Lang.Object holder)
        {
            base.OnViewRecycled(holder);
            (holder as Thumb)?.Clear();
        }
    }

    sealed class Thumb(View v) : RecyclerView.ViewHolder(v)
    {
        public readonly MaterialCardView Frame = v.FindViewById<MaterialCardView>(Resource.Id.frame)!;
        public readonly TextView Number = v.FindViewById<TextView>(Resource.Id.number)!;
        readonly ImageView _image = v.FindViewById<ImageView>(Resource.Id.image)!;
        Android.Graphics.Bitmap? _bitmap;
        CancellationTokenSource? _loading;

        public void Clear()
        {
            _loading?.Cancel();
            _image.SetImageDrawable(null);
            if (_bitmap != null) PdfView.Free(_bitmap);
            _bitmap = null;
        }

        public async void Load(PdfDoc doc, int page, int boxW, int boxH)
        {
            Clear();
            var ct = (_loading = new CancellationTokenSource()).Token;
            Android.Graphics.Bitmap? b = null;
            try
            {
                await OneAtATime.WaitAsync(ct);
                try
                {
                    b = await Task.Run(() =>
                    {
                        var ps = doc.PageSize(page);
                        double s = Math.Min(boxW / ps.Width, boxH / ps.Height);
                        int w = Math.Max(1, (int)(ps.Width * s)), h = Math.Max(1, (int)(ps.Height * s));
                        return PdfView.Render(doc, page, w, h, new PxRect(0, 0, w, h));
                    }, ct);
                }
                finally { OneAtATime.Release(); }
            }
            catch (System.OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (Exception ex) { Android.Util.Log.Warn("PdfUnplugged", $"No thumbnail for page {page + 1}: {ex.Message}"); return; }
            if (ct.IsCancellationRequested) { PdfView.Free(b); return; }
            _bitmap = b;
            _image.SetImageBitmap(b);
        }
    }

    // ------------------------------------------------------------------ table of contents

    sealed class Rows(PagesSheet sheet, OutlineRows rows) : RecyclerView.Adapter
    {
        public override int ItemCount => rows.Rows.Count;

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var v = LayoutInflater.From(parent.Context)!.Inflate(Resource.Layout.item_outline, parent, false)!;
            var h = new Row(v);
            v.Click += (_, _) =>
            {
                if (h.BindingAdapterPosition is not (>= 0 and var i)) return;
                if (rows.Rows[i].Item.Page >= 0) sheet._go(rows.Rows[i].Item.Page); else Toggle(i);
            };
            v.FindViewById(Resource.Id.expand)!.Click += (_, _) => { if (h.BindingAdapterPosition is >= 0 and var i) Toggle(i); };
            return h;
        }

        void Toggle(int i)
        {
            int before = rows.Rows.Count;
            rows.Toggle(i);
            int change = rows.Rows.Count - before;
            NotifyItemChanged(i);
            if (change > 0) NotifyItemRangeInserted(i + 1, change); else if (change < 0) NotifyItemRangeRemoved(i + 1, -change);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var row = rows.Rows[position];
            var v = holder.ItemView;
            string title = row.Item.Title.Length > 0 ? row.Item.Title : sheet.Context.GetString(Resource.String.untitled);
            v.SetPaddingRelative((int)(Math.Min(row.Depth, 8) * 20 * sheet._dp), 0, 0, 0);
            v.FindViewById<TextView>(Resource.Id.title)!.Text = title;
            v.FindViewById<TextView>(Resource.Id.page)!.Text = row.Item.Page >= 0 ? (row.Item.Page + 1).ToString() : "";
            v.Alpha = row.Item.Page >= 0 || row.HasChildren ? 1 : 0.5f;
            var expand = v.FindViewById(Resource.Id.expand)!;
            expand.Visibility = row.HasChildren ? ViewStates.Visible : ViewStates.Invisible;
            expand.Rotation = row.Expanded ? 90 : 0;
            expand.ContentDescription = sheet.Context.Text(row.Expanded ? Resource.String.hide_section : Resource.String.show_section, title);
        }
    }

    sealed class Row(View v) : RecyclerView.ViewHolder(v);
}
