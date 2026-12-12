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

    [Fact]
    public void TheCaption_SaysWhetherTheOffsetsAreMagnified()
    {
        var settings = new OpenTabletDriver.Desktop.Settings
        {
            Profiles = new OpenTabletDriver.Desktop.Profiles.ProfileCollection
            {
                new OpenTabletDriver.Desktop.Profiles.Profile { OutputMode = TestOtd.Output(), Tablet = "Tab" },
            },
        };
        var vm = new TabletDetailViewModel(settings.Profiles[0], settings);

        Assert.Equal(8, vm.CalibrationOffsetScale);
        Assert.Contains("8 times larger", vm.CalibrationOffsetCaption);

        vm.ShowCalibrationActualSize = true;
        Assert.Equal(1, vm.CalibrationOffsetScale);
        Assert.Contains("real size", vm.CalibrationOffsetCaption);
    }
}
