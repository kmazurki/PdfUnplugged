// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PdfUnplugged.Core.Printing;

/// <summary>What the print backend needs to send one job.</summary>
public sealed class PrintJob
{
    public string Printer { get; set; } = "";
    public int Copies { get; set; } = 1;
    public bool Collate { get; set; } = true;
    public DuplexMode Duplex { get; set; } = DuplexMode.Off;
    public bool Grayscale { get; set; }
    /// <summary>CUPS media name (e.g. "A4"); null = let every page choose paper by its own size.</summary>
    public string? Media { get; set; }
    /// <summary>Paper type (driver choice such as Plain, Coated, Heavy); null = printer default.</summary>
    public string? MediaType { get; set; }
    public string Title { get; set; } = "PDF";
    /// <summary>Driver (PPD) options chosen in the Properties dialog.</summary>
    public Dictionary<string, string> DriverOptions { get; set; } = new();
}

/// <summary>A driver option as listed by <c>lpoptions -l</c>.</summary>
public sealed record CupsOption(string Key, string Label, IReadOnlyList<string> Choices, string? Default);

/// <summary>Pure helpers around the CUPS command-line tools (macOS and Linux).</summary>
public static class Cups
{
    /// <summary>Printer names from <c>lpstat -e</c> (one per line) or <c>lpstat -p</c> output.</summary>
    public static IReadOnlyList<string> ParsePrinters(string output)
    {
        var list = new List<string>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || char.IsWhiteSpace(line[0])) continue;
            if (line.StartsWith("printer ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 1) list.Add(parts[1]);
            }
            else if (!line.Contains(' ')) list.Add(line);
        }
        return list.Distinct().ToList();
    }

    /// <summary>Default printer from <c>lpstat -d</c>.</summary>
    public static string? ParseDefault(string output)
    {
        var m = Regex.Match(output, @"system default destination:\s*(\S+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Options from <c>lpoptions -p NAME -l</c>: "Key/Label: a *b c".</summary>
    public static IReadOnlyList<CupsOption> ParseOptions(string output)
    {
        var list = new List<CupsOption>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) continue;
            var head = line[..colon];
            int slash = head.IndexOf('/');
            string key = slash > 0 ? head[..slash] : head;
            string label = slash > 0 ? head[(slash + 1)..] : head;
            string? def = null;
            var choices = new List<string>();
            foreach (var tok in line[(colon + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var c = tok.TrimStart('*');
                if (c.StartsWith("Custom.", StringComparison.Ordinal)) continue;
                if (tok.StartsWith('*')) def = c;
                choices.Add(c);
            }
            if (choices.Count > 0) list.Add(new CupsOption(key, label, choices, def));
        }
        return list;
    }

    static readonly Dictionary<string, SizeF> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A3"] = new(842, 1191), ["A4"] = new(595, 842), ["A5"] = new(420, 595), ["A6"] = new(298, 420),
        ["B4"] = new(729, 1032), ["B5"] = new(516, 729), ["Letter"] = new(612, 792), ["Legal"] = new(612, 1008),
        ["Executive"] = new(522, 756), ["Tabloid"] = new(792, 1224), ["Ledger"] = new(1224, 792),
        ["Statement"] = new(396, 612), ["Env10"] = new(297, 684), ["EnvDL"] = new(312, 624), ["EnvC5"] = new(459, 649),
    };

    /// <summary>Paper size in points for a CUPS/PPD/PWG media name, or null if unknown.</summary>
    public static SizeF? PaperSize(string name)
    {
        var bare = name.Split('.')[0];
        if (Named.TryGetValue(name, out var s) || Named.TryGetValue(bare, out s)) return s;

        // PWG self-describing names: iso_a4_210x297mm, na_letter_8.5x11in
        var m = Regex.Match(name, @"_(\d+(?:\.\d+)?)x(\d+(?:\.\d+)?)(mm|in)$");
        if (m.Success)
        {
            float k = m.Groups[3].Value == "mm" ? 72f / 25.4f : 72f;
            return new SizeF(Parse(m.Groups[1].Value) * k, Parse(m.Groups[2].Value) * k);
        }
        // PPD custom size in points: Custom.200x300
        m = Regex.Match(name, @"^Custom\.(\d+(?:\.\d+)?)x(\d+(?:\.\d+)?)$", RegexOptions.IgnoreCase);
        if (m.Success) return new SizeF(Parse(m.Groups[1].Value), Parse(m.Groups[2].Value));
        return null;

        static float Parse(string v) => float.Parse(v, CultureInfo.InvariantCulture);
    }

    /// <summary>Arguments for <c>lp</c> to print <paramref name="pdfPath"/> (already laid out sheet by sheet).</summary>
    public static string[] LpArgs(PrintJob job, string pdfPath)
    {
        var a = new List<string> { "-d", job.Printer, "-n", Math.Clamp(job.Copies, 1, 999).ToString(CultureInfo.InvariantCulture), "-t", job.Title };
        void O(string v) { a.Add("-o"); a.Add(v); }
        O($"collate={(job.Collate ? "true" : "false")}");
        O("sides=" + job.Duplex switch
        {
            DuplexMode.LongEdge => "two-sided-long-edge",
            DuplexMode.ShortEdge => "two-sided-short-edge",
            _ => "one-sided",
        });
        if (job.Grayscale) O("print-color-mode=monochrome");
        if (!string.IsNullOrEmpty(job.Media)) O("media=" + job.Media);
        if (!string.IsNullOrEmpty(job.MediaType)) O("MediaType=" + job.MediaType);
        O("print-scaling=none"); // sheets are already composed at paper size
        foreach (var (k, v) in job.DriverOptions) O($"{k}={v}");
        a.Add("--");
        a.Add(pdfPath);
        return a.ToArray();
    }
}
