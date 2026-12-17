namespace OpenTabletArtist.Domain;

/// <summary>The tabs of the DRIVER page: everything that is true of this PC as a whole, whichever tablet is in
/// use. Nothing here belongs to one tablet (that is the TABLET and PEN pages) or to this app's own preferences
/// (the APP page). Deep links name one of these. See docs/design/ux-terminology.md.</summary>
public enum DriverTab
{
    /// <summary>Whether OpenTabletDriver's daemon is running, and which one it is.</summary>
    Daemon,
    /// <summary>The plugins, one card each, with more on the two that send pressure and tilt to apps.</summary>
    Plugins,
    /// <summary>The VMulti driver, which the Windows Ink plugin needs. It is a Windows driver and not a plugin, so it has
    /// a tab of its own. Windows only.</summary>
    VMulti,
    /// <summary>Other tablet drivers that get in the way, and the tool that removes them. Windows only.</summary>
    Conflicts,
    /// <summary>Extra tablet configurations.</summary>
    Configs,
    /// <summary>The daemon's log.</summary>
    Console,
}
