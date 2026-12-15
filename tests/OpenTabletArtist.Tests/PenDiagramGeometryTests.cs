using OpenTabletArtist.Controls;
using Xunit;
using static OpenTabletArtist.Controls.PenDiagramGeometry;

namespace OpenTabletArtist.Tests;

// #1015: the arithmetic behind the buttons tab. The lines from the pen to the cards are only worth drawing if
// each can be followed to its card, so the property that matters is that no two ever cross.
public class PenDiagramGeometryTests
{
    // ── Where things sit ───────────────────────────────────────────

    [Fact]
    public void TheButtons_RunAlongThePen_FromTheTip()
    {
        Assert.Equal(FirstButtonX, ButtonCenterX(1));
        Assert.Equal(ButtonCenterX(1) + ButtonPitch, ButtonCenterX(2));
        Assert.Equal(ButtonCenterX(2) + ButtonPitch, ButtonCenterX(3));
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(2, 2)]
    [InlineData(1, 2)]      // one button still gets two columns, so its card is half the width
    public void Slots_AreTheButtonsButNeverFewerThanTwo(int buttons, int slots) => Assert.Equal(slots, Slots(buttons));

    [Fact]
    public void ThreeCards_GoSideBySide_OnceTheyAllFitAtTheirMinimumWidth()
    {
        double needed = 3 * MinCardWidth + 2 * CardGap;

        Assert.Equal(3, Columns(needed, 3));
        Assert.Equal(1, Columns(needed - 1, 3));
        Assert.True(IsSideBySide(needed, 3));
        Assert.False(IsSideBySide(needed - 1, 3));
    }

    [Fact]
    public void APenWithOneButton_NeedsOnlyTwoColumnsOfRoom()
    {
        double needed = 2 * MinCardWidth + CardGap;

        Assert.True(IsSideBySide(needed, 1));
        Assert.False(IsSideBySide(needed - 1, 1));
        Assert.Equal(2, Columns(needed, 1));    // the unused column is simply left empty
    }

    [Fact]
    public void NoButtons_IsNeverSideBySide() => Assert.False(IsSideBySide(5000, 0));

    [Fact]
    public void TheCardCenters_AreInColumnOrder_AndEvenlySpaced()
    {
        double width = 1200;
        double a = CardCenterX(width, 3, 1), b = CardCenterX(width, 3, 2), c = CardCenterX(width, 3, 3);

        Assert.True(a < b && b < c);
        Assert.Equal(b - a, c - b, 6);
        double column = (width - 2 * CardGap) / 3;
        Assert.Equal(column / 2, a, 6);
        Assert.Equal(width - column / 2, c, 6);
    }

    // ── The lines ──────────────────────────────────────────────────

    [Fact]
    /// <summary>A line ends above its card's number circle, so it points at the number it matches. It used to end
    /// above the card's middle, well to the right of the circle.</summary>
    public void EachLine_StartsAtItsButton_AndEndsAboveItsCardsNumber()
    {
        double width = 1300;
        foreach (var line in Connectors(width, 3))
        {
            Assert.Equal(new Point2(ButtonCenterX(line.Number), ButtonBottomY), line.Points[0]);
            Assert.Equal(new Point2(CardBadgeX(width, 3, line.Number), ConnectorEndY), line.Points[^1]);
            Assert.Equal(CardCenterX(width, 3, line.Number) - (width - 2 * CardGap) / 6 + CardBadgeInset,
                line.Points[^1].X, 6);
        }
    }

    [Fact]
    public void ALineWhoseCardIsDirectlyBelow_GoesStraightDown()
    {
        // Card 2's number is column + gap + inset across; make that land exactly under button 2.
        double column = ButtonCenterX(2) - CardGap - CardBadgeInset;
        double width = 3 * column + 2 * CardGap;

        var line = Connectors(width, 3).Single(c => c.Number == 2);

        Assert.Equal(2, line.Points.Count);
        Assert.Equal(line.Points[0].X, line.Points[1].X);
    }

