namespace OpenTabletArtist.Controls;

/// <summary>How the pen's parts are laid out under its picture.</summary>
public enum PartsArrangement
{
    /// <summary>One under another, with no lines: a line to a part three screens down would only get in the way.</summary>
    Stacked,
    /// <summary>Side by side in equal columns, each part's choices one under another because the column is too narrow
    /// for them in a row.</summary>
    Compact,
    /// <summary>Side by side with each part's choices in a row.</summary>
    Wide,
}

/// <summary>
/// The numbers behind the pen page's picture and the parts under it: where each barrel button sits on the drawn pen,
/// where each part's column sits across the page, and the elbow lines that join one to the other. Pure arithmetic, no
/// drawing, so the rules that make the picture readable can be tested: the lines never cross, every column is wide
/// enough for its choices, and a window too narrow for the columns stacks them and drops the lines.
/// </summary>
/// <remarks>The parts are the tip, the barrel buttons from the tip up, and the eraser: their order along the pen.</remarks>
public static class PenDiagramGeometry
{
    public readonly record struct Point2(double X, double Y);

    /// <summary>The elbow line for one part: down from it, along, and down to the top of its column.</summary>
    /// <param name="Part">Which part, counting from the tip, which is 0.</param>
    public sealed record Connector(int Part, IReadOnlyList<Point2> Points);

    public readonly record struct Column(double X, double Width);

    /// <param name="Columns">One per part, left to right. All at 0 when stacked.</param>
    public sealed record PartsLayout(PartsArrangement Arrangement, IReadOnlyList<Column> Columns)
    {
        public bool IsSideBySide => Arrangement != PartsArrangement.Stacked;
    }

    /// <summary>Width of the pen as drawn at its natural size (nib to the end of the eraser cap).</summary>
    public const double NaturalWidth = 606;

    /// <summary>Height of the picture when it carries connectors; without them only the pen is drawn.</summary>
    public const double HeightWithConnectors = 140;
    public const double HeightPenOnly = 62;

    /// <summary>Where the pen is drawn: the tip's end, its length to the eraser's end, and the centre line it lies on.
    /// The outline itself is <see cref="PenArtwork"/>; at this length it is about 55 thick at the nib's swell.</summary>
    /// <remarks>
    /// Three quarters of what it was (#1047): at 806 long and 73 thick the pen was the largest thing on the tab, and
    /// larger than the parts it labels. Only the pen shrank. The buttons keep their size, because they are what is
    /// pointed at and read (a number inside each), and everything that places them follows the pen's new proportions.
    /// </remarks>
    public const double PenLeft = 2, PenLength = 604, PenCenterY = 30;

    /// <summary>Where the buttons sit on the pen: the first is nearest the tip, each next one further along.</summary>
    public const double FirstButtonX = 190, ButtonPitch = 66, ButtonWidth = 44, ButtonHeight = 20;
    public const double ButtonTopY = 20, ButtonBottomY = 40;

    /// <summary>Where the lines end, just above the headings.</summary>
    public const double ConnectorEndY = 130;
    // The first level sits below the pen's body (it reaches about y = 58 under the buttons), so a run across never
    // goes through the pen. There are up to four lines that run across: three buttons and the eraser.
    private const double LevelTop = 74, LevelStep = 14, SameColumn = 0.5;

    /// <summary>How far in from its column's left edge a line ends: above the first letter of the heading. The tip's
    /// line needs no such inset: the nib is already above its heading, so that line drops straight down.</summary>
    public const double HeadingInset = 6;

    /// <summary>How far below the tip and the eraser their lines start. They point at the ends rather than touching
    /// them, so the ends read as what is being shown, not as where a wire is attached.</summary>
    public const double EndGap = 8;

    /// <summary>The tip and the eraser have two choices each, so their columns are narrower than a button's three.</summary>
    public const double EndColumnWidth = 200;
    /// <summary>The narrowest and widest a button's column is with its choices in a row. The longest set is
    /// "Default action", "Shortcut or mouse click" and "Disabled".</summary>
    public const double MinButtonWidth = 370, MaxButtonWidth = 420;
    /// <summary>The narrowest and widest an equal column is with its choices one under another.</summary>
    public const double MinCompactWidth = 172, MaxCompactWidth = 260;
    public const double WideGap = 24, CompactGap = 16;
    /// <summary>Narrower than this the pen itself is shrunk to fit, and lines drawn to the full-size pen would miss
    /// it.</summary>
    public const double MinSideBySideWidth = NaturalWidth + 8;
    /// <summary>Between parts that are stacked.</summary>
    public const double StackGap = 28;

