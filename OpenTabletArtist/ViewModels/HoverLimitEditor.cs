using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Concurrency;
using OpenTabletArtist.Services;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The Hover tab (#188, #311): a limit on how far the pen may lift before the cursor stops tracking, and the
/// near-proximity gate. Pulled out of <see cref="TabletDetailViewModel"/> as the first feature editor (#751).
///
/// It owns its state, its debounce and its load suppression. The tablet editor owns the profile, so it hands
/// in two things: <c>noteEdit</c>, called as soon as the user changes something (so the editor's draft
/// tracking and pending-edit state see it before the debounce runs), and <c>persist</c>, called once the
/// debounce settles with what to write.
///
/// <see cref="Load"/> is the only way a stored value comes in, and it never schedules a write: a load that
/// changes what is shown (opening the editor on a stored profile, adopting someone else's edit) must not be
/// echoed back as one.
/// </summary>
public partial class HoverLimitEditor : ObservableObject, IDisposable
{
    /// <summary>A sensible mid-point for when the limit is first turned on (range 0-255).</summary>
    public const int DefaultMaxHoverDistance = 127;

    /// <summary>What a settled edit writes: the slider as a whole hover distance, and the two switches.</summary>
    public readonly record struct Values(int MaxHoverDistance, bool Enabled, bool NearProximityOnly);

    private readonly Action _noteEdit;
    private readonly Func<Values, Task> _persist;
    private readonly TrailingDebounce _debounce = new(400, "hover");
    private bool _loading;

    public HoverLimitEditor(Action noteEdit, Func<Values, Task> persist)
    {
        _noteEdit = noteEdit;
        _persist = persist;
    }

    public int HoverDistanceMax => HoverProfile.MaxDistance;

    /// <summary>The hover limit a reset goes back to: OTA's own recommendation, since OTD has no such filter (#1048).</summary>
    public double MaxHoverDistanceDefault => DefaultMaxHoverDistance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoverControlsOpacity))]
    private bool _hoverLimitEnabled;

    /// <summary>Whether the tab can be edited at all: false for a read-only editor (no apply action).</summary>
    [ObservableProperty] private bool _canEditHover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MaxHoverDistanceText))]
    private double _maxHoverDistance = DefaultMaxHoverDistance;

    /// <summary>Only track while the pen is in the tablet's near-proximity band (Wacom's default). (#311)</summary>
    [ObservableProperty] private bool _nearProximityOnly;

    public string MaxHoverDistanceText => ((int)MaxHoverDistance).ToString();

    /// <summary>Dim the hover controls when the limit is off so they read as inactive (like Dynamics).</summary>
    public double HoverControlsOpacity => HoverLimitEnabled ? 1.0 : 0.4;

    /// <summary>Show what is stored (or the defaults when nothing is), without writing it back.</summary>
    public void Load(HoverProfile.HoverData? stored, bool canEdit)
    {
        _loading = true;
        try
        {
            MaxHoverDistance = stored?.MaxHoverDistance ?? DefaultMaxHoverDistance;
            HoverLimitEnabled = stored?.Enabled ?? false;
            NearProximityOnly = stored?.NearProximityOnly ?? false;
        }
        finally
        {
            _loading = false;
        }
        CanEditHover = canEdit;
    }

    partial void OnHoverLimitEnabledChanged(bool value) => ScheduleWrite();
    partial void OnNearProximityOnlyChanged(bool value) => ScheduleWrite();
    partial void OnMaxHoverDistanceChanged(double value) => ScheduleWrite();

    private void ScheduleWrite()
    {
        if (_loading || !CanEditHover) return;
        _noteEdit();
        _debounce.Schedule(() => _persist(new Values((int)MaxHoverDistance, HoverLimitEnabled, NearProximityOnly)));
    }

    /// <summary>Drop a write the debounce is still holding (an explicit reload or a connection boundary).</summary>
    public void CancelPending() => _debounce.CancelPending();

    /// <summary>Write now what the debounce is still holding (Save).</summary>
    public Task FlushAsync() => _debounce.FlushAsync();

    /// <summary>Cancels, not flushes, a pending write: the tablet editor's close policy (#736).</summary>
    public void Dispose() => _debounce.Dispose();
}
