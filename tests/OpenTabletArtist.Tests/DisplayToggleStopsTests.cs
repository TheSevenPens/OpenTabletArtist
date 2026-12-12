using System.Collections.Generic;
using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class DisplayToggleStopsTests
{
    private static DisplayInfo Display(int number, int x, int y, int w, int h) =>
        new(number, $"Monitor {number}", w, h, x, y, IsPrimary: number == 1);

    [Fact]
    public void AllDisplays_IsTheBoundingBoxOfEveryDisplay_EvenLeftOfThePrimary()
    {
        // Display 2 sits left of and above the primary, so the desktop starts at a negative corner.
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, -2560, -360, 2560, 1440) };

        var all = DisplayToggleStops.AllDisplays(displays);

        Assert.Equal((-2560, -360, 2560 + 1920, 1440), (all.X, all.Y, all.Width, all.Height));
        Assert.Equal(DisplayToggleStops.AllDisplaysNumber, all.Number);
    }

    [Fact]
    public void Stops_ByDefault_AreJustTheDisplays()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080) };

        Assert.Equal(new[] { 1, 2 }, Numbers(DisplayToggleStops.Stops(displays, false)));
    }

    [Fact]
    public void Stops_WithAllDisplays_PutAllDisplaysFirst()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080) };

        Assert.Equal(new[] { 0, 1, 2 }, Numbers(DisplayToggleStops.Stops(displays, true)));
    }

    [Fact]
    public void Stops_WithOneDisplay_NeverAddAllDisplays()
    {
        var one = new[] { Display(1, 0, 0, 1920, 1080) };

        Assert.Equal(new[] { 1 }, Numbers(DisplayToggleStops.Stops(one, true)));
    }

    [Fact]
    public void CycleText_WritesTheCycleOut_BackToTheStart()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080) };

        Assert.Equal("Display 1 → Display 2 → Display 1",
            DisplayToggleStops.CycleText(DisplayToggleStops.Stops(displays, false)));
        Assert.Equal("All displays → Display 1 → Display 2 → All displays",
            DisplayToggleStops.CycleText(DisplayToggleStops.Stops(displays, true)));
    }

    [Fact]
    public void Resolve_WithNothingSaved_FollowsTheConnectedDisplays()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080) };

        Assert.Equal(new[] { 0, 1, 2 }, Numbers(DisplayToggleStops.Resolve(displays, null, true)));
        Assert.Equal(new[] { 1, 2 }, Numbers(DisplayToggleStops.Resolve(displays, null, false)));
    }

    [Fact]
    public void Resolve_KeepsTheSavedOrder_SkippingWhatIsNotConnected_AndRepeats()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080), Display(3, 0, 1080, 1920, 1080) };

        Assert.Equal(new[] { 3, 0, 1 }, Numbers(DisplayToggleStops.Resolve(displays, [3, 0, 7, 1, 3], false)));
        Assert.Empty(DisplayToggleStops.Resolve(displays, [], true));
    }

    [Fact]
    public void Resolve_DropsAllDisplays_WithOneDisplay()
    {
        var one = new[] { Display(1, 0, 0, 1920, 1080) };
        Assert.Equal(new[] { 1 }, Numbers(DisplayToggleStops.Resolve(one, [0, 1], false)));
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 }, 0, 3, new[] { 1, 2, 3, 0 })]   // from the tray onto the end
    [InlineData(new[] { 1, 2, 3 }, 0, 0, new[] { 0, 1, 2, 3 })]   // from the tray to the front
    [InlineData(new[] { 1, 2, 3 }, 1, 3, new[] { 2, 3, 1 })]      // first stop dragged past the last
    [InlineData(new[] { 1, 2, 3 }, 3, 0, new[] { 3, 1, 2 })]      // last stop to the front
    [InlineData(new[] { 1, 2, 3 }, 1, 2, new[] { 2, 1, 3 })]      // one place on (counting its old place)
    [InlineData(new[] { 1, 2, 3 }, 2, 2, new[] { 1, 2, 3 })]      // dropped where it was
    [InlineData(new int[0], 2, 0, new[] { 2 })]                   // into an empty cycle
    public void Place_PutsTheStopThere(int[] visible, int stop, int index, int[] expected) =>
        Assert.Equal(expected, DisplayToggleStops.Place(visible, visible, stop, index));

    [Fact]
    public void ArrangingTheConnectedStops_KeepsASavedDisplayThatIsUnplugged()
    {
        // Display 3 is saved but not connected now: arranging 1 and 2 must not forget it.
        Assert.Equal(new[] { 2, 1, 3 }, DisplayToggleStops.Place([1, 2], [1, 3, 2], 2, 0));
        Assert.Equal(new[] { 2, 3 }, DisplayToggleStops.Remove([1, 2], [1, 3, 2], 1));
    }

    private static int[] Numbers(IReadOnlyList<DisplayInfo> stops)
    {
        var n = new int[stops.Count];
        for (int i = 0; i < n.Length; i++) n[i] = stops[i].Number;
        return n;
    }
}

