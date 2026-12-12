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
/// and the orientation ellipse of the Tilt Azimuth, Full Tilt and Barrel Rotation brushes.
/// </summary>
public class PenOverlay : Control
{
    /// <summary>Half the length of each crosshair arm, in logical pixels.</summary>
    public const double CrosshairArm = 10;

    private static readonly IPen CrosshairPen = new ImmutablePen(Brushes.Red, 1);
    private static readonly IPen OrientationPen = new ImmutablePen(Brushes.Red, 1.5);

    /// <summary>How much bigger the orientation ellipse is than the brush's stamp. Bigger, so it shows round the ink
    /// rather than hiding under it, with the stamp's proportions, so it reads as the brush's shape.</summary>
    public const double OrientationMarkScale = 2;

    /// <summary>The orientation annotation: an ellipse turned to the angle the brush uses, and a line from its centre
    /// out to the end that angle points to (the ellipse alone looks the same both ways round).</summary>
    /// <param name="AngleDeg">0 toward +X, increasing toward +Y (clockwise on screen), as the brush's stamp turns.</param>
    /// <param name="ShowsDirection">False when the pen gives no angle at all, so there is no direction to show.</param>
    public sealed record OrientationMark(Point Center, double AngleDeg, double RadiusX, double RadiusY, bool ShowsDirection);

    /// <summary>The Tilt Azimuth brush's annotation: turned to the pen's azimuth, the way it leans. An upright pen
    /// (no tilt at all) leans no way, so shows no direction.</summary>
    public static OrientationMark AzimuthMarkFor(Point at, double tiltXDeg, double tiltYDeg) =>
        MarkFor(at, TiltMath.Azimuth((float)tiltXDeg, (float)tiltYDeg), showsDirection: tiltXDeg != 0 || tiltYDeg != 0);

    /// <summary>The Barrel Rotation brush's annotation: turned to the pen's barrel rotation. A pen that doesn't
    /// report rotation shows no direction.</summary>
    public static OrientationMark TwistMarkFor(Point at, double twistDeg, bool hasTwist) =>
        MarkFor(at, twistDeg, showsDirection: hasTwist);

    /// <summary>The Full Tilt brush's annotation: like the Tilt Azimuth brush's, turned to the azimuth, but shaped
    /// like this brush's stamp, so it is a circle with the pen upright and grows longer along the lean the further
    /// the pen tilts.</summary>
    public static OrientationMark FullTiltMarkFor(Point at, double tiltXDeg, double tiltYDeg) =>
        MarkFor(at, TiltMath.Azimuth((float)tiltXDeg, (float)tiltYDeg), showsDirection: tiltXDeg != 0 || tiltYDeg != 0,
            PenTestCanvas.FullTiltBrushRadius, PenTestCanvas.FullTiltElongation(tiltXDeg, tiltYDeg));

    private static OrientationMark MarkFor(Point at, double angleDeg, bool showsDirection,
        double brushRadius = PenTestCanvas.OvalBrushRadius, double elongation = PenTestCanvas.OvalBrushElongation)
    {
        var shortRadius = brushRadius * OrientationMarkScale;
        return new OrientationMark(at, angleDeg, shortRadius * elongation, shortRadius, showsDirection);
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

    /// <summary>The orientation annotation being drawn; null when there is none.</summary>
    public OrientationMark? Orientation { get; private set; }

    /// <summary>Draws <paramref name="mark"/> on the next frame.</summary>
    public void ShowOrientation(OrientationMark mark)
    {
        if (Orientation == mark) return;
        Orientation = mark;
        InvalidateVisual();
    }

    /// <summary>Removes the orientation annotation on the next frame.</summary>
    public void HideOrientation()
    {
        if (Orientation is null) return;
        Orientation = null;
        InvalidateVisual();
    }

    /// <summary>Removes every annotation.</summary>
    public void HideAll()
    {
        HideCrosshair();
        HideOrientation();
    }

    public override void Render(DrawingContext context)
    {
        if (Crosshair is { } c)
        {
            context.DrawLine(CrosshairPen, new Point(c.X - CrosshairArm, c.Y), new Point(c.X + CrosshairArm, c.Y));
            context.DrawLine(CrosshairPen, new Point(c.X, c.Y - CrosshairArm), new Point(c.X, c.Y + CrosshairArm));
        }

        if (Orientation is { } a)
        {
            // Draw it lying along +X round the origin, then rotate by the azimuth and move it to the pen. With Y down,
            // a positive rotation turns clockwise on screen, which is the way the brush's stamp turns.
            var transform = Matrix.CreateRotation(a.AngleDeg * Math.PI / 180) * Matrix.CreateTranslation(a.Center.X, a.Center.Y);
            using (context.PushTransform(transform))
            {
                context.DrawEllipse(null, OrientationPen, default, a.RadiusX, a.RadiusY);
                if (a.ShowsDirection)
                    context.DrawLine(OrientationPen, default, new Point(a.RadiusX, 0));
            }
        }
    }
}
