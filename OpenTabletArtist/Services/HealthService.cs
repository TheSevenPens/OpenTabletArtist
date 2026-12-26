using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using OtdHealth.Collector;
using OtdInterop;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Domain.Health;

namespace OpenTabletArtist.Services;

/// <summary>
/// Runs the health-check catalog (#317) and exposes the current issues as a live, shared collection.
/// The Home page shows all of them in a "Needs attention" list; individual pages filter the same
/// collection to surface just the issues whose fix lives on that page. Re-evaluated on every daemon
/// data load and connection-state change, so it self-heals when settings change underneath us (e.g.
/// OTD's own UX editing the same daemon).
/// </summary>
// Construction, refresh, event delivery and disposal are owned by the UI thread.
public sealed partial class HealthService : ObservableObject, IDisposable
{
    /// <summary>The OpenTabletDriver release OTA was compiled against — the version of the linked OTD
    /// assembly, which is the pinned submodule tag. Under adoption the connected daemon can be a
    /// different release, so this is the number a mismatch is measured against.</summary>
    internal static string ExpectedOtdVersion { get; } =
        OtdRelease.Version.ToString();

    /// <summary>The settings key that held a daemon location the artist chose, before #930 made OTA
    /// start only the copy it ships.</summary>
    /// <remarks>
    /// Nothing writes this any more and nothing removes it: an unknown key survives a settings write, so
    /// leaving it costs nothing and keeps a downgrade working. It is read here so the artist can be told
    /// their choice is no longer being acted on, which is otherwise invisible until their settings look
    /// wrong (see <see cref="Domain.Health.HealthInputs.IgnoredDaemonPath"/>).
    /// </remarks>
    private const string LegacyUserPathKey = "daemon.userPath";

    private static string LegacyDaemonPath() => AppSettings.Get(LegacyUserPathKey) ?? "";

    /// <summary>Set when the artist says they have read the row about the daemon location OTA no longer
    /// starts from. Deliberately a notice preference rather than a second launch setting, and named to
    /// say so: <see cref="LegacyUserPathKey"/> is kept for rollback, this only remembers that the
    /// explanation landed. It can be retired when the notice is; what happens to the old path is a
    /// separate decision (#941).</summary>
    internal const string LegacyPathNoticeAcknowledgedKey = "daemon.legacyPathNoticeAcknowledged";

    private readonly IConnectionState _connection;
    private readonly IDeviceData _device;
    private CancellationTokenSource? _collectionCancellation;
    private bool _disposed;
    private bool _dataLoaded;
    private PluginVersions _pluginVersions = PluginVersions.Unknown;

    /// <summary>How long the daemon has to keep reporting no tablet before the health page says so. A daemon
    /// this app has just started reports none until it finishes detecting, a second or two on, so without the
    /// wait the HEALTH badge would flash on every launch of an app whose tablet is plugged in.</summary>
    internal static readonly TimeSpan NoTabletSettleDefault = TimeSpan.FromSeconds(6);

    private readonly TimeSpan _noTabletSettle;
    // Set once "no tablet" has held for the settle time; cleared the moment a tablet is seen or the daemon goes.
    private bool _noTabletSettled;
    private CancellationTokenSource? _noTabletTimer;
    private readonly Func<CancellationToken, Task<HealthAnalysisReport>>? _collectForTest;
    internal Task CurrentCollection { get; private set; } = Task.CompletedTask;
    /// <summary>The last real collection report, before developer overrides or presentation.</summary>
    public HealthAnalysisReport? Analysis { get; private set; }

    /// <summary>The collected snapshot with what is observed live merged in: today, a Windows Pen Pointer
    /// failure the daemon logged after the collection ran. Null until the first report. The Health findings
    /// and the Plugins page's readiness both read this, so neither can call something ready that the other
    /// calls broken (#1095); <see cref="Analysis"/> keeps the collection's own evidence unchanged. Raises a
    /// change whenever either source changes.</summary>
    public OtdHealth.HealthSnapshot? EffectiveSnapshot => Analysis?.Snapshot is { } collected
        ? collected with { PenPointerFailed = collected.PenPointerFailed || _penPointerFailures?.HasFailed == true }
        : null;
    private readonly DriverConflictMonitor _conflicts;

    /// <summary>Active issues, worst severity first (see <see cref="HealthEvaluator"/>).</summary>
    public ObservableCollection<HealthIssue> Issues { get; } = new();

    [ObservableProperty] private bool _hasIssues;

