using System.Collections.Generic;
using System.Linq;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The APP page: OpenTabletArtist's own preferences. They are saved as they are changed, with the app and not with
/// a tablet, so nothing here waits for the footer's Save. It was the SETTINGS page, which also held presets; a
/// preset holds every tablet's setup, so presets have their own page now (#1127).
/// </summary>
public sealed class AppPageViewModel : TabbedPageViewModel<AppTab>
{
    private readonly HotkeysViewModel _hotkeys;

    public AppPageViewModel(ThemeViewModel theme, UnitsViewModel units, HotkeysViewModel hotkeys, object? startup,
        DeveloperViewModel developer)
        : base(BuildTabs(theme, units, hotkeys, startup, developer)) => _hotkeys = hotkeys;

    private static List<PageTabItem<AppTab>> BuildTabs(object theme, object units, object hotkeys, object? startup,
        object developer)
    {
        var tabs = new List<PageTabItem<AppTab>>
        {
            new("THEME", AppTab.Theme, theme),
            new("UNITS", AppTab.Units, units),
            new("HOTKEYS", AppTab.Hotkeys, hotkeys),
        };
        if (startup != null) tabs.Add(new("STARTUP", AppTab.Startup, startup));
        tabs.Add(new("DEV", AppTab.Developer, developer));
        return tabs;
    }

    /// <summary>What the STARTUP tab shows on this OS, or null where there is nothing to show and the tab is left
    /// out. Windows has starting with Windows and the Start-menu shortcut; Linux has the application-menu entry;
    /// macOS has no equivalent yet. The OS is passed in so the rule can be tested.</summary>
    public static object? StartupContent(bool isWindows, bool isLinux, object[] windows, object linux) =>
        isWindows ? new CompositeSectionViewModel(windows) : isLinux ? linux : null;

    protected override void OnTabEntered(AppTab tab)
    {
        // The hotkey list is built from the presets folder, which may have gained one since it was last shown.
        if (tab == AppTab.Hotkeys) _ = _hotkeys.RefreshAsync();
    }
}
