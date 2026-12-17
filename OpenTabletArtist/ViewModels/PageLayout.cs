using Avalonia.Layout;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// How tall the shell makes a page: as tall as its content, or the whole space the window leaves for it.
/// </summary>
/// <remarks>
/// Filling is opt-in. A page that is happy to be as tall as its content (nearly all of them) is top-aligned,
/// which is what the shell's old vertical stack did. A page whose main element should grow with the window
/// asks to be stretched; today that is Scribble, whose canvas used to stay at its minimum height however tall
/// the window was.
/// </remarks>
public static class PageLayout
{
    /// <summary>
    /// Pages that scroll themselves, so the shell's own scroll is turned off for them: the tablet page (fixed
    /// header + per-tab scroll, #507) and the driver page's <c>Console</c> tab (fixed toolbar + an internally
    /// scrolling log list, so it never shows two scrollbars).
    /// </summary>
    public static bool ScrollsItself(object? page) =>
        page is TabletPageViewModel or TabletDetailViewModel
        || (page is DriverPageViewModel driver && driver.SelectedTab == Domain.DriverTab.Console);

    /// <summary>Pages that take the space the window leaves for them: Scribble, and every page that scrolls
    /// itself.</summary>
    /// <remarks>A page that scrolls itself has to: its scroll area is only as tall as the page is given, and
    /// top-aligned it was given its content's height as first measured, so the Mapping tab stopped a third of
    /// the way down the window with the rest cut off.</remarks>
    public static bool FillsHeight(object? page) => page is TestViewModel || ScrollsItself(page);

    public static VerticalAlignment VerticalAlignmentFor(object? page) =>
        FillsHeight(page) ? VerticalAlignment.Stretch : VerticalAlignment.Top;
}
