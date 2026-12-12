using System.Collections.Generic;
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
