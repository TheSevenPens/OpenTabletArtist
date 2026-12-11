using System;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// The user's pen-output choice on Windows: Automatic (the default), always Windows Pen Pointer, or always
/// VMulti + Windows Ink. Stored in OTA's own settings, not OTD's. See docs/design/windows-pen-pointer.md.
/// </summary>
public static class PenOutputSettings
{
    internal const string PreferenceKey = "PenOutputPreference";

    /// <summary>Raised when the preference changes.</summary>
    public static event Action? Changed;

    /// <summary>The stored preference. Anything missing or unrecognised reads as Automatic.</summary>
    public static PenOutputPreference Preference
    {
        get => Parse(AppSettings.Get(PreferenceKey));
        set
        {
            if (value == Preference) return;
            if (value == PenOutputPreference.Automatic) AppSettings.Remove(PreferenceKey);
            else AppSettings.Set(PreferenceKey, value.ToString());
            Changed?.Invoke();
        }
    }

    /// <summary>Reads a stored value. Exact enum names only (case-insensitive); numbers and unknown names
    /// fall back to Automatic so a corrupt value can never force a method.</summary>
    internal static PenOutputPreference Parse(string? stored) =>
        stored != null
        && !int.TryParse(stored, out _)
        && Enum.TryParse<PenOutputPreference>(stored, ignoreCase: true, out var p)
        && Enum.IsDefined(p)
            ? p
            : PenOutputPreference.Automatic;
}
