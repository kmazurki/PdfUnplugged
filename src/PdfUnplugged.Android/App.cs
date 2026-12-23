// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Runtime;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.Activity;
using AndroidX.AppCompat.App;
using AndroidX.Core.Graphics;
using AndroidX.Core.View;
using Google.Android.Material.Color;
using Google.Android.Material.Dialog;
using Google.Android.Material.TextField;
using PdfUnplugged.Mobile.Logic;

namespace PdfUnplugged.Mobile;

[Application]
public sealed class PdfApp(IntPtr handle, JniHandleOwnership ownership) : Application(handle, ownership)
{
    public override void OnCreate()
    {
        base.OnCreate();
        DynamicColors.ApplyToActivitiesIfAvailable(this); // Android 12+: the user's own colours
    }
}

/// <summary>What the app remembers between runs. Private to the app, never backed up or sent anywhere.</summary>
static class Settings
{
    static ISharedPreferences Store => Application.Context.GetSharedPreferences("settings", FileCreationMode.Private)!;

    public static RecentFiles Recent
    {
        get => RecentFiles.Parse(Store.GetString("recent", null));
        set => Store.Edit()!.PutString("recent", value.ToJson())!.Apply();
    }

    /// <summary>Whether the pages sheet opens on the table of contents (when the document has one).</summary>
    public static bool ShowContents
    {
        get => Store.GetBoolean("contents", false);
        set => Store.Edit()!.PutBoolean("contents", value)!.Apply();
    }

    /// <summary>Paper chosen last; null = the usual one for the user's country.</summary>
    public static string? Paper
    {
        get => Store.GetString("paper", null);
        set => Store.Edit()!.PutString("paper", value)!.Apply();
    }

    /// <summary>Print margins in points.</summary>
    public static float Margin
    {
        get => Store.GetFloat("margin", 18);
        set => Store.Edit()!.PutFloat("margin", value)!.Apply();
    }
}

public abstract class BaseActivity : AppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        EdgeToEdge.Enable(this);
        base.OnCreate(savedInstanceState);
    }

    protected T Get<T>(int id) where T : View => FindViewById<T>(id)!;

    /// <summary>Calls back with the space taken by system bars and cut-outs, and by the keyboard, whenever it changes.</summary>
    protected static void OnInsets(View view, Action<Insets, Insets> apply) =>
        ViewCompat.SetOnApplyWindowInsetsListener(view, new InsetsListener(apply));

    sealed class InsetsListener(Action<Insets, Insets> apply) : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
        {
            // "Ignoring visibility": hiding the status bar while reading must not make the page jump.
            var bars = insets!.GetInsetsIgnoringVisibility(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout())!;
            apply(bars, insets.GetInsets(WindowInsetsCompat.Type.Ime())!);
            return insets;
        }
    }
}

static class Texts
{
    /// <summary>A text resource with its placeholders filled in.</summary>
    public static string Text(this Context context, int id, params object[] values) =>
        context.GetString(id, values.Select(v => v is int i ? (Java.Lang.Object)Java.Lang.Integer.ValueOf(i) : new Java.Lang.String(v.ToString() ?? "")).ToArray());
}

static class Dialogs
{
    public static Task Message(Activity a, string title, string text)
    {
        var done = new TaskCompletionSource();
        var d = new MaterialAlertDialogBuilder(a).SetTitle(title)!.SetMessage(text)!
            .SetPositiveButton(Resource.String.ok, (_, _) => { })!.Create()!;
        d.DismissEvent += (_, _) => done.TrySetResult();
        d.Show();
        return done.Task;
    }

    /// <summary>Asks for one line of text. Null when cancelled.</summary>
    public static Task<string?> AskText(Activity a, string title, string? text, string hint, int okText, Android.Text.InputTypes type, string? error = null)
    {
        var done = new TaskCompletionSource<string?>();
        var body = a.LayoutInflater.Inflate(Resource.Layout.dialog_text, null)!;
        var field = body.FindViewById<TextInputLayout>(Resource.Id.field)!;
        var box = body.FindViewById<TextInputEditText>(Resource.Id.text)!;
        field.Hint = hint;
        field.Error = error;
        box.InputType = type;
        if ((type & Android.Text.InputTypes.TextVariationPassword) != 0) field.EndIconMode = TextInputLayout.EndIconPasswordToggle;
        var d = new MaterialAlertDialogBuilder(a).SetTitle(title)!.SetMessage(text)!.SetView(body)!
            .SetNegativeButton(Resource.String.cancel, (_, _) => { })!
            .SetPositiveButton(okText, (_, _) => done.TrySetResult(box.Text ?? ""))!.Create()!;
        box.EditorAction += (_, _) => { done.TrySetResult(box.Text ?? ""); d.Dismiss(); };
        box.TextChanged += (_, _) => field.Error = null;
        d.DismissEvent += (_, _) => done.TrySetResult(null);
        d.Window?.SetSoftInputMode(SoftInput.StateVisible | SoftInput.AdjustResize);
        d.Show();
        box.RequestFocus();
        // The window flag alone does not always bring up the keyboard when the dialog follows a screen that has just opened.
        box.ViewTreeObserver!.WindowFocusChange += (_, e) =>
        {
            if (e.HasFocus) box.Post(() => ((InputMethodManager)a.GetSystemService(Context.InputMethodService)!).ShowSoftInput(box, ShowFlags.Implicit));
        };
        return done.Task;
    }

    public static Task<string?> AskPassword(Activity a, string file, bool retry) =>
        AskText(a, a.GetString(Resource.String.password_needed), a.Text(Resource.String.password_text, file),
            a.GetString(Resource.String.password), Resource.String.open,
            Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword,
            retry ? a.GetString(Resource.String.wrong_password) : null);
}
