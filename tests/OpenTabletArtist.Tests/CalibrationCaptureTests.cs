using System.Collections.Generic;
using System.Numerics;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class CalibrationCaptureTests
{
    private static readonly TabletDigitizerSpec Digi = new(100, 100, 1000, 1000);
    private static readonly MappingArea Input = new(50, 50, 100, 100);

    // A full-display output mapping on the given display, stored the way OTD stores it: centred in its
    // virtual-desktop space, 0-based from the top-left of every display in the layout. Building it from the
    // display's screen position instead hid #1098, since the two only agree when that corner is at (0,0).
    private static MappingArea OutputFor(DisplayInfo d, IReadOnlyList<DisplayInfo>? layout = null)
    {
        var (cx, cy) = DisplayMappingApplier.MappedCenter(d, layout ?? [d]);
        return new(cx, cy, d.Width, d.Height);
    }

    // Build a real affine calibration + report from 4 corner taps, each a few px off-target, the way live
    // capture does: targets in OTD's space, the report relative to the output's origin there. The jitter can be
    // turned off for an exact calibration.
    private static (CalibrationProfile.CalibrationData cal, MappingArea output, List<Vector2> targets, List<Vector2> raw)
        MakeCalibration(DisplayInfo display, IReadOnlyList<DisplayInfo>? layout = null, bool jitterTaps = true)
    {
        var output = OutputFor(display, layout);
        var origin = AbsolutePositionMapper.OutputOrigin(output);
        var corners = new (double X, double Y)[] { (0.1, 0.1), (0.9, 0.1), (0.9, 0.9), (0.1, 0.9) };
        var jitter = new (float dx, float dy)[] { (3, -2), (-4, 1), (2, 5), (-1, -3) };

        var targets = new List<Vector2>();
        var raw = new List<Vector2>();
        for (int i = 0; i < 4; i++)
        {
            var target = new Vector2(
                (float)(origin.X + corners[i].X * display.Width),
                (float)(origin.Y + corners[i].Y * display.Height));
            var jittered = jitterTaps ? new Vector2(target.X + jitter[i].dx, target.Y + jitter[i].dy) : target;
            targets.Add(target);
            raw.Add(AbsolutePositionMapper.MapFromDesktop(jittered, Digi, Input, output)!.Value);
        }

        var m = CalibrationSolver.Solve(targets, raw, Digi, Input, output)!.Value;
        float ox = origin.X, oy = origin.Y;
        var pts = new List<CalibrationReportPoint>();
        for (int i = 0; i < 4; i++)
        {
            var mpx = AbsolutePositionMapper.MapToDesktop(raw[i], Digi, Input, output, false, false)!.Value;
            pts.Add(new CalibrationReportPoint(
                targets[i].X - ox, targets[i].Y - oy, raw[i].X, raw[i].Y, mpx.X - ox, mpx.Y - oy, 500, 16f, -8f));
        }
        var report = new CalibrationReport("Main (1920×1080)", "2026-07-09 12:00", pts);
        var cal = new CalibrationProfile.CalibrationData(m, Enabled: true, Fingerprint: "fp") with { Report = report };
        return (cal, output, targets, raw);
    }

    private static void AssertMatrixClose(Matrix3x2 a, Matrix3x2 b, int precision = 3)
    {
        Assert.Equal(a.M11, b.M11, precision); Assert.Equal(a.M12, b.M12, precision);
        Assert.Equal(a.M21, b.M21, precision); Assert.Equal(a.M22, b.M22, precision);
        Assert.Equal(a.M31, b.M31, precision); Assert.Equal(a.M32, b.M32, precision);
    }

    [Fact]
    public void Build_ThenJsonRoundTrip_PreservesPointsContextAndSolvedModel()
    {
        // An offset display exercises the display-relative → desktop target conversion.
        var display = new DisplayInfo(2, "Main", 1920, 1080, 100, 200, false);
        var (cal, output, targets, _) = MakeCalibration(display);

        var capture = CalibrationCaptureService.Build("T", Digi, Input, output, display, cal);
        var round = CalibrationCapture.FromJson(capture.ToJson());

        Assert.NotNull(round);
        Assert.Equal(CalibrationCapture.CurrentSchemaVersion, round!.SchemaVersion);
        Assert.Equal("T", round.Tablet);
        Assert.Equal("Corners", round.Mode);
        Assert.Equal(4, round.Points.Count);
        Assert.Equal("Affine", round.Solved!.Model);

        // Targets are stored as screen px (the display's screen position plus the display-relative target),
        // survive the round-trip, and come back in OTD's space for the solver.
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(cal.Report!.Points[i].TargetX + display.X, round.Points[i].TargetDesktopX, 2);
            Assert.Equal(cal.Report!.Points[i].TargetY + display.Y, round.Points[i].TargetDesktopY, 2);
            Assert.Equal(targets[i].X, round.TargetsInOtdSpace[i].X, 2);
            Assert.Equal(targets[i].Y, round.TargetsInOtdSpace[i].Y, 2);
        }
        // Context preserved.
        Assert.Equal(Digi.MaxX, round.Context.Digitizer.MaxX);
        Assert.Equal(2, round.Context.Display.Number);
        Assert.Equal(100, round.Context.Display.X);

        // Pen tilt (#481) survives the capture round-trip and reaches a re-solved report.
        Assert.Equal(16f, round.Points[0].TiltX, 3);
        Assert.Equal(-8f, round.Points[0].TiltY, 3);
        var resolved = CalibrationCaptureService.ReSolve(round, "Affine", "fp");
        Assert.True(resolved!.Report!.ComputeTilt() is { Count: 4 });
    }

    [Fact]
    public void ReSolve_Affine_MatchesDirectSolver()
    {
        var display = new DisplayInfo(1, "Main", 1920, 1080, 0, 0, true);
        var (cal, output, targets, raw) = MakeCalibration(display);
        var capture = CalibrationCaptureService.Build("T", Digi, Input, output, display, cal);

        var direct = CalibrationSolver.Solve(targets, raw, Digi, Input, output)!.Value;
        var resolved = CalibrationCaptureService.ReSolve(capture, "Affine", "fp");

        Assert.NotNull(resolved);
        Assert.Equal(CalibrationProfile.CalibrationModel.Affine, resolved!.Model);
        AssertMatrixClose(direct, resolved.Transform);
    }

    [Fact]
    public void ToCalibrationData_RestoresEmbeddedAffineExactly()
    {
        var display = new DisplayInfo(1, "Main", 1920, 1080, 0, 0, true);
        var (cal, output, _, _) = MakeCalibration(display);
        var capture = CalibrationCaptureService.Build("T", Digi, Input, output, display, cal);

        var restored = CalibrationCaptureService.ToCalibrationData(capture, "fp2");

        Assert.NotNull(restored);
        Assert.Equal(CalibrationProfile.CalibrationModel.Affine, restored!.Model);
        AssertMatrixClose(cal.Transform, restored.Transform);
        Assert.Equal("fp2", restored.Fingerprint);            // re-stamped to the current mapping
        Assert.Equal(4, restored.Report!.Points.Count);       // report rebuilt from the taps
    }

    [Fact]
    public void ReSolve_Homography_ProducesHomographyModel()
    {
        var display = new DisplayInfo(1, "Main", 1920, 1080, 0, 0, true);
        var (cal, output, _, _) = MakeCalibration(display);
        var capture = CalibrationCaptureService.Build("T", Digi, Input, output, display, cal);

        var resolved = CalibrationCaptureService.ReSolve(capture, "Homography", "fp");

        Assert.NotNull(resolved);
        Assert.Equal(CalibrationProfile.CalibrationModel.Homography, resolved!.Model);
    }

    [Fact]
    public void ReSolve_Grid_OnCornersCapture_ReturnsNull()
    {
        // A 4-corner capture isn't a grid (Cols/Rows = 0), so a Grid re-solve can't run.
        var display = new DisplayInfo(1, "Main", 1920, 1080, 0, 0, true);
        var (cal, output, _, _) = MakeCalibration(display);
        var capture = CalibrationCaptureService.Build("T", Digi, Input, output, display, cal);

        Assert.Null(CalibrationCaptureService.ReSolve(capture, "Grid", "fp"));
    }

    [Fact]
    public void Matches_SameContext_True_DifferentContext_False()
    {
        var display = new DisplayInfo(1, "Main", 1920, 1080, 0, 0, true);
        var (cal, output, _, _) = MakeCalibration(display);
        var capture = CalibrationCaptureService.Build("T", Digi, Input, output, display, cal);

        Assert.True(CalibrationCaptureService.Matches(capture, Digi, Input, output, display.Number, out _));

        // Different output area → mismatch.
        var otherOutput = new MappingArea(500, 500, 1280, 720);
        Assert.False(CalibrationCaptureService.Matches(capture, Digi, Input, otherOutput, display.Number, out var r1));
        Assert.Contains("mapping", r1);

        // Different digitizer range → mismatch (raw units meaningless).
        var otherDigi = new TabletDigitizerSpec(100, 100, 2000, 2000);
        Assert.False(CalibrationCaptureService.Matches(capture, otherDigi, Input, output, display.Number, out var r2));
        Assert.Contains("digitizer", r2);
    }

    // ── Displays left of, above, and away from the primary (#1098) ──────────────────────────────────

    private static readonly DisplayInfo Primary = new(1, "Primary", 1920, 1080, 0, 0, true);

    public static TheoryData<string, DisplayInfo, DisplayInfo[]> Layouts => new()
    {
        { "left of the primary", new(2, "Left", 1920, 1080, -1920, 0, false), [Primary, new(2, "Left", 1920, 1080, -1920, 0, false)] },
        { "above the primary", new(2, "Above", 2560, 1440, 0, -1440, false), [Primary, new(2, "Above", 2560, 1440, 0, -1440, false)] },
        { "the primary, with one left and above", Primary, [Primary, new(2, "Corner", 1920, 1080, -1920, -1080, false)] },
        { "right of the primary", new(2, "Right", 1920, 1080, 1920, 0, false), [Primary, new(2, "Right", 1920, 1080, 1920, 0, false)] },
        // The real MovInk layout: Display 2 sits 4 px above Display 1, so the pen display starts 4 px lower in
        // OTD's space than on screen.
        { "the MovInk's real layout", new(3, "Wacom DTH135", 1920, 1080, 2282, 2160, false),
            [new(1, "PA329CV", 3840, 2160, 0, 0, true), new(2, "PA329CV", 1920, 1080, 3840, -4, false), new(3, "Wacom DTH135", 1920, 1080, 2282, 2160, false)] },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void AnExactCalibration_StaysExact_ThroughExportAndRestore(string layout, DisplayInfo display, DisplayInfo[] displays)
    {
        _ = layout;
        var (cal, output, _, _) = MakeCalibration(display, displays, jitterTaps: false);
        Assert.Equal(0, cal.Report!.ComputeFit()!.Value.RmsErrorPx, 2);

        var capture = CalibrationCapture.FromJson(CalibrationCaptureService.Build("T", Digi, Input, output, display, cal).ToJson())!;
        var restored = CalibrationCaptureService.ToCalibrationData(capture, "fp")!;

        AssertMatrixClose(cal.Transform, restored.Transform);
        Assert.Equal(0, restored.Report!.ComputeFit()!.Value.RmsErrorPx, 2);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(cal.Report.Points[i].TargetX, restored.Report.Points[i].TargetX, 2);
            Assert.Equal(cal.Report.Points[i].TargetY, restored.Report.Points[i].TargetY, 2);
            Assert.Equal(cal.Report.Points[i].MeasuredX, restored.Report.Points[i].MeasuredX, 2);
            Assert.Equal(cal.Report.Points[i].MeasuredY, restored.Report.Points[i].MeasuredY, 2);
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void ReSolvingAnExport_GivesTheSameCorrection(string layout, DisplayInfo display, DisplayInfo[] displays)
    {
        _ = layout;
        var (cal, output, targets, raw) = MakeCalibration(display, displays);
        var capture = CalibrationCapture.FromJson(CalibrationCaptureService.Build("T", Digi, Input, output, display, cal).ToJson())!;

        var resolved = CalibrationCaptureService.ReSolve(capture, "Affine", "fp")!;

        AssertMatrixClose(cal.Transform, resolved.Transform);
        AssertMatrixClose(CalibrationSolver.Solve(targets, raw, Digi, Input, output)!.Value, resolved.Transform);
    }

    /// <summary>The reproduction from #1098: an identity calibration on a display left of the primary, whose
    /// report has no error, kept no error through export and restore.</summary>
    [Fact]
    public void TheReviewsReproduction_KeepsZeroError()
    {
        var digi = new TabletDigitizerSpec(100, 100, 1000, 1000);
        var input = new MappingArea(50, 50, 100, 100);
        var output = new MappingArea(960, 540, 1920, 1080);
        var display = new DisplayInfo(2, "Left", 1920, 1080, -1920, 0, false);
        var report = new CalibrationReport("Left (1920×1080)", "2026-12-12 12:00",
        [
            new(192, 108, 100, 100, 192, 108, 5, 10, 10),
            new(1728, 108, 900, 100, 1728, 108, 5, 10, 10),
            new(1728, 972, 900, 900, 1728, 972, 5, 10, 10),
            new(192, 972, 100, 900, 192, 972, 5, 10, 10),
        ]);
        var cal = new CalibrationProfile.CalibrationData(Matrix3x2.Identity, Enabled: true, Fingerprint: "fp") with { Report = report };
        Assert.Equal(0, report.ComputeFit()!.Value.RmsErrorPx, 2);

        var capture = CalibrationCapture.FromJson(CalibrationCaptureService.Build("T", digi, input, output, display, cal).ToJson())!;
        var restored = CalibrationCaptureService.ToCalibrationData(capture, "fp")!;

        Assert.Equal(0, restored.Report!.ComputeFit()!.Value.RmsErrorPx, 2);
        AssertMatrixClose(Matrix3x2.Identity, CalibrationCaptureService.ReSolve(capture, "Affine", "fp")!.Transform);
    }

    /// <summary>The simulated calibration places its targets as live capture does, so a perfect one is perfect on
    /// a display left of the primary too: no correction, and a report with no error.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public void APerfectSimulatedCalibration_ChangesNothing_OnAnyLayout(string layout, DisplayInfo display, DisplayInfo[] displays)
    {
        _ = layout;
        var output = OutputFor(display, displays);
        var data = SimulatedCalibration.Build(display, Digi, Input, output, 9, 0, new System.Random(1), out var error);
        Assert.True(data != null, error);
        AssertMatrixClose(Matrix3x2.Identity, data!.Transform);
        Assert.Equal(0, data.Report!.ComputeFit()!.Value.RmsErrorPx, 2);

        // Each simulated tap is the raw position a pen on that target reports through this mapping: mapped back
        // through OTD's space it lands on its display-relative target. Placing the targets from the display's
        // screen position instead still solves to identity, but with taps a real pen would never produce.
        var origin = AbsolutePositionMapper.OutputOrigin(output);
        foreach (var p in data.Report.Points)
        {
            var landed = AbsolutePositionMapper.MapToDesktop(new Vector2(p.RawX, p.RawY), Digi, Input, output, false, false)!.Value - origin;
            Assert.Equal(p.TargetX, landed.X, 1);
            Assert.Equal(p.TargetY, landed.Y, 1);
        }
    }

    [Fact]
    public void FromJson_Garbage_ReturnsNull()
    {
        Assert.Null(CalibrationCapture.FromJson("not json at all"));
        Assert.Null(CalibrationCapture.FromJson("{ \"unclosed\": "));
    }
}
