using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdHealth;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The tablet page's basics tab (#1127): which of its six choices are lit and can be picked, what it says
/// apps receive, and the one sentence under them.</summary>
[Collection(DisplayEnumeratorCollection.Name)]
public class OutputChoicesTests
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

    /// <summary>The pressure, tilt and rotation rows' values, in that order.</summary>
    private static string[] Gets(PenOutputBackend? method, bool pressureOff = false, bool tiltOff = false, bool rotationOff = false,
        bool? ready = null)
    {
        var rows = TabletDetailViewModel.AppsGet(method, pressureOff, tiltOff, rotationOff, ready);
        return new[] { "Pressure", "Tilt", "Rotation" }.Select(l => rows.Single(r => r.Label == l).Value).ToArray();
    }

    /// <summary>One row's value.</summary>
    private static string Row(string label, PenOutputBackend? method, bool relative = false, bool pressureOff = false,
        bool? ready = null) =>
        TabletDetailViewModel.AppsGet(method, pressureOff, false, false, ready, relative).Single(r => r.Label == label).Value;

    [Fact]
    public void AppsGet_ListsEachThingTheConfigurationChanges_InOrder() =>
        Assert.Equal(["Pressure", "Pressure range", "Tilt", "Rotation", "Eraser", "Pen buttons", "Mouse-like movement", "Display mapping"],
            TabletDetailViewModel.AppsGet(Ink, false, false, false).Select(r => r.Label));

    /// <summary>The range each method sends, read from the plugins: VMulti's Windows Ink 0 to 8191, Windows' pointer
    /// pen 0 to 1024. None when no pressure is sent.</summary>
    [Fact]
    public void PressureRange_IsWhatTheMethodSends()
    {
        Assert.Equal("0 to 8191", Row("Pressure range", Ink));
        Assert.Equal("0 to 1024", Row("Pressure range", Pointer));
        Assert.Equal("None", Row("Pressure range", null));
        Assert.Equal("None", Row("Pressure range", Pointer, pressureOff: true));
    }

    [Fact]
    public void Eraser_NeedsAPenMethod()
    {
        Assert.Equal("Yes", Row("Eraser", Ink));
        Assert.Equal("Yes", Row("Eraser", Pointer));
        Assert.Equal("No", Row("Eraser", null));
        Assert.Equal("Not yet, needs setting up", Row("Eraser", Pointer, ready: false));
    }

    /// <summary>Only Windows Ink also turns a pen button into a mouse click (BindingSafety); pressing like a mouse
    /// makes them nothing but clicks.</summary>
    [Fact]
    public void PenButtons_SayWhetherTheyCanBeMouseClicks()
    {
        Assert.Equal("Yes, and as mouse clicks", Row("Pen buttons", Ink));
        Assert.Equal("Yes, but not as mouse clicks", Row("Pen buttons", Pointer));
        Assert.Equal("Mouse clicks only", Row("Pen buttons", null));
        Assert.Equal("Not yet, needs setting up", Row("Pen buttons", Ink, ready: false));
    }

    [Fact]
    public void MouseLikeMovement_IsNotAvailableOnPenPointer()
    {
        Assert.Equal("Yes", Row("Mouse-like movement", Ink));
        Assert.Equal("Yes", Row("Mouse-like movement", Ink, relative: true));
        Assert.Equal("No (needs Windows Ink)", Row("Mouse-like movement", Pointer));
        Assert.Equal("Yes", Row("Mouse-like movement", null));
    }

    [Fact]
    public void DisplayMapping_AppliesToNormalMovementOnly()
    {
        Assert.Equal("Yes", Row("Display mapping", Ink));
        Assert.Equal("No (needs Normal movement)", Row("Display mapping", Ink, relative: true));
        Assert.Equal("No (needs Normal movement)", Row("Display mapping", null, relative: true));
        Assert.Equal("Yes", Row("Display mapping", Pointer));
    }

    /// <summary>The view model reads movement from the tablet's own output mode.</summary>
    [Fact]
    public void TheFeatures_FollowTheTabletsMovement()
    {
        if (!System.OperatingSystem.IsWindows()) return;
        string Mapping(TabletDetailViewModel vm) => vm.AppsGetFacts.Single(r => r.Label == "Display mapping").Value;
        Assert.Equal("Yes", Mapping(Open(PenOutput.WinInkAbsoluteModePath)));
        Assert.Equal("No (needs Normal movement)", Mapping(Open(PenOutput.WinInkRelativeModePath)));
    }

    [Fact]
    public void AppsGet_FollowsTheMethod()
    {
        Assert.Equal(["Yes", "Yes", "No (needs Windows Pen Pointer)"], Gets(Ink));
        Assert.Equal(["Yes", "Yes", "Yes"], Gets(Pointer));
        Assert.Equal(["No", "No", "No"], Gets(null));
    }

    /// <summary>The line beside the rows says the PC isn't ready, so none of them may say yes.</summary>
    [Fact]
    public void AppsGet_PromisesNothing_WhileThePcIsNotSetUp()
    {
        const string notYet = "Not yet, needs setting up";
        Assert.Equal([notYet, notYet, "No (needs Windows Pen Pointer)"], Gets(Ink, ready: false));
        Assert.Equal([notYet, notYet, notYet], Gets(Pointer, ready: false));
        Assert.Equal("No, turned off on the pen page", Gets(Ink, pressureOff: true, ready: false)[0]);
        Assert.Equal("Yes", Gets(Ink, ready: true)[0]);
    }

    [Fact]
    public void AppsGet_SaysWhichWasTurnedOff_AndOnlyThatOne()
    {
        const string off = "No, turned off on the pen page";
        Assert.Equal([off, "Yes", "Yes"], Gets(Pointer, pressureOff: true));
        Assert.Equal(["Yes", off, "Yes"], Gets(Pointer, tiltOff: true));
        Assert.Equal(["Yes", "Yes", off], Gets(Pointer, rotationOff: true));
        // Not sent at all, so "turned off" would point at a switch that changes nothing.
        Assert.Equal(["No", "No", "No"], Gets(null, true, true, true));
        Assert.Equal("No (needs Windows Pen Pointer)", Gets(Ink, rotationOff: true)[2]);
    }

    // ── The line under them ────────────────────────────────────────

    [Theory]
    [InlineData(null, false, true, null, "Pen output is off because Pressing is set to Mouse-like (Click).")]
    [InlineData(Ink, true, false, false, "Windows Ink isn't ready on this PC, so your apps may get no pressure or tilt. Set it up on the driver page.")]
    [InlineData(Pointer, false, true, false, "Windows Pen Pointer isn't ready on this PC, so your apps may get no pressure or tilt. Set it up on the driver page.")]
    [InlineData(Ink, true, false, true, "This version of Windows can't run Windows Pen Pointer.")]
    [InlineData(Ink, true, true, true, "Windows Pen Pointer is off because it works with Normal movement only.")]
    [InlineData(Ink, false, true, true, "")]    // the rows say it
    [InlineData(Pointer, false, true, true, "")]
    [InlineData(Ink, false, null, null, "")]    // still being checked
    public void TheStatus_SaysWhatIsBroken_ThenWhatIsDimmed(
        PenOutputBackend? method, bool relative, bool? supported, bool? ready, string expected) =>
        Assert.Equal(expected, TabletDetailViewModel.OutputStatusFor(method, relative, supported, ready));

    /// <summary>Windows 10: Windows Pen Pointer works without high-resolution positions. The tablet on it is told
    /// so under the dropdowns, and the choice itself says so before it is picked. A PC that isn't ready is the
    /// more urgent thing to say.</summary>
    [Fact]
    public void LowResolutionPenPointer_IsSaidUnderTheDropdowns_AndOnTheChoice()
    {
        var note = TabletDetailViewModel.OutputStatusFor(Pointer, false, true, true, lowResolution: true);
        Assert.StartsWith(PenOutputStatus.LowResolutionNote(), note);
        Assert.Contains("high-resolution pen positions", note);
        Assert.Contains("Windows 11", note);

        Assert.Equal("", TabletDetailViewModel.OutputStatusFor(Ink, false, true, true, lowResolution: true));   // not on it
        Assert.Contains("isn't ready", TabletDetailViewModel.OutputStatusFor(Pointer, false, true, false, lowResolution: true));

        Assert.Contains("High-resolution positions: No (needs Windows 11)", TabletDetailViewModel.PenPointerNotes(true));
        Assert.Equal(["Requires VMulti: No", "Movement: Normal only", "Rotation: Yes"], TabletDetailViewModel.PenPointerNotes(false));
    }

    // ── What it rests on ───────────────────────────────────────────

    private static readonly VMultiStatus WorkingDriver =
        new(VMultiCheck.Read, true, true, true, "Installed & active", "Installed", "Visible, control channel open");

    private static string[] Setup(PenOutputStatus? status, PenOutputStatus? other = null) =>
        TabletDetailViewModel.OutputSetup(status, other).Select(f => $"{(f.IsProblem ? "! " : "")}{f.Label}: {f.Value}").ToArray();

    [Fact]
    public void TheSetup_NamesThePluginAndTheDriver_EachWithItsState()
    {
        var pc = new HealthSnapshot { WinInkInstalled = true, VMultiInstalled = true, PenPointerInstalled = true, PenPointerSupported = true };
        Assert.Equal(["Windows Ink plugin: Installed, in use", "VMulti driver: Installed"],
            Setup(PenOutputStatus.WindowsInk(pc, WorkingDriver)));
        Assert.Equal(["Pen Pointer plugin: Installed, in use"], Setup(PenOutputStatus.PenPointer(pc)));     // needs no driver
        Assert.Empty(Setup(null));
    }

    /// <summary>On no method (Pressing set to Mouse-like) the rows stay: both plugins and the driver, none in use and
    /// none a problem, since the tablet needs none of them. The section used to vanish.</summary>
    [Fact]
    public void OnNoMethod_TheSetupStillListsEverything_NoneInUse()
    {
        string[] Unused(HealthSnapshot? pc, VMultiStatus? vmulti = null) => TabletDetailViewModel
            .OutputSetupUnused(PenOutputStatus.WindowsInk(pc, vmulti), PenOutputStatus.PenPointer(pc))
            .Select(f => $"{(f.IsProblem ? "! " : "")}{f.Label}: {f.Value}").ToArray();

        var pc = new HealthSnapshot { WinInkInstalled = true, VMultiInstalled = true, PenPointerInstalled = true, PenPointerSupported = true };
        Assert.Equal(["Windows Ink plugin: Installed, not in use", "Pen Pointer plugin: Installed, not in use",
            "VMulti driver: Installed, not in use"], Unused(pc, WorkingDriver));
        Assert.Equal(["Windows Ink plugin: Not installed", "Pen Pointer plugin: This Windows can't run it", "VMulti driver: Not installed"],
            Unused(new HealthSnapshot { WinInkInstalled = false, VMultiInstalled = false, PenPointerSupported = false }));
        Assert.Equal(["Windows Ink plugin: Checking...", "Pen Pointer plugin: Checking...", "VMulti driver: Checking..."], Unused(null));
        Assert.Empty(TabletDetailViewModel.OutputSetupUnused(null, null));     // no PC status, as in a dialog
    }

    [Fact]
    public void TheSetup_MarksWhatIsWrong()
    {
        Assert.Equal(["! Windows Ink plugin: Not installed", "! VMulti driver: Not installed"],
            Setup(PenOutputStatus.WindowsInk(new HealthSnapshot { WinInkInstalled = false, VMultiInstalled = false })));
        Assert.Equal("! Windows Ink plugin: Wrong version, reinstall it",
            Setup(PenOutputStatus.WindowsInk(new HealthSnapshot { WinInkInstalled = true, WinInkVersionMismatch = true }))[0]);
        Assert.Equal(["Pen Pointer plugin: Installed, in use", "! Virtual pen: Couldn't start"],
            Setup(PenOutputStatus.PenPointer(new HealthSnapshot { PenPointerInstalled = true, PenPointerSupported = true, PenPointerFailed = true })));
        Assert.Equal(["Windows Ink plugin: Checking...", "VMulti driver: Checking..."], Setup(PenOutputStatus.WindowsInk(null)));
    }

    /// <summary>On Windows Ink, the Pen Pointer plugin is shown too, since rotation needs it, right after the Windows Ink plugin. The tablet doesn't use
    /// it, so it is never "in use", and never marked as a problem.</summary>
    [Theory]
    [InlineData(true, true, false, "Pen Pointer plugin: Installed, not in use")]
    [InlineData(false, true, false, "Pen Pointer plugin: Not installed")]
    [InlineData(true, true, true, "Pen Pointer plugin: Wrong version, reinstall it")]
    [InlineData(false, false, false, "Pen Pointer plugin: This Windows can't run it")]
    public void OnWindowsInk_ThePenPointerPluginIsShown_WithoutAWarning(
        bool installed, bool supported, bool mismatch, string expected)
    {
        var pc = new HealthSnapshot
        {
            WinInkInstalled = true,
            VMultiInstalled = true,
            PenPointerInstalled = installed,
            PenPointerSupported = supported,
            PenPointerVersionMismatch = mismatch,
        };
        Assert.Equal(["Windows Ink plugin: Installed, in use", expected, "VMulti driver: Installed"],
            Setup(PenOutputStatus.WindowsInk(pc, WorkingDriver), PenOutputStatus.PenPointer(pc)));
    }

    [Fact]
    public void OnWindowsInk_StillCheckingPenPointer_SaysSo() =>
        Assert.Equal("Pen Pointer plugin: Checking...",
            Setup(PenOutputStatus.WindowsInk(null), PenOutputStatus.PenPointer(null))[1]);
}
