using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Controls;

/// <summary>
/// The display toggle's stops as a filmstrip: one small copy of the real desktop per stop, left to right
/// in the order the toggle visits them, each lighting the area the tablet will cover there. A line under
/// the strip runs from the last frame back into the first, because the toggle wraps.
/// </summary>
/// <remarks>
/// It replaced a line of text, "All displays → Display 1 → Display 2 → …", which named displays without
/// showing where any of them was. Three drawings were tried (one desktop with a route of arrows, this
/// strip, and the desktop beside a ring of stops); this one won because "All displays" needs no symbol of
/// its own here — it is simply the frame where every display is lit — and because nothing has to be
/// routed round an awkward layout. A portrait display or one stacked above another just shows up in
/// every frame where it really is.
///
/// Drawn from the same palette as <see cref="ScreenMappingDiagram"/>: displays are the ink at a low
/// alpha, the lit area is the accent at the active-area weight, and the stop the tablet is on now gets
/// the selected display's accent border and glow, plus a "now" tag.
/// </remarks>
public sealed class DisplayToggleFilmstrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<DisplayInfo>?> DisplaysProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, IReadOnlyList<DisplayInfo>?>(nameof(Displays));
    public static readonly StyledProperty<bool> IncludesAllDisplaysProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, bool>(nameof(IncludesAllDisplays));
    /// <summary>The <see cref="DisplayInfo.Number"/> of the stop the tablet is mapped to now —
    /// <see cref="DisplayToggleStops.AllDisplaysNumber"/> for All displays — or null when it is on none.</summary>
    public static readonly StyledProperty<int?> CurrentStopProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, int?>(nameof(CurrentStop));
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, IBrush?>(nameof(AccentBrush));
    public static readonly StyledProperty<IBrush?> InkBrushProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, IBrush?>(nameof(InkBrush));
    /// <summary>What each frame is filled with: the theme's surface, so a frame reads as a card.</summary>
    public static readonly StyledProperty<IBrush?> FrameBrushProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, IBrush?>(nameof(FrameBrush));

    public IReadOnlyList<DisplayInfo>? Displays { get => GetValue(DisplaysProperty); set => SetValue(DisplaysProperty, value); }
    public bool IncludesAllDisplays { get => GetValue(IncludesAllDisplaysProperty); set => SetValue(IncludesAllDisplaysProperty, value); }
    public int? CurrentStop { get => GetValue(CurrentStopProperty); set => SetValue(CurrentStopProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public IBrush? InkBrush { get => GetValue(InkBrushProperty); set => SetValue(InkBrushProperty, value); }
    public IBrush? FrameBrush { get => GetValue(FrameBrushProperty); set => SetValue(FrameBrushProperty, value); }

    static DisplayToggleFilmstrip()
    {
        AffectsRender<DisplayToggleFilmstrip>(DisplaysProperty, IncludesAllDisplaysProperty, CurrentStopProperty,
            AccentBrushProperty, InkBrushProperty, FrameBrushProperty);
        AffectsMeasure<DisplayToggleFilmstrip>(DisplaysProperty, IncludesAllDisplaysProperty);
    }

    // ── Layout ──────────────────────────────────────────────────────────────────────────────────────
    //
    // The strip fills the width it is given. Everything is first laid out at a base size (a 132-wide
    // frame), then scaled up as one piece, gaps and loop included, until the frames fill the row. So a
    // wide window or a move to a monitor with more room gives bigger frames rather than a strip stranded
    // at the left. Widths are in device-independent pixels, so a monitor's scaling needs nothing here.

    internal const double BaseFrameWidth = 132;
    internal const double MaxScale = 3;            // past this, frames still grow but gaps and lines stop
    internal const double MaxFrameHeight = 420;    // a tall desktop stops growing here; its frames narrow to fit
    internal const double MinFrameWidth = 40, MinFrameHeight = 40;
    internal const double BaseGap = 24;            // between frames: room for the arrow
    internal const double BaseSide = 20;           // either side of the strip: room for the loop line
    private const double BaseTop = 16;             // above the frames: room for the "now" tag
    private const double BaseFramePad = 6;         // inside a frame, round the miniature desktop
    private const double CaptionGap = 6, CaptionHeight = 16, LoopBelowCaption = 8, LabelHeight = 16;

    /// <summary>Where everything goes for <paramref name="stopCount"/> stops in a strip <paramref name="width"/>
    /// wide. Frames share one size; its height follows the desktop's shape. <see cref="Scale"/> sizes the
    /// gaps, padding and lines; <see cref="TextScale"/>, which grows more slowly, sizes the text.</summary>
    internal readonly record struct Geometry(IReadOnlyList<Rect> Frames, double CaptionY, double LoopY, double Height,
        double Scale, double TextScale)
    {
        public double Gap => BaseGap * Scale;
        public double FramePad => BaseFramePad * Scale;
    }

    internal static Geometry Layout(IReadOnlyList<DisplayInfo> displays, int stopCount, double width)
    {
        if (displays.Count == 0 || stopCount == 0) return new Geometry([], 0, 0, 0, 1, 1);
        int n = stopCount;
        // One stop (a single display) has nothing to toggle between, so it stays at the base size rather
        // than filling the width: a big picture would give the page's least useful state its most space.
        if (n == 1) width = Math.Min(width, BaseFrameWidth + 2 * BaseSide);

        // The width the row takes at scale u is u·(n·frame + (n−1)·gap + 2·side), so solve for u.
        double baseRow = n * BaseFrameWidth + (n - 1) * BaseGap + 2 * BaseSide;
        double u = Math.Clamp(width / baseRow, 1, MaxScale);
        // Narrower than the base size: keep the gaps and shrink only the frames. Past the cap: keep the
        // capped gaps and let the frames take the rest.
        double fw = Math.Max(MinFrameWidth, (width - 2 * BaseSide * u - (n - 1) * BaseGap * u) / n);

        var (dw, dh) = DesktopSize(displays);
        double pad = BaseFramePad * u;
        double fh = Math.Max(MinFrameHeight, (fw - 2 * pad) * dh / dw + 2 * pad);
        if (fh > MaxFrameHeight)
        {
            fh = MaxFrameHeight;
            fw = Math.Max(MinFrameWidth, (fh - 2 * pad) * dw / dh + 2 * pad);
        }

        double t = 1 + (u - 1) * 0.35; // text grows a third as fast as the frames
        double top = BaseTop * t;
        var frames = new Rect[n];
        for (int i = 0; i < n; i++)
            frames[i] = new Rect(BaseSide * u + i * (fw + BaseGap * u), top, fw, fh);

        double captionY = top + fh + CaptionGap * t;
        double loopY = captionY + (CaptionHeight + LoopBelowCaption) * t;
        double height = n >= 2 ? loopY + (4 + LabelHeight) * t : captionY + CaptionHeight * t;
        return new Geometry(frames, captionY, loopY, height, u, t);
    }

    private static (double W, double H) DesktopSize(IReadOnlyList<DisplayInfo> displays)
    {
        double w = displays.Max(d => d.X + d.Width) - displays.Min(d => d.X);
        double h = displays.Max(d => d.Y + d.Height) - displays.Min(d => d.Y);
        return (Math.Max(1, w), Math.Max(1, h));
    }

    private IReadOnlyList<DisplayInfo> CurrentStops() =>
        Displays is { Count: > 0 } d ? DisplayToggleStops.Stops(d, IncludesAllDisplays) : [];

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        var displays = Displays;
        if (displays is not { Count: > 0 }) return new Size(w, 0);
        return new Size(w, Layout(displays, CurrentStops().Count, w).Height);
    }

    // ── Drawing ─────────────────────────────────────────────────────────────────────────────────────

    public override void Render(DrawingContext ctx)
    {
        var displays = Displays;
        if (displays is not { Count: > 0 }) return;
        var stops = CurrentStops();
        var g = Layout(displays, stops.Count, Bounds.Width);
        if (g.Frames.Count == 0) return;
        double u = g.Scale, t = g.TextScale;

        var accent = (AccentBrush as ISolidColorBrush)?.Color ?? DiagramDrawing.FallbackAccent;
        var ink = (InkBrush as ISolidColorBrush)?.Color ?? DiagramDrawing.FallbackInk;
        var accentBrush = new SolidColorBrush(accent);
        var frameFill = FrameBrush ?? Brushes.White;
        var frameBorder = new Pen(DiagramDrawing.Neutral(ink, 0x24), 1);
        var line = new Pen(accentBrush, 1.75 * t) { LineCap = PenLineCap.Round };
        double radius = 8 * t;

        // The loop first, so the frames sit on top of where it meets them.
        if (stops.Count >= 2) DrawLoop(ctx, g, accent, ink);

        for (int i = 0; i < stops.Count; i++)
        {
            var frame = g.Frames[i];
            var stop = stops[i];
            bool isNow = CurrentStop == stop.Number;

            if (isNow)
                ctx.DrawRectangle(frameFill, new Pen(accentBrush, 2), new RoundedRect(frame, radius), Glow(accent, t));
            else
                ctx.DrawRectangle(frameFill, frameBorder, new RoundedRect(frame, radius));

            DrawDesktop(ctx, displays, stop, frame.Deflate(g.FramePad), accent, ink, t);

            var caption = DiagramDrawing.Text(DisplayToggleStops.StopName(stop), 11.5 * t,
                DiagramDrawing.Neutral(ink, isNow ? (byte)0xF0 : (byte)0xC4));
            if (isNow) caption.SetFontWeight(FontWeight.SemiBold);
            ctx.DrawText(caption, new Point(frame.Center.X - caption.Width / 2, g.CaptionY));

            // With one stop there is nothing for "now" to be told apart from.
            if (isNow && stops.Count >= 2) DrawNowTag(ctx, frame, accentBrush, t);

            if (i < stops.Count - 1)
            {
                double y = frame.Center.Y, head = 6 * t;
                double x0 = frame.Right + g.Gap * 0.25, x1 = frame.Right + g.Gap * 0.8;
                ctx.DrawLine(line, new Point(x0, y), new Point(x1 - head * 0.8, y));
                Arrowhead(ctx, new Point(x1, y), new Vector(1, 0), head, accentBrush);
            }
        }
    }

    private static BoxShadows Glow(Color accent, double t) => new(new BoxShadow
    {
        Blur = 14 * t,
        Spread = 1,
        Color = Color.FromArgb(0x73, accent.R, accent.G, accent.B),
    });

    /// <summary>The miniature desktop in one frame, with <paramref name="stop"/>'s area lit.</summary>
    private static void DrawDesktop(DrawingContext ctx, IReadOnlyList<DisplayInfo> displays, DisplayInfo stop,
        Rect box, Color accent, Color ink, double t)
    {
        double minX = displays.Min(d => d.X), minY = displays.Min(d => d.Y);
        var (dw, dh) = DesktopSize(displays);
        var fit = DiagramDrawing.FitAspect(dw, dh, box);
        double s = fit.Width / dw;
        bool all = stop.Number == DisplayToggleStops.AllDisplaysNumber;

        var litFill = new SolidColorBrush(accent, DiagramDrawing.ActiveAreaFillOpacity);
        var litPen = new Pen(new SolidColorBrush(accent), 1 * t);
        var plainFill = DiagramDrawing.Neutral(ink, 0x0D);
        var plainPen = new Pen(DiagramDrawing.Neutral(ink, 0x2E), 1);
        var numBrush = DiagramDrawing.Neutral(ink, 0xE0);

        foreach (var d in displays)
        {
            // A hair of space between neighbours: at this size, touching monitors merge into one block.
            var r = new Rect(fit.X + (d.X - minX) * s, fit.Y + (d.Y - minY) * s, d.Width * s, d.Height * s).Deflate(0.75 * t);
            if (r.Width <= 0 || r.Height <= 0) continue;
            bool lit = all || d.Number == stop.Number;
            ctx.DrawRectangle(lit ? litFill : plainFill, lit ? litPen : plainPen, new RoundedRect(r, 2 * t));

            if (Math.Min(r.Width, r.Height) >= 11)
            {
                // Grows with the display, like the Mapping diagram's numbers, up to its 30.
                double size = Math.Clamp(Math.Min(r.Height * 0.4, r.Width * 0.35), 8, 30);
                var num = DiagramDrawing.Text(d.Number.ToString(), size, numBrush);
                num.SetFontWeight(FontWeight.SemiBold);
                ctx.DrawText(num, new Point(r.Center.X - num.Width / 2, r.Center.Y - num.Height / 2));
            }
        }

        // "All displays" is one stop, not several lit at once: a thin dashed outline ties them together.
        if (all)
        {
            var pen = new Pen(new SolidColorBrush(accent), 1 * t) { DashStyle = new DashStyle([3, 2], 0) };
            ctx.DrawRectangle(null, pen, new RoundedRect(fit.Inflate(2.5 * t), 3 * t));
        }
    }

    private static void DrawNowTag(DrawingContext ctx, Rect frame, IBrush accent, double t)
    {
        var text = DiagramDrawing.Text("now", 9.5 * t, Brushes.White);
        text.SetFontWeight(FontWeight.Bold);
        double w = text.Width + 12 * t, h = 15 * t;
        var tag = new Rect(frame.Right - w - 4 * t, frame.Top - h / 2, w, h);
        ctx.DrawRectangle(accent, null, new RoundedRect(tag, h / 2));
        ctx.DrawText(text, new Point(tag.Center.X - text.Width / 2, tag.Center.Y - text.Height / 2));
    }

    /// <summary>Out of the last frame's right side, down under the captions, back along under the strip and up
    /// into the first frame's left side — "and then round again".</summary>
    private static void DrawLoop(DrawingContext ctx, Geometry g, Color accent, Color ink)
    {
        double u = g.Scale, t = g.TextScale;
        var first = g.Frames[0];
        var last = g.Frames[^1];
        double ym = first.Center.Y, yl = g.LoopY, r = 8 * u;
        double xr = last.Right + 10 * u, xl = first.Left - 10 * u;
        var color = Color.FromArgb(0xA0, accent.R, accent.G, accent.B);
        var pen = new Pen(new SolidColorBrush(color), 1.5 * t) { LineCap = PenLineCap.Round };
        double head = 6 * t;

        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(new Point(last.Right + 2, ym), isFilled: false);
            c.LineTo(new Point(xr, ym));
            c.QuadraticBezierTo(new Point(xr + r, ym), new Point(xr + r, ym + r));
            c.LineTo(new Point(xr + r, yl - r));
            c.QuadraticBezierTo(new Point(xr + r, yl), new Point(xr, yl));
            c.LineTo(new Point(xl, yl));
            c.QuadraticBezierTo(new Point(xl - r, yl), new Point(xl - r, yl - r));
            c.LineTo(new Point(xl - r, ym + r));
            c.QuadraticBezierTo(new Point(xl - r, ym), new Point(xl, ym));
            c.LineTo(new Point(first.Left - 2 - head * 0.8, ym));
            c.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);
        Arrowhead(ctx, new Point(first.Left - 2, ym), new Vector(1, 0), head, new SolidColorBrush(color));

        var label = DiagramDrawing.Text("then back to the start", 10.5 * t, DiagramDrawing.Neutral(ink, 0xA6));
        double cx = (first.Left + last.Right) / 2;
        ctx.DrawText(label, new Point(cx - label.Width / 2, yl + 4 * t));
    }

    private static void Arrowhead(DrawingContext ctx, Point tip, Vector dir, double size, IBrush brush)
    {
        var perp = new Vector(-dir.Y, dir.X) * (size * 0.55);
        var b = tip - dir * size;
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(tip, isFilled: true);
            c.LineTo(b + perp);
            c.LineTo(b - perp);
            c.EndFigure(true);
        }
        ctx.DrawGeometry(brush, null, geo);
    }
}
