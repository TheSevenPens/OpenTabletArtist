using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Domain.Health;
using OpenTabletDriver.Desktop.Profiles;
using OtdHealth;
using OtdHealth.Collector;
using OtdInterop;

namespace OpenTabletArtist.Services;

internal static class HealthCollectionAdapter
{
    /// <summary>What the health check reads, taken from what the app already holds. It opens no connection to the
    /// daemon: the check runs at least every 30 seconds, and the daemon tells every client about each client that comes
    /// and goes, including the one that has just gone. Each of those failed and was logged as an error, so a
    /// connection per check filled the console with errors all night.</summary>
    internal static (HealthSources Sources, HealthPolicy Policy) Capture(IConnectionState connection,
        IDeviceData device, bool dataLoaded, DriverConflictMonitor conflicts)
    {
        bool connected = connection.IsConnected;
        var profiles = ProfileInspector.Identify(device.Profiles.Select(p =>
            (JsonConvert.DeserializeObject<Profile>(JsonConvert.SerializeObject(p.Profile))!, p.IsDetected)));
        var optedOut = profiles.Where(p => WinInkAutoOptOut.IsOptedOut(p.Name)).Select(p => p.Id).ToHashSet();
        var pluginDir = device.PluginDirectory;
        var configDir = device.ConfigurationDirectory;
        var version = connection.DaemonVersion;
        // The monitor follows the daemon's log as it is written, so there is no need to read all of it again here.
        var conflict = new ConflictObservation(conflicts.Drivers.Count > 0, conflicts.Drivers.Any(d => d.Blocking));
        IReadOnlyList<DisplayBounds>? displays = null;
        Exception? displayFailure = null;
        try { displays = DisplayEnumerator.Enumerate().Select(d => new DisplayBounds(d.X, d.Y, d.Width, d.Height)).ToArray(); }
        catch (Exception ex) { displayFailure = ex; }
        return (new HealthSources
        {
            Connect = _ => Task.FromResult(connected),
            Version = _ => Task.FromResult(version),
            Profiles = _ => dataLoaded || profiles.Count > 0 ? Task.FromResult(profiles)
                : throw new ProbeUnavailableException("OTA has not loaded daemon data yet."),
            PluginDirectory = _ => Task.FromResult(pluginDir),
            ConfigurationDirectory = _ => Task.FromResult(configDir),
            Displays = _ => displayFailure != null ? throw displayFailure : Task.FromResult(displays!),
            Conflicts = _ => Task.FromResult(conflict),
            MacOSAccess = MacOSAccess,
            // The same cached reading the app's actions use (PenOutputMethod), so a fix and the check agree.
            PenPointerCapability = _ => PenOutputMethod.Capability is { } c ? Task.FromResult(c)
                : throw new ProbeUnavailableException("Couldn't check whether this PC supports Windows Pen Pointer."),
        }, new HealthPolicy
        {
            ExpectedOtdVersion = HealthService.ExpectedOtdVersion,
            ForeignDaemon = connection.IsForeignDaemon,
            DaemonIsManagedButNotSelected = connection.DaemonIsManagedButNotSelected,
            DaemonSourceUnknown = connection.ShowDaemonSourceUnknown,
            RequiredDynamicsFilter = connection.IsAppOwnedDaemon ? PressureCurveProfile.FilterTypeName : null,
            WinInkOptedOutProfileIds = optedOut,
        });
    }

    /// <summary>The one question the app can't answer from what it holds. Asked only on macOS, while no tablet is
    /// detected, so the connection it needs is opened only then.</summary>
    private static async Task<bool> MacOSAccess(CancellationToken ct)
    {
        using var connection = new DiagnosticsConnection();
        var live = LiveHealthSource.Create(connection);
        await live.Connect(ct).ConfigureAwait(false);
        return await live.MacOSAccess(ct).ConfigureAwait(false);
    }

    internal static HealthInputs ToInputs(HealthSnapshot s) => new()
    {
        IsWindows = s.Platform == HealthPlatform.Windows,
        IsMacOS = s.Platform == HealthPlatform.MacOS,
        IsLinux = s.Platform == HealthPlatform.Linux,
        DaemonConnected = s.DaemonConnected,
        DaemonRefused = s.DaemonRefused,
        ForeignDaemon = s.ForeignDaemon,
        DaemonIsManagedButNotSelected = s.DaemonIsManagedButNotSelected,
        DaemonSourceUnknown = s.DaemonSourceUnknown,
        DaemonCannotOpenTablet = s.DaemonCannotOpenTablet,
        DaemonVersion = s.DaemonVersion,
        ExpectedOtdVersion = s.ExpectedOtdVersion,
        WinInkInstalled = s.WinInkInstalled,
        WinInkVersionMismatch = s.WinInkVersionMismatch,
        VMultiInstalled = s.VMultiInstalled,
        PenPointerSupported = s.PenPointerSupported,
        PenPointerLowResolution = s.PenPointerLowResolution,
        WindowsVersion = s.WindowsVersion,
        PenPointerInstalled = s.PenPointerInstalled,
        PenPointerVersionMismatch = s.PenPointerVersionMismatch,
        PenPointerFailed = s.PenPointerFailed,
        HasDriverConflict = s.HasDriverConflict,
        BlockingDriverConflict = s.BlockingDriverConflict,
        RunningElevated = s.RunningElevated,
        LinuxUdevRulesMissing = s.LinuxUdevRulesMissing,
        LinuxUserManagerRunning = s.LinuxUserManagerRunning,
        LinuxConflictingModulesLoaded = s.LinuxConflictingModulesLoaded,
        LinuxConflictingModulesNotBlacklisted = s.LinuxConflictingModulesNotBlacklisted,
        LinuxHidAccess = s.LinuxHidAccess switch
        {
            HidAccessStatus.Blocked => LinuxHidAccess.Blocked,
            HidAccessStatus.PendingRestart => LinuxHidAccess.PendingReboot,
            _ => LinuxHidAccess.Ok,
        },
        Tablets = s.Tablets.Select(t => new TabletHealthInput(t.Name, t.Detected, t.OutputModeIsWinInk,
            (DisplayMappingValidity)t.Mapping, t.NonCardinalRotation, !t.DynamicsWarningRequired,
            t.ConfigIsOverride, t.WinInkOptedOut, t.PenTipDisabled, t.PressureDisabled, t.TiltDisabled, t.Id,
            t.OutputModeIsPenPointer)).ToArray(),
    };
}
