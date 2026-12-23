// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core;

namespace PdfUnplugged.Mobile.Logic;

public readonly record struct OutlineRow(OutlineItem Item, int Depth, bool HasChildren, bool Expanded);

/// <summary>A table of contents as a flat list of rows whose sections open and close.</summary>
public sealed class OutlineRows
{
    readonly IReadOnlyList<OutlineItem> _roots;
    readonly HashSet<OutlineItem> _open = new(ReferenceEqualityComparer.Instance);
    public IReadOnlyList<OutlineRow> Rows { get; private set; } = [];

    public OutlineRows(IReadOnlyList<OutlineItem> roots)
    {
        _roots = roots;
        if (roots.Count == 1) _open.Add(roots[0]); // often just the book's title: show the chapters at once
        Rebuild();
    }

    public void Toggle(int row)
    {
        var r = Rows[row];
        if (!r.HasChildren) return;
        if (!_open.Remove(r.Item)) _open.Add(r.Item);
        Rebuild();
    }

    void Rebuild()
    {
        var rows = new List<OutlineRow>();
        void Add(IReadOnlyList<OutlineItem> items, int depth)
        {
            foreach (var i in items)
            {
                bool open = _open.Contains(i);
                rows.Add(new(i, depth, i.Children.Count > 0, open));
                if (open) Add(i.Children, depth + 1);
            }
        }
        Add(_roots, 0);
        Rows = rows;
    }
}
