// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Android.Content;
using Android.Views;
using Android.Views.InputMethods;
using Google.Android.Material.Chip;
using PdfUnplugged.Core;

namespace PdfUnplugged.Mobile;

/// <summary>The find bar: searches as you type, steps through the matches, highlights them all.</summary>
sealed class FindController
{
    readonly Activity _activity;
    readonly PdfView _view;
    readonly View _bar, _replaces;
    readonly EditText _text;
    readonly Chip _case;
    readonly TextView _status;
    readonly View _previous, _next;
    CancellationTokenSource? _search;
    IReadOnlyList<SearchHit> _hits = [];
    int _index = -1;
    int _from; // the page being read when the bar opened: the keyboard then covers part of the view

    public bool IsOpen => _bar.Visibility == ViewStates.Visible;
    public event Action<bool>? Toggled;

    /// <param name="replaces">The toolbar that makes room for the bar.</param>
    public FindController(Activity activity, PdfView view, View bar, View replaces)
    {
        (_activity, _view, _bar, _replaces) = (activity, view, bar, replaces);
        _text = bar.FindViewById<EditText>(Resource.Id.find_text)!;
        _case = bar.FindViewById<Chip>(Resource.Id.find_case)!;
        _status = bar.FindViewById<TextView>(Resource.Id.find_status)!;
        _previous = bar.FindViewById(Resource.Id.find_previous)!;
        _next = bar.FindViewById(Resource.Id.find_next)!;
        bar.FindViewById(Resource.Id.find_close)!.Click += (_, _) => Close();
        _previous.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(+1);
        _text.TextChanged += (_, _) => { if (IsOpen) Search(wait: 250); };
        _case.CheckedChange += (_, _) => Search(wait: 0);
        _text.EditorAction += (_, _) => { Step(+1); Keyboard(show: false); };
        ShowHits([], -1, "");
    }

    void Keyboard(bool show)
    {
        var ime = (InputMethodManager)_activity.GetSystemService(Context.InputMethodService)!;
        if (show) ime.ShowSoftInput(_text, ShowFlags.Implicit); else ime.HideSoftInputFromWindow(_text.WindowToken, 0);
    }

    public void Open()
    {
        if (!IsOpen) _from = _view.CurrentPage;
        _bar.Visibility = ViewStates.Visible;
        _replaces.Visibility = ViewStates.Gone;
        Toggled?.Invoke(true);
        _text.RequestFocus();
        _text.SelectAll();
        _text.Post(() => Keyboard(show: true));
        if (_text.Text is { Length: > 0 }) Search(wait: 0);
    }

    public void Close()
    {
        Cancel();
        Keyboard(show: false);
        _bar.Visibility = ViewStates.Gone;
        _replaces.Visibility = ViewStates.Visible;
        ShowHits([], -1, "");
        Toggled?.Invoke(false);
        _view.RequestFocus();
    }

    public void Cancel() => _search?.Cancel();

    void Step(int by)
    {
        if (_hits.Count == 0) return;
        Show((_index + by + _hits.Count) % _hits.Count);
    }

    void Show(int index) => ShowHits(_hits, index, _activity.Text(Resource.String.match_of, index + 1, _hits.Count));

    void ShowHits(IReadOnlyList<SearchHit> hits, int index, string status)
    {
        (_hits, _index) = (hits, index);
        _status.Text = status;
        _previous.Enabled = _next.Enabled = hits.Count > 1;
        _view.SetHits(hits, index);
    }

    async void Search(int wait)
    {
        Cancel();
        var doc = _view.Document;
        string query = _text.Text ?? "";
        if (doc == null || string.IsNullOrWhiteSpace(query)) { ShowHits([], -1, ""); return; }
        var ct = (_search = new CancellationTokenSource()).Token;
        bool matchCase = _case.Checked;
        try
        {
            await Task.Delay(wait, ct);
            _status.Text = _activity.GetString(Resource.String.searching);
            var hits = await Task.Run(() => doc.Find(query, matchCase, ct), ct);
            if (ct.IsCancellationRequested) return;
            if (hits.Count == 0) { ShowHits([], -1, _activity.GetString(Resource.String.no_matches)); return; }
            _hits = hits;
            int start = 0;
            while (start < hits.Count && hits[start].Page < _from) start++;
            Show(start % hits.Count); // the first match from the page being read, else from the start
        }
        catch (System.OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }
}
