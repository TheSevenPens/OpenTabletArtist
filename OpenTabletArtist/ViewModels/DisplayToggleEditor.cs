using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop.Profiles;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The Display toggle tab: the stops the display toggle (the hotkey) steps through for this tablet, arranged by
/// dragging cards between the filmstrip and the tray of displays under it, or with the keyboard, and the
/// shortcut that runs it. Pulled out of <see cref="TabletDetailViewModel"/> as a feature editor (#751).
///
/// Each change is saved at once to OTA's own settings (<see cref="DisplayToggleSettings"/>), like the hotkeys,
/// so Save and Revert are not involved and this class never writes the OTD profile. It only reads the tablet
/// editor's state, through three delegates: the connected displays, the display picked on the Mapping tab,
/// and the profile (for whether the tablet is mapped to All displays). It holds no subscription: the tablet
/// editor calls <see cref="Refresh"/> when the displays, the pick or the profile change.
/// </summary>
public partial class DisplayToggleEditor : ObservableObject
{
    private readonly string _tablet;
    private readonly Func<IReadOnlyList<DisplayInfo>> _displays;
    private readonly Func<int?> _selectedDisplay;
    private readonly Func<Profile> _profile;

    public DisplayToggleEditor(string tablet, Func<IReadOnlyList<DisplayInfo>> displays,
        Func<int?> selectedDisplay, Func<Profile> profile)
    {
        _tablet = tablet;
        _displays = displays;
        _selectedDisplay = selectedDisplay;
        _profile = profile;
    }

    /// <summary>The stops in order, as numbers: a display's, or <see cref="DisplayToggleStops.AllDisplaysNumber"/>
    /// for All displays. Only stops that are connected now; see <see cref="DisplayToggleSettings.Stops"/>.</summary>
    public IReadOnlyList<int> StopNumbers =>
        DisplayToggleSettings.Stops(_tablet, _displays()).Select(s => s.Number).ToList();

    /// <summary>Put a stop at a place in the cycle, from the tray (adding it) or from the strip (moving it).</summary>
    [RelayCommand]
    private void PlaceStop(DisplayTogglePlacement placement) =>
        Save(DisplayToggleStops.Place(StopNumbers, DisplayToggleSettings.StopOrder(_tablet),
            placement.Stop, placement.Index));

    [RelayCommand]
    private void RemoveStop(int stop) =>
        Save(DisplayToggleStops.Remove(StopNumbers, DisplayToggleSettings.StopOrder(_tablet), stop));

    /// <summary>A tray card pressed: in the cycle, it comes out; not in it, it goes on the end.</summary>
    [RelayCommand]
    private void ToggleStop(int stop)
    {
        var visible = StopNumbers;
        if (visible.Contains(stop)) RemoveStop(stop);
        else PlaceStop(new DisplayTogglePlacement(stop, visible.Count));
    }

    [RelayCommand]
    private void Clear() => Save([]);

    /// <summary>Back to the default: each connected display, in order, following displays as they come and go.</summary>
    [RelayCommand]
    private void Reset()
    {
        DisplayToggleSettings.Reset(_tablet);
        Refresh();
    }

    private void Save(IReadOnlyList<int> stops)
    {
        DisplayToggleSettings.SetStopOrder(_tablet, stops);
        Refresh();
    }

    /// <summary>The cycle with the displays connected now, e.g. "Display 1 → Display 2 → Display 1": the
    /// filmstrip's accessible name. With one display, why there is nothing to arrange.</summary>
    public string CycleText
    {
        get
        {
            var displays = _displays();
            if (displays.Count < 2)
                return "Only one display is connected, so the display toggle has nowhere else to go. Connect another display to use it.";
            var stops = DisplayToggleSettings.Stops(_tablet, displays);
            return stops.Count switch
            {
                0 => "The cycle is empty.",
                1 => $"{DisplayToggleStops.StopName(stops[0])} only.",
                _ => DisplayToggleStops.CycleText(stops),
            };
        }
    }

    /// <summary>Two or more displays, so there is something to arrange. With one, the page says why not.</summary>
    public bool HasStops => _displays().Count >= 2;

    /// <summary>Fewer than two stops, so there is nothing to toggle between: the page asks for two.</summary>
    public bool NeedsMoreStops => HasStops && StopNumbers.Count < 2;

    /// <summary>The Hotkeys page's model, so the tab can show and assign the display toggle shortcut. The
    /// same object the Hotkeys page draws, so a shortcut set in one place shows in the other. Null where
    /// there is no shell (tests, the designer); the shortcut row is then hidden.</summary>
    [ObservableProperty] private HotkeysViewModel? _hotkeys;

    /// <summary>The stop the tablet is on now, for the filmstrip to mark: a display's number,
    /// <see cref="DisplayToggleStops.AllDisplaysNumber"/> for All displays, or null when the mapping is on
    /// none of the stops (a custom area, or All displays while the toggle doesn't stop there).</summary>
    /// <remarks>A single display comes from the Mapping tab's pick, not the profile: picking one there sets
    /// the pick first and writes the profile after an await, and the strip should move with the pick. So the
    /// pick is read live, never cached.</remarks>
    public int? CurrentStop
    {
        get
        {
            var displays = _displays();
            if (_selectedDisplay() is { } n && displays.Any(d => d.Number == n)) return n;
            if (displays.Count >= 2 && StopNumbers.Contains(DisplayToggleStops.AllDisplaysNumber)
                && DisplayMappingApplier.CurrentlyMapped(_profile(), [DisplayToggleStops.AllDisplays(displays)], displays) != null)
                return DisplayToggleStops.AllDisplaysNumber;
            return null;
        }
    }

    /// <summary>Re-read everything the tab shows: after an edit here, and from the tablet editor when the
    /// connected displays, the Mapping tab's pick or the profile change.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(HasStops));
        OnPropertyChanged(nameof(StopNumbers));
        OnPropertyChanged(nameof(CycleText));
        OnPropertyChanged(nameof(NeedsMoreStops));
        OnPropertyChanged(nameof(CurrentStop));
    }
}
