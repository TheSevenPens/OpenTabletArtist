using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Makes pen pressure and tilt "just work" so the user never has to learn about output modes. On each
/// data load it resolves the pen-output method (<see cref="PenOutputMethod.Current"/>: Windows Pen Pointer
/// on PCs that support it, VMulti + Windows Ink otherwise), silently installs that method's plugin when
/// it's missing, and switches detected tablets that have no pen-output mode onto the method's absolute mode.
///
/// <list type="bullet">
/// <item>VMulti + Windows Ink: the mode switch waits for VMulti to be functional, because Windows Ink
/// without its virtual device stops the pointer.</item>
/// <item>Windows Pen Pointer: no driver is needed. The switch stops once the plugin has failed to create
/// its device this session (<see cref="PenPointerFailureMonitor"/>), so a broken PC isn't made worse.</item>
/// <item>Tablets already on Windows Ink are never moved to Windows Pen Pointer silently (design decision 3):
/// health offers that as a one-click recommendation instead.</item>
/// </list>
///
/// Respects per-tablet opt-outs when the user deliberately chose another output mode (#380). Runs only on a
/// connected, app-owned daemon; everything is best-effort so a failure just leaves the manual controls
/// (Advanced → Plugins, the tablet's Fix button) in play.
/// </summary>
public sealed class PenOutputAutoSetup : IDisposable
{
    private readonly AppSession _session;
    private readonly SetupActions _setup;
    private readonly HealthService _health;
    private readonly PenPointerFailureMonitor? _penPointerFailures;
    private readonly Func<PenOutputBackend> _method;

    private bool _busy;
    private readonly Dictionary<PenOutputBackend, int> _installAttempts = new(); // bounded retries per session (#397)

    public PenOutputAutoSetup(AppSession session, HealthService health,
        PenPointerFailureMonitor? penPointerFailures = null, Func<PenOutputBackend>? method = null)
    {
        _session = session;
        _health = health;
        _penPointerFailures = penPointerFailures;
        _method = method ?? (() => PenOutputMethod.Current);
        _setup = new SetupActions(session, session);
        _session.DataLoaded += OnDataLoaded;
        _session.PropertyChanged += OnSessionPropertyChanged;
        PenOutputSettings.Changed += OnPreferenceChanged;
    }

    /// <summary>A new pen input method takes effect now, not at the next data load: install its plugin and
    /// set up tablets that have no pen mode.</summary>
    private void OnPreferenceChanged() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(OnDataLoaded);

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
            var backend = _method();
            var plugin = new PenOutputPluginService(backend);
            await EnsurePluginInstalledAsync(backend, plugin);
            await EnsurePenOutputEnabledAsync(backend, plugin);
        }
        catch { /* best-effort — manual controls remain as a fallback */ }
        finally { _busy = false; }
    }

    private async Task EnsurePluginInstalledAsync(PenOutputBackend backend, PenOutputPluginService plugin)
    {
        if (plugin.ReadInstalled(_session.PluginDirectory) != null) return; // already installed
        var attempts = _installAttempts.GetValueOrDefault(backend);
        if (attempts >= 3) return;                                          // bounded retries (#397)
        _installAttempts[backend] = attempts + 1;

        // Online first (newest compatible from the plugin repo), then the copy bundled with the app.
        var latest = await plugin.GetLatestCompatibleAsync();
        if (latest.Metadata is { } release && await _session.Daemon.DownloadPluginAsync(release))
        {
            await _session.Daemon.LoadPluginsAsync();
            return;
        }
        var outcome = new BundledPluginInstaller(backend).EnsureInstalled(_session.PluginDirectory);
        await PluginInstallApplier.ApplyAsync(_session, outcome);
    }

    private async Task EnsurePenOutputEnabledAsync(PenOutputBackend backend, PenOutputPluginService plugin)
    {
        // The plugin provides the output mode: without it, the mode can't load.
        if (plugin.ReadInstalled(_session.PluginDirectory) == null) return;

        var vmultiFunctional = backend == PenOutputBackend.VMultiWindowsInk && await VMultiIsFunctionalAsync();
        var plan = Plan(backend, PenOutputSettings.Preference, PenOutputMethod.PenPointerSupported,
            vmultiFunctional, _penPointerFailures?.HasFailed == true);
        if (!plan.Switch) return;

        // Delegate the mode-set to the shared SetupActions path (the same one the manual "enable" button
        // uses), passing a filter so tablets the user deliberately opted out of are skipped (#380/#406).
        await _setup.SetDetectedTabletsToPenOutputAsync(backend, t => !WinInkAutoOptOut.IsOptedOut(t),
            plan.ReplaceOtherPenOutput);
    }

    /// <summary>What auto-setup does with the tablets once the plugin is installed.</summary>
    /// <param name="Switch">Whether to switch tablets onto the method's mode at all.</param>
    /// <param name="ReplaceOtherPenOutput">Whether a tablet on the other pen-output method is switched too.</param>
    public readonly record struct SetupPlan(bool Switch, bool ReplaceOtherPenOutput);

    /// <summary>
    /// The decision, pure so it can be tested.
    ///
    /// <list type="bullet">
    /// <item>VMulti + Windows Ink switches only once VMulti is functional. It also moves tablets off Windows
    /// Pen Pointer, but only when Pen Pointer can't be what the user wants: they chose VMulti explicitly, or
    /// this Windows can't run Pen Pointer. An unknown capability is not enough, since a probe failure on a
    /// PC where Pen Pointer works would otherwise undo it.</item>
    /// <item>Windows Pen Pointer switches unless the plugin has failed to start this session. It never
    /// moves tablets off Windows Ink (design decision 3).</item>
    /// </list>
    /// </summary>
    public static SetupPlan Plan(PenOutputBackend backend, PenOutputPreference preference, bool? penPointerSupported,
        bool vmultiFunctional, bool penPointerFailed) => backend switch
    {
        PenOutputBackend.VMultiWindowsInk => new SetupPlan(vmultiFunctional,
            vmultiFunctional && (preference == PenOutputPreference.VMultiWindowsInk || penPointerSupported == false)),
        PenOutputBackend.PenPointer => new SetupPlan(!penPointerFailed, false),
        _ => new SetupPlan(false, false),
    };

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
        PenOutputSettings.Changed -= OnPreferenceChanged;
    }
}
