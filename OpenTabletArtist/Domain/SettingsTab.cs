namespace OpenTabletArtist.Domain;

/// <summary>Pivots of the SETTINGS tabbed page — OpenTabletArtist's own preferences (Zune Phase 2 merges).
/// <b>Theme</b> shows as "THEME". <b>System</b> holds OS-specific integration
/// capabilities — Startup + Shortcut on Windows, the application-menu-entry (.desktop) card on Linux — so it
/// shows on both and is hidden only on macOS. Drivers moved to ADVANCED → DRIVERS, and Dev to ADVANCED → DEV. Deep-links to a
/// merged-away page target its containing pivot. See docs/design/ux-terminology.md and zune-redesign.md.</summary>
public enum SettingsTab
{
    Presets = 0,       // moved in from a top-level nav node (#571).
    // Value 1 was the retired per-app presets tab; keep remaining persisted values stable.
    Hotkeys = 2,
    Theme = 3,         // labelled "THEME" in the rail.
    System = 4,        // Zune merge: Startup + Shortcut.
    // Value 5 was Drivers, now ADVANCED → DRIVERS.
    // Value 6 was Developer ("DEV"), now ADVANCED → DEV: it is not a setting an artist changes.
}
