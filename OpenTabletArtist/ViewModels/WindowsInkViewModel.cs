using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Reflection.Metadata;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;

using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The "Windows Ink Plugin" page (Advanced group): install / update / uninstall Kuuube's Windows Ink
/// plugin and show whether it's installed, compatible with the running driver, and actually in use by
/// the active profile. Moved off the Home page (#317) so Home just flags the issue and directs here.
/// </summary>
public partial class WindowsInkViewModel : ObservableObject, IDisposable
{
    private readonly AppSession _session;
    private readonly IDialogService _dialogs;
    private readonly HealthService _health;
    private readonly PenOutputPluginService _winInk = new();
    private readonly BundledPluginInstaller _bundledWinInk = new();
    private readonly SetupActions _setup;

    private PluginMetadata? _winInkLatest;
    // The last repository lookup's typed outcome, so the update check can report an honest reason (up to
    // date vs. couldn't reach vs. couldn't read) instead of guessing from a null (#21).
    private PluginLookupResult? _winInkLookup;
    private string _winInkPluginDirectory = "";

    public WindowsInkViewModel(AppSession session, IDialogService dialogs, HealthService health)
    {
        _session = session;
        _dialogs = dialogs;
        _health = health;
        _setup = new SetupActions(session, session);

        _session.PropertyChanged += OnSessionPropertyChanged;
        _session.DataLoaded += OnSessionDataLoaded;
        OnSessionDataLoaded(); // pick up state if data already loaded before this page was created
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IDeviceData.HasWindowsInk))
        {
            OnPropertyChanged(nameof(HasWindowsInk));
            WindowsInkStatusText = _session.HasWindowsInk
                ? "Plugin active in current profile"
                : "Plugin not active in current profile";
        }
    }

    private void OnSessionDataLoaded()
    {
        _winInkPluginDirectory = _winInk.GetPluginDirectoryPath(_session.PluginDirectory);
        RefreshWindowsInkInstalledStatus();
        WindowsInkStatusText = _session.HasWindowsInk
            ? "Plugin active in current profile"
            : "Plugin not active in current profile";
    }

    /// <summary>The active profile actually uses a Windows Ink output mode.</summary>
    public bool HasWindowsInk => _session.HasWindowsInk;

    public string CurrentOtdVersion { get; } =
        OtdRelease.Version.ToString();

    [ObservableProperty] private string _windowsInkStatusText = "Not configured";

    // --- Install state ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWinInkInstall))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkUninstall))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkCheckUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkInstallUpdate))]
    private bool _winInkInstalled;
    [ObservableProperty] private string _winInkInstallStatusText = "Checking...";
    [ObservableProperty] private string _winInkPluginVersion = "";
    [ObservableProperty] private string _winInkSupportedDriverVersion = "";
    [ObservableProperty] private bool _winInkVersionMismatch;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWinInkCheckUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkInstallUpdate))]
    private bool _winInkUpdateAvailable;
    [ObservableProperty] private string _winInkLatestVersion = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWinInkUpdateCheckStatus))]
    private string _winInkUpdateCheckStatus = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWinInkInstall))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkUninstall))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkCheckUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkInstallUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowWinInkRefresh))]
    private bool _winInkBusy;
    [ObservableProperty] private string _winInkBusyStatus = "";

    public bool ShowWinInkInstall => !WinInkInstalled && !WinInkBusy;
    public bool ShowWinInkUninstall => WinInkInstalled && !WinInkBusy;
    public bool ShowWinInkCheckUpdate => WinInkInstalled && !WinInkUpdateAvailable && !WinInkBusy;
    public bool ShowWinInkInstallUpdate => WinInkInstalled && WinInkUpdateAvailable && !WinInkBusy;
    public bool ShowWinInkRefresh => !WinInkBusy;
    public bool HasWinInkUpdateCheckStatus => !string.IsNullOrEmpty(WinInkUpdateCheckStatus);

    private string? WinInkPluginParentDirectory =>
        string.IsNullOrEmpty(_winInkPluginDirectory) ? null : Path.GetDirectoryName(_winInkPluginDirectory);

    private void RefreshWindowsInkInstalledStatus()
    {
        var installed = _winInk.ReadInstalled(WinInkPluginParentDirectory);

        if (installed == null)
        {
            WinInkInstalled = false;
            WinInkInstallStatusText = "Not installed";
            WinInkPluginVersion = "";
            WinInkSupportedDriverVersion = "";
            WinInkVersionMismatch = false;
            WinInkUpdateAvailable = false;
            WinInkUpdateCheckStatus = "";
            _health.Refresh(); // reflect an uninstall immediately, not on the next background poll (#317)
            return;
        }

        WinInkInstalled = true;
        WinInkPluginVersion = installed.PluginVersion?.ToString() ?? "?";
        WinInkInstallStatusText = $"v{WinInkPluginVersion} installed";
        WinInkSupportedDriverVersion = installed.SupportedDriverVersion?.ToString() ?? "?";
        WinInkVersionMismatch = !PenOutputPluginService.IsCompatible(installed);

        RecomputeWinInkUpdate();
        _health.Refresh(); // reflect an install/update immediately, not on the next background poll (#317)
    }

    private async Task FetchLatestWindowsInkAsync()
    {
        _winInkLookup = await _winInk.GetLatestCompatibleAsync();
        _winInkLatest = _winInkLookup.Metadata;
        WinInkLatestVersion = _winInkLatest?.PluginVersion?.ToString() ?? "";
        RecomputeWinInkUpdate();
    }

    private void RecomputeWinInkUpdate()
    {
        if (!WinInkInstalled)
        {
            WinInkUpdateAvailable = false;
            return;
        }

        var installed = _winInk.ReadInstalled(WinInkPluginParentDirectory);
        WinInkUpdateAvailable = WinInkUpdateState.IsUpdateAvailable(
            installed?.PluginVersion, _winInkLatest?.PluginVersion);
    }

    [RelayCommand]
    private async Task CheckForWindowsInkUpdate()
    {
        if (WinInkBusy) return;
        WinInkBusy = true;
        WinInkBusyStatus = "Checking for updates...";
        WinInkUpdateCheckStatus = "";
        try
        {
            await FetchLatestWindowsInkAsync();
            // Honest status from the typed lookup (#21). An update available → clear. A genuine network/parse
            // failure, or the repo having nothing compatible for this build, shows that reason precisely
            // (never the old "couldn't reach the repository" guess). Otherwise it's simply up to date.
            WinInkUpdateCheckStatus = WinInkUpdateAvailable
                ? ""
                : _winInkLookup is { } lookup && lookup.Status != PluginLookupStatus.Success
                    ? lookup.StatusMessage
                    : $"Up to date (v{WinInkPluginVersion})";
        }
        finally
        {
            WinInkBusy = false;
            WinInkBusyStatus = "";
        }
    }

    [RelayCommand]
    private async Task RefreshWindowsInk()
    {
        if (WinInkBusy) return;
        WinInkBusy = true;
        WinInkBusyStatus = "Refreshing...";
        WinInkUpdateCheckStatus = "";
        try
        {
            RefreshWindowsInkInstalledStatus();
            await FetchLatestWindowsInkAsync();
        }
        finally
        {
            WinInkBusy = false;
            WinInkBusyStatus = "";
        }
    }

    [RelayCommand]
    private async Task InstallWindowsInk() => await InstallOrUpgradeWindowsInkAsync(isUpgrade: false);

    [RelayCommand]
    private async Task InstallWindowsInkUpdate() => await InstallOrUpgradeWindowsInkAsync(isUpgrade: true);

    private async Task InstallOrUpgradeWindowsInkAsync(bool isUpgrade)
    {
        if (WinInkBusy) return;
        if (!_session.IsConnected)
        {
            await _dialogs.ShowMessageAsync("Windows Ink Plugin",
                "The OpenTabletDriver daemon isn't connected. Start it first, then try again.");
            return;
        }

        WinInkBusy = true;
        WinInkBusyStatus = isUpgrade ? "Finding latest version..." : "Finding plugin...";
        WinInkUpdateCheckStatus = "";
        try
        {
            if (_winInkLatest == null)
            {
                _winInkLookup = await _winInk.GetLatestCompatibleAsync();
                _winInkLatest = _winInkLookup.Metadata;
            }

            WinInkBusyStatus = _winInkLatest != null
                ? (isUpgrade ? $"Installing update v{_winInkLatest.PluginVersion}..."
                             : $"Installing v{_winInkLatest.PluginVersion}...")
                : "Installing bundled plugin...";

            // Online first: the daemon downloads the newest compatible release from the plugin repo.
            bool ok = _winInkLatest != null && await _session.Daemon.DownloadPluginAsync(_winInkLatest);
            bool bundleIncompatible = false;
            if (ok)
            {
                if (isUpgrade) await _session.RestartDaemonCommand.ExecuteAsync(null);
                else await _session.Daemon.LoadPluginsAsync();
            }

            // Offline fallback (#364): if the repo was unreachable or the download failed, install the
            // copy bundled with the app so setup still works without internet.
            if (!ok)
            {
                var outcome = _bundledWinInk.EnsureInstalled(_session.PluginDirectory);
                await PluginInstallApplier.ApplyAsync(_session, outcome);
                // Only a real install counts. Incompatible means the bundle was deliberately refused
                // (#739) — treating that as success would report a working plugin that isn't there.
                ok = outcome is PluginInstallOutcome.Installed or PluginInstallOutcome.Updated;
                bundleIncompatible = outcome == PluginInstallOutcome.Incompatible;
            }

            RefreshWindowsInkInstalledStatus();
            await FetchLatestWindowsInkAsync();

            if (!ok)
            {
                // The two failures need different advice: a bundle we refused won't be fixed by
                // reconnecting, and the artist should know the offline copy exists but doesn't fit (#739).
                await _dialogs.ShowMessageAsync("Windows Ink Plugin", bundleIncompatible
                    ? "Couldn't install the Windows Ink plugin. The copy bundled with this build doesn't "
                      + "support its version of OpenTabletDriver, so it wasn't installed. Connect to the "
                      + "internet to fetch a matching version, or update OpenTabletArtist."
                    : "Couldn't install the Windows Ink plugin. Check your internet connection and try again.");
            }
            else
            {
                // The plugin only delivers pressure/tilt once a tablet is on a Windows Ink output mode.
                // Offer to set that here (#361) so install → enable is one flow, not two disconnected steps.
                var pending = _setup.DetectedTabletsToSwitch(PenOutputBackend.VMultiWindowsInk);
                if (pending.Count > 0)
                {
                    var who = pending.Count == 1 ? $"\"{pending[0]}\"" : $"your {pending.Count} connected tablets";
                    var setNow = await _dialogs.ShowConfirmAsync("Windows Ink Plugin",
                        $"Windows Ink plugin v{WinInkPluginVersion} is installed.\n\n" +
                        $"Set {who} to Windows Ink mode now so pressure and tilt reach your apps?");
                    if (setNow)
                    {
                        var n = await _setup.SetDetectedTabletsToPenOutputAsync(PenOutputBackend.VMultiWindowsInk);
                        _health.Refresh();
                        await _dialogs.ShowMessageAsync("Windows Ink Plugin",
                            n > 0
                                ? (n == 1 ? "Your tablet is now set to Windows Ink mode."
                                          : $"{n} tablets are now set to Windows Ink mode.")
                                : "No change was needed.");
                    }
                }
                else
                {
                    await _dialogs.ShowMessageAsync("Windows Ink Plugin",
                        $"Windows Ink plugin v{WinInkPluginVersion} is now installed.\n\n" +
                        "Set a tablet's output mode to \"Windows Ink\" to enable pressure and tilt.");
                }
            }
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Windows Ink Plugin", $"Error: {ex.Message}");
        }
        finally
        {
            WinInkBusy = false;
            WinInkBusyStatus = "";
        }
    }

    [RelayCommand]
    private async Task UninstallWindowsInk()
    {
        if (WinInkBusy) return;

        var confirmed = await _dialogs.ShowConfirmAsync(
            "Uninstall Windows Ink Plugin",
            "This removes the Windows Ink plugin from OpenTabletDriver.\n\n" +
            "Any tablet using a Windows Ink output mode will fall back to a standard " +
            "pointer mode, and pen pressure/tilt will stop working until you reinstall it.\n\n" +
            "Do you want to proceed?");
        if (!confirmed)
            return;

        WinInkBusy = true;
        WinInkBusyStatus = "Uninstalling...";
        try
        {
            bool ok;
            try
            {
                ok = await _session.Daemon.UninstallPluginAsync(_winInkPluginDirectory);
            }
            catch
            {
                ok = TryDeletePluginDirectory(_winInkPluginDirectory);
            }

            await _session.Daemon.LoadPluginsAsync();
            RefreshWindowsInkInstalledStatus();

            await _dialogs.ShowMessageAsync("Windows Ink Plugin",
                ok && !WinInkInstalled
                    ? "The Windows Ink plugin has been uninstalled."
                    : "The plugin could not be fully removed. Check the daemon log for details.");
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Windows Ink Plugin", $"Error: {ex.Message}");
        }
        finally
        {
            WinInkBusy = false;
            WinInkBusyStatus = "";
        }
    }

    private static bool TryDeletePluginDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _session.PropertyChanged -= OnSessionPropertyChanged;
        _session.DataLoaded -= OnSessionDataLoaded;
    }
}
