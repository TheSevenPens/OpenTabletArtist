using System;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using OpenTabletArtist.Helpers;

namespace OpenTabletArtist.Controls;

/// <summary>Drawing helpers shared by the tablet diagrams — <see cref="ActiveAreaDiagram"/> (drag-resize)
/// and <see cref="ScreenMappingDiagram"/> (click-to-select-display). They keep their own interaction
/// models and layout; only the low-level look (tablet-outline colors, aspect fitting, centred text, and
/// the rotate-about-centre outline) lives here so it stays in sync (#620).</summary>
internal static class DiagramDrawing
{
    /// <summary>Accent used when no themed <c>AccentBrush</c> is available.</summary>
    public static readonly Color FallbackAccent = Color.FromRgb(0xE0, 0x21, 0x8A);

    /// <summary>Ink used when no themed <c>InkBrush</c> is available.</summary>
    public static readonly Color FallbackInk = Color.FromRgb(0x22, 0x22, 0x22);

    /// <summary>A neutral mixed from the theme's ink at <paramref name="alpha"/>.
    ///
    /// The diagrams used to carry fixed greys (a #8A8A92 tablet, a #D9D9E3 display), which read as
    /// pasted-on wherever the ground was not near-white — most visibly on the Sakura skin, where cool
    /// greys sat on a warm pink. Deriving every neutral from the ink instead lets each one tint itself
    /// to whatever it is drawn on, in any theme, with no per-theme table to keep in step.</summary>
    public static IBrush Neutral(Color ink, byte alpha) =>
        new SolidColorBrush(Color.FromArgb(alpha, ink.R, ink.G, ink.B));

    /// <summary>The tablet's body: charcoal, the colour of most drawing tablets, with a darker edge. Shared so
    /// the same tablet does not read one way on the Active Area tab and another on Display Mapping.</summary>
    /// <remarks>
    /// Not a neutral mixed from the ink, which is what the displays are drawn in. A tablet in the same
    /// see-through grey, only a little darker, read as one more monitor on the mapping tab, with its pale
    /// pink active area beside the selected display's pink outline. A fixed charcoal is a different kind of
    /// thing at a glance, and it stays charcoal in a dark theme because a real tablet does. A soft charcoal,
    /// though: near black (#2A2A2E) was harsh on the eyes at this size.
    /// </remarks>
    public static (IBrush Fill, IPen Border) Tablet() =>
        (new SolidColorBrush(TabletBody), new Pen(new SolidColorBrush(TabletEdge), 1.5));

    public static readonly Color TabletBody = Color.FromRgb(0x45, 0x45, 0x4B);
    public static readonly Color TabletEdge = Color.FromRgb(0x2E, 0x2E, 0x33);
    /// <summary>Text drawn on the tablet body: light, because the body is dark in every theme.</summary>
    public static readonly Color OnTablet = Color.FromRgb(0xDC, 0xDC, 0xE2);

    /// <summary>How strongly the active area is filled with the accent. Over the charcoal body it reads as a deep
    /// pink; at the 0.22 it had over the old light body, it was a faint grey-pink.</summary>
    public const double ActiveAreaFillOpacity = 0.35;

    /// <summary>Fit a <paramref name="w"/>×<paramref name="h"/> box inside <paramref name="box"/> preserving
    /// aspect, centred.</summary>
    public static Rect FitAspect(double w, double h, Rect box)
    {
        if (w <= 0 || h <= 0 || box.Width <= 0 || box.Height <= 0) return box;
        double s = Math.Min(box.Width / w, box.Height / h);
        return new Rect(box.X + (box.Width - w * s) / 2, box.Y + (box.Height - h * s) / 2, w * s, h * s);
    }

    /// <summary>Draw <paramref name="text"/> centred within <paramref name="area"/>.</summary>
    public static void DrawCentered(DrawingContext ctx, Rect area, string text, double size, IBrush brush)
    {
        var ft = Text(text, size, brush);
        ctx.DrawText(ft, new Point(area.X + (area.Width - ft.Width) / 2, area.Y + (area.Height - ft.Height) / 2));
    }

    /// <summary>A <see cref="FormattedText"/> in the app UI face — the diagrams' single text factory.</summary>
    public static FormattedText Text(string s, double size, IBrush brush) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, AppFonts.UiTypeface(), size, brush);

    /// <summary>Draw a rectangle outline turned as physically held: rotated by −<paramref name="rotRad"/>
    /// about <paramref name="center"/>. A negligible rotation (&lt; ~0.5°) draws upright, matching each
    /// diagram's previous inline branch.</summary>
    public static void DrawRotatedOutline(DrawingContext ctx, Rect rect, Point center, double rotRad,
        IBrush fill, IPen border)
    {
        if (Math.Abs(rotRad) < 0.5 * Math.PI / 180.0)
        {
            ctx.DrawRectangle(fill, border, rect);
            return;
        }
        var m = Matrix.CreateTranslation(-center.X, -center.Y)
                * Matrix.CreateRotation(-rotRad)
                * Matrix.CreateTranslation(center.X, center.Y);
        using (ctx.PushTransform(m))
            ctx.DrawRectangle(fill, border, rect);
    }
}
