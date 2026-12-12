namespace OpenTabletArtist.Domain;

/// <summary>Pivots of the ADVANCED tabbed page (Zune Phase 2 merges): <b>Daemon</b> (daemon status),
/// <b>Console</b> (the daemon log), <b>Configs</b>,
/// <b>Diagnostics</b>, <b>Plugins</b> (with the pen-output status on Windows; it had its own Output pivot for a while), <b>Drivers</b> (driver cleanup + the VMulti driver, Windows only),
/// <b>Developer</b> (shown as "DEV", last; it was a SETTINGS tab until it was moved here, since it holds test aids, not settings).
/// The VMulti driver had a pivot here until #vmulti-to-drivers moved it to SETTINGS → DRIVERS, beside
/// driver cleanup; that DRIVERS pivot then moved here from SETTINGS. Windows Ink left for Plugins before it. Deep-links to a merged-away page target its containing pivot. See docs/design/ux-terminology.md and zune-redesign.md.</summary>
public enum AdvancedTab
{
    Daemon = 0,               // daemon status + version
    CustomTabletConfigs = 2,
    Diagnostics = 3,
    Plugins = 4,
    Filters = 6,              // every tablet's filters (developer view, #1049)
    Console = 5,              // the daemon Console log (its own tab, next to Daemon in the rail)
    // 7 was Output: the pen-output status, now in Plugins' right column. Not reused.
    Drivers = 8,              // driver cleanup + VMulti (Windows only; moved in from SETTINGS)
    Developer = 9,            // "DEV": warnings, config errors and other test aids (moved in from SETTINGS)
}
