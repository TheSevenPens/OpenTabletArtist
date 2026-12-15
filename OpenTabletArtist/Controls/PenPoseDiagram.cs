using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Helpers;

namespace OpenTabletArtist.Controls;

/// <summary>
/// The pen in 3D, standing on the tablet the way it is held: leaning by its azimuth and altitude, with its buttons
/// and a stripe up the barrel that turn with the barrel rotation, and a ring round the barrel that marks the angle.
/// On the tablet are a direction dial, 0° toward its right edge and growing clockwise toward the edge nearest you, and
/// the pen's shadow. The pose arithmetic is <see cref="PenPose"/>; this projects it and paints it.
/// <para>A pen that reports no tilt stands upright, and one that reports no rotation gets no ring and no stripe.
/// With neither, only the tablet is drawn, with <see cref="Prompt"/> above it.</para>
/// </summary>
public sealed class PenPoseDiagram : Control
{
    public static readonly StyledProperty<double?> AzimuthProperty =
        AvaloniaProperty.Register<PenPoseDiagram, double?>(nameof(Azimuth));
    public static readonly StyledProperty<double?> AltitudeProperty =
        AvaloniaProperty.Register<PenPoseDiagram, double?>(nameof(Altitude));
    public static readonly StyledProperty<double?> RotationProperty =
        AvaloniaProperty.Register<PenPoseDiagram, double?>(nameof(Rotation));
    public static readonly StyledProperty<string?> PromptProperty =
        AvaloniaProperty.Register<PenPoseDiagram, string?>(nameof(Prompt));
    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<PenPoseDiagram, IBrush?>(nameof(TrackBrush));
    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<PenPoseDiagram, IBrush?>(nameof(TextBrush));
    public static readonly StyledProperty<IBrush?> BarrelBrushProperty =
        AvaloniaProperty.Register<PenPoseDiagram, IBrush?>(nameof(BarrelBrush));
    public static readonly StyledProperty<IBrush?> RotationBrushProperty =
        AvaloniaProperty.Register<PenPoseDiagram, IBrush?>(nameof(RotationBrush));
    public static readonly StyledProperty<IBrush?> AzimuthBrushProperty =
        AvaloniaProperty.Register<PenPoseDiagram, IBrush?>(nameof(AzimuthBrush));
    public static readonly StyledProperty<IBrush?> AltitudeBrushProperty =
        AvaloniaProperty.Register<PenPoseDiagram, IBrush?>(nameof(AltitudeBrush));

    /// <summary>Which way the pen leans, degrees: 0 toward +X, increasing toward +Y.</summary>
    public double? Azimuth { get => GetValue(AzimuthProperty); set => SetValue(AzimuthProperty, value); }
    /// <summary>The pen's angle above the tablet, degrees: 90 upright.</summary>
    public double? Altitude { get => GetValue(AltitudeProperty); set => SetValue(AltitudeProperty, value); }
    /// <summary>How far the pen is turned about its own length, degrees, 0..360.</summary>
    public double? Rotation { get => GetValue(RotationProperty); set => SetValue(RotationProperty, value); }
    /// <summary>What to say while there is no pen to draw.</summary>
    public string? Prompt { get => GetValue(PromptProperty); set => SetValue(PromptProperty, value); }
    public IBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    /// <summary>The pen's tint. The grip, the barrel and the buttons are lighter and darker shades of it.</summary>
    public IBrush? BarrelBrush { get => GetValue(BarrelBrushProperty); set => SetValue(BarrelBrushProperty, value); }
    /// <summary>The colour of each angle's arc. The chart under the picture uses the same one.</summary>
    public IBrush? RotationBrush { get => GetValue(RotationBrushProperty); set => SetValue(RotationBrushProperty, value); }
    public IBrush? AzimuthBrush { get => GetValue(AzimuthBrushProperty); set => SetValue(AzimuthBrushProperty, value); }
    public IBrush? AltitudeBrush { get => GetValue(AltitudeBrushProperty); set => SetValue(AltitudeBrushProperty, value); }

    static PenPoseDiagram()
    {
        AffectsRender<PenPoseDiagram>(AzimuthProperty, AltitudeProperty, RotationProperty, PromptProperty,
            TrackBrushProperty, TextBrushProperty, BarrelBrushProperty, RotationBrushProperty, AzimuthBrushProperty,
            AltitudeBrushProperty);
    }

