using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// A page that scrolls itself is given the whole height the window leaves for it.
/// </summary>
/// <remarks>
/// The Tablet page keeps its header fixed and scrolls each tab inside itself, so the shell turns its own
/// scrolling off for it (<see cref="PageLayout.ScrollsItself"/>). When the shell's page area became a Grid
/// (#1075) only Scribble was stretched; the Tablet page was top-aligned like a plain page, and the Mapping tab's
/// scroll area stopped a third of the way down the window with everything below it cut off. These tests put the
/// real Tablet view, on its Mapping tab, in the real page area under a scroll viewer that does not scroll, and
/// check where the tab's scroll area ends.
/// </remarks>
public class SelfScrollingPagesFillTheWindowTests
{
    private const double NavHeight = 80, FooterHeight = 60, PagePaddingBottom = 18;

    private sealed class HostState(object view, object viewModel)
    {
        public object CurrentPage { get; } = view;
        public bool PageInputEnabled => true;
        public VerticalAlignment ContentVerticalAlignment { get; } = PageLayout.VerticalAlignmentFor(viewModel);
        public SessionState SettingsSession { get; } = new();
    }

    private sealed class SessionState
    {
        public bool SettingsPaused => false;
        public bool SettingsBusy => false;
        public string SaveStatusText => "";
        public string SettingsPauseCauseText => "";
    }

    private static Settings Mapped()
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = "T" } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 269, Height = 168, X = 134.5f, Y = 84 },
        };
        return settings;
    }

    private static (Window Window, ScrollViewer Shell, TabletDetailView View) TabletPage(double windowHeight)
    {
        var settings = Mapped();
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((settings, settings.Profiles.First())),
            tabletDigitizer: (269, 168));
        vm.RequestTab(TabletDetailTab.DisplayMapping);
        var view = new TabletDetailView { DataContext = vm };

        Assert.True(PageLayout.ScrollsItself(vm), "the Tablet page no longer scrolls itself; this test's premise is gone");

        var host = new PageHost { DataContext = new HostState(view, vm) };
        // As MainWindow binds it for this page: the shell does not scroll, the page does.
        var shell = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = host,
        };
        var outer = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var nav = new Border { Height = NavHeight };
        var footer = new Border { Height = FooterHeight };
        Grid.SetRow(nav, 0); Grid.SetRow(shell, 1); Grid.SetRow(footer, 2);
        outer.Children.Add(nav); outer.Children.Add(shell); outer.Children.Add(footer);

        var window = new Window { Content = outer, Width = 1200, Height = windowHeight };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, shell, view);
    }

    /// <summary>The scroll area of the tab that is showing: each tab has one in the view's star row.</summary>
    private static ScrollViewer TabScroll(TabletDetailView view) =>
        view.GetVisualDescendants().OfType<ScrollViewer>()
            .Single(s => s.IsEffectivelyVisible && Grid.GetRow(s) == 2);

    /// <summary>The tab's scroll area reaches the bottom of the page area, whatever the window's height.</summary>
    [AvaloniaTheory]
    [InlineData(700)]
    [InlineData(1000)]
    [InlineData(1400)]
    public void TheMappingTab_ReachesTheBottomOfTheWindow(double windowHeight)
    {
        var (window, shell, view) = TabletPage(windowHeight);

        var tab = TabScroll(view);
        var bottom = tab.TranslatePoint(new Point(0, tab.Bounds.Height), shell)!.Value.Y;

        Assert.Equal(shell.Viewport.Height - PagePaddingBottom, bottom, 1.0);
        window.Close();
    }
}
