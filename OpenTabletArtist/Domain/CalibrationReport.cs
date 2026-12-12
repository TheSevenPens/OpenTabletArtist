using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenTabletArtist.Domain;

/// <summary>One recorded calibration point for the report (#460). Screen coordinates are <em>relative to
/// the calibrated display</em> (0..Width, 0..Height), not virtual-desktop pixels, so they read naturally
/// against that one display (#461). Fields: the on-screen target it was captured for, the raw tablet
/// coordinate the pen actually reported, the <em>pixel-equivalent</em> of that raw coordinate (where the
/// uncorrected tap landed on the display, via the capture-time mapping — so it's directly comparable to
/// the target), and how many pen samples were averaged for the tap. <see cref="MeasuredX"/>/<see cref="MeasuredY"/>
/// are <see cref="float.NaN"/> for legacy reports captured before the pixel-equivalent was recorded.</summary>
public readonly record struct CalibrationReportPoint(
    float TargetX, float TargetY, float RawX, float RawY, float MeasuredX, float MeasuredY, int Samples,
    float TiltX = float.NaN, float TiltY = float.NaN)
{
    /// <summary>The tap's on-screen error in pixels (target → where the uncorrected pen landed) — the
    /// parallax this calibration corrects. NaN when the pixel-equivalent wasn't recorded.</summary>
    public float ErrorPx =>
        float.IsNaN(MeasuredX) || float.IsNaN(MeasuredY)
            ? float.NaN
            : MathF.Sqrt((MeasuredX - TargetX) * (MeasuredX - TargetX) + (MeasuredY - TargetY) * (MeasuredY - TargetY));

    /// <summary>True when the tap carries pen-tilt data. Some tablets don't report tilt (it reads as 0/0),
    /// and legacy reports captured before tilt recording have <see cref="float.NaN"/> (#481).</summary>
    public bool HasTilt =>
        !float.IsNaN(TiltX) && !float.IsNaN(TiltY) && (TiltX != 0f || TiltY != 0f);

    /// <summary>Pen <em>altitude</em> — angle above the tablet surface in degrees (90 = perfectly upright).
    /// NaN when no tilt was reported.</summary>
    public float AltitudeDeg => HasTilt ? TiltMath.Altitude(TiltX, TiltY) : float.NaN;

    /// <summary>Pen <em>azimuth</em> — the direction the pen leans, degrees 0..360. NaN when no tilt.</summary>
    public float AzimuthDeg => HasTilt ? TiltMath.Azimuth(TiltX, TiltY) : float.NaN;
}

/// <summary>Converts per-axis pen tilt (degrees from vertical, along X and Y — what tablets report as
/// TiltX/TiltY) into spherical <em>altitude</em>/<em>azimuth</em> (#481). Altitude is the angle above the
/// tablet surface (90 = upright); azimuth is the lean direction (0..360, 0 = toward +X, increasing toward
/// +Y). Uses the tangent-vector convention shared by the W3C Pointer Events tilt↔spherical mapping.</summary>
public static class TiltMath
{
    private const double Deg2Rad = Math.PI / 180.0;
    private const double Rad2Deg = 180.0 / Math.PI;

    public static float Altitude(float tiltXDeg, float tiltYDeg)
    {
        double tx = Math.Tan(tiltXDeg * Deg2Rad);
        double ty = Math.Tan(tiltYDeg * Deg2Rad);
        return (float)(Math.Atan2(1.0, Math.Sqrt(tx * tx + ty * ty)) * Rad2Deg);
    }

    public static float Azimuth(float tiltXDeg, float tiltYDeg)
    {
        double tx = Math.Tan(tiltXDeg * Deg2Rad);
        double ty = Math.Tan(tiltYDeg * Deg2Rad);
        double az = Math.Atan2(ty, tx) * Rad2Deg;
        return (float)(az < 0 ? az + 360.0 : az);
    }
}

/// <summary>Fit quality for a completed calibration, derived from the per-tap on-screen error (#461):
/// how far the uncorrected pen was from each target. RMS/max summarize the parallax corrected; a single
/// tap standing far apart from the rest (<see cref="OutlierIndex"/>) is the tell-tale of a misfired tap,
/// which is what makes a bad capture obvious. Post-correction residual is ~0 by construction for the
/// homography/grid models (they fit their captured points exactly), so this reports the pre-correction
/// error instead.</summary>
/// <param name="RmsErrorMm">The RMS error as a distance on the tablet's surface; NaN when the report has no physical
/// scale.</param>
/// <param name="MaxErrorMm">The largest, likewise.</param>
public readonly record struct CalibrationFit(int PointCount, float AvgErrorPx, float MaxErrorPx, float RmsErrorPx, int OutlierIndex,
    float RmsErrorMm = float.NaN, float MaxErrorMm = float.NaN)
{
    public bool HasMm => !float.IsNaN(RmsErrorMm) && !float.IsNaN(MaxErrorMm);

    public bool HasOutlier => OutlierIndex >= 0;
}

