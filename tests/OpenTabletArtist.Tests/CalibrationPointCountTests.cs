using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The Calibration tab names the density that was captured. Every capture is solved as the same
/// affine (#486), so the model cannot say whether it took 4, 9 or 25 taps; a 25-point calibration was
/// being called a 4-point one, and its button offered to repeat a 4-point calibration.</summary>
public class CalibrationPointCountTests
{
    private static readonly TabletDigitizerSpec Digi = new(100, 100, 1000, 1000);
    private static readonly MappingArea Input = new(50, 50, 100, 100);
    private static readonly MappingArea Output = new(960, 540, 1920, 1080);
    private static readonly DisplayInfo Display = new(1, "Test", 1920, 1080, 0, 0, IsPrimary: true);

    private static CalibrationProfile.CalibrationData Captured(int points) =>
        SimulatedCalibration.Build(Display, Digi, Input, Output, points, 0f, new Random(1), out _)!;

    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(25)]
    public void TheCount_IsHowManyPointsWereCaptured(int points)
    {
        var data = Captured(points);

        Assert.Equal(CalibrationProfile.CalibrationModel.Affine, data.Model); // the same model at every density
        Assert.Equal(points, CalibrationProfile.PointCount(data));
    }

    [Fact]
    public void ACalibrationWithNoReport_IsAFourPointOne() =>
        Assert.Equal(4, CalibrationProfile.PointCount(Captured(25) with { Report = null }));

    [Theory]
    [InlineData(9)]
    [InlineData(25)]
    public void TheTab_SaysAndRepeatsTheDensityThatWasCaptured(int points)
    {
        var profile = new Profile { OutputMode = TestOtd.Output(), Tablet = "Tab" };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        CalibrationProfile.Write(settings, "Tab", Captured(points));

        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live), displays: () => []);

        Assert.Equal(points, vm.StoredCalibrationPoints);
        Assert.Equal($"Calibrated · {points} points", vm.CalibrationStateHeadline);
        Assert.Equal($"REPEAT {points}-POINT CALIBRATION", vm.CalibrationPrimaryText);
        Assert.Equal(points, vm.CalibrationPrimaryChoice.Points);
        Assert.Equal($"Calibrated — {points} point", vm.CalibrationStatusText);
    }
}
