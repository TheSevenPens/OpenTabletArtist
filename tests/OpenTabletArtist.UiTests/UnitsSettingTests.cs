using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
/// Settings → Theme → Units, and the Mapping tab following it while it is open.
/// </summary>
[Collection("AppSettingsFile")]
public class UnitsSettingTests
{
    [AvaloniaFact]
    public void TheThemeRail_HasUnitsLast_AndPickingImperialSavesIt()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        try
        {
            var view = new ThemeView { DataContext = new ThemeViewModel() };
            var window = new Window { Content = view, Width = 1100, Height = 800 };
            window.Show();

            var rail = view.FindControl<StackPanel>("SubtabRail")!;
            var units = Assert.IsType<RadioButton>(rail.Children.Last());
            Assert.Equal("UNITS", units.Content);
            units.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(view.FindControl<RadioButton>("MetricOption")!.IsChecked);
            view.FindControl<RadioButton>("ImperialOption")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(MeasurementUnits.Imperial, UnitsSettings.Current);
            Assert.False(view.FindControl<RadioButton>("MetricOption")!.IsChecked);
            window.Close();
        }
        finally { UnitsSettings.Set(MeasurementUnits.Metric); }
    }

    [AvaloniaFact]
    public void AnOpenMappingTab_ReprintsItsLengths_WhenTheUnitChanges()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        try
        {
            var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = "Units Test Tablet" } } };
            settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 269, Height = 168, X = 134.5f, Y = 84 },
            };
            var vm = new TabletDetailViewModel(
                settings.Profiles.First(), settings,
                applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
                refreshAction: () => Task.FromResult<(Settings?, Profile?)>((settings, settings.Profiles.First())),
                tabletDigitizer: (269f, 168f));
            vm.RequestTab(TabletDetailTab.DisplayMapping);
            var view = new TabletDetailView { DataContext = vm };
            var window = new Window { Content = view, Width = 1100, Height = 900 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            string[] Cells(string unit) => view.GetVisualDescendants().OfType<TextBlock>()
                .Select(t => t.Text ?? "").Where(t => t.EndsWith(unit)).ToArray();

            Assert.Equal(4, Cells(" mm").Length);
            Assert.Empty(Cells(" in"));

            UnitsSettings.Set(MeasurementUnits.Imperial);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(Cells(" mm"));
            Assert.Equal(4, Cells(" in").Length);
            Assert.Contains("10.6 × 6.6 in", Cells(" in"));

            window.Close();
            vm.Dispose();
        }
        finally { UnitsSettings.Set(MeasurementUnits.Metric); }
    }
}
