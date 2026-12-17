using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// A sign-in launch starts in the tray (#1013). The desktop lifetime shows whatever <c>MainWindow</c> holds
/// as it starts, right after the app's initialization returns, so what matters is that it holds nothing then.
/// </summary>
public class BackgroundStartTests
{
    [AvaloniaFact]
    public void BackgroundLaunch_GivesTheLifetimeNoWindowToShow_ThenAttachesItHidden()
    {
        using var desktop = new ClassicDesktopStyleApplicationLifetime();
        var window = new Window();

        App.AttachMainWindow(desktop, window, background: true);

        Assert.Null(desktop.MainWindow); // the moment the lifetime would have shown it

        Dispatcher.UIThread.RunJobs();   // the lifetime is now running

        Assert.Same(window, desktop.MainWindow); // dialogs take their owner from here
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void OrdinaryLaunch_ShowsTheWindowAtOnce()
    {
        using var desktop = new ClassicDesktopStyleApplicationLifetime();
        var window = new Window();

        App.AttachMainWindow(desktop, window, background: false);

        Assert.Same(window, desktop.MainWindow);
        Assert.True(window.IsVisible);
        window.Close();
    }
}
