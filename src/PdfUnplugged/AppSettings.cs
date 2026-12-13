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
    public PrintOptions Print { get; set; } = new();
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

    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PdfUnplugged", "settings.json");


    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.AppSettings) ?? new();
        }
        catch { /* corrupt settings: start fresh */ }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJson.Default.AppSettings));
        }
        catch { /* settings are a convenience; never fail because of them */ }
    }
}

/// <summary>Compile-time JSON code, so settings survive trimming.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
partial class SettingsJson : JsonSerializerContext;