    /// <summary>The health check was started and did not produce a report (it threw). Cleared when the next one
    /// starts. Without it a check that failed outright looked like one that had not answered yet, and the card
    /// said "checking" for good (#1060).</summary>
    [ObservableProperty] private bool _collectionFailed;

    public HealthService(IConnectionState connection, IDeviceData device, DriverConflictMonitor conflicts,
        PenPointerFailureMonitor? penPointerFailures = null)
        : this(connection, device, conflicts, null, penPointerFailures: penPointerFailures) { }

    internal HealthService(IConnectionState connection, IDeviceData device, DriverConflictMonitor conflicts,
        Func<CancellationToken, Task<HealthAnalysisReport>>? collectForTest,
        TimeSpan? noTabletSettle = null, PenPointerFailureMonitor? penPointerFailures = null)
    {
        _penPointerFailures = penPointerFailures;
        _noTabletSettle = noTabletSettle ?? NoTabletSettleDefault;
        _collectForTest = collectForTest;
        _connection = connection;
        _device = device;
        _conflicts = conflicts;

        _device.DataLoaded += OnDataLoaded;
        _connection.PropertyChanged += OnConnectionChanged;
        _conflicts.PropertyChanged += OnConflictsChanged;
        _conflicts.Drivers.CollectionChanged += OnConflictDriversChanged;
        DeveloperSettings.Instance.PropertyChanged += OnDeveloperSettingsChanged;
        if (_penPointerFailures != null) _penPointerFailures.PropertyChanged += OnPenPointerFailuresChanged;
        Reevaluate();
    }

    private readonly PenPointerFailureMonitor? _penPointerFailures;

