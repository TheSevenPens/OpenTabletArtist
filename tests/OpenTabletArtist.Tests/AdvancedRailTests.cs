using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The ADVANCED rail's Windows-only pivots are OUTPUT (both pen-output methods' status and their two plugins, which are
/// Windows plugins) and DRIVERS (driver cleanup + VMulti, moved in from SETTINGS). The rail leaves each out
/// when the composition root passes no section for it (off Windows), rather than filtering by OS itself. The SETTINGS rail's OS filtering is covered by
/// <see cref="SettingsRailTests"/>.
/// </summary>
[Collection("AppSettingsFile")]
public class AdvancedRailTests
{
    // The tabs these tests do not exercise are never touched on these paths, so they are left out.
    private static AdvancedViewModel Advanced(PenOutputStatusViewModel? output, object? drivers = null) =>
        new(daemon: null!, configs: null!, diagnostics: null!, log: null!, plugins: null!, filters: null!, output, drivers);

    [Fact]
    public void OutputAndDriversAreTheOnlyWindowsOnlyPivots()
    {
        // Named rather than counted, so adding another pivot has to come here and say whether it is
        // cross-platform.
        Assert.Equal(
            new[]
            {
                AdvancedTab.Daemon, AdvancedTab.CustomTabletConfigs, AdvancedTab.Diagnostics,
                AdvancedTab.Plugins, AdvancedTab.Console, AdvancedTab.Filters, AdvancedTab.Output,
                AdvancedTab.Drivers,
            }.OrderBy(t => t),
            System.Enum.GetValues<AdvancedTab>().OrderBy(t => t));
    }

    [Fact]
    public void TheOutputTab_SitsAfterConsole_AndShowsThePenOutputSection()
    {
        using var output = new PenOutputStatusViewModel(new object(), new object());
        var advanced = Advanced(output);

        Assert.Equal(
            new[] { "DAEMON", "CONSOLE", "OUTPUT", "CONFIGS", "DIAGNOSTICS", "FILTERS", "PLUGINS" },
            advanced.Tabs.Select(t => t.Label));

        advanced.SelectedTab = AdvancedTab.Output;
        Assert.Same(output, advanced.SelectedContent);
        Assert.Equal("OUTPUT", advanced.CurrentTabTitle);
    }

    [Fact]
    public void TheDriversTab_SitsAfterOutput_AndShowsTheDriversSection()
    {
        using var output = new PenOutputStatusViewModel(new object(), new object());
        var drivers = new object();
        var advanced = Advanced(output, drivers);

        Assert.Equal(
            new[] { "DAEMON", "CONSOLE", "OUTPUT", "DRIVERS", "CONFIGS", "DIAGNOSTICS", "FILTERS", "PLUGINS" },
            advanced.Tabs.Select(t => t.Label));

        advanced.SelectedTab = AdvancedTab.Drivers;
        Assert.Same(drivers, advanced.SelectedContent);
    }

    [Fact]
    public void WithoutADriversSection_TheDriversTab_IsLeftOut()
    {
        var advanced = Advanced(null);
        Assert.DoesNotContain(advanced.Tabs, t => t.Tab == AdvancedTab.Drivers);
    }

    [Fact]
    public void WithoutAPenOutputSection_TheOutputTab_IsLeftOut()
    {
        var advanced = Advanced(null);
        Assert.DoesNotContain(advanced.Tabs, t => t.Tab == AdvancedTab.Output);
    }
}
