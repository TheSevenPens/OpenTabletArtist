using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Controls;

/// <summary>
/// What a calibration actually corrected, drawn per point: a hollow ring where the target was, a filled
/// dot where the uncorrected pen landed, and a line between them.
/// <para>
/// This exists because the error is a <em>field</em>, not a figure. A tablet's drift usually grows toward
/// one corner, so a single average — even the RMS the fit already reports — hides the thing you would want
/// to know: <em>where</em> it is worst. It also answers, without an essay, why anyone would pick 25 points
/// over 4: you can see the variation that four samples would smooth away.
/// </para>
/// <para>
/// The same visual language as <see cref="CalibrationDots"/> (a screen rectangle with target dots), so the
/// picker and the result read as the same diagram in two states.
/// </para>
/// <para>
/// Given <see cref="ScreenSize"/>, the rectangle is that screen, in its own shape, and everything in it is drawn at one
/// scale across and down, so the targets sit where they were on the screen and a miss of so many pixels is as long
/// one way as the other. Calibration is for pen displays, so that screen is the surface the pen touched. Without it
/// (a report saved before the size was recorded) the targets are spread to fill the control, as they always were.
/// </para>
/// </summary>
public sealed class CalibrationErrorMap : Control
{
    private static readonly IBrush ScreenFill = new SolidColorBrush(Color.FromArgb(0x14, 0x80, 0x80, 0x80));
    private static readonly IPen ScreenBorder = new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0x80, 0x80, 0x80)), 1);
    private static readonly IBrush FallbackDot = new SolidColorBrush(Color.FromRgb(0xE0, 0x21, 0x8A));

    public static readonly StyledProperty<IReadOnlyList<CalibrationReportPoint>?> PointsProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, IReadOnlyList<CalibrationReportPoint>?>(nameof(Points));

    /// <summary>How far the offsets are drawn relative to life size. Real parallax is a few pixels on a
    /// diagram a few hundred wide, so at 1× every pair would sit on top of itself. The view labels the
    /// factor next to the map — an unlabelled exaggeration reads as a much worse tablet than you have.</summary>
    public static readonly StyledProperty<double> ExaggerationProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, double>(nameof(Exaggeration), 8.0);

    /// <summary>Colour of the measured dot and the connecting line (the theme accent).</summary>
    public static readonly StyledProperty<IBrush?> DotBrushProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, IBrush?>(nameof(DotBrush));

    /// <summary>Draw each tap's pen tilt as an arrow from its target: pointing the way the pen leaned, as long as
    /// the pen was far from upright (none when upright, the full arrow when lying flat).</summary>
    public static readonly StyledProperty<bool> ShowTiltProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, bool>(nameof(ShowTilt));

    /// <summary>Colour of the tilt arrows: not the accent, so they are not read as where the pen landed.</summary>
    public static readonly StyledProperty<IBrush?> TiltBrushProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, IBrush?>(nameof(TiltBrush));

    /// <summary>Colour of the hollow target ring — neutral ink, so the accent means "where it went".</summary>
    /// <summary>The size in pixels of the screen the calibration ran on, which the points' positions are in. Empty
    /// when unknown.</summary>
    public static readonly StyledProperty<Size> ScreenSizeProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, Size>(nameof(ScreenSize));

    public static readonly StyledProperty<IBrush?> TargetBrushProperty =
        AvaloniaProperty.Register<CalibrationErrorMap, IBrush?>(nameof(TargetBrush));

    public IReadOnlyList<CalibrationReportPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }
    public double Exaggeration { get => GetValue(ExaggerationProperty); set => SetValue(ExaggerationProperty, value); }
    public IBrush? DotBrush { get => GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }
    public IBrush? TargetBrush { get => GetValue(TargetBrushProperty); set => SetValue(TargetBrushProperty, value); }
    public bool ShowTilt { get => GetValue(ShowTiltProperty); set => SetValue(ShowTiltProperty, value); }
    public Size ScreenSize { get => GetValue(ScreenSizeProperty); set => SetValue(ScreenSizeProperty, value); }
    public IBrush? TiltBrush { get => GetValue(TiltBrushProperty); set => SetValue(TiltBrushProperty, value); }

    static CalibrationErrorMap()
    {
        AffectsRender<CalibrationErrorMap>(PointsProperty, ExaggerationProperty, DotBrushProperty, TargetBrushProperty,
            ShowTiltProperty, TiltBrushProperty, ScreenSizeProperty);
        AffectsMeasure<CalibrationErrorMap>(ScreenSizeProperty);
    }

    /// <summary>One tap as drawn: its target ring, its measured dot, and (when tilt is shown and the tap recorded
    /// it) where its tilt arrow ends.</summary>
    public readonly record struct DrawnPoint(Point Target, Point Measured, Point? TiltEnd);

    private const double Pad = 22;

    private static bool Known(Size screen) => screen.Width > 0 && screen.Height > 0;

    /// <summary>The rectangle the screen is drawn as in a control of <paramref name="size"/>: the screen's own shape,
    /// as large as fits, centred. The whole control when the screen's size is unknown.</summary>
    public static Rect ScreenRect(Size size, Size screen)
    {
        if (!Known(screen)) return new Rect(size);
        double s = Math.Min(size.Width / screen.Width, size.Height / screen.Height);
        double w = screen.Width * s, h = screen.Height * s;
        return new Rect((size.Width - w) / 2, (size.Height - h) / 2, w, h);
    }

    /// <summary>Where each tap is drawn in a map of <paramref name="size"/>, for a calibration on a screen of
    /// <paramref name="screen"/> pixels (empty when unknown). Public so the drawing can be tested without
    /// pixels.</summary>
    public static IReadOnlyList<DrawnPoint> Layout(
        IReadOnlyList<CalibrationReportPoint>? points, Size size, double exaggeration, bool showTilt, Size screen = default)
    {
        // Only points that recorded a pixel-equivalent can be drawn; legacy captures stored NaN there.
        var pts = points?.Where(p => !float.IsNaN(p.MeasuredX) && !float.IsNaN(p.MeasuredY)).ToList();
        if (pts is not { Count: > 0 } || size.Width <= 2 || size.Height <= 2) return [];

        return Known(screen)
            ? Place(pts, ScreenRect(size, screen), screen, exaggeration, showTilt)
            : Spread(pts, size, exaggeration, showTilt);
    }

    // The screen known: each target where it was on that screen, and one scale both ways for the offsets too.
    private static IReadOnlyList<DrawnPoint> Place(
        List<CalibrationReportPoint> pts, Rect rect, Size screen, double exaggeration, bool showTilt)
    {
        double s = rect.Width / screen.Width;
        var targets = pts.Select(p => new Point(rect.X + p.TargetX * s, rect.Y + p.TargetY * s)).ToList();
        return Finish(pts, targets, s, s, Math.Min(rect.Width, rect.Height) / 2, exaggeration, showTilt);
    }

    // The screen unknown, for reports saved before its size was recorded.
    private static IReadOnlyList<DrawnPoint> Spread(
        List<CalibrationReportPoint> pts, Size size, double exaggeration, bool showTilt)
    {
        // Normalise against the targets' own bounding box rather than the display rectangle: the targets
        // are inset from the screen edges anyway, so this fills the diagram without needing to know which
        // display the capture came from. A single row or column would divide by zero — centre it instead.
        double minX = pts.Min(p => p.TargetX), maxX = pts.Max(p => p.TargetX);
        double minY = pts.Min(p => p.TargetY), maxY = pts.Max(p => p.TargetY);
        double spanX = maxX - minX, spanY = maxY - minY;

        double innerW = size.Width - 2 * Pad, innerH = size.Height - 2 * Pad;
        double scaleX = spanX > 0.001 ? innerW / spanX : 0;
        double scaleY = spanY > 0.001 ? innerH / spanY : 0;

        var targets = pts.Select(p => new Point(
            Pad + (scaleX > 0 ? (p.TargetX - minX) * scaleX : innerW / 2),
            Pad + (scaleY > 0 ? (p.TargetY - minY) * scaleY : innerH / 2))).ToList();
        return Finish(pts, targets, scaleX > 0 ? scaleX : 1, scaleY > 0 ? scaleY : 1, Math.Min(innerW, innerH) / 2,
            exaggeration, showTilt);
    }

    private static IReadOnlyList<DrawnPoint> Finish(List<CalibrationReportPoint> pts, List<Point> targets,
        double scaleX, double scaleY, double spacing, double exaggeration, bool showTilt)
    {
        // A pen lying flat gets an arrow most of the way to the nearest other target, so the arrows of a dense
        // grid don't run into each other, and a lone point still gets a readable one.
        for (int i = 0; i < targets.Count; i++)
            for (int j = i + 1; j < targets.Count; j++)
            {
                var d = targets[i] - targets[j];
                var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
                if (len > 1) spacing = Math.Min(spacing, len);
            }
        double fullTilt = spacing * 0.8;

        var drawn = new List<DrawnPoint>(pts.Count);
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var t = targets[i];
            // The offset is drawn in the diagram's own scale, then exaggerated — so a 3px error on a
            // 3840px-wide display is still visible on a 320px-wide map.
            var m = new Point(
                t.X + (p.MeasuredX - p.TargetX) * scaleX * exaggeration,
                t.Y + (p.MeasuredY - p.TargetY) * scaleY * exaggeration);

            Point? tiltEnd = null;
            if (showTilt && p.HasTilt)
            {
                var (fx, fy) = TiltGeometry.Footprint(p.AzimuthDeg, p.AltitudeDeg);
                tiltEnd = new Point(t.X + fx * fullTilt, t.Y + fy * fullTilt);
            }
            drawn.Add(new DrawnPoint(t, m, tiltEnd));
        }
        return drawn;
    }

    // As wide as it is given; as tall as the screen's shape makes that width, up to the height it is given (a
    // portrait screen is then narrower than the control, centred).
    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        double h = Known(ScreenSize) ? w * ScreenSize.Height / ScreenSize.Width : 190;
        return new(w, double.IsInfinity(availableSize.Height) ? h : Math.Min(h, availableSize.Height));
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        if (b.Width <= 2 || b.Height <= 2) return;

        var screen = ScreenRect(b.Size, ScreenSize).Deflate(0.5);
        ctx.DrawRectangle(ScreenFill, ScreenBorder, new RoundedRect(screen, 4));

        var drawn = Layout(Points, b.Size, Exaggeration, ShowTilt, ScreenSize);
        if (drawn.Count == 0) return;

        var dotBrush = DotBrush ?? FallbackDot;
        var ringPen = new Pen(TargetBrush ?? Brushes.Gray, 1.2);
        var linePen = new Pen(dotBrush, 1.4);
        var tiltPen = new Pen(TiltBrush ?? Brushes.SteelBlue, 1.6, lineCap: PenLineCap.Round);
        double ringR = drawn.Count > 16 ? 3 : 4;
        double dotR = drawn.Count > 16 ? 2.2 : 3;

        // Tilt first, so the rings and dots sit on top of the arrows' tails.
        foreach (var d in drawn)
            if (d.TiltEnd is { } end) DrawArrow(ctx, tiltPen, d.Target, end);

        foreach (var d in drawn)
        {
            ctx.DrawLine(linePen, d.Target, d.Measured);
            ctx.DrawEllipse(null, ringPen, d.Target, ringR, ringR);
            ctx.DrawEllipse(dotBrush, null, d.Measured, dotR, dotR);
        }
    }

    // A line with a small open head at its end. An upright pen has no length to point with, so nothing is drawn.
    private static void DrawArrow(DrawingContext ctx, IPen pen, Point from, Point to)
    {
        var v = to - from;
        double len = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        if (len < 1.5) return;
        ctx.DrawLine(pen, from, to);
        double head = Math.Min(6, len * 0.4);
        double ux = v.X / len, uy = v.Y / len;
        const double spread = 0.5; // about 27 degrees either side
        var left = new Point(to.X - head * (ux * Math.Cos(spread) - uy * Math.Sin(spread)),
                             to.Y - head * (uy * Math.Cos(spread) + ux * Math.Sin(spread)));
        var right = new Point(to.X - head * (ux * Math.Cos(spread) + uy * Math.Sin(spread)),
                              to.Y - head * (uy * Math.Cos(spread) - ux * Math.Sin(spread)));
        ctx.DrawLine(pen, to, left);
        ctx.DrawLine(pen, to, right);
    }
}
