using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The Wheels tab's writes, in the order they happen (#751). Written before the wheel editor came out of
/// <see cref="TabletDetailViewModel"/> and kept as the guard on it:
/// - a binding edit changes the profile before its apply completes (ApplySettingsChange's ordering);
/// - a slider drag is one pending edit, then one write, with the physical and OTD directions swapped;
/// - Save writes a held threshold and Reset drops it;
/// - suspending stashes and clears the bindings, and resuming restores them;
/// - opening the editor while suspended shows the stash, read-only, and writes nothing, which needs the
///   enable state loaded before the rows are built.
/// Each test uses its own tablet name: the enable state and the stash live in the (sandboxed) app settings.
/// </summary>
public class WheelEditorOrderingTests
{
    private static readonly TimeSpan PastDebounce = TimeSpan.FromMilliseconds(800);

    private static async Task Settle(TimeSpan window)
    {
        var until = DateTime.UtcNow + window;
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static readonly AuxBinding CtrlZ =
        new(AuxKind.Keyboard, new AuxCombo(true, false, false, "Z"), AuxKeyBinding.None, AuxKeyBinding.None);
    private static readonly AuxBinding CtrlY =
        new(AuxKind.Keyboard, new AuxCombo(true, false, false, "Y"), AuxKeyBinding.None, AuxKeyBinding.None);

    /// <summary>One wheel: OTD's clockwise rotation bound to Ctrl+Y (physical counter-clockwise), one button bound
    /// to Ctrl+Z, and a second button unbound.</summary>
    private static Settings SettingsWithAWheel(string tablet)
    {
        var wheel = new WheelBindingSettings
        {
            ClockwiseRotation = AuxKeyBinding.MakeBinding(CtrlY),
            ClockwiseActivationThreshold = 15,
            CounterClockwiseActivationThreshold = 15,
        };
        wheel.WheelButtons.Add(AuxKeyBinding.MakeBinding(CtrlZ)!);
        wheel.WheelButtons.Add(null!);
        var profile = new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = tablet };
        profile.BindingSettings.WheelBindings.Add(wheel);
        return new Settings { Profiles = new ProfileCollection { profile } };
    }

    private sealed class Applies
    {
        public readonly List<Settings> Seen = new();
        public TaskCompletionSource<SettingsApplyOutcome>? Hold;
        public Task<SettingsApplyOutcome> Apply(Settings s)
        {
            Seen.Add(s);
            return Hold?.Task ?? Task.FromResult(SettingsApplyOutcome.Live);
        }
    }

    private static (TabletDetailViewModel Vm, Applies Applies, Profile Profile) Editor(Settings settings,
        Func<AuxBinding, string, BindingEditorOptions, Task<AuxBinding?>>? editBinding = null)
    {
        var applies = new Applies();
        var vm = new TabletDetailViewModel(settings.Profiles[0], settings, applyAction: applies.Apply,
            editBinding: editBinding);
        return (vm, applies, settings.Profiles[0]);
    }

    private static string Tablet(string test) => $"Wheel ordering {test} {Guid.NewGuid():N}";

