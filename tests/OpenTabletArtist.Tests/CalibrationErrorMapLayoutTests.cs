using System;
using Avalonia;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The calibration drawing: offsets magnified unless shown at actual size, and pen tilt drawn as an arrow
/// that points the way the pen leaned and grows the further it leaned.</summary>
public class CalibrationErrorMapLayoutTests
{
    private static readonly Size MapSize = new(560, 320);

    // Four corner taps, each landing 3 px right of its target, the pen leaning as given.
    private static CalibrationReportPoint[] Taps(float tiltX, float tiltY) =>
    [
        new(100, 100, 0, 0, 103, 100, 400, tiltX, tiltY),
        new(1800, 100, 0, 0, 1803, 100, 400, tiltX, tiltY),
        new(1800, 1000, 0, 0, 1803, 1000, 400, tiltX, tiltY),
        new(100, 1000, 0, 0, 103, 1000, 400, tiltX, tiltY),
    ];

    private static double Length(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Knowing the screen, the map is that screen in its own shape, centred, and each target sits where it
    /// was on it.</summary>
    [Fact]
    public void TheMap_IsTheScreen_InItsOwnShape()
    {
        var wide = CalibrationErrorMap.ScreenRect(new Size(560, 420), new Size(1600, 900));
        Assert.Equal(new Rect(0, 52.5, 560, 315), wide);

        var tall = CalibrationErrorMap.ScreenRect(new Size(560, 420), new Size(1080, 1920));
        Assert.Equal(420, tall.Height, 3);
        Assert.Equal(560 / 2.0, tall.Center.X, 3);
        Assert.Equal(420 * 1080 / 1920.0, tall.Width, 3);

        // The middle of the screen is the middle of the drawn screen; a corner tap is in that corner.
        var pts = new CalibrationReportPoint[] { new(800, 450, 0, 0, 800, 450, 1), new(0, 0, 0, 0, 0, 0, 1) };
        var d = CalibrationErrorMap.Layout(pts, new Size(560, 420), 1, false, new Size(1600, 900));
        Assert.Equal(wide.Center, d[0].Target);
        Assert.Equal(wide.TopLeft, d[1].Target);
    }

    /// <summary>One scale both ways: a 10 px miss across draws as long as a 10 px miss down, even on a screen whose
    /// shape the control doesn't share.</summary>
    [Fact]
    public void AMiss_IsAsLongAcrossAsDown()
    {
        var pts = new CalibrationReportPoint[]
        {
            new(400, 400, 0, 0, 410, 400, 1),
            new(1200, 600, 0, 0, 1200, 610, 1),
        };
        var d = CalibrationErrorMap.Layout(pts, new Size(560, 320), 8, false, new Size(1600, 900));
        Assert.Equal(Length(d[0].Target, d[0].Measured), Length(d[1].Target, d[1].Measured), 6);
    }

    [Fact]
    public void ActualSize_DrawsTheOffsetEightTimesShorter()
    {
        var magnified = CalibrationErrorMap.Layout(Taps(0, 0), MapSize, 8, showTilt: false);
        var actual = CalibrationErrorMap.Layout(Taps(0, 0), MapSize, 1, showTilt: false);

        var big = Length(magnified[0].Target, magnified[0].Measured);
        var real = Length(actual[0].Target, actual[0].Measured);
        Assert.True(real > 0, "even at actual size the offset is drawn");
        Assert.Equal(8, big / real, 3);
        Assert.Equal(magnified[0].Target, actual[0].Target); // only the offsets change, not where the targets are
    }

    [Fact]
    public void TiltIsOnlyDrawnWhenAskedFor()
    {
        Assert.All(CalibrationErrorMap.Layout(Taps(30, 0), MapSize, 8, showTilt: false), d => Assert.Null(d.TiltEnd));
        Assert.All(CalibrationErrorMap.Layout(Taps(30, 0), MapSize, 8, showTilt: true), d => Assert.NotNull(d.TiltEnd));
    }

    [Fact]
    public void ATabletWithoutTilt_GetsNoArrows()
    {
        Assert.All(CalibrationErrorMap.Layout(Taps(0, 0), MapSize, 8, showTilt: true), d => Assert.Null(d.TiltEnd));
        Assert.All(CalibrationErrorMap.Layout(Taps(float.NaN, float.NaN), MapSize, 8, showTilt: true), d => Assert.Null(d.TiltEnd));
    }

    [Theory]
    [InlineData(30, 0, 1, 0)]    // leaning right
    [InlineData(-30, 0, -1, 0)]  // leaning left
    [InlineData(0, 30, 0, 1)]    // leaning down
    [InlineData(0, -30, 0, -1)]  // leaning up
    public void TheArrow_PointsTheWayThePenLeaned(float tiltX, float tiltY, int dirX, int dirY)
    {
        var d = CalibrationErrorMap.Layout(Taps(tiltX, tiltY), MapSize, 8, showTilt: true)[0];
        var v = d.TiltEnd!.Value - d.Target;

        Assert.Equal(dirX, Math.Sign(Math.Round(v.X, 6)));
        Assert.Equal(dirY, Math.Sign(Math.Round(v.Y, 6)));
    }

    [Fact]
    public void TheArrow_GrowsTheFurtherThePenLeaned()
    {
        double ArrowAt(float tilt)
        {
            var d = CalibrationErrorMap.Layout(Taps(tilt, 0), MapSize, 8, showTilt: true)[0];
            return Length(d.Target, d.TiltEnd!.Value);
        }

        Assert.True(ArrowAt(20) < ArrowAt(40));
        Assert.True(ArrowAt(40) < ArrowAt(60));
        // A flat pen's arrow stays short of the next target, so a grid's arrows don't run into each other.
        var layout = CalibrationErrorMap.Layout(Taps(89, 0), MapSize, 8, showTilt: true);
        Assert.True(Length(layout[0].Target, layout[0].TiltEnd!.Value) < Length(layout[0].Target, layout[1].Target));
    }

    /// <summary>Magnified by default; unticked, the real size.</summary>
    [Fact]
    public void TheOffsets_AreMagnifiedUntilAskedNotToBe()
    {
        var settings = new OpenTabletDriver.Desktop.Settings
        {
            Profiles = new OpenTabletDriver.Desktop.Profiles.ProfileCollection
            {
                new OpenTabletDriver.Desktop.Profiles.Profile { OutputMode = TestOtd.Output(), Tablet = "Tab" },
            },
        };
        var vm = new TabletDetailViewModel(settings.Profiles[0], settings, displays: () => []);

        Assert.True(vm.CalibrationResults.MagnifyCalibrationOffsets);
        Assert.Equal(8, vm.CalibrationResults.CalibrationOffsetScale);

        vm.CalibrationResults.MagnifyCalibrationOffsets = false;
        Assert.Equal(1, vm.CalibrationResults.CalibrationOffsetScale);
    }
}
