using Avalonia.Media;
using OpenTabletArtist.Controls;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The tablet in the Active Area and Display Mapping diagrams is charcoal, like most drawing tablets, so it is
/// not taken for one more monitor.
/// </summary>
/// <remarks>
/// It was a see-through grey mixed from the theme's ink, as the displays are, only a little darker, with a faint
/// pink active area over it. On the mapping tab that read as another display beside the selected one.
/// </remarks>
public class TabletDiagramColourTests
{
    /// <summary>Solid and dark: nothing behind it shows through, as it does through the displays.</summary>
    [Fact]
    public void TheTabletBody_IsSolidCharcoal()
    {
        var (fill, border) = DiagramDrawing.Tablet();

        var body = Assert.IsAssignableFrom<ISolidColorBrush>(fill).Color;
        Assert.Equal(255, body.A);
        Assert.InRange(Luminance(body), 0.2, 0.35);     // a soft charcoal: near black was harsh, a mid grey reads as a display

        var edge = Assert.IsAssignableFrom<ISolidColorBrush>(border.Brush).Color;
        Assert.True(Luminance(edge) <= Luminance(body), "the edge is no lighter than the body");
    }

    /// <summary>The active area is filled with more of the accent than the faint 0.22 it had over the light body,
    /// so it reads as deep pink over charcoal rather than grey-pink.</summary>
    [Fact]
    public void TheActiveArea_IsAStrongerPink() =>
        Assert.Equal(0.35, DiagramDrawing.ActiveAreaFillOpacity);

    /// <summary>Anything written on the tablet is light enough to read on it.</summary>
    [Fact]
    public void TextOnTheTablet_IsLight() =>
        Assert.True(Luminance(DiagramDrawing.OnTablet) - Luminance(DiagramDrawing.TabletBody) > 0.4);

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
}
