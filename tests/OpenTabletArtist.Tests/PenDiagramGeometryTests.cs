using OpenTabletArtist.Controls;
using Xunit;
using static OpenTabletArtist.Controls.PenDiagramGeometry;

namespace OpenTabletArtist.Tests;

// #1015, #1127: the arithmetic behind the pen page's picture. The lines from the pen to its parts are only worth
// drawing if each can be followed to its column, so the property that matters is that no two ever cross.
public class PenDiagramGeometryTests
{
    // The narrowest page with three buttons' choices in a row: it has to fit the 1280 window, less its margins.
    private const double ThreeWide = 3 * MinButtonWidth + 2 * WideGap;

    /// <summary>The two ends, and the buttons of a pen with one, two or three.</summary>
    public static TheoryData<PenPartsShown, int> Tabs => new()
    {
        { PenPartsShown.Ends, 0 }, { PenPartsShown.Ends, 3 },
        { PenPartsShown.Buttons, 1 }, { PenPartsShown.Buttons, 2 }, { PenPartsShown.Buttons, 3 },
    };
    private static int Count(PenPartsShown shown, int buttons) => shown == PenPartsShown.Ends ? 2 : buttons;

    // ── Where things sit ───────────────────────────────────────────

    [Fact]
    public void TheButtons_RunAlongThePen_FromTheTip()
    {
        Assert.Equal(FirstButtonX, ButtonCenterX(1));
        Assert.Equal(ButtonCenterX(1) + ButtonPitch, ButtonCenterX(2));
        Assert.Equal(ButtonCenterX(2) + ButtonPitch, ButtonCenterX(3));
    }

    /// <summary>What the split is for: three buttons with their choices in a row in an ordinary window, and side by
    /// side in the smallest one.</summary>
    [Fact]
    public void ThreeButtons_HaveRoomForTheirChoices()
    {
        Assert.True(ThreeWide <= 1280 - 48);
        Assert.Equal(PartsArrangement.Wide, Layout(ThreeWide, PenPartsShown.Buttons, 3).Arrangement);
        Assert.Equal(PartsArrangement.Compact, Layout(ThreeWide - 1, PenPartsShown.Buttons, 3).Arrangement);
        Assert.Equal(PartsArrangement.Compact, Layout(800 - 48, PenPartsShown.Buttons, 3).Arrangement);
    }

    [Theory, MemberData(nameof(Tabs))]
    public void NarrowerThanThePen_ThePartsStack(PenPartsShown shown, int buttons)
    {
        Assert.True(Layout(MinSideBySideWidth, shown, buttons).IsSideBySide);
        Assert.Equal(PartsArrangement.Stacked, Layout(MinSideBySideWidth - 1, shown, buttons).Arrangement);
    }

    [Fact]
    public void APenWithNoButtons_HasNoColumnsForThem()
    {
        Assert.Empty(Layout(1000, PenPartsShown.Buttons, 0).Columns);
        Assert.Empty(Connectors(1000, PenPartsShown.Buttons, 0));
    }

    [Theory, MemberData(nameof(Tabs))]
    public void TheColumns_StayInOrder_InsideThePage_AndNeverOverlap(PenPartsShown shown, int buttons)
    {
        for (double width = MinSideBySideWidth; width <= 2600; width += 3)
        {
            var columns = Layout(width, shown, buttons).Columns;
            Assert.Equal(Count(shown, buttons), columns.Count);
            Assert.Equal(0, columns[0].X);
            for (int i = 1; i < columns.Count; i++)
                Assert.True(columns[i].X >= columns[i - 1].X + columns[i - 1].Width + CompactGap - 0.001, $"{i} at {width}");
            Assert.True(columns[^1].X + columns[^1].Width <= width + 0.001, $"past the page at {width}");
        }
    }

    /// <summary>On a very wide page the columns stop growing, so the choices don't drift away from the pen.</summary>
    [Fact]
    public void AButtonsColumn_IsNeverWiderThanItsChoicesNeed() =>
        Assert.All(Layout(2600, PenPartsShown.Buttons, 3).Columns, c => Assert.Equal(MaxButtonWidth, c.Width));

    // ── The lines ──────────────────────────────────────────────────

    [Theory]
    [InlineData(752)]       // compact
    [InlineData(1232)]      // wide
    public void EachLine_StartsAtItsPart_AndEndsAboveItsHeading(double width)
    {
        var ends = Layout(width, PenPartsShown.Ends, 3).Columns;
        var lines = Connectors(width, PenPartsShown.Ends, 3);
        Assert.Equal([0, 1], lines.Select(l => l.Part));
        // The nib is already above its heading: straight down, with no small step sideways.
        Assert.Equal([TipPoint, new Point2(TipPoint.X, ConnectorEndY)], lines[0].Points);
        Assert.InRange(TipPoint.X, ends[0].X, ends[0].X + ends[0].Width);
        Assert.Equal(EraserPoint, lines[1].Points[0]);
        Assert.Equal(new Point2(ends[1].X + HeadingInset, ConnectorEndY), lines[1].Points[^1]);

        var columns = Layout(width, PenPartsShown.Buttons, 3).Columns;
        lines = Connectors(width, PenPartsShown.Buttons, 3);
        Assert.Equal([0, 1, 2], lines.Select(l => l.Part));
        foreach (int part in new[] { 0, 1, 2 })
        {
            Assert.Equal(new Point2(ButtonCenterX(part + 1), ButtonBottomY), lines[part].Points[0]);
            Assert.Equal(new Point2(columns[part].X + HeadingInset, ConnectorEndY), lines[part].Points[^1]);
        }
    }