[Collection("AppSettingsFile")]
public class DisplayToggleSettingsTests
{
    [Fact]
    public void IncludeAllDisplays_IsOffByDefault_AndRoundTripsPerTablet()
    {
        const string tablet = "Display Toggle Test Tablet", other = "Display Toggle Other Tablet";
        DisplayToggleSettings.SetIncludesAllDisplays(tablet, false);
        DisplayToggleSettings.SetIncludesAllDisplays(other, false);
        Assert.False(DisplayToggleSettings.IncludesAllDisplays(tablet));

        DisplayToggleSettings.SetIncludesAllDisplays(tablet, true);
        Assert.True(DisplayToggleSettings.IncludesAllDisplays(tablet));
        Assert.False(DisplayToggleSettings.IncludesAllDisplays(other));

        DisplayToggleSettings.SetIncludesAllDisplays(tablet, false);
        Assert.False(DisplayToggleSettings.IncludesAllDisplays(tablet));
    }
}

[Collection("AppSettingsFile")]
public class DisplayToggleStopOrderTests
{
    [Fact]
    public void StopOrder_IsAbsentUntilSaved_RoundTrips_AndResetForgetsIt()
    {
        const string tablet = "Display Toggle Order Test Tablet";
        DisplayToggleSettings.Reset(tablet);
        Assert.Null(DisplayToggleSettings.StopOrder(tablet));

        DisplayToggleSettings.SetStopOrder(tablet, [3, 0, 1]);
        Assert.Equal(new[] { 3, 0, 1 }, DisplayToggleSettings.StopOrder(tablet));

        DisplayToggleSettings.SetStopOrder(tablet, []);
        Assert.Empty(DisplayToggleSettings.StopOrder(tablet)!); // empty is saved, not "follow the displays"

        DisplayToggleSettings.SetIncludesAllDisplays(tablet, true);
        DisplayToggleSettings.Reset(tablet);
        Assert.Null(DisplayToggleSettings.StopOrder(tablet));
        Assert.False(DisplayToggleSettings.IncludesAllDisplays(tablet));
    }

    [Fact]
    public void ASavedOrder_WinsOverTheOlderAllDisplaysChoice()
    {
        const string tablet = "Display Toggle Order Test Tablet 2";
        var displays = new[]
        {
            new DisplayInfo(1, "A", 1920, 1080, 0, 0, IsPrimary: true),
            new DisplayInfo(2, "B", 1920, 1080, 1920, 0, IsPrimary: false),
        };
        DisplayToggleSettings.Reset(tablet);
        DisplayToggleSettings.SetIncludesAllDisplays(tablet, true);
        Assert.Equal(new[] { 0, 1, 2 }, DisplayToggleSettings.Stops(tablet, displays).Select(s => s.Number));

        DisplayToggleSettings.SetStopOrder(tablet, [2, 1]);
        Assert.Equal(new[] { 2, 1 }, DisplayToggleSettings.Stops(tablet, displays).Select(s => s.Number));
        DisplayToggleSettings.Reset(tablet);
    }
}
