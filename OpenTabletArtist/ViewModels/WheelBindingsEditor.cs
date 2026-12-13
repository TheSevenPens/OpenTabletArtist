using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;
using OpenTabletArtist.Concurrency;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The Wheels tab: a row for each rotation direction and wheel button, the rotation thresholds, the master
/// enable (which stashes the bindings and clears them, like ExpressKeys), and the live flash. Pulled out of
/// <see cref="TabletDetailViewModel"/> as its second feature editor (#751).
///
/// It owns the rows, the enable state and its stash, the threshold debounce and the live-input sinks. The
/// tablet editor owns the profile and everything that writes it, so it hands in:
/// <list type="bullet">
/// <item><c>profile</c>: the live profile the rows are built from and the stash keys are named after;</item>
/// <item><c>applyChange</c>: its <c>ApplySettingsChange</c>, which changes the profile before it awaits the
/// apply and reloads after it, so that ordering stays where it is (#607);</item>
/// <item><c>makeRow</c>: the row factory it shares with ExpressKeys, which knows the output mode's rules;</item>
/// <item><c>noteThresholdEdit</c> / <c>thresholdSubmitted</c>: its draft tracking, so a held slider drag
/// counts as a pending edit.</item>
/// </list>
/// <see cref="LoadEnabledState"/> has to run before the first <see cref="Refresh"/>: a suspended wheel's rows
/// show the stash, read-only, and are built from the enable state.
/// </summary>
public partial class WheelBindingsEditor : ObservableObject, IDisposable
{
    /// <summary>Builds one binding row: wheel index, label, the stored binding, whether it can be edited, and
    /// what applying a new binding does.</summary>
    public delegate ButtonBinding RowFactory(int wheelIndex, string label, PluginSettingStore? store, bool canEdit,
        Func<int, AuxBinding, Task> apply);

    private readonly Func<Profile> _profile;
    private readonly bool _canApply;
    private readonly Func<Action<Profile>, Task> _applyChange;
    private readonly RowFactory _makeRow;
    private readonly Action _noteThresholdEdit;
    private readonly Action _thresholdSubmitted;

    // Thresholds change rapidly while a slider is dragged: debounce into one apply (and one rebuild) so the
    // slider isn't yanked out from under the drag.
    private readonly Dictionary<(int Wheel, bool Clockwise), double> _pendingThresholds = new();
    private readonly TrailingDebounce _thresholdDebounce = new(350, "wheel threshold");

    private bool _loadingEnabled;

    public WheelBindingsEditor(Func<Profile> profile, bool canApply, Func<Action<Profile>, Task> applyChange,
        RowFactory makeRow, Action noteThresholdEdit, Action thresholdSubmitted)
    {
        _profile = profile;
        _canApply = canApply;
        _applyChange = applyChange;
        _makeRow = makeRow;
        _noteThresholdEdit = noteThresholdEdit;
        _thresholdSubmitted = thresholdSubmitted;
    }

    private string EnabledKey => $"WheelEnabled:{_profile().Tablet}";
    private string BackupKey => $"WheelBackup:{_profile().Tablet}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWheels), nameof(NoWheels), nameof(ShowWheelControls))]
    private List<WheelEditor> _wheels = new();

    public bool HasWheels => Wheels.Count > 0;
    public bool NoWheels => Wheels.Count == 0;
    public bool ShowWheelControls => Wheels.Count > 0 && _canApply;

    /// <summary>Master enable for all wheel bindings (stash/restore, like ExpressKeys).</summary>
    [ObservableProperty] private bool _wheelEnabled = true;

    /// <summary>Read the stored enable state without acting on it. Runs before the first <see cref="Refresh"/>.</summary>
    public void LoadEnabledState()
    {
        _loadingEnabled = true;
        try { WheelEnabled = AppSettings.Get(EnabledKey) != "false"; }
        finally { _loadingEnabled = false; }
    }

