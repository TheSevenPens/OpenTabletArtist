using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdHealth;
using OtdHealth.Collector;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The Health findings and ADVANCED → PLUGINS' pen-output readiness read one set of facts: the collected
/// snapshot with live observations merged in (#1095). Driven through the real <see cref="HealthService"/>,
/// <see cref="PenPointerFailureMonitor"/> and <see cref="PenOutputStatusViewModel"/>, with a collection that
/// keeps returning the same frozen report, as a slow or stale one would.
/// </summary>
public class PenReadinessIntegrationTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static HealthAnalysisReport Frozen() => new(new HealthSnapshot
    {
        Platform = HealthPlatform.Windows,
        DaemonConnected = true,
        WinInkInstalled = true,
        VMultiInstalled = true,
        PenPointerSupported = true,
        PenPointerInstalled = true,
        Tablets = [new("Huion HS611", true, false, OutputModeIsPenPointer: true)],
    }, [], []);

    private sealed class Rig : IDisposable
    {
        public FakeConnectionState Connection { get; } = new() { IsConnected = true };
        public PenPointerFailureMonitor Failures { get; } = new();
        public HealthService Health { get; }
        public PenOutputStatusViewModel Status { get; }
        public int Collections;

        public Rig()
        {
            Health = new HealthService(Connection, new FakeDeviceData(), new DriverConflictMonitor(),
                _ => { Collections++; return Task.FromResult(Frozen()); }, penPointerFailures: Failures);
            Status = new PenOutputStatusViewModel(new object(), new object(), Health);
        }

        public bool HealthSaysFailed => Health.Issues.Any(i => i.Id == "penpointer.failed");

        public void Dispose()
        {
            Status.Dispose();
            Health.Dispose();
            Failures.Dispose();
        }
    }

    [Fact]
    public async Task ALiveFailure_ReachesHealthAndPlugins_AndAFrozenCollectionDoesNotUndoIt()
    {
        using var rig = new Rig();
        await rig.Health.CurrentCollection.WaitAsync(Patience);
        Assert.True(rig.Status.PenPointer.Ready);
        Assert.False(rig.HealthSaysFailed);
        int before = rig.Collections;

        rig.Failures.HasFailed = true;
        // Both say so at once, before any new collection has finished.
        Assert.True(rig.HealthSaysFailed);
        Assert.False(rig.Status.PenPointer.Ready);
        Assert.StartsWith("Not working", rig.Status.PenPointer.Summary);

        // The failure started a new collection; it returns the same frozen "all fine" report.
        await rig.Health.CurrentCollection.WaitAsync(Patience);
        Assert.True(rig.Collections > before, "the failure re-ran the collection");
        Assert.True(rig.HealthSaysFailed);
        Assert.False(rig.Status.PenPointer.Ready);
        Assert.True(rig.Health.EffectiveSnapshot!.PenPointerFailed);
        Assert.False(rig.Health.Analysis!.Snapshot.PenPointerFailed); // the collection's own evidence is kept
    }

    [Fact]
    public async Task ACleanReconnect_ClearsTheFailure_InBoth()
    {
        using var rig = new Rig();
        await rig.Health.CurrentCollection.WaitAsync(Patience);
        rig.Failures.HasFailed = true;
        await rig.Health.CurrentCollection.WaitAsync(Patience);
        Assert.False(rig.Status.PenPointer.Ready);

        // A reconnect whose buffered log is clean clears the monitor (see PenPointerFailureMonitorTests).
        rig.Failures.HasFailed = false;
        await rig.Health.CurrentCollection.WaitAsync(Patience);

        Assert.False(rig.HealthSaysFailed);
        Assert.True(rig.Status.PenPointer.Ready);
    }
}
