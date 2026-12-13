using System;
using System.Linq;
using System.Numerics;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class CalibrationModelsTests
{
    private static readonly Vector2[] Corners =
        { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1), new(0, 0) };

    // --- Homography (#195) ---

    [Fact]
    public void SolveHomography_RecoversAKnownPerspectiveMap()
    {
        var h = new Homography(1.1f, 0.05f, 0.02f, -0.03f, 0.95f, -0.01f, 0.08f, -0.04f, 1f);
        var to = Corners.Select(h.Project).ToArray();

        var solved = CalibrationMath.SolveHomography(Corners, to);

        Assert.NotNull(solved);
        foreach (var p in Corners)
        {
            var e = h.Project(p);
            var a = solved!.Value.Project(p);
            Assert.Equal(e.X, a.X, 3);
            Assert.Equal(e.Y, a.Y, 3);
        }
    }

    [Fact]
    public void SolveHomography_IsIdentity_WhenFromEqualsTo()
    {
        var h = CalibrationMath.SolveHomography(Corners, Corners);
        Assert.NotNull(h);
        foreach (var p in Corners)
        {
            var a = h!.Value.Project(p);
            Assert.Equal(p.X, a.X, 4);
            Assert.Equal(p.Y, a.Y, 4);
        }
    }

    [Fact]
    public void SolveHomography_NullWithFewerThanFourPoints()
    {
        var three = Corners.Take(3).ToArray();
        Assert.Null(CalibrationMath.SolveHomography(three, three));
    }

    [Fact]
    public void Homography_CsvRoundTrips()
    {
        var h = new Homography(1.1f, 0.05f, 0.02f, -0.03f, 0.95f, -0.01f, 0.08f, -0.04f, 1f);
        var parsed = Homography.TryParse(h.ToCsv());
        Assert.NotNull(parsed);
        Assert.Equal(h, parsed!.Value);
    }

    [Fact]
    public void Homography_TryParse_RejectsGarbage()
    {
        Assert.Null(Homography.TryParse(""));
        Assert.Null(Homography.TryParse("1,2,3"));
        Assert.Null(Homography.TryParse("a,b,c,d,e,f,g,h,i"));
    }

    // --- Grid (#196) ---

    [Fact]
    public void Grid_ZeroOffsets_LeavePointUnchanged()
    {
        var g = new CalibrationGrid(2, 2, -1, -1, 1, 1,
            new[] { Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero });
        var p = new Vector2(0.3f, -0.2f);
        Assert.Equal(p, g.Apply(p));
    }

    [Fact]
    public void Grid_BilinearlyInterpolatesOffsets()
    {
        // 2×2 over [-1,1]²; X-offset 0 on the left edge, 0.2 on the right edge.
        var g = new CalibrationGrid(2, 2, -1, -1, 1, 1, new[]
        {
            new Vector2(0, 0), new Vector2(0.2f, 0),
            new Vector2(0, 0), new Vector2(0.2f, 0),
        });

        var r = g.Apply(new Vector2(0, 0)); // centre → halfway → +0.1
        Assert.Equal(0.10f, r.X, 4);
        Assert.Equal(0f, r.Y, 4);
    }

    [Fact]
    public void Grid_ClampsOutsideBounds()
    {
        var g = new CalibrationGrid(2, 2, -1, -1, 1, 1, new[]
        {
            new Vector2(0.5f, 0), new Vector2(0.5f, 0),
            new Vector2(0.5f, 0), new Vector2(0.5f, 0),
        });
        var r = g.Apply(new Vector2(5, 5)); // clamped to the (uniform) corner offset
        Assert.Equal(5.5f, r.X, 4);
    }

    [Fact]
    public void Grid_CsvRoundTrips()
    {
        var g = new CalibrationGrid(3, 2, -1, -0.8f, 0.9f, 1, new[]
        {
            new Vector2(0.1f, 0.2f), new Vector2(0.3f, 0.4f), new Vector2(0.5f, 0.6f),
            new Vector2(0.7f, 0.8f), new Vector2(0.9f, 1.0f), new Vector2(1.1f, 1.2f),
        });

        var p = CalibrationGrid.TryParse(g.ToCsv());

        Assert.NotNull(p);
        Assert.Equal(3, p!.Cols);
        Assert.Equal(2, p.Rows);
        Assert.Equal(g.MinX, p.MinX, 4);
        Assert.Equal(g.MaxY, p.MaxY, 4);
        for (int i = 0; i < g.Offsets.Length; i++)
        {
            Assert.Equal(g.Offsets[i].X, p.Offsets[i].X, 4);
            Assert.Equal(g.Offsets[i].Y, p.Offsets[i].Y, 4);
        }
    }

    [Fact]
    public void Grid_TryParse_RejectsWrongLength()
    {
        Assert.Null(CalibrationGrid.TryParse(""));
        Assert.Null(CalibrationGrid.TryParse("2,2,-1,-1,1,1,0,0")); // says 2×2 but only one offset
    }

    // --- Calibration report (#460) ---

    [Fact]
    public void CalibrationReport_RoundTripsThroughSerialize()
    {
        var report = new CalibrationReport("DELL U4323QE (3840×2160)", "2026-07-08 14:22", new[]
        {
            new CalibrationReportPoint(384f, 216f, 12840.5f, 7220f, 390f, 220.5f, 6),
            new CalibrationReportPoint(1920f, 1080f, 30390f, 17810.25f, 1912f, 1077f, 8),
        });

        var parsed = CalibrationReport.TryParse(report.Serialize());

        Assert.NotNull(parsed);
        Assert.Equal("2026-07-08 14:22", parsed!.CapturedAt);
        Assert.Equal(2, parsed.Points.Count);
        Assert.Equal(report.Points[0], parsed.Points[0]);       // pixel-equivalent round-trips too (#461)
        Assert.Equal(report.Points[1], parsed.Points[1]);
    }

    /// <summary>The screen's size is stored with the report, so its results can be drawn in that screen's shape.
    /// A report saved before that has three fields and still reads, taking the size from its display name.</summary>
    [Fact]
    public void CalibrationReport_KeepsTheScreenSize()
    {
        var pts = new[] { new CalibrationReportPoint(384f, 216f, 1f, 2f, 390f, 220f, 6) };
        var report = new CalibrationReport("Cintiq", "t", pts, 2560, 1440);

        var parsed = CalibrationReport.TryParse(report.Serialize())!;
        Assert.Equal((2560, 1440), parsed.ScreenSize);

        var older = new CalibrationReport("DELL U4323QE (3840×2160)", "t", pts);
        Assert.Equal(3, older.Serialize().Split('|').Length);
        Assert.Equal((3840, 2160), CalibrationReport.TryParse(older.Serialize())!.ScreenSize);

        Assert.Null(new CalibrationReport("Main", "t", pts).ScreenSize);
        Assert.Null(CalibrationReport.TryParse("Main|t|384,216,1,2,390,220,6|wide"));
    }

    /// <summary>A report records how much of the tablet a screen pixel covers, so its offsets can be given in
    /// millimetres; it round-trips, and a report without it still reads, in pixels only.</summary>
    [Fact]
    public void CalibrationReport_GivesItsOffsetsInMillimetres()
    {
        // One tap 10 px right of its target, one 10 px below, at 0.155 mm a pixel across and 0.2 mm down.
        var pts = new[]
        {
            new CalibrationReportPoint(100f, 100f, 1f, 1f, 110f, 100f, 6),
            new CalibrationReportPoint(500f, 500f, 2f, 2f, 500f, 510f, 6),
        };
        var report = new CalibrationReport("D", "t", pts, 1920, 1080, 0.155f, 0.2f);

        var parsed = CalibrationReport.TryParse(report.Serialize())!;
        Assert.Equal(0.155f, parsed.MmPerPixelX);
        Assert.Equal(0.2f, parsed.MmPerPixelY);
        Assert.Equal(1.55f, parsed.ErrorMm(parsed.Points[0]), 3);
        Assert.Equal(2.0f, parsed.ErrorMm(parsed.Points[1]), 3);
        var fit = parsed.ComputeFit()!.Value;
        Assert.Equal(2.0f, fit.MaxErrorMm, 3);
        Assert.Equal(MathF.Sqrt((1.55f * 1.55f + 4f) / 2), fit.RmsErrorMm, 3);

        var unscaled = CalibrationReport.TryParse(new CalibrationReport("D", "t", pts, 1920, 1080).Serialize())!;
        Assert.False(unscaled.HasPhysicalScale);
        Assert.False(unscaled.ComputeFit()!.Value.HasMm);
    }

    /// <summary>A real 9-point calibration on a MovInk 13, read the way an imported capture is: its offsets come
    /// out in millimetres, as measured from its own taps (0.155 mm a pixel on that 1920×1080 screen).</summary>
    [Fact]
    public void ARealCapture_GivesItsOffsetsInMillimetres()
    {
        var json = System.IO.File.ReadAllText(System.IO.Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "calibration-movink13-9point-real-1.json"));
        var capture = CalibrationCapture.FromJson(json)!;
        var report = CalibrationCaptureService.ToCalibrationData(capture, "fp")!.Report!;

        Assert.Equal(297.76f / 1920, report.MmPerPixelX, 5);
        Assert.Equal(167.49f / 1080, report.MmPerPixelY, 5);
        var fit = report.ComputeFit()!.Value;
        // This capture's display starts 4 px lower in OTD's space than on screen (Display 2 sits 4 px above
        // Display 1). Before #1098 the restored report mixed the two and read 1.84 / 2.75 mm, with a false
        // 0.6 mm downward shift; these are the taps as captured.
        Assert.Equal(1.74f, fit.RmsErrorMm, 2);
        Assert.Equal(2.52f, fit.MaxErrorMm, 2);
    }

    [Fact]
    public void CalibrationReport_RoundTrips_WithTilt()
    {
        // Points carrying pen tilt serialize as 9 fields and round-trip (#481).
        var report = new CalibrationReport("Main", "2026-07-09 09:00", new[]
        {
            new CalibrationReportPoint(384f, 216f, 12840.5f, 7220f, 390f, 220.5f, 6, 18f, -12f),
            new CalibrationReportPoint(1920f, 1080f, 30390f, 17810.25f, 1912f, 1077f, 8, 20f, -10f),
        });

        var parsed = CalibrationReport.TryParse(report.Serialize());

        Assert.NotNull(parsed);
        Assert.Equal(report.Points[0], parsed!.Points[0]);
        Assert.Equal(18f, parsed.Points[0].TiltX);
        Assert.Equal(-12f, parsed.Points[0].TiltY);
        Assert.True(parsed.Points[0].HasTilt);
    }

    [Fact]
    public void CalibrationReport_LegacyPoints_HaveNoTilt()
    {
        // 7-field points (pre-#481) parse with NaN tilt and report HasTilt = false.
        var parsed = CalibrationReport.TryParse("Main|t|100,200,3000,6000,101,201,5");
        var p = Assert.Single(parsed!.Points);
        Assert.False(p.HasTilt);
        Assert.True(float.IsNaN(p.AltitudeDeg));
        Assert.Null(parsed.ComputeTilt());
    }

    [Fact]
    public void CalibrationReport_ComputeTilt_AveragesTapsWithTilt()
    {
        var report = new CalibrationReport("Main", "t", new[]
        {
            new CalibrationReportPoint(0, 0, 0, 0, 1, 1, 5, 20f, 0f),
            new CalibrationReportPoint(0, 0, 0, 0, 1, 1, 5, 20f, 0f),
            new CalibrationReportPoint(0, 0, 0, 0, 1, 1, 5, float.NaN, float.NaN), // no tilt → ignored
        });

        var tilt = report.ComputeTilt();

        Assert.NotNull(tilt);
        Assert.Equal(2, tilt!.Value.Count);                       // only the two tilted taps
        Assert.Equal(TiltMath.Azimuth(20f, 0f), tilt.Value.AzimuthDeg, 3);
        Assert.True(tilt.Value.AltitudeDeg < 90f);                // leaning, not upright
    }

    [Fact]
    public void TiltMath_Upright_Is90Altitude_AndLeanDirectionIsAzimuth()
    {
        Assert.Equal(90f, TiltMath.Altitude(0f, 0f), 3);          // no tilt → perpendicular
        Assert.Equal(0f, TiltMath.Azimuth(30f, 0f), 3);           // lean along +X → azimuth 0
        Assert.Equal(90f, TiltMath.Azimuth(0f, 30f), 3);          // lean along +Y → azimuth 90
        Assert.True(TiltMath.Altitude(45f, 0f) < 90f);
    }

    [Fact]
    public void CalibrationReport_ParsesLegacyFiveFieldPoints_WithoutPixelEquivalent()
    {
        // Reports written before #461 have 5 fields per point (tx,ty,rx,ry,n) and no pixel-equivalent.
        var parsed = CalibrationReport.TryParse("Display 1|2026-01-01 10:00|100,200,3000,6000,5");

        Assert.NotNull(parsed);
        var p = Assert.Single(parsed!.Points);
        Assert.Equal(100f, p.TargetX);
        Assert.Equal(5, p.Samples);
        Assert.True(float.IsNaN(p.MeasuredX));
        Assert.True(float.IsNaN(p.MeasuredY));
        Assert.True(float.IsNaN(p.ErrorPx));
        Assert.Null(parsed.ComputeFit());                        // no pixel data → no fit
    }

    [Fact]
    public void CalibrationReport_TryParse_RejectsGarbageAndEmpty()
    {
        Assert.Null(CalibrationReport.TryParse(""));
        Assert.Null(CalibrationReport.TryParse("only|two"));               // missing the points field
        Assert.Null(CalibrationReport.TryParse("d|t|1,2,3"));              // a point needs 5 or 7 fields
        Assert.Null(CalibrationReport.TryParse("d|t|1,2,3,4,5,6"));        // 6 fields is neither
    }

    [Fact]
    public void CalibrationReportPoint_ErrorPx_IsTargetToMeasuredDistance()
    {
        // Measured landed 3 px right, 4 px down of target → 5 px error (3-4-5).
        var p = new CalibrationReportPoint(100f, 100f, 0, 0, 103f, 104f, 4);
        Assert.Equal(5f, p.ErrorPx, 3);
    }

    [Fact]
    public void CalibrationReport_ComputeFit_SummarizesErrorAndFlagsOutlier()
    {
        // Three consistent ~5 px taps and one gross misfire at (100,100)-off ≈ 141 px.
        var report = new CalibrationReport("D", "t", new[]
        {
            new CalibrationReportPoint(0f, 0f, 0, 0, 3f, 4f, 4),        // 5 px
            new CalibrationReportPoint(100f, 0f, 0, 0, 103f, 4f, 4),   // 5 px
            new CalibrationReportPoint(0f, 100f, 0, 0, 3f, 104f, 4),   // 5 px
            new CalibrationReportPoint(100f, 100f, 0, 0, 200f, 200f, 4), // ~141 px — outlier
        });

        var fit = report.ComputeFit();

        Assert.NotNull(fit);
        Assert.Equal(4, fit!.Value.PointCount);
        Assert.True(fit.Value.MaxErrorPx > 100f);
        Assert.True(fit.Value.HasOutlier);
        Assert.Equal(3, fit.Value.OutlierIndex);        // the 4th point (index 3)
    }

    [Fact]
    public void CalibrationReport_ComputeFit_NoOutlier_WhenTapsConsistent()
    {
        var report = new CalibrationReport("D", "t", new[]
        {
            new CalibrationReportPoint(0f, 0f, 0, 0, 6f, 8f, 4),        // 10 px
            new CalibrationReportPoint(100f, 0f, 0, 0, 108f, 6f, 4),   // 10 px
            new CalibrationReportPoint(0f, 100f, 0, 0, 8f, 106f, 4),   // ~10 px
            new CalibrationReportPoint(100f, 100f, 0, 0, 106f, 108f, 4), // 10 px
        });

        var fit = report.ComputeFit();

        Assert.NotNull(fit);
        Assert.False(fit!.Value.HasOutlier);
        Assert.Equal(-1, fit.Value.OutlierIndex);
    }
}
