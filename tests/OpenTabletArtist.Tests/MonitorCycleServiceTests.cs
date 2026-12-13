using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class MonitorCycleServiceTests
{
    private static DisplayInfo Display(int number, int x, int y, int w, int h) =>
        new(number, $"Monitor {number}", w, h, x, y, IsPrimary: number == 1);

    private static readonly IReadOnlyList<DisplayInfo> TwoDisplays = new[]
    {
        Display(1, 0, 0, 1920, 1080),
        Display(2, 1920, 0, 2560, 1440),
    };

    // A tablet profile already mapped to the given display (tablet area pre-sized so the null-digitizer
    // fallback in the service has a non-degenerate area to work from).
    private static Settings SettingsMappedTo(DisplayInfo display, string tablet = "Test Tablet")
    {
        var profile = new Profile
        {
            OutputMode = TestOtd.Output(),
            Tablet = tablet,
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 100, Height = 100 },
            },
        };
        DisplayMappingApplier.ApplyToProfile(profile, (100f, 100f), display, TwoDisplays);
        return new Settings { Profiles = new ProfileCollection { profile } };
    }

    private static MonitorCycleService NewService(FakeSettingsCoordinator coord, FakeDeviceData device,
        IReadOnlyList<DisplayInfo>? displays = null, bool includesAllDisplays = false)
        => new(coord, device, () => displays ?? TwoDisplays, (_, d) => DisplayToggleStops.Stops(d, includesAllDisplays));

    [Fact]
    public async Task Cycle_MovesActiveTabletToNextDisplay()
    {
        var coord = new FakeSettingsCoordinator { CurrentSettings = SettingsMappedTo(TwoDisplays[0]) };
        var device = new FakeDeviceData { ActiveTabletName = "Test Tablet" };
        var svc = NewService(coord, device);
        string? message = null; svc.Cycled += m => message = m;

        await svc.CycleAsync();

        Assert.NotNull(coord.Applied);
        var profile = coord.CurrentSettings!.Profiles[0];
        Assert.Equal(2, DisplayMappingApplier.CurrentlyMapped(profile, TwoDisplays)!.Number);
        Assert.Contains("Test Tablet", message);
    }

    [Fact]
    public async Task Cycle_WrapsFromLastToFirst()
    {
        var coord = new FakeSettingsCoordinator { CurrentSettings = SettingsMappedTo(TwoDisplays[1]) };
        var device = new FakeDeviceData { ActiveTabletName = "Test Tablet" };
        var svc = NewService(coord, device);

        await svc.CycleAsync();

        var profile = coord.CurrentSettings!.Profiles[0];
        Assert.Equal(1, DisplayMappingApplier.CurrentlyMapped(profile, TwoDisplays)!.Number);
    }

    [Fact]
    public async Task Cycle_NoOp_WhenSingleDisplay()
    {
        var coord = new FakeSettingsCoordinator { CurrentSettings = SettingsMappedTo(TwoDisplays[0]) };
        var device = new FakeDeviceData { ActiveTabletName = "Test Tablet" };
        var svc = NewService(coord, device, new[] { Display(1, 0, 0, 1920, 1080) });
        string? message = null; svc.Cycled += m => message = m;

        await svc.CycleAsync();

        Assert.Null(coord.Applied);        // nothing persisted
        Assert.Contains("one display", message);
    }

    [Fact]
    public async Task Cycle_NoOp_WhenNoActiveTablet()
    {
        var coord = new FakeSettingsCoordinator { CurrentSettings = SettingsMappedTo(TwoDisplays[0]) };
        var device = new FakeDeviceData { ActiveTabletName = null };  // and no detected tablets
        var svc = NewService(coord, device);
        string? message = null; svc.Cycled += m => message = m;

        await svc.CycleAsync();

        Assert.Null(coord.Applied);
        Assert.Contains("active tablet", message);
    }

    private static readonly IReadOnlyList<DisplayInfo> ThreeDisplays = new[]
    {
        Display(1, 0, 0, 1920, 1080),
        Display(2, 1920, 0, 1920, 1080),
        Display(3, 3840, 0, 1920, 1080),
    };

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 3)]   // wraps from the first to the last
    [InlineData(3, 2)]
    public async Task CycleBackwards_MovesToThePreviousDisplay(int from, int to)
    {
        var settings = SettingsMappedTo(TwoDisplays[0]);
        DisplayMappingApplier.ApplyToProfile(settings.Profiles[0], (100f, 100f), ThreeDisplays[from - 1], ThreeDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = settings };
        var svc = NewService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, ThreeDisplays);

        await svc.CycleAsync(backwards: true);

        Assert.Equal(to, DisplayMappingApplier.CurrentlyMapped(coord.CurrentSettings!.Profiles[0], ThreeDisplays)!.Number);
    }

    [Fact]
    public async Task CycleForwards_AndThenBackwards_ComesBackToTheStart()
    {
        var settings = SettingsMappedTo(TwoDisplays[0]);
        DisplayMappingApplier.ApplyToProfile(settings.Profiles[0], (100f, 100f), ThreeDisplays[1], ThreeDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = settings };
        var svc = NewService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, ThreeDisplays);

        await svc.CycleAsync();
        await svc.CycleAsync(backwards: true);

        Assert.Equal(2, DisplayMappingApplier.CurrentlyMapped(coord.CurrentSettings!.Profiles[0], ThreeDisplays)!.Number);
    }

    // ── "All displays" as a stop (the tablet page's Display toggle tab) ─────────────────────────────

    private static Profile MappedTo(DisplayInfo stop, IReadOnlyList<DisplayInfo> displays)
    {
        var settings = SettingsMappedTo(TwoDisplays[0]);
        DisplayMappingApplier.ApplyToProfile(settings.Profiles[0], (100f, 100f), stop, displays);
        return settings.Profiles[0];
    }

    private static int? MappedStop(Profile profile, IReadOnlyList<DisplayInfo> displays) =>
        DisplayMappingApplier.CurrentlyMapped(profile, DisplayToggleStops.Stops(displays, true))?.Number;

    [Theory]
    [InlineData(2, 0)]   // the last display goes on to All displays
    [InlineData(0, 1)]   // All displays goes on to the first display
    [InlineData(1, 2)]
    public async Task WithAllDisplays_TheCycleIsAllThenEachDisplay(int from, int to)
    {
        var stops = DisplayToggleStops.Stops(TwoDisplays, true);
        var profile = MappedTo(stops.Single(s => s.Number == from), TwoDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = NewService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, includesAllDisplays: true);

        await svc.CycleAsync();

        Assert.Equal(to, MappedStop(coord.CurrentSettings!.Profiles[0], TwoDisplays));
    }

    [Fact]
    public async Task WithAllDisplays_TheMappingCoversTheWholeDesktop()
    {
        var profile = MappedTo(TwoDisplays[1], TwoDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = NewService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, includesAllDisplays: true);
        string? message = null; svc.Cycled += m => message = m;

        await svc.CycleAsync();

        var display = coord.CurrentSettings!.Profiles[0].AbsoluteModeSettings!.Display;
        Assert.Equal(1920 + 2560, display.Width);
        Assert.Equal(1440, display.Height);
        Assert.Equal((1920 + 2560) / 2f, display.X);
        Assert.Equal(1440 / 2f, display.Y);
        Assert.Contains("All displays", message);
    }

    [Fact]
    public async Task WithoutAllDisplays_TheLastDisplayWrapsToTheFirst()
    {
        var profile = MappedTo(TwoDisplays[1], TwoDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = NewService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, includesAllDisplays: false);

        await svc.CycleAsync();

        Assert.Equal(1, DisplayMappingApplier.CurrentlyMapped(coord.CurrentSettings!.Profiles[0], TwoDisplays)?.Number);
    }

    [Fact]
    public async Task WithAllDisplays_BackwardsFromTheFirstDisplay_GoesToAllDisplays()
    {
        var profile = MappedTo(TwoDisplays[0], TwoDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = NewService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, includesAllDisplays: true);

        await svc.CycleAsync(backwards: true);

        Assert.Equal(0, MappedStop(coord.CurrentSettings!.Profiles[0], TwoDisplays));
    }

    [Fact]
    public async Task ASavedOrder_IsTheCycle_SkippingDisplaysThatAreNotInIt()
    {
        DisplayInfo[] three =
        [
            .. TwoDisplays,
            new DisplayInfo(3, "Monitor 3", 1920, 1080, 0, 1440, IsPrimary: false),
        ];
        var profile = MappedTo(three[2], three);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        // Display 3, then Display 1: Display 2 is not in the cycle.
        var svc = new MonitorCycleService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, () => three,
            (_, d) => DisplayToggleStops.Resolve(d, [3, 1], false));

        await svc.CycleAsync();
        Assert.Equal(1, MappedStop(coord.CurrentSettings!.Profiles[0], three));
        await svc.CycleAsync();
        Assert.Equal(3, MappedStop(coord.CurrentSettings!.Profiles[0], three));
    }

    // ── A cycle that leaves out the desktop's top-left display (#1094) ──────────────────────────────
    // OTD places every mapping from the top-left corner of all connected displays. A cycle that leaves
    // that display out must still be recognised against the whole desktop, or every press re-maps to the
    // same stop. Assertions read the mapping against the whole layout too.

    public static TheoryData<string, DisplayInfo[], int[]> SparseCycles => new()
    {
        // Side by side; the cycle leaves out Display 1 at x = 0.
        { "leftmost left out", [Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080), Display(3, 3840, 0, 1920, 1080)], [2, 3] },
        // Stacked; the cycle leaves out Display 1 at y = 0.
        { "topmost left out", [Display(1, 0, 0, 1920, 1080), Display(2, 0, 1080, 1920, 1080), Display(3, 0, 2160, 1920, 1080)], [2, 3] },
        // A display left of and above the primary: the desktop starts at negative coordinates.
        { "negative origin left out", [Display(1, 0, 0, 1920, 1080), Display(2, -1920, -300, 1920, 1080), Display(3, 1920, 200, 2560, 1440)], [1, 3] },
        // The same desktop with All displays in the cycle and the top-left display left out.
        { "all displays, top-left left out", [Display(1, 0, 0, 1920, 1080), Display(2, -1920, -300, 1920, 1080), Display(3, 1920, 200, 2560, 1440)], [DisplayToggleStops.AllDisplaysNumber, 3] },
    };

    private static int? MappedOnDesktop(Profile profile, IReadOnlyList<DisplayInfo> displays) =>
        DisplayMappingApplier.CurrentlyMapped(profile, [DisplayToggleStops.AllDisplays(displays), .. displays], displays)?.Number;

    [Theory]
    [MemberData(nameof(SparseCycles))]
    public async Task ACycleWithoutTheTopLeftDisplay_StillAdvances_BothWays(string layout, DisplayInfo[] displays, int[] order)
    {
        _ = layout;
        var stops = DisplayToggleStops.Resolve(displays, order, false);
        var profile = MappedTo(stops[0], displays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = new MonitorCycleService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, () => displays,
            (_, d) => DisplayToggleStops.Resolve(d, order, false));
        Assert.Equal(order[0], MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));

        await svc.CycleAsync();
        Assert.Equal(order[1], MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));
        await svc.CycleAsync();
        Assert.Equal(order[0], MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));
        await svc.CycleAsync(backwards: true);
        Assert.Equal(order[1], MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));
        await svc.CycleAsync(backwards: true);
        Assert.Equal(order[0], MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));
    }

    [Fact]
    public async Task AOneStopCycle_WithoutTheTopLeftDisplay_StaysOnItsStop()
    {
        DisplayInfo[] displays = [Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080), Display(3, 3840, 0, 1920, 1080)];
        var profile = MappedTo(displays[2], displays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = new MonitorCycleService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, () => displays,
            (_, d) => DisplayToggleStops.Resolve(d, [3], false));

        await svc.CycleAsync();

        Assert.Equal(3, MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));
    }

    [Fact]
    public async Task AMappingOnNoStop_StartsAtTheFirst_EvenWithoutTheTopLeftDisplay()
    {
        DisplayInfo[] displays = [Display(1, 0, 0, 1920, 1080), Display(2, 1920, 0, 1920, 1080), Display(3, 3840, 0, 1920, 1080)];
        var profile = MappedTo(displays[0], displays); // Display 1, which is not in the cycle
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = new MonitorCycleService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, () => displays,
            (_, d) => DisplayToggleStops.Resolve(d, [3, 2], false));

        await svc.CycleAsync();

        Assert.Equal(3, MappedOnDesktop(coord.CurrentSettings!.Profiles[0], displays));
    }

    [Fact]
    public async Task AnEmptyCycle_ChangesNothing_AndSaysWhy()
    {
        var profile = MappedTo(TwoDisplays[0], TwoDisplays);
        var coord = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { profile } } };
        var svc = new MonitorCycleService(coord, new FakeDeviceData { ActiveTabletName = "Test Tablet" }, () => TwoDisplays,
            (_, _) => []);
        string? message = null; svc.Cycled += m => message = m;

        await svc.CycleAsync();

        Assert.Equal(1, MappedStop(coord.CurrentSettings!.Profiles[0], TwoDisplays));
        Assert.Contains("no stops", message);
    }
}
