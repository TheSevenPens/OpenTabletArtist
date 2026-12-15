using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The stance of the pen in the rotation tab's 3D picture: which way it leans and which way it is turned.</summary>
public class PenPoseTests
{
    private static void Near(Vec3 expected, Vec3 actual, double tolerance = 1e-9)
    {
        Assert.Equal(expected.X, actual.X, tolerance);
        Assert.Equal(expected.Y, actual.Y, tolerance);
        Assert.Equal(expected.Z, actual.Z, tolerance);
    }

    [Fact]
    public void AnUprightPen_StandsStraightUp_AndTurnsClockwiseFromTheRight()
    {
        var pose = new PenPose(123, 90);

        Near(new(0, 0, 1), pose.Axis);
        Near(new(1, 0, 0), pose.Side(0));
        Near(new(0, 1, 0), pose.Side(90));     // toward you, so clockwise seen from above
        Near(new(-1, 0, 0), pose.Side(180));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(140, 55)]
    [InlineData(300, 75)]
    public void TheLean_AgreesWithTheTiltTabsViewFromAbove(double azimuth, double altitude)
    {
        var axis = new PenPose(azimuth, altitude).Axis;
        var (x, y) = TiltGeometry.Footprint(azimuth, altitude);

        Near(new(x, y, Math.Sin(altitude * Math.PI / 180)), axis);
    }

    [Theory]
    [InlineData(40, 60)]
    [InlineData(200, 25)]
    public void TheSides_AreSquareToTheBarrel_AndToEachOther(double azimuth, double altitude)
    {
        var pose = new PenPose(azimuth, altitude);

        Assert.Equal(0, pose.Side(70).Dot(pose.Axis), 1e-9);
        Assert.Equal(0, pose.Side(70).Dot(pose.Side(160)), 1e-9);
        Assert.Equal(1, pose.Side(70).Dot(pose.Side(70)), 1e-9);
    }

    /// <summary>Near upright the azimuth swings wildly while the pen barely moves. The picture must not spin with it.</summary>
    [Fact]
    public void PassingThroughUpright_DoesNotTurnThePen()
    {
        Near(new PenPose(10, 89.9).Side(45), new PenPose(190, 89.9).Side(45), 0.01);
    }
}
