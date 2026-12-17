using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The tablet page's developer tabs: each is there only while it is turned on under app, dev, and the filters
/// one lists this tablet's filters and no other's (#1049).</summary>
// These switch developer settings, which are written to the app settings file.
[Collection("AppSettingsFile")]
public class FiltersTabViewTests
{
    private static Profile Profile(string tablet, bool hover)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = TestOtd.Output(), Tablet = tablet } } };
        PressureCurveProfile.Write(settings, tablet, PenDynamicsSettings.Default, enable: true);
        if (hover) HoverProfile.Write(settings, tablet, 127, enable: true, nearProximityOnly: false);
        return settings.Profiles.First();
    }

    private static List<string?> VisibleTexts(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    private static TabletDetailViewModel Vm(Profile profile) =>
        new(profile, new Settings { Profiles = new ProfileCollection { profile } },
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

    [AvaloniaFact]
    public void TheView_ListsThisTabletsFilters()
    {
        using var errors = BindingErrors.Capture();
        var view = new FiltersView { DataContext = Vm(Profile("Wacom PTK-870", hover: true)) };
        var window = HarnessTests.Show(view);
        errors.AssertNone(nameof(FiltersView));

        var texts = VisibleTexts(view);
        Assert.Equal(1, texts.Count(t => t == "Pen Dynamics"));
        Assert.Equal(1, texts.Count(t => t == "Hover Limit"));
        window.Close();
    }

    [AvaloniaFact]
    public void WithNoFilters_ItSaysSo()
    {
        var view = new FiltersView { DataContext = Vm(new Profile { OutputMode = TestOtd.Output(), Tablet = "T" }) };
        var window = HarnessTests.Show(view);

        Assert.Contains("No filters configured", VisibleTexts(view));
        window.Close();
    }

    /// <summary>Turning the switch off while its tab is open must not leave the page on a tab that is gone.</summary>
    [AvaloniaFact]
    public void TheFiltersTab_FollowsItsSwitch_AndClosingItFallsBackToBasics()
    {
        var was = DeveloperSettings.Instance.ShowFiltersTab;
        try
        {
            DeveloperSettings.Instance.ShowFiltersTab = false;
            var view = new TabletDetailView { DataContext = Vm(Profile("Wacom PTK-870", hover: false)) };
            var window = HarnessTests.Show(view);
            var tab = view.FindControl<RadioButton>("FiltersTab")!;
            Assert.False(tab.IsVisible);

            DeveloperSettings.Instance.ShowFiltersTab = true;
            tab.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Pen Dynamics", VisibleTexts(view));

            DeveloperSettings.Instance.ShowFiltersTab = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(tab.IsVisible);
            Assert.True(view.FindControl<RadioButton>("BasicsTab")!.IsChecked);
            window.Close();
        }
        finally { DeveloperSettings.Instance.ShowFiltersTab = was; }
    }
}
