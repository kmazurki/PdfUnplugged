// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using PdfUnplugged.Core.Printing;

namespace PdfUnplugged;

/// <summary>Remembered between runs in the user's config folder. Local only.</summary>
public sealed class AppSettings
{
    public int[]? Window { get; set; } // x, y, width, height
    public bool Maximized { get; set; }
    public string? LastFolder { get; set; }
    /// <summary>Whether the page/contents bar on the left is shown.</summary>
    public bool Sidebar { get; set; } = true;
    /// <summary>Whether the bar opens on the table of contents (when the document has one) instead of page thumbnails.</summary>
    public bool SidebarContents { get; set; }
    /// <summary>Per printer: paper name and margins (points) chosen in Page Setup.</summary>
    public Dictionary<string, PageSetup> PageSetups { get; set; } = new();
    /// <summary>Per printer: driver options chosen in Properties (macOS/Linux).</summary>
    public Dictionary<string, Dictionary<string, string>> DriverOptions { get; set; } = new();

    public sealed class PageSetup
    {
        public string? Paper { get; set; }
        public float Left { get; set; } = 18;
        public float Top { get; set; } = 18;
        public float Right { get; set; } = 18;
        public float Bottom { get; set; } = 18;
    }

    /// <summary>The settings file, or null in snapshot (test) mode: test runs start from defaults and must never
    /// change the user's own settings. PDFUNPLUGGED_SETTINGS points a test run at a file of its own.</summary>
    static string? FilePath =>
        Environment.GetEnvironmentVariable("PDFUNPLUGGED_SETTINGS") is { Length: > 0 } custom ? custom
        : SnapshotMode.Target != null ? null
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfUnplugged", "settings.json");


    public static AppSettings Load()
    {
        try
        {
            if (FilePath is { } path && File.Exists(path)) return JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.AppSettings) ?? new();
        }
        catch { /* corrupt settings: start fresh */ }
        return new();
    }

    public void Save()
    {
        try
        {
            if (FilePath is not { } path) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, SettingsJson.Default.AppSettings));
        }
        catch { /* settings are a convenience; never fail because of them */ }
    }
}

/// <summary>Compile-time JSON code, so settings survive trimming.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
partial class SettingsJson : JsonSerializerContext;
