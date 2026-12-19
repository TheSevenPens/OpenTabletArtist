namespace OpenTabletArtist.Domain;

/// <summary>What the connect step does with one plugin (docs/design/bundled-plugins.md).</summary>
public enum BundledPluginAction
{
    /// <summary>Leave the plugins folder as it is.</summary>
    None,
    /// <summary>The plugin is missing: copy the bundled one in. The daemon can load it without a restart.</summary>
    Install,
    /// <summary>Another copy is there and it's OTA's to replace: copy the bundled one over it. The daemon has
    /// already loaded the old one, so it takes a restart.</summary>
    Replace,
    /// <summary>Another version is there and someone other than OTA put it there: leave it, and let Health say so.</summary>
    Warn,
}

/// <summary>
/// The plugin version policy, kept free of files and settings so every row of it can be tested.
/// OTA runs the plugin versions it was released and tested with (docs/design/bundled-plugins.md).
/// </summary>
public static class BundledPluginPolicy
{
    /// <summary>
    /// A pen-output plugin (Windows Ink, Windows Pen Pointer): <paramref name="installed"/> is the version in the
    /// plugins folder (null when it's missing), <paramref name="bundled"/> the version in the release (null when
    /// this build has none), and <paramref name="recorded"/> the version OTA last installed itself (null when it
    /// never recorded one).
    /// </summary>
    /// <remarks>
    /// No record counts as OTA's own. Before this policy OTA installed these plugins by itself, so on a PC
    /// upgrading from an earlier OTA the copy in the folder is almost always one OTA put there, and the user
    /// should not be warned about OTA's own leftovers.
    /// </remarks>
    public static BundledPluginAction Decide(Version? installed, Version? bundled, Version? recorded)
    {
        if (bundled is null) return BundledPluginAction.None;      // nothing to install from
        if (installed is null) return BundledPluginAction.Install;
        if (installed == bundled) return BundledPluginAction.None;
        return recorded is null || recorded == installed ? BundledPluginAction.Replace : BundledPluginAction.Warn;
    }

    /// <summary>
    /// OpenTabletArtist Dynamics: OTA's own code, which must match the app exactly. Any copy that isn't the
    /// bundled one is replaced, whoever put it there, and never warned about.
    /// </summary>
    public static BundledPluginAction DecideDynamics(bool bundleExists, bool installedExists, bool identical) =>
        !bundleExists ? BundledPluginAction.None
        : !installedExists ? BundledPluginAction.Install
        : identical ? BundledPluginAction.None
        : BundledPluginAction.Replace;

    /// <summary>Health's view of a pen-output plugin in the folder: is it a version OTA wasn't tested with?
    /// Missing plugins and incompatible ones have findings of their own, so this is only about a working
    /// plugin of a different version.</summary>
    public static bool IsUntested(Version? installed, Version? bundled) =>
        installed is not null && bundled is not null && installed != bundled;
}
