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
/// The tray under the display toggle's filmstrip: one card per display that isn't in the cycle yet,
/// drawn as the same miniature desktop the strip uses.
/// </summary>
/// <remarks>
/// Pressing a card (or Enter/Space on it) adds it to the end of the cycle, and it leaves the tray. With
/// <see cref="ShowUsed"/> on, every card stays: one in the cycle is dimmed, with a dashed edge and its place
/// ("in the cycle · 2nd"), and pressing it takes it out. That is off because the same displays drawn twice made
/// the page hard to take in. Dragging one up onto the <see cref="Strip"/> drops it in between the
/// frames there, or moves it if it is in already; a frame dragged down here is taken out (the strip asks
/// <see cref="SetHot"/> to show it would be). Left/Right moves between cards.
/// </remarks>
public sealed class DisplayToggleTray : Control
{
    public static readonly StyledProperty<IReadOnlyList<DisplayInfo>?> DisplaysProperty =
        AvaloniaProperty.Register<DisplayToggleTray, IReadOnlyList<DisplayInfo>?>(nameof(Displays));
    public static readonly StyledProperty<IReadOnlyList<int>?> StopNumbersProperty =
        AvaloniaProperty.Register<DisplayToggleTray, IReadOnlyList<int>?>(nameof(StopNumbers));
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<DisplayToggleTray, IBrush?>(nameof(AccentBrush));
    public static readonly StyledProperty<IBrush?> InkBrushProperty =
        AvaloniaProperty.Register<DisplayToggleTray, IBrush?>(nameof(InkBrush));
    public static readonly StyledProperty<IBrush?> FrameBrushProperty =
        AvaloniaProperty.Register<DisplayToggleTray, IBrush?>(nameof(FrameBrush));
    /// <summary>Run with a card's number when it is pressed: in the cycle it comes out, otherwise it goes on the end.</summary>
    public static readonly StyledProperty<ICommand?> ToggleCommandProperty =
        AvaloniaProperty.Register<DisplayToggleTray, ICommand?>(nameof(ToggleCommand));
    /// <summary>Run with a <see cref="DisplayTogglePlacement"/> when a card is dropped on the strip.</summary>
    public static readonly StyledProperty<ICommand?> PlaceCommandProperty =
        AvaloniaProperty.Register<DisplayToggleTray, ICommand?>(nameof(PlaceCommand));
    public static readonly StyledProperty<DisplayToggleFilmstrip?> StripProperty =
        AvaloniaProperty.Register<DisplayToggleTray, DisplayToggleFilmstrip?>(nameof(Strip));
    /// <summary>Keep a dimmed card for each display that is in the cycle. Off; see the remarks.</summary>
    public static readonly StyledProperty<bool> ShowUsedProperty =
        AvaloniaProperty.Register<DisplayToggleTray, bool>(nameof(ShowUsed));

