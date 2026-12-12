using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>Phase 4 of docs/design/windows-pen-pointer.md: what the Plugins page, the tablet page and the pen
/// buttons say and do under each pen-output method.</summary>
[Collection("AppSettingsFile")]
public class PenOutputUiTests : IDisposable
{
    public PenOutputUiTests() => PenOutputSettings.Preference = PenOutputPreference.Automatic;
    public void Dispose() => PenOutputSettings.Preference = PenOutputPreference.Automatic;

    // ── The "pen input method" row ────────────────────────────────

    [Fact]
    public void Automatic_OnASupportedPc_UsesPenPointer_AndSaysWhy()
    {
        var d = PenOutputMethodDescription.Describe(PenOutputPreference.Automatic, true, "24H2 (build 26100.4061)");

        Assert.Equal("Windows Pen Pointer", d.Method);
        Assert.Contains("24H2 (build 26100.4061)", d.Reason);
        Assert.Contains("no extra driver", d.Reason);
        Assert.Null(d.Warning);
    }

    [Fact]
    public void Automatic_OnAnOlderPc_UsesVMulti_AndSaysWhy()
    {
        var d = PenOutputMethodDescription.Describe(PenOutputPreference.Automatic, false, "22H2 (build 22621.1)");

        Assert.Equal("VMulti + Windows Ink", d.Method);
        Assert.Contains("needs the VMulti driver", d.Reason);
        Assert.Null(d.Warning);
    }

    [Fact]
    public void Automatic_WhenTheCheckFailed_UsesVMulti_AndSaysSo()
    {
        var d = PenOutputMethodDescription.Describe(PenOutputPreference.Automatic, null, "");

        Assert.Equal("VMulti + Windows Ink", d.Method);
        Assert.Contains("Couldn't check", d.Reason);
    }

    [Fact]
    public void ForcingPenPointer_OnAPcThatCantRunIt_Warns()
    {
        var d = PenOutputMethodDescription.Describe(PenOutputPreference.PenPointer, false, "22H2");

        Assert.Equal("Windows Pen Pointer", d.Method);
        Assert.Contains("You chose", d.Reason);
        Assert.Contains("can't run Windows Pen Pointer", d.Warning);
    }

    [Theory]
    [InlineData(PenOutputPreference.PenPointer, true)]
    [InlineData(PenOutputPreference.PenPointer, null)]
    [InlineData(PenOutputPreference.VMultiWindowsInk, true)]
    [InlineData(PenOutputPreference.VMultiWindowsInk, false)]
    public void AForcedChoiceThatCanWork_DoesNotWarn(PenOutputPreference preference, bool? supported) =>
        Assert.Null(PenOutputMethodDescription.Describe(preference, supported, "").Warning);

    [Fact]
    public void TheSection_OpensTheMethodsPlugin_AndFollowsThePicker()
    {
        object penPointer = new(), winInk = new();
        using var vm = new PenOutputMethodViewModel(penPointer, winInk, () => true, () => "24H2");

        Assert.Same(penPointer, vm.ActivePlugin);
        Assert.Same(winInk, vm.OtherPlugin);
        Assert.Equal("Windows Ink plugin (not in use)", vm.OtherPluginHeader);
        Assert.Equal(PenOutputPreference.Automatic, vm.SelectedOption.Preference);

        vm.SelectedOption = vm.Options.Single(o => o.Preference == PenOutputPreference.VMultiWindowsInk);

        Assert.Equal(PenOutputPreference.VMultiWindowsInk, PenOutputSettings.Preference);   // stored
        Assert.Same(winInk, vm.ActivePlugin);
        Assert.Same(penPointer, vm.OtherPlugin);
        Assert.Equal("VMulti + Windows Ink", vm.MethodName);
        Assert.Equal("Windows Pen Pointer plugin (not in use)", vm.OtherPluginHeader);
    }

