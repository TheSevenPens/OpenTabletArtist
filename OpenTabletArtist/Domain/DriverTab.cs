namespace OpenTabletArtist.Domain;

/// <summary>The tabs of the DRIVER page: everything that is true of this PC as a whole, whichever tablet is in
/// use. Nothing here belongs to one tablet (that is the TABLET and PEN pages) or to this app's own preferences
/// (the APP page). Deep links name one of these. See docs/design/ux-terminology.md.</summary>
public enum DriverTab
{
    /// <summary>Whether OpenTabletDriver's daemon is running, and which one it is.</summary>
    Daemon,
    /// <summary>Installed plugins and, on Windows, the two pen-output methods with the VMulti driver.</summary>
    Plugins,
    /// <summary>Other tablet drivers that get in the way, and the tool that removes them. Windows only.</summary>
    Conflicts,
    /// <summary>Extra tablet configurations.</summary>
    Configs,
    /// <summary>The daemon's log.</summary>
    Console,
}
