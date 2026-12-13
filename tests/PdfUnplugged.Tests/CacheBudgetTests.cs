// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core;
using Xunit;

namespace PdfUnplugged.Tests;

public class CacheBudgetTests
{
    const long MB = 1 << 20;

    [Fact]
    public void UnderBudget_EvictsNothing()
        => Assert.Empty(CacheBudget.Victims(new[] { new CacheBudget.Entry(10 * MB, false, false) }, 256 * MB));

    [Fact]
    public void OverBudget_EvictsOldestFirst_UntilUnder()
    {
        var e = Enumerable.Range(0, 6).Select(_ => new CacheBudget.Entry(64 * MB, false, false)).ToList(); // 384 MB
        Assert.Equal(new[] { 0, 1 }, CacheBudget.Victims(e, 256 * MB));
    }

    [Fact]
    public void StaleScaleEntries_GoBeforeOlderCurrentOnes()
    {
        var e = new[]
        {
            new CacheBudget.Entry(100 * MB, false, false), // oldest, current zoom
            new CacheBudget.Entry(100 * MB, true, false),  // other zoom level
            new CacheBudget.Entry(100 * MB, false, false),
        };
        Assert.Equal(new[] { 1 }, CacheBudget.Victims(e, 256 * MB));
    }

    [Fact]
    public void VisiblePages_AreNeverEvicted_EvenOverBudget()
    {
        var e = new[] { new CacheBudget.Entry(200 * MB, false, true), new CacheBudget.Entry(200 * MB, false, true), new CacheBudget.Entry(50 * MB, false, false) };
        Assert.Equal(new[] { 2 }, CacheBudget.Victims(e, 256 * MB));
    }

    [Fact]
    public void Bytes_ForBgraImage() => Assert.Equal(4L * 1000 * 2000, CacheBudget.Bytes(1000, 2000));
}