    [AvaloniaFact]
    public async Task ARotationEdit_ChangesTheProfileBeforeItsApplyCompletes_AndAppliesOnce()
    {
        var (vm, applies, profile) = Editor(SettingsWithAWheel(Tablet("rotation")),
            editBinding: (_, _, _) => Task.FromResult<AuxBinding?>(CtrlZ));
        await Settle(PastDebounce);
        applies.Hold = new TaskCompletionSource<SettingsApplyOutcome>();

        var edit = vm.WheelBindings.Wheels[0].Clockwise.EditCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        // Physical clockwise is OTD's counter-clockwise rotation (see WheelBindingsEditor.Refresh).
        Assert.Equal(CtrlZ, AuxKeyBinding.ReadBinding(profile.BindingSettings.WheelBindings[0].CounterClockwiseRotation));
        Assert.Single(applies.Seen);
        Assert.False(edit.IsCompleted);

        applies.Hold.SetResult(SettingsApplyOutcome.Live);
        await edit;
        await Settle(PastDebounce);
        Assert.Single(applies.Seen);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task ClearingAWheelButton_UnbindsThatButtonOnly()
    {
        var (vm, applies, profile) = Editor(SettingsWithAWheel(Tablet("button")));
        await Settle(PastDebounce);

        await vm.WheelBindings.Wheels[0].Buttons[0].ClearCommand.ExecuteAsync(null);

        Assert.Null(profile.BindingSettings.WheelBindings[0].WheelButtons[0]);
        Assert.Equal(CtrlY, AuxKeyBinding.ReadBinding(profile.BindingSettings.WheelBindings[0].ClockwiseRotation));
        Assert.Single(applies.Seen);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task ASliderDrag_IsOnePendingEdit_ThenOneWrite_WithTheDirectionsSwapped()
    {
        var (vm, applies, profile) = Editor(SettingsWithAWheel(Tablet("threshold")));
        await Settle(PastDebounce);

        foreach (var deg in new[] { 20.0, 30.0, 45.0 }) vm.WheelBindings.Wheels[0].ClockwiseThreshold = deg;
        vm.WheelBindings.Wheels[0].CounterClockwiseThreshold = 60;
        Assert.True(vm.HasPendingEdits);
        Assert.Empty(applies.Seen);

        await Settle(PastDebounce);

        Assert.Single(applies.Seen);
        var wheel = profile.BindingSettings.WheelBindings[0];
        Assert.Equal(45f, wheel.CounterClockwiseActivationThreshold); // physical clockwise
        Assert.Equal(60f, wheel.ClockwiseActivationThreshold);
        Assert.False(vm.HasPendingEdits);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Save_WritesAHeldThreshold_AndReset_DropsIt()
    {
        var (saved, savedApplies, savedProfile) = Editor(SettingsWithAWheel(Tablet("save")));
        await Settle(PastDebounce);
        saved.WheelBindings.Wheels[0].ClockwiseThreshold = 40;
        await saved.FlushPendingEditsAsync();
        Assert.Single(savedApplies.Seen);
        Assert.Equal(40f, savedProfile.BindingSettings.WheelBindings[0].CounterClockwiseActivationThreshold);
        saved.Dispose();

        var (reset, resetApplies, resetProfile) = Editor(SettingsWithAWheel(Tablet("reset")));
        await Settle(PastDebounce);
        reset.WheelBindings.Wheels[0].ClockwiseThreshold = 40;
        reset.ResetPendingEdits();
        await Settle(PastDebounce);
        Assert.Empty(resetApplies.Seen);
        Assert.Equal(15f, resetProfile.BindingSettings.WheelBindings[0].CounterClockwiseActivationThreshold);
        Assert.False(reset.HasPendingEdits);
        reset.Dispose();
    }

    [AvaloniaFact]
    public async Task Suspending_StashesAndClears_AndResuming_RestoresThem()
    {
        var tablet = Tablet("suspend");
        var (vm, applies, profile) = Editor(SettingsWithAWheel(tablet));
        await Settle(PastDebounce);

        vm.WheelBindings.WheelEnabled = false;
        await Settle(PastDebounce);
        var wheel = profile.BindingSettings.WheelBindings[0];
        Assert.Null(wheel.ClockwiseRotation);
        Assert.Null(wheel.WheelButtons[0]);
        Assert.Equal("false", AppSettings.Get($"WheelEnabled:{tablet}"));
        Assert.False(string.IsNullOrEmpty(AppSettings.Get($"WheelBackup:{tablet}")));
        // The greyed rows still show what will come back.
        Assert.Equal(AuxKeyBinding.Describe(CtrlY), vm.WheelBindings.Wheels[0].CounterClockwise.Summary);
        Assert.False(vm.WheelBindings.Wheels[0].CounterClockwise.CanEdit);

        vm.WheelBindings.WheelEnabled = true;
        await Settle(PastDebounce);
        Assert.Equal(CtrlY, AuxKeyBinding.ReadBinding(wheel.ClockwiseRotation));
        Assert.Equal(CtrlZ, AuxKeyBinding.ReadBinding(wheel.WheelButtons[0]));
        Assert.Equal("", AppSettings.Get($"WheelBackup:{tablet}"));
        Assert.Equal(2, applies.Seen.Count);
        Assert.True(vm.WheelBindings.Wheels[0].CounterClockwise.CanEdit);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task OpeningWhileSuspended_ShowsTheStash_ReadOnly_AndWritesNothing()
    {
        var tablet = Tablet("open-suspended");
        var stashed = SettingsWithAWheel(tablet).Profiles[0].BindingSettings.WheelBindings;
        AppSettings.Set($"WheelEnabled:{tablet}", "false");
        AppSettings.Set($"WheelBackup:{tablet}", Newtonsoft.Json.JsonConvert.SerializeObject(stashed));
        var settings = SettingsWithAWheel(tablet);
        var live = settings.Profiles[0].BindingSettings.WheelBindings[0];
        live.ClockwiseRotation = null;           // what suspending left in the profile
        live.WheelButtons[0] = null!;

        var (vm, applies, _) = Editor(settings);
        await Settle(PastDebounce);

        Assert.False(vm.WheelBindings.WheelEnabled);
        Assert.Equal(AuxKeyBinding.Describe(CtrlY), vm.WheelBindings.Wheels[0].CounterClockwise.Summary);
        Assert.Equal(AuxKeyBinding.Describe(CtrlZ), vm.WheelBindings.Wheels[0].Buttons[0].Summary);
        Assert.False(vm.WheelBindings.Wheels[0].CounterClockwise.CanEdit);
        Assert.False(vm.WheelBindings.Wheels[0].CanEdit);
        Assert.Empty(applies.Seen);
        vm.Dispose();
    }
}
