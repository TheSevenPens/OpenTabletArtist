using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenTabletArtist.Domain;

/// <summary>Where a stop goes in the display toggle's cycle: <see cref="Stop"/> is a display number (or
/// <see cref="DisplayToggleStops.AllDisplaysNumber"/>), <see cref="Index"/> its place among the stops shown.</summary>
public readonly record struct DisplayTogglePlacement(int Stop, int Index);

/// <summary>
/// The places the display toggle steps through. By default that is each display on its own
/// (Display 1 → Display 2 → …), or with the older "All displays" choice, All displays first and then each
/// display. A tablet that has been arranged on the Display toggle tab instead keeps its own list: any of
/// the displays and All displays, in any order (#1084). <see cref="Resolve"/> turns either into stops.
/// </summary>
public static class DisplayToggleStops
{
    /// <summary>The <see cref="DisplayInfo.Number"/> of the "All displays" stop. Windows numbers
    /// displays from 1, so 0 cannot collide with a real one.</summary>
    public const int AllDisplaysNumber = 0;

    /// <summary>One pseudo-display covering the bounding box of every connected display. Mapping to it
    /// through <see cref="DisplayMappingApplier.ApplyToProfile"/> spans the whole desktop. Its corner is the
    /// desktop's top-left, so <see cref="DisplayMappingApplier.MappedCenter"/> and
    /// <see cref="DisplayMappingApplier.CurrentlyMapped"/> treat it like any other display.</summary>
    public static DisplayInfo AllDisplays(IReadOnlyList<DisplayInfo> displays)
    {
        int minX = displays.Min(d => d.X), minY = displays.Min(d => d.Y);
        int maxX = displays.Max(d => d.X + d.Width), maxY = displays.Max(d => d.Y + d.Height);
        return new DisplayInfo(AllDisplaysNumber, "All displays", maxX - minX, maxY - minY, minX, minY, IsPrimary: false);
    }

    /// <summary>The stops in cycle order. "All displays" is only added when there are at least two
    /// displays: with one, it would be the same area as that display.</summary>
    public static IReadOnlyList<DisplayInfo> Stops(IReadOnlyList<DisplayInfo> displays, bool includeAllDisplays) =>
        includeAllDisplays && displays.Count >= 2
            ? [AllDisplays(displays), .. displays]
            : displays;

    /// <summary>The stops for a tablet. With no saved <paramref name="order"/> the toggle follows the connected
    /// displays (<see cref="Stops"/>), so a display plugged in later joins it. With one, the stops are the
    /// saved numbers in their saved order — <see cref="AllDisplaysNumber"/> for All displays — keeping only
    /// those connected now, once each. All displays needs two displays, as in <see cref="Stops"/>.</summary>
    public static IReadOnlyList<DisplayInfo> Resolve(IReadOnlyList<DisplayInfo> displays, IReadOnlyList<int>? order,
        bool includeAllDisplays)
    {
        if (order == null) return Stops(displays, includeAllDisplays);
        var stops = new List<DisplayInfo>();
        foreach (int number in order.Distinct())
        {
            if (number == AllDisplaysNumber)
            {
                if (displays.Count >= 2) stops.Add(AllDisplays(displays));
            }
            else if (displays.FirstOrDefault(d => d.Number == number) is { } d) stops.Add(d);
        }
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

    /// <summary>A short name for a stop: "All displays", or "Display N".</summary>
    public static string StopName(DisplayInfo stop) =>
        stop.Number == AllDisplaysNumber ? "All displays" : $"Display {stop.Number}";

    /// <summary>The cycle written out, e.g. "Display 1 → Display 2 → Display 1". Empty with fewer than
    /// two stops, since there is nothing to toggle between.</summary>
    public static string CycleText(IReadOnlyList<DisplayInfo> stops) =>
        stops.Count < 2
            ? ""
            : string.Join(" → ", stops.Select(StopName)) + " → " + StopName(stops[0]);
}
