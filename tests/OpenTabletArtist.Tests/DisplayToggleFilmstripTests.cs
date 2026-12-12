using System.Linq;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The filmstrip's layout: one frame per stop, in a row that fits the tab, never overlapping.</summary>
public class DisplayToggleFilmstripTests
{
    private static DisplayInfo Display(int number, int x, int y, int w, int h) =>
        new(number, $"Monitor {number}", w, h, x, y, IsPrimary: number == 1);

    // Two 4K side by side and a 1080p below the first: the layout the strip was designed against.
    private static readonly DisplayInfo[] ThreeDisplays =
        [Display(1, 0, 0, 3840, 2160), Display(2, 3840, 0, 3840, 2160), Display(3, 400, 2160, 1920, 1080)];

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public void OneFrameAStop_InARowInsideTheTab(bool includeAll, int expected)
    {
        int stops = DisplayToggleStops.Stops(ThreeDisplays, includeAll).Count;
        var g = DisplayToggleFilmstrip.Layout(ThreeDisplays, stops, 600);

        Assert.Equal(expected, g.Frames.Count);
        Assert.All(g.Frames, f => Assert.Equal(g.Frames[0].Size, f.Size));
        Assert.All(g.Frames, f => Assert.Equal(g.Frames[0].Y, f.Y));
        for (int i = 1; i < g.Frames.Count; i++)
            Assert.True(g.Frames[i].Left >= g.Frames[i - 1].Right + DisplayToggleFilmstrip.Gap - 0.001,
                "frames leave room for the arrow between them");
        Assert.True(g.Frames[^1].Right <= 600, "the strip fits the tab");
        // The loop line comes back in on the left, so the first frame is not at the edge.
        Assert.True(g.Frames[0].Left >= DisplayToggleFilmstrip.Side - 0.001);
        Assert.True(g.Height > g.LoopY, "the loop and its label are inside the control");
    }

    [Fact]
    public void FrameHeight_FollowsTheDesktopShape_WithinLimits()
    {
        var wide = DisplayToggleFilmstrip.Layout([Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080)], 2, 600);
        var tall = DisplayToggleFilmstrip.Layout([Display(1, 0, 0, 1080, 1920), Display(2, 0, 1920, 1080, 1920)], 2, 600);

        Assert.True(wide.Frames[0].Height < wide.Frames[0].Width, "a wide desktop makes a wide frame");
        Assert.Equal(DisplayToggleFilmstrip.MaxFrameHeight, tall.Frames[0].Height); // capped, not 3x as tall
    }

    [Fact]
    public void OneDisplay_IsOneFrame_WithNoLoopBelowIt()
    {
        var one = new[] { Display(1, 0, 0, 2560, 1440) };
        var g = DisplayToggleFilmstrip.Layout(one, DisplayToggleStops.Stops(one, true).Count, 600);

        Assert.Single(g.Frames);
        Assert.True(g.Height < g.LoopY, "no room is kept for a loop that is not drawn");
    }

    [Fact]
    public void ManyStops_ShrinkToFit_ButNoSmallerThanTheMinimum()
    {
        var six = Enumerable.Range(1, 6).Select(n => Display(n, (n - 1) * 1920, 0, 1920, 1080)).ToArray();
        var g = DisplayToggleFilmstrip.Layout(six, 7, 600);

        Assert.Equal(7, g.Frames.Count);
        Assert.True(g.Frames[0].Width < DisplayToggleFilmstrip.MaxFrameWidth);
        Assert.True(g.Frames[0].Width >= DisplayToggleFilmstrip.MinFrameWidth);
        Assert.True(g.Frames[^1].Right <= 600);
    }

    [Fact]
    public void NoDisplays_DrawsNothing()
    {
        var g = DisplayToggleFilmstrip.Layout([], 0, 600);
        Assert.Empty(g.Frames);
        Assert.Equal(0, g.Height);
    }
}
