using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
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

/// <summary>The Calibration tab draws what the calibration corrected in its own right column, large enough to
/// read a 25-point grid, rather than as a small map under the button in the left column.</summary>
public class CalibrationErrorMapColumnTests
{
    private const string Tablet = "Calibration Map Column Test Tablet";
    private const string AbsoluteMode = "OpenTabletDriver.Desktop.Output.AbsoluteMode";

    private static (Window Window, TabletDetailView View) Show(double width)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { Tablet = Tablet, OutputMode = new OpenTabletDriver.Desktop.Reflection.PluginSettingStore(AbsoluteMode) { Path = AbsoluteMode } } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1920, Height = 1080, X = 960, Y = 540 },
            Tablet = new AreaSettings { Width = 100, Height = 100, X = 50, Y = 50 },
        };
        var display = new DisplayInfo(1, "Test", 1920, 1080, 0, 0, IsPrimary: true);
        var data = SimulatedCalibration.Build(display, new TabletDigitizerSpec(100, 100, 1000, 1000),
            new MappingArea(50, 50, 100, 100), new MappingArea(960, 540, 1920, 1080), 25, 12f, new Random(1), out _)!;
        CalibrationProfile.Write(settings, Tablet, data);

        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        view.FindControl<RadioButton>("CalibrationTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static Rect BoundsIn(Control c, Visual root) =>
        new(c.TranslatePoint(default, root)!.Value, c.Bounds.Size);

    [AvaloniaFact]
    public void TheMap_IsTheRightColumn_BesideTheAction()
    {
        var (window, view) = Show(1400);
        var map = view.GetVisualDescendants().OfType<CalibrationErrorMap>().Single();
        var chevron = view.FindControl<Button>("CalibrateChevron")!;

        Assert.True(map.IsEffectivelyVisible, "a 25-point calibration with a report has a map to show");
        var mapAt = BoundsIn(map, view);
        var chevronAt = BoundsIn(chevron, view);
        Assert.True(mapAt.X > chevronAt.Right, $"the map ({mapAt.X}) is right of the calibrate button ({chevronAt.Right})");
        Assert.True(mapAt.Top < chevronAt.Bottom, "and beside it, not below it");
        Assert.True(mapAt.Width >= 500, $"and large: {mapAt.Width} wide");
        window.Close();
    }

    /// <summary>Under the map: "Magnify offsets 8×", on by default, and unticked draws them at their real size;
    /// "Show pen tilt", off by default, adds the tilt arrows and a line saying what they are.</summary>
    [AvaloniaFact]
    public void TheCheckboxes_ChangeTheDrawing()
    {
        var (window, view) = Show(1400);
        var map = view.GetVisualDescendants().OfType<CalibrationErrorMap>().Single();
        var magnify = view.FindControl<CheckBox>("CalibrationMagnify")!;
        var tilt = view.FindControl<CheckBox>("CalibrationShowTilt")!;
        var key = view.FindControl<StackPanel>("CalibrationKey")!;
        string[] KeyLines() => key.Children.OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text!).ToArray();

        Assert.Equal("Magnify offsets 8×", magnify.Content);
        Assert.Equal("Show pen tilt", tilt.Content);
        Assert.True(magnify.IsChecked);
        Assert.Equal(8, map.Exaggeration);
        Assert.False(map.ShowTilt);
        Assert.True(tilt.IsEffectivelyVisible, "the simulated capture recorded tilt");
        Assert.Equal(["•  Rings are where you aimed.", "•  Dots are where your pen landed."], KeyLines());

        magnify.IsChecked = false;
        tilt.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, map.Exaggeration);
        Assert.True(map.ShowTilt);
        Assert.Equal(3, KeyLines().Length);
        window.Close();
    }

    /// <summary>The column is headed "CALIBRATION RESULTS", and its figures are one list of label and value, each
    /// label saying exactly what it measures. The magnification is said on its checkbox, not in a caption.</summary>
    [AvaloniaFact]
    public void TheFigures_AreOneList_OfExactlyNamedValues()
    {
        var (window, view) = Show(1400);
        var column = view.FindControl<StackPanel>("CalibrationErrorColumn")!;
        var texts = column.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text).ToList();

        Assert.Contains("CALIBRATION RESULTS", texts);
        Assert.DoesNotContain("WHAT IT CORRECTED, PER POINT", texts);
        Assert.DoesNotContain(texts, t => t is not null && t.Contains("times larger"));

        var figures = view.FindControl<ItemsControl>("CalibrationFigures")!;
        var labels = figures.Items.Cast<CalibrationFigure>().Select(f => f.Label).ToArray();
        Assert.Equal(["Typical offset", "Worst offset", "Typical pen tilt azimuth", "Typical pen tilt altitude"], labels);
        // The offsets lead with a physical distance, their pixels after; the tilt is in degrees.
        var values = figures.Items.Cast<CalibrationFigure>().Select(f => f.Value).ToArray();
        Assert.Matches(@"^\d+\.\d mm \(\d+ px\)$", values[0]);
        Assert.Matches(@"^\d+\.\d mm \(\d+ px\)$", values[1]);
        Assert.All(values[2..], v => Assert.Matches(@"^\d+°", v));
        window.Close();
    }

    /// <summary>The map takes the calibrated screen's shape: 1920×1080 here, so it is 16:9.</summary>
    [AvaloniaFact]
    public void TheMap_HasTheScreensShape()
    {
        var (window, view) = Show(1400);
        var map = view.GetVisualDescendants().OfType<CalibrationErrorMap>().Single();
        Assert.Equal(new Size(1920, 1080), map.ScreenSize);
        Assert.Equal(1920 / 1080.0, map.Bounds.Width / map.Bounds.Height, 2);
        window.Close();
    }

    [AvaloniaFact]
    public void InANarrowWindow_TheMapGoesUnderTheAction()
    {
        var (window, view) = Show(900);
        var map = view.GetVisualDescendants().OfType<CalibrationErrorMap>().Single();
        var chevron = view.FindControl<Button>("CalibrateChevron")!;

        Assert.True(BoundsIn(map, view).Top > BoundsIn(chevron, view).Bottom, "the right column wraps below");
        window.Close();
    }
}
