using System.Collections.Generic;
using System.Linq;

namespace OpenTabletArtist.Domain;

/// <summary>
/// The places the display toggle steps through. By default that is each display on its own
/// (Display 1 → Display 2 → …). A tablet can also include ALL displays as one stop, put first:
/// All displays → Display 1 → Display 2 → …. Choosing exactly which displays take part is #1084.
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
