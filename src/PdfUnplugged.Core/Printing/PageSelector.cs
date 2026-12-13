// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core.Printing;

public static class PageSelector
{
    /// <summary>0-based page indices to print, in print order. Never throws.</summary>
    public static IReadOnlyList<int> Select(PrintOptions o, int pageCount)
    {
        List<int> pages;
        switch (o.Scope)
        {
            case PageScope.Current:
                pages = o.CurrentPage >= 0 && o.CurrentPage < pageCount ? new() { o.CurrentPage } : new();
                break;
            case PageScope.Range:
                TryParse(o.RangeText, pageCount, out pages);
                break;
            default:
                pages = Enumerable.Range(0, Math.Max(0, pageCount)).ToList();
                break;
        }

        // Odd/even refer to 1-based page numbers.
        if (o.Subset == PageSubset.Odd) pages = pages.Where(p => p % 2 == 0).ToList();
        else if (o.Subset == PageSubset.Even) pages = pages.Where(p => p % 2 == 1).ToList();

        if (o.Reverse) pages.Reverse();
        return pages;
    }

    /// <summary>
    /// Parses "1-3, 7, 9-" style ranges (1-based) into 0-based indices.
    /// Out-of-range numbers are dropped, spans are clamped. Returns false when the text has
    /// a token that is not a number/span or when nothing printable remains.
    /// </summary>
    /// <summary>Digits only: no sign, no inner spaces ("1--3", "+3" and "1 3" are typos, not page numbers).</summary>
    static bool Num(string s, out int n) =>
        int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n);

    public static bool TryParse(string? text, int pageCount, out List<int> pages)
    {
        pages = new();
        bool valid = true;
        foreach (var raw in (text ?? "").Split(',', ';'))
        {
            var tok = raw.Trim();
            if (tok.Length == 0) continue;

            int dash = tok.IndexOf('-');
            if (dash < 0)
            {
                if (!Num(tok, out int n)) { valid = false; continue; }
                if (n >= 1 && n <= pageCount) pages.Add(n - 1);
                continue;
            }

            var left = tok[..dash].Trim();
            var right = tok[(dash + 1)..].Trim();
            int a = 1, b = pageCount;
            if ((left.Length > 0 && !Num(left, out a)) ||
                (right.Length > 0 && !Num(right, out b)) ||
                (left.Length == 0 && right.Length == 0))
            {
                valid = false;
                continue;
            }
            if (pageCount <= 0) continue;
            if ((a < 1 && b < 1) || (a > pageCount && b > pageCount)) continue;
            a = Math.Clamp(a, 1, pageCount);
            b = Math.Clamp(b, 1, pageCount);
            int step = a <= b ? 1 : -1;
            for (int p = a; ; p += step)
            {
                pages.Add(p - 1);
                if (p == b) break;
            }
        }
        return valid && pages.Count > 0;
    }
}
