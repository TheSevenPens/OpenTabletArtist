using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Concurrency;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop.Profiles;

namespace OpenTabletArtist.ViewModels;

/// <summary>One choice in the Display Mapping tab's Rotation dropdown: the angle, and how it reads.
/// <c>None</c> rather than "0°" because not rotating is the normal state, not a measurement.</summary>
public sealed record RotationOption(int Degrees, string Label);

/// <summary>
/// The Mapping tab: the connected displays and the one the tablet is mapped to, and the tablet's active area with
/// its size and rotation. Pulled out of <see cref="TabletDetailViewModel"/> as a feature editor (#751).
///
/// It owns its state, the size slider's debounce, the gate that keeps quick display picks in order, and its load
/// suppression. The tablet editor owns the profile, so every edit goes through <c>applyChange</c>, which changes
/// the profile before it awaits the apply (#607): a refresh while one is in flight reads the new mapping.
///
/// Calibration, the display toggle and the pen preview read the mapping from here. This class knows none of them;
/// it calls <c>mappingChanged</c> when the mapping or the displays were read again, and <c>pickChanged</c> when the
/// pick or the displays changed.
///
/// <see cref="Refresh"/>, <see cref="SelectMappedDisplay"/> and a display being plugged in or out never write.
/// </summary>
public partial class MappingEditor : ObservableObject, IDisposable
{
    private readonly Func<Profile> _profile;
    private readonly Func<IReadOnlyList<DisplayInfo>> _enumerateDisplays;
    private readonly (float Width, float Height)? _openedDigitizer;
    private readonly Func<(float Width, float Height)?> _liveDigitizer;
    private readonly bool _canApply;
    private readonly Func<Action<Profile>, Task> _applyChange;
    private readonly Action _noteSizeEdit;
    private readonly Action _sizeSubmitted;
    private readonly Action _mappingChanged;
    private readonly Action _pickChanged;

    /// <param name="profile">The tablet's profile now; it is replaced when a reload or an apply is adopted.</param>
    /// <param name="enumerateDisplays">Reads the connected displays.</param>
    /// <param name="openedDigitizer">The tablet's size when the editor was opened, if it was known then.</param>
    /// <param name="liveDigitizer">The tablet's size now, or null while it isn't connected.</param>
    /// <param name="canApply">False for a read-only editor: a pick then only moves the selection.</param>
    /// <param name="applyChange">Changes the profile, then applies the settings.</param>
    /// <param name="noteSizeEdit">Called as soon as the size slider is moved, before its debounce.</param>
    /// <param name="sizeSubmitted">Called when the debounced size edit runs, whether or not it then writes.</param>
    /// <param name="mappingChanged">The mapping or the displays were read again.</param>
    /// <param name="pickChanged">The picked display or the displays changed.</param>
    public MappingEditor(Func<Profile> profile, Func<IReadOnlyList<DisplayInfo>> enumerateDisplays,
        (float Width, float Height)? openedDigitizer, Func<(float Width, float Height)?> liveDigitizer,
        bool canApply, Func<Action<Profile>, Task> applyChange, Action noteSizeEdit, Action sizeSubmitted,
        Action mappingChanged, Action pickChanged)
    {
        _profile = profile;
        _enumerateDisplays = enumerateDisplays;
        _openedDigitizer = openedDigitizer;
        _liveDigitizer = liveDigitizer;
        _canApply = canApply;
        _applyChange = applyChange;
        _noteSizeEdit = noteSizeEdit;
        _sizeSubmitted = sizeSubmitted;
        _mappingChanged = mappingChanged;
        _pickChanged = pickChanged;
    }

    private Profile Profile => _profile();

    // Read the digitizer live: its specs can arrive after this (cached) view-model was created — e.g.
    // when the tablet (re)connects — so we don't rely only on the value captured at construction.
    // That snapshot is the fallback (e.g. the tray dialog has no live device data). Previously only
    // the snapshot was used, so a tablet whose specs weren't ready when its page was first opened
    // stayed stuck on "Active-area details aren't available" until an app restart.
    private (float Width, float Height)? Digitizer => _liveDigitizer() ?? _openedDigitizer;

    /// <summary>The connected displays.</summary>
    [ObservableProperty] private IReadOnlyList<DisplayInfo> _displays = [];

    /// <summary>The display picked in the diagram. Setting it maps the tablet there, unless it is the mapped
    /// display already or the selection is being moved by a load (<see cref="SelectMappedDisplay"/>).</summary>
    [ObservableProperty] private int? _selectedDisplayNumber;

    partial void OnDisplaysChanged(IReadOnlyList<DisplayInfo> value)
    {
        _mappingChanged();
        _pickChanged();
    }

