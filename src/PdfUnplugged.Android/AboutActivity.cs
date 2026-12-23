// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Views;
using AndroidX.Core.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.AppBar;

namespace PdfUnplugged.Mobile;

[Activity(Name = "pdfunplugged.mobile.AboutActivity", Exported = false)]
public sealed class AboutActivity : BaseActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_about);
        Get<MaterialToolbar>(Resource.Id.toolbar).NavigationClick += (_, _) => Finish();
        var scroll = Get<NestedScrollView>(Resource.Id.scroll);
        OnInsets(Get<View>(Resource.Id.root), (bars, _) =>
        {
            Get<View>(Resource.Id.root).SetPadding(bars.Left, bars.Top, bars.Right, 0);
            scroll.SetPadding(0, 0, 0, bars.Bottom);
        });
        Get<TextView>(Resource.Id.version).Text = this.Text(Resource.String.version, PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName ?? "");
        var list = Get<LinearLayout>(Resource.Id.components);
        foreach (var (name, role, licence) in new[]
                 {
                     ("PDFium", "PDF rendering", "BSD-3-Clause, Apache-2.0"), ("PDFiumCore", ".NET binding for PDFium", "Apache-2.0"),
                     ("Material Components, AndroidX", "User interface", "Apache-2.0"), (".NET", "Runtime", "MIT"),
                 })
        {
            var row = LayoutInflater.Inflate(Resource.Layout.item_component, list, false)!;
            row.FindViewById<TextView>(Resource.Id.name)!.Text = name;
            row.FindViewById<TextView>(Resource.Id.role)!.Text = role;
            row.FindViewById<TextView>(Resource.Id.licence_name)!.Text = licence;
            list.AddView(row);
        }
        Get<View>(Resource.Id.licence).Click += (_, _) => StartActivity(new Intent(this, typeof(LicencesActivity)).PutExtra("file", "LICENSE.txt"));
        Get<View>(Resource.Id.third_party).Click += (_, _) => StartActivity(new Intent(this, typeof(LicencesActivity)));
    }
}

/// <summary>The list of licence texts packed with the app (Assets/licences), or one of them.</summary>
[Activity(Name = "pdfunplugged.mobile.LicencesActivity", Exported = false)]
public sealed class LicencesActivity : BaseActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_licences);
        var toolbar = Get<MaterialToolbar>(Resource.Id.toolbar);
        toolbar.NavigationClick += (_, _) => Finish();
        var list = Get<RecyclerView>(Resource.Id.list);
        list.SetLayoutManager(new LinearLayoutManager(this));
        OnInsets(Get<View>(Resource.Id.root), (bars, _) =>
        {
            Get<View>(Resource.Id.root).SetPadding(bars.Left, bars.Top, bars.Right, 0);
            list.SetPadding(0, 0, 0, bars.Bottom);
        });

        if (Intent?.GetStringExtra("file") is { } file)
        {
            toolbar.Title = file == "LICENSE.txt" ? GetString(Resource.String.licence) : NameOf(file);
            using var reader = new StreamReader(Assets!.Open(file));
            // One row per paragraph: some of these texts are hundreds of kilobytes long.
            list.SetAdapter(new Lines(Reflow(reader.ReadToEnd()), null));
            return;
        }
        var files = (Assets!.List("licences") ?? []).OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase).ToList();
        list.SetAdapter(new Lines(files.Select(NameOf).ToList(), i =>
            StartActivity(new Intent(this, typeof(LicencesActivity)).PutExtra("file", "licences/" + files[i]))));
    }

    static string NameOf(string file) => System.IO.Path.GetFileNameWithoutExtension(file).Replace("libjpeg_turbo", file.EndsWith(".ijg") ? "libjpeg-turbo (IJG)" : "libjpeg-turbo").Replace('_', ' ');

    /// <summary>Licence texts are wrapped at 80 columns; join the lines of a paragraph so that the screen wraps them.
    /// Indented lines (lists, tables) stay as they are.</summary>
    static List<string> Reflow(string text)
    {
        var rows = new List<string>();
        bool open = false;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var t = line.TrimEnd();
            if (t.Length == 0) { open = false; continue; }
            if (open && !char.IsWhiteSpace(t[0]) && t.Any(char.IsLetter)) rows[^1] += " " + t;
            else rows.Add(t);
            open = true;
        }
        return rows;
    }

    sealed class Lines(IReadOnlyList<string> items, Action<int>? click) : RecyclerView.Adapter
    {
        public override int ItemCount => items.Count;
        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var v = (TextView)LayoutInflater.From(parent.Context)!.Inflate(Resource.Layout.item_text, parent, false)!;
            var h = new Line(v);
            if (click == null)
            {
                v.SetMinimumHeight(0);
                v.SetTextAppearance(Resource.Style.TextAppearance_Material3_BodyMedium);
                return h;
            }
            using var a = parent.Context!.ObtainStyledAttributes([Android.Resource.Attribute.SelectableItemBackground]);
            v.Background = a.GetDrawable(0);
            v.Click += (_, _) => { if (h.BindingAdapterPosition is >= 0 and var i) click(i); };
            return h;
        }
        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position) => ((TextView)holder.ItemView).Text = items[position];
    }

    sealed class Line(View v) : RecyclerView.ViewHolder(v);
}