    public bool ShowUsed { get => GetValue(ShowUsedProperty); set => SetValue(ShowUsedProperty, value); }
    public IReadOnlyList<DisplayInfo>? Displays { get => GetValue(DisplaysProperty); set => SetValue(DisplaysProperty, value); }
    public IReadOnlyList<int>? StopNumbers { get => GetValue(StopNumbersProperty); set => SetValue(StopNumbersProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public IBrush? InkBrush { get => GetValue(InkBrushProperty); set => SetValue(InkBrushProperty, value); }
    public IBrush? FrameBrush { get => GetValue(FrameBrushProperty); set => SetValue(FrameBrushProperty, value); }
    public ICommand? ToggleCommand { get => GetValue(ToggleCommandProperty); set => SetValue(ToggleCommandProperty, value); }
    public ICommand? PlaceCommand { get => GetValue(PlaceCommandProperty); set => SetValue(PlaceCommandProperty, value); }
    public DisplayToggleFilmstrip? Strip { get => GetValue(StripProperty); set => SetValue(StripProperty, value); }

    static DisplayToggleTray()
    {
        AffectsRender<DisplayToggleTray>(DisplaysProperty, StopNumbersProperty, AccentBrushProperty, InkBrushProperty,
            FrameBrushProperty, ShowUsedProperty);
        AffectsMeasure<DisplayToggleTray>(DisplaysProperty, ShowUsedProperty);
        FocusableProperty.OverrideDefaultValue<DisplayToggleTray>(true);
    }

    // ── Layout ──────────────────────────────────────────────────────────────────────────────────────

    internal const double CardWidth = 168, Gap = 14, Pad = 12, CardPad = 8;
    private const double MaxMiniHeight = 96, LineHeight = 16;

    private static double MiniHeight(IReadOnlyList<DisplayInfo> displays)
    {
        var (dw, dh) = DisplayToggleFilmstrip.DesktopSize(displays);
        return Math.Min(MaxMiniHeight, (CardWidth - 2 * CardPad) * dh / dw);
    }

    /// <param name="status">Room for a third line, "in the cycle", under the name and the monitor.</param>
    private static double CardHeight(IReadOnlyList<DisplayInfo> displays, bool status) =>
        CardPad + MiniHeight(displays) + 6 + (status ? 3 : 2) * LineHeight + CardPad;

    /// <summary>The displays with a card, left to right.</summary>
    internal IReadOnlyList<DisplayInfo> Cards =>
        Displays is not { } displays ? []
        : ShowUsed ? displays
        : StopNumbers is not { } stops ? []     // null: each display is in the cycle
        : displays.Where(d => !stops.Contains(d.Number)).ToList();

    /// <summary>A box for each display's card: left to right, wrapping onto more rows when the tray is narrow. The
    /// cards take the first ones; the tray keeps room for them all, so it has one height as cards come and go.</summary>
    internal static IReadOnlyList<Rect> CardRects(IReadOnlyList<DisplayInfo> displays, double width, bool status = false)
    {
        double h = CardHeight(displays, status);
        int perRow = Math.Max(1, (int)((width - 2 * Pad + Gap) / (CardWidth + Gap)));
        var rects = new Rect[displays.Count];
        for (int i = 0; i < displays.Count; i++)
            rects[i] = new Rect(Pad + i % perRow * (CardWidth + Gap), Pad + i / perRow * (h + Gap), CardWidth, h);
        return rects;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        if (Displays is not { Count: > 0 } displays) return new Size(w, 0);
        var rects = CardRects(displays, w, ShowUsed);
        return new Size(w, rects.Max(r => r.Bottom) + Pad);
    }

    // ── Pointer and keyboard ────────────────────────────────────────────────────────────────────────

    private const double DragThreshold = 4;
    private int? _pressIndex;
    private Point _pressPoint, _pointer;
    private bool _dragging, _overStrip, _hot, _showFocus;
    private int _focusIndex;

    /// <summary>Lit while a frame from the strip is held over the tray: dropping it takes it out.</summary>
    internal void SetHot(bool hot)
    {
        if (_hot == hot) return;
        _hot = hot;
        InvalidateVisual();
    }

    // A frame being dragged out of the strip: the strip hands its copy to the tray to draw, so it stays on
    // top on its way down here (see DisplayToggleFilmstrip.OnPointerMoved).
    private DisplayInfo? _ghostStop;
    private Rect _ghostRect;
    private double _ghostPad, _ghostScale;

    internal void ShowGhost(DisplayInfo stop, Point center, Size size, double pad, double textScale)
    {
        _ghostStop = stop;
        _ghostRect = new Rect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);
        _ghostPad = pad;
        _ghostScale = textScale;
        InvalidateVisual();
    }

    internal void HideGhost()
    {
        if (_ghostStop == null) return;
        _ghostStop = null;
        InvalidateVisual();
    }

    private int? CardAt(Point p)
    {
        if (Displays is not { Count: > 0 } displays) return null;
        var rects = CardRects(displays, Bounds.Width, ShowUsed);
        for (int i = 0; i < Cards.Count; i++)
            if (rects[i].Contains(p)) return i;
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEffectivelyEnabled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        if (CardAt(p) is not { } i) return;
        _showFocus = false;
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
        if (_pressIndex is not { } i || Cards is not { } cards || i >= cards.Count) return;
        var p = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(p.X - _pressPoint.X) < DragThreshold && Math.Abs(p.Y - _pressPoint.Y) < DragThreshold) return;
            _dragging = true;
            Cursor = new Cursor(StandardCursorType.DragMove);
        }
        _pointer = p;
        var strip = Strip;
        _overStrip = strip != null && this.TranslatePoint(p, strip) is { } s
            && strip.DragFromTray(cards[i].Number, s);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressIndex is not { } i || Cards is not { } cards || i >= cards.Count) return;
        int stop = cards[i].Number;
        if (_dragging)
        {
            if (Strip?.EndDragFromTray() is { } at)
                Run(PlaceCommand, new DisplayTogglePlacement(stop, at));
        }
        else Run(ToggleCommand, stop);
        EndDrag();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging) Strip?.EndDragFromTray();
        EndDrag();
    }

    private void EndDrag()
    {
        _pressIndex = null;
        _dragging = false;
        _overStrip = false;
        Cursor = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Cards is not { Count: > 0 } cards) return;
        int n = cards.Count;
        _focusIndex = Math.Clamp(_focusIndex, 0, n - 1);
        switch (e.Key)
        {
            case Key.Left: _focusIndex = Math.Max(0, _focusIndex - 1); break;
            case Key.Right: _focusIndex = Math.Min(n - 1, _focusIndex + 1); break;
            case Key.Home: _focusIndex = 0; break;
            case Key.End: _focusIndex = n - 1; break;
            case Key.Enter or Key.Space: Run(ToggleCommand, cards[_focusIndex].Number); break;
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

    private static void Run(ICommand? command, object parameter)
    {
        if (command?.CanExecute(parameter) == true) command.Execute(parameter);
    }

    // ── Drawing ─────────────────────────────────────────────────────────────────────────────────────

    private static string Ordinal(int i) => (i + 1) switch { 1 => "1st", 2 => "2nd", 3 => "3rd", var k => $"{k}th" };

    public override void Render(DrawingContext ctx)
    {
        if (Displays is not { Count: > 0 } displays) return;
        var accent = (AccentBrush as ISolidColorBrush)?.Color ?? DiagramDrawing.FallbackAccent;
        var ink = (InkBrush as ISolidColorBrush)?.Color ?? DiagramDrawing.FallbackInk;
        var accentBrush = new SolidColorBrush(accent);
        var fill = FrameBrush ?? Brushes.White;
        var rects = CardRects(displays, Bounds.Width, ShowUsed);
        var cards = Cards;
        int focus = Math.Clamp(_focusIndex, 0, Math.Max(0, cards.Count - 1)); // the one it was on may have gone up
        var stops = StopNumbers?.ToList() ?? displays.Select(d => d.Number).ToList();

        // The tray itself: a faint accent well; dashed and brighter while a frame is held over it.
        var well = new Rect(0, 0, Bounds.Width, rects.Max(r => r.Bottom) + Pad);
        ctx.DrawRectangle(new SolidColorBrush(accent, _hot ? 0.12 : 0.05),
            _hot ? new Pen(accentBrush, 1.5) { DashStyle = new DashStyle([4, 3], 0) }
                 : new Pen(new SolidColorBrush(accent, 0.18), 1),
            new RoundedRect(well, 10));

        if (cards.Count == 0)
        {
            var empty = DiagramDrawing.Text("Every display is in the cycle.", 12, DiagramDrawing.Neutral(ink, 0xA6));
            ctx.DrawText(empty, new Point(well.Center.X - empty.Width / 2, well.Center.Y - empty.Height / 2));
            if (_showFocus && IsFocused)
                ctx.DrawRectangle(null, new Pen(accentBrush, 2) { DashStyle = new DashStyle([2, 2], 0) },
                    new RoundedRect(well.Deflate(4), 7));
        }

        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var r = rects[i];
            int pos = stops.IndexOf(card.Number);
            bool used = pos >= 0;
            bool lifted = _dragging && _pressIndex == i;

            using (ctx.PushOpacity(lifted ? 0.35 : used ? 0.55 : 1))
            {
                var border = used
                    ? new Pen(new SolidColorBrush(accent, 0.6), 1) { DashStyle = new DashStyle([4, 3], 0) }
                    : new Pen(DiagramDrawing.Neutral(ink, 0x28), 1);
                ctx.DrawRectangle(used ? new SolidColorBrush(accent, 0.04) : fill, border, new RoundedRect(r, 8));
                DrawCardBody(ctx, displays, card, r, accent, ink);
            }
            if (used)
            {
                var status = DiagramDrawing.Text($"in the cycle · {Ordinal(pos)}", 11, accentBrush);
                status.SetFontWeight(FontWeight.SemiBold);
                ctx.DrawText(status, new Point(r.X + CardPad, r.Bottom - CardPad - LineHeight));
            }
            if (_showFocus && IsFocused && i == focus)
                ctx.DrawRectangle(null, new Pen(accentBrush, 2) { DashStyle = new DashStyle([2, 2], 0) },
                    new RoundedRect(r.Inflate(4), 11));
        }

        if (_ghostStop is { } frame)
            using (ctx.PushOpacity(0.8))
            {
                ctx.DrawRectangle(fill, new Pen(accentBrush, 1.5), new RoundedRect(_ghostRect, 8 * _ghostScale));
                DisplayToggleFilmstrip.DrawDesktop(ctx, displays, frame, _ghostRect.Deflate(_ghostPad), accent, ink, _ghostScale);
            }

        // The card being dragged follows the pointer, out of the tray and up over the strip.
        if (_dragging && _pressIndex is { } held && held < cards.Count)
        {
            var r = rects[held];
            var ghost = new Rect(_pointer.X - r.Width / 2, _pointer.Y - r.Height / 2, r.Width, r.Height);
            using (ctx.PushOpacity(_overStrip ? 0.85 : 0.6))
            {
                ctx.DrawRectangle(fill, new Pen(accentBrush, 1.5), new RoundedRect(ghost, 8));
                DrawCardBody(ctx, displays, cards[held], ghost, accent, ink);
            }
        }
    }

    private static void DrawCardBody(DrawingContext ctx, IReadOnlyList<DisplayInfo> displays, DisplayInfo card, Rect r,
        Color accent, Color ink)
    {
        double mh = MiniHeight(displays);
        var mini = new Rect(r.X + CardPad, r.Y + CardPad, r.Width - 2 * CardPad, mh);
        DisplayToggleFilmstrip.DrawDesktop(ctx, displays, card, mini, accent, ink, 1);

        double y = mini.Bottom + 6;
        var name = DiagramDrawing.Text(DisplayToggleStops.StopName(card), 12, DiagramDrawing.Neutral(ink, 0xF0));
        name.SetFontWeight(FontWeight.SemiBold);
        ctx.DrawText(name, new Point(r.X + CardPad, y));

        var detail = DiagramDrawing.Text(Detail(card), 11, DiagramDrawing.Neutral(ink, 0xA6));
        detail.MaxTextWidth = r.Width - 2 * CardPad;
        detail.MaxLineCount = 1;
        detail.Trimming = TextTrimming.CharacterEllipsis;
        ctx.DrawText(detail, new Point(r.X + CardPad, y + LineHeight));
    }

    /// <summary>The line under a card's name: the monitor.</summary>
    private static string Detail(DisplayInfo card)
    {
        var name = string.IsNullOrWhiteSpace(card.Name) ? $"{card.Width} × {card.Height}" : card.Name;
        return card.IsPrimary ? $"{name} · primary" : name;
    }
}