    /// <summary>How the stored display mapping relates to the connected monitors, so the tab can flag an
    /// off-screen or custom mapping instead of silently rendering it. Recomputed via
    /// <see cref="Refresh"/> on every mapping/display change.</summary>
    public DisplayMappingValidity MappingValidity => DisplayMappingApplier.ClassifyMapping(Profile, Displays);
    public bool ShowMappingOffScreen => MappingValidity == DisplayMappingValidity.OffScreen;
    public bool ShowMappingCustom => MappingValidity == DisplayMappingValidity.Custom;

    /// <summary>The stored display-output rectangle (0-based desktop coords) the screen-mapping diagram
    /// overlays so an off-screen/custom mapping is shown, not just described. Null when there's no
    /// Absolute area to map. Recomputed by <see cref="Refresh"/>.</summary>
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
    private bool _suppressApply;

    // Serialize + coalesce display-pick applies (#607): ApplyDisplayAsync mutates the shared profile before
    // awaiting the daemon RPC, so unawaited fast re-picks could complete out of order and leave the mapping
    // diverging from the last click. "Latest wins" — the in-flight apply finishes, then only the most
    // recently picked display is applied.
    private readonly LatestOnlyGate _applyGate = new();

    partial void OnSelectedDisplayNumberChanged(int? value)
    {
        // Picking a display applies immediately — consistent with every other edit on this tab, so there's
        // no separate Apply step. No-op when it's already the mapped display, so re-selecting the current
        // monitor doesn't needlessly re-fit the active area.
        _pickChanged();
        if (_suppressApply || !_canApply || value == null || value == MappedDisplay?.Number)
            return;
        _ = _applyGate.RunAsync(ApplyDisplayAsync);
    }

    /// <summary>Map the tablet to the currently-selected display. Called automatically when the user picks
    /// a display in the diagram (there's no separate Apply button — the pick applies immediately).</summary>
    private async Task ApplyDisplayAsync()
    {
        var display = Displays.FirstOrDefault(d => d.Number == SelectedDisplayNumber);
        if (display == null) return;

        // Same mapping the tray's "Switch display" uses — aspect-locked, full-monitor (#187).
        await _applyChange(p => DisplayMappingApplier.ApplyToProfile(p, _openedDigitizer, display, Displays));
    }

    /// <summary>Read the connected displays without touching the pick: the tablet editor's first read, before
    /// anything else is loaded.</summary>
    public void ReadDisplays() => Displays = _enumerateDisplays();

    /// <summary>Move the pick to the display the tablet is mapped to, applying nothing: on opening, and when a
    /// profile changed elsewhere is adopted.</summary>
    public void SelectMappedDisplay() => SelectWithoutApplying(DefaultSelectedDisplay());

    private void SelectWithoutApplying(int? number)
    {
        _suppressApply = true;
        SelectedDisplayNumber = number;
        _suppressApply = false;
    }

    /// <summary>Re-read the connected monitors from Windows (manual Refresh or a live display change).</summary>
    [RelayCommand]
    private void RefreshDisplays()
    {
        var keep = SelectedDisplayNumber;
        ReadDisplays();
        // A display hot-plug moves the selection programmatically — suppress auto-apply so re-enumerating
        // monitors never silently remaps the tablet.
        SelectWithoutApplying(
            (keep != null && Displays.Any(d => d.Number == keep)) ? keep
            : DefaultSelectedDisplay());
        Refresh(); // displays changed → recompute the mapped-display side of the diagram
    }

    [RelayCommand]
    private void OpenDisplaySettings() => PlatformShell.OpenDisplaySettings();

    /// <summary>The display the profile is currently mapped to (full-monitor match), or null.</summary>
    public DisplayInfo? MappedDisplay => DisplayMappingApplier.CurrentlyMapped(Profile, Displays);

    /// <summary>The display to pre-select in the picker. A clean mapping selects its monitor; a custom /
    /// off-screen mapping selects nothing (so the diagram doesn't fake a clean pick — the warning guides
    /// the user to choose); no mapping falls back to the primary as a sensible starting point.</summary>
    private int? DefaultSelectedDisplay() => DisplayMappingApplier.ClassifyMapping(Profile, Displays) switch
    {
        DisplayMappingValidity.Clean => MappedDisplay?.Number,
        DisplayMappingValidity.Custom or DisplayMappingValidity.OffScreen => null,
        _ => Displays.FirstOrDefault(d => d.IsPrimary)?.Number ?? Displays.FirstOrDefault()?.Number,
    };

    /// <summary>Active-area diagram geometry (full + effective area + mapped display), or null when
    /// the tablet has no absolute mapping / digitizer specs. (#250/#252)</summary>
    [ObservableProperty] private TabletAreaInfo? _tabletArea;

    // ── Active-area rotation (#199) ──────────────────────────────────────────────────────────────
    // Rotating the tablet's active area to match physically turning the tablet. OTD applies the TABLET
    // (input) area's Rotation about its centre, and OTA's mapper already honours it — so this is just
    // writing Tablet.Rotation through the normal apply path.

