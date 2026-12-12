using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Controls;

/// <summary>
/// A transparent layer laid over a <see cref="PenTestCanvas"/> for annotations that follow the pen without
/// being part of the drawing, such as the crosshair. Moving an annotation repaints only this layer, never the
/// ink underneath, and however many reports move it between frames, it is drawn once per frame, at the newest
/// position. It ignores the pointer, so clicks go to whatever is under it. It draws the crosshair brush's crosshair,
/// and the Tilt Azimuth brush's azimuth ellipse.
/// </summary>
public class PenOverlay : Control
{
    /// <summary>Half the length of each crosshair arm, in logical pixels.</summary>
    public const double CrosshairArm = 10;

    private static readonly IPen CrosshairPen = new ImmutablePen(Brushes.Red, 1);
    private static readonly IPen AzimuthPen = new ImmutablePen(Brushes.Red, 1.5);

    /// <summary>How much bigger the azimuth ellipse is than the Tilt Azimuth brush's stamp. Bigger, so it shows
    /// round the ink rather than hiding under it, with the stamp's proportions, so it reads as the brush's shape.</summary>
    public const double AzimuthMarkScale = 2;

    /// <summary>The azimuth annotation: an ellipse along the pen's lean, and a line from its centre out to the
    /// end it leans toward (the ellipse alone looks the same both ways round).</summary>
    /// <param name="AngleDeg">The azimuth: 0 toward +X, increasing toward +Y (clockwise on screen).</param>
    /// <param name="ShowsDirection">False when the pen reports no lean at all, so there is no direction to show.</param>
    public sealed record AzimuthMark(Point Center, double AngleDeg, double RadiusX, double RadiusY, bool ShowsDirection);

    /// <summary>The azimuth annotation for a pen at <paramref name="at"/> with the given per-axis tilt.</summary>
    public static AzimuthMark AzimuthMarkFor(Point at, double tiltXDeg, double tiltYDeg)
    {
        var shortRadius = PenTestCanvas.AzimuthBrushRadius * AzimuthMarkScale;
        return new AzimuthMark(at, TiltMath.Azimuth((float)tiltXDeg, (float)tiltYDeg),
            shortRadius * PenTestCanvas.AzimuthBrushElongation, shortRadius,
            ShowsDirection: tiltXDeg != 0 || tiltYDeg != 0);
    }

    public PenOverlay()
    {
        IsHitTestVisible = false;
    }

    /// <summary>Where the crosshair is drawn, in this control's logical pixels; null when there is none.</summary>
    public Point? Crosshair { get; private set; }

    /// <summary>Draws the crosshair at <paramref name="at"/> on the next frame.</summary>
    public void ShowCrosshair(Point at)
    {
        if (Crosshair == at) return;
        Crosshair = at;
        InvalidateVisual();
    }

    /// <summary>Removes the crosshair on the next frame.</summary>
    public void HideCrosshair()
    {
        if (Crosshair is null) return;
        Crosshair = null;
        InvalidateVisual();
    }

    /// <summary>The azimuth annotation being drawn; null when there is none.</summary>
    public AzimuthMark? Azimuth { get; private set; }

    /// <summary>Draws <paramref name="mark"/> on the next frame.</summary>
    public void ShowAzimuth(AzimuthMark mark)
    {
        if (Azimuth == mark) return;
        Azimuth = mark;
        InvalidateVisual();
    }

    /// <summary>Removes the azimuth annotation on the next frame.</summary>
    public void HideAzimuth()
    {
        if (Azimuth is null) return;
        Azimuth = null;
        InvalidateVisual();
    }

    /// <summary>Removes every annotation.</summary>
    public void HideAll()
    {
        HideCrosshair();
        HideAzimuth();
    }

    public override void Render(DrawingContext context)
    {
        if (Crosshair is { } c)
        {
            context.DrawLine(CrosshairPen, new Point(c.X - CrosshairArm, c.Y), new Point(c.X + CrosshairArm, c.Y));
            context.DrawLine(CrosshairPen, new Point(c.X, c.Y - CrosshairArm), new Point(c.X, c.Y + CrosshairArm));
        }

        if (Azimuth is { } a)
        {
            // Draw it lying along +X round the origin, then rotate by the azimuth and move it to the pen. With Y down,
            // a positive rotation turns clockwise on screen, which is the way the azimuth (and the brush's stamp) turns.
            var transform = Matrix.CreateRotation(a.AngleDeg * Math.PI / 180) * Matrix.CreateTranslation(a.Center.X, a.Center.Y);
            using (context.PushTransform(transform))
            {
                context.DrawEllipse(null, AzimuthPen, default, a.RadiusX, a.RadiusY);
                if (a.ShowsDirection)
                    context.DrawLine(AzimuthPen, default, new Point(a.RadiusX, 0));
            }
        }
    }
}
