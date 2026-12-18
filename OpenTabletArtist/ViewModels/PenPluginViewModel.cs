using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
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
/// What one pen-output plugin's card on driver › plugins can do: install / update / uninstall
/// Kuuube's "Windows Pen Pointer" or "Windows Ink" plugin and show whether it's installed, compatible with
/// the running driver, and actually in use by a profile. Moved off the Home page (#317) so Home just flags
/// the issue and directs here. The Plugins tab shows one card per method (docs/design/windows-pen-pointer.md).
/// </summary>
public partial class PenPluginViewModel : ObservableObject, IDisposable
{
    private readonly AppSession _session;
    private readonly IDialogService _dialogs;
    private readonly HealthService _health;
    private readonly PenOutputPluginService _plugin;
    private readonly BundledPluginInstaller _bundled;
    private readonly SetupActions _setup;

    /// <summary>The pen-output method whose plugin this card manages.</summary>
    public PenOutputBackend Backend { get; }

    /// <summary>The plugin's name, as OpenTabletDriver lists it ("Windows Pen Pointer", "Windows Ink").</summary>
    public string PluginName => PenOutput.PluginName(Backend);

    /// <summary>The card's heading, lower case to match the page's other section titles.</summary>
    public string Title => $"{PluginName} plugin".ToLowerInvariant();

    /// <summary>What else the plugin needs, shown under the status.</summary>
    public string RequirementText => Backend == PenOutputBackend.PenPointer
        ? "Needs a recent version of Windows 11. No extra driver."
        : "Needs the VMulti driver.";

    /// <summary>The name of the output mode the plugin adds, which is also the plugin's name.</summary>
    private string ModeName => PluginName;

    private string DialogTitle => $"{PluginName} Plugin";

    private PluginMetadata? _latest;
    // The last repository lookup's typed outcome, so the update check can report an honest reason (up to
    // date vs. couldn't reach vs. couldn't read) instead of guessing from a null (#21).
    private PluginLookupResult? _lookup;
    private string _pluginDirectory = "";

    public PenPluginViewModel(AppSession session, IDialogService dialogs, HealthService health,
        PenOutputBackend backend = PenOutputBackend.VMultiWindowsInk)
    {
        Backend = backend;
        _plugin = new PenOutputPluginService(backend);
        _bundled = new BundledPluginInstaller(backend);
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
        if (e.PropertyName == nameof(IDeviceData.Profiles))
            RefreshActiveStatus();
    }

    private void OnSessionDataLoaded()
    {
        _pluginDirectory = _plugin.GetPluginDirectoryPath(_session.PluginDirectory);
        RefreshInstalledStatus();
        RefreshActiveStatus();
    }

    private void RefreshActiveStatus()
    {
        OnPropertyChanged(nameof(IsActiveInProfile));
        ActiveStatusText = IsActiveInProfile
            ? "Plugin active in current profile"
            : "Plugin not active in current profile";
    }

    /// <summary>A profile uses one of this plugin's output modes.</summary>
    public bool IsActiveInProfile =>
        _session.Profiles.Any(p => PenOutput.BackendOf(p.Profile.OutputMode?.Path) == Backend);

    public string CurrentOtdVersion { get; } =
        OtdRelease.Version.ToString();

    [ObservableProperty] private string _activeStatusText = "Not configured";

