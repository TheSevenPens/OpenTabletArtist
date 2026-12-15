using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenTabletArtist.Domain;

/// <summary>Where a stop goes in the display toggle's cycle: <see cref="Stop"/> is a display number,
/// <see cref="Index"/> its place among the stops shown.</summary>
public readonly record struct DisplayTogglePlacement(int Stop, int Index);

/// <summary>
/// The places the display toggle steps through. By default that is each display on its own
/// (Display 1 → Display 2 → …). A tablet that has been arranged on the Display toggle tab instead keeps its
/// own list: any of the displays, in any order (#1084). <see cref="Resolve"/> turns either into stops.
/// </summary>
/// <remarks>Every stop is one whole display, because that is the only mapping OTA supports. v0.86.0 also
/// offered "All displays", which the Mapping tab then reported as an incorrect mapping; it was saved as 0,
/// which no display has, so a saved one is dropped like any display that isn't connected.</remarks>
public static class DisplayToggleStops
{
    /// <summary>The stops for a tablet. With no saved <paramref name="order"/> the toggle follows the connected
    /// displays, so a display plugged in later joins it. With one, the stops are the saved numbers in their
    /// saved order, keeping only those connected now, once each.</summary>
    public static IReadOnlyList<DisplayInfo> Resolve(IReadOnlyList<DisplayInfo> displays, IReadOnlyList<int>? order)
    {
        if (order == null) return displays;
        var stops = new List<DisplayInfo>();
        foreach (int number in order.Distinct())
            if (displays.FirstOrDefault(d => d.Number == number) is { } d) stops.Add(d);
        return stops;
    }

    /// <summary>The list to save after <paramref name="stop"/> is put at <paramref name="index"/> of the
    /// <paramref name="visible"/> stops (moving it if it is there already). Saved numbers that are not
    /// connected now (<paramref name="saved"/> minus <paramref name="visible"/>) are kept, at the end, so
    /// unplugging a display and arranging the rest does not forget it.</summary>
    public static IReadOnlyList<int> Place(IReadOnlyList<int> visible, IReadOnlyList<int>? saved, int stop, int index)
    {
        var list = visible.ToList();
        int old = list.IndexOf(stop);
        if (old >= 0)
        {
            list.RemoveAt(old);
            if (old < index) index--;
        }
        list.Insert(Math.Clamp(index, 0, list.Count), stop);
        return WithMissing(list, visible, saved);
    }

    /// <summary>The list to save after <paramref name="stop"/> is taken out of the cycle.</summary>
    public static IReadOnlyList<int> Remove(IReadOnlyList<int> visible, IReadOnlyList<int>? saved, int stop) =>
        WithMissing(visible.Where(n => n != stop).ToList(), visible, saved);

    private static IReadOnlyList<int> WithMissing(List<int> list, IReadOnlyList<int> visible, IReadOnlyList<int>? saved)
    {
        if (saved != null)
            foreach (int n in saved)
                if (!visible.Contains(n) && !list.Contains(n)) list.Add(n);
        return list;
    }

    /// <summary>A short name for a stop: "Display N".</summary>
    public static string StopName(DisplayInfo stop) => $"Display {stop.Number}";

    /// <summary>The cycle written out, e.g. "Display 1 → Display 2 → Display 1". Empty with fewer than
    /// two stops, since there is nothing to toggle between.</summary>
    public static string CycleText(IReadOnlyList<DisplayInfo> stops) =>
        stops.Count < 2
            ? ""
            : string.Join(" → ", stops.Select(StopName)) + " → " + StopName(stops[0]);
}
