using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The Daemon page as it is drawn (#1043, #1042): the state as its heading, a
/// sentence saying what it means, and the facts in columns under it.
/// </summary>
///
/// <remarks>
/// Watched across a change rather than read once. The page used to decide a card's visibility from a
/// property nothing told it had moved (#936), and a getter asked after the fact cannot show that.
/// </remarks>
public class DaemonPageTests
{
    private const double Width = 1100, Height = 900;

    /// <summary>OpenTabletDriver's own window opens from the status bar, on every page, so not from here too.</summary>
    [AvaloniaFact]
    public void ThePageHasNoButtonForOpenTabletDriversWindow()
    {
        using var shown = Show(new FakeConnectionState { IsConnected = true });

        Assert.Null(ButtonNamed(shown.View, "Open OpenTabletDriver"));
    }

    /// <summary>A refusal is the page's heading, with its reason and its button, and goes when the daemon does.</summary>
    [AvaloniaFact]
    public void TheRefusalLeadsThePageAndGoesWithTheDaemon()
    {
        var connection = new FakeConnectionState();
        using var shown = Show(connection);
        var (view, window) = (shown.View, shown.Window);

        Assert.NotEqual("Wrong version", Headline(view).Text);
        Assert.False(ButtonNamed(view, "Stop this daemon")!.IsEffectivelyVisible);

        connection.DaemonRefusalReason = "OpenTabletDriver 0.6.7 is running, but this version needs 0.6.8.";
        connection.IsDaemonRefused = true;
        Settle(window);

        Assert.Equal("Wrong version", Headline(view).Text);
        Assert.True(ButtonNamed(view, "Stop this daemon")!.IsEffectivelyVisible);
        Assert.Contains(Visible(view), t => t?.Contains("0.6.7 is running") == true);
        Assert.Contains("Not connected", Visible(view));

        connection.IsDaemonRefused = false;
        Settle(window);

        Assert.NotEqual("Wrong version", Headline(view).Text);
        Assert.False(ButtonNamed(view, "Stop this daemon")!.IsEffectivelyVisible);
    }

    /// <summary>The page reads downwards: the heading, then the facts in columns beside each other.</summary>
    [AvaloniaFact]
    public void TheFactsAreColumnsUnderTheHeading()
    {
        using var shown = Show(new FakeConnectionState { IsConnected = true, DaemonSourcePath = @"C:\OTD\OpenTabletDriver.Daemon.exe" });
        var view = shown.View;
        Point At(string name) => view.FindControl<Control>(name)!.TranslatePoint(default, view)!.Value;

        Assert.True(At("DaemonHeadline").Y < At("DaemonFacts").Y);
        Assert.Equal(At("DaemonFacts").Y, At("AppFacts").Y);
        Assert.Equal(At("AppFacts").Y, At("LocationFacts").Y);
        Assert.True(At("DaemonFacts").X < At("AppFacts").X && At("AppFacts").X < At("LocationFacts").X);
    }

    /// <summary>The daemon's location is a long path, and it has to stay inside the column it is listed in.
    /// It used to run on in one line past the section's edge and was cut off there, with the room to its
    /// right empty: a horizontal panel measures its children without a width limit, so the text never
    /// wrapped. The whole path is there, wrapped; the tooltip and the button still carry it too.</summary>
    [AvaloniaFact]
    public void ALongDaemonLocationWrapsInsideItsSectionInsteadOfRunningOffTheEdge()
    {
        const string path = @"C:\Users\seven\Documents\GitHub\OpenTabletArtist\OpenTabletArtist\bin\Debug\net10.0\Daemon\OpenTabletDriver.Daemon.exe";
        var connection = new FakeConnectionState { IsConnected = true, DaemonSourcePath = path };
        using var shown = Show(connection);
        var view = shown.View;

        var section = view.FindControl<StackPanel>("LocationFacts")!;
        var text = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("pathText"));

        Assert.Equal(path, text.Text!.Replace("\u200B", ""));
        Assert.Contains("\\\u200BDaemon\\\u200B", text.Text);     // it may break after a folder, not inside a name
        var right = text.TranslatePoint(new Point(text.Bounds.Width, 0), view)!.Value.X;
        var sectionRight = section.TranslatePoint(new Point(section.Bounds.Width, 0), view)!.Value.X;
        Assert.True(right <= sectionRight + 0.5, $"the path ends at {right}, past its column's edge at {sectionRight}");
        Assert.True(text.Bounds.Height > text.FontSize * 2, "a path this long has to wrap onto more than one line");
    }

    /// <summary>A development build says so in the page's heading, and a bundled daemon does not.
    /// The two read the same everywhere else on the page (same version, both "ours"), so this is what stops a
    /// developer taking one for the other.</summary>
    [AvaloniaFact]
    public void ADevelopmentBuildSaysSoInTheHeading_AndABundledDaemonDoesNot()
    {
        var baseDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "repo", "OpenTabletArtist", "bin", "Debug", "net10.0");
        var connection = new FakeConnectionState
        {
            IsConnected = true,
            Ownership = OpenTabletArtist.Domain.DaemonOwnership.Owned,
            DaemonSourcePath = OpenTabletArtist.Domain.DaemonExePaths.DevTreeCandidates(baseDir).First(),
        };
        var page = new DaemonViewModel(new DaemonStatusViewModel(connection), baseDirectory: baseDir);
        var view = new DaemonView { DataContext = page };
        var window = new Window { Content = view, Width = Width, Height = Height };
        window.Show();
        Settle(window);

        Assert.Equal("Connected to a development build", Headline(view).Text);
        Assert.Contains(Visible(view), t => t?.Contains("not the one a release bundles") == true);

        connection.DaemonSourcePath = OpenTabletArtist.Domain.DaemonExePaths.BundledPath(baseDir);
        Settle(window);

        Assert.Equal("Connected", Headline(view).Text);
        Assert.DoesNotContain(Visible(view), t => t?.Contains("not the one a release bundles") == true);
        window.Close();
    }

    private static TextBlock Headline(DaemonView view) => view.FindControl<TextBlock>("DaemonHeadline")!;

    private static IEnumerable<string?> Visible(DaemonView view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text);

    private static Button? ButtonNamed(DaemonView view, string content) =>
        view.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == content);

    /// <summary>The page in a window, closed with the test: nothing may outlive a test on the shared
    /// dispatcher.</summary>
    private sealed class ShownPage(DaemonView view, Window window) : System.IDisposable
    {
        public DaemonView View { get; } = view;
        public Window Window { get; } = window;
        public void Dispose() => Window.Close();
    }

    private static ShownPage Show(FakeConnectionState connection)
    {
        var page = new DaemonViewModel(new DaemonStatusViewModel(connection));
        var view = new DaemonView { DataContext = page };
        var window = new Window { Content = view, Width = Width, Height = Height };
        window.Show();
        Settle(window);
        return new ShownPage(view, window);
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.Measure(new Size(Width, Height));
        window.Arrange(new Rect(0, 0, Width, Height));
        Dispatcher.UIThread.RunJobs();
    }
}
