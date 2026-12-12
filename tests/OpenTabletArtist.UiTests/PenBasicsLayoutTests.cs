using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Views;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The pen basics page's movement column, with position smoothing directly under its choice, and pressing in
/// its own column beside it. Position smoothing steadies where the pen lands on screen, so it belongs with
/// movement; it once sat last in a shared column, under pressing, which put it with the wrong setting.
/// </summary>
public class PenBasicsLayoutTests
{
    private static (Window Window, PenDetailView View) Page()
    {
        var view = new PenDetailView();
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        window.Show();
        window.Measure(new Size(1400, 900));
        window.Arrange(new Rect(0, 0, 1400, 900));
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static TextBlock Heading(PenDetailView v, string text) =>
        v.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == text && t.Classes.Contains("section"));

    private static LabeledSlider PositionSmoothing(PenDetailView v) =>
        v.GetVisualDescendants().OfType<LabeledSlider>().Single(s => s.Label == "Position smoothing");

    [AvaloniaFact]
    public void PositionSmoothing_IsInTheMovementColumn_BetweenMovementAndPressing()
    {
        var (window, view) = Page();
        var order = view.GetVisualDescendants().ToList();
        int movement = order.IndexOf(Heading(view, "movement"));
        int slider = order.IndexOf(PositionSmoothing(view));
        int pressing = order.IndexOf(Heading(view, "pressing"));

        Assert.True(movement >= 0 && slider >= 0 && pressing >= 0);
        Assert.True(movement < slider, "position smoothing should come after the movement heading");
        Assert.True(slider < pressing, "position smoothing should come before the pressing section, not under it");
        window.Close();
    }

    [AvaloniaFact]
    public void PositionSmoothing_SharesTheMovementColumn_AndPressingHasItsOwn()
    {
        var (window, view) = Page();
        var column = Heading(view, "movement").GetVisualAncestors().OfType<StackPanel>().First();
        Assert.Contains(PositionSmoothing(view), column.GetVisualDescendants());
        Assert.DoesNotContain(Heading(view, "pressing"), column.GetVisualDescendants());
        window.Close();
    }
}
