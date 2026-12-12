using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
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
/// is saved for this tablet and shows in the cycle. The cycle is drawn as a filmstrip; its written form
/// ("Display 1 → Display 2 → Display 1") is the strip's accessible name, which is what these read.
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

    private static (Window Window, TabletDetailView View, TabletDetailViewModel Vm) Show(System.Action<Profile>? arrange = null)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = Tablet } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 200, Height = 120, X = 100, Y = 60 },
        };
        arrange?.Invoke(settings.Profiles.First());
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
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.False(strip.IncludesAllDisplays);
        Assert.Equal("Display 1 → Display 2 → Display 1", AutomationProperties.GetName(strip));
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
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.True(strip.IncludesAllDisplays);
        Assert.Equal("All displays → Display 1 → Display 2 → All displays", AutomationProperties.GetName(strip));

        // And back again.
        view.FindControl<RadioButton>("EachDisplayOption")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(DisplayToggleSettings.IncludesAllDisplays(Tablet));
        window.Close();
    }

    [AvaloniaFact]
    public void TheStrip_MarksTheDisplayTheTabletIsOn_AndFollowsAPickOnTheMappingTab()
    {
        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, false);
        var (window, view, vm) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;

        vm.SelectedDisplayNumber = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, strip.CurrentStop);

        vm.SelectedDisplayNumber = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, strip.CurrentStop);
        window.Close();
    }

    [AvaloniaFact]
    public void MappedToAllDisplays_TheStripMarksThatStop_OnlyWhileTheToggleStopsThere()
    {
        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, true);
        var (window, view, vm) = Show(p => DisplayMappingApplier.ApplyToProfile(
            p, (200f, 120f), DisplayToggleStops.AllDisplays(TwoDisplays), TwoDisplays));
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.Null(vm.SelectedDisplayNumber); // the whole desktop is not one display

        Assert.Equal(DisplayToggleStops.AllDisplaysNumber, strip.CurrentStop);

        // Each display on its own has no All displays stop, so the tablet is on none of the stops.
        view.FindControl<RadioButton>("EachDisplayOption")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(strip.CurrentStop);

        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, false);
        window.Close();
    }

    [AvaloniaFact]
    public void OneDisplay_SaysThereIsNothingToToggle_AndGreysOutTheChoices()
    {
        DisplayToggleSettings.SetIncludesAllDisplays(Tablet, false);
        var (window, view, vm) = Show();

        vm.Displays = [TwoDisplays[0]];
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.FindControl<RadioButton>("EachDisplayOption")!.IsEffectivelyEnabled);
        Assert.False(view.FindControl<RadioButton>("AllDisplaysOption")!.IsEffectivelyEnabled);
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.StartsWith("Only one display is connected", AutomationProperties.GetName(strip));
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text?.StartsWith("Only one display is connected") == true);
        window.Close();
    }
}
