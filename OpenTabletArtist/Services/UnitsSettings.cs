using System;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Services;

/// <summary>
/// The app-wide units preference (Settings → Theme → Units), kept in <see cref="AppSettings"/>. Metric
/// unless set. <see cref="Changed"/> lets pages already open re-print their lengths.
/// </summary>
public static class UnitsSettings
{
    public const string Key = "Units";

    public static MeasurementUnits Current =>
        AppSettings.Get(Key) == "imperial" ? MeasurementUnits.Imperial : MeasurementUnits.Metric;

    /// <summary>Raised after the preference changes. UI-thread only, like the Theme page that sets it.</summary>
    public static event Action? Changed;

    public static void Set(MeasurementUnits units)
    {
        if (units == Current) return;
        if (units == MeasurementUnits.Imperial) AppSettings.Set(Key, "imperial");
        else AppSettings.Remove(Key);
        Changed?.Invoke();
    }
}
