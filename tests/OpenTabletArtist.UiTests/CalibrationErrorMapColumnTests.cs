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

/// <summary>The Calibration tab is a ribbon of state and actions across the top, and below it the drawing of what
/// the calibration corrected, as large as fits, with the figures, the checkboxes and the key beside it on the right
/// (#cal-ribbon). Where there is nothing to draw, a rectangle in the tablet's own shape keeps the drawing's place
/// and says what is missing.</summary>
public class CalibrationErrorMapColumnTests
{
    private const string Tablet = "Calibration Map Column Test Tablet";
    private const string AbsoluteMode = "OpenTabletDriver.Desktop.Output.AbsoluteMode";

    private static (Window Window, TabletDetailView View, TabletDetailViewModel Vm) Show(
        double width, bool calibrated = true, bool detected = true, bool absolute = true)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { Tablet = Tablet, OutputMode = new OpenTabletDriver.Desktop.Reflection.PluginSettingStore(AbsoluteMode) { Path = AbsoluteMode } } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1920, Height = 1080, X = 960, Y = 540 },
            Tablet = new AreaSettings { Width = 100, Height = 100, X = 50, Y = 50 },
        };
        var display = new DisplayInfo(1, "Test", 1920, 1080, 0, 0, IsPrimary: true);
        if (calibrated)
        {
            var data = SimulatedCalibration.Build(display, new TabletDigitizerSpec(100, 100, 1000, 1000),
                new MappingArea(50, 50, 100, 100), new MappingArea(960, 540, 1920, 1080), 25, 12f, new Random(1), out _)!;
            CalibrationProfile.Write(settings, Tablet, data);
        }

        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live), tabletDigitizer: (100f, 100f));
        vm.IsTabletDetected = detected;
        if (!absolute) vm.IsAbsoluteOutputMode = false;
        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        vm.Mapping.Displays = [display]; // after the view's own load, which reads the (headless: no) displays
        view.FindControl<RadioButton>("CalibrationTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    private static Rect BoundsIn(Control c, Visual root) =>
        new(c.TranslatePoint(default, root)!.Value, c.Bounds.Size);

    private static CalibrationErrorMap Drawing(TabletDetailView view) =>
        view.GetVisualDescendants().OfType<CalibrationErrorMap>().Single(m => m.IsEffectivelyVisible);

    private static string[] VisibleTexts(Control c) =>
        c.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToArray();

    [AvaloniaFact]
    public void TheRibbon_HoldsTheStateAndEveryAction_AboveTheDrawing()
    {
        var (window, view, _) = Show(1400);
        var ribbon = view.FindControl<Border>("CalibrationRibbon")!;
        var inRibbon = ribbon.GetVisualDescendants().ToList();

        Assert.Contains(view.FindControl<TextBlock>("CalibrationStateHeadline")!, inRibbon);
        Assert.Contains(view.FindControl<Button>("CalibrationToggle")!, inRibbon);
        Assert.Contains(view.FindControl<Button>("CalibratePrimary")!, inRibbon);
        Assert.Contains(view.FindControl<Button>("CalibrateChevron")!, inRibbon);
        Assert.Contains(inRibbon, v => v is IconButton);

        var map = Drawing(view);
        Assert.True(BoundsIn(map, view).Top > BoundsIn(ribbon, view).Bottom, "the drawing is below the ribbon");
        window.Close();
    }

    [AvaloniaFact]
    public void TheDrawing_IsLarge_WithTheResultsBesideIt()
    {
        var (window, view, _) = Show(1400);
        var map = Drawing(view);
        var column = view.FindControl<StackPanel>("CalibrationResultsColumn")!;

        var mapAt = BoundsIn(map, view);
        var columnAt = BoundsIn(column, view);
        Assert.True(mapAt.Width >= 800, $"the drawing takes the width the column leaves: {mapAt.Width}");
        Assert.True(columnAt.X > mapAt.Right, "the results sit to the right of the drawing");
        Assert.True(columnAt.Top < mapAt.Bottom, "beside it, not below it");
        window.Close();
    }

    [AvaloniaFact]
    public void InANarrowWindow_TheResultsStayBesideTheDrawing()
    {
        var (window, view, _) = Show(900);
        var map = Drawing(view);
        var column = view.FindControl<StackPanel>("CalibrationResultsColumn")!;

        Assert.True(BoundsIn(column, view).X > BoundsIn(map, view).Right);
        Assert.True(map.Bounds.Width > 300, $"the drawing shrinks but stays readable: {map.Bounds.Width}");
        window.Close();
    }

    /// <summary>"Magnify position offsets", on by default at 8×, with 2×, 4× and 8× beside it; unticked draws them at
    /// their real size and greys the factor. "Show pen tilt", off by default, adds the tilt arrows and a line in the
    /// key saying what they are.</summary>
    [AvaloniaFact]
    public void TheCheckboxes_ChangeTheDrawing()
    {
        var (window, view, _) = Show(1400);
        var map = Drawing(view);
        var magnify = view.FindControl<CheckBox>("CalibrationMagnify")!;
        var factor = view.FindControl<ComboBox>("CalibrationMagnification")!;
        var tilt = view.FindControl<CheckBox>("CalibrationShowTilt")!;
        var key = view.FindControl<StackPanel>("CalibrationKey")!;

        Assert.Equal("Magnify position offsets", magnify.Content);
        Assert.Equal([2.0, 4.0, 8.0], factor.Items.Cast<double>());
        Assert.Equal(8.0, factor.SelectedItem);
        Assert.Equal("8×", factor.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible).Text);
        // Beside the checkbox, on its line.
        Assert.True(factor.TranslatePoint(default, view)!.Value.X > magnify.TranslatePoint(new Point(magnify.Bounds.Width, 0), view)!.Value.X);
        Assert.Equal(magnify.TranslatePoint(new Point(0, magnify.Bounds.Height / 2), view)!.Value.Y,
            factor.TranslatePoint(new Point(0, factor.Bounds.Height / 2), view)!.Value.Y, 1);
        Assert.Equal("Show pen tilt", tilt.Content);
        Assert.True(magnify.IsChecked);
        Assert.True(magnify.IsEffectivelyEnabled);
        Assert.Equal(8, map.Exaggeration);
        Assert.True(factor.IsEffectivelyEnabled);
        Assert.False(map.ShowTilt);
        Assert.True(tilt.IsEffectivelyVisible, "the simulated capture recorded tilt");
        Assert.Equal(["Rings are where you aimed.", "Dots are where your pen landed."], VisibleTexts(key));

        factor.SelectedItem = 2.0;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, map.Exaggeration);

        magnify.IsChecked = false;
        tilt.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, map.Exaggeration);
        Assert.False(factor.IsEffectivelyEnabled);
        Assert.True(map.ShowTilt);
        Assert.Equal(3, VisibleTexts(key).Length);
        window.Close();
    }

    /// <summary>The column is headed "CALIBRATION RESULTS", and its figures are one list of label and value, each
    /// label saying exactly what it measures.</summary>
    [AvaloniaFact]
    public void TheFigures_AreOneList_OfExactlyNamedValues()
    {
        var (window, view, _) = Show(1400);
        var column = view.FindControl<StackPanel>("CalibrationResultsColumn")!;
        var texts = VisibleTexts(column);

        Assert.Contains("CALIBRATION RESULTS", texts);
        Assert.DoesNotContain("—", texts);

        var figures = view.FindControl<ItemsControl>("CalibrationFigures")!;
        var labels = figures.Items.Cast<CalibrationFigure>().Select(f => f.Label).ToArray();
        Assert.Equal(["Typical offset", "Worst offset", "Typical pen tilt azimuth", "Typical pen tilt altitude"], labels);
        var values = figures.Items.Cast<CalibrationFigure>().Select(f => f.Value).ToArray();
        Assert.Matches(@"^\d+\.\d mm \(\d+ px\)$", values[0]);
        Assert.Matches(@"^\d+\.\d mm \(\d+ px\)$", values[1]);
        Assert.All(values[2..], v => Assert.Matches(@"^\d+°", v));
        window.Close();
    }

    /// <summary>The drawing takes the calibrated screen's shape: 1920×1080 here, so it is 16:9.</summary>
    [AvaloniaFact]
    public void TheMap_HasTheScreensShape()
    {
        var (window, view, _) = Show(1400);
        var map = Drawing(view);
        Assert.Equal(new Size(1920, 1080), map.ScreenSize);
        Assert.Equal(1920 / 1080.0, map.Bounds.Width / map.Bounds.Height, 2);
        window.Close();
    }

    /// <summary>Stale is said in the ribbon, under the state, not in a row of its own.</summary>
    [AvaloniaFact]
    public void TheStaleNotice_IsInTheRibbon()
    {
        var (window, view, vm) = Show(1400);
        var notice = view.FindControl<StackPanel>("CalibrationStaleNotice")!;
        Assert.False(notice.IsEffectivelyVisible);

        vm.CalibrationStale = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(notice.IsEffectivelyVisible);
        Assert.Contains(notice, view.FindControl<Border>("CalibrationRibbon")!.GetVisualDescendants());
        window.Close();
    }

    /// <summary>No calibration: the drawing's place keeps a rectangle in the tablet's shape (100 × 100 mm here, so
    /// square), with "Not calibrated" inside it; the figures keep their labels, with dashes for values.</summary>
    [AvaloniaFact]
    public void NotCalibrated_KeepsARectangle_InTheTabletsShape()
    {
        var (window, view, _) = Show(1400, calibrated: false);
        var empty = view.FindControl<Panel>("CalibrationEmpty")!;
        Assert.True(empty.IsEffectivelyVisible);

        var rect = Drawing(view);
        Assert.Contains(rect, empty.GetVisualDescendants());
        Assert.Equal(1.0, rect.ScreenSize.Width / rect.ScreenSize.Height, 2);
        Assert.Contains("Not calibrated", VisibleTexts(empty));

        var column = VisibleTexts(view.FindControl<StackPanel>("CalibrationResultsColumn")!);
        Assert.Contains("Typical offset", column);
        Assert.Contains("—", column);
        Assert.False(view.FindControl<CheckBox>("CalibrationMagnify")!.IsEffectivelyEnabled);
        Assert.False(view.FindControl<Button>("CalibrationToggle")!.IsEffectivelyVisible, "nothing to turn off");
        window.Close();
    }

    /// <summary>The first thing missing is the one said: here the tablet is unplugged, and Calibrate is off.</summary>
    [AvaloniaFact]
    public void NotConnected_SaysSo_InTheRectangle()
    {
        var (window, view, _) = Show(1400, calibrated: false, detected: false);
        Assert.Contains("Connect this tablet to calibrate.", VisibleTexts(view.FindControl<Panel>("CalibrationEmpty")!));
        Assert.False(view.FindControl<Button>("CalibratePrimary")!.IsEffectivelyEnabled);
        window.Close();
    }

    /// <summary>Relative mode keeps the ribbon, with only its state line, and says why inside the rectangle.</summary>
    [AvaloniaFact]
    public void RelativeMode_KeepsTheRibbon_AndSaysWhyInTheRectangle()
    {
        var (window, view, _) = Show(1400, absolute: false);
        Assert.True(view.FindControl<Border>("CalibrationRibbon")!.IsEffectivelyVisible);
        Assert.False(view.FindControl<Button>("CalibrationToggle")!.IsEffectivelyVisible);
        Assert.False(view.FindControl<Button>("CalibratePrimary")!.IsEffectivelyEnabled);
        Assert.Contains("Calibration is available in Absolute mode.",
            VisibleTexts(view.FindControl<Panel>("CalibrationEmpty")!));
        window.Close();
    }
}
