using System;
using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The APP page's tabs: this app's own preferences, and STARTUP only on an OS that has something to show
/// there.</summary>
public class AppPageTabsTests
{
    // The tabs these tests don't open are never touched, so they are left out.
    private static AppPageViewModel Page(object? startup) => new(null!, null!, null!, startup, null!);

    [Fact]
    public void TheTabs_AreTheAppsOwnPreferences_WithTheDeveloperToolsLast()
    {
        Assert.Equal(["THEME", "UNITS", "HOTKEYS", "STARTUP", "DEV"], Page(new object()).Tabs.Select(t => t.Label));
        Assert.Equal(AppTab.Developer, Page(null).Tabs[^1].Tab);
    }

    [Fact]
    public void WithNothingToShow_StartupIsLeftOut_AndALinkToItOpensTheFirstTab()
    {
        var page = Page(null);
        Assert.DoesNotContain(page.Tabs, t => t.Tab == AppTab.Startup);

        page.SelectedTab = AppTab.Startup;

        Assert.Equal(AppTab.Theme, page.SelectedTab);
        Assert.True(page.Tabs[0].IsSelected);
    }

    [Fact]
    public void Startup_IsTheWindowsPagesOnWindows_TheMenuEntryOnLinux_AndNothingOnMac()
    {
        object[] windows = [new(), new()];
        var linux = new object();

        var onWindows = Assert.IsType<CompositeSectionViewModel>(AppPageViewModel.StartupContent(true, false, windows, linux));
        Assert.Equal(windows, onWindows.Sections);
        Assert.Same(linux, AppPageViewModel.StartupContent(false, true, windows, linux));
        Assert.Null(AppPageViewModel.StartupContent(false, false, windows, linux));
    }

    [Fact]
    public void SelectingATab_LightsItAlone_AndShowsItsContent()
    {
        var startup = new object();
        var page = Page(startup);

        page.SelectTabCommand.Execute(page.Tabs.Single(t => t.Tab == AppTab.Startup));

        Assert.Same(startup, page.SelectedContent);
        Assert.Equal(AppTab.Startup, page.Tabs.Single(t => t.IsSelected).Tab);
    }
}
