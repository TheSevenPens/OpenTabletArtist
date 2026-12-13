using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The pressure tab's writes and its live read-out (#751). Written against the tablet editor before the dynamics
/// editor came out of it, and kept as the guard on it. <see cref="TabletEditorSuppressionTests"/> already holds the
/// load and adopt paths; these add:
/// - what a burst of edits writes, and when it counts as pending;
/// - Save writing a held edit and Reset dropping it;
/// - a stored value past a slider's ceiling being clamped on load, without being written back;
/// - the live processed pressure running through the dynamics as they are now, edits included.
/// </summary>
public class DynamicsEditorOrderingTests
{
    private static readonly TimeSpan PastDebounce = TimeSpan.FromMilliseconds(900);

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

    private static Settings SettingsFor(string tablet) =>
        new() { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = tablet } } };

    private static (TabletDetailViewModel Vm, List<Settings> Applies) Editor(Settings settings)
    {
        var applies = new List<Settings>();
        var vm = new TabletDetailViewModel(settings.Profiles[0], settings,
            applyAction: s => { applies.Add(s); return Task.FromResult(SettingsApplyOutcome.Live); });
        return (vm, applies);
    }

    private static PenSample Down(double pressure) => new(0.5, 0.5, 0, 0, pressure, 0, 0, 0, IsDown: true);
    private static PenSample Up() => new(0.5, 0.5, 0, 0, 0, 0, 0, 0, IsDown: false);

    [AvaloniaFact]
    public async Task DynamicsEdits_ArePending_ThenWrittenOnceAsShown()
    {
        var (vm, applies) = Editor(SettingsFor("T"));
        await Settle(PastDebounce);
        applies.Clear();

        vm.Dynamics.Softness = 0.4;
        vm.Dynamics.Deadzone = 0.1;
        vm.Dynamics.PressureSmoothing = 0.3;
        vm.Dynamics.PositionSmoothing = 0.2;
        Assert.True(vm.HasPendingEdits);
        Assert.Empty(applies);

        await Settle(PastDebounce);

        var written = PressureCurveProfile.Read(Assert.Single(applies), "T")!.Value.Dynamics;
        Assert.Equal(0.4, written.Curve.Softness, 6);
        Assert.Equal(0.1, written.Curve.InputMinimum, 6);
        Assert.Equal(0.3, written.PressureSmoothing, 6);
        Assert.Equal(0.2, written.PositionSmoothing, 6);
        Assert.False(vm.HasPendingEdits);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Save_WritesAHeldDynamicsEdit_AndReset_DropsIt()
    {
        var (saved, savedApplies) = Editor(SettingsFor("T"));
        await Settle(PastDebounce);
        savedApplies.Clear();
        saved.Dynamics.PressureSmoothing = 0.25;
        await saved.FlushPendingEditsAsync();
        Assert.Equal(0.25, PressureCurveProfile.Read(Assert.Single(savedApplies), "T")!.Value.Dynamics.PressureSmoothing, 6);
        saved.Dispose();

        var (reset, resetApplies) = Editor(SettingsFor("T"));
        await Settle(PastDebounce);
        resetApplies.Clear();
        reset.Dynamics.PressureSmoothing = 0.25;
        reset.ResetPendingEdits();
        await Settle(PastDebounce);
        Assert.Empty(resetApplies);
        Assert.Equal(0, reset.Dynamics.PressureSmoothing);
        Assert.False(reset.HasPendingEdits);
        reset.Dispose();
    }

    /// <summary>A profile saved with heavier smoothing (or by another tool) reads back at the sliders' ceilings
    /// (#487, #496), and opening it does not write the clamped value back.</summary>
    [AvaloniaFact]
    public async Task StoredSmoothingPastTheSliders_IsClampedOnLoad_AndNotWrittenBack()
    {
        var settings = SettingsFor("T");
        PressureCurveProfile.Write(settings, "T",
            new PenDynamicsSettings(PressureCurveSettings.Default, 0.9, 0.9, SmoothAfterCurve: true), enable: true);

        var (vm, applies) = Editor(settings);
        await Settle(PastDebounce);

        Assert.Equal(PenSmoothing.MaxPressureSmoothingAmount, vm.Dynamics.PressureSmoothing);
        Assert.Equal(PenSmoothing.MaxPositionSmoothingAmount, vm.Dynamics.PositionSmoothing);
        Assert.Empty(applies);
        vm.Dispose();
    }

    /// <summary>The processed dot runs each pen sample through the dynamics on the tab now, an unsaved edit
    /// included; it shows only when the dynamics change pressure, and clears when the pen lifts or the stream
    /// stops.</summary>
    [AvaloniaFact]
    public async Task TheLiveProcessedPressure_FollowsTheDynamicsOnTheTab()
    {
        var (vm, _) = Editor(SettingsFor("T"));
        await Settle(PastDebounce);
        double? previewed = null;
        vm.PreviewSample += (_, processed) => previewed = processed;

        Assert.False(vm.Dynamics.ShowLiveProcessed); // linear, no smoothing: nothing to show
        vm.OnPenSample(Down(0.3));
        Assert.Equal(0.3, vm.Dynamics.LiveProcessed!.Value, 6);

        vm.Dynamics.Deadzone = 0.5;                  // unsaved: still held by the debounce
        Assert.True(vm.Dynamics.ShowLiveProcessed);
        vm.OnPenSample(Down(0.3));
        Assert.Equal(0, vm.Dynamics.LiveProcessed!.Value, 6);
        Assert.Equal(0, previewed!.Value, 6);
        Assert.Equal("0.0000", vm.Dynamics.LiveProcessedText);

        vm.OnPenSample(Up());
        Assert.Null(vm.Dynamics.LiveProcessed);
        Assert.Equal("—", vm.Dynamics.LiveProcessedText);

        vm.OnPenSample(Down(0.8));
        Assert.NotNull(vm.Dynamics.LiveProcessed);
        vm.StopLiveInput();
        Assert.Null(vm.Dynamics.LiveProcessed);
        vm.Dispose();
    }
}
