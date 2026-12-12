using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The tablet page's Display toggle tab: where it sits, its default, and that choosing "All displays"
/// is saved for this tablet and shows in the cycle.
/// </summary>
[Collection("AppSettingsFile")]
public class DisplayToggleTabTests
{
    private const string Tablet = "Display Toggle Tab Test Tablet";

    private static readonly DisplayInfo[] TwoDisplays =
    [
        new(1, "Monitor 1", 1920, 1080, 0, 0, IsPrimary: true),
        new(2, "Monitor 2", 2560, 1440, 1920, 0, IsPrimary: false),
    ];

    private static (Window Window, TabletDetailView View, TabletDetailViewModel Vm) Show()
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = Tablet } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 200, Height = 120, X = 100, Y = 60 },
        };
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((settings, settings.Profiles.First())),
            tabletDigitizer: (200f, 120f));

        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1100, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        // After attaching: the view re-reads the real monitors when it attaches, which would replace these.
        vm.Displays = TwoDisplays;
        view.FindControl<RadioButton>("DisplayToggleTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    [AvaloniaFact]
    public void TheTab_SitsRightAfterMapping()
    {
        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, false);
        var (window, view, _) = Show();

        var names = view.FindControl<WrapPanel>("TabRail")!.Children.Select(c => c.Name).ToList();
        Assert.Equal(names.IndexOf("MappingTab") + 1, names.IndexOf("DisplayToggleTab"));
        Assert.Equal("display toggle", view.FindControl<RadioButton>("DisplayToggleTab")!.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void ByDefault_TheToggleStepsThroughEachDisplay()
    {
        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, false);
        var (window, view, _) = Show();

        Assert.True(view.FindControl<RadioButton>("EachDisplayOption")!.IsChecked);
        Assert.False(view.FindControl<RadioButton>("AllDisplaysOption")!.IsChecked);
        Assert.Equal("Display 1 → Display 2 → Display 1", view.FindControl<TextBlock>("DisplayToggleCycle")!.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void ChoosingAllDisplays_IsSavedForThisTablet_AndShowsInTheCycle()
    {
        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, false);
        var (window, view, _) = Show();

        view.FindControl<RadioButton>("AllDisplaysOption")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(DisplayToggleSettings.IncludesAllDisplays(Tablet));
        Assert.False(view.FindControl<RadioButton>("EachDisplayOption")!.IsChecked);
        Assert.Equal("All displays → Display 1 → Display 2 → All displays",
            view.FindControl<TextBlock>("DisplayToggleCycle")!.Text);

        // And back again.
        view.FindControl<RadioButton>("EachDisplayOption")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(DisplayToggleSettings.IncludesAllDisplays(Tablet));
        window.Close();
    }
}
