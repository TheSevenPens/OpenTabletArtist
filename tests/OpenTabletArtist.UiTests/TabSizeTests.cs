using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The tabs under the page menu are a step larger than the subtabs under them: at the subtabs' size, shown
/// to an audience, they read as too small.</summary>
public class TabSizeTests
{
    [AvaloniaFact]
    public void TabsAre15_SubtabsStay13()
    {
        var theme = (ControlTheme)Application.Current!.FindResource("PivotTab")!;
        var tab = new RadioButton { Content = "basics", Theme = theme };
        var subtab = new RadioButton { Content = "colors", Theme = theme };
        var subtabRow = new StackPanel { Classes = { "subtabRow" }, Children = { subtab } };
        var window = new Window { Content = new StackPanel { Children = { tab, subtabRow } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(15, tab.FontSize);
        Assert.Equal(13, subtab.FontSize);
        window.Close();
    }
}
