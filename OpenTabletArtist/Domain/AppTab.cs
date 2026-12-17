namespace OpenTabletArtist.Domain;

/// <summary>The tabs of the APP page: OpenTabletArtist's own preferences, which no tablet or driver setting
/// depends on. Deep links name one of these. See docs/design/ux-terminology.md.</summary>
public enum AppTab
{
    Theme,
    /// <summary>Millimeters or inches.</summary>
    Units,
    Hotkeys,
    /// <summary>How the app fits into the system: start with Windows and the Start-menu shortcut, or the
    /// application-menu entry on Linux. Not shown on macOS.</summary>
    Startup,
    /// <summary>"DEV": warnings, config errors and other test aids.</summary>
    Developer,
}
