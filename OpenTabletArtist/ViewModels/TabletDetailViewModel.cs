using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using System.Numerics;
using OpenTabletArtist.Concurrency;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OtdInterop;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>A tablet-page tab that a health-issue "Fix" can deep-link to (so the fix opens on the tab
/// that carries it, not the default About tab). See <see cref="TabletDetailViewModel.RequestTab"/>.</summary>
public enum TabletDetailTab
{
    PenBehavior,
    DisplayMapping,
    // Pen-page pivots targeted by the artist-pen-behavior health links (#artist-pen-health).
    PenInputs,
    PenDynamics,
    PenTilt,
    // The tablet page's About tab: its output section holds the pen-output method (per-tablet-pen-output.md).
    About,
}

/// <summary>One row of the Calibration tab's positional report (#460): the target it was captured for
/// (desktop px), the pixel-equivalent of where the uncorrected pen landed (<paramref name="Measured"/>),
/// that tap's on-screen error in px (<paramref name="Delta"/>, #461), the raw tablet coordinate the pen
/// reported, and the samples averaged for the tap. <paramref name="Measured"/>/<paramref name="Delta"/>
/// are "—" for legacy reports captured before the pixel-equivalent was recorded.</summary>
public sealed record CalibrationReportRow(string Index, string Target, string Measured, string Delta, string Raw, string Samples);

/// <summary>One figure under the calibration results: a name that says exactly what it measures, and its value.</summary>
public sealed record CalibrationFigure(string Label, string Value);

/// <summary>One choice in the Display Mapping tab's Rotation dropdown: the angle, and how it reads.
/// <c>None</c> rather than "0°" because not rotating is the normal state, not a measurement.</summary>
public sealed record RotationOption(int Degrees, string Label);

/// <summary>
/// View model for a single tablet's settings — the tabbed editor (Screen Mapping, Pen Switches,
/// ExpressKeys, Dynamics, Hover, Filters, JSON). Hosted either as an in-app page (the Tablets nav)
/// or in the focused Pen Dynamics dialog the tray opens. Delegate-based (apply / refresh / detection
/// probe / live pen input / calibrate) so the host wires it to the session.
/// </summary>
public partial class TabletDetailViewModel : ObservableObject, IDisposable
{
    private const string WinInkAbsoluteModePath = PenOutput.WinInkAbsoluteModePath;
    private const string WinInkRelativeModePath = PenOutput.WinInkRelativeModePath;
    // OTD's built-in output modes — used on macOS/Linux, where Windows Ink doesn't exist. Their type
    // names carry "Absolute"/"Relative", so the substring detection in RefreshFromProfile recognises
    // them exactly as it does the WinInk modes (#140).
    private const string NativeAbsoluteModePath = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private const string NativeRelativeModePath = "OpenTabletDriver.Desktop.Output.RelativeMode";

    // The OTD mode path for a movement direction + pen-output choice. A pen mode (pressure/tilt) is the
    // default on Windows; the "Presses like a mouse" choice (#549) — and any non-Windows host, where
    // neither pen plugin exists — selects OTD's native output instead.
    //
    // Which pen mode depends on the method (docs/design/windows-pen-pointer.md): VMulti + Windows Ink has
    // an absolute and a relative mode, but Windows Pen Pointer is absolute only, so Relative under it is
    // OTD's native relative mode, with no pressure or tilt.
    internal static string ModePath(bool absolute, bool disablePenOutput, PenOutputBackend backend) =>
        ModePath(absolute, disablePenOutput, backend, OperatingSystem.IsWindows());

    internal static string ModePath(bool absolute, bool disablePenOutput, PenOutputBackend backend, bool isWindows) =>
        !isWindows || disablePenOutput
            ? (absolute ? NativeAbsoluteModePath : NativeRelativeModePath)
            : absolute
                ? PenOutput.AbsoluteModePath(backend)
                : PenOutput.RelativeModePath(backend) ?? NativeRelativeModePath;

    /// <summary>The pen-output method for this tablet's next mode change: the method its current mode
    /// belongs to, so a tablet stays on its method when its direction changes, and otherwise the default,
    /// Windows Ink. The method is per tablet and read from its mode (docs/design/per-tablet-pen-output.md),
    /// so a tablet on no pen mode has none, and the default applies when pen mode comes back.</summary>
    private PenOutputBackend TabletBackend =>
        PenOutput.BackendOf(OutputModePath) ?? PenOutput.DefaultBackend;

    private string ModePath(bool absolute, bool disablePenOutput) =>
        ModePath(absolute, disablePenOutput, TabletBackend);

    /// <summary>The Pressing choice can change something: on Windows.</summary>
    public bool CanChoosePressMode => CanDisableWindowsInk;

    private Profile _profile;
    private Settings? _settings;
    private readonly Func<Settings, Task<SettingsApplyOutcome>>? _applyAction;

    /// <summary>Applies over a conflict the artist has chosen to overwrite (#906).</summary>
    private int _draftGeneration;

    /// <summary>Records that the user changed something, and returns the generation that change created.</summary>
    private int NoteDraftEdit() => ++_draftGeneration;

    /// <summary>
    /// Edits the user has made that have not been written into the settings yet, one bit per debounced
    /// group.
    ///
    /// The draft count answers "has anything changed since this apply started". This answers the other
    /// question, which turns out to matter just as much: "does the revision coming back contain
    /// everything the user has done". A slider moved a moment before a different, immediate edit is
    /// waiting in its own debounce and is in no revision at all — so adopting that immediate apply's
    /// result and refreshing would put the stored value back on screen and the pending edit would
    /// vanish in front of the user.
    ///
    /// UI thread only, like the generation counter.
    /// </summary>
    private DraftGroup _unsubmitted;

    [System.Flags]
    private enum DraftGroup
    {
        None = 0,
        Curve = 1,
        Hover = 2,
        WheelThreshold = 4,
        Size = 8,
    }

    /// <summary>The user has edited <paramref name="group"/>; its persist has not run yet.</summary>
    private int NoteDraftEdit(DraftGroup group)
    {
        _unsubmitted |= group;
        return NoteDraftEdit();
    }

    /// <summary>
    /// <paramref name="group"/> is no longer waiting to be written.
    ///
    /// Called at the top of each persist, BEFORE its own guards. The bit means "an edit is waiting", and
    /// once the persist has run it is not waiting any more — whether or not the persist then decided
    /// there was anything to write. Clearing it after an early return leaves it set for the life of the
    /// editor, and a set bit silently stops all reconciliation: the app goes on working and simply stops
    /// taking up what it sent. Nothing would fail, which is what makes it worth being careful about.
    /// </summary>
    private void DraftSubmitted(DraftGroup group) => _unsubmitted &= ~group;
    // Opens the modal binding editor for a card's current binding + label; returns the chosen binding
    // (or Unbound on Clear), or null on Cancel. Provided by the host that has the owner window.
    private readonly Func<AuxBinding, string, BindingEditorOptions, Task<AuxBinding?>>? _editBinding;
    // Detection source — when provided, the banner + tablet-dependent actions live-update on each
    // data load (tablet plug/unplug, #177). Unsubscribed in Dispose so a cached page VM doesn't leak.
    private readonly IDeviceData? _deviceData;
    // Removes this tablet's saved profile (wired by the page host). Null in the tray dialog.
    private readonly Func<Task>? _forgetAction;
    // Opens the calibration overlay for the chosen options; the host supplies the owner window.
    // Null when calibration isn't available (the focused Pen Dynamics dialog hides Screen Mapping).
    private readonly Func<CalibrationOptions, Task>? _onCalibrate;
    // Navigates to the CONFIGS page — the config-override card's Review button on the ABOUT tab (#467).
    private readonly Action? _openConfigsPage;
    // Returns the freshly-reloaded settings together with this tablet's profile from within them, so
    // the VM can keep _settings and _profile coherent (the profile is a reference inside the settings).
    private readonly Func<Task<(Settings? Settings, Profile? Profile)>>? _refreshAction;
    // Probes whether this tablet is currently detected/connected (re-checked on open and on Refresh).
    private readonly Func<bool>? _isDetectedProbe;
    private readonly (float Width, float Height)? _tabletDigitizer;

    // External-change reconciliation: the same app-owned daemon can be edited by another client
    // (notably the OTD UX changing a mapping). The daemon pushes no "settings changed" event on a
    // successful apply, so the shell re-pulls (on window activation, TabletsChanged, and the poll) and
    // calls ReconcileExternalChange. When a reload diverges from what this editor holds we adopt it
    // silently — unless the user has an unsaved edit, where we stash it and surface a banner instead
    // of discarding their in-progress change.
    [ObservableProperty] private IReadOnlyList<DisplayInfo> _displays = [];
    [ObservableProperty] private int? _selectedDisplayNumber;

    /// <summary>How the stored display mapping relates to the connected monitors, so the tab can flag an
    /// off-screen or custom mapping instead of silently rendering it. Recomputed via
    /// <see cref="RefreshTabletArea"/> on every mapping/display change.</summary>
    public DisplayMappingValidity MappingValidity => DisplayMappingApplier.ClassifyMapping(_profile, Displays);
    public bool ShowMappingOffScreen => MappingValidity == DisplayMappingValidity.OffScreen;
    public bool ShowMappingCustom => MappingValidity == DisplayMappingValidity.Custom;

    /// <summary>The stored display-output rectangle (0-based desktop coords) the screen-mapping diagram
    /// overlays so an off-screen/custom mapping is shown, not just described. Null when there's no
    /// Absolute area to map. Recomputed by <see cref="RefreshTabletArea"/>.</summary>
    [ObservableProperty] private MappedOutputArea? _mappedOutput;
    public string MappingValidityText => MappingValidity switch
    {
        DisplayMappingValidity.OffScreen =>
            "This tablet's mapped area extends beyond your displays — part of the tablet maps to off-screen " +
            "space, so the pen reaches dead zones there. Pick a display below to fix it.",
        DisplayMappingValidity.Custom =>
            "This tablet isn't mapped to a single whole display (a custom or multi-display area). Pick a " +
            "display below for a standard, undistorted 1:1 setup.",
        _ => "",
    };

    // Set while the selection is moved programmatically (initial load, an adopted external change, a
    // display hot-plug) so it isn't mistaken for a user pick and auto-applied.
    private bool _suppressMappingApply;

    // Serialize + coalesce display-pick applies (#607): ApplyDisplayAsync mutates the shared profile before
    // awaiting the daemon RPC, so unawaited fast re-picks could complete out of order and leave the mapping
    // diverging from the last click. "Latest wins" — the in-flight apply finishes, then only the most
    // recently picked display is applied.
    private readonly LatestOnlyGate _mappingApplyGate = new();

    partial void OnSelectedDisplayNumberChanged(int? value)
    {
        // Picking a display applies immediately — consistent with every other edit on this tab, so there's
        // no separate Apply step. No-op when it's already the mapped display, so re-selecting the current
        // monitor doesn't needlessly re-fit the active area.
        OnPropertyChanged(nameof(DisplayToggleCurrentStop));
        if (_suppressMappingApply || _applyAction == null || value == null || value == CurrentlyMappedNumber())
            return;
        _ = _mappingApplyGate.RunAsync(ApplyDisplayAsync);
    }

    partial void OnIsAbsoluteOutputModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAbsoluteMode)); // keep the Absolute/Relative toggle in sync
        OnPropertyChanged(nameof(SelectedMovement));
        OnPropertyChanged(nameof(CanCalibrate));   // calibration needs an Absolute mode (#127)
        OnPropertyChanged(nameof(CanRunCalibration));
        OnPropertyChanged(nameof(ShowConnectToCalibrateHint));
        OnPropertyChanged(nameof(ShowMapToCalibrateHint));
        NotifyCalibrationLayout();
        if (!_skipOutputModeChange && value)
            _ = SetOutputMode(ModePath(true, DisableWindowsInk));
    }

    // --- Pointer calibration entry point (#127) ---

    /// <summary>Calibration corrects an Absolute mapping, so the calibration UI is only shown in an
    /// Absolute mode. (Whether it can actually run also needs a live tablet — see
    /// <see cref="CanRunCalibration"/>.)</summary>
    public bool CanCalibrate => IsAbsoluteOutputMode;

    /// <summary>Calibration captures live pen taps, so it additionally needs the tablet connected
    /// (#177) and a host that can open the overlay. Gates the Calibrate button so it can't be clicked
    /// into the "not detected" dead-end, and flips live as the tablet is (un)plugged.</summary>
    public bool CanRunCalibration => CanCalibrate && IsTabletDetected && _onCalibrate != null && CalibrationDisplay != null;

    /// <summary>In an Absolute mode but the tablet isn't connected, so calibration is shown but
    /// disabled — prompt the user to connect it (#177).</summary>
    public bool ShowConnectToCalibrateHint => CanCalibrate && !IsTabletDetected;

    /// <summary>The display a calibration runs on: the one this tablet is mapped to, whole. Null when it isn't mapped
    /// to exactly one whole display.
    /// <para>A tablet may be mapped anywhere on purpose (a pen display used as a pen tablet, or wherever the
    /// display toggle left it), so that is never treated as a mistake. It only means there is no one display to
    /// calibrate on: calibration is for a pen display mapped to its own screen, and the matching is done on the
    /// mapping tab, not here.</para></summary>
    public DisplayInfo? CalibrationDisplay => DisplayMappingApplier.CurrentlyMapped(_profile, Displays);

    /// <summary>In an Absolute mode and connected, but not mapped to one whole display: say so, and offer the
    /// mapping tab, in place of a Calibrate that would have no display to run on.</summary>
    public bool ShowMapToCalibrateHint => CanCalibrate && IsTabletDetected && CalibrationDisplay == null;

    [RelayCommand]
    private void OpenMappingTab() => RequestTab(TabletDetailTab.DisplayMapping);

    /// <summary>Which display the calibration overlay opens on — the tablet's currently-mapped display —
    /// so the user knows which screen to watch. Recomputed whenever the mapping/displays change (via
    /// <see cref="RefreshTabletArea"/>).</summary>
    public string CalibrationDisplayText
    {
        get
        {
            // Reads under the state line, so it says which display this calibration BELONGS to once one
            // exists, and where the overlay will appear when one doesn't. "Calibration opens on: …" was
            // right beneath a Start button and wrong beneath "Calibrated · 9 points" (#cal-state-first).
            // Unmapped, it says nothing: the hint under the divider says what to do instead.
            if (CalibrationDisplay is not { } mapped) return "";
            var where = $"Display {mapped.Number} ({mapped.Name})";
            return HasCalibration ? $"For {where}" : $"Calibrates on {where}, the display this tablet is mapped to.";
        }
    }

    /// <summary>Calibration capture presets: the corner method (→ homography, #195) or a finer grid
    /// (→ bilinear offsets, #196). Each backs a calibration card whose START button begins that mode.</summary>
    public IReadOnlyList<CalibrationModeChoice> CalibrationModeChoices { get; } = new List<CalibrationModeChoice>
    {
        new("4 point", CalibrationMode.Corners, 0, 0),
        new("9 point", CalibrationMode.Grid, 3, 3),
        new("25 point", CalibrationMode.Grid, 5, 5),
    };

    // Point count of the calibration currently applied to this profile (0 = none), so each card can show
    // whether it's the one in use.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCurrent4Point))]
    [NotifyPropertyChangedFor(nameof(IsCurrent9Point))]
    [NotifyPropertyChangedFor(nameof(IsCurrent25Point))]
    private int _currentCalibrationPoints;

    public bool IsCurrent4Point => CurrentCalibrationPoints == 4;
    public bool IsCurrent9Point => CurrentCalibrationPoints == 9;
    public bool IsCurrent25Point => CurrentCalibrationPoints == 25;

    // ── The calibration tab's state line and its named action (#cal-state-first) ──────────────────────
    //
    // The tab used to open with a choice — three equal cards, three equal START buttons — and left "am I
    // calibrated?" to a status line beside them. It now opens with the answer, and the action names what
    // it will do. These properties are that reading of the same underlying state.

    /// <summary>Point count of the calibration STORED on this profile, whether or not its correction is
    /// currently applied. Distinct from <see cref="CurrentCalibrationPoints"/>, which reports 0 while the
    /// correction is off because it drives the "in use" marks — but the state line has to keep saying
    /// "9 points" while you have them turned off to compare.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationStateHeadline))]
    [NotifyPropertyChangedFor(nameof(CalibrationPrimaryText))]
    [NotifyPropertyChangedFor(nameof(CalibrationPrimaryChoice))]
    private int _storedCalibrationPoints;

    /// <summary>The first thing on the tab: whether this tablet is calibrated, in plain words. "Not
    /// calibrated" is a statement of fact, not a problem — most tablets never need it — so it is worded
    /// and styled like every other state here rather than as a warning.</summary>
    public string CalibrationStateHeadline =>
        StoredCalibrationPoints <= 0 ? "Not calibrated"
        : CalibrationEnabled ? $"Calibrated · {StoredCalibrationPoints} points"
        : $"Correction off · {StoredCalibrationPoints} points";

    /// <summary>Turn the stored correction off (or back on) without losing it — the comparison you make
    /// to judge whether a calibration actually helped.</summary>
    public string CalibrationToggleText => CalibrationEnabled ? "Turn off" : "Turn on";

    /// <summary>What the primary button will do, spelled out. A bare "Recalibrate" leaves you guessing
    /// which of the three it runs; this always names the density.</summary>
    public string CalibrationPrimaryText =>
        StoredCalibrationPoints > 0
            ? $"REPEAT {StoredCalibrationPoints}-POINT CALIBRATION"
            : "CALIBRATE · 4 POINTS";

    /// <summary>The mode the primary button runs: the one you already have, or 4-point for a first
    /// calibration — the density the copy has always recommended starting from.</summary>
    public CalibrationModeChoice CalibrationPrimaryChoice =>
        CalibrationModeChoices.FirstOrDefault(c => c.Points == StoredCalibrationPoints)
        ?? CalibrationModeChoices[0];

    /// <summary>The recorded taps that carry a pixel-equivalent, for the error map. Empty for a legacy
    /// capture, which has no measured position to draw against its target.</summary>
    [ObservableProperty] private IReadOnlyList<CalibrationReportPoint> _calibrationErrorPoints = [];

    /// <summary>The size of the screen the calibration ran on, so the map is drawn in that screen's shape. Empty for
    /// a report that recorded none.</summary>
    [ObservableProperty] private Avalonia.Size _calibrationScreenSize;

    /// <summary>There are points to draw — gates the whole map block.</summary>
    [ObservableProperty] private bool _hasCalibrationErrorMap;

    // ── The tab's layout: a ribbon of state and actions, the drawing below it as large as fits, the figures
    // beside it (#cal-ribbon). Where there is nothing to draw, the drawing's place keeps a rectangle in the
    // tablet's own shape, and the words inside it say what is missing — so the page never collapses to a line
    // of text and then jumps when a calibration arrives.

    /// <summary>The drawing shows: an Absolute mode and a calibration with points to draw. A calibration keeps its
    /// drawing when the tablet is unplugged or mapped elsewhere; those are said in the notice row instead.</summary>
    public bool ShowCalibrationDrawing => CanCalibrate && HasCalibrationErrorMap;

    /// <summary>The rectangle with words in it, in the drawing's place.</summary>
    public bool ShowCalibrationEmpty => !ShowCalibrationDrawing;

    /// <summary>What the empty rectangle says, the first thing missing first: Absolute mode, then a connected
    /// tablet, then one whole display, then a calibration.</summary>
    public string CalibrationEmptyTitle =>
        !CanCalibrate ? "Not in Absolute mode"
        : !IsTabletDetected ? "Tablet not connected"
        : CalibrationDisplay == null ? "No display to calibrate on"
        : !HasCalibration ? "Not calibrated"
        : "Nothing to draw";

    public string CalibrationEmptyText =>
        !CanCalibrate ? "Calibration is available in Absolute mode."
        : !IsTabletDetected ? "Connect this tablet to calibrate."
        : CalibrationDisplay == null ? MapToCalibrateText
        : !HasCalibration ? "Nothing is wrong — most tablets never need this. Calibrate if the pointer sits away from the pen nib."
        // A legacy capture: calibrated, but its taps recorded no screen position to draw.
        : "This calibration was saved without the tap positions the drawing needs. Repeat it to see them.";

    /// <summary>Not mapped to one whole display: the rectangle offers the mapping tab.</summary>
    public bool ShowCalibrationEmptyOpenMapping => ShowCalibrationEmpty && ShowMapToCalibrateHint;

    /// <summary>Said where there is no one display to calibrate on. Plain, not a warning: mapping elsewhere is
    /// often deliberate.</summary>
    public const string MapToCalibrateText =
        "This tablet isn't mapped to one whole display, so there's no display to calibrate on. Map it to the display you want to calibrate, usually the pen display's own screen.";

    /// <summary>The row under the ribbon, for a calibration whose drawing stays but which can't be repeated now:
    /// the tablet is mapped elsewhere, or unplugged.</summary>
    public bool ShowCalibrationMappingNotice => ShowCalibrationDrawing && ShowMapToCalibrateHint;
    public bool ShowCalibrationConnectNotice => ShowCalibrationDrawing && ShowConnectToCalibrateHint;

    /// <summary>The empty rectangle's shape: the tablet's own surface, turned as the tablet is. 16:10 until the
    /// digitizer's size is known.</summary>
    public Avalonia.Size CalibrationTabletShape =>
        TabletArea is { FullWidth: > 0, FullHeight: > 0 } a
            ? (TabletRotation is 90 or 270 ? new(a.FullHeight, a.FullWidth) : new(a.FullWidth, a.FullHeight))
            : new(16, 10);

    /// <summary>The tilt checkbox: for a capture that recorded tilt, and (disabled) in the empty state, so the
    /// column keeps its shape.</summary>
    public bool ShowCalibrationTiltOption => HasCalibrationTilt || !ShowCalibrationDrawing;

    /// <summary>The figures' labels with a dash for each value, shown when there are no results.</summary>
    public IReadOnlyList<CalibrationFigure> CalibrationFigurePlaceholders { get; } =
    [
        new("Typical offset", "—"), new("Worst offset", "—"),
        new("Typical pen tilt azimuth", "—"), new("Typical pen tilt altitude", "—"),
    ];

    /// <summary>Turn off / Turn on, and the line saying a new calibration replaces this one only when it finishes:
    /// for a stored calibration, in an Absolute mode. In Relative mode the ribbon keeps only its state line.</summary>
    public bool CanToggleCalibration => HasCalibration && CanCalibrate;

    /// <summary>The ribbon's display line, under the state.</summary>
    public bool ShowCalibrationDisplayText => CanCalibrate && CalibrationDisplay != null;

    private void NotifyCalibrationLayout()
    {
        OnPropertyChanged(nameof(CanToggleCalibration));
        OnPropertyChanged(nameof(ShowCalibrationDisplayText));
        OnPropertyChanged(nameof(ShowCalibrationDrawing));
        OnPropertyChanged(nameof(ShowCalibrationEmpty));
        OnPropertyChanged(nameof(CalibrationEmptyTitle));
        OnPropertyChanged(nameof(CalibrationEmptyText));
        OnPropertyChanged(nameof(ShowCalibrationEmptyOpenMapping));
        OnPropertyChanged(nameof(ShowCalibrationMappingNotice));
        OnPropertyChanged(nameof(ShowCalibrationConnectNotice));
        OnPropertyChanged(nameof(ShowCalibrationTiltOption));
    }

    partial void OnHasCalibrationErrorMapChanged(bool value) => NotifyCalibrationLayout();
    partial void OnHasCalibrationTiltChanged(bool value) => NotifyCalibrationLayout();
    partial void OnTabletRotationChanged(int value) => OnPropertyChanged(nameof(CalibrationTabletShape));

    /// <summary>Flip the stored correction on or off. Was a two-way-bound ToggleSwitch; it is a button
    /// now so the state line can say what pressing it does ("Turn off" / "Turn on") rather than leaving
    /// you to read a switch position. The setter on <see cref="CalibrationEnabled"/> still does the work
    /// of rewriting the stored calibration with the new flag.</summary>
    [RelayCommand]
    private void ToggleCalibrationEnabled() => CalibrationEnabled = !CalibrationEnabled;

    /// <summary>Start calibrating in the chosen mode — each calibration card's START button passes its
    /// <see cref="CalibrationModeChoice"/>. Reloads afterward so the status + stale hint stay coherent (#147).</summary>
    [RelayCommand]
    private async Task StartCalibration(CalibrationModeChoice? choice)
    {
        if (_onCalibrate == null || choice == null) return;
        await _onCalibrate(choice.ToOptions());
        await Refresh();
    }

    /// <summary>True when a calibration exists but was captured against a different area mapping than
    /// the current one — it may no longer be accurate, so suggest recalibrating (#147).</summary>
    [ObservableProperty] private bool _calibrationStale;

    /// <summary>A calibration is <em>stored</em> on this profile (enabled or not) — gates the enable
    /// toggle, the Clear button, and the report card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationDisplayText))]
    private bool _hasCalibration;

    /// <summary>Whether the stored calibration is currently applying its correction. Two-way bound to the
    /// enable toggle so it can be turned off to compare with/without the calibration, without clearing or
    /// recapturing it. Setting it from the UI rewrites the stored calibration with the new Enabled state.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationStateHeadline))]
    [NotifyPropertyChangedFor(nameof(CalibrationToggleText))]
    private bool _calibrationEnabled;

    /// <summary>Human-readable calibration state ("Not calibrated" / "Calibrated — …" / "Calibration off — …").</summary>
    [ObservableProperty] private string _calibrationStatusText = "Not calibrated";

    // Guards RefreshCalibrationStatus's assignment of CalibrationEnabled so reloading state doesn't
    // re-trigger a write.
    private bool _refreshingCalibration;

    public bool CanClearCalibration => HasCalibration && _applyAction != null;
    partial void OnHasCalibrationChanged(bool value)
    {
        OnPropertyChanged(nameof(CanClearCalibration));
        NotifyCalibrationLayout();
    }

    partial void OnCalibrationEnabledChanged(bool value)
    {
        if (_refreshingCalibration) return;
        _ = SetCalibrationEnabledAsync(value);
    }

    // Rewrite the stored calibration with the new enabled state, preserving its model/payload/report.
    private async Task SetCalibrationEnabledAsync(bool enabled)
    {
        var cal = CalibrationProfile.ReadProfile(_profile);
        if (cal == null) return;
        await ApplySettingsChange(p => CalibrationProfile.Write(_settings, p.Tablet ?? "", cal with { Enabled = enabled }));
    }

    // Positional report of the recorded points from the current calibration (#460). Shown as a card on
    // the Calibration tab whenever a calibration with stored points is active.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExportCalibration))]
    private bool _hasCalibrationReport;
    [ObservableProperty] private string _calibrationReportSummary = "";
    // Fit quality derived from the recorded taps (#461): the pre-calibration pointing error, and a
    // warning when one tap looks like a misfire.
    [ObservableProperty] private bool _hasCalibrationFit;
    [ObservableProperty] private string _calibrationFitText = "";
    [ObservableProperty] private bool _hasCalibrationFitWarning;
    [ObservableProperty] private string _calibrationFitWarning = "";
    // Average pen tilt across the taps (#481) — surfaced so the natural drawing angle is visible.
    [ObservableProperty] private bool _hasCalibrationTilt;
    [ObservableProperty] private string _calibrationTiltText = "";

    /// <summary>How much the calibration drawing magnifies each offset so it can be seen at all.</summary>
    public const double CalibrationOffsetExaggeration = 8;

    /// <summary>Magnify the offsets so they can be seen (on by default). Off, they are drawn at their real size, to
    /// see how small they really are. The checkbox names the factor, so the magnification is never unsaid.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationOffsetScale))]
    private bool _magnifyCalibrationOffsets = true;

    /// <summary>Draw each tap's pen tilt as an arrow on the calibration drawing.</summary>
    [ObservableProperty] private bool _showCalibrationTilt;

    public double CalibrationOffsetScale => MagnifyCalibrationOffsets ? CalibrationOffsetExaggeration : 1;

    /// <summary>The figures under the calibration results, all in one form: how far off the pen was, then how it
    /// was held.</summary>
    public ObservableCollection<CalibrationFigure> CalibrationFigures { get; } = new();
    public ObservableCollection<CalibrationReportRow> CalibrationReportRows { get; } = new();

    private void RefreshCalibrationStatus()
    {
        _refreshingCalibration = true;
        try
        {
            var cal = CalibrationProfile.ReadProfile(_profile);
            HasCalibration = cal != null;
            CalibrationStale = CalibrationProfile.IsStale(cal, CurrentMappingFingerprint());
            CalibrationEnabled = cal is { Enabled: true };

            static string ModeLabel(CalibrationProfile.CalibrationData c) =>
                c.Model == CalibrationProfile.CalibrationModel.Homography
                    ? "4 point (perspective)" // older stores
                    : $"{CalibrationProfile.PointCount(c)} point";
            CalibrationStatusText = cal == null ? "Not calibrated"
                : CalibrationEnabled ? $"Calibrated — {ModeLabel(cal)}"
                : $"Calibration off — {ModeLabel(cal)}";

            // "In use" badges reflect the active correction, so nothing is "in use" while it's off.
            CurrentCalibrationPoints = !CalibrationEnabled || cal == null ? 0 : CalibrationProfile.PointCount(cal);
            // The state line and the named action describe what is STORED, which survives turning the
            // correction off — that is the whole point of being able to turn it off.
            StoredCalibrationPoints = cal == null ? 0 : CalibrationProfile.PointCount(cal);
            // The report describes the stored capture — show it whether the correction is on or off.
            UpdateCalibrationReport(cal?.Report);
        }
        finally { _refreshingCalibration = false; }
    }

    // The report shown, kept so a change of units can print its figures again.
    private CalibrationReport? _shownCalibrationReport;

    // An offset as a distance on the tablet's surface, in the chosen unit, with its pixels after: pixels alone mean
    // a different size at every display resolution. Pixels only, for a report that didn't record the scale.
    private static string FormatOffset(float px, float mm) => float.IsNaN(mm)
        ? $"{px:0} px"
        : $"{TabletAboutInfo.FormatSmallLength(mm, UnitsSettings.Current)} ({px:0} px)";

    // Rebuild the report rows from the calibration's stored points (#460), or clear them if none.
    private void UpdateCalibrationReport(CalibrationReport? report)
    {
        _shownCalibrationReport = report;
        CalibrationReportRows.Clear();
        CalibrationFitText = "";
        CalibrationFitWarning = "";
        HasCalibrationFit = false;
        HasCalibrationFitWarning = false;
        CalibrationTiltText = "";
        HasCalibrationTilt = false;
        CalibrationErrorPoints = System.Array.Empty<CalibrationReportPoint>();
        CalibrationScreenSize = default;
        HasCalibrationErrorMap = false;
        CalibrationFigures.Clear();
        if (report is null || report.Points.Count == 0)
        {
            HasCalibrationReport = false;
            CalibrationReportSummary = "";
            return;
        }

        // The map draws target -> measured per point, so it needs the points that recorded a
        // pixel-equivalent; legacy captures stored NaN there and simply have no map.
        var mappable = report.Points.Where(p => !float.IsNaN(p.MeasuredX) && !float.IsNaN(p.MeasuredY)).ToList();
        CalibrationScreenSize = report.ScreenSize is var (sw, sh) ? new Avalonia.Size(sw, sh) : default;
        CalibrationErrorPoints = mappable;
        HasCalibrationErrorMap = mappable.Count > 0;
        for (int i = 0; i < report.Points.Count; i++)
        {
            var p = report.Points[i];
            bool hasPx = !float.IsNaN(p.MeasuredX) && !float.IsNaN(p.MeasuredY);
            // Δ is the signed per-axis offset (measured − target) so its direction is visible, e.g. "-7, 3".
            string delta = hasPx
                ? $"{(int)MathF.Round(p.MeasuredX - p.TargetX)}, {(int)MathF.Round(p.MeasuredY - p.TargetY)}"
                : "—";
            CalibrationReportRows.Add(new CalibrationReportRow(
                (i + 1).ToString(),
                $"{p.TargetX:0}×{p.TargetY:0}",
                hasPx ? $"{p.MeasuredX:0}×{p.MeasuredY:0}" : "—",
                delta,
                $"{p.RawX:0}, {p.RawY:0}",
                p.Samples.ToString()));
        }
        CalibrationReportSummary = $"{report.DisplayName} · captured {report.CapturedAt}";
        HasCalibrationReport = true;

        // Fit quality: the pre-calibration pointing error the taps recorded (#461). A single outlier tap
        // is flagged as a likely misfire — the practical "this capture looks off" signal.
        if (report.ComputeFit() is { } fit)
        {
            CalibrationFitText = $"Pointing error corrected: {FormatOffset(fit.RmsErrorPx, fit.RmsErrorMm)} RMS · up to {FormatOffset(fit.MaxErrorPx, fit.MaxErrorMm)}";
            // Both, deliberately. A single average is the thing the map exists to replace: the drift usually
            // grows toward one corner, and "typical" alone hides that.
            CalibrationFigures.Add(new("Typical offset", FormatOffset(fit.RmsErrorPx, fit.RmsErrorMm)));
            CalibrationFigures.Add(new("Worst offset", FormatOffset(fit.MaxErrorPx, fit.MaxErrorMm)));
            HasCalibrationFit = true;
            if (fit.HasOutlier && fit.OutlierIndex < report.Points.Count)
            {
                CalibrationFitWarning =
                    $"Point {fit.OutlierIndex + 1} stands out ({FormatOffset(report.Points[fit.OutlierIndex].ErrorPx, report.ErrorMm(report.Points[fit.OutlierIndex]))}) — " +
                    "that tap may have missed the target; consider redoing the calibration.";
                HasCalibrationFitWarning = true;
            }
        }

        // Natural pen tilt across the taps (#481). Absent when the tablet doesn't report tilt.
        if (report.ComputeTilt() is { } tilt)
        {
            CalibrationTiltText =
                $"Pen tilt while calibrating: {tilt.AltitudeDeg:0}° from the surface, leaning {Compass(tilt.AzimuthDeg)}.";
            HasCalibrationTilt = true;
            // Numbers, with the direction in words beside the azimuth: 0° points right and the angle grows
            // clockwise, which few people can picture from the number alone.
            CalibrationFigures.Add(new("Typical pen tilt azimuth", $"{tilt.AzimuthDeg:0}°, leaning {Compass(tilt.AzimuthDeg)}"));
            CalibrationFigures.Add(new("Typical pen tilt altitude", $"{tilt.AltitudeDeg:0}° above the surface"));
        }
    }

    // Azimuth (0° = +X / right, increasing toward +Y / down) → a rough compass word for the readout.
    private static string Compass(float azimuthDeg)
    {
        string[] dirs = { "right", "down-right", "down", "down-left", "left", "up-left", "up", "up-right" };
        int idx = (int)MathF.Round(azimuthDeg / 45f) & 7;
        return dirs[idx];
    }

    /// <summary>Copy the calibration report as tab-separated text for sharing / debugging (#460).</summary>
    [RelayCommand]
    private void CopyCalibrationReport()
    {
        if (!HasCalibrationReport) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Calibration report — {CalibrationReportSummary}");
        sb.AppendLine("#\tTarget (px)\tMeasured (px)\tΔ (px)\tMeasured raw (tablet)\tSamples");
        foreach (var r in CalibrationReportRows)
            sb.Append(r.Index).Append('\t').Append(r.Target).Append('\t').Append(r.Measured).Append('\t')
              .Append(r.Delta).Append('\t').Append(r.Raw).Append('\t').Append(r.Samples).Append('\n');
        if (HasCalibrationFit) sb.Append('\n').AppendLine(CalibrationFitText);
        if (HasCalibrationFitWarning) sb.AppendLine(CalibrationFitWarning);
        if (HasCalibrationTilt) sb.AppendLine(CalibrationTiltText);
        ClipboardText.TrySet(sb.ToString());
    }

    /// <summary>Remove the calibration filter, returning the pointer to its uncorrected default.</summary>
    [RelayCommand]
    private async Task ClearCalibration()
        => await ApplySettingsChange(p => CalibrationProfile.Clear(_settings, p.Tablet ?? ""));

    /// <summary>Fingerprint of the profile's current Absolute mapping (input + output area + mapped
    /// display), matching how <see cref="CalibrationProfile.Fingerprint"/> was written at calibration.</summary>
    private string? CurrentMappingFingerprint()
    {
        var abs = _profile.AbsoluteModeSettings;
        if (abs?.Tablet is not { } t || abs.Display is not { } d || CurrentlyMappedNumber() is not { } num)
            return null;
        var input = new MappingArea(t.X, t.Y, t.Width, t.Height, t.Rotation);
        var output = new MappingArea(d.X, d.Y, d.Width, d.Height);
        return CalibrationProfile.Fingerprint(input, output, num);
    }

    // ---- Calibration import / export (#545, moved from the Developer page). Save this tablet's
    // calibration (recorded taps + solved model) to a portable JSON, then restore it later without
    // re-tapping. Import is matching-only: it applies only when this tablet's current mapping matches the
    // captured one. The file picker itself lives in the view (it needs the window's StorageProvider). ----

    /// <summary>Status/summary line for the last calibration import/export.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCaptureStatus))]
    private string _captureStatus = "";

    public bool HasCaptureStatus => !string.IsNullOrEmpty(CaptureStatus);

    /// <summary>Export is only offered when there's a calibration with recorded taps to save.</summary>
    public bool CanExportCalibration => HasCalibrationReport;

    /// <summary>A default file name for the export dialog: <c>calibration-{N}point-{tablet}-{stamp}.json</c>.</summary>
    public string SuggestedCaptureFileName
    {
        get
        {
            var cal = CalibrationProfile.ReadProfile(_profile);
            var count = cal?.Report is { Points.Count: > 0 } r ? $"{r.Points.Count}point-" : "";
            return $"calibration-{count}{Sanitize(TabletName)}-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        }
    }

    /// <summary>Build the export JSON for this tablet's saved calibration, or null (with a status set) when
    /// there's nothing to export. The view writes the returned text to the chosen file.</summary>
    public string? BuildCaptureJson()
    {
        if (!TryCalibrationContext(out var ctx, out var error)) { CaptureStatus = error; return null; }
        var cal = CalibrationProfile.ReadProfile(_profile);
        if (cal == null)
        { CaptureStatus = $"{TabletName} has no calibration to export — calibrate it first."; return null; }
        if (cal.Report == null || cal.Report.Points.Count == 0)
        { CaptureStatus = $"{TabletName}'s calibration has no recorded taps to export (it predates point capture)."; return null; }
        return CalibrationCaptureService.Build(TabletName, ctx.Digi, ctx.Input, ctx.Output, ctx.Display, cal).ToJson();
    }

    public void NoteCaptureExported(string path) => CaptureStatus = $"Exported calibration to {path}.";

    /// <summary>Import a previously exported calibration and apply it to this tablet. Matching-only — it
    /// applies only when the tablet's current mapping matches the capture; otherwise it explains why.</summary>
    public async Task ImportCalibrationAsync(string json, string fileName)
    {
        var capture = CalibrationCapture.FromJson(json);
        if (capture == null)
        { CaptureStatus = "Couldn't read that file as a calibration (invalid JSON)."; return; }
        if (capture.SchemaVersion > CalibrationCapture.CurrentSchemaVersion)
        { CaptureStatus = $"That file is newer (v{capture.SchemaVersion}) than this app supports (v{CalibrationCapture.CurrentSchemaVersion}). Update the app."; return; }
        if (capture.Points.Count == 0)
        { CaptureStatus = "That file has no recorded calibration taps."; return; }

        if (!TryCalibrationContext(out var ctx, out var error)) { CaptureStatus = error; return; }
        if (!CalibrationCaptureService.Matches(capture, ctx.Digi, ctx.Input, ctx.Output, ctx.Display.Number, out var reason))
        {
            CaptureStatus = $"This calibration doesn't match {TabletName}'s current setup ({reason}). " +
                            "Import is matching-only — map the tablet to the captured area, or recalibrate.";
            return;
        }

        var fingerprint = CalibrationProfile.Fingerprint(ctx.Input, ctx.Output, ctx.Display.Number);
        var data = CalibrationCaptureService.ToCalibrationData(capture, fingerprint);
        if (data == null)
        { CaptureStatus = "That file has no solved calibration model to apply."; return; }

        await ApplySettingsChange(p => CalibrationProfile.Write(_settings, p.Tablet ?? "", data));
        CaptureStatus = $"Imported {fileName} and applied it to {TabletName}.";
    }

    // This tablet's calibration mapping context (digitizer + input/output areas + the mapped display),
    // resolved from its current Absolute mapping — what Build/Matches need.
    private bool TryCalibrationContext(
        out (TabletDigitizerSpec Digi, MappingArea Input, MappingArea Output, DisplayInfo Display) ctx, out string error)
    {
        ctx = default;
        var abs = _profile.AbsoluteModeSettings;
        if (abs?.Tablet is not { } t || abs.Display is not { } disp
            || t.Width <= 0 || t.Height <= 0 || disp.Width <= 0 || disp.Height <= 0)
        { error = $"{TabletName} needs an Absolute mapping with a known area + display first."; return false; }

        if (_deviceData?.GetDigitizerSpec(_profile.Tablet ?? "") is not { } digi)
        { error = $"Couldn't read {TabletName}'s digitizer spec."; return false; }

        if (DisplayMappingApplier.CurrentlyMapped(_profile, Displays) is not { } display)
        { error = "Couldn't match the mapped area to a connected display."; return false; }

        var input = new MappingArea(t.X, t.Y, t.Width, t.Height, t.Rotation);
        var output = new MappingArea(disp.X, disp.Y, disp.Width, disp.Height);
        ctx = (digi, input, output, display);
        error = "";
        return true;
    }

    private static string Sanitize(string s)
    {
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '-');
        return s.Replace(' ', '-');
    }

    partial void OnIsRelativeOutputModeChanged(bool value)
    {
        if (!_skipOutputModeChange && value)
            _ = SetOutputMode(ModePath(false, DisableWindowsInk));
    }

    /// <summary>True when the profile is on an Absolute output mode (Windows Ink absolute on Windows, OTD's
    /// native absolute elsewhere) — drives the Movement cards' checked state (read-only / one-way). The mode
    /// is CHANGED via <see cref="SelectMovementCommand"/>, not by writing this: two RadioButtons in a group
    /// both TwoWay-bound here (one inverted) fought each other into an infinite apply↔reload loop, so
    /// selection is now command-driven and the checked state is display-only.</summary>
    public bool IsAbsoluteMode => IsAbsoluteOutputMode;

    /// <summary>One entry in a rich dropdown on the pen page: a short title plus the line that explains it.
    /// <see cref="Key"/> is the argument the matching Select… command takes.</summary>
    public sealed record ChoiceOption(string Key, string Title, string Description);

    public ChoiceOption[] MovementOptions { get; } =
    [
        new("absolute", "Normal (Absolute)", "The pen maps 1:1 to the screen — good for artists."),
        new("relative", "Mouse-like (Relative)", "The pen moves the cursor like a mouse — often used with games."),
    ];

    public ChoiceOption[] PressModeOptions { get; } =
    [
        new("pen", "Presses normally", "Works like an artist would expect, with pressure sensitivity and tilt"),
        new("mouse", "Presses like a mouse", "No pressure sensitivity or tilt"),
    ];

    /// <summary>The Movement dropdown's selection. Derived from the profile, and the setter only forwards a
    /// real pick to <see cref="SelectMovementCommand"/> — which no-ops when the mode is already there, so
    /// the ComboBox echoing the getter back on a reload cannot start an apply↔reload loop.</summary>
    public ChoiceOption SelectedMovement
    {
        get => MovementOptions[IsAbsoluteMode ? 0 : 1];
        set
        {
            if (value == null) return;
            SelectMovementCommand.Execute(value.Key);
            OnPropertyChanged(); // snap back to the profile's mode if the change did not apply
        }
    }

    /// <summary>The Pressing dropdown's selection — same shape as <see cref="SelectedMovement"/>.</summary>
    public ChoiceOption SelectedPressMode
    {
        get => PressModeOptions[DisableWindowsInk ? 1 : 0];
        set
        {
            if (value == null) return;
            SelectPressModeCommand.Execute(value.Key);
            OnPropertyChanged();
        }
    }

    /// <summary>User picked a Movement card (Absolute / Relative). Fires only on a real click — unlike a
    /// TwoWay IsChecked binding, which the RadioButton group re-triggers on every reload.</summary>
    [RelayCommand]
    private void SelectMovement(string mode)
    {
        bool wantAbsolute = mode == "absolute";
        // Already in the requested direction? No-op. This keeps a redundant click from re-applying (the
        // save-loop guard), AND stops a tablet that's already on a *native* Absolute/Relative mode from
        // being force-swapped to the Windows-Ink equivalent on a click — the one deliberate, documented
        // Windows behaviour change from the output-mode generalisation (#140 / the #510 review). Only a
        // genuine direction change applies the platform-preferred mode.
        if (wantAbsolute ? IsAbsoluteOutputMode : IsRelativeOutputMode) return;
        // Preserve the current pen-output choice when switching direction (#549). Windows Pen Pointer has
        // no relative mode, so Relative under it is OTD's plain relative mode, which has no method; the
        // About tab's output section says so, and the default method applies when pen mode comes back.
        _ = SetOutputMode(ModePath(wantAbsolute, DisableWindowsInk));
    }

    private async Task SetOutputMode(string path)
    {
        // Never re-apply the mode we're already on (also makes a redundant card click a no-op).
        if (OutputModePath.Equals(path, StringComparison.OrdinalIgnoreCase)) return;

        // Record the Windows-Ink opt-out BEFORE applying, not after. The apply triggers a daemon reload
        // whose PenOutputAutoSetup re-enables a pen mode on every detected tablet that isn't opted out
        // (Services/PenOutputAutoSetup). If the flag is set only after the await, that reconcile races in
        // first, sees this tablet as still-not-opted-out, and flips it back to Windows Ink — so "Don't use
        // Windows Ink" would switch on for a moment then immediately revert (#winink-revert).
        if (PenOutput.IsPenOutput(path))
            WinInkAutoOptOut.Clear(_profile.Tablet);
        else
            WinInkAutoOptOut.OptOut(_profile.Tablet);

        await ApplySettingsChange(p =>
        {
            p.OutputMode ??= new PluginSettingStore(path, true);
            p.OutputMode.Path = path;
        });
    }

    // ── "Don't use Windows Ink" toggle — Windows-only, applies to both movement modes (#549) ─────────
    /// <summary>Whether the "Don't use Windows Ink" toggle applies: any mode on Windows. Off-Windows there
    /// is no Windows Ink (OTD's native output is already used), so the toggle is hidden.</summary>
    public bool CanDisableWindowsInk => OperatingSystem.IsWindows();

    /// <summary>On → swap the current mode's Windows-Ink variant for OTD's plain (native) output, so the pen
    /// behaves like a mouse at the cost of pressure and tilt. Orthogonal to Absolute/Relative — it applies
    /// to whichever direction is active (#549). Reads back from the profile in
    /// <see cref="RefreshFromProfile"/> (guarded); only a real user toggle applies a mode change.</summary>
    [ObservableProperty] private bool _disableWindowsInk;

    /// <summary>True when the pen presses like a mouse: on Windows, any mode that is not Windows Ink. That
    /// output takes no pressure and no tilt (OTD's native Windows pointer has no handler for either), so the
    /// Disable pressure and Disable tilt toggles change nothing and the pressure curve has no effect. The pen
    /// page greys the toggles out and the pressure tab says so, instead of showing controls that do nothing.</summary>
    public bool PressesLikeMouse => DisableWindowsInk;

    /// <summary>The Disable pressure / Disable tilt toggles can change something only when pressure and tilt
    /// reach the pointer, i.e. when the pen does not press like a mouse.</summary>
    public bool PressureAndTiltAvailable => !DisableWindowsInk;

    partial void OnDisableWindowsInkChanged(bool value)
    {
        OnPropertyChanged(nameof(PressesLikeMouse));
        OnPropertyChanged(nameof(PressureAndTiltAvailable));
        OnPropertyChanged(nameof(PressureDisabledNote));
        OnPropertyChanged(nameof(SelectedPressMode));
        if (_skipOutputModeChange || !OperatingSystem.IsWindows()) return;
        _ = SetOutputMode(ModePath(IsAbsoluteOutputMode, value));
    }

    /// <summary>User picked a Press mode: "pen" = Windows Ink (pressure + tilt) or "mouse" = OTD's plain
    /// output. Command-driven and display-only for the same reason as <see cref="SelectMovementCommand"/> —
    /// two grouped RadioButtons TwoWay-bound to <see cref="DisableWindowsInk"/> would fight on reload.</summary>
    [RelayCommand]
    private void SelectPressMode(string mode)
    {
        bool wantDisable = mode == "mouse";
        if (DisableWindowsInk == wantDisable) return; // no-op if already there
        DisableWindowsInk = wantDisable; // OnDisableWindowsInkChanged applies the mode change
    }

    public TabletDetailViewModel(Profile profile, Settings? settings,
        Func<Settings, Task<SettingsApplyOutcome>>? applyAction = null,
        Func<Task<(Settings? Settings, Profile? Profile)>>? refreshAction = null,
        (float Width, float Height)? tabletDigitizer = null,
        IDaemonDebugSession? penInput = null,
        Func<bool>? isDetected = null,
        IDeviceData? deviceData = null,
        Func<Task>? forgetAction = null,
        Func<CalibrationOptions, Task>? onCalibrate = null,
        Func<AuxBinding, string, BindingEditorOptions, Task<AuxBinding?>>? editBinding = null,
        Action? openConfigsPage = null)
    {
        _profile = profile;
        _settings = settings;
        // The profile has to be a live reference inside the settings this editor will submit; edits go to
        // the first and are sent via the second. AdoptProfile has asserted this since #124 — the
        // constructor did not, which is how a caller pairing a profile with a different copy of the
        // settings went unnoticed until it was reviewed.
        Debug.Assert(settings == null || settings.Profiles.Contains(profile),
            "The profile must be a reference inside the settings the editor will submit.");
        _applyAction = applyAction;
        _editBinding = editBinding;
        _refreshAction = refreshAction;
        _isDetectedProbe = isDetected;
        _tabletDigitizer = tabletDigitizer;
        _deviceData = deviceData;
        _forgetAction = forgetAction;
        _onCalibrate = onCalibrate;
        _openConfigsPage = openConfigsPage;

        if (penInput != null)
        {
            _penInput = new DaemonPenInputSource(penInput, AcceptDeviceReportForThisTablet);
            _penInput.Sample += OnPenSample;
            _penInput.AuxButtons += OnAuxButtons;
            _penInput.WheelButtons += OnWheelButtons;
            _penInput.WheelPositions += OnWheelPositions;
            _penInput.WheelDeltas += OnWheelDeltas;
        }

        // Live-refresh the detection banner + tablet-dependent actions as tablets connect/disconnect
        // while this view is open (#177, via the session's DataLoaded after a TabletsChanged push #170).
        if (_deviceData != null)
        {
            _deviceData.DataLoaded += RefreshDetectionStatus;
            _deviceData.DataLoaded += RefreshConfigOverride;   // config dir + files arrive/change on reload (#467)
        }

        // Show/hide the developer-only Filters/JSON tabs live as their Developer-tab toggles change.
        DeveloperSettings.Instance.PropertyChanged += OnDeveloperSettingsChanged;
        UnitsSettings.Changed += OnUnitsChanged;

        TabletName = profile.Tablet ?? "Unknown Tablet";
        HasAreaMapping = profile.AbsoluteModeSettings != null;

        Displays = DisplayEnumerator.Enumerate();
        LoadAuxEnabledState();
        LoadWheelEnabledState();
        RefreshFromProfile();
        RefreshDetectionStatus();
        RefreshConfigOverride();
        // Highlight the display the tablet is currently mapped to (else the primary). Suppress auto-apply
        // for this initial, programmatic selection so opening the page doesn't re-apply the mapping.
        _suppressMappingApply = true;
        SelectedDisplayNumber = DefaultSelectedDisplay();
        _suppressMappingApply = false;
    }

    /// <summary>Show the JSON tab — the raw settings JSON, hidden unless enabled on Advanced → Developer.</summary>
    public bool ShowJsonTab => DeveloperSettings.Instance.ShowJsonTab;
    /// <summary>Show the "Cut below input minimum" dead-zone checkbox in Pressure Dynamics — hidden unless
    /// re-enabled on the Developer tab (#569).</summary>
    public bool ShowCutBelowMinimum => DeveloperSettings.Instance.ShowCutBelowMinimum;

    private void OnDeveloperSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeveloperSettings.ShowJsonTab)) OnPropertyChanged(nameof(ShowJsonTab));
        else if (e.PropertyName == nameof(DeveloperSettings.ShowCutBelowMinimum)) OnPropertyChanged(nameof(ShowCutBelowMinimum));
    }

    // Parameterless constructor for design-time
    public TabletDetailViewModel()
    {
        _profile = new Profile
        {
            Tablet = "Design Tablet",
            OutputMode = new PluginSettingStore(typeof(OpenTabletDriver.Desktop.Output.AbsoluteMode)),
        };
        TabletName = "Design Tablet";
        Displays = [];
    }

    private static string? GetPluginFriendlyName(string? path) =>
        path == null ? null : AppInfo.PluginManager.GetFriendlyName(path);

    private static string GetBindingName(PluginSettingStore? store) =>
        PenSwitchBinding.GetBindingLabel(store, GetPluginFriendlyName);

    /// <summary>Set when an in-page Refresh finds this tablet's profile gone (unplugged/removed since
    /// it was opened); surfaced as a header warning. Cleared on a successful refresh.
    /// (#124 / Cursor review on #125)</summary>
    [ObservableProperty] private string? _refreshWarning;

    // --- Tablet detected/connected banner (#132) ---

    /// <summary>True when this tablet is the currently-connected one (green check vs. amber warning).</summary>
    [ObservableProperty] private bool _isTabletDetected;
    /// <summary>Short detection status for the header chip ("Detected" / "Not detected").</summary>
    [ObservableProperty] private string _detectionText = "";
    /// <summary>Longer detail shown under the header when the tablet isn't detected (empty when it is).</summary>
    [ObservableProperty] private string _detectionDetail = "";

    /// <summary>Whether this view draws its own header (name + status chip + Refresh/Forget). The TABLET
    /// page host (#542) sets this false because it owns the switcher-dropdown header and mirrors the
    /// status/actions there; standalone uses (e.g. the focused Pen Dynamics dialog) keep it true.</summary>
    [ObservableProperty] private bool _showHeader = true;

    partial void OnIsTabletDetectedChanged(bool value)
    {
        // Tablet-dependent actions follow the live detection state (#177).
        OnPropertyChanged(nameof(CanRunCalibration));
        OnPropertyChanged(nameof(ShowConnectToCalibrateHint));
        OnPropertyChanged(nameof(ShowMapToCalibrateHint));
        NotifyCalibrationLayout();
    }

    /// <summary>Re-evaluate the detection banner + tablet-dependent actions from the current session
    /// state. Called on open, on manual Refresh, and live whenever the daemon reports a tablet
    /// add/remove while the page stays open (#177, driven by the #170 TabletsChanged signal).</summary>
    public void RefreshDetectionStatus()
    {
        IsTabletDetected = _isDetectedProbe?.Invoke() ?? false;
        DetectionText = IsTabletDetected ? "Detected" : "Not detected";
        DetectionDetail = IsTabletDetected ? "" : "Not currently detected — showing this tablet's saved settings.";
        // Detection changing is exactly when the digitizer specs (dis)appear, so recompute the active
        // area too. This self-heals "Active-area details aren't available" on reconnect — no restart.
        RefreshTabletArea();
        RefreshAbout(); // the ABOUT facts come from the same specs, so recover them on reconnect too
    }

    /// <summary>Rebuild the ABOUT tab's fact lists from the tablet's live specs (empty when not detected).</summary>
    private void RefreshAbout()
    {
        var info = _deviceData != null ? TabletAboutInfo.From(_deviceData.Tablets, TabletName) : null;
        TabletFacts = info != null ? TabletAboutFacts.BuildFacts(info) : System.Array.Empty<TabletFact>();
        ActiveAreaFacts = info != null ? TabletAboutFacts.BuildActiveAreaFacts(info, UnitsSettings.Current) : System.Array.Empty<TabletFact>();
        TabletFeatures = info != null ? TabletAboutFacts.BuildFeatures(info) : System.Array.Empty<TabletFact>();
        SetAboutDiagram(info);
    }

    // ── ABOUT tab's active-area diagram ─────────────────────────────────────────────────────────────
    // A to-scale rectangle of the tablet's active area, with its width, height and diagonal called out.
    // The numbers are already in the fact list above; the point of the drawing is the SHAPE — how square
    // or how wide a tablet is reads instantly here and not at all from "224 × 148 mm".

    /// <summary>Longest edge of the drawing, in DIPs. The rectangle is scaled to fit this box on its longer
    /// side, so a wide tablet and a squarer one are drawn at comparable visual weight.</summary>
    private const double AboutDiagramMax = 232;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAboutDiagram))]
    private double _aboutDiagramWidth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AboutDiagramDiagonal))]
    private double _aboutDiagramHeight;

    /// <summary>The corner-to-corner line, built here rather than in the view: a Geometry bound straight to
    /// Path.Data is an ordinary property binding, whereas binding a Point into a nested LineGeometry relies
    /// on a non-visual element inheriting DataContext.</summary>
    public Avalonia.Media.Geometry? AboutDiagramDiagonal => HasAboutDiagram
        ? new Avalonia.Media.LineGeometry(new Avalonia.Point(0, AboutDiagramHeight),
                                          new Avalonia.Point(AboutDiagramWidth, 0))
        : null;

    [ObservableProperty] private string _aboutDiagramWidthLabel = string.Empty;
    [ObservableProperty] private string _aboutDiagramHeightLabel = string.Empty;
    [ObservableProperty] private string _aboutDiagramDiagonalLabel = string.Empty;

    /// <summary>Only drawn when the tablet is detected and reports a sane active area.</summary>
    public bool HasAboutDiagram => AboutDiagramWidth > 0;

    private void SetAboutDiagram(TabletAboutInfo? a)
    {
        if (a is null || a.WidthMm <= 0 || a.HeightMm <= 0)
        {
            AboutDiagramWidth = 0;
            AboutDiagramHeight = 0;
            return;
        }

        // Scale on the longer edge so the rectangle always fills the box in one direction.
        double scale = AboutDiagramMax / System.Math.Max(a.WidthMm, a.HeightMm);
        AboutDiagramWidth = System.Math.Round(a.WidthMm * scale);
        AboutDiagramHeight = System.Math.Round(a.HeightMm * scale);

        double diag = System.Math.Sqrt(a.WidthMm * a.WidthMm + a.HeightMm * a.HeightMm);
        var units = UnitsSettings.Current;
        AboutDiagramWidthLabel = TabletAboutInfo.FormatLength(a.WidthMm, units);
        AboutDiagramHeightLabel = TabletAboutInfo.FormatLength(a.HeightMm, units);
        AboutDiagramDiagonalLabel = TabletAboutInfo.FormatLength(diag, units);
    }

    /// <summary>The tablet's core spec read-out for the ABOUT tab's SPECIFICATIONS card (identity + active
    /// area size / diagonal / aspect ratio). Each row is included only when known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTabletFacts))]
    private IReadOnlyList<TabletFact> _tabletFacts = System.Array.Empty<TabletFact>();

    public bool HasTabletFacts => TabletFacts.Count > 0;

    /// <summary>The active area's measurements — size, diagonal, aspect ratio. Its own list so the ABOUT
    /// tab can group them under ACTIVE AREA with the drawing, rather than trailing the model's identity.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveAreaFacts))]
    private IReadOnlyList<TabletFact> _activeAreaFacts = System.Array.Empty<TabletFact>();

    public bool HasActiveAreaFacts => ActiveAreaFacts.Count > 0;

    /// <summary>The tablet's capability read-out for the ABOUT tab's FEATURES card — everything after the
    /// active-area aspect ratio (resolution, pressure, buttons, wheels/strips, touch, USB id).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTabletFeatures))]
    private IReadOnlyList<TabletFact> _tabletFeatures = System.Array.Empty<TabletFact>();

    public bool HasTabletFeatures => TabletFeatures.Count > 0;


    // --- Config-override notice (#467): mirror the Home "Needs attention" card on the ABOUT tab, so the
    // use of a custom config that shadows OTD's built-in is visible right where the tablet is inspected. ---

    /// <summary>This tablet is driven by a user config file that overrides OTD's vetted built-in of the
    /// same name — shows an attention card on the ABOUT tab (#467).</summary>
    [ObservableProperty] private bool _isConfigOverride;

    private void RefreshConfigOverride()
    {
        IsConfigOverride = _deviceData != null
            && !string.IsNullOrEmpty(TabletName)
            && TabletConfigInspector.OverriddenBaseNames(_deviceData.ConfigurationDirectory).Contains(TabletName);
    }

    /// <summary>Open the CONFIGS page to review/remove the override (the card's Review button).</summary>
    [RelayCommand]
    private void ReviewConfig() => _openConfigsPage?.Invoke();

    [RelayCommand]
    private async Task Refresh()
    {
        if (_refreshAction == null) return;
        var (settings, profile) = await _refreshAction();
        if (profile == null)
        {
            // The tablet/profile is gone (unplugged or removed since it was opened). Keep showing the
            // last-known data rather than blanking it, but warn it may be stale.
            RefreshWarning = "This tablet is no longer detected — showing the last known settings.";
            RefreshDetectionStatus();
            return;
        }

        if (settings == null) { RefreshDetectionStatus(); return; }
        if (_unsubmitted == DraftGroup.None) AdoptProfile(settings, profile);
    }

    private void AdoptProfile(Settings settings, Profile profile)
    {
        NoteDraftEdit();
        _settings = settings;
        _profile = profile;
        RefreshWarning = null;
        RefreshFromProfile();
        _suppressMappingApply = true;
        SelectedDisplayNumber = DefaultSelectedDisplay();
        _suppressMappingApply = false;
        // The display toggle may have moved the mapping to All displays, which leaves no display selected.
        OnPropertyChanged(nameof(DisplayToggleCurrentStop));
        RefreshDetectionStatus();
    }

    public void ReconcileExternalChange(Settings? settings, Profile? profile)
    {
        if (settings is null || profile is null || _unsubmitted != DraftGroup.None) return;
        if (ProfileFingerprint.Compute(profile) != ProfileFingerprint.Compute(_profile))
            AdoptProfile(settings, profile);
    }

    /// <summary>Drop pending input after explicit reload or a connection boundary.</summary>
    public void ResetPendingEdits()
    {
        NoteDraftEdit();
        _unsubmitted = DraftGroup.None;
        _persistDebounce.CancelPending();
        _hoverPersistDebounce.CancelPending();
        _sizeDebounce.CancelPending();
        _wheelThresholdDebounce.CancelPending();
        _pendingThresholds.Clear();
        _sizeEditPending = false;
        RefreshFromProfile();
    }

    public bool HasPendingEdits => _unsubmitted != DraftGroup.None;

    /// <summary>Save flushes every input group before persisting the shared workspace.</summary>
    public async Task FlushPendingEditsAsync()
    {
        await _persistDebounce.FlushAsync();
        await _hoverPersistDebounce.FlushAsync();
        await _sizeDebounce.FlushAsync();
        await _wheelThresholdDebounce.FlushAsync();
    }

    private async Task ApplySettingsChange(Action<Profile> modify)
    {
        if (_applyAction == null || _settings == null) return;
        var draft = NoteDraftEdit();
        modify(_profile);
        var outcome = await SubmitAsync(_settings);
        if (draft != _draftGeneration || _unsubmitted != DraftGroup.None) return;
        if (!TakeOutcome(outcome, draft)) RefreshFromProfile();
    }

    private Task<SettingsApplyOutcome> SubmitAsync(Settings settings) => _applyAction!(settings);

    private bool TakeOutcome(SettingsApplyOutcome outcome, int draft) => TryAdoptApplied(outcome, draft);

    private bool TryAdoptApplied(SettingsApplyOutcome outcome, int draft)
    {
        if (draft != _draftGeneration || _unsubmitted != DraftGroup.None || !outcome.IsLive
            || outcome.Prepared is not { } prepared) return false;
        var applied = prepared.Settings.Profiles.FirstOrDefault(p => p.Tablet == _profile.Tablet);
        if (applied is null) return false;
        _settings = prepared.Settings;
        _profile = applied;
        RefreshFromProfile();
        return true;
    }

    /// <summary>Remove this tablet's saved profile. Forget now lives on the Home tablet cards (#575);
    /// this command + <c>_forgetAction</c> stay wired for a future non-dynamics tray dialog, but no view
    /// currently binds it.</summary>
    [RelayCommand]
    private async Task Forget()
    {
        if (_forgetAction != null) await _forgetAction();
    }

    // ── Pen input toggles (#469): per-profile BindingSettings flags applied on change ────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PressureDisabledNote))]
    [NotifyPropertyChangedFor(nameof(PressureEnabled))]
    private bool _disablePressure;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TiltEnabled))]
    private bool _disableTilt;
    [ObservableProperty] private bool _dragBindingsEnabled;
    private bool _skipPenInputPersist;

    /// <summary>Shown on the Pressure Dynamics tab when pressure is disabled — the curve then has no
    /// effect, because the output stage drops pressure entirely (#469).</summary>
    public bool PressureDisabledNote => DisablePressure && !DisableWindowsInk; // a mouse-like pen has its own, stronger note

    partial void OnDisablePressureChanged(bool value)
    {
        if (_skipPenInputPersist) return;
        _ = ApplySettingsChange(p => p.BindingSettings.DisablePressure = value);
    }

    /// <summary>The pressure tab's Enabled choice: the other side of <see cref="DisablePressure"/>.</summary>
    public bool PressureEnabled => !DisablePressure;

    // The pressure tab's two segments; always executable, for the reason given on the tilt ones.
    [RelayCommand] private void TurnPressureOn() => DisablePressure = false;
    [RelayCommand] private void TurnPressureOff() => DisablePressure = true;

    partial void OnDisableTiltChanged(bool value)
    {
        if (_skipPenInputPersist) return;
        _ = ApplySettingsChange(p => p.BindingSettings.DisableTilt = value);
    }

    /// <summary>The tilt tab's Enabled choice: the other side of <see cref="DisableTilt"/>.</summary>
    public bool TiltEnabled => !DisableTilt;

    // The tilt tab's two segments. Always executable, so the lit one is never drawn greyed out (see PenSwitchCard).
    [RelayCommand] private void TurnTiltOn() => DisableTilt = false;
    [RelayCommand] private void TurnTiltOff() => DisableTilt = true;

    partial void OnDragBindingsEnabledChanged(bool value)
    {
        if (_skipPenInputPersist) return;
        _ = ApplySettingsChange(p => p.BindingSettings.EnableDragBindings = value);
    }

    /// <summary>Disable the pen tip by clearing its binding — OTD has no "disable tip" flag; the tip is
    /// a binding (<c>BindingSettings.TipButton</c>), so "off" means no binding (#493). The tip card's Default
    /// action writes the Adaptive (Tip) binding back; the binding that was there before is not kept, since
    /// "Default action" has to mean the default.</summary>
    private Task DisablePenTipAsync() =>
        _applyAction == null ? Task.CompletedTask : ApplySettingsChange(p => p.BindingSettings.TipButton = null);

    /// <summary>Disable the eraser the same way: no binding. Its Default action writes Adaptive (Eraser) back.</summary>
    private Task DisablePenEraserAsync() =>
        _applyAction == null ? Task.CompletedTask : ApplySettingsChange(p => p.BindingSettings.EraserButton = null);

    private void RefreshFromProfile()
    {
        // Output mode
        OutputModePath = _profile.OutputMode?.Path ?? "Not set";
        OutputModeShort = OutputModePath.Split('.').LastOrDefault() ?? OutputModePath;

        // Either pen-output method counts: Windows Pen Pointer sends pressure and tilt just as Windows Ink does.
        var isWinInk = PenOutput.IsPenOutput(OutputModePath);

        _skipOutputModeChange = true;
        // Detect the movement direction from the mode-path name, so OTD's NATIVE modes
        // (OpenTabletDriver.Desktop.Output.AbsoluteMode/RelativeMode) are recognised as well as the
        // WinInk modes — both carry the word "Absolute"/"Relative" (#140). For a WinInk path this is the
        // same result the old exact-match gave, so Windows behaviour is unchanged.
        // Windows Pen Pointer's type name carries neither word, but it is absolute; PenOutput knows that.
        IsAbsoluteOutputMode = PenOutput.IsAbsoluteMode(OutputModePath);
        IsRelativeOutputMode = PenOutput.IsRelativeMode(OutputModePath);
        // "Don't use Windows Ink" is on whenever a Windows tablet is on a non-WinInk mode — either
        // direction (#549).
        DisableWindowsInk = OperatingSystem.IsWindows() && !isWinInk;
        _skipOutputModeChange = false;
        OnPropertyChanged(nameof(CanChoosePressMode));
        OnPropertyChanged(nameof(OutputModeFixText));
        OnPropertyChanged(nameof(PenMethod));
        OnPropertyChanged(nameof(SelectedPenMethod));
        OnPropertyChanged(nameof(PenMethodNote));
        OnPropertyChanged(nameof(HasPenMethodNote));

        // "Fix output mode → pen mode" is a Windows-only remediation. Off-Windows the native mode is the
        // correct output, so there's nothing to fix. On Windows it's fixable when the mode isn't already a
        // pen mode — UNLESS the user deliberately opted out via "Presses like a mouse", in which case
        // nagging them to undo it would be wrong (#549).
        CanFixOutputMode = OperatingSystem.IsWindows() && !isWinInk && _applyAction != null
            && !WinInkAutoOptOut.IsOptedOut(_profile.Tablet);

        // Bindings — pen switches (tip, eraser, barrel buttons)
        var bindings = _profile.BindingSettings;
        RefreshPenSwitchRows();

        // Pen input toggles (#469) — load without re-persisting.
        _skipPenInputPersist = true;
        DisablePressure = bindings.DisablePressure;
        DisableTilt = bindings.DisableTilt;
        DragBindingsEnabled = bindings.EnableDragBindings;
        _skipPenInputPersist = false;
        OnPropertyChanged(nameof(PressureDisabledNote));

        // ExpressKeys — editable single-key bindings. While mapping is suspended we show the stashed
        // bindings (greyed) so the user still sees what will come back.
        var auxStores = EffectiveAuxStores();
        AuxButtonCount = auxStores.Count.ToString();
        var canEditAux = _applyAction != null && AuxButtonsEnabled;

        var newAuxButtons = new List<ButtonBinding>();
        for (int i = 0; i < auxStores.Count; i++)
        {
            var store = auxStores[i];
            var binding = AuxKeyBinding.ReadBinding(store); // null = a binding this editor can't model
            newAuxButtons.Add(new ButtonBinding(
                index: i + 1,
                binding: binding ?? AuxBinding.Unbound,
                isOtherBinding: binding == null,
                otherLabel: binding == null ? GetBindingName(store) : "",
                canEdit: canEditAux,
                applyBinding: ApplyAuxBindingAsync,
                editBinding: AuxEditBinding,
                outputIsWindowsInk: IsWindowsInkOutput,
                otherHazard: binding == null ? BindingSafety.Assess(store, TabletPenOutput) : BindingHazard.None,
                outputIsPenPointer: IsPenPointerOutput));
        }
        AuxButtons = newAuxButtons;
        NoAuxButtons = newAuxButtons.Count == 0;
        ShowAuxControls = newAuxButtons.Count > 0 && _applyAction != null;

        // Wheel bindings — rotation (CW/CCW) + wheel buttons + thresholds per wheel.
        RefreshWheels();

        // Filters + raw JSON view (also refreshed after a dynamics toggle/edit persists, so the
        // JSON tab reflects the DynamicsFilter's enabled state without a manual Refresh).
        UpdateRawJson();

        // Active-area diagram (full + effective area + mapped display).
        RefreshTabletArea();

        // Pen dynamics — curve + smoothing (load without triggering a persist)
        var pc = PressureCurveProfile.Read(_settings, _profile.Tablet ?? "");
        var dynamics = pc?.Dynamics ?? PenDynamicsSettings.Default;
        _skipCurvePersist = true;
        Curve = dynamics.Curve;
        // Clamp both to their slider ceilings (#487, #496) so a profile saved with a heavier value (or one
        // set by another tool) reads back within the usable range.
        PressureSmoothing = Math.Min(dynamics.PressureSmoothing, PenSmoothing.MaxPressureSmoothingAmount);
        PositionSmoothing = Math.Min(dynamics.PositionSmoothing, PenSmoothing.MaxPositionSmoothingAmount);
        // Order is no longer user-configurable (#558): pressure smoothing always runs after the curve.
        SmoothAfterCurve = true;
        _skipCurvePersist = false;
        CanEditPressure = _applyAction != null;
        NotifyDynamicsStatus();

        // Hover limit (#188) — load without triggering a persist.
        var hover = HoverProfile.Read(_settings, _profile.Tablet ?? "");
        _skipHoverPersist = true;
        MaxHoverDistance = hover?.MaxHoverDistance ?? DefaultMaxHoverDistance;
        HoverLimitEnabled = hover?.Enabled ?? false;
        NearProximityOnly = hover?.NearProximityOnly ?? false;
        _skipHoverPersist = false;
        CanEditHover = _applyAction != null;

        RefreshCalibrationStatus();
    }

    /// <summary>Recomputes the raw-JSON view from the current <see cref="_profile"/>. Called on a full refresh and
    /// again after a dynamics edit persists, so the JSON tab tracks it without a manual Refresh. (The filters have
    /// their own tab, on the Advanced page, and read the saved profiles themselves, #1049.)</summary>
    private void UpdateRawJson() =>
        RawJson = JsonConvert.SerializeObject(_profile, Formatting.Indented);

    /// <summary>The line above the Fix button, naming the pen mode the fix uses.</summary>
    public string OutputModeFixText =>
        $"Pressure and tilt need the {PenOutput.PluginName(TabletBackend)} output mode";

    /// <summary>Puts the tablet on the absolute mode of its pen-output method: the one its mode belongs to,
    /// otherwise the default, Windows Ink (docs/design/per-tablet-pen-output.md).</summary>
    [RelayCommand]
    private async Task FixOutputMode()
    {
        await SetOutputMode(PenOutput.AbsoluteModePath(TabletBackend));
    }

    // ── About › output: the tablet's own pen-output method (docs/design/per-tablet-pen-output.md) ────────

    public ChoiceOption[] PenMethodOptions { get; } =
    [
        new("winink", "Windows Ink (VMulti)", "The proven method. Needs the VMulti driver."),
        new("penpointer", "Windows Pen Pointer",
            "Needs no driver, but is newer. Absolute only, and pen buttons set to a mouse click or scroll don't work."),
    ];

    /// <summary>The method this tablet is on, or null when it is on no pen mode (no pressure or tilt).</summary>
    public PenOutputBackend? PenMethod => PenOutput.BackendOf(OutputModePath);

    /// <summary>The output dropdown's selection: derived from the profile, and the setter forwards a real
    /// pick to <see cref="SelectPenMethodCommand"/>, as <see cref="SelectedMovement"/> does.</summary>
    public ChoiceOption? SelectedPenMethod
    {
        get => PenMethod switch
        {
            PenOutputBackend.VMultiWindowsInk => PenMethodOptions[0],
            PenOutputBackend.PenPointer => PenMethodOptions[1],
            _ => null,
        };
        set
        {
            if (value == null) return;
            SelectPenMethodCommand.Execute(value.Key);
            OnPropertyChanged(); // snap back if the pick did not apply
        }
    }

    /// <summary>What the output section says under the dropdown: why Windows Pen Pointer can't be chosen,
    /// or that the tablet is on no pen mode. Empty when there is nothing to say.</summary>
    public string PenMethodNote =>
        PenMethodNoteFor(PenMethod, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported);

    public bool HasPenMethodNote => PenMethodNote.Length > 0;

    /// <summary>The rule behind <see cref="PenMethodNote"/>, pure so it can be tested.</summary>
    internal static string PenMethodNoteFor(PenOutputBackend? method, bool relative, bool? penPointerSupported)
    {
        if (method == null)
            return "This tablet is on no pen mode, so it has no pressure or tilt. Choose a method to turn them on.";
        if (method == PenOutputBackend.VMultiWindowsInk && penPointerSupported == false)
            return "This version of Windows can't run Windows Pen Pointer.";
        if (method == PenOutputBackend.VMultiWindowsInk && relative)
            return "Windows Pen Pointer has no relative mode. Set Movement to Normal on the Pen page to use it.";
        return "";
    }

    /// <summary>Whether a pick of <paramref name="target"/> can apply: Windows Pen Pointer needs a Windows
    /// that may run it (unknown is allowed, as auto-setup allows it) and an absolute tablet.</summary>
    internal static bool CanSwitchPenMethod(PenOutputBackend target, bool relative, bool? penPointerSupported) =>
        target != PenOutputBackend.PenPointer || (!relative && penPointerSupported != false);

    /// <summary>User picked a method in About › output. Keeps the movement direction; turns pen mode on when
    /// the tablet was on none. Never re-applies the method it is already on.</summary>
    [RelayCommand]
    private async Task SelectPenMethod(string key)
    {
        var target = key == "penpointer" ? PenOutputBackend.PenPointer : PenOutputBackend.VMultiWindowsInk;
        if (PenMethod == target) return;
        if (!CanSwitchPenMethod(target, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported)) return;
        await SetOutputMode(ModePath(!IsRelativeOutputMode, disablePenOutput: false, target));
    }

    /// <summary>Map the tablet to the currently-selected display. Called automatically when the user picks
    /// a display in the diagram (there's no separate Apply button — the pick applies immediately).</summary>
    private async Task ApplyDisplayAsync()
    {
        var display = Displays.FirstOrDefault(d => d.Number == SelectedDisplayNumber);
        if (_applyAction == null || _settings == null || display == null) return;

        // Same mapping the tray's "Switch display" uses — aspect-locked, full-monitor (#187).
        await ApplySettingsChange(p => DisplayMappingApplier.ApplyToProfile(p, _tabletDigitizer, display, Displays));
    }

    /// <summary>Re-read the connected monitors from Windows (manual Refresh or a live display change).</summary>
    [RelayCommand]
    private void RefreshDisplays()
    {
        var keep = SelectedDisplayNumber;
        Displays = DisplayEnumerator.Enumerate();
        // A display hot-plug moves the selection programmatically — suppress auto-apply so re-enumerating
        // monitors never silently remaps the tablet.
        _suppressMappingApply = true;
        SelectedDisplayNumber =
            (keep != null && Displays.Any(d => d.Number == keep)) ? keep
            : DefaultSelectedDisplay();
        _suppressMappingApply = false;
        RefreshTabletArea(); // displays changed → recompute the mapped-display side of the diagram
    }

    [RelayCommand]
    private void OpenDisplaySettings()
    {
        Services.PlatformShell.OpenDisplaySettings();
    }

    /// <summary>The display the profile is currently mapped to (full-monitor match), or null.</summary>
    private int? CurrentlyMappedNumber() => DisplayMappingApplier.CurrentlyMapped(_profile, Displays)?.Number;

    /// <summary>The display to pre-select in the picker. A clean mapping selects its monitor; a custom /
    /// off-screen mapping selects nothing (so the diagram doesn't fake a clean pick — the warning guides
    /// the user to choose); no mapping falls back to the primary as a sensible starting point.</summary>
    private int? DefaultSelectedDisplay() => DisplayMappingApplier.ClassifyMapping(_profile, Displays) switch
    {
        DisplayMappingValidity.Clean => CurrentlyMappedNumber(),
        DisplayMappingValidity.Custom or DisplayMappingValidity.OffScreen => null,
        _ => Displays.FirstOrDefault(d => d.IsPrimary)?.Number ?? Displays.FirstOrDefault()?.Number,
    };

    private void RefreshPenSwitchRows()
    {
        var bindings = _profile.BindingSettings;
        var canEdit = _applyAction != null;
        var outputIsWindowsInk = IsWindowsInkOutput;
        var outputIsPenPointer = IsPenPointerOutput;
        var tip = new PenSwitchRowViewModel(PenSwitchKind.Tip, 1, bindings.TipButton, canEdit, ApplyPenSwitchBindingAsync,
            DisablePenTipAsync);
        var eraser = new PenSwitchRowViewModel(PenSwitchKind.Eraser, 1, bindings.EraserButton, canEdit, ApplyPenSwitchBindingAsync,
            DisablePenEraserAsync);
        tip.IsFirst = true; // suppresses the leading divider in the merged card

        // Barrel buttons are the three choices of #1015 (Default action / Keyboard shortcut / Disabled).
        var buttons = new List<PenButtonRowViewModel>();
        for (int i = 0; i < bindings.PenButtons.Count; i++)
            buttons.Add(new PenButtonRowViewModel(i + 1, bindings.PenButtons[i], outputIsWindowsInk, canEdit,
                ApplyPenButtonAsync, _editBinding, bindings.PenButtons.Count, outputIsPenPointer));
        PenButtonRows = buttons;

        // Expose each switch by slot so the visual pen diagram can bind tip/eraser/buttons (#pen-switch-diagram).
        PenTipRow = tip;
        PenEraserRow = eraser;
        PenButton1Row = buttons.ElementAtOrDefault(0);
        PenButton2Row = buttons.ElementAtOrDefault(1);
        PenButton3Row = buttons.ElementAtOrDefault(2);
    }

    /// <summary>The binding editor for ExpressKeys and wheel rows, told what this tablet's output mode allows.
    /// Read when the editor opens, so a mode change since the row was built is not missed (#1015).</summary>
    private Func<AuxBinding, string, Task<AuxBinding?>>? AuxEditBinding => _editBinding == null
        ? null
        : (binding, title) => _editBinding(binding, title, new BindingEditorOptions(AllowMouseAndScroll: TabletPenOutput == null));

    private bool IsWindowsInkOutput => BindingSafety.IsWindowsInkOutput(_profile.OutputMode?.Path);
    private bool IsPenPointerOutput => PenOutput.IsPenPointer(_profile.OutputMode?.Path);
    /// <summary>The tablet's pen-output method from its saved mode, or null for a mouse-like mode.</summary>
    private PenOutputBackend? TabletPenOutput => PenOutput.BackendOf(_profile.OutputMode?.Path);

    private async Task ApplyPenSwitchBindingAsync(PenSwitchKind kind, int penButtonIndex, PluginSettingStore store)
    {
        await ApplySettingsChange(p =>
        {
            switch (kind)
            {
                case PenSwitchKind.Tip:
                    p.BindingSettings.TipButton = store;
                    break;
                case PenSwitchKind.Eraser:
                    p.BindingSettings.EraserButton = store;
                    break;
                case PenSwitchKind.PenButton:
                    if (penButtonIndex >= 1 && penButtonIndex <= p.BindingSettings.PenButtons.Count)
                        p.BindingSettings.PenButtons[penButtonIndex - 1] = store;
                    break;
            }
        });
    }

    /// <summary>Write a barrel button's binding. A null store is Disabled: OTD's own "nothing bound" is a null
    /// entry at the button's index, and ExpressKeys already unbind the same way.</summary>
    private async Task ApplyPenButtonAsync(int penButtonIndex, PluginSettingStore? store)
    {
        await ApplySettingsChange(p =>
        {
            if (penButtonIndex >= 1 && penButtonIndex <= p.BindingSettings.PenButtons.Count)
                p.BindingSettings.PenButtons[penButtonIndex - 1] = store!;
        });
    }

    // ── ExpressKeys (auxiliary buttons): key bindings, enable-all toggle, clear-all ──────────────
    private string AuxEnabledKey => $"AuxEnabled:{_profile.Tablet}";
    private string AuxBackupKey => $"AuxBackup:{_profile.Tablet}";

    /// <summary>Master switch (per tablet, persisted): when off, the buttons do nothing — their
    /// bindings are stashed and empty ones are written to the driver, restored when toggled on.</summary>
    [ObservableProperty] private bool _auxButtonsEnabled = true;
    /// <summary>Show the enable-all toggle + clear-all button (only when the tablet has aux buttons
    /// and this host can edit).</summary>
    [ObservableProperty] private bool _showAuxControls;
    private bool _suppressAuxEnabledApply;

    private void LoadAuxEnabledState()
    {
        _suppressAuxEnabledApply = true;
        AuxButtonsEnabled = AppSettings.Get(AuxEnabledKey) != "false"; // default enabled
        _suppressAuxEnabledApply = false;
    }

    /// <summary>The aux stores to display: the live profile when enabled, else the stash (so a
    /// suspended set is still visible) falling back to the profile.</summary>
    private PluginSettingStoreCollection EffectiveAuxStores()
    {
        if (!AuxButtonsEnabled)
        {
            var backup = AppSettings.Get(AuxBackupKey);
            if (!string.IsNullOrEmpty(backup))
            {
                try
                {
                    var restored = JsonConvert.DeserializeObject<PluginSettingStoreCollection>(backup);
                    if (restored != null) return restored;
                }
                catch { /* corrupt stash — fall back to the live (empty) profile */ }
            }
        }
        return _profile.BindingSettings.AuxButtons;
    }

    private async Task ApplyAuxBindingAsync(int buttonIndex, AuxBinding binding)
    {
        if (!AuxButtonsEnabled) return; // editing is locked while suspended
        var store = AuxKeyBinding.MakeBinding(binding); // null = unbound
        await ApplySettingsChange(p =>
        {
            var aux = p.BindingSettings.AuxButtons;
            if (buttonIndex >= 1 && buttonIndex <= aux.Count)
                aux[buttonIndex - 1] = store!;
        });
    }

    // ── Wheel tab: rotation bindings (CW/CCW), wheel buttons, thresholds, live flash ──
    // Reuses the ExpressKeys ButtonBinding editor — each rotation/button is a single OTD
    // PluginSettingStore, exactly what AuxKeyBinding.Read/MakeBinding handle.
    private string WheelEnabledKey => $"WheelEnabled:{_profile.Tablet}";
    private string WheelBackupKey => $"WheelBackup:{_profile.Tablet}";

    [ObservableProperty] private List<WheelEditor> _wheels = new();
    public bool HasWheels => Wheels.Count > 0;
    public bool NoWheels => Wheels.Count == 0;
    public bool ShowWheelControls => Wheels.Count > 0 && _applyAction != null;

    /// <summary>Master enable for all wheel bindings (stash/restore, like ExpressKeys).</summary>
    [ObservableProperty] private bool _wheelEnabled = true;
    private bool _suppressWheelEnabledApply;

    partial void OnWheelsChanged(List<WheelEditor> value)
    {
        OnPropertyChanged(nameof(HasWheels));
        OnPropertyChanged(nameof(NoWheels));
        OnPropertyChanged(nameof(ShowWheelControls));
    }

    private void LoadWheelEnabledState()
    {
        _suppressWheelEnabledApply = true;
        WheelEnabled = AppSettings.Get(WheelEnabledKey) != "false";
        _suppressWheelEnabledApply = false;
    }

    /// <summary>Live wheel bindings, or the stashed set while wheels are suspended (so the greyed
    /// editor still shows what will come back).</summary>
    private List<WheelBindingSettings> EffectiveWheelBindings()
    {
        if (!WheelEnabled)
        {
            var backup = AppSettings.Get(WheelBackupKey);
            if (!string.IsNullOrEmpty(backup))
            {
                try
                {
                    var restored = JsonConvert.DeserializeObject<List<WheelBindingSettings>>(backup);
                    if (restored != null) return restored;
                }
                catch { /* corrupt stash — fall through to live */ }
            }
        }
        return _profile.BindingSettings.WheelBindings;
    }

    private void RefreshWheels()
    {
        var wheels = EffectiveWheelBindings();
        var canEdit = _applyAction != null && WheelEnabled;
        var list = new List<WheelEditor>();
        bool multi = wheels.Count > 1;
        for (int w = 0; w < wheels.Count; w++)
        {
            var ws = wheels[w];
            int wi = w;
            // Physical rotation runs opposite to OTD's reported direction on tested rings (the Wacom
            // Intuos Pro ring's position increments counter-clockwise), so our "Clockwise" maps to
            // OTD's CounterClockwiseRotation and vice versa. WheelEditor's live flash is inverted to
            // match, and PersistThresholdsAsync swaps the threshold fields the same way.
            var cw = MakeWheelRow(wi, "Clockwise", ws.CounterClockwiseRotation, canEdit,
                (_, b) => ApplyWheelRotationAsync(wi, false, b));
            var ccw = MakeWheelRow(wi, "Counter-clockwise", ws.ClockwiseRotation, canEdit,
                (_, b) => ApplyWheelRotationAsync(wi, true, b));
            var buttons = new List<ButtonBinding>();
            for (int b = 0; b < ws.WheelButtons.Count; b++)
            {
                int bi = b;
                var label = ws.WheelButtons.Count > 1 ? $"Button {b + 1}" : "Wheel button";
                buttons.Add(MakeWheelRow(wi, label, ws.WheelButtons[b], canEdit,
                    (_, bind) => ApplyWheelButtonAsync(wi, bi, bind)));
            }
            list.Add(new WheelEditor(
                wheelIndex: wi,
                title: multi ? $"Wheel {w + 1}" : "Wheel",
                showTitle: multi,
                clockwise: cw, counterClockwise: ccw, buttons: buttons,
                clockwiseThreshold: ws.CounterClockwiseActivationThreshold,       // physical CW ↔ OTD CCW
                counterClockwiseThreshold: ws.ClockwiseActivationThreshold,
                stepSizeDegrees: ws.StepSize,
                applyThreshold: canEdit ? ApplyWheelThresholdAsync : null));
        }
        Wheels = list;
    }

    private ButtonBinding MakeWheelRow(int wheelIndex, string label, PluginSettingStore? store,
        bool canEdit, Func<int, AuxBinding, Task> apply)
    {
        var binding = AuxKeyBinding.ReadBinding(store); // null = a binding this editor can't model
        return new ButtonBinding(
            index: wheelIndex,
            binding: binding ?? AuxBinding.Unbound,
            isOtherBinding: binding == null,
            otherLabel: binding == null ? GetBindingName(store) : "",
            canEdit: canEdit,
            applyBinding: apply,
            label: label,
            editBinding: AuxEditBinding,
            outputIsWindowsInk: IsWindowsInkOutput,
            otherHazard: binding == null ? BindingSafety.Assess(store, TabletPenOutput) : BindingHazard.None,
            outputIsPenPointer: IsPenPointerOutput);
    }

    private Task ApplyWheelRotationAsync(int wheelIndex, bool clockwise, AuxBinding binding)
    {
        if (!WheelEnabled) return Task.CompletedTask;
        var store = AuxKeyBinding.MakeBinding(binding); // null = unbound
        return ApplySettingsChange(p =>
        {
            var wheels = p.BindingSettings.WheelBindings;
            if (wheelIndex < 0 || wheelIndex >= wheels.Count) return;
            if (clockwise) wheels[wheelIndex].ClockwiseRotation = store;
            else wheels[wheelIndex].CounterClockwiseRotation = store;
        });
    }

    private Task ApplyWheelButtonAsync(int wheelIndex, int buttonIndex, AuxBinding binding)
    {
        if (!WheelEnabled) return Task.CompletedTask;
        var store = AuxKeyBinding.MakeBinding(binding); // null = unbound
        return ApplySettingsChange(p =>
        {
            var wheels = p.BindingSettings.WheelBindings;
            if (wheelIndex < 0 || wheelIndex >= wheels.Count) return;
            var buttons = wheels[wheelIndex].WheelButtons;
            if (buttonIndex >= 0 && buttonIndex < buttons.Count) buttons[buttonIndex] = store!;
        });
    }

    // Thresholds change rapidly while a slider is dragged — debounce into one apply (and one rebuild)
    // so the slider isn't yanked out from under the drag.
    private readonly Dictionary<(int Wheel, bool Clockwise), double> _pendingThresholds = new();
    private readonly TrailingDebounce _wheelThresholdDebounce = new(350, "wheel threshold");

    private Task ApplyWheelThresholdAsync(int wheelIndex, bool clockwise, double degrees)
    {
        _pendingThresholds[(wheelIndex, clockwise)] = degrees;
        NoteDraftEdit(DraftGroup.WheelThreshold);
        _wheelThresholdDebounce.Schedule(PersistThresholdsAsync);
        return Task.CompletedTask;
    }

    private async Task PersistThresholdsAsync()
    {
        DraftSubmitted(DraftGroup.WheelThreshold);
        if (_pendingThresholds.Count == 0 || !WheelEnabled) return;
        var pending = new Dictionary<(int Wheel, bool Clockwise), double>(_pendingThresholds);
        _pendingThresholds.Clear();
        await ApplySettingsChange(p =>
        {
            var wheels = p.BindingSettings.WheelBindings;
            foreach (var (key, deg) in pending)
            {
                if (key.Wheel < 0 || key.Wheel >= wheels.Count) continue;
                // physical clockwise ↔ OTD CounterClockwise (see RefreshWheels)
                if (key.Clockwise) wheels[key.Wheel].CounterClockwiseActivationThreshold = (float)deg;
                else wheels[key.Wheel].ClockwiseActivationThreshold = (float)deg;
            }
        });
    }

    partial void OnWheelEnabledChanged(bool value)
    {
        if (_suppressWheelEnabledApply) return;
        _ = SetWheelEnabledAsync(value);
    }

    private async Task SetWheelEnabledAsync(bool enabled)
    {
        if (_applyAction == null) return;
        AppSettings.Set(WheelEnabledKey, enabled ? "true" : "false");
        if (!enabled)
        {
            // Suspend: stash the current bindings, then clear them so the wheel does nothing.
            AppSettings.Set(WheelBackupKey, JsonConvert.SerializeObject(_profile.BindingSettings.WheelBindings));
            await ApplySettingsChange(ClearWheels);
        }
        else
        {
            // Resume: restore the stashed rotation/button bindings (if any), then drop the stash.
            var backup = AppSettings.Get(WheelBackupKey);
            await ApplySettingsChange(p =>
            {
                if (string.IsNullOrEmpty(backup)) return;
                try
                {
                    var restored = JsonConvert.DeserializeObject<List<WheelBindingSettings>>(backup);
                    if (restored == null) return;
                    var wheels = p.BindingSettings.WheelBindings;
                    for (int i = 0; i < wheels.Count && i < restored.Count; i++)
                    {
                        wheels[i].ClockwiseRotation = restored[i].ClockwiseRotation;
                        wheels[i].CounterClockwiseRotation = restored[i].CounterClockwiseRotation;
                        var live = wheels[i].WheelButtons;
                        var saved = restored[i].WheelButtons;
                        for (int b = 0; b < live.Count && b < saved.Count; b++) live[b] = saved[b];
                    }
                }
                catch { /* corrupt stash — leave the (cleared) profile as-is */ }
            });
            AppSettings.Set(WheelBackupKey, "");
        }
    }

    // The "Clear all" button and its command are gone (#wheel-row-actions): every row clears itself now,
    // and a wheel has three rows at most. ClearWheels stays — the enable toggle's suspend path uses it to
    // empty the bindings after stashing them.
    private static void ClearWheels(Profile p)
    {
        foreach (var w in p.BindingSettings.WheelBindings)
        {
            w.ClockwiseRotation = null;
            w.CounterClockwiseRotation = null;
            for (int b = 0; b < w.WheelButtons.Count; b++) w.WheelButtons[b] = null!;
        }
    }

    // ── Live wheel feedback: flash the matching rotation row / light a pressed wheel button ──
    private void OnWheelButtons(bool[][] states)
    {
        for (int w = 0; w < Wheels.Count; w++)
        {
            var buttons = Wheels[w].Buttons;
            var wheelStates = w < states.Length ? states[w] : Array.Empty<bool>();
            for (int b = 0; b < buttons.Count; b++)
                buttons[b].IsPressed = b < wheelStates.Length && wheelStates[b];
        }
    }

    private void OnWheelPositions(uint?[] positions)
    {
        for (int w = 0; w < Wheels.Count && w < positions.Length; w++)
            Wheels[w].OnAbsolutePosition(positions[w]);
    }

    private void OnWheelDeltas(int[] deltas)
    {
        for (int w = 0; w < Wheels.Count && w < deltas.Length; w++)
            Wheels[w].OnRelativeDelta(deltas[w]);
    }

    partial void OnAuxButtonsEnabledChanged(bool value)
    {
        if (_suppressAuxEnabledApply) return;
        _ = SetAuxButtonsEnabledAsync(value);
    }

    private async Task SetAuxButtonsEnabledAsync(bool enabled)
    {
        if (_applyAction == null) return;
        AppSettings.Set(AuxEnabledKey, enabled ? "true" : "false");
        if (!enabled)
        {
            // Suspend: stash the current bindings, then write empty ones so the buttons do nothing.
            AppSettings.Set(AuxBackupKey, JsonConvert.SerializeObject(_profile.BindingSettings.AuxButtons));
            await ApplySettingsChange(ClearAux);
        }
        else
        {
            // Resume: restore the stash (if any), then drop it.
            var backup = AppSettings.Get(AuxBackupKey);
            await ApplySettingsChange(p =>
            {
                if (string.IsNullOrEmpty(backup)) return;
                try
                {
                    var restored = JsonConvert.DeserializeObject<PluginSettingStoreCollection>(backup);
                    if (restored != null)
                    {
                        var aux = p.BindingSettings.AuxButtons;
                        for (int i = 0; i < aux.Count && i < restored.Count; i++) aux[i] = restored[i];
                    }
                }
                catch { /* corrupt stash — leave the (empty) profile as-is */ }
            });
            AppSettings.Set(AuxBackupKey, "");
        }
    }

    // A "Clear all" command lived here, wiping every express-key binding and dropping the suspend stash
    // with it. It was one unconfirmed click from losing a dozen mappings with no way back, sitting beside
    // a toggle that keeps them — so the tab lost it (#aux-clear-all). Per-row Clear does the same job
    // deliberately. ClearAux itself stays: suspending the buttons still writes empty bindings.
    private static void ClearAux(Profile p)
    {
        var aux = p.BindingSettings.AuxButtons;
        for (int i = 0; i < aux.Count; i++) aux[i] = null!;
    }

    public string TabletName { get; }

    /// <summary>Brand line for the header — the first word of the name (e.g. "Wacom"), shown small above
    /// the model. Empty when the name is a single word, so the header shows the model alone.</summary>
    public string TabletBrand
    {
        get { var i = TabletName.IndexOf(' '); return i > 0 ? TabletName[..i] : ""; }
    }

    /// <summary>Model line for the header — everything after the first word (e.g. "PTK-670"), or the whole
    /// name when it's a single word.</summary>
    public string TabletModel
    {
        get { var i = TabletName.IndexOf(' '); return i > 0 ? TabletName[(i + 1)..].TrimStart() : TabletName; }
    }

    public bool HasTabletBrand => TabletBrand.Length > 0;

    [ObservableProperty] private string _outputModeShort = "";
    [ObservableProperty] private string _outputModePath = "";
    [ObservableProperty] private bool _canFixOutputMode;
    [ObservableProperty] private bool _isAbsoluteOutputMode;
    [ObservableProperty] private bool _isRelativeOutputMode;
    private bool _skipOutputModeChange;
    public bool HasAreaMapping { get; }

    // ── Display toggle tab ─────────────────────────────────────────────────────────────────────────
    // The stops the display toggle (the hotkey) steps through for this tablet, arranged on the tab by
    // dragging cards between the filmstrip and the tray of displays under it, or with the keyboard. Each
    // change is saved at once (an OTA preference, like the hotkeys), so Save/Revert are not involved.

    /// <summary>The stops in order, as numbers: a display's, or <see cref="DisplayToggleStops.AllDisplaysNumber"/>
    /// for All displays. Only stops that are connected now; see <see cref="DisplayToggleSettings.Stops"/>.</summary>
    public IReadOnlyList<int> DisplayToggleStopNumbers =>
        DisplayToggleSettings.Stops(TabletName, Displays).Select(s => s.Number).ToList();

    /// <summary>Put a stop at a place in the cycle, from the tray (adding it) or from the strip (moving it).</summary>
    [RelayCommand]
    private void PlaceDisplayToggleStop(DisplayTogglePlacement placement) =>
        SaveDisplayToggle(DisplayToggleStops.Place(DisplayToggleStopNumbers, DisplayToggleSettings.StopOrder(TabletName),
            placement.Stop, placement.Index));

    [RelayCommand]
    private void RemoveDisplayToggleStop(int stop) =>
        SaveDisplayToggle(DisplayToggleStops.Remove(DisplayToggleStopNumbers, DisplayToggleSettings.StopOrder(TabletName), stop));

    /// <summary>A tray card pressed: in the cycle, it comes out; not in it, it goes on the end.</summary>
    [RelayCommand]
    private void ToggleDisplayToggleStop(int stop)
    {
        var visible = DisplayToggleStopNumbers;
        if (visible.Contains(stop)) RemoveDisplayToggleStop(stop);
        else PlaceDisplayToggleStop(new DisplayTogglePlacement(stop, visible.Count));
    }

    [RelayCommand]
    private void ClearDisplayToggle() => SaveDisplayToggle([]);

    /// <summary>Back to the default: each connected display, in order, following displays as they come and go.</summary>
    [RelayCommand]
    private void ResetDisplayToggle()
    {
        DisplayToggleSettings.Reset(TabletName);
        OnDisplayToggleChanged();
    }

    private void SaveDisplayToggle(IReadOnlyList<int> stops)
    {
        DisplayToggleSettings.SetStopOrder(TabletName, stops);
        OnDisplayToggleChanged();
    }

    /// <summary>The cycle with the displays connected now, e.g. "Display 1 → Display 2 → Display 1": the
    /// filmstrip's accessible name. With one display, why there is nothing to arrange.</summary>
    public string DisplayToggleCycleText
    {
        get
        {
            if (Displays.Count < 2)
                return "Only one display is connected, so the display toggle has nowhere else to go. Connect another display to use it.";
            var stops = DisplayToggleSettings.Stops(TabletName, Displays);
            return stops.Count switch
            {
                0 => "The cycle is empty.",
                1 => $"{DisplayToggleStops.StopName(stops[0])} only.",
                _ => DisplayToggleStops.CycleText(stops),
            };
        }
    }

    /// <summary>Two or more displays, so there is something to arrange. With one, the page says why not.</summary>
    public bool DisplayToggleHasStops => Displays.Count >= 2;

    /// <summary>Every stop was taken out: the shortcut does nothing.</summary>
    public bool DisplayToggleIsEmpty => DisplayToggleHasStops && DisplayToggleStopNumbers.Count == 0;

    /// <summary>One stop: the shortcut maps the tablet there and leaves it there.</summary>
    public bool DisplayToggleHasOneStop => DisplayToggleHasStops && DisplayToggleStopNumbers.Count == 1;

    public string DisplayToggleOneStopText =>
        DisplayToggleSettings.Stops(TabletName, Displays) is [var only]
            ? $"One stop: the shortcut maps the tablet to {DisplayToggleStops.StopName(only)} and leaves it there. Add another display to make it toggle."
            : "";

    /// <summary>The stop the tablet is on now, for the filmstrip to mark: a display's number,
    /// <see cref="DisplayToggleStops.AllDisplaysNumber"/> for All displays, or null when the mapping is on
    /// none of the stops (a custom area, or All displays while the toggle doesn't stop there).</summary>
    /// <remarks>A single display comes from <see cref="SelectedDisplayNumber"/>, not the profile: picking one
    /// on the Mapping tab sets that first and writes the profile after an await, and the strip should move
    /// with the pick.</remarks>
    public int? DisplayToggleCurrentStop
    {
        get
        {
            if (SelectedDisplayNumber is { } n && Displays.Any(d => d.Number == n)) return n;
            if (Displays.Count >= 2 && DisplayToggleStopNumbers.Contains(DisplayToggleStops.AllDisplaysNumber)
                && DisplayMappingApplier.CurrentlyMapped(_profile, [DisplayToggleStops.AllDisplays(Displays)]) != null)
                return DisplayToggleStops.AllDisplaysNumber;
            return null;
        }
    }

    private void OnDisplayToggleChanged()
    {
        OnPropertyChanged(nameof(DisplayToggleStopNumbers));
        OnPropertyChanged(nameof(DisplayToggleCycleText));
        OnPropertyChanged(nameof(DisplayToggleIsEmpty));
        OnPropertyChanged(nameof(DisplayToggleHasOneStop));
        OnPropertyChanged(nameof(DisplayToggleOneStopText));
        OnPropertyChanged(nameof(DisplayToggleCurrentStop));
    }

    private void NotifyCalibrationDisplay()
    {
        OnPropertyChanged(nameof(CalibrationDisplay));
        OnPropertyChanged(nameof(CalibrationDisplayText));
        OnPropertyChanged(nameof(CanRunCalibration));
        OnPropertyChanged(nameof(ShowMapToCalibrateHint));
        NotifyCalibrationLayout();
    }

    partial void OnDisplaysChanged(IReadOnlyList<DisplayInfo> value)
    {
        NotifyCalibrationDisplay();
        OnPropertyChanged(nameof(DisplayToggleHasStops));
        OnDisplayToggleChanged();
    }

    /// <summary>A tab the page should open on, set by a health-issue "Fix" deep-link (e.g. Display Mapping
    /// for an off-screen mapping) so the fix lands on the tab that carries it rather than the default
    /// About tab. The view reads and clears it on attach; <see cref="TabRequested"/> also fires so a page
    /// that's already visible switches immediately.</summary>
    public TabletDetailTab? PendingTab { get; private set; }

    /// <summary>Raised when a specific tab is requested — handled by the view to switch a page that's
    /// already shown (where re-navigation wouldn't re-attach it).</summary>
    public event Action<TabletDetailTab>? TabRequested;

    /// <summary>Ask the page to open on <paramref name="tab"/>. Call before navigating to it.</summary>
    public void RequestTab(TabletDetailTab tab)
    {
        PendingTab = tab;
        TabRequested?.Invoke(tab);
    }

    /// <summary>Read and clear the pending deep-link tab (one-shot, so navigating back later isn't
    /// forced onto it again).</summary>
    public TabletDetailTab? ConsumePendingTab()
    {
        var tab = PendingTab;
        PendingTab = null;
        return tab;
    }
    // Per-slot views for the visual pen diagram (button slots are null when the pen lacks that button).
    [ObservableProperty] private PenSwitchRowViewModel? _penTipRow;
    [ObservableProperty] private PenSwitchRowViewModel? _penEraserRow;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPenButtons))]
    private PenButtonRowViewModel? _penButton1Row;
    [ObservableProperty] private PenButtonRowViewModel? _penButton2Row;
    [ObservableProperty] private PenButtonRowViewModel? _penButton3Row;

    /// <summary>The pen's barrel buttons in order, button 1 first (nearest the tip). The buttons tab lays out one
    /// card per entry, so it works for a pen with one, two or three buttons alike.</summary>
    [ObservableProperty] private IReadOnlyList<PenButtonRowViewModel> _penButtonRows = [];

    /// <summary>True when the pen has at least one barrel button — gates the PEN BUTTONS tab (#494), so
    /// pens with none don't show an empty tab.</summary>
    public bool HasPenButtons => PenButton1Row != null;

    [ObservableProperty] private string _auxButtonCount = "0";
    [ObservableProperty] private bool _noAuxButtons;
    [ObservableProperty] private List<ButtonBinding> _auxButtons = [];
    [ObservableProperty] private string _rawJson = "";

    // ── Pressure curve tab ──────────────────────────────────────

    [ObservableProperty] private PressureCurveSettings _curve = PressureCurveSettings.Default;
    [ObservableProperty] private bool _canEditPressure;

    /// <summary>The curve's softness (−0.9 hard … 0 linear … 0.9 soft) as a bindable value, so it has a
    /// keyboard-operable slider alongside the drag node on the chart (#603). Both write the same
    /// <see cref="PressureCurveSettings.Softness"/>, so they stay in sync.</summary>
    public double Softness
    {
        get => Curve.Softness;
        set { if (Math.Abs(Curve.Softness - value) > 1e-6) Curve = Curve with { Softness = value }; }
    }

    /// <summary>The pressure deadzone: how hard the pen must press before it registers, which is the curve's
    /// input minimum, the horizontal position of its pink lower-left node. Dragging that node sideways and this
    /// slider write the same <see cref="PressureCurveSettings.InputMinimum"/>, and under the same rule (two
    /// decimals, and a hundredth short of the input maximum), so they stay in sync. The node's vertical drag is
    /// the output minimum, a different setting that this does not touch.</summary>
    public double Deadzone
    {
        get => Curve.InputMinimum;
        set
        {
            double want = Math.Min(Math.Round(Clamp01(value), 2), Curve.InputMaximum - 0.01);
            if (Math.Abs(Curve.InputMinimum - want) > 1e-6) Curve = Curve with { InputMinimum = Clamp01(want) };
            else OnPropertyChanged(nameof(Deadzone)); // a rounded or clamped value: put the slider back on it
        }
    }

    // The Pen Dynamics filter is always enabled internally (#dynamics-always-on); there's no on/off toggle.
    // Users neutralize dynamics by leaving the curve linear and smoothing at 0 (a genuine no-op).
    private PenDynamicsSettings CurrentDynamics =>
        new(Curve, PressureSmoothing, PositionSmoothing, SmoothAfterCurve);

    private void NotifyDynamicsStatus() =>
        OnPropertyChanged(nameof(ShowLiveProcessed)); // depends on curve + pressure smoothing (#559)

    [ObservableProperty] private double _pressureSmoothing;
    [ObservableProperty] private double _positionSmoothing;
    [ObservableProperty] private bool _smoothAfterCurve = true;

    // Where each slider's reset puts it back (#1048): OTA's recommended value where it has one, else OTD's. For the
    // dynamics sliders the two are the same, a linear curve with no smoothing, which is a true no-op.
    public double SoftnessDefault => PenDynamicsSettings.Default.Curve.Softness;
    public double DeadzoneDefault => PenDynamicsSettings.Default.Curve.InputMinimum;
    public double PressureSmoothingDefault => PenDynamicsSettings.Default.PressureSmoothing;
    public double PositionSmoothingDefault => PenDynamicsSettings.Default.PositionSmoothing;

    public string PressureSmoothingText => PressureSmoothing.ToString("0.00");
    public string PositionSmoothingText => PositionSmoothing.ToString("0.00");

    /// <summary>Upper bound for the position-smoothing slider (#487); heavier smoothing is too laggy to be
    /// useful, so the slider stops here (see <see cref="PenSmoothing.MaxPositionSmoothingAmount"/>).</summary>
    public double PositionSmoothingMax => PenSmoothing.MaxPositionSmoothingAmount;

    /// <summary>Upper bound for the pressure-smoothing slider (#496); past this the lag outweighs the jitter
    /// reduction, so the slider stops here (see <see cref="PenSmoothing.MaxPressureSmoothingAmount"/>).</summary>
    public double PressureSmoothingMax => PenSmoothing.MaxPressureSmoothingAmount;

    private bool _skipCurvePersist;
    private readonly TrailingDebounce _persistDebounce = new(400, "pen dynamics");

    partial void OnPressureSmoothingChanged(double value)
    {
        OnPropertyChanged(nameof(PressureSmoothingText));
        NotifyDynamicsStatus();
        SchedulePersist();
    }

    partial void OnPositionSmoothingChanged(double value)
    {
        OnPropertyChanged(nameof(PositionSmoothingText));
        NotifyDynamicsStatus();
        SchedulePersist();
    }

    partial void OnSmoothAfterCurveChanged(bool value) => SchedulePersist();

    /// <summary>Cut (dead-zone) vs Clamp (floor) below the input minimum.</summary>
    public bool CutBelowMinimum
    {
        get => Curve.MinApproach == PressureMinApproach.Cut;
        set
        {
            var want = value ? PressureMinApproach.Cut : PressureMinApproach.Clamp;
            if (Curve.MinApproach != want) Curve = Curve with { MinApproach = want };
        }
    }

    // Live pressure read-out (#559): the current input pressure, for the LIVE PRESSURE bar's "raw" label.
    // "—" when the pen is up / no pressure is being reported (the read-out shows all the time, so the dash
    // distinguishes "no data" from an actual 0).
    public string LiveInputText => LivePressure is { } v ? v.ToString("0.0000") : "—";

    // Live processed pressure for the top pressure-level bar (#559): the raw pressure run through the SAME
    // pipeline the daemon's Pen Dynamics filter uses — curve, then EMA smoothing — via a stateful
    // PenDynamicsProcessor fed each pen sample. So the processed dot reflects smoothing's lag too, not just
    // the curve. (Its exact magnitude tracks the UI sample rate, which may be coarser than the daemon's.)
    private readonly PenDynamicsProcessor _liveProcessor = new();
    [ObservableProperty] private double? _liveProcessed;
    public string LiveProcessedText => LiveProcessed is { } v ? v.ToString("0.0000") : "—";
    partial void OnLiveProcessedChanged(double? value) => OnPropertyChanged(nameof(LiveProcessedText));

    /// <summary>Whether pen dynamics actually change the pressure, so the bar shows a processed dot.</summary>
    public bool ShowLiveProcessed => CurrentDynamics.CurveShapesPressure || CurrentDynamics.HasPressureSmoothing;

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    partial void OnCurveChanged(PressureCurveSettings value)
    {
        OnPropertyChanged(nameof(CutBelowMinimum));
        OnPropertyChanged(nameof(Softness)); // keep the Softness slider in sync with node drags / presets
        OnPropertyChanged(nameof(Deadzone)); // and the Deadzone slider with the lower-left node
        NotifyDynamicsStatus();
        SchedulePersist();
    }

    /// <summary>Quick-start curve presets (#103): a Soft→Hard ramp shown as curve thumbnails. The
    /// parameter is the target <see cref="PressureCurveSettings.Softness"/> (0 = linear, &gt;0 soft/concave,
    /// &lt;0 hard/convex); everything else resets to Default so a preset is a clean starting point.</summary>
    [RelayCommand]
    private void ApplyPreset(string softness) => Curve = PressureCurveSettings.Default with
    {
        Softness = double.Parse(softness, System.Globalization.CultureInfo.InvariantCulture),
    };

    // ── Live device-report preview: pen-pressure dot (#102) + aux-button highlight + area map ──
    private readonly DaemonPenInputSource? _penInput;
    [ObservableProperty] private double? _livePressure;
    /// <summary>Live pen position (0..1 over the full tablet area) for the active-area diagram, or
    /// null when no pen is in range. (#250)</summary>
    [ObservableProperty] private double? _livePenX;
    [ObservableProperty] private double? _livePenY;

    /// <summary>The pen's live tilt, for the tilt tab's two diagrams: the direction it leans (0° toward +X,
    /// increasing toward +Y) and its angle above the tablet (90° upright). Null until a report carries tilt, and
    /// after the stream stops. It is what the tablet reports, before the output stage, so it moves whether or not
    /// tilt is sent to apps.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveAzimuthText))]
    private double? _liveAzimuth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveAltitudeText))]
    private double? _liveAltitude;

    public string LiveAzimuthText => LiveAzimuth is { } v ? $"{v:0}°" : "—";
    public string LiveAltitudeText => LiveAltitude is { } v ? $"{v:0}°" : "—";

    internal void SetLiveTilt(PenSample s)
    {
        if (s.HasTilt)
        {
            LiveAzimuth = TiltMath.Azimuth((float)s.TiltX, (float)s.TiltY);
            LiveAltitude = TiltMath.Altitude((float)s.TiltX, (float)s.TiltY);
        }
        else
        {
            LiveAzimuth = null;
            LiveAltitude = null;
        }
    }

    /// <summary>With more than one tablet connected, the daemon debug stream interleaves all of them;
    /// only show this profile's tablet (same rule as Diagnostics #190).</summary>
    private bool AcceptDeviceReportForThisTablet(JObject data)
    {
        if (_deviceData is not { DetectedTablets.Count: > 1 }) return true;
        var reportTablet = data["Tablet"]?["Properties"]?["Name"]?.ToString();
        var ourTablet = _profile.Tablet;
        if (reportTablet == null || string.IsNullOrEmpty(ourTablet)) return true;
        return string.Equals(reportTablet, ourTablet, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Raised per pen sample for the pressure tab's preview canvases. The sample carries the pen
    /// position (RawX/RawY, mapped by the view) and the RAW pressure; the second argument is that pressure
    /// after the curve + smoothing, so one canvas can show the signal as it arrives and the other the exact
    /// response you're editing (both work even when Windows Ink is off). A sample with
    /// <c>IsDown == false</c> ends the current stroke.</summary>
    public event Action<PenSample, double>? PreviewSample;

    // Cached raw→desktop mapping (active area → mapped display), rebuilt when live input starts. Null in
    // Relative / unmapped modes. Same context the Scribble page's Driver mode uses; the view does the
    // desktop-pixel → canvas-local step (only it knows where the canvas sits on screen).
    private (TabletDigitizerSpec Digi, MappingArea Input, MappingArea Output, bool Clip, bool Limit)? _previewMapping;

    private void RecomputePreviewMapping()
    {
        // The preview canvas only needs raw→desktop (digitizer + tablet area + display area) — exactly what
        // the Scribble page's Driver mode builds. It deliberately does NOT go through TryCalibrationContext:
        // that also requires DisplayMappingApplier.CurrentlyMapped to match the mapped area to a *connected*
        // display, which can fail on some multi-display layouts (seen on macOS) even when the absolute mapping
        // itself is perfectly valid — leaving the pressure preview dead (#pressure-preview-nomap). That match
        // only matters for calibration (drawing targets on a specific display); the preview never uses it.
        var abs = _profile.AbsoluteModeSettings;
        if (abs?.Tablet is { } t && abs.Display is { } disp
            && t.Width > 0 && t.Height > 0 && disp.Width > 0 && disp.Height > 0
            && _deviceData?.GetDigitizerSpec(_profile.Tablet ?? "") is { } digi)
        {
            _previewMapping = (digi,
                new MappingArea(t.X, t.Y, t.Width, t.Height, t.Rotation),
                new MappingArea(disp.X, disp.Y, disp.Width, disp.Height),
                abs.EnableClipping, abs.EnableAreaLimiting);
        }
        else _previewMapping = null;
    }

    /// <summary>Map a raw tablet point to a virtual-desktop pixel — the same transform that drives the
    /// pointer — or null when there's no absolute mapping (Relative mode). The preview canvas converts this
    /// to a canvas-local position exactly as the Scribble page does.</summary>
    public Vector2? MapRawToDesktop(double rawX, double rawY) =>
        _previewMapping is { } m
            ? AbsolutePositionMapper.MapToDesktop(new Vector2((float)rawX, (float)rawY), m.Digi, m.Input, m.Output, m.Clip, m.Limit)
                + DisplayMappingApplier.DesktopOrigin(Displays) // OTD's space is 0-based; the view wants screen coords
            : null;

    // DeviceReportSample normalizes to 0..1; feed both the pressure dot and the active-area map.
    internal void OnPenSample(PenSample s)
    {
        LivePenX = s.X;
        LivePenY = s.Y;
        SetLiveTilt(s);
        if (s.IsDown)
        {
            double raw = Clamp01(s.Pressure);
            LivePressure = raw;
            // Run the raw sample through the same curve+smoothing pipeline (#559) so the processed dot
            // reflects smoothing's lag. Settings are refreshed each sample to track live edits.
            _liveProcessor.Settings = CurrentDynamics;
            // Same rule as the daemon's filter: a sample the curve maps to nothing (hover, the dead zone) is
            // zero pressure and resets the smoothing. Without it, smoothing's tail from the last stroke kept
            // the processed value above zero for hundreds of samples under a pen that reports hover pressure.
            LiveProcessed = _liveProcessor.ProcessSample(raw);
            // Preview canvases get the raw position (RawX/RawY, mapped by the view), the RAW pressure in the
            // sample, and the SHAPED pressure alongside it.
            PreviewSample?.Invoke(s with { Pressure = raw }, LiveProcessed ?? raw);
        }
        else
        {
            LivePressure = null;
            _liveProcessor.ResetPressure(); // next press starts crisp, matching the filter
            LiveProcessed = null;
            PreviewSample?.Invoke(s, s.Pressure); // IsDown = false → the canvases end the stroke
        }
    }

    // Live input/output read-out (#468) tracks the live pressure.
    partial void OnLivePressureChanged(double? value)
    {
        OnPropertyChanged(nameof(LiveInputText));
    }

    // Light up each aux-button card while its physical button is held (express-key live highlight).
    private void OnAuxButtons(bool[] states)
    {
        for (int i = 0; i < AuxButtons.Count; i++)
            AuxButtons[i].IsPressed = i < states.Length && states[i];
    }

    /// <summary>Enables the daemon's device-report stream (live pressure dot + aux highlight). Driven
    /// by the view: on while the Dynamics or ExpressKeys tab is visible, off otherwise.</summary>
    public void StartLiveInput()
    {
        RecomputePreviewMapping(); // resolve the pen-pointer mapping for the preview canvas
        _ = _penInput?.StartAsync();
    }

    /// <summary>Stops the stream and clears any live state so nothing stays lit after we look away.</summary>
    public void StopLiveInput()
    {
        LivePressure = null;
        LiveProcessed = null;
        _liveProcessor.ResetPressure();
        LivePenX = null;
        LivePenY = null;
        LiveAzimuth = null;
        LiveAltitude = null;
        foreach (var b in AuxButtons) b.IsPressed = false;
        foreach (var w in Wheels) w.ClearLiveState();
        _ = _penInput?.StopAsync();
    }

    /// <summary>Active-area diagram geometry (full + effective area + mapped display), or null when
    /// the tablet has no absolute mapping / digitizer specs. (#250/#252)</summary>
    [ObservableProperty] private TabletAreaInfo? _tabletArea;

    // ── Active-area rotation (#199) ──────────────────────────────────────────────────────────────
    // Rotating the tablet's active area to match physically turning the tablet. OTD applies the TABLET
    // (input) area's Rotation about its centre, and OTA's mapper already honours it — so this is just
    // writing Tablet.Rotation through the normal apply path.

    /// <summary>Current active-area rotation in degrees, normally 0/90/180/270. OTD's own UX can store
    /// any angle, and <see cref="RefreshTabletArea"/> rounds what it finds to whole degrees and
    /// normalises it into 0–359 — so a stored -90 arrives here as 270 and selects it, while a stored
    /// 45.4 arrives as 45 and leaves the dropdown empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRotation))]
    private int _tabletRotation;

    private static readonly RotationOption[] Rotations =
        [new(0, "None"), new(90, "90°"), new(180, "180°"), new(270, "270°")];

    /// <summary>What the Rotation dropdown lists. An instance property because that is what Avalonia's
    /// bindings look for.</summary>
    public IReadOnlyList<RotationOption> RotationOptions => Rotations;

    /// <summary>The dropdown's selection, which is <see cref="TabletRotation"/> read as one of the four
    /// choices — null, and so an empty box, for any other angle. Setting it applies immediately, as
    /// ticking one of the radio buttons this replaced used to; the write-back the following refresh
    /// causes lands on the value already stored, which <see cref="ApplyRotationAsync"/> ignores.</summary>
    public RotationOption? SelectedRotation
    {
        get => Rotations.FirstOrDefault(o => o.Degrees == TabletRotation);
        set { if (value is { } option) _ = ApplyRotationAsync(option.Degrees); }
    }

    /// <summary>True while a rotation apply is in flight; the dropdown binds it and is unavailable
    /// until the apply lands.</summary>
    ///
    /// <remarks>
    /// This is the radio buttons' behaviour, kept. They were bound to an <c>AsyncRelayCommand</c>, which
    /// reports it cannot execute while it is running and so greyed them out for the duration — a gate
    /// that disappeared when the command became a property setter, and whose absence was a real defect
    /// rather than a tidiness point:
    ///
    /// <para>
    /// <see cref="ApplySettingsChange"/> mutates the profile before awaiting, but
    /// <see cref="TabletRotation"/> is only refreshed once the apply lands. So a second choice made in
    /// that window is compared against the <em>pre-apply</em> rotation: pick 90°, then change your mind
    /// back to None before the first apply returns, and the guard below reads 0 == 0 and drops it. The
    /// refresh then snaps the dropdown to 90°, and the artist's last choice was never submitted.
    /// </para>
    /// </remarks>
    [ObservableProperty] private bool _rotationApplyRunning;

    /// <summary>Set the active-area rotation (0/90/180/270) and apply it, re-fitting the area to the
    /// mapped display so it stays undistorted — for 90/270 the area shrinks to fit the rotated tablet
    /// (#199). Ignores other values defensively, and a value arriving while an apply is still running
    /// (see <see cref="RotationApplyRunning"/>) — the dropdown is disabled by then, so that is a
    /// programmatic write or a queued one, and the refresh will correct what it shows.</summary>
    private async Task ApplyRotationAsync(int deg)
    {
        if (RotationApplyRunning || deg is not (0 or 90 or 180 or 270) || deg == TabletRotation) return;
        RotationApplyRunning = true;
        try
        {
            var dig = _deviceData?.GetTabletDigitizer(_profile.Tablet ?? "") ?? _tabletDigitizer;
            await ApplySettingsChange(p => DisplayMappingApplier.ApplyRotation(p, dig, deg, Displays));
        }
        finally
        {
            RotationApplyRunning = false;
        }
    }

    private void RefreshTabletArea()
    {
        var t = _profile.AbsoluteModeSettings?.Tablet;
        TabletRotation = t != null ? (((int)Math.Round(t.Rotation)) % 360 + 360) % 360 : 0;
        // Read the digitizer live: its specs can arrive after this (cached) view-model was created — e.g.
        // when the tablet (re)connects — so we don't rely only on the value captured at construction.
        // That snapshot is the fallback (e.g. the tray dialog has no live device data). Previously only
        // the snapshot was used, so a tablet whose specs weren't ready when its page was first opened
        // stayed stuck on "Active-area details aren't available" until an app restart.
        var dig = _deviceData?.GetTabletDigitizer(_profile.Tablet ?? "") ?? _tabletDigitizer;
        if (t != null && dig is { } d && d.Width > 0 && d.Height > 0)
        {
            var mapped = DisplayMappingApplier.CurrentlyMapped(_profile, Displays);
            TabletArea = new TabletAreaInfo(
                FullWidth: d.Width, FullHeight: d.Height,
                EffWidth: t.Width, EffHeight: t.Height, EffCenterX: t.X, EffCenterY: t.Y,
                HasDisplay: mapped != null,
                DisplayNumber: mapped?.Number ?? 0, DisplayName: mapped?.Name ?? "",
                DisplayWidth: mapped?.Width ?? 0, DisplayHeight: mapped?.Height ?? 0,
                Rotation: t.Rotation);
        }
        else
        {
            TabletArea = null;
        }
        // The stored display-output rectangle (0-based desktop coords; stored X/Y is its centre) for the
        // diagram overlay — null when there's no absolute area to map.
        var disp = _profile.AbsoluteModeSettings?.Display;
        MappedOutput = disp is { Width: > 0, Height: > 0 }
            ? new MappedOutputArea(disp.X - disp.Width / 2f, disp.Y - disp.Height / 2f, disp.Width, disp.Height)
            : null;
        // The mapped display is the one calibration runs on, and gates it.
        NotifyCalibrationDisplay();
        // The stored mapping's validity drives the Display Mapping tab's warning/note.
        OnPropertyChanged(nameof(MappingValidity));
        OnPropertyChanged(nameof(ShowMappingOffScreen));
        OnPropertyChanged(nameof(ShowMappingCustom));
        OnPropertyChanged(nameof(MappingValidityText));
        UpdateActiveAreaSizePercent();
    }

    // ── Active-area editing (#199): interactive resize/move (from the diagram) + a Size slider ──

    /// <summary>Persist an interactive active-area edit from the diagram (it has already clamped the
    /// values to the tablet + rotation). Keeps the aspect lock on.</summary>
    public Task CommitActiveArea(double width, double height, double centerX, double centerY) =>
        ApplySettingsChange(p =>
        {
            if (p.AbsoluteModeSettings?.Tablet is { } t)
            {
                t.Width = (float)width; t.Height = (float)height;
                t.X = (float)centerX; t.Y = (float)centerY;
            }
        });

    /// <summary>Active-area size as a percent (10–100) of the maximum that fits — the Size slider. User
    /// changes are debounced and applied (resizing about the current centre); reads back from the stored
    /// area on every refresh.</summary>
    [ObservableProperty] private double _activeAreaSizePercent = 100;
    private bool _syncingSize;
    private bool _sizeEditPending;   // a user slider edit is in flight (see OnActiveAreaSizePercentChanged)
    private readonly TrailingDebounce _sizeDebounce = new(250, "active area size");

    partial void OnActiveAreaSizePercentChanged(double value)
    {
        if (_syncingSize) return;   // programmatic sync from the stored area, not a user edit
        // A user edit is now in flight until its debounced apply lands. Guard against the periodic
        // RefreshTabletArea poll (it fires every few hundred ms) clobbering the slider with the *old*
        // stored value mid-debounce — that was the "click a new spot, snaps back to the previous value"
        // bug (#size-snapback).
        _sizeEditPending = true;
        NoteDraftEdit(DraftGroup.Size);
        _sizeDebounce.Schedule(ResizeAsync);
    }

    // Runs on the UI thread: the debounce preserves the context captured when the slider raised its
    // change, and the body reads and writes VM state directly.
    private async Task ResizeAsync()
    {
        DraftSubmitted(DraftGroup.Size);
        var dig = _deviceData?.GetTabletDigitizer(_profile.Tablet ?? "") ?? _tabletDigitizer;
        var display = DisplayMappingApplier.CurrentlyMapped(_profile, Displays);
        if (dig is not { } d || display == null) { _sizeEditPending = false; return; }

        var max = AreaMappingCalculator.FitForRotation(d.Width, d.Height, display.Width, display.Height, TabletRotation);
        float frac = (float)Math.Clamp(ActiveAreaSizePercent / 100.0, 0.1, 1.0);
        var cur = _profile.AbsoluteModeSettings?.Tablet;
        float cx = cur?.X ?? d.Width / 2f, cy = cur?.Y ?? d.Height / 2f;
        var clamped = AreaMappingCalculator.ClampArea(max.Width * frac, max.Height * frac, cx, cy,
            TabletRotation, d.Width, d.Height, max.Width * 0.1f);
        // Clear the guard just before committing: CommitActiveArea mutates _profile synchronously (before
        // its first await), so from here every write-back reads the new value and is safe to apply.
        _sizeEditPending = false;
        await CommitActiveArea(clamped.Width, clamped.Height, clamped.X, clamped.Y);
    }

    // Reflect the stored area's size into the slider without re-triggering an apply.
    private void UpdateActiveAreaSizePercent()
    {
        if (_sizeEditPending) return;   // don't overwrite an in-flight user edit with the pre-commit value
        var t = _profile.AbsoluteModeSettings?.Tablet;
        var dig = _deviceData?.GetTabletDigitizer(_profile.Tablet ?? "") ?? _tabletDigitizer;
        var display = DisplayMappingApplier.CurrentlyMapped(_profile, Displays);
        if (t == null || dig is not { } d || display == null) return;
        var max = AreaMappingCalculator.FitForRotation(d.Width, d.Height, display.Width, display.Height, TabletRotation);
        if (max.Width <= 0) return;
        _syncingSize = true;
        ActiveAreaSizePercent = Math.Round(Math.Clamp(t.Width / max.Width * 100.0, 10, 100));
        _syncingSize = false;
    }

    // ── Active Area tab: read-out of the full vs. effective (used) area ──────────
    // The diagram binds TabletArea directly; these drive the stat cells beside it. All recompute
    // when TabletArea changes (a new mapping applied, displays changed, or profile reloaded).
    partial void OnTabletAreaChanged(TabletAreaInfo? value)
    {
        OnPropertyChanged(nameof(CalibrationTabletShape));
        OnPropertyChanged(nameof(ActiveAreaFullText));
        OnPropertyChanged(nameof(ActiveAreaUsedText));
        OnPropertyChanged(nameof(ActiveAreaUsagePercentText));
        OnPropertyChanged(nameof(FullDiagonalText));
        OnPropertyChanged(nameof(UsedDiagonalText));
        OnPropertyChanged(nameof(FullAspectText));
        OnPropertyChanged(nameof(UsedAspectText));
    }

    public string ActiveAreaFullText => TabletArea is { } a ? FormatSize(a.FullWidth, a.FullHeight) : "—";
    public string ActiveAreaUsedText => TabletArea is { } a ? FormatSize(a.EffWidth, a.EffHeight) : "—";

    /// <summary>Corner-to-corner diagonal of the full tablet area / the effective (active) area — the
    /// TABLET and ACTIVE AREA columns of the mapping-tab comparison table.</summary>
    public string FullDiagonalText => TabletArea is { } a ? FormatLength(Diagonal(a.FullWidth, a.FullHeight)) : "—";
    public string UsedDiagonalText => TabletArea is { } a ? FormatLength(Diagonal(a.EffWidth, a.EffHeight)) : "—";

    private static double Diagonal(double w, double h) => System.Math.Sqrt(w * w + h * h);

    /// <summary>Width-to-height aspect ratio of the full tablet area / the effective (active) area. A
    /// mismatch means the active area is shaped differently from the tablet — expected when it's mapped to
    /// a display whose aspect differs from the tablet's.</summary>
    /// <remarks>
    /// Three decimals, because two cannot tell you what this table exists to tell you. The comparison
    /// people make here is between the two columns, and at two decimals a 16:10 tablet and a 1.602 active
    /// area both read "1.60" — so a real mismatch, which is the thing worth noticing, looks like a match.
    /// The About tab's ratio already uses three for the same reason.
    /// </remarks>
    public string FullAspectText => TabletArea is { FullHeight: > 0 } a ? (a.FullWidth / a.FullHeight).ToString("0.000") : "—";
    public string UsedAspectText => TabletArea is { EffHeight: > 0 } a ? (a.EffWidth / a.EffHeight).ToString("0.000") : "—";

    // In the unit chosen on Settings → Theme → Units. The format lives on TabletAboutInfo so this tab
    // and the About tab cannot drift apart.
    private static string FormatLength(double mm) => Domain.TabletAboutInfo.FormatLength(mm, UnitsSettings.Current);
    private static string FormatSize(double wMm, double hMm) =>
        Domain.TabletAboutInfo.FormatSize(wMm, hMm, UnitsSettings.Current);

    // The units preference changed on the Theme page: re-print every length this page shows.
    private void OnUnitsChanged()
    {
        RefreshAbout();
        UpdateCalibrationReport(_shownCalibrationReport);   // its offsets are lengths too
        OnPropertyChanged(nameof(ActiveAreaFullText));
        OnPropertyChanged(nameof(ActiveAreaUsedText));
        OnPropertyChanged(nameof(FullDiagonalText));
        OnPropertyChanged(nameof(UsedDiagonalText));
    }

    /// <summary>Share of the full digitizer area covered by the effective area (width×height) — the
    /// ACTIVE AREA column of the "Area" row (the TABLET column is always 100%).</summary>
    public string ActiveAreaUsagePercentText => TabletArea is { FullWidth: > 0, FullHeight: > 0 } a
        ? $"{a.EffWidth * a.EffHeight / (a.FullWidth * a.FullHeight) * 100:0.0}%" : "—";

    /// <summary>Debounce rapid edits (node drags / slider) into a single daemon apply.</summary>
    private void SchedulePersist()
    {
        if (_skipCurvePersist || _applyAction == null || _settings == null) return;
        NoteDraftEdit(DraftGroup.Curve);
        _persistDebounce.Schedule(PersistCurveAsync);
    }

    private async Task PersistCurveAsync()
    {
        DraftSubmitted(DraftGroup.Curve);
        if (_applyAction == null || _settings == null) return;
        var draft = _draftGeneration;
        var dynamics = new PenDynamicsSettings(Curve, PressureSmoothing, PositionSmoothing, SmoothAfterCurve);
        // The filter is always enabled internally; users neutralize it with linear/zero settings, not a toggle.
        PressureCurveProfile.Write(_settings, _profile.Tablet ?? "", dynamics, enable: true);
        // The write mutated _profile.Filters (added/enabled/disabled the DynamicsFilter); reflect that
        // in the JSON view immediately rather than waiting for a manual Refresh.
        UpdateRawJson();
        TakeOutcome(await SubmitAsync(_settings), draft);
    }

    // ── Hover limit tab (#188) ──────────────────────────────────

    public const int DefaultMaxHoverDistance = 127; // sensible mid-point when first enabled (range 0-255)
    public int HoverDistanceMax => HoverProfile.MaxDistance;

    /// <summary>The hover limit a reset goes back to: OTA's own recommendation, since OTD has no such filter (#1048).</summary>
    public double MaxHoverDistanceDefault => DefaultMaxHoverDistance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoverControlsOpacity))]
    private bool _hoverLimitEnabled;
    [ObservableProperty] private bool _canEditHover;
    [ObservableProperty] private double _maxHoverDistance = DefaultMaxHoverDistance;
    /// <summary>Only track while the pen is in the tablet's near-proximity band (Wacom's default). (#311)</summary>
    [ObservableProperty] private bool _nearProximityOnly;

    public string MaxHoverDistanceText => ((int)MaxHoverDistance).ToString();
    /// <summary>Dim the hover controls when the limit is off so they read as inactive (like Dynamics).</summary>
    public double HoverControlsOpacity => HoverLimitEnabled ? 1.0 : 0.4;

    private bool _skipHoverPersist;
    private readonly TrailingDebounce _hoverPersistDebounce = new(400, "hover");

    partial void OnHoverLimitEnabledChanged(bool value) => SchedulePersistHover();
    partial void OnNearProximityOnlyChanged(bool value) => SchedulePersistHover();

    partial void OnMaxHoverDistanceChanged(double value)
    {
        OnPropertyChanged(nameof(MaxHoverDistanceText));
        SchedulePersistHover();
    }

    private void SchedulePersistHover()
    {
        if (_skipHoverPersist || _applyAction == null || _settings == null) return;
        NoteDraftEdit(DraftGroup.Hover);
        _hoverPersistDebounce.Schedule(PersistHoverAsync);
    }

    private async Task PersistHoverAsync()
    {
        DraftSubmitted(DraftGroup.Hover);
        if (_applyAction == null || _settings == null) return;
        var draft = _draftGeneration;
        HoverProfile.Write(_settings, _profile.Tablet ?? "", (int)MaxHoverDistance, HoverLimitEnabled, NearProximityOnly);
        UpdateRawJson();
        TakeOutcome(await SubmitAsync(_settings), draft);
    }

    /// <summary>
    /// Close policy (#736): pending edits are <b>cancelled</b>, not flushed.
    ///
    /// These view models are cached for the life of the app and disposed only during shutdown, a few
    /// lines before the session itself goes away. Flushing here would mean a daemon RPC plus a disk write
    /// racing teardown, and the flush would have to be awaited from a synchronous Dispose on the UI
    /// thread — the callbacks marshal back to that same thread, so blocking on them would deadlock.
    ///
    /// The cost is that an edit made inside the 250–400 ms before quitting is dropped. That is the
    /// deliberate trade: previously those callbacks still fired, pushing settings at a half-disposed
    /// session. Flushing safely needs the debounce to be owned by something that can be awaited before
    /// teardown, which belongs with the settings-coordinator extraction (#740).
    /// </summary>
    public void Dispose()
    {
        if (_deviceData != null)
        {
            _deviceData.DataLoaded -= RefreshDetectionStatus;
            _deviceData.DataLoaded -= RefreshConfigOverride;
        }
        DeveloperSettings.Instance.PropertyChanged -= OnDeveloperSettingsChanged;
        UnitsSettings.Changed -= OnUnitsChanged;
        StopLiveInput();
        _wheelThresholdDebounce.Dispose();
        _persistDebounce.Dispose();
        _sizeDebounce.Dispose();
        _hoverPersistDebounce.Dispose();
        _mappingApplyGate.Dispose();
    }
}
