// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using PdfUnplugged.Core;
using Xunit;

namespace PdfUnplugged.Tests;

public class OutlineTests
{
    [Fact]
    public void Outline_ReadsTitlesPagesAndNesting()
    {
        using var d = PdfDoc.Open(TestPdf.CreateWithOutline());
        var o = d.Outline();
        Assert.Equal(new[] { "Intro", "Chapter 2", "Broken" }, o.Select(x => x.Title));
        Assert.Equal(0, o[0].Page);
        Assert.Equal(2, o[1].Page);
        var child = Assert.Single(o[1].Children);
        Assert.Equal("Section 2.1", child.Title);
        Assert.Equal(2, child.Page);   // destination given through a GoTo action
        Assert.Equal(-1, o[2].Page);   // no target: shown, but goes nowhere
    }

    [Fact]
    public void Outline_IsEmptyWhenTheDocumentHasNone()
    {
        using var d = PdfDoc.Open(TestPdf.Create(2));
        Assert.Empty(d.Outline());
    }
}