    private void OnPenPointerFailuresChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PenPointerFailureMonitor.HasFailed)) return;
        OnPropertyChanged(nameof(EffectiveSnapshot));
        Reevaluate();
    }

    // Inducing/clearing a synthetic warning or forcing a real one from the Developer tab re-runs the
    // catalog immediately (everything except the tab-visibility toggles affects health).
    private void OnDeveloperSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DeveloperSettings.AffectsHealth(e.PropertyName)) Reevaluate();
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IConnectionState.IsConnected)
            // Refusing a daemon moves this and not IsConnected, so without it the card explaining why
            // nothing is connected would not appear until something else happened to re-run the catalog.
            or nameof(IConnectionState.IsDaemonRefused)
            or nameof(IConnectionState.ConnectionStatus)
            or nameof(IConnectionState.IsDaemonExeMissing)
            or nameof(IConnectionState.IsForeignDaemon)
            // Which of two sentences the driver card prints (#882), and it is not implied by ownership:
            // an External -> External change moves this and not that, so without it the card would keep
            // the previous wording until some later refresh happened to correct it.
            or nameof(IConnectionState.DaemonIsManagedButNotSelected)
            // The connect step has put the plugins in place, so what Health reads about them is now the answer.
            or nameof(IConnectionState.BundledPluginsChecked))
            Reevaluate();
    }

    private void OnConflictsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DriverConflictMonitor.HasConflicts)) Reevaluate();
    }

    private void OnConflictDriversChanged(object? sender, NotifyCollectionChangedEventArgs e) => Reevaluate();

    /// <summary>Force an immediate re-evaluation. Call after an action that changes health-relevant
    /// state without a daemon reload (e.g. installing/uninstalling the Windows Ink plugin), so the
    /// catalog updates at once instead of on the next background poll.</summary>
    public void Refresh() => Reevaluate();

    /// <summary>Re-collect now and return the report that collection produced, or null if it produced
    /// none (it failed, or the service was disposed). For a caller that changed something the report
    /// describes and needs the answer after the change, such as the VMulti page after an install. Never
    /// returns the report from before the call: <see cref="Analysis"/> is replaced or the result is null.</summary>
    public async Task<HealthAnalysisReport?> RefreshAsync()
    {
        var before = Analysis;
        Reevaluate();
        var report = await LatestAnalysisAsync();
        return ReferenceEquals(report, before) ? null : report;
    }

    /// <summary>The report from the collection in flight, waiting for it (and for any collection that
    /// supersedes it) to finish; the last report when none is running. For a caller that must not act on
    /// a view older than the event it is reacting to, such as Windows Ink auto-setup on a data load.</summary>
    public async Task<HealthAnalysisReport?> LatestAnalysisAsync()
    {
        Task seen;
        do
        {
            seen = CurrentCollection;
            await seen.ConfigureAwait(true);
        } while (!ReferenceEquals(seen, CurrentCollection));
        return Analysis;
    }

    /// <summary>Issues whose fix lives in <paramref name="area"/> (optionally for one tablet) — used by a
    /// page to surface just the issues relevant to it, from the same shared catalog.</summary>
    public IEnumerable<HealthIssue> IssuesFor(RemediationArea area, string? tabletName = null) =>
        Issues.Where(i => i.Remediation is { } r
            && r.Area == area
            && (tabletName == null || string.Equals(r.TabletName, tabletName, StringComparison.OrdinalIgnoreCase)));

    private void OnDataLoaded() { _dataLoaded = true; Reevaluate(); }

    private void Reevaluate()
    {
        if (_disposed) return;
        if (!_connection.IsConnected) { _dataLoaded = false; Analysis = null; OnPropertyChanged(nameof(EffectiveSnapshot)); }
        TrackNoTablet();
        // Ownership and app notices react immediately. Capture detaches profiles and reads display
        // bounds on the UI thread; the collector then runs its probe delegates on worker threads.
        // Discard obsolete results before publishing them back on the captured UI context.
        PublishIssues();
        _collectionCancellation?.Cancel();
        _collectionCancellation = new CancellationTokenSource();
        CollectionFailed = false;
        CurrentCollection = CollectAsync(_collectionCancellation);
    }

    /// <summary>Starts, keeps or cancels the wait before "no tablet" is believed. It counts only while the daemon
    /// is connected, has loaded, and shows no tablet; anything else ends it, so a tablet that appears within the
    /// wait means the card never showed.</summary>
    private void TrackNoTablet()
    {
        bool none = _connection.IsConnected && _dataLoaded && _device.DetectedTablets.Count == 0;
        if (!none)
        {
            CancelNoTabletTimer();
            _noTabletSettled = false;
            return;
        }
        if (_noTabletSettled || _noTabletTimer != null) return; // already believed, or already waiting
        if (_noTabletSettle <= TimeSpan.Zero) { _noTabletSettled = true; return; }

        var timer = _noTabletTimer = new CancellationTokenSource();
        _ = SettleNoTabletAsync(timer);
    }

    private async Task SettleNoTabletAsync(CancellationTokenSource timer)
    {
        try { await Task.Delay(_noTabletSettle, timer.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        // Back on the UI thread, which owns this service and the collection it publishes to.
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || timer.IsCancellationRequested) return;
            _noTabletTimer = null;
            _noTabletSettled = true;
            PublishIssues();
        });
    }

    private void CancelNoTabletTimer()
    {
        var timer = _noTabletTimer;
        _noTabletTimer = null;
        if (timer == null) return;
        timer.Cancel();
        timer.Dispose();
    }

    private async Task CollectAsync(CancellationTokenSource cancellation)
    {
        using (cancellation)
        {
            try
            {
                HealthAnalysisReport report;
                if (_collectForTest != null) report = await _collectForTest(cancellation.Token);
                else
                {
                    var (sources, policy) = HealthCollectionAdapter.Capture(_connection, _device, _dataLoaded, _conflicts);
                    var pluginDir = _device.PluginDirectory;
                    report = await HealthCollector.CollectAsync(sources, policy, cancellationToken: cancellation.Token);
                    var versions = await Task.Run(() => PluginVersions.Read(AppContext.BaseDirectory, pluginDir), cancellation.Token);
                    if (!_disposed && !cancellation.IsCancellationRequested) _pluginVersions = versions;
                }
                if (_disposed || cancellation.IsCancellationRequested) return;
                Analysis = report;
                OnPropertyChanged(nameof(Analysis));
                OnPropertyChanged(nameof(EffectiveSnapshot));
                PublishIssues();
            }
            catch (Exception ex)
            {
                AppLog.Warn("Health collection failed.", ex);
                // A collection that was replaced by a newer one, or whose service is gone, did not fail: its
                // successor is the one that will say.
                if (!_disposed && !cancellation.IsCancellationRequested) CollectionFailed = true;
            }
            finally
            {
                if (ReferenceEquals(_collectionCancellation, cancellation)) _collectionCancellation = null;
            }
        }
    }

    private void PublishIssues()
    {
        var shown = HealthEvaluator.Evaluate(GatherInputs(applyDeveloper: true));

        IReadOnlyList<HealthIssue> next;
        if (!DeveloperSettings.Instance.HasActiveHealthOverride)
        {
            next = shown; // no developer overrides in play — nothing is synthetic
        }
        else
        {
            // Tag issues that are ONLY present because a Developer toggle forced them (i.e. not in the
            // catalog computed from real state) so Home can offer the hidden right-click dismiss. An issue
            // that's both real and forced stays untagged — dismissing couldn't remove it anyway.
            var realIds = HealthEvaluator.Evaluate(GatherInputs(applyDeveloper: false))
                .Select(i => i.Id).ToHashSet();
            next = shown
                .Select(i => realIds.Contains(i.Id) ? i : i with { IsDeveloperInduced = true })
                .ToList();
        }

        if (next.SequenceEqual(Issues)) return; // records compare by value — skip a no-op rebuild
        Issues.Clear();
        foreach (var issue in next) Issues.Add(issue);
        HasIssues = Issues.Count > 0;
    }

    /// <summary>The connected tablets whose pen waits for a button (#471). None on a driver without the filter:
    /// the pen draws normally there, whatever is saved.</summary>
    private IReadOnlyList<ButtonGateInput> ButtonGates() => _device.HasButtonGate == false ? [] :
        _device.Profiles.Where(p => p.IsDetected)
            .Select(p => (p.Profile, Button: ButtonGateProfile.Read(p.Profile)))
            .Where(p => p.Button > 0)
            .Select(p => new ButtonGateInput(p.Profile.Tablet, p.Button,
                PenLacksButton: p.Button > p.Profile.BindingSettings.PenButtons.Count))
            .ToList();

    // applyDeveloper=false yields the catalog from real state only (used to tell which shown issues are
    // synthetic); true layers the Developer-tab induce/force overrides on top.
    private HealthInputs GatherInputs(bool applyDeveloper)
    {
        var collected = HealthCollectionAdapter.ToInputs(EffectiveSnapshot ?? new OtdHealth.HealthSnapshot
        {
            Platform = HostProbes.Platform,
        });
        var tablets = collected.Tablets.ToList();
        var inputs = collected with
        {
            DaemonConnected = _connection.IsConnected,
            DaemonRefused = _connection.IsDaemonRefused,
            ForeignDaemon = _connection.IsForeignDaemon,
            DaemonIsManagedButNotSelected = _connection.DaemonIsManagedButNotSelected,
            DaemonSourceUnknown = _connection.ShowDaemonSourceUnknown,
            DaemonVersion = _connection.DaemonVersion,
            ExpectedOtdVersion = ExpectedOtdVersion,
            // Re-read live as well as settled: a tablet that has just appeared must not wait for the timer's
            // own cancellation to take the card down.
            NoTabletDetected = _noTabletSettled && _connection.IsConnected && _device.DetectedTablets.Count == 0,
            ButtonGates = ButtonGates(),
            IgnoredDaemonPath = LegacyDaemonPath(),
            LegacyPathNoticeAcknowledged = AppSettings.Get(LegacyPathNoticeAcknowledgedKey) == "true",
            ConnectedDaemonPath = _connection.DaemonSourcePath,
            TrayHostUnavailable = DesktopTrayEnvironment.TrayHostUnavailable,
            SettingsLoad = AppSettings.LoadOutcome.Status,
            SettingsBackupName = AppSettings.LoadOutcome.BackupName,
            // Already merged into EffectiveSnapshot; said again for the moment before the first report.
            PenPointerFailed = collected.PenPointerFailed || _penPointerFailures?.HasFailed == true,
            WinInkBundledVersion = _pluginVersions.WinInkBundled,
            WinInkUntestedVersion = _pluginVersions.WinInkUntested,
            PenPointerBundledVersion = _pluginVersions.PenPointerBundled,
            PenPointerUntestedVersion = _pluginVersions.PenPointerUntested,
        };
        // Until the connect step has run on OTA's own daemon, say nothing about the plugins: it is about to install
        // or replace them, and a "not installed" card shown now would flash on every start
        // (docs/design/bundled-plugins.md).
        if (_connection.IsAppOwnedDaemon && !_connection.BundledPluginsChecked)
            inputs = inputs with
            {
                WinInkInstalled = null,
                WinInkVersionMismatch = false,
                WinInkUntestedVersion = "",
                PenPointerInstalled = null,
                PenPointerVersionMismatch = false,
                PenPointerUntestedVersion = "",
            };
        if (!applyDeveloper) return inputs;

        var dev = DeveloperSettings.Instance;
        var induced = new List<HealthSeverity>();
        if (dev.InduceBroken) induced.Add(HealthSeverity.Broken);
        if (dev.InduceMisconfigured) induced.Add(HealthSeverity.Misconfigured);
        if (dev.InduceRecommendation) induced.Add(HealthSeverity.Recommendation);

        // Force actual per-tablet warnings by adding a synthetic detected tablet so the real issues emit
        // with their true copy (their Fix deep-links to "Sample Tablet", a harmless no-op when absent).
        if (dev.ForceTabletNoPenMode)
            tablets.Add(new TabletHealthInput("Sample Tablet", Detected: true, OutputModeIsWinInk: false));
        // Both need a tablet on Windows Pen Pointer: the failure matters only to one, and the unavailable
        // finding is about one.
        if (dev.ForceTabletPenPointerUnavailable || dev.ForcePenPointerFailed)
            tablets.Add(new TabletHealthInput("Sample Tablet", Detected: true, OutputModeIsWinInk: false,
                OutputModeIsPenPointer: true));
        if (dev.ForceTabletMappingOffScreen)
            tablets.Add(new TabletHealthInput("Sample Tablet", Detected: true, OutputModeIsWinInk: true,
                DisplayMappingValidity.OffScreen));
        if (dev.ForceTabletMappingCustom)
            tablets.Add(new TabletHealthInput("Sample Tablet", Detected: true, OutputModeIsWinInk: true,
                DisplayMappingValidity.Custom));
        if (dev.ForceTabletConfigOverride)
            tablets.Add(new TabletHealthInput("Sample Tablet", Detected: true, OutputModeIsWinInk: true,
                ConfigIsOverride: true));
        // All four artist-pen-behavior offenders on one sample tablet, so the multi-link card shows in full.
        if (dev.ForceArtistPenBehavior)
            tablets.Add(new TabletHealthInput("Sample Tablet", Detected: true, OutputModeIsWinInk: false,
                WinInkOptedOut: true, PenTipDisabled: true, PressureDisabled: true, TiltDisabled: true));

        // OR-in the scalar force flags so each real catalog entry appears with its exact UX.
        return inputs with
        {
            DaemonConnected = inputs.DaemonConnected || dev.ForceForeignDaemon,
            ForeignDaemon = inputs.ForeignDaemon || dev.ForceForeignDaemon,
            WinInkInstalled = dev.ForceWinInkNotInstalled ? false : inputs.WinInkInstalled,
            WinInkVersionMismatch = inputs.WinInkVersionMismatch || dev.ForceWinInkVersionMismatch,
            VMultiInstalled = dev.ForceVMultiNotInstalled ? false : inputs.VMultiInstalled,
            // Display-only: these change what the checks expect, never what a Fix does.
            PenPointerSupported = dev.ForcePenPointerSupported || dev.ForcePenPointerLowResolution ? true
                : dev.ForcePenPointerUnsupported || dev.ForceTabletPenPointerUnavailable ? false
                : inputs.PenPointerSupported,
            PenPointerLowResolution = inputs.PenPointerLowResolution || dev.ForcePenPointerLowResolution,
            PenPointerInstalled = dev.ForcePenPointerNotInstalled ? false
                : (dev.ForcePenPointerSupported && inputs.PenPointerInstalled == null) ? true : inputs.PenPointerInstalled,
            PenPointerVersionMismatch = inputs.PenPointerVersionMismatch || dev.ForcePenPointerVersionMismatch,
            PenPointerFailed = inputs.PenPointerFailed || dev.ForcePenPointerFailed,
            HasDriverConflict = inputs.HasDriverConflict || dev.ForceDriverConflict,
            RunningElevated = inputs.RunningElevated || dev.ForceRunningElevated,
            TrayHostUnavailable = inputs.TrayHostUnavailable || dev.ForceTrayHostUnavailable,
            Tablets = tablets,
            InducedSeverities = induced,
        };
    }

    public void Dispose()
    {
        _disposed = true;
        CancelNoTabletTimer();
        _collectionCancellation?.Cancel();
        _device.DataLoaded -= OnDataLoaded;
        _connection.PropertyChanged -= OnConnectionChanged;
        _conflicts.PropertyChanged -= OnConflictsChanged;
        _conflicts.Drivers.CollectionChanged -= OnConflictDriversChanged;
        DeveloperSettings.Instance.PropertyChanged -= OnDeveloperSettingsChanged;
        if (_penPointerFailures != null) _penPointerFailures.PropertyChanged -= OnPenPointerFailuresChanged;
    }
}
