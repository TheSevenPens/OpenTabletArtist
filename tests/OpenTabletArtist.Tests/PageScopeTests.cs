using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>What the top bar says a page applies to, and what the footer offers on it (#1127).</summary>
public class PageScopeTests
{
    private static AppPageViewModel App(AppTab tab) =>
        new(null!, null!, null!, null, null!) { SelectedTab = tab };

    [Fact]
    public void EachPage_SaysItsOneScope()
    {
        Assert.Equal("This app", PageScope.For(App(AppTab.Theme)).Label);
        Assert.Equal("This PC", PageScope.For(new DriverPageViewModel(null!, null!, null, null, null!, null!)).Label);
        Assert.False(PageScope.For(null).IsShown);          // home and health have no one scope
    }

    [Fact]
    public void ATabletPage_ShowsTheSwitcher_NotWords()
    {
        var scope = new PageScope(ScopeKind.Tablet);
        Assert.True(scope is { IsShown: true, IsTablet: true, Label: "" });
    }

    [Theory]
    [InlineData(true, false, false, false, true, "all tablets", true)]               // a page with tablet settings
    [InlineData(true, true, false, true, true, "all tablets", true)]
    [InlineData(false, false, false, false, false, "Nothing to save on this page", true)]
    [InlineData(false, true, false, true, true, "Unsaved tablet changes", false)]    // said once, not twice
    [InlineData(false, true, false, false, true, "Unsaved tablet changes", true)]    // the save line says something else
    [InlineData(true, true, true, false, false, "", true)]                           // paused: the pause screen says it
    public void TheFooter_OffersSave_WhereThereIsSomethingToSave(
        bool holds, bool unsaved, bool paused, bool onlyUnsaved, bool buttons, string note, bool status) =>
        Assert.Equal(new FooterActions(buttons, note, status), FooterActions.For(holds, unsaved, paused, onlyUnsaved));

    /// <summary>The dev tab breaks a tablet's settings on purpose, so it is the one app tab with something to save.</summary>
    [Theory]
    [InlineData(AppTab.Theme, false)]
    [InlineData(AppTab.Units, false)]
    [InlineData(AppTab.Developer, true)]
    public void OnTheAppPage_OnlyTheDevTab_HoldsTabletSettings(AppTab tab, bool holds) =>
        Assert.Equal(holds, FooterActions.HoldsTabletSettings(App(tab)));
}
