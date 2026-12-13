// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

namespace PdfUnplugged.Core;

/// <summary>Chooses which rendered page images to drop so the viewer's cache stays under a memory budget.</summary>
public static class CacheBudget
{
    /// <param name="Bytes">Memory the image uses.</param>
    /// <param name="OtherZoom">Rendered for a zoom level no longer shown: dropped first.</param>
    /// <param name="Visible">Drawn in the current frame: never dropped (it would only be rendered again).</param>
    public readonly record struct Entry(long Bytes, bool OtherZoom, bool Visible);

    public static long Bytes(int width, int height) => 4L * width * height;

    /// <summary>Indices (oldest first in <paramref name="entries"/>) to evict, in ascending order.</summary>
    public static IReadOnlyList<int> Victims(IReadOnlyList<Entry> entries, long budget)
    {
        long total = entries.Sum(e => e.Bytes);
        var victims = new List<int>();
        foreach (bool otherZoomPass in new[] { true, false })
            for (int i = 0; i < entries.Count && total > budget; i++)
            {
                var e = entries[i];
                if (e.Visible || victims.Contains(i) || (otherZoomPass && !e.OtherZoom)) continue;
                victims.Add(i);
                total -= e.Bytes;
            }
        victims.Sort();
        return victims;
    }
}
