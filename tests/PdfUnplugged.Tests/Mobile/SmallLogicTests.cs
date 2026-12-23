// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core;
using PdfUnplugged.Mobile.Logic;
using Xunit;

namespace PdfUnplugged.Tests.Mobile;

public class RecentFilesTests
{
    static readonly DateTime T = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NewestFirst_WithoutDuplicates()
    {
        var r = new RecentFiles();
        r.Add("content://a", "a.pdf", T);
        r.Add("content://b", "b.pdf", T.AddMinutes(1));
        r.Add("content://a", "a renamed.pdf", T.AddMinutes(2));
        Assert.Equal(new[] { "content://a", "content://b" }, r.Items.Select(i => i.Uri));
        Assert.Equal("a renamed.pdf", r.Items[0].Name);
    }

    [Fact]
    public void KeepsTwenty_AndReportsTheDropped()
    {
        var r = new RecentFiles();
        for (int i = 0; i < 20; i++) Assert.Empty(r.Add($"content://{i}", $"{i}.pdf", T));
        Assert.Equal(new[] { "content://0" }, r.Add("content://20", "20.pdf", T).Select(i => i.Uri));
        Assert.Equal(20, r.Items.Count);
    }

    [Fact]
    public void RoundTripsThroughJson()
    {
        var r = new RecentFiles();
        r.Add("content://a", "zażółć \"x\".pdf", T);
        var s = RecentFiles.Parse(r.ToJson());
        Assert.Equal(r.Items, s.Items);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("[{\"Uri\":null,\"Name\":null}]")]
    public void DamagedData_StartsEmpty(string? json) => Assert.Empty(RecentFiles.Parse(json).Items);

    [Fact]
    public void Remove_And_Clear()
    {
        var r = new RecentFiles();
        r.Add("content://a", "a.pdf", T);
        r.Add("content://b", "b.pdf", T);
        r.Remove("content://a");
        Assert.Equal("content://b", Assert.Single(r.Items).Uri);
        r.Clear();
        Assert.Empty(r.Items);
    }
}

public class FileNamesTests
{
    [Theory]
    [InlineData("report.pdf", "report.pdf")]
    [InlineData("Report.PDF", "Report.PDF")]
    [InlineData("invoice", "invoice.pdf")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j.pdf", "a_b_c_d_e_f_g_h_i_j.pdf")]
    [InlineData("../../etc/passwd", ".._.._etc_passwd.pdf")]
    [InlineData("line\nbreak\t.pdf", "line_break_.pdf")]
    [InlineData("  spaced .pdf ", "spaced .pdf")]
    [InlineData("zażółć.pdf", "zażółć.pdf")]
    [InlineData(null, "document.pdf")]
    [InlineData("", "document.pdf")]
    [InlineData("..", "document.pdf")]
    [InlineData(".pdf", "document.pdf")]
    public void MakesASafeName(string? given, string expected) => Assert.Equal(expected, FileNames.Safe(given));

    [Fact]
    public void LongNames_AreCutButKeepTheExtension()
    {
        var name = FileNames.Safe(new string('ż', 400) + ".pdf"); // 2 bytes per letter; Android allows 255 bytes
        Assert.EndsWith(".pdf", name);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(name), 100, 200);
    }

    [Fact]
    public void CuttingNeverSplitsAnEmoji()
    {
        var name = FileNames.Safe("x" + string.Concat(Enumerable.Repeat("😀", 100)) + ".pdf");
        Assert.DoesNotContain('\uFFFD', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(name)));
    }
}

public class OutlineRowsTests
{
    static OutlineItem It(string t, int p, params OutlineItem[] c) => new(t, p, c);
    static OutlineRows Make() => new(new[] { It("1", 0, It("1.1", 1, It("1.1.1", 2)), It("1.2", 3)), It("2", 4) });

    [Fact]
    public void StartsCollapsed()
    {
        var o = Make();
        Assert.Equal(new[] { "1", "2" }, o.Rows.Select(r => r.Item.Title));
        Assert.True(o.Rows[0].HasChildren);
        Assert.False(o.Rows[1].HasChildren);
    }

    [Fact]
    public void Toggle_ShowsAndHidesTheChildren()
    {
        var o = Make();
        o.Toggle(0);
        Assert.Equal(new[] { "1", "1.1", "1.2", "2" }, o.Rows.Select(r => r.Item.Title));
        Assert.Equal(new[] { 0, 1, 1, 0 }, o.Rows.Select(r => r.Depth));
        Assert.True(o.Rows[0].Expanded);
        o.Toggle(1);
        Assert.Equal(5, o.Rows.Count);
        o.Toggle(0); // hides the grandchildren too
        Assert.Equal(new[] { "1", "2" }, o.Rows.Select(r => r.Item.Title));
        o.Toggle(0); // and they come back as they were
        Assert.Equal(5, o.Rows.Count);
    }

    [Fact]
    public void Toggle_OnALeaf_DoesNothing()
    {
        var o = Make();
        o.Toggle(1);
        Assert.Equal(2, o.Rows.Count);
    }

    [Fact]
    public void ASingleRoot_StartsOpen() =>
        Assert.Equal(new[] { "Book", "A", "B" }, new OutlineRows(new[] { It("Book", 0, It("A", 1), It("B", 2)) }).Rows.Select(r => r.Item.Title));
}
