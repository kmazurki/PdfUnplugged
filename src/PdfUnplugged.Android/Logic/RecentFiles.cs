// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdfUnplugged.Mobile.Logic;

public sealed record RecentFile(string Uri, string Name, DateTime Opened);

/// <summary>The list of files opened lately, newest first. Lives on the phone only.</summary>
public sealed class RecentFiles
{
    public const int Max = 20;

    readonly List<RecentFile> _items = [];
    public IReadOnlyList<RecentFile> Items => _items;

    /// <summary>Puts a file on top of the list. Returns the ones that no longer fit.</summary>
    public IReadOnlyList<RecentFile> Add(string uri, string name, DateTime opened)
    {
        Remove(uri);
        _items.Insert(0, new(uri, name, opened));
        var dropped = _items.Skip(Max).ToList();
        _items.RemoveRange(_items.Count - dropped.Count, dropped.Count);
        return dropped;
    }

    public void Remove(string uri) => _items.RemoveAll(i => i.Uri == uri);
    public void Clear() => _items.Clear();

    public string ToJson() => JsonSerializer.Serialize(_items, RecentJson.Default.ListRecentFile);

    /// <summary>Reads a saved list; damaged data gives an empty one (the list is a convenience, never an error).</summary>
    public static RecentFiles Parse(string? json)
    {
        var r = new RecentFiles();
        if (string.IsNullOrWhiteSpace(json)) return r;
        try
        {
            var items = JsonSerializer.Deserialize(json, RecentJson.Default.ListRecentFile) ?? [];
            r._items.AddRange(items.Where(i => i is { Uri.Length: > 0, Name: not null }).Take(Max));
        }
        catch (JsonException) { }
        return r;
    }
}

/// <summary>Compile-time JSON code, so the list survives trimming.</summary>
[JsonSerializable(typeof(List<RecentFile>))]
partial class RecentJson : JsonSerializerContext;
