using System.Globalization;
using OpenTabletArtist.Converters;
using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The names Scribble's brush picker shows.</summary>
public class PenBrushModeNameTests
{
    [Theory]
    [InlineData(PenBrushMode.PressureToSize, "Pressure Brush")]
    [InlineData(PenBrushMode.AzimuthToRotation, "Tilt Azimuth Brush")]
    [InlineData(PenBrushMode.AltitudeToSize, "Full Tilt Brush")]
    [InlineData(PenBrushMode.TwistToRotation, "Barrel Rotation Brush")]
    [InlineData(PenBrushMode.Reports, "Reports Brush")]
    [InlineData(PenBrushMode.PointerOnly, "Crosshairs (No drawing)")]
    public void EachBrush_HasItsName(PenBrushMode mode, string name) =>
        Assert.Equal(name, PenBrushModeNameConverter.Instance.Convert(mode, typeof(string), null, CultureInfo.InvariantCulture));
}
