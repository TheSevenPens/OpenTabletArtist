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
}