    /// <summary>Live wheel bindings, or the stashed set while wheels are suspended (so the greyed editor still
    /// shows what will come back).</summary>
    private List<WheelBindingSettings> EffectiveBindings()
    {
        if (!WheelEnabled && ReadStash() is { } stashed) return stashed;
        return _profile().BindingSettings.WheelBindings;
    }

    private List<WheelBindingSettings>? ReadStash()
    {
        var backup = AppSettings.Get(BackupKey);
        if (string.IsNullOrEmpty(backup)) return null;
        try { return JsonConvert.DeserializeObject<List<WheelBindingSettings>>(backup); }
        catch { return null; /* corrupt stash */ }
    }

    /// <summary>Rebuild the rows from the profile (or the stash). Called by the tablet editor's reload.</summary>
    public void Refresh()
    {
        var wheels = EffectiveBindings();
        var canEdit = _canApply && WheelEnabled;
        var list = new List<WheelEditor>();
        bool multi = wheels.Count > 1;
        for (int w = 0; w < wheels.Count; w++)
        {
            var ws = wheels[w];
            int wi = w;
            // Physical rotation runs opposite to OTD's reported direction on tested rings (the Wacom Intuos Pro
            // ring's position increments counter-clockwise), so our "Clockwise" maps to OTD's
            // CounterClockwiseRotation and vice versa. WheelEditor's live flash is inverted to match, and
            // PersistThresholdsAsync swaps the threshold fields the same way.
            var cw = _makeRow(wi, "Clockwise", ws.CounterClockwiseRotation, canEdit,
                (_, b) => ApplyRotationAsync(wi, false, b));
            var ccw = _makeRow(wi, "Counter-clockwise", ws.ClockwiseRotation, canEdit,
                (_, b) => ApplyRotationAsync(wi, true, b));
            var buttons = new List<ButtonBinding>();
            for (int b = 0; b < ws.WheelButtons.Count; b++)
            {
                int bi = b;
                var label = ws.WheelButtons.Count > 1 ? $"Button {b + 1}" : "Wheel button";
                buttons.Add(_makeRow(wi, label, ws.WheelButtons[b], canEdit,
                    (_, bind) => ApplyButtonAsync(wi, bi, bind)));
            }
            list.Add(new WheelEditor(
                wheelIndex: wi,
                title: multi ? $"Wheel {w + 1}" : "Wheel",
                showTitle: multi,
                clockwise: cw, counterClockwise: ccw, buttons: buttons,
                clockwiseThreshold: ws.CounterClockwiseActivationThreshold,       // physical CW ↔ OTD CCW
                counterClockwiseThreshold: ws.ClockwiseActivationThreshold,
                stepSizeDegrees: ws.StepSize,
                applyThreshold: canEdit ? ApplyThresholdAsync : null));
        }
        Wheels = list;
    }

    private Task ApplyRotationAsync(int wheelIndex, bool clockwise, AuxBinding binding)
    {
        if (!WheelEnabled) return Task.CompletedTask;
        var store = AuxKeyBinding.MakeBinding(binding); // null = unbound
        return _applyChange(p =>
        {
            var wheels = p.BindingSettings.WheelBindings;
            if (wheelIndex < 0 || wheelIndex >= wheels.Count) return;
            if (clockwise) wheels[wheelIndex].ClockwiseRotation = store;
            else wheels[wheelIndex].CounterClockwiseRotation = store;
        });
    }

    private Task ApplyButtonAsync(int wheelIndex, int buttonIndex, AuxBinding binding)
    {
        if (!WheelEnabled) return Task.CompletedTask;
        var store = AuxKeyBinding.MakeBinding(binding); // null = unbound
        return _applyChange(p =>
        {
            var wheels = p.BindingSettings.WheelBindings;
            if (wheelIndex < 0 || wheelIndex >= wheels.Count) return;
            var buttons = wheels[wheelIndex].WheelButtons;
            if (buttonIndex >= 0 && buttonIndex < buttons.Count) buttons[buttonIndex] = store!;
        });
    }

    private Task ApplyThresholdAsync(int wheelIndex, bool clockwise, double degrees)
    {
        _pendingThresholds[(wheelIndex, clockwise)] = degrees;
        _noteThresholdEdit();
        _thresholdDebounce.Schedule(PersistThresholdsAsync);
        return Task.CompletedTask;
    }

