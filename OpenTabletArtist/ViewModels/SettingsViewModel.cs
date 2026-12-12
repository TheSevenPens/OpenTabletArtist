using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;

namespace OpenTabletArtist.ViewModels;

/// <summary>One tab in the SETTINGS rail: its label, which subpage it selects, the content view model the
/// host shows when it's active, a selection flag the rail highlights, and a visibility flag (gated tabs
/// like Developer hide themselves).</summary>
public partial class SettingsTabItem : ObservableObject
{
    public SettingsTabItem(string label, SettingsTab tab, object content, bool isVisible = true)
    {
        Label = label;
        Tab = tab;
        Content = content;
        _isVisible = isVisible;
    }

    public string Label { get; }
    public SettingsTab Tab { get; }
    // The subpage view model; the content host resolves it to a view by DataTemplate on its runtime type.
    public object Content { get; }
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isVisible;
}

/// <summary>
/// The SETTINGS page: a page in the page menu whose content has its own tab menu — a
/// <b>flat</b> tab rail hosting OpenTabletArtist's preference subpages. Split out of the ADVANCED page so
/// those OTA-owned settings live under their own node. Mirrors <see cref="AdvancedViewModel"/> (data-driven
/// rail + shared subpage VMs, deep-linkable via <see cref="SelectedTab"/>), but flat — there are no owner
/// sections here. Presets and Developer live here (#571/#572). See docs/design/ux-terminology.md.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsTabItem[] _allTabs;
    // Kept for RefreshOnEnter — the tab whose contents are built from the presets folder.
    private readonly HotkeysViewModel _hotkeys;

    public SettingsViewModel(StartupViewModel startup, HotkeysViewModel hotkeys, ThemeViewModel theme,
        ShortcutViewModel shortcut, DesktopEntryViewModel desktopEntry,
        PresetsViewModel presets, DeveloperViewModel developer)
    {
        _hotkeys = hotkeys;
        // The "System" pivot holds each OS's own integration capabilities, kept deliberately separate so
        // Windows and Linux each do their native thing (no shared abstraction). On Windows it's Startup +
        // Shortcut stacked; on Linux it's the single application-menu-entry (.desktop) card, the counterpart
        // to the Windows Start-menu shortcut. macOS has no equivalent yet, so the pivot is hidden there (see
        // TabAppliesToOs).
        //
        // Driver Cleanup used to be System's right column (#drivers-tab), then its own DRIVERS pivot here
        // beside VMulti; that pivot now lives on ADVANCED.
        object system = OperatingSystem.IsWindows()
            ? new CompositeSectionViewModel(startup, shortcut)
            : desktopEntry;

        var tabs = new SettingsTabItem[]
        {
            new("PRESETS", SettingsTab.Presets, presets),
            new("HOTKEYS", SettingsTab.Hotkeys, hotkeys),
            new("THEME", SettingsTab.Theme, theme),
            new("SYSTEM", SettingsTab.System, system),
            new("DEV", SettingsTab.Developer, developer),
        }.Where(t => TabAppliesToOs(t.Tab, OperatingSystem.IsWindows(), OperatingSystem.IsLinux())).ToArray();
        Tabs = tabs;
        _allTabs = tabs;

        // Default to the first visible tab — the configured default may be OS-hidden or gated off.
        if (Current is not { IsVisible: true } && FirstVisible is { } first)
            _selectedTab = first.Tab;
        UpdateSelection();
    }

    /// <summary>Whether a SETTINGS pivot applies on the given OS. The <b>System</b> pivot holds OS-specific
    /// integration capabilities — the Windows pages (Startup Run key + Shortcut .lnk) on Windows, the
    /// application-menu-entry card on Linux — so it shows on both but is hidden on macOS, which has no
    /// equivalent yet. Every other pivot is cross-platform. Pure (OS passed in, not checked inline) so it's
    /// unit-testable.</summary>
    public static bool TabAppliesToOs(SettingsTab tab, bool isWindows, bool isLinux) => tab switch
    {
        SettingsTab.System => isWindows || isLinux,
        _ => true,
    };

    /// <summary>The settings subpages, flat (no owner grouping). Gated tabs stay in the list but hide via
    /// their <see cref="SettingsTabItem.IsVisible"/>.</summary>
    public IReadOnlyList<SettingsTabItem> Tabs { get; }

    /// <summary>The active tab; the deep-link target (e.g. the command palette's "settings-…" entries).</summary>
    [ObservableProperty] private SettingsTab _selectedTab = SettingsTab.Presets;

    /// <summary>The subpage the content host shows for the current tab.</summary>
    public object? SelectedContent => Current?.Content;
    /// <summary>The current subpage's name, shown as its body tab title (matching the tablet page's tabs).</summary>
    public string CurrentTabTitle => Current?.Label ?? "";
    private SettingsTabItem? Current => _allTabs.FirstOrDefault(t => t.Tab == SelectedTab);
    private SettingsTabItem? FirstVisible => _allTabs.FirstOrDefault(t => t.IsVisible);

    /// <summary>Clicking a rail tab selects it (the tab item is the command parameter).</summary>
    [RelayCommand]
    private void SelectTab(SettingsTabItem? item)
    {
        if (item != null) SelectedTab = item.Tab;
    }

    partial void OnSelectedTabChanged(SettingsTab oldValue, SettingsTab newValue)
    {
        // Coerce a deep-link to a tab that's hidden on this OS or gated off, back to the first visible tab.
        var target = _allTabs.FirstOrDefault(t => t.Tab == newValue);
        if ((target is null || !target.IsVisible) && FirstVisible is { } first && first.Tab != newValue)
        {
            SelectedTab = first.Tab;
            return;
        }

        UpdateSelection();
        OnPropertyChanged(nameof(SelectedContent));
        OnPropertyChanged(nameof(CurrentTabTitle));
        RefreshOnEnter(newValue);
    }

    /// <summary>
    /// Rescan the tabs that read the presets folder, on the way in. Both list presets saved on the
    /// Presets tab — one tab along — and the only rescan used to be on entering the SETTINGS page as a
    /// whole, so saving a preset and stepping next door to bind it showed a list without it in, until you
    /// left Settings and came back. The page-entry rescan stays: arriving with one of these already
    /// selected changes no tab, so this never fires for it.
    /// </summary>
    private void RefreshOnEnter(SettingsTab tab)
    {
        if (!TabRescansPresets(tab)) return;
        if (tab == SettingsTab.Hotkeys) _ = _hotkeys.RefreshAsync();
    }

    /// <summary>Which tabs are built from the presets folder, and so go stale when a preset is saved or
    /// deleted while SETTINGS is already open. A pure predicate, like <see cref="TabAppliesToOs"/>, so the
    /// rule is testable without constructing the whole view-model graph.</summary>
    public static bool TabRescansPresets(SettingsTab tab) =>
        tab is SettingsTab.Hotkeys;

    private void UpdateSelection()
    {
        foreach (var t in _allTabs) t.IsSelected = t.Tab == SelectedTab;
    }
}
