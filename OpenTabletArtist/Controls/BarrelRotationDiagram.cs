using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenTabletArtist.Helpers;

namespace OpenTabletArtist.Controls;

/// <summary>
/// The pen's barrel rotation: a dial with the pen's barrel seen end on at its centre, and a pointer from it that
/// turns as the pen is rolled between the fingers. 0° is to the right and the angle grows clockwise, the same way
/// round as <see cref="TiltAzimuthDiagram"/> and the Scribble page's Barrel Rotation brush, so the three agree.
/// Null before the first report, and for a pen that reports no rotation: then only the dial is drawn.
/// </summary>
public sealed class BarrelRotationDiagram : Control
{
    public static readonly StyledProperty<double?> RotationProperty =
        AvaloniaProperty.Register<BarrelRotationDiagram, double?>(nameof(Rotation));
    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<BarrelRotationDiagram, IBrush?>(nameof(TrackBrush));
    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<BarrelRotationDiagram, IBrush?>(nameof(LabelBrush));
    public static readonly StyledProperty<IBrush?> PenBrushProperty =
        AvaloniaProperty.Register<BarrelRotationDiagram, IBrush?>(nameof(PenBrush));
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<BarrelRotationDiagram, IBrush?>(nameof(AccentBrush));

    /// <summary>How far the pen is turned about its own length, degrees, 0..360.</summary>
    public double? Rotation { get => GetValue(RotationProperty); set => SetValue(RotationProperty, value); }
    public IBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public IBrush? PenBrush { get => GetValue(PenBrushProperty); set => SetValue(PenBrushProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    static BarrelRotationDiagram()
    {
        AffectsRender<BarrelRotationDiagram>(RotationProperty, TrackBrushProperty, LabelBrushProperty,
            PenBrushProperty, AccentBrushProperty);
    }

    protected override Size MeasureOverride(Size availableSize) => new(236, 236);

    /// <summary>Where the pointer ends: <paramref name="radius"/> from the centre, at the rotation.</summary>
    internal static Point PointerEnd(Point center, double radius, double rotationDeg)
    {
        double a = rotationDeg * Math.PI / 180;
        return new Point(center.X + Math.Cos(a) * radius, center.Y + Math.Sin(a) * radius);
    }

    public override void Render(DrawingContext ctx)
    {
        var track = TrackBrush ?? new SolidColorBrush(Color.FromArgb(0x55, 0x88, 0x88, 0x90));
        var label = LabelBrush ?? new SolidColorBrush(Color.FromArgb(0xAA, 0x88, 0x88, 0x90));
        var pen = PenBrush ?? Brushes.Gray;
        var accent = AccentBrush ?? Brushes.HotPink;

        var b = Bounds;
        var c = new Point(b.Width / 2, b.Height / 2);
        double r = Math.Min(b.Width, b.Height) / 2 - 24;   // room outside the rim for the angle labels
        if (r <= 0) return;

        // The dial: a rim, and a tick at each quarter turn.
        var ring = new Pen(track, 1.5);
        ctx.DrawEllipse(null, ring, c, r, r);
        for (int q = 0; q < 360; q += 90)
            ctx.DrawLine(ring, PointerEnd(c, r - 8, q), PointerEnd(c, r, q));

        DrawCentered(ctx, "0°", new Point(c.X + r + 14, c.Y), label);
        DrawCentered(ctx, "90°", new Point(c.X, c.Y + r + 12), label);
        DrawCentered(ctx, "180°", new Point(c.X - r - 16, c.Y), label);
        DrawCentered(ctx, "270°", new Point(c.X, c.Y - r - 12), label);

        // The barrel, end on, and the pointer from its edge out toward the rim.
        double barrel = r * 0.42;
        ctx.DrawEllipse(null, new Pen(Rotation is null ? track : pen, 3), c, barrel, barrel);
        if (Rotation is double turned)
        {
            var end = PointerEnd(c, r - 14, turned);
            ctx.DrawLine(new Pen(pen, 6, lineCap: PenLineCap.Round), PointerEnd(c, barrel, turned), end);
            ctx.DrawEllipse(accent, null, end, 7, 7);
        }
    }

    private static void DrawCentered(DrawingContext ctx, string text, Point at, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            AppFonts.UiTypeface(), 12, brush);
        ctx.DrawText(ft, new Point(at.X - ft.Width / 2, at.Y - ft.Height / 2));
    }
}
