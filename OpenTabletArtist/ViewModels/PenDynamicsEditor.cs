using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Concurrency;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// Pen dynamics: the pressure curve (with its softness and deadzone sliders and presets), pressure and position
/// smoothing, and the live processed-pressure read-out. Shown on the pen page's pressure &amp;
/// smoothing tab (DynamicsView). Pulled out of <see cref="TabletDetailViewModel"/> as its third feature
/// editor (#751).
///
/// It owns its state, its 400 ms debounce, its load suppression and the stateful processor behind the live dot.
/// The tablet editor owns the profile, so it hands in <c>noteEdit</c>, called as soon as the user changes
/// something (so draft tracking and pending-edit state see it before the debounce runs), and <c>persist</c>, called
/// once the debounce settles with the dynamics to write. The views keep the tablet editor as their DataContext,
/// since they also show its live pen state, and reach these through its <c>Dynamics</c> property.
///
/// <see cref="Load"/> is the only way a stored value comes in, and it never schedules a write: a load that changes
/// what is shown (opening the editor, adopting someone else's edit, a clamp to a slider's ceiling) must not be
/// echoed back as one.
/// </summary>
public partial class PenDynamicsEditor : ObservableObject, IDisposable
{
    private readonly Action _noteEdit;
    private readonly Func<PenDynamicsSettings, Task> _persist;
    private readonly TrailingDebounce _debounce = new(400, "pen dynamics");
    private bool _loading;

    public PenDynamicsEditor(Action noteEdit, Func<PenDynamicsSettings, Task> persist)
    {
        _noteEdit = noteEdit;
        _persist = persist;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CutBelowMinimum), nameof(Softness), nameof(Deadzone), nameof(ShowLiveProcessed))]
    private PressureCurveSettings _curve = PressureCurveSettings.Default;

    /// <summary>Whether the dynamics can be edited at all: false for a read-only editor (no apply action).</summary>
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PressureSmoothingText), nameof(ShowLiveProcessed))]
    private double _pressureSmoothing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionSmoothingText))]
    private double _positionSmoothing;

    [ObservableProperty] private bool _smoothAfterCurve = true;

    // The Pen Dynamics filter is always enabled internally (#dynamics-always-on); there's no on/off toggle.
    // Users neutralize dynamics by leaving the curve linear and smoothing at 0 (a genuine no-op).
    /// <summary>The dynamics as the tab shows them now, unsaved edits included.</summary>
    public PenDynamicsSettings Current => new(Curve, PressureSmoothing, PositionSmoothing, SmoothAfterCurve);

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

    /// <summary>Show what is stored (or the defaults when nothing is), without writing it back.</summary>
    public void Load(PenDynamicsSettings? stored, bool canEdit)
    {
        var dynamics = stored ?? PenDynamicsSettings.Default;
        _loading = true;
        try
        {
            Curve = dynamics.Curve;
            // Clamp both to their slider ceilings (#487, #496) so a profile saved with a heavier value (or one
            // set by another tool) reads back within the usable range.
            PressureSmoothing = Math.Min(dynamics.PressureSmoothing, PenSmoothing.MaxPressureSmoothingAmount);
            PositionSmoothing = Math.Min(dynamics.PositionSmoothing, PenSmoothing.MaxPositionSmoothingAmount);
            // Order is no longer user-configurable (#558): pressure smoothing always runs after the curve.
            SmoothAfterCurve = true;
        }
        finally
        {
            _loading = false;
        }
        CanEditPressure = canEdit;
        OnPropertyChanged(nameof(ShowLiveProcessed));
    }

    partial void OnCurveChanged(PressureCurveSettings value) => ScheduleWrite();
    partial void OnPressureSmoothingChanged(double value) => ScheduleWrite();
    partial void OnPositionSmoothingChanged(double value) => ScheduleWrite();
    partial void OnSmoothAfterCurveChanged(bool value) => ScheduleWrite();

    /// <summary>Debounce rapid edits (node drags / slider) into a single daemon apply.</summary>
    private void ScheduleWrite()
    {
        if (_loading || !CanEditPressure) return;
        _noteEdit();
        _debounce.Schedule(() => _persist(Current));
    }

    /// <summary>Quick-start curve presets (#103): a Soft→Hard ramp shown as curve thumbnails. The parameter is the
    /// target <see cref="PressureCurveSettings.Softness"/> (0 = linear, &gt;0 soft/concave, &lt;0 hard/convex);
    /// everything else resets to Default so a preset is a clean starting point.</summary>
    [RelayCommand]
    private void ApplyPreset(string softness) => Curve = PressureCurveSettings.Default with
    {
        Softness = double.Parse(softness, System.Globalization.CultureInfo.InvariantCulture),
    };

    // ── Live processed pressure (#559) ──
    // The raw pressure run through the SAME pipeline the daemon's Pen Dynamics filter uses (curve, then EMA
    // smoothing) via a stateful processor fed each pen sample. So the processed dot reflects smoothing's lag too,
    // not just the curve. (Its exact magnitude tracks the UI sample rate, which may be coarser than the daemon's.)
    private readonly PenDynamicsProcessor _liveProcessor = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveProcessedText))]
    private double? _liveProcessed;

    public string LiveProcessedText => LiveProcessed is { } v ? v.ToString("0.0000") : "—";

    /// <summary>Whether pen dynamics actually change the pressure, so the bar shows a processed dot.</summary>
    public bool ShowLiveProcessed => Current.CurveShapesPressure || Current.HasPressureSmoothing || GateButton > 0;

    /// <summary>The pen button that has to be held for the pen to press, or 0 (#471). The tablet editor sets it;
    /// here it only decides what the live preview shows, as the gate filter runs before the dynamics.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLiveProcessed))]
    private int _gateButton;

    /// <summary>Run one pen-down sample's raw pressure (0..1) through the dynamics as they are now, and return the
    /// processed value. Settings are refreshed each sample to track live edits. Same rule as the daemon's filter:
    /// a sample the curve maps to nothing (hover, the dead zone) is zero pressure and resets the smoothing, so
    /// smoothing's tail from the last stroke doesn't keep the value above zero under a pen that reports hover
    /// pressure.</summary>
    public double ProcessLive(double raw)
    {
        _liveProcessor.Settings = Current;
        LiveProcessed = _liveProcessor.ProcessSample(raw);
        return LiveProcessed.Value;
    }

    /// <summary>The pen lifted or the stream stopped: clear the dot, and start the next press crisp, matching the
    /// filter.</summary>
    public void ResetLive()
    {
        _liveProcessor.ResetPressure();
        LiveProcessed = null;
    }

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    /// <summary>Drop a write the debounce is still holding (an explicit reload or a connection boundary).</summary>
    public void CancelPending() => _debounce.CancelPending();

    /// <summary>Write now what the debounce is still holding (Save).</summary>
    public Task FlushAsync() => _debounce.FlushAsync();

    /// <summary>Cancels, not flushes, a pending write: the tablet editor's close policy (#736).</summary>
    public void Dispose() => _debounce.Dispose();
}
