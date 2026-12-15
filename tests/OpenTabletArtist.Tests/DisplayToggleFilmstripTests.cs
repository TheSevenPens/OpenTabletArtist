using System.Linq;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The filmstrip's layout: one frame per stop, in a row that fills the width it is given and never
/// overlaps, growing taller as it grows wider.</summary>
public class DisplayToggleFilmstripTests
{
    private static DisplayInfo Display(int number, int x, int y, int w, int h) =>
        new(number, $"Monitor {number}", w, h, x, y, IsPrimary: number == 1);

    // Two 4K side by side and a 1080p below the first: the layout the strip was designed against.
    private static readonly DisplayInfo[] ThreeDisplays =
        [Display(1, 0, 0, 3840, 2160), Display(2, 3840, 0, 3840, 2160), Display(3, 400, 2160, 1920, 1080)];

    private static void AssertARow(DisplayToggleFilmstrip.Geometry g, double width)
    {
        Assert.All(g.Frames, f => Assert.Equal(g.Frames[0].Size, f.Size));
        Assert.All(g.Frames, f => Assert.Equal(g.Frames[0].Y, f.Y));
        for (int i = 1; i < g.Frames.Count; i++)
            Assert.True(g.Frames[i].Left >= g.Frames[i - 1].Right + DisplayToggleFilmstrip.BaseGap - 0.001,
                "frames leave room for the arrow between them");
        // The loop line runs round both ends, so neither end frame touches the edge.
        Assert.True(g.Frames[0].Left >= DisplayToggleFilmstrip.BaseSide - 0.001);
        Assert.True(g.Frames[^1].Right <= width - DisplayToggleFilmstrip.BaseSide + 0.001, "the strip fits");
    }

    [Theory]
    [InlineData(2, 600)]
    [InlineData(3, 600)]
    [InlineData(2, 1500)]
    [InlineData(3, 2400)]
    public void OneFrameAStop_InARowThatFillsTheWidth(int stops, double width)
    {
        var g = DisplayToggleFilmstrip.Layout(ThreeDisplays, stops, width);

        Assert.Equal(stops, g.Frames.Count);
        AssertARow(g, width);
        // Filled: the space left over at the right is no more than the room the loop needs.
        Assert.True(width - g.Frames[^1].Right <= DisplayToggleFilmstrip.BaseSide * g.Scale + 0.5,
            $"the row ends at {g.Frames[^1].Right:0} of {width}");
        Assert.True(g.Height > g.LoopY, "the loop and its label are inside the control");
    }

    [Fact]
    public void AWiderStrip_HasBiggerFrames_AndIsTaller()
    {
        var narrow = DisplayToggleFilmstrip.Layout(ThreeDisplays, 3, 600);
        var wide = DisplayToggleFilmstrip.Layout(ThreeDisplays, 3, 1800);

        Assert.True(wide.Frames[0].Width > 2.5 * narrow.Frames[0].Width);
        Assert.True(wide.Frames[0].Height > 2.5 * narrow.Frames[0].Height, "frames keep the desktop's shape");
        Assert.True(wide.Height > narrow.Height);
        Assert.True(wide.TextScale > 1 && wide.TextScale < wide.Scale, "text grows, but more slowly");
    }

    [Fact]
    public void ATallDesktop_StopsGrowingAtTheHeightLimit_AndKeepsItsShape()
    {
        DisplayInfo[] stacked = [Display(1, 0, 0, 1080, 1920), Display(2, 0, 1920, 1080, 1920)];
        var g = DisplayToggleFilmstrip.Layout(stacked, 2, 2000);

        Assert.Equal(DisplayToggleFilmstrip.MaxFrameHeight, g.Frames[0].Height);
        Assert.True(g.Frames[0].Width < g.Frames[0].Height, "narrowed to the desktop's shape, not stretched");
        AssertARow(g, 2000);
    }

    [Fact]
    public void OneDisplay_IsOneFrame_WithNoLoopBelowIt()
    {
        var one = new[] { Display(1, 0, 0, 2560, 1440) };
        var g = DisplayToggleFilmstrip.Layout(one, 1, 600);

        Assert.Single(g.Frames);
        Assert.True(g.Height < g.LoopY, "no room is kept for a loop that is not drawn");
    }

    [Fact]
    public void OneDisplay_StaysSmall_HoweverWideTheStrip()
    {
        var one = new[] { Display(1, 0, 0, 2560, 1440) };
        var narrow = DisplayToggleFilmstrip.Layout(one, 1, 600);
        var wide = DisplayToggleFilmstrip.Layout(one, 1, 2400);

        Assert.Equal(DisplayToggleFilmstrip.BaseFrameWidth, wide.Frames[0].Width);
        Assert.Equal(narrow.Frames[0], wide.Frames[0]);
        Assert.Equal(1, wide.TextScale);
    }

    [Fact]
    public void ManyStops_InANarrowStrip_ShrinkToFit_ButNoSmallerThanTheMinimum()
    {
        var seven = Enumerable.Range(1, 7).Select(n => Display(n, (n - 1) * 1920, 0, 1920, 1080)).ToArray();
        var g = DisplayToggleFilmstrip.Layout(seven, 7, 600);

        Assert.Equal(7, g.Frames.Count);
        Assert.Equal(1, g.Scale);
        Assert.True(g.Frames[0].Width < DisplayToggleFilmstrip.BaseFrameWidth);
        Assert.True(g.Frames[0].Width >= DisplayToggleFilmstrip.MinFrameWidth);
        AssertARow(g, 600);
    }

    [Fact]
    public void TheTray_HasOneCardPerDisplay_AndNoOthers() =>
        Assert.Equal(ThreeDisplays.Length, DisplayToggleTray.CardRects(ThreeDisplays, 1200).Count);

    [Fact]
    public void NoDisplays_DrawsNothing()
    {
        var g = DisplayToggleFilmstrip.Layout([], 0, 600);
        Assert.Empty(g.Frames);
        Assert.Equal(0, g.Height);
    }
}
