using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Makes pen pressure and tilt "just work" so the user never has to learn about output modes
/// (docs/design/per-tablet-pen-output.md). On each data load it puts detected tablets that have no pen-output
/// mode onto the default method, VMulti + Windows Ink. The plugins themselves are installed by the connect step
/// (<see cref="BundledPluginSync"/>, docs/design/bundled-plugins.md).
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

    private bool _busy;

    public PenOutputAutoSetup(AppSession session, HealthService health)
    {
        _session = session;
        _health = health;
        _setup = new SetupActions(session, session);
        _session.DataLoaded += OnDataLoaded;
    }

    private async void OnDataLoaded()
    {
        // Skip while a previous pass is still applying (each apply reloads → re-fires DataLoaded), and
        // never touch a daemon this app didn't start. Only bother once a tablet is actually present.
        //
        // Positive ownership, not "not foreign" (#742): this changes the output mode, so on a daemon OTA can't
        // identify it would be reconfiguring someone else's driver. Windows only: both pen-output methods are
        // Windows ones. Installing the plugins is not done here: it is the connect step's, with no tablet
        // needed (docs/design/bundled-plugins.md).
        if (_busy || !OperatingSystem.IsWindows()) return;
        if (!_session.IsConnected || !_session.IsAppOwnedDaemon || !_session.HasTablet) return;
        _busy = true;
        try { await EnsureDefaultPenOutputAsync(); }
        catch { /* best-effort — manual controls remain as a fallback */ }
        finally { _busy = false; }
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
    }
}
