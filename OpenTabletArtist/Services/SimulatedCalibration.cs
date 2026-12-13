using System;
using System.Collections.Generic;
using System.Numerics;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Services;

/// <summary>
/// A calibration made without a pen, for the developer page: the calibration screen's targets, each "tapped"
/// up to <c>jitterPx</c> away from where it is, solved and reported exactly as a real capture is. With no
/// jitter it is a perfect calibration, one that changes nothing; with some, a slightly wrong one.
/// </summary>
public static class SimulatedCalibration
{
    /// <summary>Build it, or return null with <paramref name="error"/> saying why.</summary>
    public static CalibrationProfile.CalibrationData? Build(
        DisplayInfo display, TabletDigitizerSpec digi, MappingArea input, MappingArea output,
        int points, float jitterPx, Random rng, out string error)
    {
        if (CalibrationTargets.ForPoints(points) is not { } targets)
        { error = $"There is no {points}-point calibration; it is 4, 9 or 25."; return null; }

        float Jitter() => jitterPx <= 0 ? 0f : (float)((rng.NextDouble() * 2 - 1) * jitterPx);

        // Targets in OTD's virtual-desktop space, as live capture places them: from the output's origin there,
        // not the display's screen position, which differs when a display sits left of or above the primary
        // (#1098).
        var origin = AbsolutePositionMapper.OutputOrigin(output);
        var targetsDesktop = new List<Vector2>(targets.Count);
        var measuredRaw = new List<Vector2>(targets.Count);
        foreach (var (cx, cy) in targets)
        {
            var target = new Vector2((float)(origin.X + cx * output.Width), (float)(origin.Y + cy * output.Height));
            var tapped = new Vector2(target.X + Jitter(), target.Y + Jitter());
            if (AbsolutePositionMapper.MapFromDesktop(tapped, digi, input, output) is not { } raw)
            { error = "Couldn't map the simulated taps back to tablet units."; return null; }
            targetsDesktop.Add(target);
            measuredRaw.Add(raw);
        }

        // Least-squares affine: the model every real capture writes, at 4, 9 and 25 points alike (#486).
        if (CalibrationSolver.Solve(targetsDesktop, measuredRaw, digi, input, output) is not { } m)
        { error = "Couldn't solve a calibration from the simulated taps. Try again."; return null; }

        var fingerprint = CalibrationProfile.Fingerprint(input, output, display.Number);
        var report = BuildReport(display, targetsDesktop, measuredRaw, digi, input, output, rng);
        var (mmX, mmY) = AbsolutePositionMapper.MmPerPixel(input, output);
        report = report with { MmPerPixelX = mmX, MmPerPixelY = mmY };
        error = "";
        return new CalibrationProfile.CalibrationData(m, Enabled: true, Fingerprint: fingerprint) with { Report = report };
    }

    // The recorded-points report, as CalibrationViewModel.BuildReport writes it: display-relative target and
    // pixel-equivalent, raw units, a plausible sample count and tilt per tap.
    private static CalibrationReport BuildReport(
        DisplayInfo display, List<Vector2> targetsDesktop, List<Vector2> measuredRaw,
        TabletDigitizerSpec digi, MappingArea input, MappingArea output, Random rng)
    {
        var origin = AbsolutePositionMapper.OutputOrigin(output);
        float ox = origin.X, oy = origin.Y;
        var points = new List<CalibrationReportPoint>(measuredRaw.Count);
        for (int i = 0; i < measuredRaw.Count; i++)
        {
            var measuredPx = AbsolutePositionMapper.MapToDesktop(measuredRaw[i], digi, input, output, false, false);
            float mx = float.NaN, my = float.NaN;
            if (measuredPx is { } p) { mx = p.X - ox; my = p.Y - oy; }
            // A plausible natural hold (about 65 degrees, leaning down-right) with a little jitter, so the
            // tilt readout has data to show (#481).
            float tiltX = 18f + (float)(rng.NextDouble() * 2 - 1) * 4f;
            float tiltY = -12f + (float)(rng.NextDouble() * 2 - 1) * 4f;
            points.Add(new CalibrationReportPoint(
                targetsDesktop[i].X - ox, targetsDesktop[i].Y - oy,
                measuredRaw[i].X, measuredRaw[i].Y, mx, my, rng.Next(300, 620), tiltX, tiltY));
        }
        var name = $"{display.DisplayTitle} ({display.Width}×{display.Height})";
        return new CalibrationReport(name, DateTime.Now.ToString("yyyy-MM-dd HH:mm"), points, display.Width, display.Height);
    }
}
