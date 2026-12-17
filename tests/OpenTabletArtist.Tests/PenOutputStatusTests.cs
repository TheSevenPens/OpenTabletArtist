using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The read-only pen-output column of driver, plugins (docs/design/per-tablet-pen-output.md, decision 3): each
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

    /// <summary>The VMulti probe's evidence for a driver that is installed, enabled and answering.</summary>
    private static readonly VMultiStatus Working =
        new(VMultiCheck.Read, true, true, true, "Installed & active", "Installed", "Visible, control channel open");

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
        var (ink, pointer) = PenOutputStatus.Describe(AllReady(), Working);
        Assert.True(ink.Ready);
        Assert.True(pointer.Ready);
        Assert.Equal("Used by Wacom PTH-660.", ink.Tablets);         // not the unplugged one
        Assert.Equal("Used by Huion HS611.", pointer.Tablets);
        Assert.Equal("Can run it (26H2 (build 26300.10075))", Value(pointer, "This version of Windows"));
    }

    [Fact]
    public void ATabletOnNoPenMode_IsOnNeitherList()
    {
        var (ink, pointer) = PenOutputStatus.Describe(AllReady(), Working);
        Assert.DoesNotContain("Plain", ink.Tablets);
        Assert.DoesNotContain("Plain", pointer.Tablets);
    }

    [Fact]
    public void MissingVMulti_MakesWindowsInkNotReady_AndPointsAtTheDriverBelow()
    {
        var ink = PenOutputStatus.WindowsInk(AllReady() with { VMultiInstalled = false });
        Assert.False(ink.Ready);
        Assert.True(ink.NotReady);
        Assert.Contains("install the VMulti driver below", ink.Summary);
        Assert.True(ink.Lines.Single(l => l.Label == "VMulti driver").IsProblem);
        Assert.DoesNotContain(ink.Lines, l => l.Label == "Windows Ink plugin");
    }

    /// <summary>An installed plugin is in the installed-plugins list beside these columns, so its method does
    /// not say again that it is installed. A missing one, which that list cannot show, is still listed.</summary>
    [Fact]
    public void AnInstalledPlugin_IsNotListedAgain_AMissingOneIs()
    {
        var (ink, pointer) = PenOutputStatus.Describe(AllReady(), Working);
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
        using var vm = new PenOutputStatusViewModel(new object(), new object(), snapshot: () => current, vmulti: () => Working);
        Assert.Null(vm.WindowsInk.Ready);

        current = AllReady() with { VMultiInstalled = false };
        vm.Refresh();
        Assert.False(vm.WindowsInk.Ready);
        Assert.True(vm.PenPointer.Ready);
    }

    // ── Installed is not the same as usable (#1097) ─────────────────────────────────────────────────

    [Fact]
    public void AnIncompatibleWindowsInkPlugin_IsNotReady_AndSaysWhatToDo()
    {
        var ink = PenOutputStatus.WindowsInk(AllReady() with { WinInkVersionMismatch = true }, Working);
        Assert.False(ink.Ready);
        Assert.Contains("isn't the version OTA expected", ink.Summary);
        Assert.Contains("Reinstall it below", ink.Summary);
        Assert.True(ink.Lines.Single(l => l.Label == "Windows Ink plugin").IsProblem);
    }

    [Fact]
    public void AnIncompatiblePenPointerPlugin_IsNotReady_AndSaysWhatToDo()
    {
        var pointer = PenOutputStatus.PenPointer(AllReady() with { PenPointerVersionMismatch = true });
        Assert.False(pointer.Ready);
        Assert.Contains("isn't the version OTA expected", pointer.Summary);
        Assert.True(pointer.Lines.Single(l => l.Label == "Windows Pen Pointer plugin").IsProblem);
    }

    [Theory]
    [InlineData(false, false, "Installed but disabled", "disabled")]
    [InlineData(true, false, "Installed, not active", "not active")]
    public void AnInstalledButUnusableVMulti_IsNotReady(bool enabled, bool functional, string line, string said)
    {
        var vmulti = new VMultiStatus(VMultiCheck.Read, true, enabled, functional, "", "", "");
        var ink = PenOutputStatus.WindowsInk(AllReady(), vmulti);
        Assert.False(ink.Ready);
        Assert.Equal(line, Value(ink, "VMulti driver"));
        Assert.True(ink.Lines.Single(l => l.Label == "VMulti driver").IsProblem);
        Assert.StartsWith("Not working", ink.Summary);
        Assert.Contains(said, ink.Summary);
    }

    [Fact]
    public void WithoutVMultiProbeEvidence_WindowsInkIsUnknown_NotReady()
    {
        var unread = PenOutputStatus.WindowsInk(AllReady(), VMultiStatus.Unreadable("The check did not run"));
        Assert.Null(unread.Ready);
        Assert.Equal("Couldn't check whether the VMulti driver is working.", unread.Summary);
        Assert.Null(unread.Lines.Single(l => l.Label == "VMulti driver").Ok);

        var pending = PenOutputStatus.WindowsInk(AllReady(), VMultiStatus.Pending);
        Assert.Null(pending.Ready);
        Assert.Equal("Checking...", pending.Summary);

        Assert.Null(PenOutputStatus.WindowsInk(AllReady()).Ready); // no evidence at all
    }

    [Fact]
    public void ALiveFailure_StillBlocksAnOtherwiseReadyPenPointer()
    {
        var pointer = PenOutputStatus.PenPointer(AllReady() with { PenPointerFailed = true, PenPointerVersionMismatch = false });
        Assert.False(pointer.Ready);
    }
}
