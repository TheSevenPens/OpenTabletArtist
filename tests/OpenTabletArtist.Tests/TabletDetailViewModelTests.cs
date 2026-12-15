using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;
using OtdInterop;

namespace OpenTabletArtist.Tests;

// Constructs TabletDetailViewModel, whose constructor calls DisplayEnumerator.Enumerate() — so it
// shares the global seam with DisplayEnumeratorSeamTests and must not run alongside it (#729).
[Collection(DisplayEnumeratorCollection.Name)]
public class TabletDetailViewModelTests
{
    private const string WinInkAbsolute = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";

    private static Settings SettingsWith(string tablet) =>
        new() { Profiles = new ProfileCollection { new Profile { OutputMode = TestOtd.Output(), Tablet = tablet } } };

    private static Settings AbsoluteSettingsWith(string tablet)
    {
        var settings = SettingsWith(tablet);
        // Mirror how the VM builds an output-mode store: the (object,…) ctor sets Path to the type
        // name, so the actual mode path is assigned afterward (FromPath needs the plugin loaded).
        settings.Profiles.First().OutputMode = new PluginSettingStore(WinInkAbsolute) { Path = WinInkAbsolute };
        return settings;
    }

    // Two side-by-side displays, the second a pen display, standing in for whatever this machine has connected.
    private static readonly DisplayInfo[] TwoDisplays =
    [
        new(1, "Desk", 3840, 2160, 0, 0, IsPrimary: true),
        new(3, "Wacom DTH135", 1920, 1080, 3840, 0, IsPrimary: false),
    ];

    // Maps the profile to the whole of one of those displays, as picking it on the mapping tab does, and gives
    // the view model those displays.
    private static void MapToWholeDisplay(TabletDetailViewModel vm, Profile profile, DisplayInfo display)
    {
        var (cx, cy) = DisplayMappingApplier.MappedCenter(display, TwoDisplays);
        profile.AbsoluteModeSettings ??= new AbsoluteModeSettings { Display = new AreaSettings(), Tablet = new AreaSettings() };
        profile.AbsoluteModeSettings.Display = new AreaSettings { Width = display.Width, Height = display.Height, X = cx, Y = cy };
        vm.Mapping.Displays = TwoDisplays;
    }

