using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Makes pen pressure and tilt "just work" so the user never has to learn about output modes
/// (docs/design/per-tablet-pen-output.md). On each data load it silently installs both pen-output plugins
/// when missing (Windows Ink, and Windows Pen Pointer where this Windows may run it), and puts detected
/// tablets that have no pen-output mode onto the default method, VMulti + Windows Ink.
///
/// <list type="bullet">
/// <item>The mode switch waits for VMulti to be functional, because Windows Ink without its virtual device
/// stops the pointer.</item>
/// <item>The method is per tablet and the user's to change (tablet › basics): auto-setup never moves a
/// tablet from one method to the other.</item>
/// </list>
///
/// Respects per-tablet opt-outs when the user deliberately chose another output mode (#380). Runs only on a
/// connected, app-owned daemon; everything is best-effort so a failure just leaves the manual controls
/// (driver › plugins, the tablet's basics tab) in play.
/// </summary>
public sealed class PenOutputAutoSetup : IDisposable
{
    private readonly AppSession _session;
    private readonly SetupActions _setup;
    private readonly HealthService _health;
    private readonly Func<bool?> _penPointerSupported;

    private bool _busy;
    private readonly Dictionary<PenOutputBackend, int> _installAttempts = new(); // bounded retries per session (#397)

    public PenOutputAutoSetup(AppSession session, HealthService health, Func<bool?>? penPointerSupported = null)
    {
        _session = session;
        _health = health;
        _penPointerSupported = penPointerSupported ?? (() => PenOutputMethod.PenPointerSupported);
        _setup = new SetupActions(session, session);
        _session.DataLoaded += OnDataLoaded;
        _session.PropertyChanged += OnSessionPropertyChanged;
    }

    private void OnSessionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Fresh connect → allow another install attempt (#397).
        if (e.PropertyName == nameof(AppSession.IsConnected) && _session.IsConnected)
            _installAttempts.Clear();
    }

    private async void OnDataLoaded()
    {
        // Skip while a previous pass is still applying (each apply reloads → re-fires DataLoaded), and
        // never touch a daemon this app didn't start. Only bother once a tablet is actually present.
        //
        // Positive ownership, not "not foreign" (#742): this installs a plugin and changes the output
        // mode, so on a daemon OTA can't identify it would be reconfiguring someone else's driver.
        // Windows only: both pen-output plugins are Windows plugins.
        if (_busy || !OperatingSystem.IsWindows()) return;
        if (!_session.IsConnected || !_session.IsAppOwnedDaemon || !_session.HasTablet) return;
        _busy = true;
        try
        {
            var loaded = new List<PenOutputBackend>();
            foreach (var backend in PluginsToInstall(_penPointerSupported()))
            {
                try { if (await EnsurePluginInstalledAsync(backend, new PenOutputPluginService(backend))) loaded.Add(backend); }
                catch (Exception ex) { AppLog.Warn($"Couldn't install the {PenOutput.PluginName(backend)} plugin.", ex); }
            }
            var defaulted = await EnsureDefaultPenOutputAsync();
            if (loaded.Count > 0) await AfterPluginsLoadedAsync(loaded, defaulted);
        }
        catch { /* best-effort — manual controls remain as a fallback */ }
        finally { _busy = false; }
    }

    /// <summary>The plugins auto-setup keeps installed: both, except Windows Pen Pointer on a Windows known
    /// not to run it. An unknown capability still installs it: the plugin is harmless, and the user may pick
    /// it. Pure so it can be tested.</summary>
    internal static IReadOnlyList<PenOutputBackend> PluginsToInstall(bool? penPointerSupported) =>
        penPointerSupported == false
            ? [PenOutputBackend.VMultiWindowsInk]
            : [PenOutputBackend.VMultiWindowsInk, PenOutputBackend.PenPointer];

