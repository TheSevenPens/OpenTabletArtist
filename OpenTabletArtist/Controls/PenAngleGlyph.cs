using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Controls;

/// <summary>Which of the pen's angles a <see cref="PenAngleGlyph"/> draws.</summary>
public enum PenAngleKind { Rotation, Azimuth, Altitude }

/// <summary>
/// A small flat picture of one of the pen's angles, beside its number under <see cref="PenPoseDiagram"/>. The 3D
/// picture shows how the angles go together, but a ring seen nearly edge on can't be read off; these always can.
/// Rotation is the barrel end on, azimuth the pen from above, altitude the pen from the side. Both dials have 0° on
/// the right and grow clockwise.
/// </summary>
public sealed class PenAngleGlyph : Control
{
    public static readonly StyledProperty<PenAngleKind> KindProperty =
        AvaloniaProperty.Register<PenAngleGlyph, PenAngleKind>(nameof(Kind));
    public static readonly StyledProperty<double?> AngleProperty =
        AvaloniaProperty.Register<PenAngleGlyph, double?>(nameof(Angle));
    public static readonly StyledProperty<double?> AltitudeProperty =
        AvaloniaProperty.Register<PenAngleGlyph, double?>(nameof(Altitude));
    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<PenAngleGlyph, IBrush?>(nameof(TrackBrush));
    public static readonly StyledProperty<IBrush?> PenBrushProperty =
        AvaloniaProperty.Register<PenAngleGlyph, IBrush?>(nameof(PenBrush));
    public static readonly StyledProperty<IBrush?> ArcBrushProperty =
        AvaloniaProperty.Register<PenAngleGlyph, IBrush?>(nameof(ArcBrush));

    public PenAngleKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>The angle to draw, degrees, or null for the empty dial.</summary>
    public double? Angle { get => GetValue(AngleProperty); set => SetValue(AngleProperty, value); }
    /// <summary>For azimuth only: how upright the pen is, which sets how far it reaches from the centre.</summary>
    public double? Altitude { get => GetValue(AltitudeProperty); set => SetValue(AltitudeProperty, value); }
    public IBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public IBrush? PenBrush { get => GetValue(PenBrushProperty); set => SetValue(PenBrushProperty, value); }
    /// <summary>The angle's own colour, the same as its arc in <see cref="PenPoseDiagram"/>.</summary>
    public IBrush? ArcBrush { get => GetValue(ArcBrushProperty); set => SetValue(ArcBrushProperty, value); }

    static PenAngleGlyph()
    {
        AffectsRender<PenAngleGlyph>(KindProperty, AngleProperty, AltitudeProperty, TrackBrushProperty,
            PenBrushProperty, ArcBrushProperty);
    }

    // Drawn on a 48 square, shown at this size.
    private const double Side = 76;

    protected override Size MeasureOverride(Size availableSize) => new(Side, Side);

    /// <summary>A point on a dial: <paramref name="radius"/> from the centre, 0° right, clockwise.</summary>
    internal static Point OnDial(Point center, double radius, double deg) =>
        new(center.X + radius * Math.Cos(deg * Math.PI / 180), center.Y + radius * Math.Sin(deg * Math.PI / 180));

    public override void Render(DrawingContext ctx)
    {
        using var _ = ctx.PushTransform(Matrix.CreateScale(Side / 48, Side / 48));
        var track = new Pen(TrackBrush ?? Brushes.Gray, 1.2);
        var ink = PenBrush ?? Brushes.Gray;
        var arc = ArcBrush ?? Brushes.HotPink;
        var pen = new Pen(ink, 4, lineCap: PenLineCap.Round);
        var sweep = new Pen(arc, 3, lineCap: PenLineCap.Round);   // one thickness for all three
        var c = new Point(24, 24);

        switch (Kind)
        {
            case PenAngleKind.Rotation:
                ctx.DrawEllipse(null, track, c, 18, 18);
                if (Angle is double turned)
                {
                    ctx.DrawGeometry(null, sweep, Arc(c, 18, 0, turned));
                    var end = OnDial(c, 18, turned);
                    ctx.DrawLine(new Pen(arc, 2.4), OnDial(c, 6, turned), end);
                    ctx.DrawEllipse(arc, null, end, 3.6, 3.6);
                }
                ctx.DrawEllipse(null, new Pen(ink, 1.8), c, 5, 5);
                break;

            case PenAngleKind.Azimuth:
                ctx.DrawEllipse(null, track, c, 20, 20);
                if (Angle is double azimuth)
                {
                    // An upright pen leans nowhere, so there is no arc to draw, as in the 3D picture.
                    bool leans = Altitude is not > PenPoseDiagram.UprightAltitude;
                    if (leans) ctx.DrawGeometry(null, sweep, Arc(c, 20, 0, azimuth));
                    var (x, y) = TiltGeometry.Footprint(azimuth, Altitude ?? 0);
                    ctx.DrawLine(pen, c, new Point(c.X + x * 18, c.Y + y * 18));
                    if (leans) ctx.DrawEllipse(arc, null, OnDial(c, 20, azimuth), 3.6, 3.6);
                }
                ctx.DrawEllipse(ink, null, c, 2, 2);
                break;

            case PenAngleKind.Altitude:
                ctx.DrawLine(track, new Point(2, 41), new Point(46, 41));
                if (Angle is double altitude)
                {
                    var tip = new Point(8, 38);
                    ctx.DrawGeometry(null, sweep, Arc(tip, 22, -altitude, 0));
                    ctx.DrawLine(pen, tip, OnDial(tip, 33, -altitude));
                }
                break;
        }
    }

    private static PolylineGeometry Arc(Point c, double radius, double from, double to)
    {
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / 6));
        return new PolylineGeometry(
            Enumerable.Range(0, steps + 1).Select(i => OnDial(c, radius, from + (to - from) * i / steps)).ToArray(), false);
    }
}