    // --- Install state ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginUninstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginCheckUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstallUpdate))]
    private bool _pluginInstalled;
    [ObservableProperty] private string _pluginInstallStatusText = "Checking...";
    [ObservableProperty] private string _pluginVersion = "";
    [ObservableProperty] private string _pluginSupportedDriverVersion = "";
    [ObservableProperty] private bool _pluginVersionMismatch;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluginCheckUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstallUpdate))]
    private bool _pluginUpdateAvailable;
    [ObservableProperty] private string _pluginLatestVersion = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPluginUpdateCheckStatus))]
    private string _pluginUpdateCheckStatus = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginUninstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginCheckUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstallUpdate))]
    [NotifyPropertyChangedFor(nameof(ShowPluginRefresh))]
    private bool _pluginBusy;
    [ObservableProperty] private string _pluginBusyStatus = "";

    public bool ShowPluginInstall => !PluginInstalled && !PluginBusy;
    public bool ShowPluginUninstall => PluginInstalled && !PluginBusy;
    public bool ShowPluginCheckUpdate => PluginInstalled && !PluginUpdateAvailable && !PluginBusy;
    public bool ShowPluginInstallUpdate => PluginInstalled && PluginUpdateAvailable && !PluginBusy;
    public bool ShowPluginRefresh => !PluginBusy;
    public bool HasPluginUpdateCheckStatus => !string.IsNullOrEmpty(PluginUpdateCheckStatus);

    private string? PluginParentDirectory =>
        string.IsNullOrEmpty(_pluginDirectory) ? null : Path.GetDirectoryName(_pluginDirectory);

    /// <summary>Read the installed plugin again, without asking the plugin repository about updates.</summary>
    public void ReadFromDisk() => RefreshInstalledStatus();

    private void RefreshInstalledStatus()
    {
        var installed = _plugin.ReadInstalled(PluginParentDirectory);

        if (installed == null)
        {
            PluginInstalled = false;
            PluginInstallStatusText = "Not installed";
            PluginVersion = "";
            PluginSupportedDriverVersion = "";
            PluginVersionMismatch = false;
            PluginUpdateAvailable = false;
            PluginUpdateCheckStatus = "";
            return;
        }

        PluginInstalled = true;
        PluginVersion = installed.PluginVersion?.ToString() ?? "?";
        PluginInstallStatusText = $"v{PluginVersion} installed";
        PluginSupportedDriverVersion = installed.SupportedDriverVersion?.ToString() ?? "?";
        PluginVersionMismatch = !PenOutputPluginService.IsCompatible(installed);

        RecomputeUpdate();
    }

    /// <summary>Read the installed plugin and have health look again, so an install or removal shows at once and not
    /// on the next background poll (#317). Not for a data load: health runs on that by itself, and doing it here as
    /// well ran the whole check three times over.</summary>
    private void RefreshInstalledStatusAndHealth()
    {
        RefreshInstalledStatus();
        _health.Refresh();
    }

    private async Task FetchLatestAsync()
    {
        _lookup = await _plugin.GetLatestCompatibleAsync();
        _latest = _lookup.Metadata;
        PluginLatestVersion = _latest?.PluginVersion?.ToString() ?? "";
        RecomputeUpdate();
    }

    private void RecomputeUpdate()
    {
        if (!PluginInstalled)
        {
            PluginUpdateAvailable = false;
            return;
        }

        var installed = _plugin.ReadInstalled(PluginParentDirectory);
        PluginUpdateAvailable = WinInkUpdateState.IsUpdateAvailable(
            installed?.PluginVersion, _latest?.PluginVersion);
    }

    [RelayCommand]
    private async Task CheckForUpdate()
    {
        if (PluginBusy) return;
        PluginBusy = true;
        PluginBusyStatus = "Checking for updates...";
        PluginUpdateCheckStatus = "";
        try
        {
            await FetchLatestAsync();
            // Honest status from the typed lookup (#21). An update available → clear. A genuine network/parse
            // failure, or the repo having nothing compatible for this build, shows that reason precisely
            // (never the old "couldn't reach the repository" guess). Otherwise it's simply up to date.
            PluginUpdateCheckStatus = PluginUpdateAvailable
                ? ""
                : _lookup is { } lookup && lookup.Status != PluginLookupStatus.Success
                    ? lookup.StatusMessage
                    : $"Up to date (v{PluginVersion})";
        }
        finally
        {
            PluginBusy = false;
            PluginBusyStatus = "";
        }
    }

    [RelayCommand]
    private async Task RefreshPlugin()
    {
        if (PluginBusy) return;
        PluginBusy = true;
        PluginBusyStatus = "Refreshing...";
        PluginUpdateCheckStatus = "";
        try
        {
            RefreshInstalledStatusAndHealth();
            await FetchLatestAsync();
        }
        finally
        {
            PluginBusy = false;
            PluginBusyStatus = "";
        }
    }

    [RelayCommand]
    private async Task Install() => await InstallOrUpgradeAsync(isUpgrade: false);

    [RelayCommand]
    private async Task InstallUpdate() => await InstallOrUpgradeAsync(isUpgrade: true);

    private async Task InstallOrUpgradeAsync(bool isUpgrade)
    {
        if (PluginBusy) return;
        if (!_session.IsConnected)
        {
            await _dialogs.ShowMessageAsync(DialogTitle,
                "The OpenTabletDriver daemon isn't connected. Start it first, then try again.");
            return;
        }

        PluginBusy = true;
        PluginBusyStatus = isUpgrade ? "Finding latest version..." : "Finding plugin...";
        PluginUpdateCheckStatus = "";
        try
        {
            if (_latest == null)
            {
                _lookup = await _plugin.GetLatestCompatibleAsync();
                _latest = _lookup.Metadata;
            }

            PluginBusyStatus = _latest != null
                ? (isUpgrade ? $"Installing update v{_latest.PluginVersion}..."
                             : $"Installing v{_latest.PluginVersion}...")
                : "Installing bundled plugin...";

            // Online first: the daemon downloads the newest compatible release from the plugin repo.
            bool ok = _latest != null && await _session.Daemon.DownloadPluginAsync(_latest);
            bool bundleIncompatible = false;
            bool loadedNew = false;
            if (ok)
            {
                if (isUpgrade) await _session.RestartDaemonCommand.ExecuteAsync(null);
                else { await _session.Daemon.LoadPluginsAsync(); loadedNew = true; }
            }

            // Offline fallback (#364): if the repo was unreachable or the download failed, install the
            // copy bundled with the app so setup still works without internet.
            if (!ok)
            {
                var outcome = _bundled.EnsureInstalled(_session.PluginDirectory);
                await PluginInstallApplier.ApplyAsync(_session, outcome);
                // Only a real install counts. Incompatible means the bundle was deliberately refused
                // (#739) — treating that as success would report a working plugin that isn't there.
                ok = outcome is PluginInstallOutcome.Installed or PluginInstallOutcome.Updated;
                bundleIncompatible = outcome == PluginInstallOutcome.Incompatible;
                if (outcome == PluginInstallOutcome.Installed) loadedNew = true;
            }

            // A tablet already set to this plugin's mode was left with no output mode while the plugin was
            // missing; sending the settings again builds it (an update restarts the daemon, which does that itself).
            if (loadedNew) await PluginInstallApplier.ResendIfUsedAsync(_session, Backend);

            RefreshInstalledStatusAndHealth();
            await FetchLatestAsync();

            if (!ok)
            {
                // The two failures need different advice: a bundle we refused won't be fixed by
                // reconnecting, and the artist should know the offline copy exists but doesn't fit (#739).
                await _dialogs.ShowMessageAsync(DialogTitle, bundleIncompatible
                    ? $"Couldn't install the {PluginName} plugin. The copy bundled with this build doesn't "
                      + "support its version of OpenTabletDriver, so it wasn't installed. Connect to the "
                      + "internet to fetch a matching version, or update OpenTabletArtist."
                    : $"Couldn't install the {PluginName} plugin. Check your internet connection and try again.");
            }
            else
            {
                // The plugin only delivers pressure/tilt once a tablet is on one of its output modes.
                // Offer to set that here (#361) so install → enable is one flow, not two disconnected steps.
                // Only tablets with no pen mode are offered: a tablet on the other method is switched from
                // its own page or the health card, where the consequences are spelled out.
                var pending = _setup.DetectedTabletsToSwitch(Backend);
                if (pending.Count > 0)
                {
                    var who = pending.Count == 1 ? $"\"{pending[0]}\"" : $"your {pending.Count} connected tablets";
                    var setNow = await _dialogs.ShowConfirmAsync(DialogTitle,
                        $"{PluginName} plugin v{PluginVersion} is installed.\n\n" +
                        $"Set {who} to {ModeName} mode now so pressure and tilt reach your apps?");
                    if (setNow)
                    {
                        var n = await _setup.SetDetectedTabletsToPenOutputAsync(Backend);
                        _health.Refresh();
                        await _dialogs.ShowMessageAsync(DialogTitle,
                            n > 0
                                ? (n == 1 ? $"Your tablet is now set to {ModeName} mode."
                                          : $"{n} tablets are now set to {ModeName} mode.")
                                : "No change was needed.");
                    }
                }
                else
                {
                    await _dialogs.ShowMessageAsync(DialogTitle,
                        $"{PluginName} plugin v{PluginVersion} is now installed.\n\n" +
                        $"Set a tablet's output mode to \"{ModeName}\" to enable pressure and tilt.");
                }
            }
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync(DialogTitle, $"Error: {ex.Message}");
        }
        finally
        {
            PluginBusy = false;
            PluginBusyStatus = "";
        }
    }

    [RelayCommand]
    private async Task Uninstall()
    {
        if (PluginBusy) return;

        var confirmed = await _dialogs.ShowConfirmAsync(
            $"Uninstall {PluginName} Plugin",
            $"This removes the {PluginName} plugin from OpenTabletDriver.\n\n" +
            $"Any tablet using a {ModeName} output mode will fall back to a standard " +
            "pointer mode, and pen pressure/tilt will stop working until you reinstall it.\n\n" +
            "Do you want to proceed?");
        if (!confirmed)
            return;

        PluginBusy = true;
        PluginBusyStatus = "Uninstalling...";
        try
        {
            bool ok;
            try
            {
                ok = await _session.Daemon.UninstallPluginAsync(_pluginDirectory);
            }
            catch
            {
                ok = TryDeletePluginDirectory(_pluginDirectory);
            }

            await _session.Daemon.LoadPluginsAsync();
            RefreshInstalledStatusAndHealth();

            await _dialogs.ShowMessageAsync(DialogTitle,
                ok && !PluginInstalled
                    ? $"The {PluginName} plugin has been uninstalled."
                    : "The plugin could not be fully removed. Check the daemon log for details.");
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync(DialogTitle, $"Error: {ex.Message}");
        }
        finally
        {
            PluginBusy = false;
            PluginBusyStatus = "";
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
