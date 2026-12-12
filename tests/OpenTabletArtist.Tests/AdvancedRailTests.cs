using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The ADVANCED rail's one Windows-only pivot is DRIVERS (driver cleanup + VMulti, moved in from SETTINGS). The
/// rail leaves it out when the composition root passes no section for it (off Windows), rather than filtering
/// by OS itself. The pen-output status had its own OUTPUT pivot for a while; it is now the right column of
/// PLUGINS (covered by PenOutputPagesTests). The SETTINGS rail's OS filtering is covered by
/// <see cref="SettingsRailTests"/>.
/// </summary>
[Collection("AppSettingsFile")]
public class AdvancedRailTests
{
    // The tabs these tests do not exercise are never touched on these paths, so they are left out.
    private static AdvancedViewModel Advanced(object? drivers = null, object? developer = null) =>
        new(daemon: null!, configs: null!, diagnostics: null!, log: null!, plugins: null!, filters: null!, drivers,
            developer);

    [Fact]
    public void DriversIsTheOnlyWindowsOnlyPivot()
    {
        // Named rather than counted, so adding another pivot has to come here and say whether it is
        // cross-platform.
        Assert.Equal(
            new[]
            {
                AdvancedTab.Daemon, AdvancedTab.CustomTabletConfigs, AdvancedTab.Diagnostics,
                AdvancedTab.Plugins, AdvancedTab.Console, AdvancedTab.Filters, AdvancedTab.Drivers,
                AdvancedTab.Developer,
            }.OrderBy(t => t),
            System.Enum.GetValues<AdvancedTab>().OrderBy(t => t));
    }

    [Fact]
    public void TheDriversTab_SitsAfterConsole_AndThereIsNoOutputTab()
    {
        var drivers = new object();
        var advanced = Advanced(drivers);

        Assert.Equal(
            new[] { "DAEMON", "CONSOLE", "DRIVERS", "CONFIGS", "DIAGNOSTICS", "FILTERS", "PLUGINS" },
            advanced.Tabs.Select(t => t.Label));

        advanced.SelectedTab = AdvancedTab.Drivers;
        Assert.Same(drivers, advanced.SelectedContent);
    }

    /// <summary>DEV is the last tab: warnings, config errors and other test aids. It was a SETTINGS tab until it
    /// moved here, since nothing on it is a setting an artist changes.</summary>
    [Fact]
    public void TheDevTab_IsLast()
    {
        var developer = new object();
        var advanced = Advanced(new object(), developer);

        Assert.Equal("DEV", advanced.Tabs[^1].Label);
        Assert.Equal(AdvancedTab.Developer, advanced.Tabs[^1].Tab);

        advanced.SelectedTab = AdvancedTab.Developer;
        Assert.Same(developer, advanced.SelectedContent);
    }

    [Fact]
    public void WithoutADriversSection_TheDriversTab_IsLeftOut()
    {
        var advanced = Advanced(null);
        Assert.DoesNotContain(advanced.Tabs, t => t.Tab == AdvancedTab.Drivers);
    }
}
