using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OpenTabletArtist.Services;

namespace OpenTabletArtist;

public partial class App : Application
{
    // Hold a reference so the tray icon isn't garbage-collected (#72).
    private AppTray? _tray;

    public override void Initialize()
    {
        // The macOS app-menu title + about-panel name. Without this Avalonia shows "Avalonia Application".
        // No effect on Windows/Linux. Set before XAML load so it's in place when the native menu is built.
        Name = "OpenTabletArtist";
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Apply the saved Light/Dark/System theme before the window is shown (#139).
        ThemeService.ApplySaved();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Closing the window hides it to the tray and the app keeps running, so we own exit
            // explicitly (the tray's Quit calls Shutdown). (#72)
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;

            var window = new MainWindow();
            AttachMainWindow(desktop, window, Program.LaunchInBackground);

            if (window.DataContext is ViewModels.MainViewModel vm)
                _tray = new AppTray(desktop, window, vm.Connection, vm.DeviceData, vm.SettingsCoordinator,
                    vm.ResolveUnsavedSettingsAsync, vm.CloseSessionAsync, vm.PrepareDaemonStopAsync,
                    vm.Presets, vm.ProfileSwitch);

            // Remove the tray icon as part of a clean exit, so it doesn't ghost in the notification
            // area after Quit (Windows only clears an orphaned icon on hover otherwise). (#58)
            desktop.Exit += (_, _) => _tray?.Dispose();

            // When a second instance is launched, it signals this (primary) one to surface instead of
            // opening a duplicate window (#191). The signal arrives off the UI thread — marshal first.
            Program.Instance.ListenForActivation(() =>
                Avalonia.Threading.Dispatcher.UIThread.Post(window.BringToFront));
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Make <paramref name="window"/> the app's main window, showing it unless this is a background
    /// (sign-in) launch, which starts in the tray (#381).</summary>
    /// <remarks>
    /// Not calling <c>Show</c> is not enough to keep it hidden: the desktop lifetime shows whatever
    /// <c>MainWindow</c> holds as it starts, so a background launch opened the window anyway (#1013). It is
    /// therefore assigned only once the lifetime is running. It does still have to be assigned, because
    /// dialogs take their owner from it, including the unsaved-settings question the tray's Quit asks.
    /// </remarks>
    internal static void AttachMainWindow(IClassicDesktopStyleApplicationLifetime desktop, Avalonia.Controls.Window window, bool background)
    {
        if (background)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => desktop.MainWindow = window);
            return;
        }
        desktop.MainWindow = window;
        window.Show();
    }
}
