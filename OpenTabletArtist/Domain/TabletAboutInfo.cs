using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OpenTabletArtist.Domain;

/// <summary>
/// User-facing tablet facts parsed from the daemon's <c>TabletReference</c> JSON (the same token
/// <see cref="Services.IDeviceData.Tablets"/> exposes), for the tablet basics tab. Every spec is optional —
/// a field is null/zero when the config doesn't declare it — so the tab can show only what's known.
/// Pure and unit-tested; see <see cref="From"/>.
/// </summary>
public sealed record TabletAboutInfo
{
    public string Name { get; init; } = "";
    public float WidthMm { get; init; }
    public float HeightMm { get; init; }
    /// <summary>Reported digitizer resolution in lines per millimetre (MaxX over the width), when computable.</summary>
    public int? LpMm { get; init; }
    /// <summary>The same resolution in lines per inch (LP/mm × 25.4), when computable.</summary>
    public int? Lpi { get; init; }
    public uint? MaxPressure { get; init; }
    public uint? PenButtons { get; init; }
    public uint? ExpressKeys { get; init; }
    public uint? MouseButtons { get; init; }
    public int WheelCount { get; init; }
    public int StripCount { get; init; }
    public bool HasTouch { get; init; }
    public int? VendorId { get; init; }
    public int? ProductId { get; init; }

    /// <summary>Millimetres per inch. OTD stores every length in mm; inches are display only.</summary>
    private const double MmPerInch = 25.4;

    /// <summary>
    /// A length in the unit chosen on Settings → Theme → Units: "268.5 mm", or "10.6 in".
    /// </summary>
    /// <remarks>
    /// This used to print both units every time, after a metric/imperial toggle on the mapping tab was
    /// removed for making the artist pick a unit in order to read a number. The choice is back as one
    /// app-wide preference rather than a switch beside each table, so the Basics and Mapping tabs always
    /// agree, and the shared formatter keeps them from drifting apart.
    /// </remarks>
    public static string FormatLength(double mm, MeasurementUnits units) =>
        units == MeasurementUnits.Imperial ? $"{mm / MmPerInch:0.0} in" : $"{mm:0.#} mm";

    /// <summary>A small distance, such as a calibration offset, in the chosen unit and fine enough to compare:
    /// "1.8 mm", or "0.072 in".</summary>
    public static string FormatSmallLength(double mm, MeasurementUnits units) =>
        units == MeasurementUnits.Imperial ? $"{mm / MmPerInch:0.000} in" : $"{mm:0.0} mm";

    /// <summary>A width × height pair in the chosen unit, the unit written once: "224 × 148 mm".</summary>
    public static string FormatSize(double widthMm, double heightMm, MeasurementUnits units) =>
        units == MeasurementUnits.Imperial
            ? $"{widthMm / MmPerInch:0.0} × {heightMm / MmPerInch:0.0} in"
            : $"{widthMm:0.#} × {heightMm:0.#} mm";


    /// <summary>
    /// Format the active-area aspect ratio normalized to 16 in the numerator (e.g. "16:10"; a square →
    /// "16:16"), with the raw W/H division in parentheses. A ratio that lands near — but not exactly on —
    /// a whole 16:N is prefixed "close to ", so an odd panel isn't misrepresented as a clean ratio.
    /// </summary>
    public static string FormatAspectRatio(double widthMm, double heightMm)
    {
        double ratio = widthMm / heightMm;
        double normalizedHeight = 16.0 * heightMm / widthMm; // height when the width is scaled to 16
        int rounded = (int)Math.Round(normalizedHeight);
        bool exact = Math.Abs(normalizedHeight - rounded) < 0.02;
        return $"{(exact ? "" : "close to ")}16:{rounded}  ({ratio:0.000})";
    }

    /// <summary>Find <paramref name="tabletName"/> in the daemon's tablets array and parse its facts, or
    /// null if the array is empty / the tablet isn't currently reported (specs only exist while detected).</summary>
    public static TabletAboutInfo? From(JToken? tablets, string tabletName)
    {
        if (tablets is not JArray arr) return null;
        foreach (var t in arr)
        {
            var props = t["Properties"] ?? t;
            if (string.Equals(props["Name"]?.ToString(), tabletName, StringComparison.OrdinalIgnoreCase))
                return Parse(t);
        }
        return null;
    }

    internal static TabletAboutInfo Parse(JToken t)
    {
        var props = t["Properties"] ?? t;
        var specs = props["Specifications"];
        var digi = specs?["Digitizer"];
        var pen = specs?["Pen"];

        float w = digi?["Width"]?.Value<float>() ?? 0;
        float h = digi?["Height"]?.Value<float>() ?? 0;
        float maxX = digi?["MaxX"]?.Value<float>() ?? 0;

        // The active DeviceIdentifier carries the live VID/PID; fall back to the config's digitizer id.
        var id = (t["Identifiers"] as JArray)?.FirstOrDefault()
                 ?? (props["DigitizerIdentifiers"] as JArray)?.FirstOrDefault();

        uint? pressure = pen?["MaxPressure"]?.Value<uint>();

        return new TabletAboutInfo
        {
            Name = props["Name"]?.ToString() ?? "",
            WidthMm = w,
            HeightMm = h,
            LpMm = w > 0 && maxX > 0 ? (int)Math.Round(maxX / w) : null,
            Lpi = w > 0 && maxX > 0 ? (int)Math.Round(maxX * 25.4 / w) : null,
            MaxPressure = pressure is > 0 ? pressure : null,
            PenButtons = pen?["ButtonCount"]?.Value<uint>(),
            ExpressKeys = specs?["AuxiliaryButtons"]?["ButtonCount"]?.Value<uint>(),
            MouseButtons = specs?["MouseButtons"]?["ButtonCount"]?.Value<uint>(),
            WheelCount = (specs?["Wheels"] as JArray)?.Count ?? 0,
            StripCount = (specs?["Strips"] as JArray)?.Count ?? 0,
            HasTouch = specs?["Touch"] is { Type: not JTokenType.Null },
            VendorId = id?["VendorID"]?.Value<int>(),
            ProductId = id?["ProductID"]?.Value<int>(),
        };
    }
}