    /// <summary>
    /// After this pass loaded plugins the daemon didn't have: build the output modes that were waiting for them,
    /// and check health again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A tablet whose settings already name a mode from one of these plugins was set up with no output mode,
    /// and loading the plugin doesn't revisit it, so the settings are sent again. Not when setting the
    /// default mode just applied them: that apply changed them, so it already rebuilt every mode.
    /// </para>
    /// <para>
    /// Health was collected on the data load that started this pass, before the installs, and nothing else
    /// re-collects it until the next load, up to 30 seconds later. It went on reporting the plugins as
    /// missing for that long, which looked like the install had failed and sent people to install them by
    /// hand.
    /// </para>
    /// </remarks>
    private async Task AfterPluginsLoadedAsync(IReadOnlyList<PenOutputBackend> loaded, int defaulted)
    {
        if (defaulted == 0)
        {
            foreach (var backend in loaded)
                if (await PluginInstallApplier.ResendIfUsedAsync(_session, backend)) break; // one send builds all
        }
        _health.Refresh();
    }

    /// <summary>Installs the plugin when it's missing. True when the daemon loaded a plugin it didn't have; false
    /// when it was already there, nothing could be installed, or an update restarted the daemon (a restart
    /// rebuilds every output mode and re-collects health by itself).</summary>
    private async Task<bool> EnsurePluginInstalledAsync(PenOutputBackend backend, PenOutputPluginService plugin)
    {
        if (plugin.ReadInstalled(_session.PluginDirectory) != null) return false; // already installed
        var attempts = _installAttempts.GetValueOrDefault(backend);
        if (attempts >= 3) return false;                                          // bounded retries (#397)
        _installAttempts[backend] = attempts + 1;

        // Online first (newest compatible from the plugin repo), then the copy bundled with the app.
        var latest = await plugin.GetLatestCompatibleAsync();
        if (latest.Metadata is { } release && await _session.Daemon.DownloadPluginAsync(release))
        {
            await _session.Daemon.LoadPluginsAsync();
            return true;
        }
        var outcome = new BundledPluginInstaller(backend).EnsureInstalled(_session.PluginDirectory);
        await PluginInstallApplier.ApplyAsync(_session, outcome);
        return outcome == PluginInstallOutcome.Installed;
    }

    /// <summary>Puts detected tablets on no pen mode onto the default method. Returns how many it moved; when
    /// any, it applied the settings.</summary>
    private async Task<int> EnsureDefaultPenOutputAsync()
    {
        if (await DefaultModePathAsync() == null) return 0;

        // Delegate the mode-set to the shared SetupActions path (the same one the manual "enable" button
        // uses), passing a filter so tablets the user deliberately opted out of are skipped (#380/#406).
        // Only tablets on no pen mode are touched: a tablet on either method keeps it.
        return await _setup.SetDetectedTabletsToPenOutputAsync(PenOutput.DefaultBackend, t => !WinInkAutoOptOut.IsOptedOut(t));
    }

    /// <summary>The output mode a new tablet is given, or null where it wouldn't work.</summary>
    public async Task<string?> DefaultModePathAsync()
    {
        if (!OperatingSystem.IsWindows()) return null;
        const PenOutputBackend backend = PenOutput.DefaultBackend;
        // The plugin provides the output mode: without it, the mode can't load. And Windows Ink without a
        // working VMulti stops the pointer, so wait for the driver.
        if (new PenOutputPluginService(backend).ReadInstalled(_session.PluginDirectory) == null) return null;
        return await VMultiIsFunctionalAsync() ? PenOutput.AbsoluteModePath(backend) : null;
    }

    /// <summary>Whether the virtual pen has a working HID control channel, from the shared health report
    /// rather than a probe of our own, so this agrees with Home and the VMulti page. Waits for the
    /// collection this data load started: acting on an older report would read VMulti as missing on the
    /// first load after connecting, and nothing re-runs this until the next data load.</summary>
    internal async Task<bool> VMultiIsFunctionalAsync() =>
        VMultiStatus.From(await _health.LatestAnalysisAsync()).Functional;

    public void Dispose()
    {
        _session.DataLoaded -= OnDataLoaded;
        _session.PropertyChanged -= OnSessionPropertyChanged;
    }
}
