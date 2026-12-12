using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// Advanced → Dev → Config errors: each row says what it does in words, and the control beside it is the
/// same every time.
/// </summary>
/// <remarks>
/// The buttons used to carry their own sentence: "Push active area off-screen" under "Map active area
/// partly off-screen", "Turn off pen mode + tip + pressure + tilt" under "Break the pen for drawing".
/// Everything was said twice, and the page was a column of large buttons of different widths.
/// </remarks>
public class ConfigErrorsLayoutTests
{
    private static Grid[] Rows()
    {
        var view = new DeveloperView();
        var window = new Window { Content = view, Width = 1100, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // The pane is hidden until its subtab is picked; pick it, so the rows are laid out.
        var subtab = view.GetVisualDescendants().OfType<RadioButton>().Single(r => r.Name == "ConfigErrorsSubtab");
        subtab.IsChecked = true;
        window.Measure(new Size(1100, 800));
        window.Arrange(new Rect(0, 0, 1100, 800));
        Dispatcher.UIThread.RunJobs();

        return view.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("configError")).ToArray();
    }

    [AvaloniaFact]
    public void EveryActionIsTheSameApplyButton_NamedByItsRow()
    {
        var rows = Rows();
        var buttons = rows.SelectMany(r => r.GetVisualDescendants().OfType<Button>())
            .Where(b => b is not ToggleButton).ToArray();

        Assert.Equal(4, buttons.Length);
        Assert.All(buttons, b => Assert.Equal("Apply", b.Content));
        Assert.Single(buttons.Select(b => b.Bounds.Width).Distinct());

        // Read out alone, "Apply" names nothing; the accessible name carries the row's title.
        Assert.All(buttons, b => Assert.StartsWith("Apply: ",
            Avalonia.Automation.AutomationProperties.GetName(b)));
    }

    /// <summary>The pause is on or off, not applied once, so it is a switch, in the same place in its row.</summary>
    [AvaloniaFact]
    public void ThePauseIsASwitch_NotASentenceButton()
    {
        var rows = Rows();

        var pause = Assert.Single(rows.SelectMany(r => r.GetVisualDescendants().OfType<ToggleSwitch>()));
        Assert.Equal("Pause settings editing", Avalonia.Automation.AutomationProperties.GetName(pause));
        Assert.Equal(1, Grid.GetColumn(pause));
    }

    /// <summary>Every row is text on the left and exactly one control on the right.</summary>
    [AvaloniaFact]
    public void EachRowHasOneControl_OnTheRight()
    {
        var rows = Rows();

        Assert.Equal(5, rows.Length);
        foreach (var row in rows)
        {
            var controls = row.Children.Where(c => c is Button or ToggleSwitch).ToArray();
            var control = Assert.Single(controls);
            Assert.Equal(1, Grid.GetColumn(control));
        }
    }
}
