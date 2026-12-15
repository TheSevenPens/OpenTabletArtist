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
    public void CycleText_WritesTheCycleOut_BackToTheStart()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080) };

        Assert.Equal("Display 1 → Display 2 → Display 1",
            DisplayToggleStops.CycleText(displays));
    }

    [Fact]
    public void Resolve_WithNothingSaved_FollowsTheConnectedDisplays()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080) };

        Assert.Equal(new[] { 1, 2 }, Numbers(DisplayToggleStops.Resolve(displays, null)));
    }

    [Fact]
    public void Resolve_KeepsTheSavedOrder_SkippingWhatIsNotConnected_AndRepeats()
    {
        var displays = new[] { Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080), Display(3, 0, 1080, 1920, 1080) };

        Assert.Equal(new[] { 3, 1 }, Numbers(DisplayToggleStops.Resolve(displays, [3, 7, 1, 3])));
        Assert.Empty(DisplayToggleStops.Resolve(displays, []));
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 }, 4, 3, new[] { 1, 2, 3, 4 })]   // from the tray onto the end
    [InlineData(new[] { 1, 2, 3 }, 4, 0, new[] { 4, 1, 2, 3 })]   // from the tray to the front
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
public class DisplayToggleStopOrderTests
{
    [Fact]
    public void StopOrder_IsAbsentUntilSaved_RoundTrips_AndResetForgetsIt()
    {
        const string tablet = "Display Toggle Order Test Tablet";
        DisplayToggleSettings.Reset(tablet);
        Assert.Null(DisplayToggleSettings.StopOrder(tablet));

        DisplayToggleSettings.SetStopOrder(tablet, [3, 2, 1]);
        Assert.Equal(new[] { 3, 2, 1 }, DisplayToggleSettings.StopOrder(tablet));

        DisplayToggleSettings.SetStopOrder(tablet, []);
        Assert.Empty(DisplayToggleSettings.StopOrder(tablet)!); // empty is saved, not "follow the displays"

        DisplayToggleSettings.Reset(tablet);
        Assert.Null(DisplayToggleSettings.StopOrder(tablet));
    }

    /// <summary>v0.86.0 could save an "All displays" stop, as 0. OTA never supported that mapping, so a cycle
    /// saved with it loads without it, and the next edit saves it without.</summary>
    [Theory]
    [InlineData("0,1,2", new[] { 1, 2 })]
    [InlineData("2,0,1", new[] { 2, 1 })]
    [InlineData("0,1", new[] { 1 })]
    [InlineData("0", new int[0])]
    public void ACycleSavedWithAllDisplays_LoadsWithoutIt(string saved, int[] expected)
    {
        const string tablet = "Display Toggle Order Test Tablet 2";
        DisplayInfo[] displays =
        [
            new(1, "A", 1920, 1080, 0, 0, IsPrimary: true),
            new(2, "B", 1920, 1080, 1920, 0, IsPrimary: false),
        ];
        AppSettings.Set(DisplayToggleSettings.StopOrderKey(tablet), saved);

        Assert.Equal(expected, DisplayToggleSettings.StopOrder(tablet));
        Assert.Equal(expected, DisplayToggleSettings.Stops(tablet, displays).Select(s => s.Number));

        DisplayToggleSettings.Reset(tablet);
    }
}
