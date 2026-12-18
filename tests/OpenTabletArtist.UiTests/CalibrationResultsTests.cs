using System;
using System.Collections.Generic;
using System.ComponentModel;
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
/// The calibration tab's results (#751): what a stored calibration's report shows (the rows, the figures, the fit and
/// tilt lines, the outlier warning, the drawing's points), how the tab's layout follows it, and the figures being
/// printed again when the unit changes. Written against the tablet editor before the results came out of it, and
/// kept as the guard on them.
/// </summary>
[Collection("AppSettingsFile")] // one test changes the unit preference, which every editor reads
public class CalibrationResultsTests
{
    private const string AbsoluteMode = "OpenTabletDriver.Desktop.Output.AbsoluteMode";

    // Four taps: three 2 px off, one 30 px off, which is the misfire the fit warning names. 0.1 mm a pixel, and the
    // pen leaning right.
    private static CalibrationReport Report(bool legacy = false)
    {
        CalibrationReportPoint P(float tx, float ty, float dx, float dy) => legacy
            ? new(tx, ty, 10, 20, float.NaN, float.NaN, 12)
            : new(tx, ty, 10, 20, tx + dx, ty + dy, 12, TiltX: 0.3f, TiltY: 0f);
        return new CalibrationReport("Test (1920×1080)", "2026-01-01 10:00",
            [P(100, 100, 2, 0), P(1800, 100, 0, 2), P(100, 1000, -2, 0), P(1800, 1000, 30, 0)],
            1920, 1080, MmPerPixelX: legacy ? 0 : 0.1f, MmPerPixelY: legacy ? 0 : 0.1f);
    }

