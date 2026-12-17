using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The DRIVER page's tabs: OpenTabletDriver on this PC. CONFLICTS is the one Windows-only tab, left out when
/// the composition root passes nothing for it.</summary>
public class DriverPageTabsTests
{
    // The tabs these tests don't open are never touched, so they are left out.
    private static DriverPageViewModel Page(DriverCleanupViewModel? conflicts) =>
        new(daemon: null!, plugins: null!, conflicts, configs: null!, log: null!);

    [Fact]
    public void OnWindows_AllFiveTabsShow_InOrder()
    {
        var conflicts = new DriverCleanupViewModel(new FakeDialogService());
        var page = Page(conflicts);

        Assert.Equal(["DAEMON", "PLUGINS", "CONFLICTS", "CONFIGS", "CONSOLE"], page.Tabs.Select(t => t.Label));

        page.SelectedTab = DriverTab.Conflicts;
        Assert.Same(conflicts, page.SelectedContent);
    }

    [Fact]
    public void WithoutAConflictsSection_TheTabIsLeftOut_AndALinkToItOpensTheDaemonTab()
    {
        var page = Page(null);
        Assert.DoesNotContain(page.Tabs, t => t.Tab == DriverTab.Conflicts);

        page.SelectedTab = DriverTab.Conflicts;
        Assert.Equal(DriverTab.Daemon, page.SelectedTab);
    }

    /// <summary>The page is about the driver. One tablet's filters and diagnostics are on the tablet page and the
    /// developer tools are on the app page, so a tab added here has to come and say what it is about (#1127).</summary>
    [Fact]
    public void NothingOnIt_IsAboutOneTabletOrTheApp() =>
        Assert.Equal(["Daemon", "Plugins", "Conflicts", "Configs", "Console"], System.Enum.GetNames<DriverTab>());
}
