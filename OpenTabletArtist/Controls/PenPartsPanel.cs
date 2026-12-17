using Avalonia;
using Avalonia.Controls;

namespace OpenTabletArtist.Controls;

/// <summary>
/// Lays the pen's parts out under its picture: its two ends, or its barrel buttons, in columns, or one under
/// another when the page is too narrow. The decision is <see cref="PenDiagramGeometry.Layout"/>, which the picture
/// reads too, so a line always ends above its part.
/// </summary>
public sealed class PenPartsPanel : Panel
{
    public static readonly StyledProperty<PenPartsShown> ShownProperty =
        AvaloniaProperty.Register<PenPartsPanel, PenPartsShown>(nameof(Shown), inherits: true);

    /// <summary>Which parts these are. Inherited, so the page sets it once for the picture and this panel, and the two
    /// can't disagree about where a column is.</summary>
    public PenPartsShown Shown { get => GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    static PenPartsPanel() => AffectsMeasure<PenPartsPanel>(ShownProperty);

    private List<Control> Parts() => Children.Where(c => c.IsVisible).ToList();

    private PenDiagramGeometry.PartsLayout Plan(double width, int parts) => PenDiagramGeometry.Layout(width, Shown, parts);

    protected override Size MeasureOverride(Size availableSize)
    {
        var parts = Parts();
        double width = double.IsInfinity(availableSize.Width) ? PenDiagramGeometry.NaturalWidth : availableSize.Width;
        if (parts.Count == 0) return new Size(width, 0);

        var layout = Plan(width, parts.Count);
        for (int i = 0; i < layout.Columns.Count; i++)
            parts[i].Measure(new Size(layout.Columns[i].Width, double.PositiveInfinity));

        return new Size(width, layout.IsSideBySide
            ? parts.Max(p => p.DesiredSize.Height)
            : parts.Sum(p => p.DesiredSize.Height) + (parts.Count - 1) * PenDiagramGeometry.StackGap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var parts = Parts();
        if (parts.Count == 0) return finalSize;

        var layout = Plan(finalSize.Width, parts.Count);
        double y = 0;
        for (int i = 0; i < layout.Columns.Count; i++)
        {
            var column = layout.Columns[i];
            parts[i].Arrange(new Rect(column.X, y, column.Width, parts[i].DesiredSize.Height));
            if (!layout.IsSideBySide) y += parts[i].DesiredSize.Height + PenDiagramGeometry.StackGap;
        }
        return finalSize;
    }
}