    private static (TabletDetailViewModel Vm, Settings Settings) Open(string tablet, CalibrationReport? report)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { Tablet = tablet,
            OutputMode = new OpenTabletDriver.Desktop.Reflection.PluginSettingStore(AbsoluteMode) { Path = AbsoluteMode } } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1920, Height = 1080, X = 960, Y = 540 },
            Tablet = new AreaSettings { Width = 100, Height = 100, X = 50, Y = 50 },
        };
        if (report != null)
        {
            var display = new DisplayInfo(1, "Test", 1920, 1080, 0, 0, IsPrimary: true);
            var data = SimulatedCalibration.Build(display, new TabletDigitizerSpec(100, 100, 1000, 1000),
                new MappingArea(50, 50, 100, 100), new MappingArea(960, 540, 1920, 1080), 4, 12f, new Random(1), out _)!;
            CalibrationProfile.Write(settings, tablet, data with { Report = report });
        }
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live), tabletDigitizer: (100f, 100f));
        Dispatcher.UIThread.RunJobs();
        return (vm, settings);
    }

    [AvaloniaFact]
    public void AStoredReport_ShowsItsRows_Figures_AndWarnings()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        var (vm, _) = Open("Calibration Results Shown", Report());

        Assert.True(vm.CalibrationResults.HasCalibrationReport);
        Assert.Equal("Test (1920×1080) · captured 2026-01-01 10:00", vm.CalibrationResults.CalibrationReportSummary);
        Assert.Equal(4, vm.CalibrationResults.CalibrationReportRows.Count);
        Assert.Equal(new CalibrationReportRow("4", "1800×1000", "1830×1000", "30, 0", "10, 20", "12"), vm.CalibrationResults.CalibrationReportRows[3]);

        Assert.True(vm.CalibrationResults.HasCalibrationFit);
        Assert.StartsWith("Pointing error corrected: ", vm.CalibrationResults.CalibrationFitText);
        Assert.True(vm.CalibrationResults.HasCalibrationFitWarning);
        Assert.StartsWith("Point 4 stands out (3.0 mm (30 px))", vm.CalibrationResults.CalibrationFitWarning);
        Assert.True(vm.CalibrationResults.HasCalibrationTilt);
        Assert.EndsWith("leaning right.", vm.CalibrationResults.CalibrationTiltText);

        Assert.Equal(["Typical offset", "Worst offset", "Typical pen tilt azimuth", "Typical pen tilt altitude"],
            vm.CalibrationResults.CalibrationFigures.Select(f => f.Label));
        Assert.Equal("3.0 mm (30 px)", vm.CalibrationResults.CalibrationFigures[1].Value);
        Assert.Equal("0°, leaning right", vm.CalibrationResults.CalibrationFigures[2].Value);

        Assert.Equal(4, vm.CalibrationResults.CalibrationErrorPoints.Count);
        Assert.Equal(new Avalonia.Size(1920, 1080), vm.CalibrationResults.CalibrationScreenSize);
        Assert.True(vm.CalibrationResults.HasCalibrationErrorMap);
        Assert.True(vm.ShowCalibrationDrawing);
        Assert.True(vm.ShowCalibrationTiltOption);
        Assert.True(vm.CanExportCalibration);
        vm.Dispose();
    }

    /// <summary>A capture from before taps recorded a screen position: a report with rows, but nothing to draw, no
    /// fit and no tilt.</summary>
    [AvaloniaFact]
    public void ALegacyReport_HasRows_ButNoDrawing()
    {
        var (vm, _) = Open("Calibration Results Legacy", Report(legacy: true));

        Assert.True(vm.CalibrationResults.HasCalibrationReport);
        Assert.All(vm.CalibrationResults.CalibrationReportRows, r => { Assert.Equal("—", r.Measured); Assert.Equal("—", r.Delta); });
        Assert.False(vm.CalibrationResults.HasCalibrationFit);
        Assert.False(vm.CalibrationResults.HasCalibrationTilt);
        Assert.Empty(vm.CalibrationResults.CalibrationFigures);
        Assert.False(vm.CalibrationResults.HasCalibrationErrorMap);
        Assert.False(vm.ShowCalibrationDrawing);
        Assert.True(vm.ShowCalibrationEmpty);
        Assert.True(vm.CanExportCalibration);
        vm.Dispose();
    }

    /// <summary>Clearing the calibration empties the results, and the tab's layout and Export are told, so the drawing
    /// gives way to the empty rectangle without a reload of the view.</summary>
    [AvaloniaFact]
    public async Task ClearingTheCalibration_EmptiesTheResults_AndTellsTheLayout()
    {
        var (vm, _) = Open("Calibration Results Cleared", Report());
        Assert.True(vm.ShowCalibrationDrawing);
        var raised = new HashSet<string?>();
        PropertyChangedEventHandler log = (_, e) => raised.Add(e.PropertyName);
        vm.PropertyChanged += log;

        await vm.ClearCalibrationCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.CalibrationResults.HasCalibrationReport);
        Assert.Equal("", vm.CalibrationResults.CalibrationReportSummary);
        Assert.Empty(vm.CalibrationResults.CalibrationReportRows);
        Assert.Empty(vm.CalibrationResults.CalibrationFigures);
        Assert.Empty(vm.CalibrationResults.CalibrationErrorPoints);
        Assert.False(vm.CalibrationResults.HasCalibrationFit);
        Assert.False(vm.CalibrationResults.HasCalibrationFitWarning);
        Assert.False(vm.CalibrationResults.HasCalibrationTilt);
        Assert.False(vm.ShowCalibrationDrawing);
        Assert.False(vm.CanExportCalibration);
        foreach (var name in new[] { nameof(vm.ShowCalibrationDrawing), nameof(vm.ShowCalibrationEmpty),
                     nameof(vm.ShowCalibrationTiltOption), nameof(vm.CanExportCalibration) })
            Assert.Contains(name, raised);
        vm.PropertyChanged -= log;
        vm.Dispose();
    }

    [AvaloniaFact]
    public void TheFigures_ArePrintedAgain_WhenTheUnitChanges()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        try
        {
            var (vm, _) = Open("Calibration Results Units", Report());
            Assert.Equal("3.0 mm (30 px)", vm.CalibrationResults.CalibrationFigures[1].Value);
            Assert.Contains(" mm (", vm.CalibrationResults.CalibrationFitText);

            UnitsSettings.Set(MeasurementUnits.Imperial);
            Dispatcher.UIThread.RunJobs();

            Assert.EndsWith(" in (30 px)", vm.CalibrationResults.CalibrationFigures[1].Value);
            Assert.Contains(" in (", vm.CalibrationResults.CalibrationFitText);
            Assert.Contains(" in (30 px)", vm.CalibrationResults.CalibrationFitWarning);
            Assert.Equal(4, vm.CalibrationResults.CalibrationReportRows.Count);
            vm.Dispose();
        }
        finally { UnitsSettings.Set(MeasurementUnits.Metric); }
    }

    /// <summary>What Copy puts on the clipboard: a title, a header, one tab-separated line a tap, then the fit, the
    /// warning and the tilt.</summary>
    [AvaloniaFact]
    public void TheReportText_IsTheRowsTabSeparated_ThenTheFitWarningAndTilt()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        var (vm, _) = Open("Calibration Results Text", Report());
        var r = vm.CalibrationResults;
        var lines = r.ReportText().Split(Environment.NewLine.ToCharArray(), StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Calibration report — Test (1920×1080) · captured 2026-01-01 10:00", lines[0]);
        Assert.Equal("#\tTarget (px)\tMeasured (px)\tΔ (px)\tMeasured raw (tablet)\tSamples", lines[1]);
        Assert.Equal("4\t1800×1000\t1830×1000\t30, 0\t10, 20\t12", lines[5]);
        Assert.Equal([r.CalibrationFitText, r.CalibrationFitWarning, r.CalibrationTiltText], lines[6..]);

        Assert.Equal("", Open("Calibration Results No Text", null).Vm.CalibrationResults.ReportText());
        vm.Dispose();
    }

    /// <summary>The Calibration tab, showing a report, binds without an error: its results through
    /// <see cref="TabletDetailViewModel.CalibrationResults"/>, its layout on the editor.</summary>
    [AvaloniaFact]
    public void TheCalibrationTab_BindsItsResults()
    {
        var (vm, _) = Open("Calibration Results Tab", Report());
        using var errors = BindingErrors.Capture();
        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        vm.Mapping.Displays = [new DisplayInfo(1, "Test", 1920, 1080, 0, 0, IsPrimary: true)];
        view.FindControl<RadioButton>("CalibrationTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        errors.AssertNone("the Calibration tab");
        var figures = view.FindControl<ItemsControl>("CalibrationFigures")!;
        Assert.True(figures.IsEffectivelyVisible);
        Assert.Equal(4, figures.ItemCount);
        window.Close();
        vm.Dispose();
    }

    /// <summary>The report dialog shows the same results the tab does, and binds without an error.</summary>
    [AvaloniaFact]
    public void TheReportDialog_ShowsTheResults()
    {
        var (vm, _) = Open("Calibration Results Dialog", Report());
        using var errors = BindingErrors.Capture();
        var dialog = new CalibrationReportDialog { DataContext = vm.CalibrationResults };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        errors.AssertNone(nameof(CalibrationReportDialog));
        var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? "").ToList();
        Assert.Contains("Test (1920×1080) · captured 2026-01-01 10:00", texts);
        Assert.Contains("1830×1000", texts);
        Assert.Contains(vm.CalibrationResults.CalibrationFitWarning, texts);
        dialog.Close();
        vm.Dispose();
    }

    /// <summary>The drawing's two checkboxes: offsets magnified by default, by the factor the checkbox names, and the
    /// tilt arrows off.</summary>
    [AvaloniaFact]
    public void TheDrawingOptions_StartMagnified_WithoutTilt()
    {
        var (vm, _) = Open("Calibration Results Options", Report());
        Assert.True(vm.CalibrationResults.MagnifyCalibrationOffsets);
        Assert.Equal(CalibrationResults.CalibrationOffsetExaggeration, vm.CalibrationResults.CalibrationOffsetScale);
        Assert.Equal([2.0, 4.0, 8.0], CalibrationResults.CalibrationMagnificationChoices);
        vm.CalibrationResults.CalibrationMagnification = 4;
        Assert.Equal(4, vm.CalibrationResults.CalibrationOffsetScale);
        Assert.False(vm.CalibrationResults.ShowCalibrationTilt);
        vm.CalibrationResults.MagnifyCalibrationOffsets = false;
        Assert.Equal(1, vm.CalibrationResults.CalibrationOffsetScale);
        vm.Dispose();
    }
}