/// <summary>
/// The recorded points from a completed calibration, persisted alongside the calibration so the
/// Calibration tab can show a positional report after the fact (#460). Serialized to a compact string
/// for the filter store: <c>displayName|capturedAt|tx,ty,rx,ry,mx,my,tiltx,tilty,n;…</c> (invariant
/// numbers; the two label fields have the delimiters stripped, which display names / timestamps never
/// contain). Older points parse as 7 fields (<c>tx,ty,rx,ry,mx,my,n</c>, no tilt — #481) or 5
/// (<c>tx,ty,rx,ry,n</c>, also no pixel-equivalent).
/// A fourth field, <c>WxH</c>, is the size of the screen area the targets were spread over (see
/// <see cref="ScreenWidth"/>), and a fifth, <c>mmX,mmY</c>, how much of the tablet's surface one screen pixel
/// covers (see <see cref="MmPerPixelX"/>); reports stored before them have three or four fields.
/// </summary>
/// <param name="ScreenWidth">Width in pixels of the screen area the targets were placed on, the space the points'
/// target and measured positions are in: the whole pen display, as calibration is set up. 0 when not recorded.</param>
/// <param name="ScreenHeight">Its height; 0 when not recorded.</param>
/// <param name="MmPerPixelX">How many millimetres of the tablet's surface one screen pixel across covers, under the
/// mapping the calibration was captured with, so an offset can be given as a physical distance: a pixel count
/// alone means a different size at every display resolution. 0 when not recorded.</param>
/// <param name="MmPerPixelY">The same, down the screen.</param>
public sealed record CalibrationReport(string DisplayName, string CapturedAt, IReadOnlyList<CalibrationReportPoint> Points,
    int ScreenWidth = 0, int ScreenHeight = 0, float MmPerPixelX = 0, float MmPerPixelY = 0)
{
    /// <summary>Whether the report can give its offsets in millimetres.</summary>
    public bool HasPhysicalScale => MmPerPixelX > 0 && MmPerPixelY > 0;

    /// <summary>How far, in millimetres on the tablet's surface, a point's pen landed from its target. NaN when the
    /// report has no physical scale or the point no pixel-equivalent.</summary>
    public float ErrorMm(CalibrationReportPoint p) => HasPhysicalScale
        ? MathF.Sqrt(Sq((p.MeasuredX - p.TargetX) * MmPerPixelX) + Sq((p.MeasuredY - p.TargetY) * MmPerPixelY))
        : float.NaN;

    private static float Sq(float v) => v * v;

    /// <summary>The size of the screen the calibration ran on, so its results can be drawn in that screen's shape.
    /// Recorded since the field was added; for an older report, read from the "(W×H)" every report's display name
    /// has always ended with. Null when neither says.</summary>
    public (int Width, int Height)? ScreenSize
    {
        get
        {
            if (ScreenWidth > 0 && ScreenHeight > 0) return (ScreenWidth, ScreenHeight);
            var m = System.Text.RegularExpressions.Regex.Match(DisplayName, @"\((\d+)\s*[×x]\s*(\d+)\)\s*$");
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var w)
                             && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var h)
                             && w > 0 && h > 0
                ? (w, h) : null;
        }
    }

    public string Serialize()
    {
        string pts = string.Join(";", Points.Select(p => string.Join(",",
            new[] { p.TargetX, p.TargetY, p.RawX, p.RawY, p.MeasuredX, p.MeasuredY, p.TiltX, p.TiltY }
                .Select(f => f.ToString(CultureInfo.InvariantCulture))
                .Append(p.Samples.ToString(CultureInfo.InvariantCulture)))));
        var fields = new List<string> { Strip(DisplayName), Strip(CapturedAt), pts };
        if ((ScreenWidth > 0 && ScreenHeight > 0) || HasPhysicalScale)
            fields.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Max(ScreenWidth, 0)}x{Math.Max(ScreenHeight, 0)}"));
        if (HasPhysicalScale)
            fields.Add(string.Create(CultureInfo.InvariantCulture, $"{MmPerPixelX},{MmPerPixelY}"));
        return string.Join("|", fields);
    }

    public static CalibrationReport? TryParse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s.Split('|');
        if (parts.Length is not (3 or 4 or 5)) return null;
        int screenW = 0, screenH = 0;
        float mmX = 0, mmY = 0;
        if (parts.Length >= 4)
        {
            var size = parts[3].Split('x');
            if (size.Length != 2 || !I(size[0], out screenW) || !I(size[1], out screenH)) return null;
        }
        if (parts.Length == 5)
        {
            var scale = parts[4].Split(',');
            if (scale.Length != 2 || !F(scale[0], out mmX) || !F(scale[1], out mmY)) return null;
        }

        var points = new List<CalibrationReportPoint>();
        if (parts[2].Length > 0)
        {
            foreach (var seg in parts[2].Split(';'))
            {
                var f = seg.Split(',');
                // 9 = tx,ty,rx,ry,mx,my,tiltx,tilty,n (current, #481); 7 = …,mx,my,n (no tilt);
                // 5 = tx,ty,rx,ry,n (legacy, also no pixel-equivalent).
                if (f.Length == 9)
                {
                    if (!F(f[0], out var tx) || !F(f[1], out var ty) || !F(f[2], out var rx) || !F(f[3], out var ry) ||
                        !F(f[4], out var mx) || !F(f[5], out var my) || !F(f[6], out var ax) || !F(f[7], out var ay) ||
                        !I(f[8], out var n))
                        return null;
                    points.Add(new CalibrationReportPoint(tx, ty, rx, ry, mx, my, n, ax, ay));
                }
                else if (f.Length == 7)
                {
                    if (!F(f[0], out var tx) || !F(f[1], out var ty) || !F(f[2], out var rx) || !F(f[3], out var ry) ||
                        !F(f[4], out var mx) || !F(f[5], out var my) || !I(f[6], out var n))
                        return null;
                    points.Add(new CalibrationReportPoint(tx, ty, rx, ry, mx, my, n));
                }
                else if (f.Length == 5)
                {
                    if (!F(f[0], out var tx) || !F(f[1], out var ty) || !F(f[2], out var rx) || !F(f[3], out var ry) ||
                        !I(f[4], out var n))
                        return null;
                    points.Add(new CalibrationReportPoint(tx, ty, rx, ry, float.NaN, float.NaN, n));
                }
                else return null;
            }
        }
        return new CalibrationReport(parts[0], parts[1], points, screenW, screenH, mmX, mmY);
    }

    /// <summary>Average pen tilt across the taps that reported it (#481): altitude (° above the surface,
    /// 90 = upright) and azimuth (° lean direction), plus how many taps carried tilt. Averages in tilt
    /// space (a vector mean), which naturally handles the azimuth wrap-around. Null when no tap had tilt
    /// (a tablet that doesn't report it, or a legacy pre-tilt report).</summary>
    public (float AltitudeDeg, float AzimuthDeg, int Count)? ComputeTilt()
    {
        float sx = 0, sy = 0; int n = 0;
        foreach (var p in Points)
            if (p.HasTilt) { sx += p.TiltX; sy += p.TiltY; n++; }
        if (n == 0) return null;
        float ax = sx / n, ay = sy / n;
        return (TiltMath.Altitude(ax, ay), TiltMath.Azimuth(ax, ay), n);
    }

    /// <summary>Summarize the on-screen error across the taps, or null when no point recorded a
    /// pixel-equivalent (legacy reports).</summary>
    public CalibrationFit? ComputeFit()
    {
        var errs = new List<(int Index, float Err)>();
        for (int i = 0; i < Points.Count; i++)
        {
            var e = Points[i].ErrorPx;
            if (!float.IsNaN(e)) errs.Add((i, e));
        }
        if (errs.Count == 0) return null;

        float avg = errs.Average(e => e.Err);
        float max = errs.Max(e => e.Err);
        float rms = MathF.Sqrt(errs.Average(e => e.Err * e.Err));

        // Outlier = one tap standing clearly apart from the rest (> 10 px and more than twice the
        // next-largest error) — the signature of a misfired tap. Needs ≥3 points to be meaningful.
        int outlier = -1;
        if (errs.Count >= 3)
        {
            var ordered = errs.OrderByDescending(e => e.Err).ToList();
            if (ordered[0].Err > 10f && ordered[0].Err > 2f * MathF.Max(ordered[1].Err, 0.001f))
                outlier = ordered[0].Index;
        }
        float rmsMm = float.NaN, maxMm = float.NaN;
        if (HasPhysicalScale)
        {
            var mm = errs.Select(e => ErrorMm(Points[e.Index])).ToList();
            rmsMm = MathF.Sqrt(mm.Average(v => v * v));
            maxMm = mm.Max();
        }
        return new CalibrationFit(errs.Count, avg, max, rms, outlier, rmsMm, maxMm);
    }

    private static bool F(string s, out float v) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    private static bool I(string s, out int v) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

    private static string Strip(string s) => s.Replace('|', ' ').Replace(';', ' ').Replace(',', ' ');
}
