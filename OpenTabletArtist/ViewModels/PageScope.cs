namespace OpenTabletArtist.ViewModels;

/// <summary>What a page's settings apply to.</summary>
public enum ScopeKind
{
    /// <summary>A page with no settings of its own, or with several scopes on it: home and health.</summary>
    None,
    /// <summary>The tablet picked in the switcher.</summary>
    Tablet,
    AllTablets,
    ThisPc,
    ThisApp,
}

/// <summary>
/// What the page on screen applies to, shown at the right of the top bar (#1127). Each page has one scope and says
/// so: the switcher on the pages about one tablet, and a label on the others.
/// </summary>
public sealed record PageScope(ScopeKind Kind)
{
    public static PageScope For(object? page) => new(page switch
    {
        // PenPageViewModel is a TabletPageViewModel.
        TabletPageViewModel or TestViewModel => ScopeKind.Tablet,
        PresetsViewModel => ScopeKind.AllTablets,
        DriverPageViewModel => ScopeKind.ThisPc,
        AppPageViewModel => ScopeKind.ThisApp,
        _ => ScopeKind.None,
    });

    public bool IsShown => Kind != ScopeKind.None;
    public bool IsTablet => Kind == ScopeKind.Tablet;
    public bool IsAllTablets => Kind == ScopeKind.AllTablets;
    public bool IsThisPc => Kind == ScopeKind.ThisPc;
    public bool IsThisApp => Kind == ScopeKind.ThisApp;

    /// <summary>The words for a scope that isn't one tablet; empty where the switcher says it.</summary>
    public string Label => Kind switch
    {
        ScopeKind.AllTablets => "All tablets",
        ScopeKind.ThisPc => "This PC",
        ScopeKind.ThisApp => "This app",
        _ => "",
    };
}

/// <summary>
/// What the footer offers on the page on screen. Save and Revert act on every tablet's settings, so they show on the
/// pages that change those settings, with the words "all tablets" beside them. On a page that has nothing to save
/// they give way to a line that says so, unless there are unsaved changes from another page.
/// </summary>
public sealed record FooterActions(bool ShowSaveAndRevert, string Note, bool ShowSaveStatus)
{
    /// <summary>Whether a page can change what Save writes. Home can forget a tablet; the app page's DEV tab breaks a
    /// tablet's settings on purpose. Health doesn't count: its Fix buttons do, and the unsaved change they leave
    /// brings Save back.</summary>
    public static bool HoldsTabletSettings(object? page) =>
        page is DashboardViewModel or TabletPageViewModel or TestViewModel or PresetsViewModel
        || (page is AppPageViewModel app && app.SelectedTab == Domain.AppTab.Developer);

    /// <param name="paused">Settings are paused, and the pause screen says what to do: the footer offers nothing.</param>
    /// <param name="onlyUnsaved">The save line would say nothing more than that there are unsaved changes.</param>
    public static FooterActions For(bool holdsSettings, bool hasUnsaved, bool paused, bool onlyUnsaved) =>
        paused ? new(false, "", true)
        : holdsSettings ? new(true, "all tablets", true)
        // The note says it, naming what is unsaved, so the save line doesn't say it a second time.
        : hasUnsaved ? new(true, "Unsaved tablet changes", !onlyUnsaved)
        : new(false, "Nothing to save on this page", true);
}