    public static double ButtonCenterX(int number) => FirstButtonX + ButtonPitch * (number - 1);

    /// <summary>The columns for a pen with this many barrel buttons, in a page this wide.</summary>
    public static PartsLayout Layout(double width, int buttonCount)
    {
        int buttons = Math.Max(buttonCount, 0), parts = buttons + 2;
        if (width < MinSideBySideWidth) return Stacked(width, parts);

        double forButtons = buttons == 0 ? 0
            : (width - 2 * EndColumnWidth - (parts - 1) * WideGap) / buttons;
        if (buttons == 0 ? width >= 2 * EndColumnWidth + WideGap : forButtons >= MinButtonWidth)
        {
            // With no buttons between them, the two ends take half the page each, so the eraser's column is near the
            // eraser and not up against the tip's.
            if (buttons == 0)
            {
                double half = (width - WideGap) / 2;
                return new(PartsArrangement.Wide, [new(0, half), new(half + WideGap, half)]);
            }
            double button = Math.Min(forButtons, MaxButtonWidth);
            var columns = new List<Column> { new(0, EndColumnWidth) };
            for (int i = 0; i < buttons; i++)
                columns.Add(new(EndColumnWidth + WideGap + i * (button + WideGap), button));
            columns.Add(new(EndColumnWidth + WideGap + buttons * (button + WideGap), EndColumnWidth));
            return new(PartsArrangement.Wide, columns);
        }

        double equal = (width - (parts - 1) * CompactGap) / parts;
        if (equal >= MinCompactWidth)
        {
            equal = Math.Min(equal, MaxCompactWidth);
            return new(PartsArrangement.Compact,
                Enumerable.Range(0, parts).Select(i => new Column(i * (equal + CompactGap), equal)).ToList());
        }

        return Stacked(width, parts);
    }

    private static PartsLayout Stacked(double width, int parts) =>
        new(PartsArrangement.Stacked, Enumerable.Repeat(new Column(0, Math.Max(width, 0)), parts).ToList());

    /// <summary>Where the tip's and the eraser's lines start: under the middle of the nib (not the cone) and of the
    /// eraser, <see cref="EndGap"/> below the widest part of each, so the gap is at least that all along the end.</summary>
    public static Point2 TipPoint => Under(PenArtwork.Nib(PenLength));
    public static Point2 EraserPoint => Under(PenArtwork.Eraser(PenLength));

    private static Point2 Under(PenArtwork.EndSpan end) => new(PenLeft + end.Middle, PenCenterY + end.HalfWidth + EndGap);

    /// <summary>
    /// The lines from each part to its column, or none when the parts are stacked. A line that heads right turns at a
    /// level that gets higher the further along the pen its part is; one that heads left turns at a level that gets
    /// lower. That ordering is what keeps them from crossing, because the parts come along the pen in the same order
    /// as the columns across the page.
    /// </summary>
    public static IReadOnlyList<Connector> Connectors(double width, int buttonCount)
    {
        var layout = Layout(width, buttonCount);
        if (!layout.IsSideBySide) return [];

        int last = layout.Columns.Count - 1;
        var heads = layout.Columns.Select((column, part) =>
        {
            var from = part == 0 ? TipPoint
                : part == last ? EraserPoint
                : new Point2(ButtonCenterX(part), ButtonBottomY);
            return (Part: part, From: from, To: part == 0 ? from.X : column.X + HeadingInset);
        }).ToList();

        var rightward = heads.Where(h => h.To - h.From.X > SameColumn).OrderByDescending(h => h.From.X).ToList();
        var leftward = heads.Where(h => h.From.X - h.To > SameColumn).OrderBy(h => h.From.X).ToList();

        var level = new Dictionary<int, double>();
        for (int i = 0; i < rightward.Count; i++) level[rightward[i].Part] = LevelTop + LevelStep * i;
        for (int i = 0; i < leftward.Count; i++) level[leftward[i].Part] = LevelTop + LevelStep * i;

        return heads.Select(h => new Connector(h.Part, level.TryGetValue(h.Part, out var y)
                ? [h.From, new(h.From.X, y), new(h.To, y), new(h.To, ConnectorEndY)]
                : [h.From, new(h.From.X, ConnectorEndY)]))
            .ToList();
    }
}