    [Fact]
    public void TheSection_FollowsAChangeMadeElsewhere()
    {
        object penPointer = new(), winInk = new();
        using var vm = new PenOutputMethodViewModel(penPointer, winInk, () => true, () => "");

        PenOutputSettings.Preference = PenOutputPreference.VMultiWindowsInk;   // e.g. the "Use VMulti" health action

        Assert.Equal(PenOutputPreference.VMultiWindowsInk, vm.SelectedOption.Preference);
        Assert.Same(winInk, vm.ActivePlugin);
    }

    // ── Tablet page modes ─────────────────────────────────────────

    [Theory]
    [InlineData(true, false, PenOutputBackend.PenPointer, PenOutput.PenPointerModePath)]
    [InlineData(false, false, PenOutputBackend.PenPointer, "OpenTabletDriver.Desktop.Output.RelativeMode")]   // no relative pen mode
    [InlineData(true, false, PenOutputBackend.VMultiWindowsInk, PenOutput.WinInkAbsoluteModePath)]
    [InlineData(false, false, PenOutputBackend.VMultiWindowsInk, PenOutput.WinInkRelativeModePath)]
    [InlineData(true, true, PenOutputBackend.PenPointer, "OpenTabletDriver.Desktop.Output.AbsoluteMode")]     // presses like a mouse
    [InlineData(false, true, PenOutputBackend.VMultiWindowsInk, "OpenTabletDriver.Desktop.Output.RelativeMode")]
    public void ModePath_OnWindows_FollowsTheMethod(bool absolute, bool disable, PenOutputBackend backend, string expected) =>
        Assert.Equal(expected, TabletDetailViewModel.ModePath(absolute, disable, backend, isWindows: true));

    [Theory]
    [InlineData(PenOutputBackend.PenPointer)]
    [InlineData(PenOutputBackend.VMultiWindowsInk)]
    public void ModePath_OffWindows_IsAlwaysNative(PenOutputBackend backend)
    {
        Assert.Equal("OpenTabletDriver.Desktop.Output.AbsoluteMode", TabletDetailViewModel.ModePath(true, false, backend, false));
        Assert.Equal("OpenTabletDriver.Desktop.Output.RelativeMode", TabletDetailViewModel.ModePath(false, false, backend, false));
    }

    // ── About › output: the tablet's own method (docs/design/per-tablet-pen-output.md) ──

    [Fact]
    public void ATabletWithNoMethod_GetsWindowsInk() =>
        Assert.Equal(PenOutputBackend.VMultiWindowsInk, PenOutput.DefaultBackend);

    [Theory]
    [InlineData(PenOutputBackend.VMultiWindowsInk, false, true, true)]
    [InlineData(PenOutputBackend.VMultiWindowsInk, true, false, true)]    // Windows Ink has a relative mode
    [InlineData(PenOutputBackend.PenPointer, false, true, true)]
    [InlineData(PenOutputBackend.PenPointer, false, null, true)]          // unknown: the user's call
    [InlineData(PenOutputBackend.PenPointer, false, false, false)]        // this Windows can't run it
    [InlineData(PenOutputBackend.PenPointer, true, true, false)]          // no relative mode
    public void SwitchingMethod_IsRefusedOnlyWherePenPointerCantWork(
        PenOutputBackend target, bool relative, bool? supported, bool allowed) =>
        Assert.Equal(allowed, TabletDetailViewModel.CanSwitchPenMethod(target, relative, supported));

    [Fact]
    public void TheNote_ExplainsNoPenMode_ThenWhyPenPointerIsUnavailable_ElseSaysNothing()
    {
        Assert.Contains("no pen mode", TabletDetailViewModel.PenMethodNoteFor(null, false, true));
        Assert.Contains("can't run Windows Pen Pointer",
            TabletDetailViewModel.PenMethodNoteFor(PenOutputBackend.VMultiWindowsInk, true, false));
        Assert.Contains("no relative mode",
            TabletDetailViewModel.PenMethodNoteFor(PenOutputBackend.VMultiWindowsInk, true, true));
        Assert.Equal("", TabletDetailViewModel.PenMethodNoteFor(PenOutputBackend.VMultiWindowsInk, false, true));
        Assert.Equal("", TabletDetailViewModel.PenMethodNoteFor(PenOutputBackend.PenPointer, false, null));
    }

