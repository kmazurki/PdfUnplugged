// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;
using PdfUnplugged.Mobile.Logic;
using Xunit;

namespace PdfUnplugged.Tests.Mobile;

public class ViewerLayoutTests
{
    /// <summary>A 1000 x 2000 px screen with a 100 px bar on top and 50 px below, 10 px gaps, 2 px per dp-like unit.</summary>
    static ViewerLayout A4(int pages = 5) => New(Enumerable.Repeat(new SizeF(595, 842), pages).ToArray());

    static ViewerLayout New(params SizeF[] sizes)
    {
        var v = new ViewerLayout(gap: 10, actualSizeScale: 5);
        v.SetPages(sizes);
        v.SetViewport(1000, 2000, 100, 50);
        return v;
    }

    [Fact]
    public void Opens_FittedToWidth_TopOfPage1BelowTheBar()
    {
        var v = A4();
        Assert.Equal(ViewFit.Width, v.Fit);
        Assert.Equal(1000 / 595.0, v.Scale, 6);
        var r = v.OnScreen(0);
        Assert.Equal(0, r.X, 3);
        Assert.Equal(1000, r.Width, 3);
        Assert.Equal(100, r.Y, 3);
        Assert.Equal(0, v.CurrentPage);
    }

    [Fact]
    public void FitWidth_UsesTheWidestPage()
    {
        var v = New(new SizeF(595, 842), new SizeF(842, 595));
        Assert.Equal(1000 / 842.0, v.Scale, 6);
        var narrow = v.OnScreen(0);
        Assert.Equal((1000 - narrow.Width) / 2, narrow.X, 3); // narrower pages are centred
    }

    [Fact]
    public void FitPage_ShowsTheWholePageBetweenTheBars()
    {
        var v = New(new SizeF(500, 3000), new SizeF(500, 3000));
        v.FitPage();
        var r = v.OnScreen(0);
        Assert.True(r.Top >= 100 - 0.01 && r.Bottom <= 1950 + 0.01, $"{r}");
    }

    [Fact]
    public void Zoom_KeepsThePointUnderTheFinger()
    {
        var v = A4();
        v.ScrollBy(0, 700);
        var before = v.ToPage(400, 900);
        v.ZoomTo(v.Scale * 2.5, 400, 900);
        var after = v.ToPage(400, 900);
        Assert.Equal(ViewFit.None, v.Fit);
        Assert.Equal(before.Page, after.Page);
        Assert.Equal(before.X, after.X, 2);
        Assert.Equal(before.Y, after.Y, 2);
    }

    [Fact]
    public void Zoom_IsLimited_From10PercentOrFitTo800Percent()
    {
        var v = A4();
        v.ZoomTo(1e9, 0, 0);
        Assert.Equal(8 * 5, v.Scale, 6);
        v.ZoomTo(1e-9, 0, 0);
        Assert.Equal(0.1 * 5, v.Scale, 6);
        var big = New(new SizeF(40000, 40000)); // fit width is far below 10 %
        big.ZoomTo(1e-9, 0, 0);
        Assert.True(big.Scale <= 1000 / 40000.0 + 1e-9, "a huge page can still be seen whole");
    }

    [Fact]
    public void Scroll_StopsAtBothEnds()
    {
        var v = A4();
        v.ScrollBy(-500, -500);
        Assert.Equal(100, v.OnScreen(0).Y, 3);
        v.ScrollBy(0, 1e9);
        Assert.Equal(1950, v.OnScreen(4).Bottom, 3);
        Assert.Equal(4, v.CurrentPage);
    }

    [Fact]
    public void AShortDocument_SitsBelowTheBarAndDoesNotScroll()
    {
        var v = New(new SizeF(842, 595));
        double y = v.OnScreen(0).Y;
        v.ScrollBy(0, 300);
        Assert.Equal(y, v.OnScreen(0).Y, 3);
    }

