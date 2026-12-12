using System.Collections.Generic;
using System.Linq;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Services;

/// <summary>
/// Per-tablet display-toggle preferences, kept in OTA's own <see cref="AppSettings"/> (OTD's settings
/// have nowhere to put them). Saved as soon as they change, like the hotkeys, rather than waiting for Save.
/// </summary>
public static class DisplayToggleSettings
{
    public static string IncludeAllDisplaysKey(string tablet) => $"DisplayToggle:IncludeAllDisplays:{tablet}";

    /// <summary>Whether the toggle also stops at "All displays" for this tablet. Off unless set.</summary>
    public static bool IncludesAllDisplays(string tablet) =>
        AppSettings.Get(IncludeAllDisplaysKey(tablet)) == "true";

    public static void SetIncludesAllDisplays(string tablet, bool value)
    {
        if (value) AppSettings.Set(IncludeAllDisplaysKey(tablet), "true");
        else AppSettings.Remove(IncludeAllDisplaysKey(tablet));
    }

    public static string StopOrderKey(string tablet) => $"DisplayToggle:Stops:{tablet}";

    /// <summary>The saved stops in order — display numbers, <see cref="DisplayToggleStops.AllDisplaysNumber"/>
    /// for All displays — or null when this tablet has none saved and follows the connected displays. An
    /// empty list is a real answer: every stop was taken out.</summary>
    public static IReadOnlyList<int>? StopOrder(string tablet)
    {
        var raw = AppSettings.Get(StopOrderKey(tablet));
        if (raw == null) return null;
        return raw.Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries)
            .Select(p => int.TryParse(p, out int n) && n >= 0 ? n : -1)
            .Where(n => n >= 0)
            .Distinct()
            .ToList();
    }

    public static void SetStopOrder(string tablet, IEnumerable<int> stops) =>
        AppSettings.Set(StopOrderKey(tablet), string.Join(",", stops));

    /// <summary>Back to following the connected displays, each on its own: both keys go.</summary>
    public static void Reset(string tablet)
    {
        AppSettings.Remove(StopOrderKey(tablet));
        AppSettings.Remove(IncludeAllDisplaysKey(tablet));
    }

    /// <summary>The stops this tablet's toggle steps through with <paramref name="displays"/> connected.</summary>
    public static IReadOnlyList<DisplayInfo> Stops(string tablet, IReadOnlyList<DisplayInfo> displays) =>
        DisplayToggleStops.Resolve(displays, StopOrder(tablet), IncludesAllDisplays(tablet));
}