    // ── Pen buttons under Windows Pen Pointer ─────────────────────

    [Fact]
    public void MouseAndScroll_UnderPenPointer_AreHazards_WithTheirOwnWording()
    {
        var click = BindingSafety.Assess(AuxKeyBinding.MakeMouseBinding("Left"), PenOutputBackend.PenPointer);
        var scroll = BindingSafety.Assess(AuxKeyBinding.MakeScrollBinding("Up"), PenOutputBackend.PenPointer);

        Assert.Equal(BindingHazard.MouseClickUnderPenPointer, click);
        Assert.Equal(BindingHazard.ScrollUnderPenPointer, scroll);
        Assert.Contains("Windows Pen Pointer", BindingSafety.Message(click));
        Assert.Contains("Windows Pen Pointer", BindingSafety.Message(scroll));
    }

    [Fact]
    public void TheWindowsInkPluginsOwnBinding_UnderPenPointer_IsAHazard()
    {
        var store = PenSwitchBinding.MakeLegacyBinding(PenSwitchKind.PenButton);

        Assert.Equal(BindingHazard.WindowsInkBindingWithoutWindowsInk, BindingSafety.Assess(store, PenOutputBackend.PenPointer));
        Assert.Equal(BindingHazard.None, BindingSafety.Assess(store, PenOutputBackend.VMultiWindowsInk));
    }

    [Fact]
    public void AKeyboardShortcut_IsFineUnderEveryMethod()
    {
        var key = AuxKeyBinding.MakeKeyBinding("E")!;

        Assert.Equal(BindingHazard.None, BindingSafety.Assess(key, PenOutputBackend.PenPointer));
        Assert.Equal(BindingHazard.None, BindingSafety.Assess(key, PenOutputBackend.VMultiWindowsInk));
        Assert.Equal(BindingHazard.None, BindingSafety.Assess(key, (PenOutputBackend?)null));
    }

    private static Task Ignore(int index, PluginSettingStore? store) => Task.CompletedTask;

    [Fact]
    public void ARightClickButton_UnderPenPointer_IsWarned_AndOffersTheBarrelSwitch()
    {
        var row = new PenButtonRowViewModel(1, AuxKeyBinding.MakeMouseBinding("Right"), outputIsWindowsInk: false,
            canEdit: true, Ignore, null, outputIsPenPointer: true);

        Assert.Contains("Windows Pen Pointer", row.Warning);
        Assert.True(row.CanSwitchToBarrel);
    }

    [Fact]
    public void TheDefaultAction_UnderPenPointer_IsTheBarrelSwitch()
    {
        var row = new PenButtonRowViewModel(1, PenButtonBinding.MakeDefault(1), outputIsWindowsInk: false,
            canEdit: true, Ignore, null, outputIsPenPointer: true);

        Assert.Equal("Barrel Switch", row.Summary);
        Assert.Null(row.Warning);
    }

    [Fact]
    public void TwoDefaultButtons_UnderPenPointer_AreNotedAsTheSame_NamingTheMode()
    {
        var rows = new List<PenButtonRowViewModel>
        {
            new(1, PenButtonBinding.MakeDefault(1), false, true, Ignore, null, outputIsPenPointer: true),
            new(2, PenButtonBinding.MakeDefault(2), false, true, Ignore, null, outputIsPenPointer: true),
        };

        TabletDetailViewModel.NoteSharedBarrel(rows, outputIsWindowsInk: true, modeName: "Windows Pen Pointer");

        Assert.Contains("in Windows Pen Pointer mode", rows[0].SharedBarrelHint);
    }

    [Fact]
    public void AnExpressKeyMouseClick_UnderPenPointer_IsWarned()
    {
        var button = new ButtonBinding(1, new AuxBinding(AuxKind.Mouse, AuxCombo.Unbound, "Left", AuxKeyBinding.None),
            isOtherBinding: false, otherLabel: "", canEdit: true, applyBinding: (_, _) => Task.CompletedTask,
            outputIsPenPointer: true);

        Assert.Contains("Windows Pen Pointer", button.Warning);
    }
}
