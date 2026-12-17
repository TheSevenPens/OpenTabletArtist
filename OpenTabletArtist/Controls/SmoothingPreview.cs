using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Controls;

/// <summary>
/// What position smoothing does to a line: each stroke twice, where the pen went and where the smoothed line goes.
/// The strokes are kept as the pen's own points and smoothed here, with the code the driver's filter runs
/// (<see cref="PenDynamicsProcessor"/>), so moving the slider redraws a stroke that is already there.
///
/// Until there is a stroke of the user's it shows a wobbly one of its own, so the slider has something to act on
/// before anyone picks up the pen.
/// </summary>
public sealed class SmoothingPreview : Control
{
    /// <summary>Points kept, over all strokes. The oldest strokes go first: a stroke is redrawn whole when the slider
    /// moves, so they can't be kept for ever.</summary>
    internal const int MaxPoints = 20_000;

    // The pen travels this far (DIPs) between two reports of the sample stroke: an ordinary stroke on a tablet that
    // sends a couple of hundred reports a second. The smoothing works per report, so this decides how much it lags.
    private const double SampleStep = 2.5;

    private sealed class Stroke
    {
        public readonly List<Point> Points = [];
        public Geometry? Raw, Smoothed;
    }

    private static readonly IBrush Paper = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF0)).ToImmutable();
    private static readonly IPen PenLine =
        new Pen(new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), 1.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round).ToImmutable();

    public static readonly StyledProperty<double> AmountProperty =
        AvaloniaProperty.Register<SmoothingPreview, double>(nameof(Amount));

    /// <summary>The slider's amount, 0 for none.</summary>
    public double Amount { get => GetValue(AmountProperty); set => SetValue(AmountProperty, value); }

    public static readonly StyledProperty<IBrush?> SmoothedBrushProperty =
        AvaloniaProperty.Register<SmoothingPreview, IBrush?>(nameof(SmoothedBrush));

    public IBrush? SmoothedBrush { get => GetValue(SmoothedBrushProperty); set => SetValue(SmoothedBrushProperty, value); }

    public static readonly DirectProperty<SmoothingPreview, bool> HasStrokesProperty =
        AvaloniaProperty.RegisterDirect<SmoothingPreview, bool>(nameof(HasStrokes), o => o.HasStrokes);

    private bool _hasStrokes;

    /// <summary>Something has been drawn, so there is something to clear and the sample stroke is gone.</summary>
    public bool HasStrokes { get => _hasStrokes; private set => SetAndRaise(HasStrokesProperty, ref _hasStrokes, value); }

    private readonly List<Stroke> _strokes = [];
    private Stroke? _current, _sample;
    private Size _sampleSize;

    static SmoothingPreview()
    {
        AffectsRender<SmoothingPreview>(AmountProperty, SmoothedBrushProperty);
        ClipToBoundsProperty.OverrideDefaultValue<SmoothingPreview>(true);
    }

    /// <summary>The pen's points, stroke by stroke.</summary>
    internal IReadOnlyList<IReadOnlyList<Point>> Strokes => _strokes.Select(s => (IReadOnlyList<Point>)s.Points).ToList();

    /// <summary>The pen is down at this place (DIPs from the top left).</summary>
    public void AddPoint(Point at)
    {
        if (_current == null) _strokes.Add(_current = new Stroke());
        _current.Points.Add(at);
        _current.Raw = _current.Smoothed = null;

        // The stroke being drawn stays, however long it gets.
        while (_strokes.Count > 1 && _strokes.Sum(s => s.Points.Count) > MaxPoints) _strokes.RemoveAt(0);
        HasStrokes = true;
        InvalidateVisual();
    }

    /// <summary>The pen lifted, or left the canvas.</summary>
    public void EndStroke() => _current = null;

    /// <summary>Back to the sample stroke.</summary>
    public void Clear()
    {
        _strokes.Clear();
        _current = null;
        HasStrokes = false;
        InvalidateVisual();
    }

    /// <summary>Where the smoothed line goes for a stroke of these points: the filter's own processing, started fresh
    /// as it is at every stroke.</summary>
    internal static IReadOnlyList<Point> Smooth(IReadOnlyList<Point> points, double amount)
    {
        var processor = new PenDynamicsProcessor { Settings = PenDynamicsSettings.Default with { PositionSmoothing = amount } };
        return points.Select(p => processor.ProcessPosition(p.X, p.Y)).Select(p => new Point(p.X, p.Y)).ToList();
    }

    /// <summary>A wave across the canvas, drawn by an unsteady hand. The wobble is sums of sines, not random, so it is
    /// the same line every time.</summary>
    internal static IReadOnlyList<Point> SampleStroke(Size size)
    {
        double left = size.Width * 0.08, width = size.Width * 0.84, height = size.Height * 0.28;
        Point Wave(double t) => new(left + width * t, size.Height / 2 - height * Math.Sin(t * 3 * Math.PI));

        // Evenly spaced along the wave, as a pen moving at a steady speed is.
        var points = new List<Point>();
        double since = SampleStep;
        var last = Wave(0);
        for (int i = 0; i <= 8000; i++)
        {
            var at = Wave(i / 8000.0);
            since += Point.Distance(last, at);
            last = at;
            if (since < SampleStep) continue;
            since -= SampleStep;
            int n = points.Count;
            points.Add(at + new Vector(
                1.3 * Math.Sin(n * 0.71) + 0.9 * Math.Sin(n * 1.13 + 2),
                1.8 * Math.Sin(n * 0.53 + 1) + 1.3 * Math.Sin(n * 0.97)));
        }
        return points;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != AmountProperty) return;
        foreach (var stroke in _strokes) stroke.Smoothed = null;
        if (_sample != null) _sample.Smoothed = null;
    }

    // The pen draws here through the driver's reports; the press itself must not scroll the page under it.
    protected override void OnPointerPressed(PointerPressedEventArgs e) => e.Handled = true;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Paper, new Rect(Bounds.Size));
        var smoothed = new Pen(SmoothedBrush, 4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        IReadOnlyList<Stroke> shown = HasStrokes ? _strokes : [Sample()];
        foreach (var stroke in shown)
            context.DrawGeometry(null, smoothed, stroke.Smoothed ??= Line(Smooth(stroke.Points, Amount)));
        // The pen's own line on top and thin, so both can be seen where they run together.
        foreach (var stroke in shown)
            context.DrawGeometry(null, PenLine, stroke.Raw ??= Line(stroke.Points));
    }

    private Stroke Sample()
    {
        if (_sample != null && _sampleSize == Bounds.Size) return _sample;
        _sampleSize = Bounds.Size;
        _sample = new Stroke();
        _sample.Points.AddRange(SampleStroke(Bounds.Size));
        return _sample;
    }

    private static Geometry Line(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        if (points.Count == 0) return geometry;
        g.BeginFigure(points[0], isFilled: false);
        // A tap is one point: a line to itself, which the round ends make a dot.
        foreach (var p in points.Skip(points.Count > 1 ? 1 : 0)) g.LineTo(p);
        g.EndFigure(false);
        return geometry;
    }
}