    // The picture is laid out at this size, then scaled to fill the room it is given.
    internal const double NaturalWidth = 460, NaturalHeight = 294;
    // An upright pen just reaches the top of the picture. One leaning straight away from you stands a little taller on
    // screen and is drawn this far past the top, over the empty end of the tab strip. Keeping that room inside the
    // picture left a gap above the pen in every ordinary pose.
    internal const double Overshoot = 22;
    private const double TipY = 190;

    // The scene, in units of about 2 cm: the pen is 8 long.
    internal const double RingAt = 5.5, RingRadius = 1.75, PenLength = 7.95, TopRadius = 0.26;
    private const double DialRadius = 3.4, SheetX = 6.8, SheetY = 5.2;
    private const int Facets = 44;
    // Above this the pen is upright: it leans nowhere, so there is no direction to draw.
    internal const double UprightAltitude = 88;
    // The three angles' arcs, and the hand and dot that end one, are drawn alike. Only the colour tells them apart.
    private const double ArcWidth = 3.2, HandWidth = 2.8, DotRadius = 5.5;

    // The eye: in front of the tablet, 36° above it, far enough back that the perspective is slight.
    private const double EyeElevation = 36 * Math.PI / 180, EyeDistance = 44, UnitsToPixels = 25.8;
    private static readonly Vec3 ToEye = new(0, Math.Cos(EyeElevation), Math.Sin(EyeElevation));
    private static readonly Vec3 ToLight = new(-0.5, 0.35, 0.79);

