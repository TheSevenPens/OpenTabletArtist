using System.Collections.Generic;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The DRIVER page: OpenTabletDriver on this PC. The daemon, its plugins (with VMulti, which the Windows Ink
/// plugin needs), other drivers that conflict with it, extra tablet configurations, and its log. Nothing on it is
/// saved with a tablet's settings. It was the ADVANCED page, which also held one tablet's diagnostics and filters
/// and this app's developer tools; those are on the TABLET and APP pages now (#1127).
/// </summary>
public sealed class DriverPageViewModel : TabbedPageViewModel<DriverTab>
{
    private readonly CustomTabletConfigsViewModel _configs;

    /// <param name="conflicts">Null off Windows, where the tab is left out: the conflict scan and the cleanup tool
    /// are Windows only.</param>
    public DriverPageViewModel(DaemonViewModel daemon, PluginsViewModel plugins, DriverCleanupViewModel? conflicts,
        CustomTabletConfigsViewModel configs, LogViewModel log)
        : base(BuildTabs(daemon, plugins, conflicts, configs, log)) => _configs = configs;

    private static List<PageTabItem<DriverTab>> BuildTabs(object daemon, object plugins, object? conflicts,
        object configs, object log)
    {
        var tabs = new List<PageTabItem<DriverTab>>
        {
            new("DAEMON", DriverTab.Daemon, daemon),
            new("PLUGINS", DriverTab.Plugins, plugins),
        };
        if (conflicts != null) tabs.Add(new("CONFLICTS", DriverTab.Conflicts, conflicts));
        tabs.Add(new("CONFIGS", DriverTab.Configs, configs));
        tabs.Add(new("CONSOLE", DriverTab.Console, log));
        return tabs;
    }

    protected override void OnTabEntered(DriverTab tab)
    {
        // The daemon's real configuration folder may have arrived since the list was built.
        if (tab == DriverTab.Configs) _configs.RefreshConfigurationsCommand.Execute(null);
    }
}