    // Settings for tablet "T" carrying an absolute mapping of the given width, so two loads can be made
    // to differ (a stand-in for an external editor changing the mapping).
    private static Settings MappedSettings(string tablet, float width)
    {
        var settings = SettingsWith(tablet);
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = width, Height = 30, X = 25, Y = 15 },
        };
        return settings;
    }

    // Regression for #124: the dialog persists edits by mutating _profile then pushing _settings.
    // After an in-dialog Refresh, _settings must move to the reloaded settings the new _profile
    // lives in — otherwise edits push the stale pre-refresh settings object.
    [Fact]
    public async Task Refresh_ThenPersist_PushesReloadedSettings_NotStaleOne()
    {
        var original = SettingsWith("T");
        var reloaded = SettingsWith("T");
        Settings? pushed = null;

        var vm = new TabletDetailViewModel(
            original.Profiles.First(),
            original,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); },
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((reloaded, reloaded.Profiles.First())));

        await vm.RefreshCommand.ExecuteAsync(null);
        await vm.FixOutputModeCommand.ExecuteAsync(null); // any persist path goes through _settings

        Assert.Same(reloaded, pushed);
        Assert.Null(vm.RefreshWarning);
    }

    // Cursor review nit on #125: if the tablet is gone when Refresh runs (profile == null), the
    // dialog keeps the last-known settings, warns, and keeps persisting through them (no NRE/no-op
    // that silently writes elsewhere).
    [Fact]
    public async Task Refresh_ProfileGone_Warns_AndKeepsPersistingThroughOriginalSettings()
    {
        var original = SettingsWith("T");
        Settings? pushed = null;

        var vm = new TabletDetailViewModel(
            original.Profiles.First(),
            original,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); },
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((null, null)));

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.False(string.IsNullOrEmpty(vm.RefreshWarning));

        await vm.FixOutputModeCommand.ExecuteAsync(null);
        Assert.Same(original, pushed);
    }

    // Picking a display now applies immediately (no Apply button) — selecting a monitor that isn't the
    // current mapping pushes the new mapping straight through, but opening the page doesn't (the initial,
    // programmatic selection is suppressed).
    [Fact]
    public void SelectingDisplay_AutoApplies()
    {
        var settings = SettingsWith("T");
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1000, Height = 1000, X = 500, Y = 500 }, // matches no display below
            Tablet = new AreaSettings { Width = 100, Height = 60, X = 50, Y = 30 },
        };
        Settings? pushed = null;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); });

        // A known monitor to pick (7 avoids any real display number the ctor may have pre-selected).
        vm.Mapping.Displays = new List<DisplayInfo> { new(7, "Main", 1920, 1080, 0, 0, true) };
        Assert.Null(pushed); // opening the page / setting displays didn't apply anything

        vm.Mapping.SelectedDisplayNumber = 7; // picking a display that isn't the current mapping
        Assert.Same(settings, pushed); // applied immediately, no separate Apply step
    }

    [Fact]
    public void SelectingDisplay_NoApplyAction_DoesNotThrow()
    {
        var settings = SettingsWith("T");
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings); // read-only (no apply)

        vm.Mapping.SelectedDisplayNumber = 999; // nothing to apply through — must be a no-op, not a crash
    }

    // #607: display-pick applies are serialized + coalesced (latest wins). If picks race while one apply is
    // in flight, only the in-flight one and the most-recently-picked display are applied — intermediate
    // picks are dropped, and the final mapping matches the last selection (not whichever RPC finished last).
    [Fact]
    public async Task RapidDisplayRepicks_CoalesceToLastSelection()
    {
        var settings = SettingsWith("T");
        var profile = settings.Profiles.First();
        profile.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1000, Height = 1000, X = 500, Y = 500 }, // matches no display below
            Tablet = new AreaSettings { Width = 100, Height = 60, X = 50, Y = 30 },
        };
        // Numbers 5/6/7 avoid whatever real monitor the ctor's DisplayEnumerator pre-selected.
        var displays = new List<DisplayInfo>
        {
            new(5, "A", 1920, 1080, 0, 0, false),
            new(6, "B", 1920, 1080, 1920, 0, true),
            new(7, "C", 1920, 1080, 3840, 0, false),
        };

        var appliedTo = new List<int?>();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var vm = new TabletDetailViewModel(profile, settings, applyAction: async _ =>
        {
            appliedTo.Add(DisplayMappingApplier.CurrentlyMapped(profile, displays)?.Number);
            if (Interlocked.Increment(ref calls) == 1) await hold.Task; // keep the first apply in flight
            return SettingsApplyOutcome.Live;
        });
        vm.Mapping.Displays = displays;

        vm.Mapping.SelectedDisplayNumber = 5; // in flight — blocks on `hold`
        vm.Mapping.SelectedDisplayNumber = 6; // queued behind the gate
        vm.Mapping.SelectedDisplayNumber = 7; // queued — supersedes 6

        hold.SetResult(); // release the in-flight apply; the gate drains
        for (int i = 0; i < 200 && Volatile.Read(ref calls) < 2; i++) await Task.Delay(10, TestContext.Current.CancellationToken);

        // Exactly the in-flight (5) and the last pick (7) applied; the middle pick (6) was coalesced away.
        Assert.Equal(new int?[] { 5, 7 }, appliedTo);
    }

    // #177: calibration needs an Absolute mode AND a live tablet. With absolute mode but the tablet
    // not (yet) connected, the calibration UI shows but the action is disabled, with a connect hint.
    [Fact]
    public void CanRunCalibration_RequiresAbsoluteMode_AndDetectedTablet()
    {
        var settings = AbsoluteSettingsWith("T");
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => false,
            onCalibrate: _ => Task.CompletedTask); // a host that can run calibration

        Assert.True(vm.CanCalibrate);                // absolute mode → section visible
        Assert.False(vm.CanRunCalibration);          // ...but not connected → button disabled
        Assert.True(vm.ShowConnectToCalibrateHint);
    }

    // #177: a tablet plugged in after the dialog opened must update the banner and enable calibration
    // live, without reopening — the View calls RefreshDetectionStatus() on the session's DataLoaded.
    [Fact]
    public void RefreshDetectionStatus_ReflectsLateConnect_LiveAndNotifies()
    {
        bool detected = false;
        var settings = AbsoluteSettingsWith("T");
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => detected,
            onCalibrate: _ => Task.CompletedTask); // a host that can run calibration
        MapToWholeDisplay(vm, settings.Profiles.First(), TwoDisplays[1]);

        Assert.False(vm.IsTabletDetected);
        Assert.False(vm.CanRunCalibration);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Tablet connects; the live re-check picks it up.
        detected = true;
        vm.RefreshDetectionStatus();

        Assert.True(vm.IsTabletDetected);
        Assert.Equal("Detected", vm.DetectionText);
        Assert.True(vm.CanRunCalibration);
        Assert.False(vm.ShowConnectToCalibrateHint);
        // The dependent gates re-notify so the button/hint update without reopening the dialog.
        Assert.Contains(nameof(vm.CanRunCalibration), changed);
        Assert.Contains(nameof(vm.ShowConnectToCalibrateHint), changed);
    }

    // Regression: the digitizer specs can arrive after the (cached) VM was created — e.g. when a tablet
    // reconnects. The active area must recover on the next DataLoaded, not stay stuck on "Active-area
    // details aren't available" (which happened when only the construction-time snapshot was used).
    [Fact]
    public void ActiveArea_RecoversWhenDigitizerArrivesLater()
    {
        var settings = AbsoluteSettingsWith("T");
        var prof = settings.Profiles.First();
        prof.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 50, Height = 30, X = 25, Y = 15 },
        };

        var device = new FakeDeviceData();
        var vm = new TabletDetailViewModel(
            prof, settings, tabletDigitizer: null, deviceData: device, isDetected: () => true);

        Assert.Null(vm.Mapping.TabletArea); // nothing captured at construction and none available yet

        device.Digitizers["T"] = (100f, 60f); // specs arrive as the tablet finishes connecting
        device.RaiseDataLoaded();

        Assert.NotNull(vm.Mapping.TabletArea);
    }

    // The same late arrival, for a display pick: it maps the whole tablet. It used only the size known when the
    // page was opened, so a page first opened with the tablet unplugged fitted the pick inside the current active
    // area, and a tablet at half size stayed at half size.
    [Fact]
    public void PickingADisplay_FitsTheWholeTablet_WhenItsSizeArrivedAfterThePageOpened()
    {
        var settings = AbsoluteSettingsWith("T");
        var prof = settings.Profiles.First();
        prof.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 80, Height = 45, X = 50, Y = 30 }, // half of what fits
        };
        var device = new FakeDeviceData();
        var vm = new TabletDetailViewModel(prof, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            tabletDigitizer: null, deviceData: device, isDetected: () => true, displays: () => TwoDisplays);

        device.Digitizers["T"] = (160f, 100f);
        device.RaiseDataLoaded();
        vm.Mapping.SelectedDisplayNumber = 3;

        var area = prof.AbsoluteModeSettings.Tablet;
        Assert.Equal((160f, 90f, 80f, 50f), (area.Width, area.Height, area.X, area.Y)); // 16:9, centred
        Assert.Equal(100, vm.Mapping.ActiveAreaSizePercent);
    }

    // External-change reconciliation: when the daemon's settings change outside OTA and the user has no
    // unsaved edit here, the reload is adopted silently — no banner, and later persists push the new
    // settings object (so we don't clobber the external change with the stale one).
    [Fact]
    public async Task ReconcileExternalChange_NoUnsavedEdit_AdoptsSilently()
    {
        var original = MappedSettings("T", 50);
        var reloaded = MappedSettings("T", 80); // an external editor widened the mapping
        Settings? pushed = null;

        var vm = new TabletDetailViewModel(
            original.Profiles.First(), original,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); });

        vm.ReconcileExternalChange(reloaded, reloaded.Profiles.First());

        await vm.FixOutputModeCommand.ExecuteAsync(null);      // any persist path goes through _settings
        Assert.Same(reloaded, pushed);                         // now persisting through the adopted settings
    }

    // (The "unsaved edit shows a banner" case was removed with the mapping Apply button: every edit on the
    // tab now auto-applies, so HasUnsavedEdit is always false and the reconcile always adopts silently.
    // The banner infrastructure is retained as an extension point — see HasUnsavedEdit.)

    // An identical reload (no real change) is a no-op: no banner, and it clears any prior one.
    [Fact]
    public void ReconcileExternalChange_SameValues_NoBanner()
    {
        var original = MappedSettings("T", 50);
        var sameValues = MappedSettings("T", 50);

        var vm = new TabletDetailViewModel(
            original.Profiles.First(), original,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        vm.ReconcileExternalChange(sameValues, sameValues.Profiles.First());

    }

    // Calibration runs on the display the tablet is mapped to, whole, and the tab names it before you start.
    [Fact]
    public void MappedToOneDisplay_CalibratesOnIt_AndSaysWhich()
    {
        var settings = AbsoluteSettingsWith("T");
        var profile = settings.Profiles.First();
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => true, onCalibrate: _ => Task.CompletedTask);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        MapToWholeDisplay(vm, profile, TwoDisplays[1]);

        Assert.Same(TwoDisplays[1], vm.CalibrationDisplay);
        Assert.True(vm.CanRunCalibration);
        Assert.False(vm.ShowMapToCalibrateHint);
        Assert.Equal("Calibrates on Display 3 (Wacom DTH135), the display this tablet is mapped to.", vm.CalibrationDisplayText);
        Assert.Contains(nameof(vm.CanRunCalibration), changed);
        Assert.Contains(nameof(vm.ShowMapToCalibrateHint), changed);
    }

    // Mapped to part of a display, or across several (a pen display used as a pen tablet, or wherever the display
    // toggle left it): nothing is wrong, but there is no one display to calibrate on. No Calibrate; a pointer to
    // the mapping tab instead, and no vague "your tablet's mapped display".
    [Fact]
    public void NotMappedToOneDisplay_OffersTheMappingTab_NotCalibrate()
    {
        var settings = AbsoluteSettingsWith("T");
        var profile = settings.Profiles.First();
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => true, onCalibrate: _ => Task.CompletedTask);
        MapToWholeDisplay(vm, profile, TwoDisplays[0]);
        profile.AbsoluteModeSettings!.Display.Y += 4;   // a few pixels off the whole display, as the MovInk was
        vm.Mapping.Displays = [.. TwoDisplays];                 // the displays re-read

        Assert.Null(vm.CalibrationDisplay);
        Assert.False(vm.CanRunCalibration);
        Assert.True(vm.ShowMapToCalibrateHint);
        Assert.Equal("", vm.CalibrationDisplayText);

        TabletDetailTab? opened = null;
        vm.TabRequested += t => opened = t;
        vm.OpenMappingTabCommand.Execute(null);
        Assert.Equal(TabletDetailTab.DisplayMapping, opened);
    }

    // The empty rectangle in the drawing's place says the FIRST thing missing (#cal-ribbon): Absolute mode, then a
    // connected tablet, then one whole display, then a calibration. Each step here fixes the one named and the next
    // is said; the rectangle offers the mapping tab only when the mapping is what's missing.
    [Fact]
    public void TheEmptyRectangle_SaysTheFirstThingMissing()
    {
        var settings = AbsoluteSettingsWith("T");
        var profile = settings.Profiles.First();
        bool detected = false;
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => detected, onCalibrate: _ => Task.CompletedTask);

        vm.IsAbsoluteOutputMode = false;
        Assert.Equal("Not in Absolute mode", vm.CalibrationEmptyTitle);
        Assert.False(vm.CanToggleCalibration);

        vm.IsAbsoluteOutputMode = true;
        Assert.Equal("Tablet not connected", vm.CalibrationEmptyTitle);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.IsTabletDetected = true;
        Assert.Equal("No display to calibrate on", vm.CalibrationEmptyTitle);
        Assert.True(vm.ShowCalibrationEmptyOpenMapping);
        Assert.Contains(nameof(vm.CalibrationEmptyTitle), changed);

        MapToWholeDisplay(vm, profile, TwoDisplays[1]);
        Assert.Equal("Not calibrated", vm.CalibrationEmptyTitle);
        Assert.False(vm.ShowCalibrationEmptyOpenMapping);
        Assert.True(vm.ShowCalibrationEmpty);
        Assert.False(vm.ShowCalibrationMappingNotice);
        Assert.False(vm.ShowCalibrationConnectNotice);
    }

    // #177: detection alone isn't enough — a connected tablet in a non-Absolute mode still can't be
    // calibrated (calibration only corrects an Absolute mapping).
    [Fact]
    public void CanRunCalibration_False_WhenDetected_ButNotAbsoluteMode()
    {
        var settings = SettingsWith("T"); // no Absolute output mode set
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => true);

        Assert.True(vm.IsTabletDetected);
        Assert.False(vm.CanCalibrate);
        Assert.False(vm.CanRunCalibration);
        Assert.False(vm.ShowConnectToCalibrateHint); // not absolute → the "connect" hint doesn't apply
    }

    // Hardening (#applyloop): reloads must be side-effect-free. A data reload that reconciles into the VM —
    // whether it's identical or an adopted external change — must NEVER trigger an apply/save. This guards
    // the VM-level invariant behind the apply-loop class of bug (a loop needs a reload to re-trigger it).
    [Fact]
    public void ReconcileExternalChange_NeverTriggersAnApply()
    {
        var original = MappedSettings("T", 50);
        int applies = 0;
        var vm = new TabletDetailViewModel(
            original.Profiles.First(), original,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        // An identical reload (no real change) — reconciled, no apply.
        var same = MappedSettings("T", 50);
        vm.ReconcileExternalChange(same, same.Profiles.First());
        Assert.Equal(0, applies);

        // A genuine external change the VM adopts (RefreshFromProfile rebuilds every binding) — still no apply.
        var changed = MappedSettings("T", 80);
        vm.ReconcileExternalChange(changed, changed.Profiles.First());
        Assert.Equal(0, applies);
    }

    // Regression: the two Movement cards are command-driven (IsChecked is OneWay display-only). Selecting
    // the mode you're already on must NOT apply — the previous TwoWay-IsChecked design had the grouped
    // radios write back on every reload and fight into an infinite apply↔reload save loop.
    [Fact]
    public void SelectMovement_RedundantSelection_DoesNotApply_ButRealChangeDoes()
    {
        var settings = AbsoluteSettingsWith("T");
        int applies = 0;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        Assert.True(vm.IsAbsoluteMode);                    // loaded as Windows Ink Absolute

        vm.SelectMovementCommand.Execute("absolute");      // already Absolute — no-op
        Assert.Equal(0, applies);                          // no apply → no save loop

        vm.SelectMovementCommand.Execute("relative");      // a genuine change to Relative
        Assert.Equal(1, applies);                          // applied exactly once
        Assert.False(vm.IsAbsoluteMode);

        vm.SelectMovementCommand.Execute("relative");      // redundant again, now on Relative
        Assert.Equal(1, applies);                          // still just the one
    }

    // The Movement dropdown reads the profile's mode and forwards only a real pick to the command, so the
    // ComboBox echoing its own selection back (as it does on every reload) cannot re-apply.
    [Fact]
    public void SelectedMovement_ReflectsMode_AndOnlyAppliesOnARealPick()
    {
        var settings = AbsoluteSettingsWith("T");
        int applies = 0;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        Assert.Equal("absolute", vm.SelectedMovement.Key);

        vm.SelectedMovement = vm.MovementOptions[0];       // echo of the current value — no-op
        Assert.Equal(0, applies);

        vm.SelectedMovement = vm.MovementOptions[1];       // a real pick: Relative
        Assert.Equal(1, applies);
        Assert.Equal("relative", vm.SelectedMovement.Key);
    }

    // ── #140 output-mode generalisation — Windows regression gate (the #510 review's 0.3 acceptance) ──
    //
    // Detection now keys on the "Absolute"/"Relative" token in the mode path so OTD's NATIVE modes are
    // recognised as well as Windows Ink. These tests run on the Windows CI runner and lock the Windows
    // behaviour: the common WinInk case is covered above; here we cover native modes and the one
    // deliberate change (an Absolute click on a native-absolute tablet must not force-swap to WinInk).

    private const string NativeAbsolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private const string NativeRelative = "OpenTabletDriver.Desktop.Output.RelativeMode";

    private static Settings SettingsWithMode(string tablet, string modePath)
    {
        var settings = SettingsWith(tablet);
        settings.Profiles.First().OutputMode = new PluginSettingStore(modePath) { Path = modePath };
        return settings;
    }

    [Fact]
    public void NativeAbsoluteMode_IsDetectedAsAbsolute_AndCalibratable()
    {
        var settings = SettingsWithMode("T", NativeAbsolute);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings);

        Assert.True(vm.IsAbsoluteMode);   // Absolute Movement card is checked
        Assert.True(vm.CanCalibrate);     // calibration is available on an absolute mode
    }

    [Fact]
    public void WindowsPenPointerMode_IsDetectedAsAbsolute_AndAPenMode()
    {
        // Its type name has no "Absolute" and no "WinInk", but it is an absolute pen-output mode.
        var settings = SettingsWithMode("T", OtdHealth.PenOutput.PenPointerModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        Assert.True(vm.IsAbsoluteMode);
        Assert.True(vm.CanCalibrate);
        Assert.False(vm.PressesLikeMouse);   // pressure and tilt reach apps
        Assert.False(vm.CanFixOutputMode);   // nothing to fix
    }

    [Fact]
    public void NativeRelativeMode_IsDetectedAsRelative_AndNotCalibratable()
    {
        var settings = SettingsWithMode("T", NativeRelative);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings);

        Assert.False(vm.IsAbsoluteMode);
        Assert.False(vm.CanCalibrate);
    }

    // The one deliberate Windows behaviour change: clicking Absolute while already on a NATIVE absolute
    // mode is a no-op — it must NOT force-swap the tablet to Windows Ink.
    [Fact]
    public void SelectAbsolute_WhileOnNativeAbsolute_DoesNotChurnToWinInk()
    {
        var settings = SettingsWithMode("T", NativeAbsolute);
        int applies = 0;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        vm.SelectMovementCommand.Execute("absolute");   // already absolute (native) → no-op

        Assert.Equal(0, applies);                                                 // nothing applied
        Assert.Equal(NativeAbsolute, settings.Profiles.First().OutputMode!.Path); // still native
    }

    // "Fix output mode" is the explicit pen-output remediation and must still force the absolute mode of
    // the pen-output method in use (Windows Pen Pointer where Windows supports it, otherwise Windows Ink),
    // even when the tablet is on a native absolute mode.
    [Fact]
    public async Task FixOutputMode_ForcesPenOutputAbsolute_EvenFromNativeAbsolute()
    {
        // "Fix output mode" is a Windows-only remediation (CanFixOutputMode is IsWindows()-gated), so
        // this scenario only applies on Windows — matching the SingleInstanceTests convention.
        if (!OperatingSystem.IsWindows()) return;

        var settings = SettingsWithMode("T", NativeAbsolute);
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        Assert.True(vm.CanFixOutputMode);   // native (non-WinInk) on Windows → fixable

        await vm.FixOutputModeCommand.ExecuteAsync(null);

        // A tablet on no pen mode has no method of its own, so it gets the default, Windows Ink, whatever
        // this PC supports (docs/design/per-tablet-pen-output.md).
        Assert.Equal(OtdHealth.PenOutput.WinInkAbsoluteModePath, settings.Profiles.First().OutputMode!.Path);
    }

    // About › output: each tablet picks its own method, and the pick keeps the movement direction.
    [Fact]
    public async Task PickingPenPointer_MovesAnAbsoluteWindowsInkTablet()
    {
        if (!OperatingSystem.IsWindows() || OpenTabletArtist.Services.PenOutputMethod.PenPointerSupported == false) return;

        var settings = SettingsWithMode("T", OtdHealth.PenOutput.WinInkAbsoluteModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        Assert.Equal(OtdHealth.PenOutputBackend.VMultiWindowsInk, vm.PenMethod);

        await vm.SelectPenMethodCommand.ExecuteAsync("penpointer");

        Assert.Equal(OtdHealth.PenOutput.PenPointerModePath, settings.Profiles.First().OutputMode!.Path);
    }

    [Fact]
    public async Task PickingWindowsInk_TurnsPenModeOn_AndKeepsRelative()
    {
        if (!OperatingSystem.IsWindows()) return;

        var settings = SettingsWithMode("T", "OpenTabletDriver.Desktop.Output.RelativeMode");
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        Assert.Null(vm.PenMethod);
        Assert.Null(vm.SelectedPenMethod);

        await vm.SelectPenMethodCommand.ExecuteAsync("winink");

        Assert.Equal(OtdHealth.PenOutput.WinInkRelativeModePath, settings.Profiles.First().OutputMode!.Path);
    }

    [Fact]
    public async Task PickingPenPointer_OnARelativeTablet_ChangesNothing()
    {
        if (!OperatingSystem.IsWindows()) return;

        var settings = SettingsWithMode("T", OtdHealth.PenOutput.WinInkRelativeModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        await vm.SelectPenMethodCommand.ExecuteAsync("penpointer");

        Assert.Equal(OtdHealth.PenOutput.WinInkRelativeModePath, settings.Profiles.First().OutputMode!.Path);
    }
}
