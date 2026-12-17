using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The DRIVER page's tabs: OpenTabletDriver on this PC. VMULTI and CONFLICTS are Windows only, each left
/// out when the composition root passes nothing for it.</summary>
public class DriverPageTabsTests
{
    // The tabs these tests don't open are never touched, so they are left out.
    private static DriverPageViewModel Page(DriverCleanupViewModel? conflicts, VMultiViewModel? vmulti = null) =>
        new(daemon: null!, plugins: null!, vmulti, conflicts, configs: null!, log: null!);

    [Fact]
    public void OnWindows_AllSixTabsShow_InOrder()
    {
        using var health = new HealthService(new FakeConnectionState(), new FakeDeviceData(), new DriverConflictMonitor(),
            _ => new TaskCompletionSource<OtdHealth.Collector.HealthAnalysisReport>().Task);
        using var vmulti = new VMultiViewModel(new FakeDialogService(), health);
        var conflicts = new DriverCleanupViewModel(new FakeDialogService());
        var page = Page(conflicts, vmulti);

        Assert.Equal(["DAEMON", "PLUGINS", "VMULTI", "CONFLICTS", "CONFIGS", "CONSOLE"], page.Tabs.Select(t => t.Label));

        page.SelectedTab = DriverTab.Conflicts;
        Assert.Same(conflicts, page.SelectedContent);
        page.SelectedTab = DriverTab.VMulti;
        Assert.Same(vmulti, page.SelectedContent);
    }

    [Fact]
    public void OffWindows_VMultiAndConflictsAreLeftOut_AndALinkToThemOpensTheDaemonTab()
    {
        var page = Page(null);
        Assert.DoesNotContain(page.Tabs, t => t.Tab is DriverTab.Conflicts or DriverTab.VMulti);

        page.SelectedTab = DriverTab.Conflicts;
        Assert.Equal(DriverTab.Daemon, page.SelectedTab);
        page.SelectedTab = DriverTab.VMulti;
        Assert.Equal(DriverTab.Daemon, page.SelectedTab);
    }

    /// <summary>The page is about the driver. One tablet's filters and diagnostics are on the tablet page and the
    /// developer tools are on the app page, so a tab added here has to come and say what it is about (#1127).</summary>
    [Fact]
    public void NothingOnIt_IsAboutOneTabletOrTheApp() =>
        Assert.Equal(["Daemon", "Plugins", "VMulti", "Conflicts", "Configs", "Console"], System.Enum.GetNames<DriverTab>());
}