    private async Task PersistThresholdsAsync()
    {
        _thresholdSubmitted();
        if (_pendingThresholds.Count == 0 || !WheelEnabled) return;
        var pending = new Dictionary<(int Wheel, bool Clockwise), double>(_pendingThresholds);
        _pendingThresholds.Clear();
        await _applyChange(p =>
        {
            var wheels = p.BindingSettings.WheelBindings;
            foreach (var (key, deg) in pending)
            {
                if (key.Wheel < 0 || key.Wheel >= wheels.Count) continue;
                // physical clockwise ↔ OTD CounterClockwise (see Refresh)
                if (key.Clockwise) wheels[key.Wheel].CounterClockwiseActivationThreshold = (float)deg;
                else wheels[key.Wheel].ClockwiseActivationThreshold = (float)deg;
            }
        });
    }

    partial void OnWheelEnabledChanged(bool value)
    {
        if (_loadingEnabled) return;
        _ = SetEnabledAsync(value);
    }

    private async Task SetEnabledAsync(bool enabled)
    {
        if (!_canApply) return;
        AppSettings.Set(EnabledKey, enabled ? "true" : "false");
        if (!enabled)
        {
            // Suspend: stash the current bindings, then clear them so the wheel does nothing.
            AppSettings.Set(BackupKey, JsonConvert.SerializeObject(_profile().BindingSettings.WheelBindings));
            await _applyChange(ClearBindings);
        }
        else
        {
            // Resume: restore the stashed rotation/button bindings (if any), then drop the stash.
            var backup = AppSettings.Get(BackupKey);
            await _applyChange(p =>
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
            AppSettings.Set(BackupKey, "");
        }
    }

    // The "Clear all" button and its command are gone (#wheel-row-actions): every row clears itself now, and a
    // wheel has three rows at most. ClearBindings stays: the enable toggle's suspend path uses it to empty the
    // bindings after stashing them.
    private static void ClearBindings(Profile p)
    {
        foreach (var w in p.BindingSettings.WheelBindings)
        {
            w.ClockwiseRotation = null;
            w.CounterClockwiseRotation = null;
            for (int b = 0; b < w.WheelButtons.Count; b++) w.WheelButtons[b] = null!;
        }
    }

    // ── Live feedback: flash the matching rotation row / light a pressed wheel button ──

    /// <summary>Light each wheel button the tablet reports pressed, and unlight the rest.</summary>
    public void OnWheelButtons(bool[][] states)
    {
        for (int w = 0; w < Wheels.Count; w++)
        {
            var buttons = Wheels[w].Buttons;
            var wheelStates = w < states.Length ? states[w] : Array.Empty<bool>();
            for (int b = 0; b < buttons.Count; b++)
                buttons[b].IsPressed = b < wheelStates.Length && wheelStates[b];
        }
    }

    public void OnWheelPositions(uint?[] positions)
    {
        for (int w = 0; w < Wheels.Count && w < positions.Length; w++)
            Wheels[w].OnAbsolutePosition(positions[w]);
    }

    public void OnWheelDeltas(int[] deltas)
    {
        for (int w = 0; w < Wheels.Count && w < deltas.Length; w++)
            Wheels[w].OnRelativeDelta(deltas[w]);
    }

    public void ClearLiveState()
    {
        foreach (var w in Wheels) w.ClearLiveState();
    }

    /// <summary>Drop a threshold the debounce is still holding (an explicit reload or a connection boundary).</summary>
    public void CancelPending()
    {
        _thresholdDebounce.CancelPending();
        _pendingThresholds.Clear();
    }

    /// <summary>Write now what the debounce is still holding (Save).</summary>
    public Task FlushAsync() => _thresholdDebounce.FlushAsync();

    /// <summary>Cancels, not flushes, a pending write: the tablet editor's close policy (#736).</summary>
    public void Dispose() => _thresholdDebounce.Dispose();
}
