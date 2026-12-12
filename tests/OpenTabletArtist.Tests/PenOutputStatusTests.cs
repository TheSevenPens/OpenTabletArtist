using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The read-only pen-output column of ADVANCED → PLUGINS (docs/design/per-tablet-pen-output.md, decision 3): each
/// method's readiness, the facts behind it and the tablets on it, read from the health snapshot.</summary>
public class PenOutputStatusTests
{
    private static HealthSnapshot AllReady() => new()
    {
        Platform = HealthPlatform.Windows,
        DaemonConnected = true,
        WinInkInstalled = true,
        VMultiInstalled = true,
        PenPointerSupported = true,
        PenPointerInstalled = true,
        WindowsVersion = "26H2 (build 26300.10075)",
        Tablets =
        [
            new("Wacom PTH-660", true, true),
            new("Huion HS611", true, false, OutputModeIsPenPointer: true),
            new("Unplugged", false, true),
            new("Plain", true, false),
        ],
    };

    private static string Value(PenOutputStatus s, string label) => s.Lines.Single(l => l.Label == label).Value;

    [Fact]
    public void BeforeAnyReport_EverythingIsChecking_AndNoTabletsAreListed()
    {
        var (ink, pointer) = PenOutputStatus.Describe(null);
        Assert.Null(ink.Ready);
        Assert.Null(pointer.Ready);
        Assert.Equal("Checking...", ink.Summary);
        Assert.Equal("Checking...", pointer.Summary);
        Assert.All(ink.Lines.Concat(pointer.Lines), l => Assert.Null(l.Ok));
        Assert.False(ink.HasTablets);
    }

    [Fact]
    public void BothReady_ListTheirConnectedTablets()
    {
        var (ink, pointer) = PenOutputStatus.Describe(AllReady());
        Assert.True(ink.Ready);
        Assert.True(pointer.Ready);
        Assert.Equal("Used by Wacom PTH-660.", ink.Tablets);         // not the unplugged one
        Assert.Equal("Used by Huion HS611.", pointer.Tablets);
        Assert.Equal("Can run it (26H2 (build 26300.10075))", Value(pointer, "This version of Windows"));
    }

    [Fact]
    public void ATabletOnNoPenMode_IsOnNeitherList()
    {
        var (ink, pointer) = PenOutputStatus.Describe(AllReady());
        Assert.DoesNotContain("Plain", ink.Tablets);
        Assert.DoesNotContain("Plain", pointer.Tablets);
    }

    [Fact]
    public void MissingVMulti_MakesWindowsInkNotReady_AndPointsAtDrivers()
    {
        var ink = PenOutputStatus.WindowsInk(AllReady() with { VMultiInstalled = false });
        Assert.False(ink.Ready);
        Assert.True(ink.NotReady);
        Assert.Contains("DRIVERS", ink.Summary);
        Assert.True(ink.Lines.Single(l => l.Label == "VMulti driver").IsProblem);
        Assert.DoesNotContain(ink.Lines, l => l.Label == "Windows Ink plugin");
    }

    /// <summary>An installed plugin is in the installed-plugins list beside these columns, so its method does
    /// not say again that it is installed. A missing one, which that list cannot show, is still listed.</summary>
    [Fact]
    public void AnInstalledPlugin_IsNotListedAgain_AMissingOneIs()
    {
        var (ink, pointer) = PenOutputStatus.Describe(AllReady());
        Assert.DoesNotContain(ink.Lines, l => l.Label == "Windows Ink plugin");
        Assert.DoesNotContain(pointer.Lines, l => l.Label == "Windows Pen Pointer plugin");
        Assert.Equal("Installed", Value(ink, "VMulti driver")); // a driver is not in that list, so it stays

        var missing = PenOutputStatus.WindowsInk(AllReady() with { WinInkInstalled = false });
        Assert.Equal("Not installed", Value(missing, "Windows Ink plugin"));
        Assert.True(missing.Lines.Single(l => l.Label == "Windows Ink plugin").IsProblem);
    }

    [Fact]
    public void AMissingPlugin_MakesItsMethodNotReady()
    {
        Assert.False(PenOutputStatus.WindowsInk(AllReady() with { WinInkInstalled = false }).Ready);
        var pointer = PenOutputStatus.PenPointer(AllReady() with { PenPointerInstalled = false });
        Assert.False(pointer.Ready);
        Assert.Equal("Not installed", Value(pointer, "Windows Pen Pointer plugin"));
    }

    [Fact]
    public void OnAWindowsThatCantRunIt_PenPointerSaysSo_WithoutListingThePlugin()
    {
        var pointer = PenOutputStatus.PenPointer(AllReady() with { PenPointerSupported = false, PenPointerInstalled = false });
        Assert.False(pointer.Ready);
        Assert.StartsWith("Not available", pointer.Summary);
        Assert.DoesNotContain(pointer.Lines, l => l.Label == "Windows Pen Pointer plugin");
    }

    [Fact]
    public void AFailedVirtualPen_MakesPenPointerNotWorking()
    {
        var pointer = PenOutputStatus.PenPointer(AllReady() with { PenPointerFailed = true });
        Assert.False(pointer.Ready);
        Assert.StartsWith("Not working", pointer.Summary);
        Assert.True(pointer.Lines.Single(l => l.Label == "Virtual pen").IsProblem);
    }

    [Fact]
    public void UnknownSupport_IsNotCalledReady()
    {
        var pointer = PenOutputStatus.PenPointer(AllReady() with { PenPointerSupported = null });
        Assert.Null(pointer.Ready);
        Assert.Equal("Couldn't check", Value(pointer, "This version of Windows"));
    }

    [Fact]
    public void TheViewModel_FollowsRefresh()
    {
        HealthSnapshot? current = null;
        using var vm = new PenOutputStatusViewModel(new object(), new object(), snapshot: () => current);
        Assert.Null(vm.WindowsInk.Ready);

        current = AllReady() with { VMultiInstalled = false };
        vm.Refresh();
        Assert.False(vm.WindowsInk.Ready);
        Assert.True(vm.PenPointer.Ready);
    }
}