    [Theory, MemberData(nameof(Tabs))]
    public void StackedParts_HaveNoLines(PenPartsShown shown, int buttons) =>
        Assert.Empty(Connectors(MinSideBySideWidth - 1, shown, buttons));

    [Theory, MemberData(nameof(Tabs))]
    public void TheLines_DropFromThePen_TurnAtRightAngles_BelowThePen_AndAboveTheHeadings(PenPartsShown shown, int buttons)
    {
        for (double width = MinSideBySideWidth; width <= 2600; width += 3)
            foreach (var line in Connectors(width, shown, buttons))
            {
                Assert.True(line.Points[1].Y > line.Points[0].Y);
                for (int i = 1; i < line.Points.Count; i++)
                {
                    Point2 a = line.Points[i - 1], b = line.Points[i];
                    Assert.True(a.X == b.X || a.Y == b.Y);
                    Assert.True(b.Y <= ConnectorEndY);
                    if (a.Y == b.Y) Assert.InRange(a.Y, 60, ConnectorEndY - 10);   // clear of the pen and the text
                }
            }
    }

    [Theory, MemberData(nameof(Tabs))]
    public void NoTwoLinesEverCross_AtAnyWidthTheyAreDrawnAt(PenPartsShown shown, int buttons)
    {
        for (double width = MinSideBySideWidth; width <= 2600; width += 3)
        {
            var lines = Connectors(width, shown, buttons);
            Assert.Equal(Count(shown, buttons), lines.Count);
            for (int i = 0; i < lines.Count; i++)
                for (int j = i + 1; j < lines.Count; j++)
                    Assert.False(Touch(lines[i], lines[j]),
                        $"lines {lines[i].Part} and {lines[j].Part} cross at width {width} with {buttons} buttons");
        }
    }

    [Fact]
    public void TheCrossingCheck_CanFail()
    {
        // The property above is only worth something if the checker can see a crossing. Two hand-drawn lines
        // that plainly cross, and two that plainly do not.
        var down = new Connector(1, new[] { new Point2(10, 0), new Point2(10, 100) });
        var across = new Connector(2, new[] { new Point2(0, 50), new Point2(20, 50) });
        var apart = new Connector(3, new[] { new Point2(40, 0), new Point2(40, 100) });

        Assert.True(Touch(down, across));
        Assert.False(Touch(down, apart));
    }

    // Whether any segment of one polyline meets any segment of the other (touching counts).
    private static bool Touch(Connector a, Connector b)
    {
        for (int i = 0; i + 1 < a.Points.Count; i++)
            for (int j = 0; j + 1 < b.Points.Count; j++)
                if (SegmentsMeet(a.Points[i], a.Points[i + 1], b.Points[j], b.Points[j + 1])) return true;
        return false;
    }

    /// <summary>The lines point at the tip and the eraser from below, a gap short of them, rather than touching them:
    /// each starts under the middle of its end, below the widest part of it.</summary>
    [Fact]
    public void TheEndLines_StartAGapBelowTheTipAndTheEraser()
    {
        foreach (var (start, end) in new[]
                 {
                     (TipPoint, OpenTabletArtist.Controls.PenArtwork.Nib(PenLength)),
                     (EraserPoint, OpenTabletArtist.Controls.PenArtwork.Eraser(PenLength)),
                 })
        {
            Assert.InRange(start.X, PenLeft + end.From, PenLeft + end.To);     // under the end, not past it
            Assert.Equal(PenCenterY + end.HalfWidth + EndGap, start.Y, 6);      // below its widest point, by the gap
            Assert.True(EndGap >= 6, "a gap you can see");
        }
        // The eraser is the cap, not a sliver.
        Assert.InRange(OpenTabletArtist.Controls.PenArtwork.Eraser(PenLength).To
                       - OpenTabletArtist.Controls.PenArtwork.Eraser(PenLength).From, 15, 40);
    }

    // Only axis-aligned segments occur here, so overlap of the two boxes is exact.
    private static bool SegmentsMeet(Point2 p1, Point2 p2, Point2 q1, Point2 q2) =>
        Math.Min(p1.X, p2.X) <= Math.Max(q1.X, q2.X) && Math.Max(p1.X, p2.X) >= Math.Min(q1.X, q2.X) &&
        Math.Min(p1.Y, p2.Y) <= Math.Max(q1.Y, q2.Y) && Math.Max(p1.Y, p2.Y) >= Math.Min(q1.Y, q2.Y);
}
