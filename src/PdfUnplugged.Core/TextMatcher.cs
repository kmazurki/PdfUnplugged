// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core;

/// <summary>
/// Finds a query in page text the way a reader sees it: any run of spaces and line breaks counts as one space,
/// and a word hyphenated at the end of a line also matches unbroken ("exam-⏎ple" matches "example").
/// Matches are returned as ranges of the original text, so highlights cover the real characters.
/// </summary>
public static class TextMatcher
{
    public static List<(int Start, int Length)> Find(string text, string query, StringComparison cmp)
    {
        var found = new List<(int Start, int Length)>();
        string q = Collapse(query.Trim(), out _, joinHyphens: false);
        if (q.Length == 0) return found;
        var seen = new HashSet<(int, int)>();
        foreach (bool join in new[] { false, true })
        {
            string norm = Collapse(text, out var map, join);
            for (int at = norm.IndexOf(q, cmp); at >= 0; at = norm.IndexOf(q, at + q.Length, cmp))
            {
                int start = map[at], end = map[at + q.Length - 1];
                if (seen.Add((start, end))) found.Add((start, end - start + 1));
            }
        }
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        return found;
    }

    /// <summary>PDFium replaces "hyphen + line break" with this one marker character.</summary>
    const char LineEndHyphen = '\uFFFE';

    static bool IsSpace(char c) => char.IsWhiteSpace(c) || c == '\0';
    static bool IsBreak(char c) => c is '\r' or '\n';
    static bool IsHyphen(char c) => c is '-' or '\u00AD' or '\u2010' or '\u0002'; // hyphen, soft hyphen, Unicode hyphen, PDFium's 0x02

    /// <summary>The text with whitespace runs as single spaces (and line-end hyphens removed when asked);
    /// <paramref name="map"/>[i] is the original index of character i.</summary>
    static string Collapse(string text, out int[] map, bool joinHyphens)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        var m = new List<int>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == LineEndHyphen)
            {
                if (joinHyphens) continue; // PDFium already removed the break: the word simply continues
                c = '-';
            }
            if (joinHyphens && IsHyphen(c) && i > 0 && !IsSpace(text[i - 1]))
            {
                int j = i + 1;
                while (j < text.Length && IsSpace(text[j]) && !IsBreak(text[j])) j++;
                if (j < text.Length && IsBreak(text[j]))
                {
                    while (j < text.Length && IsSpace(text[j])) j++;
                    i = j - 1; // skip the hyphen and the line break; the next word continues this one
                    continue;
                }
            }
            if (IsSpace(c))
            {
                if (sb.Length > 0 && sb[^1] == ' ') continue;
                sb.Append(' ');
            }
            else sb.Append(c == '\u0002' ? '-' : c);
            m.Add(i);
        }
        map = m.ToArray();
        return sb.ToString();
    }
}
