using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// What a stored calibration's report says, ready to show: the per-tap rows (#460), the fit and its outlier warning
/// (#461), the pen tilt (#481), the figures beside the drawing, and the points the drawing plots. Shown on the
/// Calibration tab and in the report dialog. Pulled out of <see cref="TabletDetailViewModel"/> as the presentation
/// half of calibration (#751).
///
/// It only presents: the tablet editor reads the stored calibration and hands the report to <see cref="Show"/>, and
/// keeps everything that changes the calibration (calibrate, turn on or off, clear, import, export) and the tab's
/// layout flags, which combine these results with the mode, the connection and the mapping. After a
/// <see cref="Show"/> it tells its layout itself, so this class raises no event and holds no subscription.
/// </summary>
public partial class CalibrationResults : ObservableObject
{
    // The report shown, kept so a change of units can print its figures again.
    private CalibrationReport? _report;

    /// <summary>The report has recorded taps: the report card, its dialog and Export are offered.</summary>
    [ObservableProperty] private bool _hasCalibrationReport;
    [ObservableProperty] private string _calibrationReportSummary = "";

    // Fit quality derived from the recorded taps (#461): the pre-calibration pointing error, and a
    // warning when one tap looks like a misfire.
    [ObservableProperty] private bool _hasCalibrationFit;
    [ObservableProperty] private string _calibrationFitText = "";
    [ObservableProperty] private bool _hasCalibrationFitWarning;
    [ObservableProperty] private string _calibrationFitWarning = "";

    // Average pen tilt across the taps (#481) — surfaced so the natural drawing angle is visible.
    [ObservableProperty] private bool _hasCalibrationTilt;
    [ObservableProperty] private string _calibrationTiltText = "";

    /// <summary>The recorded taps that carry a pixel-equivalent, for the error map. Empty for a legacy
    /// capture, which has no measured position to draw against its target.</summary>
    [ObservableProperty] private IReadOnlyList<CalibrationReportPoint> _calibrationErrorPoints = [];

    /// <summary>The size of the screen the calibration ran on, so the map is drawn in that screen's shape. Empty for
    /// a report that recorded none.</summary>
    [ObservableProperty] private Avalonia.Size _calibrationScreenSize;

    /// <summary>There are points to draw — gates the whole map block.</summary>
    [ObservableProperty] private bool _hasCalibrationErrorMap;

    /// <summary>How much the calibration drawing magnifies each offset by default, so it can be seen at all.</summary>
    public const double CalibrationOffsetExaggeration = 8;

    /// <summary>The factors offered beside the magnify checkbox.</summary>
    public static IReadOnlyList<double> CalibrationMagnificationChoices { get; } = [2, 4, 8];

    /// <summary>Magnify the offsets so they can be seen (on by default). Off, they are drawn at their real size, to
    /// see how small they really are. The factor is shown beside the checkbox, so the magnification is never unsaid.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationOffsetScale))]
    private bool _magnifyCalibrationOffsets = true;

    /// <summary>How much to magnify the offsets while <see cref="MagnifyCalibrationOffsets"/> is on: one of
    /// <see cref="CalibrationMagnificationChoices"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationOffsetScale))]
    private double _calibrationMagnification = CalibrationOffsetExaggeration;

    /// <summary>Draw each tap's pen tilt as an arrow on the calibration drawing.</summary>
    [ObservableProperty] private bool _showCalibrationTilt;

    public double CalibrationOffsetScale => MagnifyCalibrationOffsets ? CalibrationMagnification : 1;

    /// <summary>The figures under the calibration results, all in one form: how far off the pen was, then how it
    /// was held.</summary>
    public ObservableCollection<CalibrationFigure> CalibrationFigures { get; } = new();
    public ObservableCollection<CalibrationReportRow> CalibrationReportRows { get; } = new();

    /// <summary>The figures' labels with a dash for each value, shown when there are no results.</summary>
    public IReadOnlyList<CalibrationFigure> CalibrationFigurePlaceholders { get; } =
    [
        new("Typical offset", "—"), new("Worst offset", "—"),
        new("Typical pen tilt azimuth", "—"), new("Typical pen tilt altitude", "—"),
    ];

    /// <summary>The units preference changed: print the same report's figures again.</summary>
    public void Reprint() => Show(_report);

    // An offset as a distance on the tablet's surface, in the chosen unit, with its pixels after: pixels alone mean
    // a different size at every display resolution. Pixels only, for a report that didn't record the scale.
    private static string FormatOffset(float px, float mm) => float.IsNaN(mm)
        ? $"{px:0} px"
        : $"{TabletAboutInfo.FormatSmallLength(mm, UnitsSettings.Current)} ({px:0} px)";

