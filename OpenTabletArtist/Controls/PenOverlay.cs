using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace OpenTabletArtist.Controls;

/// <summary>
/// A transparent layer laid over a <see cref="PenTestCanvas"/> for annotations that follow the pen without
/// being part of the drawing, such as the crosshair. Moving an annotation repaints only this layer, never the
/// ink underneath, and however many reports move it between frames, it is drawn once per frame, at the newest
/// position. It ignores the pointer, so clicks go to whatever is under it.
/// </summary>
public class PenOverlay : Control
{
    /// <summary>Half the length of each crosshair arm, in logical pixels.</summary>
    public const double CrosshairArm = 10;

    private static readonly IPen CrosshairPen = new ImmutablePen(Brushes.Red, 1);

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

    public override void Render(DrawingContext context)
    {
        if (Crosshair is { } c)
        {
            context.DrawLine(CrosshairPen, new Point(c.X - CrosshairArm, c.Y), new Point(c.X + CrosshairArm, c.Y));
            context.DrawLine(CrosshairPen, new Point(c.X, c.Y - CrosshairArm), new Point(c.X, c.Y + CrosshairArm));
        }
    }
}
