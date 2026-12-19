using System.Globalization;
using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// Measurements print in the one unit chosen on the app page's units tab.
/// </summary>
///
/// <remarks>
/// The Basics and Mapping tabs share these formatters so the two cannot drift apart. They already had
/// once, when each wrote its own: one showed inches to two decimals, the other to one.
/// </remarks>
public class MeasurementFormatTests
{
    [Theory]
    [InlineData(25.4, "25.4 mm")]
    [InlineData(269, "269 mm")]
    [InlineData(0, "0 mm")]
    public void Metric_ALengthIsInMillimetres(double mm, string expected) =>
        Assert.Equal(expected, TabletAboutInfo.FormatLength(mm, MeasurementUnits.Metric));

    [Theory]
    [InlineData(25.4, "1.0 in")]
    [InlineData(269, "10.6 in")]
    [InlineData(0, "0.0 in")]
    public void Imperial_ALengthIsInInches(double mm, string expected) =>
        Assert.Equal(expected, TabletAboutInfo.FormatLength(mm, MeasurementUnits.Imperial));

    /// <summary>A small distance, such as a calibration offset, keeps enough digits to tell 1.8 mm from 2.1 mm in
    /// either unit.</summary>
    [Theory]
    [InlineData(1.84, MeasurementUnits.Metric, "1.8 mm")]
    [InlineData(0.5, MeasurementUnits.Metric, "0.5 mm")]
    [InlineData(1.84, MeasurementUnits.Imperial, "0.072 in")]
    [InlineData(25.4, MeasurementUnits.Imperial, "1.000 in")]
    public void ASmallLength_KeepsItsDigits(double mm, MeasurementUnits units, string expected) =>
        Assert.Equal(expected, TabletAboutInfo.FormatSmallLength(mm, units));

    /// <summary>A size writes the unit once for the pair: "269 × 168 mm", not "269 mm × 168 mm".</summary>
    [Fact]
    public void ASizeWritesItsUnitOnce()
    {
        Assert.Equal("269 × 168 mm", TabletAboutInfo.FormatSize(269, 168, MeasurementUnits.Metric));
        Assert.Equal("10.6 × 6.6 in", TabletAboutInfo.FormatSize(269, 168, MeasurementUnits.Imperial));
    }

    /// <summary>The basics tab's active-area rows follow the unit too.</summary>
    [Fact]
    public void TheAboutRows_FollowTheUnit()
    {
        var info = new TabletAboutInfo { Name = "T", WidthMm = 224, HeightMm = 148 };

        var metric = TabletAboutFacts.BuildActiveAreaFacts(info, MeasurementUnits.Metric);
        var imperial = TabletAboutFacts.BuildActiveAreaFacts(info, MeasurementUnits.Imperial);

        Assert.Equal("224 × 148 mm", metric[0].Value);
        Assert.Equal("268.5 mm", metric[1].Value);
        Assert.Equal("8.8 × 5.8 in", imperial[0].Value);
        Assert.Equal("10.6 in", imperial[1].Value);
    }

    /// <summary>The digitizer's resolution follows the units setting, one figure, not both.</summary>
    [Theory]
    [InlineData(MeasurementUnits.Metric, "200 LPmm")]
    [InlineData(MeasurementUnits.Imperial, "5080 LPI")]
    public void TheResolution_IsInTheChosenUnitsOnly(MeasurementUnits units, string expected)
    {
        // A plain number, never grouped with a comma, whatever the culture.
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("en-US");
        try
        {
            var info = new TabletAboutInfo { Name = "T", LpMm = 200, Lpi = 5080 };
            Assert.Equal(new TabletFact("Digitizer resolution", expected), TabletAboutFacts.BuildFeatures(info, units)[0]);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>Pressure levels are a plain number, never grouped with a comma, whatever the culture.</summary>
    [Theory]
    [InlineData(8191, "8191")]
    [InlineData(16383, "16383")]
    [InlineData(1023, "1023")]
    public void PressureLevels_AreAPlainNumber(int levels, string expected)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("en-US");
        try
        {
            var info = new TabletAboutInfo { Name = "T", MaxPressure = (uint)levels };
            Assert.Equal(expected, TabletAboutFacts.BuildFeatures(info, MeasurementUnits.Metric).Single(f => f.Label == "Pressure levels").Value);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}

[Collection("AppSettingsFile")]
public class UnitsSettingsTests
{
    [Fact]
    public void ItIsMetricUntilSet_AndRaisesChangedOnlyOnAChange()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        int changes = 0;
        void Count() => changes++;
        UnitsSettings.Changed += Count;
        try
        {
            Assert.Equal(MeasurementUnits.Metric, UnitsSettings.Current);

            UnitsSettings.Set(MeasurementUnits.Imperial);
            Assert.Equal(MeasurementUnits.Imperial, UnitsSettings.Current);
            UnitsSettings.Set(MeasurementUnits.Imperial);   // no change, no event
            Assert.Equal(1, changes);

            UnitsSettings.Set(MeasurementUnits.Metric);
            Assert.Equal(MeasurementUnits.Metric, UnitsSettings.Current);
            Assert.Equal(2, changes);
        }
        finally
        {
            UnitsSettings.Changed -= Count;
            UnitsSettings.Set(MeasurementUnits.Metric);
        }
    }
}
