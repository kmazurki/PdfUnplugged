// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Text;

namespace PdfUnplugged.Mobile.Logic;

public static class FileNames
{
    const int MaxBytes = 180; // file systems allow 255 bytes

    /// <summary>A name that is safe for a file and still readable, always ending in .pdf. Other apps choose the names
    /// of the documents they hand over, so they may contain anything, even a path.</summary>
    public static string Safe(string? given)
    {
        var name = (given ?? "").Trim();
        string ext = ".pdf";
        if (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) (name, ext) = (name[..^4], name[^4..]);

        var sb = new StringBuilder();
        int bytes = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            bool bad = Rune.IsControl(rune) || rune.Value is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'
                or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069); // the last two can reverse how a name reads
            var use = bad ? new Rune('_') : rune;
            bytes += use.Utf8SequenceLength;
            if (bytes > MaxBytes) break;
            sb.Append(use.ToString());
        }
        name = sb.ToString();
        return (name.Trim('.', ' ').Length == 0 ? "document" : name) + ext;
    }
}
