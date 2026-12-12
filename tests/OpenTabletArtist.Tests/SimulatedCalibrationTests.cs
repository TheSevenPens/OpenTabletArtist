using System;
using System.Linq;
using System.Numerics;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The developer page's simulated calibrations: a perfect one changes nothing, a slightly wrong one
/// changes a little, and both have their points where the real calibration screen puts them.</summary>
public class SimulatedCalibrationTests
{
    private static readonly TabletDigitizerSpec Digi = new(100, 100, 1000, 1000);
    private static readonly MappingArea Input = new(50, 50, 100, 100);
    private static readonly MappingArea Output = new(960, 540, 1920, 1080);
    private static readonly DisplayInfo Display = new(1, "Test", 1920, 1080, 0, 0, IsPrimary: true);

    private static Vector2 Corrected(Matrix3x2 m, Vector2 raw)
    {
        var n = CalibrationMath.ToNormalized(raw, Digi.MaxX, Digi.MaxY);
        return CalibrationMath.FromNormalized(Vector2.Transform(n, m), Digi.MaxX, Digi.MaxY);
    }

    // How far the correction moves a raw position, in tablet units, worst case over a spread of positions.
    private static float MaxShift(Matrix3x2 m) =>
        (from x in new[] { 0f, 250f, 500f, 750f, 1000f }
         from y in new[] { 0f, 250f, 500f, 750f, 1000f }
         select (Corrected(m, new Vector2(x, y)) - new Vector2(x, y)).Length()).Max();

    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(25)]
    public void APerfectCalibration_ChangesNothing(int points)
    {
        var data = SimulatedCalibration.Build(Display, Digi, Input, Output, points, 0f, new Random(1), out var error);

        Assert.NotNull(data);
        Assert.Equal("", error);
        Assert.True(MaxShift(data!.Transform) < 0.5f, $"moved a position by {MaxShift(data.Transform)} units");
        Assert.Equal(points, data.Report!.Points.Count);
        foreach (var p in data.Report.Points)
        {
            Assert.InRange(p.MeasuredX - p.TargetX, -0.5f, 0.5f);
            Assert.InRange(p.MeasuredY - p.TargetY, -0.5f, 0.5f);
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(25)]
    public void ASlightlyWrongCalibration_ChangesALittle(int points)
    {
        var data = SimulatedCalibration.Build(Display, Digi, Input, Output, points, 12f, new Random(1), out _);

        Assert.NotNull(data);
        Assert.Equal(points, data!.Report!.Points.Count);
        Assert.Contains(data.Report.Points, p => Math.Abs(p.MeasuredX - p.TargetX) > 0.5f || Math.Abs(p.MeasuredY - p.TargetY) > 0.5f);
        Assert.All(data.Report.Points, p =>
        {
            Assert.InRange(p.MeasuredX - p.TargetX, -12.5f, 12.5f);
            Assert.InRange(p.MeasuredY - p.TargetY, -12.5f, 12.5f);
        });
        Assert.True(MaxShift(data.Transform) > 0.5f, "a slightly wrong calibration should change something");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(25)]
    public void ItsTargets_AreWhereTheCalibrationScreenPutsThem(int points)
    {
        var data = SimulatedCalibration.Build(Display, Digi, Input, Output, points, 0f, new Random(1), out _)!;
        var expected = CalibrationTargets.ForPoints(points)!;

        Assert.Equal(expected.Count, data.Report!.Points.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].X * Display.Width, data.Report.Points[i].TargetX, 0.01);
            Assert.Equal(expected[i].Y * Display.Height, data.Report.Points[i].TargetY, 0.01);
        }
    }

    [Fact]
    public void TheCalibrationScreen_OffersTheSameGrids()
    {
        Assert.Equal(4, CalibrationTargets.ForPoints(4)!.Count);
        Assert.Equal(9, CalibrationTargets.ForPoints(9)!.Count);
        Assert.Equal(25, CalibrationTargets.ForPoints(25)!.Count);
        // The 9-point grid's middle target is the middle of the display; the corners are inset 8%.
        Assert.Equal((0.5, 0.5), CalibrationTargets.ForPoints(9)![4]);
        Assert.Equal((0.08, 0.08), CalibrationTargets.ForPoints(25)![0]);
    }

    /// <summary>Back and forth along the rows: every target once, and each one a single step from the last, so no
    /// tap sends the pen back across the screen.</summary>
    [Theory]
    [InlineData(3, 3)]
    [InlineData(5, 5)]
    [InlineData(4, 2)]
    public void TheGrid_IsVisitedBackAndForth(int cols, int rows)
    {
        var order = CalibrationTargets.GridVisitOrder(cols, rows);
        Assert.Equal(Enumerable.Range(0, cols * rows), order.Order());
        for (int k = 1; k < order.Count; k++)
        {
            int dc = Math.Abs(order[k] % cols - order[k - 1] % cols), dr = Math.Abs(order[k] / cols - order[k - 1] / cols);
            Assert.Equal(1, dc + dr);
        }
        Assert.Equal([0, 1, 2, 5, 4, 3, 6, 7, 8], CalibrationTargets.GridVisitOrder(3, 3));
    }

    [Fact]
    public void AnyOtherPointCount_IsRefused()
    {
        Assert.Null(SimulatedCalibration.Build(Display, Digi, Input, Output, 16, 0f, new Random(1), out var error));
        Assert.Contains("4, 9 or 25", error);
    }
}