    [Fact]
    public void GoToPage_PutsItsTopBelowTheBar_AndClamps()
    {
        var v = A4();
        v.GoToPage(2);
        Assert.Equal(100, v.OnScreen(2).Y, 3);
        Assert.Equal(2, v.CurrentPage);
        v.GoToPage(99);
        Assert.Equal(4, v.CurrentPage);
        v.GoToPage(-3);
        Assert.Equal(0, v.CurrentPage);
    }

    [Fact]
    public void TurningThePhone_KeepsThePlace_AndRefits()
    {
        var v = A4();
        v.GoToPage(3);
        v.ScrollBy(0, 200);
        var top = v.ToPage(500, 100);
        v.SetViewport(2000, 1000, 100, 50);
        Assert.Equal(2000 / 595.0, v.Scale, 6);
        var now = v.ToPage(1000, 100);
        Assert.Equal(3, now.Page);
        Assert.Equal(top.Y, now.Y, 1);
    }

    [Fact]
    public void TurningThePhone_KeepsAManualZoom()
    {
        var v = A4();
        v.ZoomTo(4, 0, 0);
        v.SetViewport(2000, 1000, 100, 50);
        Assert.Equal(4, v.Scale, 6);
    }

    [Fact]
    public void Position_CanBeSavedAndRestored()
    {
        var v = A4();
        v.GoToPage(2);
        v.ZoomTo(3, 500, 1000);
        v.ScrollBy(40, 130);
        var saved = v.Position;
        var w = A4();
        w.Position = saved;
        Assert.Equal(v.Scale, w.Scale, 4);
        Assert.Equal(v.OnScreen(2).X, w.OnScreen(2).X, 1);
        Assert.Equal(v.OnScreen(2).Y, w.OnScreen(2).Y, 1);
    }

    [Fact]
    public void Position_SetBeforeTheScreenSizeIsKnown_IsAppliedOnceItIs()
    {
        var v = A4();
        v.GoToPage(3);
        var w = new ViewerLayout(gap: 10, actualSizeScale: 5);
        w.SetPages(Enumerable.Repeat(new SizeF(595, 842), 5).ToArray());
        w.Position = v.Position;
        w.SetViewport(1000, 2000, 100, 50);
        Assert.Equal(3, w.CurrentPage);
        Assert.Equal(100, w.OnScreen(3).Y, 1);
    }

    [Fact]
    public void Reveal_ScrollsOnlyWhenTheHitIsHidden()
    {
        var v = A4();
        double before = v.OnScreen(0).Y;
        v.Reveal(0, new RectangleF(100, 100, 50, 12));
        Assert.Equal(before, v.OnScreen(0).Y, 3);
        v.Reveal(3, new RectangleF(100, 400, 50, 12));
        var p = v.OnScreen(3);
        double hitY = p.Y + 400 * v.Scale;
        Assert.InRange(hitY, 100, 1950);
    }

    [Fact]
    public void VisiblePages_AreThoseOnScreen()
    {
        var v = A4();
        Assert.Equal((0, 1), v.VisiblePages());
        v.GoToPage(3);
        Assert.Equal(3, v.VisiblePages().First + (v.OnScreen(v.VisiblePages().First).Bottom <= 100 ? 1 : 0));
    }

    [Fact]
    public void DoubleTap_ZoomsInThenBackToWidth()
    {
        var v = A4();
        double target = v.DoubleTapScale();
        Assert.Equal(v.FitWidthScale * 2.5, target, 6);
        v.ZoomTo(target, 300, 700);
        Assert.Equal(v.FitWidthScale, v.DoubleTapScale(), 6);
    }

    [Fact]
    public void NoDocument_IsHarmless()
    {
        var v = new ViewerLayout(10, 5);
        v.SetViewport(1000, 2000, 100, 50);
        v.ScrollBy(10, 10);
        v.ZoomTo(3, 1, 1);
        v.GoToPage(1);
        Assert.Equal(0, v.CurrentPage);
        Assert.Equal((0, -1), v.VisiblePages());
    }
}