    [Fact]
    public void ALineWithSomewhereToGo_HasFourPoints_ElbowingBetweenTheButtonAndTheCard()
    {
        var line = Connectors(1300, 3).Single(c => c.Number == 3);

        Assert.Equal(4, line.Points.Count);
        Assert.Equal(line.Points[1].Y, line.Points[2].Y);   // the run across is level
        Assert.Equal(line.Points[0].X, line.Points[1].X);   // and the two legs are vertical
        Assert.Equal(line.Points[2].X, line.Points[3].X);
    }

    [Fact]
    public void TheElbows_StayBetweenTheButtonsAndTheEndOfTheLines()
    {
        foreach (var line in Connectors(1300, 3))
            foreach (var p in line.Points)
                Assert.InRange(p.Y, ButtonBottomY, ConnectorEndY);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NoTwoLinesEverCross_AtAnyWidthTheyAreDrawnAt(int buttons)
    {
        for (double width = Slots(buttons) * MinCardWidth + (Slots(buttons) - 1) * CardGap; width <= 2600; width += 3)
        {
            var lines = Connectors(width, buttons);
            for (int i = 0; i < lines.Count; i++)
                for (int j = i + 1; j < lines.Count; j++)
                    Assert.False(Touch(lines[i], lines[j]),
                        $"lines {lines[i].Number} and {lines[j].Number} cross at width {width} with {buttons} buttons");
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

    // ── The basics tab: lines from the tip and the eraser ───────────

    [Theory]
    [InlineData(696)]       // the narrowest the two columns sit side by side
    [InlineData(1000)]
    [InlineData(1600)]
    public void TheEndLines_StartAtThePensEnds_AndFinishAboveEachColumnsHeading(double width)
    {
        var lines = EndConnectors(width);
        double column = (width - CardGap) / 2;

        Assert.Equal(TipPoint, lines[0].Points[0]);
        Assert.Equal(EraserPoint, lines[1].Points[0]);
        // The nib is already above its heading: straight down, with no small step sideways.
        Assert.Equal(new[] { TipPoint, new Point2(TipPoint.X, ConnectorEndY) }, lines[0].Points);
        Assert.InRange(TipPoint.X, 0, EndHeadingInset);
        Assert.Equal(new Point2(column + CardGap + EndHeadingInset, ConnectorEndY), lines[1].Points[^1]);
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

    [Theory]
    [InlineData(696)]
    [InlineData(1000)]
    [InlineData(1600)]
    public void TheEndLines_NeverMeet(double width)
    {
        var lines = EndConnectors(width);
        for (int i = 1; i < lines[0].Points.Count; i++)
            for (int j = 1; j < lines[1].Points.Count; j++)
                Assert.False(SegmentsMeet(lines[0].Points[i - 1], lines[0].Points[i], lines[1].Points[j - 1], lines[1].Points[j]));
    }

    /// <summary>Every run is level or upright, and the first leaves the pen going down, so no line doubles back
    /// through the pen.</summary>
    [Fact]
    public void TheEndLines_DropFromThePen_AndOnlyTurnAtRightAngles()
    {
        foreach (var line in EndConnectors(1000))
        {
            Assert.Equal(line.Points[0].X, line.Points[1].X);
            Assert.True(line.Points[1].Y > line.Points[0].Y);
            for (int i = 1; i < line.Points.Count; i++)
                Assert.True(line.Points[i].X == line.Points[i - 1].X || line.Points[i].Y == line.Points[i - 1].Y);
        }
    }

    // Only axis-aligned segments occur here, so overlap of the two boxes is exact.
    private static bool SegmentsMeet(Point2 p1, Point2 p2, Point2 q1, Point2 q2) =>
        Math.Min(p1.X, p2.X) <= Math.Max(q1.X, q2.X) && Math.Max(p1.X, p2.X) >= Math.Min(q1.X, q2.X) &&
        Math.Min(p1.Y, p2.Y) <= Math.Max(q1.Y, q2.Y) && Math.Max(p1.Y, p2.Y) >= Math.Min(q1.Y, q2.Y);
}