    /// <summary>Whether a pose can be drawn: the pen reported its tilt, its rotation or both.</summary>
    internal bool HasPen => Altitude is not null || Rotation is not null;

    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = Math.Min(availableSize.Width / NaturalWidth, availableSize.Height / NaturalHeight);
        if (double.IsInfinity(scale)) scale = 1;
        return new Size(NaturalWidth * scale, NaturalHeight * scale);
    }

    /// <summary>Where a point of the scene falls in the picture.</summary>
    internal static Point Project(Vec3 p)
    {
        double k = UnitsToPixels * EyeDistance / (EyeDistance - p.Dot(ToEye));
        return new Point(NaturalWidth / 2 + p.X * k,
            TipY - (p.Z * Math.Cos(EyeElevation) - p.Y * Math.Sin(EyeElevation)) * k);
    }

    /// <summary>Whether the side of the barrel at a rotation is turned toward the viewer.</summary>
    internal static bool FacesViewer(PenPose pose, double rotationDeg) => pose.Side(rotationDeg).Dot(ToEye) >= 0;

    public override void Render(DrawingContext ctx)
    {
        double scale = Math.Min(Bounds.Width / NaturalWidth, Bounds.Height / NaturalHeight);
        if (scale <= 0) return;
        using var _ = ctx.PushTransform(Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation((Bounds.Width - NaturalWidth * scale) / 2, (Bounds.Height - NaturalHeight * scale) / 2));

        var track = TrackBrush ?? Brushes.Gray;
        var text = TextBrush ?? Brushes.Gray;
        var rotation = RotationBrush ?? Brushes.HotPink;

        DrawTablet(ctx, track, text);
        if (!HasPen)
        {
            if (!string.IsNullOrEmpty(Prompt)) DrawCentered(ctx, Prompt, new Point(NaturalWidth / 2, 50), text, 15);
            return;
        }

        double azimuth = Azimuth ?? 0, altitude = Altitude ?? 90;
        var pose = new PenPose(azimuth, altitude);
        if (altitude <= UprightAltitude) DrawLean(ctx, azimuth, altitude, AzimuthBrush ?? Brushes.RoyalBlue, AltitudeBrush ?? Brushes.DarkOrange);

        if (Rotation is double turned)
        {
            DrawRing(ctx, pose, turned, track, rotation, front: false);
            DrawPen(ctx, pose, turned, rotation, striped: true);
            DrawRing(ctx, pose, turned, track, rotation, front: true);
        }
        else
        {
            // Nothing says which way the buttons face, so show them where a hand would have them.
            DrawPen(ctx, pose, 110, rotation, striped: false);
        }
    }

    private static Vec3 OnDial(double radius, double deg) =>
        new(radius * Math.Cos(deg * Math.PI / 180), radius * Math.Sin(deg * Math.PI / 180), 0);

    private static void DrawTablet(DrawingContext ctx, IBrush track, IBrush text)
    {
        Point[] sheet = [Project(new(-SheetX, -SheetY, 0)), Project(new(SheetX, -SheetY, 0)),
            Project(new(SheetX, SheetY, 0)), Project(new(-SheetX, SheetY, 0))];
        var drop = new Vector(0, 8);
        using (ctx.PushOpacity(0.2)) ctx.DrawGeometry(text, null, Shape([sheet[3], sheet[2], sheet[2] + drop, sheet[3] + drop]));
        using (ctx.PushOpacity(0.07)) ctx.DrawGeometry(text, null, Shape(sheet));

        var line = new Pen(track, 1.2);
        ctx.DrawGeometry(null, line, Path(Enumerable.Range(0, 73).Select(i => OnDial(DialRadius, i * 5))));
        for (int d = 0; d < 360; d += 30)
            ctx.DrawLine(line, Project(OnDial(DialRadius, d)), Project(OnDial(DialRadius + (d % 90 == 0 ? 0.3 : 0.16), d)));
        for (int d = 0; d < 360; d += 90)   // a little further out front and back, where the view flattens the dial
            DrawCentered(ctx, $"{d}°", Project(OnDial(DialRadius + (d % 180 == 0 ? 0.85 : 1.05), d)), track, 12);
    }

    /// <summary>The shadow, the azimuth (which way the pen leans, round from 0° on the tablet) and the altitude (how
    /// far it stands up off the tablet).</summary>
    private static void DrawLean(DrawingContext ctx, double azimuth, double altitude, IBrush azimuthBrush, IBrush altitudeBrush)
    {
        double reach = PenLength * Math.Cos(altitude * Math.PI / 180);
        Vec3 along = OnDial(1, azimuth), across = OnDial(0.4, azimuth + 90);
        using (ctx.PushOpacity(0.13))
            ctx.DrawGeometry(Brushes.Black, null, Shape([Project(across * 0.2), Project(along * reach + across),
                Project(along * reach + across * -1), Project(across * -0.2)]));

        // Altitude: from the tablet up to the pen, in the upright plane the pen leans in.
        var lean = Enumerable.Range(0, 25).Select(i => altitude * i / 24 * Math.PI / 180)
            .Select(a => along * (DialRadius * Math.Cos(a)) + new Vec3(0, 0, DialRadius * Math.Sin(a))).ToArray();
        using (ctx.PushOpacity(0.12))
            ctx.DrawGeometry(altitudeBrush, null, Shape(lean.Prepend(default).Select(Project).ToArray()));
        ctx.DrawGeometry(null, new Pen(altitudeBrush, ArcWidth, lineCap: PenLineCap.Round), Path(lean));

        // Azimuth: round the dial from 0°, with a hand from the tip, as the rotation ring has one from the barrel.
        int steps = Math.Max(1, (int)Math.Ceiling(azimuth / 5));
        ctx.DrawGeometry(null, new Pen(azimuthBrush, ArcWidth, lineCap: PenLineCap.Round),
            Path(Enumerable.Range(0, steps + 1).Select(i => OnDial(DialRadius, azimuth * i / steps))));
        var end = Project(along * DialRadius);
        ctx.DrawLine(new Pen(azimuthBrush, HandWidth, lineCap: PenLineCap.Round), Project(default), end);
        ctx.DrawEllipse(azimuthBrush, null, end, DotRadius, DotRadius);
    }

    /// <summary>The half of the rotation ring in front of the pen, or the half behind it, so the pen can be painted
    /// between the two.</summary>
    private static void DrawRing(DrawingContext ctx, PenPose pose, double turned, IBrush track, IBrush accent, bool front)
    {
        var line = new Pen(track, 1.4);
        var swept = new Pen(accent, ArcWidth, lineCap: PenLineCap.Round);
        const int steps = 120;
        for (int i = 0; i < steps; i++) Arc(line, 360.0 * i / steps, 360.0 * (i + 1) / steps);
        for (int d = 0; d < 360; d += 45)
            if (FacesViewer(pose, d) == front)
            {
                double half = d == 0 ? 0.3 : 0.13;   // a longer mark at 0°, where the sweep starts
                ctx.DrawLine(line, Project(pose.At(RingAt, d, RingRadius - half)), Project(pose.At(RingAt, d, RingRadius + half)));
            }
        int sweep = Math.Max(1, (int)Math.Ceiling(turned / 3));
        for (int i = 0; i < sweep; i++) Arc(swept, turned * i / sweep, turned * (i + 1) / sweep);

        if (FacesViewer(pose, turned) != front) return;
        var end = Project(pose.At(RingAt, turned, RingRadius));
        ctx.DrawLine(new Pen(accent, HandWidth, lineCap: PenLineCap.Round), Project(pose.At(RingAt, turned, 0.43)), end);
        ctx.DrawEllipse(accent, null, end, DotRadius, DotRadius);

        void Arc(Pen pen, double from, double to)
        {
            if (FacesViewer(pose, (from + to) / 2) == front)
                ctx.DrawLine(pen, Project(pose.At(RingAt, from, RingRadius)), Project(pose.At(RingAt, to, RingRadius)));
        }
    }

    private void DrawPen(DrawingContext ctx, PenPose pose, double turned, IBrush accentBrush, bool striped)
    {
        // One light colour from end to end, like most pens: a dark grip or a band would make it look like one
        // particular model. Only the nib and the buttons are darker. They are set by brightness rather than taken as
        // they are, so they stand off the body in light and dark themes alike.
        var tint = ColorOf(BarrelBrush, Color.FromRgb(0xD8, 0xDC, 0xE8));
        var accent = ColorOf(accentBrush, Colors.HotPink);
        Color barrel = Mix(WithPeak(tint, 255), Colors.White, 0.5), button = WithPeak(tint, 185),
            nib = WithPeak(tint, 84);

        // Along the pen from the tip: from, to, radius at each, colour.
        (double From, double To, double R0, double R1, Color Color)[] parts =
        [
            (0, 0.3, 0.05, 0.08, nib), (0.3, 1.6, 0.15, 0.4, barrel), (1.6, 4.3, 0.4, 0.46, barrel),
            (4.3, 7.7, 0.46, 0.36, barrel), (7.7, PenLength, 0.36, TopRadius, barrel),
        ];
        bool topFacesViewer = pose.Axis.Dot(ToEye) >= 0;
        foreach (var p in topFacesViewer ? parts : parts.Reverse())   // far parts first
            for (int i = 0; i < Facets; i++)
                Facet(p.From, p.To, 360.0 * i / Facets, 360.0 * (i + 1) / Facets, p.R0, p.R1, p.Color);
        if (topFacesViewer)
            Fill(Enumerable.Range(0, 36).Select(i => pose.At(PenLength, i * 10, TopRadius)), Shade(barrel, pose.Axis));

        foreach (var (from, to) in new[] { (1.95, 2.85), (2.95, 3.85) })
            for (int k = -3; k < 3; k++) Facet(from, to, turned + k * 8, turned + (k + 1) * 8, 0.46, 0.5, button);
        if (striped)
            for (int k = -1; k < 1; k++) Facet(4.5, 7.6, turned + k * 8, turned + (k + 1) * 8, 0.475, 0.385, accent);

        // One flat piece of the pen's skin, left out when it faces away. The shape is close enough to convex that
        // this needs no depth sorting.
        void Facet(double from, double to, double a0, double a1, double r0, double r1, Color color)
        {
            var normal = pose.Side((a0 + a1) / 2) + pose.Axis * (-(r1 - r0) / (to - from));
            if (normal.Dot(ToEye) <= 0) return;
            Fill([pose.At(from, a0, r0), pose.At(from, a1, r0), pose.At(to, a1, r1), pose.At(to, a0, r1)],
                Shade(color, normal * (1 / Math.Sqrt(normal.Dot(normal)))));
        }

        void Fill(IEnumerable<Vec3> points, Color color)
        {
            var brush = new SolidColorBrush(color);
            ctx.DrawGeometry(brush, new Pen(brush, 0.7), Shape(points.Select(Project).ToArray()));   // the edge hides the seams
        }
    }

    private static Color Shade(Color c, Vec3 normal) => Scale(c, 0.62 + 0.46 * Math.Max(0, normal.Dot(ToLight)));

    private static Color Scale(Color c, double k) =>
        Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k));

    private static Color WithPeak(Color c, double peak) => Scale(c, peak / Math.Max((byte)1, Math.Max(c.R, Math.Max(c.G, c.B))));

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color ColorOf(IBrush? brush, Color fallback) => brush is ISolidColorBrush s ? s.Color : fallback;

    private static PolylineGeometry Shape(IList<Point> points) => new(points, isFilled: true);

    private static PolylineGeometry Path(IEnumerable<Vec3> points) => new(points.Select(Project).ToArray(), isFilled: false);

    private static void DrawCentered(DrawingContext ctx, string text, Point at, IBrush brush, double size)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            AppFonts.UiTypeface(), size, brush);
        ctx.DrawText(ft, new Point(at.X - ft.Width / 2, at.Y - ft.Height / 2));
    }
}
