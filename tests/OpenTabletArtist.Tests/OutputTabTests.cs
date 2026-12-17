using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdHealth;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The tablet page's output tab (#1127): which of its six choices are lit and can be picked, what it says
/// apps receive, and the one sentence under them.</summary>
[Collection(DisplayEnumeratorCollection.Name)]
public class OutputTabTests
{
    private const string NativeAbsolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private const PenOutputBackend Ink = PenOutputBackend.VMultiWindowsInk, Pointer = PenOutputBackend.PenPointer;

    private static TabletDetailViewModel Open(string mode)
    {
        var profile = new Profile { Tablet = "T", OutputMode = new PluginSettingStore(mode) { Path = mode } };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        return new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
    }

    // ── The cards ──────────────────────────────────────────────────

    [Fact]
    public void OneCardOfEachGroup_IsLit()
    {
        var vm = Open(PenOutput.WinInkAbsoluteModePath);

        Assert.True(vm.NormalMovementCard.IsSelected);
        Assert.False(vm.MouseLikeMovementCard.IsSelected);
        Assert.True(vm.PressNormallyCard.IsSelected);
        Assert.False(vm.PressLikeMouseCard.IsSelected);
        Assert.True(vm.WindowsInkCard.IsSelected);
        Assert.False(vm.PenPointerCard.IsSelected);
    }

    /// <summary>Windows Pen Pointer has no relative mode, so mouse-like movement takes it away.</summary>
    [Fact]
    public void MouseLikeMovement_DimsWindowsPenPointer_AndLeavesWindowsInk()
    {
        var vm = Open(PenOutput.WinInkRelativeModePath);

        Assert.True(vm.WindowsInkCard.IsAvailable);
        Assert.False(vm.PenPointerCard.IsAvailable);
    }

    [Fact]
    public void PressingLikeAMouse_DimsBothMethods_AndLightsNeither()
    {
        var vm = Open(NativeAbsolute);

        Assert.All([vm.WindowsInkCard, vm.PenPointerCard], card =>
        {
            Assert.False(card.IsAvailable);
            Assert.False(card.IsSelected);
        });
    }

    [Fact]
    public async Task PickingAMethod_MovesTheLight()
    {
        if (!System.OperatingSystem.IsWindows() || PenOutputMethod.PenPointerSupported == false) return;
        var vm = Open(PenOutput.WinInkAbsoluteModePath);

        await vm.SelectPenMethodCommand.ExecuteAsync(vm.PenPointerCard.Key);

        Assert.True(vm.PenPointerCard.IsSelected);
        Assert.False(vm.WindowsInkCard.IsSelected);
    }

    // ── What your apps get ─────────────────────────────────────────

    private static string[] Gets(PenOutputBackend? method, bool pressureOff = false, bool tiltOff = false, bool rotationOff = false,
        bool? ready = null)
    {
        var rows = TabletDetailViewModel.AppsGet(method, pressureOff, tiltOff, rotationOff, ready);
        Assert.Equal(["Pressure", "Tilt", "Rotation"], rows.Select(r => r.Label));
        return rows.Select(r => r.Value).ToArray();
    }

    [Fact]
    public void AppsGet_FollowsTheMethod()
    {
        Assert.Equal(["Yes", "Yes, if your pen has it", "No, needs Windows Pen Pointer"], Gets(Ink));
        Assert.Equal(["Yes", "Yes, if your pen has it", "Yes, if your pen has it"], Gets(Pointer));
        Assert.Equal(["No", "No", "No"], Gets(null));
    }

    /// <summary>The line beside the rows says the PC isn't ready, so none of them may say yes.</summary>
    [Fact]
    public void AppsGet_PromisesNothing_WhileThePcIsNotSetUp()
    {
        const string notYet = "Not yet, needs setting up";
        Assert.Equal([notYet, notYet, "No, needs Windows Pen Pointer"], Gets(Ink, ready: false));
        Assert.Equal([notYet, notYet, notYet], Gets(Pointer, ready: false));
        Assert.Equal("No, turned off on the pen page", Gets(Ink, pressureOff: true, ready: false)[0]);
        Assert.Equal("Yes", Gets(Ink, ready: true)[0]);
    }

    [Fact]
    public void AppsGet_SaysWhichWasTurnedOff_AndOnlyThatOne()
    {
        const string off = "No, turned off on the pen page";
        Assert.Equal([off, "Yes, if your pen has it", "Yes, if your pen has it"], Gets(Pointer, pressureOff: true));
        Assert.Equal(["Yes", off, "Yes, if your pen has it"], Gets(Pointer, tiltOff: true));
        Assert.Equal(["Yes", "Yes, if your pen has it", off], Gets(Pointer, rotationOff: true));
        // Not sent at all, so "turned off" would point at a switch that changes nothing.
        Assert.Equal(["No", "No", "No"], Gets(null, true, true, true));
        Assert.Equal("No, needs Windows Pen Pointer", Gets(Ink, rotationOff: true)[2]);
    }

    // ── The line under them ────────────────────────────────────────

    [Theory]
    [InlineData(null, false, true, null, "Pen output is off because pressing like a mouse sends clicks only.")]
    [InlineData(Ink, true, false, false, "Windows Ink isn't ready on this PC, so your apps may get no pressure or tilt.")]
    [InlineData(Pointer, false, true, false, "Windows Pen Pointer isn't ready on this PC, so your apps may get no pressure or tilt.")]
    [InlineData(Ink, true, false, true, "This version of Windows can't run Windows Pen Pointer.")]
    [InlineData(Ink, true, true, true, "Windows Pen Pointer is off because it works with Normal movement only.")]
    [InlineData(Ink, false, true, true, "Windows Ink is ready: the plugin and the VMulti driver are installed.")]
    [InlineData(Pointer, false, true, true, "Windows Pen Pointer is ready: its plugin is installed.")]
    [InlineData(Ink, false, null, null, "")]    // still being checked
    public void TheStatus_SaysWhatIsBroken_ThenWhatIsDimmed_ThenThatItIsReady(
        PenOutputBackend? method, bool relative, bool? supported, bool? ready, string expected) =>
        Assert.Equal(expected, TabletDetailViewModel.OutputStatusFor(method, relative, supported, ready));

    // ── About › set up as ──────────────────────────────────────────

    [Fact]
    public void SetUpAs_NamesTheThreeChoices_AndOnlyMovementOffWindows()
    {
        Assert.Equal(["Normal (Absolute)", "Presses normally", "Windows Ink (VMulti)"],
            TabletDetailViewModel.SetUpAs(true, false, Ink, onWindows: true).Select(r => r.Value));
        Assert.Equal(["Mouse-like (Relative)", "Presses like a mouse", "Off"],
            TabletDetailViewModel.SetUpAs(false, true, null, onWindows: true).Select(r => r.Value));
        Assert.Equal(["Movement"], TabletDetailViewModel.SetUpAs(true, false, null, onWindows: false).Select(r => r.Label));
    }
}
