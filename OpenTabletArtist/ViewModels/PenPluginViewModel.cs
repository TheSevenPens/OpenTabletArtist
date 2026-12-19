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
/// What one pen-output plugin's card on driver › plugins can do: install / restore / uninstall
/// Kuuube's "Windows Pen Pointer" or "Windows Ink" plugin and show whether it's installed, compatible with
/// the running driver, the version OTA was tested with, and actually in use by a profile. Every install uses the
/// copy bundled in the release; nothing is downloaded (docs/design/bundled-plugins.md). Moved off the Home page (#317) so Home just flags
/// the issue and directs here. The Plugins tab shows one card per method (docs/design/windows-pen-pointer.md).
/// </summary>
public partial class PenPluginViewModel : ObservableObject, IDisposable
{
    private readonly AppSession _session;
    private readonly IDialogService _dialogs;
    private readonly HealthService _health;
    private readonly PenOutputPluginService _plugin;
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

    private string _pluginDirectory = "";

    public PenPluginViewModel(AppSession session, IDialogService dialogs, HealthService health,
        PenOutputBackend backend = PenOutputBackend.VMultiWindowsInk)
    {
        Backend = backend;
        _plugin = new PenOutputPluginService(backend);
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
    [NotifyPropertyChangedFor(nameof(ShowPluginRestore))]
    private bool _pluginInstalled;
    [ObservableProperty] private string _pluginInstallStatusText = "Checking...";
    [ObservableProperty] private string _pluginVersion = "";
    [ObservableProperty] private string _pluginSupportedDriverVersion = "";
    [ObservableProperty] private bool _pluginVersionMismatch;
    /// <summary>The version bundled in this release, the one OTA was tested with ("" when this build has none).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginRestore))]
    private string _bundledVersion = "";
    /// <summary>The installed plugin is a version other than the bundled one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluginRestore))]
    private bool _isUntestedVersion;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPluginInstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginUninstall))]
    [NotifyPropertyChangedFor(nameof(ShowPluginRestore))]
    [NotifyPropertyChangedFor(nameof(ShowPluginRefresh))]
    private bool _pluginBusy;
    [ObservableProperty] private string _pluginBusyStatus = "";

    /// <summary>Install needs the bundled copy: a build without one (a development build) has nothing to install.</summary>
    public bool ShowPluginInstall => !PluginInstalled && BundledVersion.Length > 0 && !PluginBusy;
    public bool ShowPluginUninstall => PluginInstalled && !PluginBusy;
    /// <summary>Put the tested version back over a different one, or over one that doesn't support the driver.</summary>
    public bool ShowPluginRestore => PluginInstalled && BundledVersion.Length > 0
        && (IsUntestedVersion || PluginVersionMismatch) && !PluginBusy;
    public bool ShowPluginRefresh => !PluginBusy;

    private string? PluginParentDirectory =>
        string.IsNullOrEmpty(_pluginDirectory) ? null : Path.GetDirectoryName(_pluginDirectory);

    /// <summary>Read the installed plugin again, without asking the plugin repository about updates.</summary>
    public void ReadFromDisk() => RefreshInstalledStatus();

    private void RefreshInstalledStatus()
    {
        var bundleDir = BundledPluginInstaller.BundlePath(AppContext.BaseDirectory, Backend);
        var bundled = File.Exists(Path.Combine(bundleDir, "metadata.json"))
            ? BundledPluginInstaller.ReadBundleMetadata(bundleDir)?.PluginVersion : null;
        BundledVersion = bundled?.ToString() ?? "";

        var installed = _plugin.ReadInstalled(PluginParentDirectory);

        if (installed == null)
        {
            PluginInstalled = false;
            PluginInstallStatusText = "Not installed";
            PluginVersion = "";
            PluginSupportedDriverVersion = "";
            PluginVersionMismatch = false;
            IsUntestedVersion = false;
            return;
        }

        PluginInstalled = true;
        PluginVersion = installed.PluginVersion?.ToString() ?? "?";
        PluginInstallStatusText = $"v{PluginVersion} installed";
        PluginSupportedDriverVersion = installed.SupportedDriverVersion?.ToString() ?? "?";
        PluginVersionMismatch = !PenOutputPluginService.IsCompatible(installed);
        IsUntestedVersion = BundledPluginPolicy.IsUntested(installed.PluginVersion, bundled);
    }

    /// <summary>Read the installed plugin and have health look again, so an install or removal shows at once and not
    /// on the next background poll (#317). Not for a data load: health runs on that by itself, and doing it here as
    /// well ran the whole check three times over.</summary>
    private void RefreshInstalledStatusAndHealth()
    {
        RefreshInstalledStatus();
        _health.Refresh();
    }

    [RelayCommand]
    private void RefreshPlugin() => RefreshInstalledStatusAndHealth();

    /// <summary>Install the bundled version, or put it back over a different one. Offline: the copy is in the
    /// release. Replacing a plugin the daemon has loaded restarts the daemon.</summary>
    [RelayCommand]
    private async Task Install()
    {
        if (PluginBusy) return;
        if (!_session.IsConnected)
        {
            await _dialogs.ShowMessageAsync(DialogTitle,
                "The OpenTabletDriver daemon isn't connected. Start it first, then try again.");
            return;
        }

        PluginBusy = true;
        PluginBusyStatus = $"Installing v{BundledVersion}...";
        try
        {
            var ok = await BundledPluginSync.RestoreAsync(_session, Backend);
            RefreshInstalledStatusAndHealth();

            if (!ok)
            {
                await _dialogs.ShowMessageAsync(DialogTitle,
                    $"Couldn't install the {PluginName} plugin. The copy bundled with OpenTabletArtist is missing " +
                    "or doesn't support its version of OpenTabletDriver. Reinstalling OpenTabletArtist puts it back.");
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
