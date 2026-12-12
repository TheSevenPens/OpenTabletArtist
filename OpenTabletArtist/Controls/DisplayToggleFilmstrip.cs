using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
/// It is also where the cycle is arranged (#1084). A frame can be dragged along the strip to move that
/// stop, or down onto the <see cref="DisplayToggleTray"/> to take it out; cards dragged up from the tray
/// drop in between frames. Without a mouse: Left/Right picks a frame, Ctrl+Left/Right (or Alt) moves it,
/// Delete takes it out. The strip only says what should change, through <see cref="PlaceCommand"/> and
/// <see cref="RemoveCommand"/>; the view model saves it and hands back <see cref="StopNumbers"/>.
/// While arranging, an empty cycle still draws one frame — a dashed "nothing here yet" — with the loop
/// round it, so the strip keeps its shape; one stop draws the loop back into itself.
///
/// Drawn from the same palette as <see cref="ScreenMappingDiagram"/>: displays are the ink at a low
/// alpha, the lit area is the accent at the active-area weight, and the stop the tablet is on now gets
/// the selected display's accent border and glow, plus a "now" tag.
/// </remarks>
public sealed class DisplayToggleFilmstrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<DisplayInfo>?> DisplaysProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, IReadOnlyList<DisplayInfo>?>(nameof(Displays));
    /// <summary>The stops in order, as display numbers (<see cref="DisplayToggleStops.AllDisplaysNumber"/> for
    /// All displays). Null: each display, in order.</summary>
    public static readonly StyledProperty<IReadOnlyList<int>?> StopNumbersProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, IReadOnlyList<int>?>(nameof(StopNumbers));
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
    /// <summary>Run with a <see cref="DisplayTogglePlacement"/> when a stop is dropped or moved.</summary>
    public static readonly StyledProperty<ICommand?> PlaceCommandProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, ICommand?>(nameof(PlaceCommand));
    /// <summary>Run with a stop's number when it is taken out.</summary>
    public static readonly StyledProperty<ICommand?> RemoveCommandProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, ICommand?>(nameof(RemoveCommand));
    /// <summary>The tray under the strip: a frame dropped on it is taken out of the cycle.</summary>
    public static readonly StyledProperty<DisplayToggleTray?> TrayProperty =
        AvaloniaProperty.Register<DisplayToggleFilmstrip, DisplayToggleTray?>(nameof(Tray));

    public IReadOnlyList<DisplayInfo>? Displays { get => GetValue(DisplaysProperty); set => SetValue(DisplaysProperty, value); }
    public IReadOnlyList<int>? StopNumbers { get => GetValue(StopNumbersProperty); set => SetValue(StopNumbersProperty, value); }
    public int? CurrentStop { get => GetValue(CurrentStopProperty); set => SetValue(CurrentStopProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public IBrush? InkBrush { get => GetValue(InkBrushProperty); set => SetValue(InkBrushProperty, value); }
    public IBrush? FrameBrush { get => GetValue(FrameBrushProperty); set => SetValue(FrameBrushProperty, value); }
    public ICommand? PlaceCommand { get => GetValue(PlaceCommandProperty); set => SetValue(PlaceCommandProperty, value); }
    public ICommand? RemoveCommand { get => GetValue(RemoveCommandProperty); set => SetValue(RemoveCommandProperty, value); }
    public DisplayToggleTray? Tray { get => GetValue(TrayProperty); set => SetValue(TrayProperty, value); }

    static DisplayToggleFilmstrip()
    {
        AffectsRender<DisplayToggleFilmstrip>(DisplaysProperty, StopNumbersProperty, CurrentStopProperty,
            AccentBrushProperty, InkBrushProperty, FrameBrushProperty);
        AffectsMeasure<DisplayToggleFilmstrip>(DisplaysProperty, StopNumbersProperty, IsEffectivelyEnabledProperty);
        FocusableProperty.OverrideDefaultValue<DisplayToggleFilmstrip>(true);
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

    /// <summary>Where everything goes for <paramref name="stopCount"/> frames in a strip <paramref name="width"/>
    /// wide. Frames share one size; its height follows the desktop's shape. <see cref="Scale"/> sizes the
    /// gaps, padding and lines; <see cref="TextScale"/>, which grows more slowly, sizes the text.</summary>
    internal readonly record struct Geometry(IReadOnlyList<Rect> Frames, double CaptionY, double LoopY, double Height,
        double Scale, double TextScale)
    {
        public double Gap => BaseGap * Scale;
        public double FramePad => BaseFramePad * Scale;
    }

    /// <param name="loop">Keep room for the loop under the frames. By default only two or more stops have
    /// one; while the cycle is being arranged, one stop (or the empty frame) loops back into itself.</param>
    internal static Geometry Layout(IReadOnlyList<DisplayInfo> displays, int stopCount, double width, bool? loop = null)
    {
        if (displays.Count == 0 || stopCount == 0) return new Geometry([], 0, 0, 0, 1, 1);
        int n = stopCount;
        bool hasLoop = loop ?? n >= 2;
        // One stop stays at the base size rather than filling the width: a big picture would give the
        // page's least useful state its most space.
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
        double height = hasLoop ? loopY + (4 + LabelHeight) * t : captionY + CaptionHeight * t;
        return new Geometry(frames, captionY, loopY, height, u, t);
    }

    internal static (double W, double H) DesktopSize(IReadOnlyList<DisplayInfo> displays)
    {
        double w = displays.Max(d => d.X + d.Width) - displays.Min(d => d.X);
        double h = displays.Max(d => d.Y + d.Height) - displays.Min(d => d.Y);
        return (Math.Max(1, w), Math.Max(1, h));
    }

    private IReadOnlyList<DisplayInfo> CurrentStops() =>
        Displays is { Count: > 0 } d ? DisplayToggleStops.Resolve(d, StopNumbers, false) : [];

    /// <summary>The cycle can be arranged: enabled, and two or more displays to arrange.</summary>
    private bool Editing => IsEffectivelyEnabled && Displays is { Count: >= 2 };

    /// <summary>Frames to draw: the stops, or while arranging an empty cycle, the one "nothing here yet" frame.</summary>
    private int Slots(int stops) => Editing ? Math.Max(1, stops) : stops;

    /// <remarks>While arranging, the frames are sized as if every possible stop (All displays and each
    /// display) were in the cycle, and only the first few are drawn. So the strip keeps one height as stops
    /// go in and out: otherwise fewer stops meant bigger frames, the tray under the strip jumped up or down
    /// mid-drag, and the page could scroll under the pointer.</remarks>
    private Geometry CurrentLayout(IReadOnlyList<DisplayInfo> displays, int stops, double width)
    {
        if (!Editing) return Layout(displays, stops, width);
        var full = Layout(displays, DisplayToggleTray.Cards(displays).Count, width, loop: true);
        return full with { Frames = full.Frames.Take(Slots(stops)).ToArray() };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        var displays = Displays;
        if (displays is not { Count: > 0 }) return new Size(w, 0);
        return new Size(w, CurrentLayout(displays, CurrentStops().Count, w).Height);
    }

    // ── Arranging: pointer ──────────────────────────────────────────────────────────────────────────

    private const double DragThreshold = 4;
    private int? _pressIndex;          // the frame under the pointer when it went down
    private Point _pressPoint, _pointer;
    private int? _dragStop;            // the stop being dragged, from this strip or (external) from the tray
    private bool _dragFromTray;
    private int? _dropIndex;           // where it would land, among the stops as they are now
    private bool _overTray;
    private int _focusIndex;
    private bool _showFocus;

    /// <summary>The stop being dragged, while a drag is on (for tests and the tray).</summary>
    internal int? DraggingStop => _dragStop;
    internal int? DropIndex => _dropIndex;

    /// <summary>The place among <paramref name="g"/>'s frames that <paramref name="x"/> falls before.</summary>
    private static int DropIndexAt(Geometry g, int stops, double x)
    {
        for (int i = 0; i < stops; i++)
            if (x < g.Frames[i].Center.X) return i;
        return stops;
    }

    /// <summary>Close enough to the strip to drop on it: its own box, a little to either side and above.</summary>
    private bool NearStrip(Point p) => new Rect(Bounds.Size).Inflate(new Thickness(24, 24, 24, 8)).Contains(p);

    private int? FrameAt(Point p)
    {
        var displays = Displays;
        if (displays is not { Count: > 0 }) return null;
        int n = CurrentStops().Count;
        var g = CurrentLayout(displays, n, Bounds.Width);
        for (int i = 0; i < n; i++)
            if (g.Frames[i].Inflate(2).Contains(p)) return i;
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Editing || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _showFocus = false;
        var p = e.GetPosition(this);
        if (FrameAt(p) is not { } i) return;
        _pressIndex = i;
        _focusIndex = i;
        _pressPoint = p;
        Focus();
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressIndex is not { } i || _dragFromTray) return;
        var p = e.GetPosition(this);
        if (_dragStop == null)
        {
            if (Math.Abs(p.X - _pressPoint.X) < DragThreshold && Math.Abs(p.Y - _pressPoint.Y) < DragThreshold) return;
            var stops = CurrentStops();
            if (i >= stops.Count) { _pressIndex = null; return; }
            _dragStop = stops[i].Number;
            Cursor = new Cursor(StandardCursorType.DragMove);
        }
        _pointer = p;
        var tray = Tray;
        var inTray = tray == null ? null : this.TranslatePoint(p, tray);
        _overTray = inTray is { } t && new Rect(tray!.Bounds.Size).Contains(t);
        tray?.SetHot(_overTray);
        // The copy under the pointer is drawn by the tray, which comes after the strip and so paints over
        // it: drawn here, it would vanish under the tray as it was dragged down there.
        if (tray != null && inTray is { } at && Displays is { Count: > 0 } displays
            && CurrentStops().FirstOrDefault(s => s.Number == _dragStop) is { } dragged)
        {
            var g = CurrentLayout(displays, CurrentStops().Count, Bounds.Width);
            tray.ShowGhost(dragged, at, g.Frames[0].Size, g.FramePad, g.TextScale);
        }
        UpdateDrop(_overTray ? null : p);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressIndex == null || _dragFromTray) return;
        if (_dragStop is { } stop)
        {
            if (_overTray) Run(RemoveCommand, stop);
            else if (_dropIndex is { } at) Run(PlaceCommand, new DisplayTogglePlacement(stop, at));
        }
        EndDrag();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_dragFromTray) EndDrag();
    }

    private void EndDrag()
    {
        _pressIndex = null;
        _dragStop = null;
        _dropIndex = null;
        _dragFromTray = false;
        if (_overTray) Tray?.SetHot(false);
        Tray?.HideGhost();
        _overTray = false;
        Cursor = null;
        InvalidateVisual();
    }

    private void UpdateDrop(Point? p)
    {
        int? at = null;
        if (p is { } q && NearStrip(q) && Displays is { Count: > 0 } displays)
        {
            int n = CurrentStops().Count;
            at = DropIndexAt(CurrentLayout(displays, n, Bounds.Width), n, q.X);
        }
        _dropIndex = at;
        InvalidateVisual();
    }

    /// <summary>A card from the tray is being dragged; <paramref name="p"/> is the pointer in this strip's
    /// coordinates. True when it would land on the strip.</summary>
    internal bool DragFromTray(int stop, Point p)
    {
        if (!Editing) return false;
        _dragFromTray = true;
        _dragStop = stop;
        _pressIndex = -1;
        _pointer = p;
        UpdateDrop(p);
        return _dropIndex != null;
    }

    /// <summary>The tray's drag ended: where it would land (null for nowhere). The strip forgets the drag.</summary>
    internal int? EndDragFromTray()
    {
        var at = _dragFromTray ? _dropIndex : null;
        EndDrag();
        return at;
    }

    private static void Run(ICommand? command, object parameter)
    {
        if (command?.CanExecute(parameter) == true) command.Execute(parameter);
    }

    // ── Arranging: keyboard ─────────────────────────────────────────────────────────────────────────

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Editing || e.Handled) return;
        var stops = CurrentStops();
        int n = stops.Count;
        if (n == 0) return;
        _focusIndex = Math.Clamp(_focusIndex, 0, n - 1);
        int i = _focusIndex;
        bool move = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0;
        switch (e.Key)
        {
            case Key.Left when move:
                if (i > 0) { Run(PlaceCommand, new DisplayTogglePlacement(stops[i].Number, i - 1)); _focusIndex = i - 1; }
                break;
            case Key.Right when move:
                // Placing counts the stop's old place, so one step right is two places on.
                if (i < n - 1) { Run(PlaceCommand, new DisplayTogglePlacement(stops[i].Number, i + 2)); _focusIndex = i + 1; }
                break;
            case Key.Left: _focusIndex = Math.Max(0, i - 1); break;
            case Key.Right: _focusIndex = Math.Min(n - 1, i + 1); break;
            case Key.Home: _focusIndex = 0; break;
            case Key.End: _focusIndex = n - 1; break;
            case Key.Delete or Key.Back:
                Run(RemoveCommand, stops[i].Number);
                _focusIndex = Math.Max(0, i - 1);
                break;
            default: return;
        }
        _showFocus = true;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (_pressIndex == null) _showFocus = true;
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _showFocus = false;
        InvalidateVisual();
    }

    // ── Drawing ─────────────────────────────────────────────────────────────────────────────────────

    public override void Render(DrawingContext ctx)
    {
        var displays = Displays;
        if (displays is not { Count: > 0 }) return;
        var stops = CurrentStops();
        var g = CurrentLayout(displays, stops.Count, Bounds.Width);
        if (g.Frames.Count == 0) return;
        double t = g.TextScale;

        var accent = (AccentBrush as ISolidColorBrush)?.Color ?? DiagramDrawing.FallbackAccent;
        var ink = (InkBrush as ISolidColorBrush)?.Color ?? DiagramDrawing.FallbackInk;
        var accentBrush = new SolidColorBrush(accent);
        var frameFill = FrameBrush ?? Brushes.White;
        var frameBorder = new Pen(DiagramDrawing.Neutral(ink, 0x24), 1);
        var line = new Pen(accentBrush, 1.75 * t) { LineCap = PenLineCap.Round };
        double radius = 8 * t;

        // The loop first, so the frames sit on top of where it meets them.
        if (stops.Count >= 2 || Editing) DrawLoop(ctx, g, accent, ink, LoopLabel(stops));

        if (stops.Count == 0)
        {
            DrawEmptyFrame(ctx, g.Frames[0], g, accent, ink, frameFill);
            return;
        }

        for (int i = 0; i < stops.Count; i++)
        {
            var frame = g.Frames[i];
            var stop = stops[i];
            bool isNow = CurrentStop == stop.Number;
            bool lifted = _dragStop == stop.Number && !_dragFromTray;

            using (ctx.PushOpacity(lifted ? 0.35 : 1))
            {
                if (isNow)
                    ctx.DrawRectangle(frameFill, new Pen(accentBrush, 2), new RoundedRect(frame, radius), Glow(accent, t));
                else
                    ctx.DrawRectangle(frameFill, frameBorder, new RoundedRect(frame, radius));

                DrawDesktop(ctx, displays, stop, frame.Deflate(g.FramePad), accent, ink, t);
            }

            if (_showFocus && IsFocused && i == _focusIndex)
                ctx.DrawRectangle(null, new Pen(accentBrush, 2) { DashStyle = new DashStyle([2, 2], 0) },
                    new RoundedRect(frame.Inflate(4), radius + 3));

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

        if (_dropIndex is { } at && _dragStop != null) DrawDropMark(ctx, g, stops.Count, at, accentBrush);
        if (_dragStop is { } dragged && !_dragFromTray && Tray == null)
            DrawGhost(ctx, displays, dragged, g, accent, ink, frameFill);
    }

    private string LoopLabel(IReadOnlyList<DisplayInfo> stops) => stops.Count switch
    {
        0 => "the shortcut has nowhere to go yet",
        1 => "then back to the same stop",
        _ => "then back to the start",
    };

    /// <summary>The dashed frame that stands for an empty cycle, lit up while something is dragged over it.</summary>
    private void DrawEmptyFrame(DrawingContext ctx, Rect frame, Geometry g, Color accent, Color ink, IBrush fill)
    {
        double t = g.TextScale;
        bool hot = _dropIndex != null && _dragStop != null;
        var pen = new Pen(hot ? new SolidColorBrush(accent) : DiagramDrawing.Neutral(ink, 0x55), 1.5)
            { DashStyle = new DashStyle([4, 3], 0) };
        var back = hot ? new SolidColorBrush(accent, 0.10) : fill;
        ctx.DrawRectangle(back, pen, new RoundedRect(frame, 8 * t));
        var title = DiagramDrawing.Text("nothing here yet", 12 * t, DiagramDrawing.Neutral(ink, 0xD0));
        title.SetFontWeight(FontWeight.SemiBold);
        var hint = DiagramDrawing.Text("drag a display in", 10.5 * t, DiagramDrawing.Neutral(ink, 0xA6));
        double y = frame.Center.Y - (title.Height + hint.Height) / 2;
        ctx.DrawText(title, new Point(frame.Center.X - title.Width / 2, y));
        ctx.DrawText(hint, new Point(frame.Center.X - hint.Width / 2, y + title.Height));
        var caption = DiagramDrawing.Text("empty", 11.5 * t, DiagramDrawing.Neutral(ink, 0xA6));
        caption.SetFontStyle(FontStyle.Italic);
        ctx.DrawText(caption, new Point(frame.Center.X - caption.Width / 2, g.CaptionY));
    }

    /// <summary>An upright accent bar in the gap where a dragged stop would land.</summary>
    private static void DrawDropMark(DrawingContext ctx, Geometry g, int stops, int at, IBrush accent)
    {
        if (stops == 0) return; // the empty frame lights up instead
        var f = g.Frames;
        double x = at == 0 ? f[0].Left - g.Gap / 2
            : at >= stops ? f[stops - 1].Right + g.Gap / 2
            : (f[at - 1].Right + f[at].Left) / 2;
        double w = 3 * g.TextScale;
        ctx.DrawRectangle(accent, null, new RoundedRect(new Rect(x - w / 2, f[0].Top - 4, w, f[0].Height + 8), w / 2));
    }

    /// <summary>A see-through copy of the dragged frame under the pointer.</summary>
    private void DrawGhost(DrawingContext ctx, IReadOnlyList<DisplayInfo> displays, int stop, Geometry g, Color accent,
        Color ink, IBrush fill)
    {
        var stopInfo = CurrentStops().FirstOrDefault(s => s.Number == stop);
        if (stopInfo == null) return;
        var size = g.Frames[0].Size;
        var r = new Rect(_pointer.X - size.Width / 2, _pointer.Y - size.Height / 2, size.Width, size.Height);
        using (ctx.PushOpacity(0.8))
        {
            ctx.DrawRectangle(fill, new Pen(new SolidColorBrush(accent), 1.5), new RoundedRect(r, 8 * g.TextScale));
            DrawDesktop(ctx, displays, stopInfo, r.Deflate(g.FramePad), accent, ink, g.TextScale);
        }
    }

    private static BoxShadows Glow(Color accent, double t) => new(new BoxShadow
    {
        Blur = 14 * t,
        Spread = 1,
        Color = Color.FromArgb(0x73, accent.R, accent.G, accent.B),
    });

    /// <summary>The miniature desktop in one frame, with <paramref name="stop"/>'s area lit.</summary>
    internal static void DrawDesktop(DrawingContext ctx, IReadOnlyList<DisplayInfo> displays, DisplayInfo stop,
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
    /// into the first frame's left side — "and then round again". With one frame it is the same frame.</summary>
    private static void DrawLoop(DrawingContext ctx, Geometry g, Color accent, Color ink, string text)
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

        var label = DiagramDrawing.Text(text, 10.5 * t, DiagramDrawing.Neutral(ink, 0xA6));
        double cx = (first.Left + last.Right) / 2;
        ctx.DrawText(label, new Point(Math.Max(0, cx - label.Width / 2), yl + 4 * t));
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