    /// <summary>Current active-area rotation in degrees, normally 0/90/180/270. OTD's own UX can store
    /// any angle, and <see cref="Refresh"/> rounds what it finds to whole degrees and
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
    /// The apply mutates the profile before awaiting, but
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
            var dig = Digitizer;
            await _applyChange(p => DisplayMappingApplier.ApplyRotation(p, dig, deg, Displays));
        }
        finally
        {
            RotationApplyRunning = false;
        }
    }

    /// <summary>Read the mapping again from the profile, the displays and the tablet's size. Never writes.</summary>
    public void Refresh()
    {
        var t = Profile.AbsoluteModeSettings?.Tablet;
        TabletRotation = t != null ? (((int)Math.Round(t.Rotation)) % 360 + 360) % 360 : 0;
        var dig = Digitizer;
        if (t != null && dig is { } d && d.Width > 0 && d.Height > 0)
        {
            var mapped = MappedDisplay;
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
        var disp = Profile.AbsoluteModeSettings?.Display;
        MappedOutput = disp is { Width: > 0, Height: > 0 }
            ? new MappedOutputArea(disp.X - disp.Width / 2f, disp.Y - disp.Height / 2f, disp.Width, disp.Height)
            : null;
        _mappingChanged();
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
        _applyChange(p =>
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
        // Refresh poll (it fires every few hundred ms) clobbering the slider with the *old*
        // stored value mid-debounce — that was the "click a new spot, snaps back to the previous value"
        // bug (#size-snapback).
        _sizeEditPending = true;
        _noteSizeEdit();
        _sizeDebounce.Schedule(ResizeAsync);
    }

    // Runs on the UI thread: the debounce preserves the context captured when the slider raised its
    // change, and the body reads and writes VM state directly.
    private async Task ResizeAsync()
    {
        _sizeSubmitted();
        var dig = Digitizer;
        var display = MappedDisplay;
        if (dig is not { } d || display == null) { _sizeEditPending = false; return; }

        var max = AreaMappingCalculator.FitForRotation(d.Width, d.Height, display.Width, display.Height, TabletRotation);
        float frac = (float)Math.Clamp(ActiveAreaSizePercent / 100.0, 0.1, 1.0);
        var cur = Profile.AbsoluteModeSettings?.Tablet;
        float cx = cur?.X ?? d.Width / 2f, cy = cur?.Y ?? d.Height / 2f;
        var clamped = AreaMappingCalculator.ClampArea(max.Width * frac, max.Height * frac, cx, cy,
            TabletRotation, d.Width, d.Height, max.Width * 0.1f);
        // Clear the guard just before committing: CommitActiveArea mutates the profile synchronously (before
        // its first await), so from here every write-back reads the new value and is safe to apply.
        _sizeEditPending = false;
        await CommitActiveArea(clamped.Width, clamped.Height, clamped.X, clamped.Y);
    }

    // Reflect the stored area's size into the slider without re-triggering an apply.
    private void UpdateActiveAreaSizePercent()
    {
        if (_sizeEditPending) return;   // don't overwrite an in-flight user edit with the pre-commit value
        var t = Profile.AbsoluteModeSettings?.Tablet;
        var dig = Digitizer;
        var display = MappedDisplay;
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

    private static double Diagonal(double w, double h) => Math.Sqrt(w * w + h * h);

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
    private static string FormatLength(double mm) => TabletAboutInfo.FormatLength(mm, UnitsSettings.Current);
    private static string FormatSize(double wMm, double hMm) =>
        TabletAboutInfo.FormatSize(wMm, hMm, UnitsSettings.Current);

    /// <summary>Share of the full digitizer area covered by the effective area (width×height) — the
    /// ACTIVE AREA column of the "Area" row (the TABLET column is always 100%).</summary>
    public string ActiveAreaUsagePercentText => TabletArea is { FullWidth: > 0, FullHeight: > 0 } a
        ? $"{a.EffWidth * a.EffHeight / (a.FullWidth * a.FullHeight) * 100:0.0}%" : "—";

    /// <summary>The units preference changed: print the lengths again.</summary>
    public void Reprint()
    {
        OnPropertyChanged(nameof(ActiveAreaFullText));
        OnPropertyChanged(nameof(ActiveAreaUsedText));
        OnPropertyChanged(nameof(FullDiagonalText));
        OnPropertyChanged(nameof(UsedDiagonalText));
    }

    /// <summary>Drop a size edit the debounce is still holding (an explicit reload or a connection boundary), so
    /// the next <see cref="Refresh"/> puts the stored size back.</summary>
    public void CancelPending()
    {
        _sizeDebounce.CancelPending();
        _sizeEditPending = false;
    }

    /// <summary>Write now the size edit the debounce is still holding (Save).</summary>
    public Task FlushAsync() => _sizeDebounce.FlushAsync();

    /// <summary>Cancels, not flushes, a pending size edit: the tablet editor's close policy (#736).</summary>
    public void Dispose()
    {
        _sizeDebounce.Dispose();
        _applyGate.Dispose();
    }
}