    /// <summary>Rebuild everything from the calibration's stored report, or clear it when there is none.</summary>
    public void Show(CalibrationReport? report)
    {
        _report = report;
        CalibrationReportRows.Clear();
        CalibrationFitText = "";
        CalibrationFitWarning = "";
        HasCalibrationFit = false;
        HasCalibrationFitWarning = false;
        CalibrationTiltText = "";
        HasCalibrationTilt = false;
        CalibrationErrorPoints = System.Array.Empty<CalibrationReportPoint>();
        CalibrationScreenSize = default;
        HasCalibrationErrorMap = false;
        CalibrationFigures.Clear();
        if (report is null || report.Points.Count == 0)
        {
            HasCalibrationReport = false;
            CalibrationReportSummary = "";
            return;
        }

        // The map draws target -> measured per point, so it needs the points that recorded a
        // pixel-equivalent; legacy captures stored NaN there and simply have no map.
        var mappable = report.Points.Where(p => !float.IsNaN(p.MeasuredX) && !float.IsNaN(p.MeasuredY)).ToList();
        CalibrationScreenSize = report.ScreenSize is var (sw, sh) ? new Avalonia.Size(sw, sh) : default;
        CalibrationErrorPoints = mappable;
        HasCalibrationErrorMap = mappable.Count > 0;
        for (int i = 0; i < report.Points.Count; i++)
        {
            var p = report.Points[i];
            bool hasPx = !float.IsNaN(p.MeasuredX) && !float.IsNaN(p.MeasuredY);
            // Δ is the signed per-axis offset (measured − target) so its direction is visible, e.g. "-7, 3".
            string delta = hasPx
                ? $"{(int)MathF.Round(p.MeasuredX - p.TargetX)}, {(int)MathF.Round(p.MeasuredY - p.TargetY)}"
                : "—";
            CalibrationReportRows.Add(new CalibrationReportRow(
                (i + 1).ToString(),
                $"{p.TargetX:0}×{p.TargetY:0}",
                hasPx ? $"{p.MeasuredX:0}×{p.MeasuredY:0}" : "—",
                delta,
                $"{p.RawX:0}, {p.RawY:0}",
                p.Samples.ToString()));
        }
        CalibrationReportSummary = $"{report.DisplayName} · captured {report.CapturedAt}";
        HasCalibrationReport = true;

        // Fit quality: the pre-calibration pointing error the taps recorded (#461). A single outlier tap
        // is flagged as a likely misfire — the practical "this capture looks off" signal.
        if (report.ComputeFit() is { } fit)
        {
            CalibrationFitText = $"Pointing error corrected: {FormatOffset(fit.RmsErrorPx, fit.RmsErrorMm)} RMS · up to {FormatOffset(fit.MaxErrorPx, fit.MaxErrorMm)}";
            // Both, deliberately. A single average is the thing the map exists to replace: the drift usually
            // grows toward one corner, and "typical" alone hides that.
            CalibrationFigures.Add(new("Typical offset", FormatOffset(fit.RmsErrorPx, fit.RmsErrorMm)));
            CalibrationFigures.Add(new("Worst offset", FormatOffset(fit.MaxErrorPx, fit.MaxErrorMm)));
            HasCalibrationFit = true;
            if (fit.HasOutlier && fit.OutlierIndex < report.Points.Count)
            {
                CalibrationFitWarning =
                    $"Point {fit.OutlierIndex + 1} stands out ({FormatOffset(report.Points[fit.OutlierIndex].ErrorPx, report.ErrorMm(report.Points[fit.OutlierIndex]))}) — " +
                    "that tap may have missed the target; consider redoing the calibration.";
                HasCalibrationFitWarning = true;
            }
        }

        // Natural pen tilt across the taps (#481). Absent when the tablet doesn't report tilt.
        if (report.ComputeTilt() is { } tilt)
        {
            CalibrationTiltText =
                $"Pen tilt while calibrating: {tilt.AltitudeDeg:0}° from the surface, leaning {Compass(tilt.AzimuthDeg)}.";
            HasCalibrationTilt = true;
            // Numbers, with the direction in words beside the azimuth: 0° points right and the angle grows
            // clockwise, which few people can picture from the number alone.
            CalibrationFigures.Add(new("Typical pen tilt azimuth", $"{tilt.AzimuthDeg:0}°, leaning {Compass(tilt.AzimuthDeg)}"));
            CalibrationFigures.Add(new("Typical pen tilt altitude", $"{tilt.AltitudeDeg:0}° above the surface"));
        }
    }

    // Azimuth (0° = +X / right, increasing toward +Y / down) → a rough compass word for the readout.
    private static string Compass(float azimuthDeg)
    {
        string[] dirs = { "right", "down-right", "down", "down-left", "left", "up-left", "up", "up-right" };
        int idx = (int)MathF.Round(azimuthDeg / 45f) & 7;
        return dirs[idx];
    }

    /// <summary>The report as tab-separated text, for sharing and debugging (#460). Empty when there is no
    /// report.</summary>
    internal string ReportText()
    {
        if (!HasCalibrationReport) return "";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Calibration report — {CalibrationReportSummary}");
        sb.AppendLine("#\tTarget (px)\tMeasured (px)\tΔ (px)\tMeasured raw (tablet)\tSamples");
        foreach (var r in CalibrationReportRows)
            sb.Append(r.Index).Append('\t').Append(r.Target).Append('\t').Append(r.Measured).Append('\t')
              .Append(r.Delta).Append('\t').Append(r.Raw).Append('\t').Append(r.Samples).Append('\n');
        if (HasCalibrationFit) sb.Append('\n').AppendLine(CalibrationFitText);
        if (HasCalibrationFitWarning) sb.AppendLine(CalibrationFitWarning);
        if (HasCalibrationTilt) sb.AppendLine(CalibrationTiltText);
        return sb.ToString();
    }

    /// <summary>Copy the calibration report as tab-separated text for sharing / debugging (#460).</summary>
    [RelayCommand]
    private void CopyCalibrationReport()
    {
        if (!HasCalibrationReport) return;
        ClipboardText.TrySet(ReportText());
    }
}
