using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Logging;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The daemon log watcher behind the penpointer.failed health card.</summary>
public class PenPointerFailureMonitorTests
{
    private static readonly LogMessage MissingExport = new()
    {
        Group = "EntryPointNotFoundException",
        Level = LogLevel.Error,
        Message = "Unable to find an entry point named 'CreateSyntheticPointerDevice2' in DLL 'user32.dll'.",
    };

    private static readonly LogMessage Ordinary = new() { Group = "Detect", Level = LogLevel.Info, Message = "Tablet found" };

    private sealed class FakeLog(params LogMessage[] buffered) : IDaemonLogSource
    {
        public List<LogMessage> Buffered { get; } = new(buffered);
        public event Action<LogMessage>? LogReceived;
        public void Send(LogMessage m) => LogReceived?.Invoke(m);
        public Task<List<LogMessage>> GetCurrentLogAsync() => Task.FromResult(new List<LogMessage>(Buffered));
    }

    private static async Task Settle(Func<bool> until)
    {
        for (var i = 0; i < 200 && !until(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task SeedsFromTheBufferedLog()
    {
        using var monitor = new PenPointerFailureMonitor(new FakeLog(Ordinary, MissingExport),
            new FakeConnectionState { IsConnected = true });
        await Settle(() => monitor.HasFailed);
        Assert.True(monitor.HasFailed);
    }

    [AvaloniaFact]
    public async Task FollowsLiveMessages_AndIgnoresOrdinaryOnes()
    {
        var log = new FakeLog();
        using var monitor = new PenPointerFailureMonitor(log, new FakeConnectionState { IsConnected = true });
        log.Send(Ordinary);
        await Settle(() => false);
        Assert.False(monitor.HasFailed);

        log.Send(MissingExport);
        await Settle(() => monitor.HasFailed);
        Assert.True(monitor.HasFailed);
    }

    [AvaloniaFact]
    public async Task AReconnectWithACleanLog_ClearsIt()
    {
        var log = new FakeLog(MissingExport);
        var connection = new FakeConnectionState { IsConnected = true };
        using var monitor = new PenPointerFailureMonitor(log, connection);
        await Settle(() => monitor.HasFailed);
        Assert.True(monitor.HasFailed);

        log.Buffered.Clear();
        connection.IsConnected = false;
        connection.IsConnected = true;
        await Settle(() => !monitor.HasFailed);
        Assert.False(monitor.HasFailed);
    }

    // ── A seed is a snapshot: it must not undo what was learnt after it began (#1096) ──────────────

    /// <summary>A log whose buffered-log replies the test completes by hand, in any order.</summary>
    internal sealed class DelayedLog : IDaemonLogSource
    {
        public List<TaskCompletionSource<List<LogMessage>>> Pending { get; } = new();
        public event Action<LogMessage>? LogReceived;
        public void Send(LogMessage m) => LogReceived?.Invoke(m);
        public Task<List<LogMessage>> GetCurrentLogAsync()
        {
            var tcs = new TaskCompletionSource<List<LogMessage>>();
            Pending.Add(tcs);
            return tcs.Task;
        }
    }

    /// <summary>Let posted work and continuations run, without waiting on any condition.</summary>
    internal static async Task Drain()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task ALiveFailure_DuringACleanSeed_StaysLatched()
    {
        var log = new DelayedLog();
        using var monitor = new PenPointerFailureMonitor(log, new FakeConnectionState { IsConnected = true });
        Assert.Single(log.Pending); // the seed is in flight

        log.Send(MissingExport);
        await Drain();
        Assert.True(monitor.HasFailed);

        log.Pending[0].SetResult([Ordinary]); // the older, clean snapshot finishes last
        await Drain();
        Assert.True(monitor.HasFailed);
    }

    [AvaloniaFact]
    public async Task TwoReconnectSeeds_FinishingInReverseOrder_LeaveTheNewestConnectionsAnswer()
    {
        var log = new DelayedLog();
        var connection = new FakeConnectionState { IsConnected = true };
        using var monitor = new PenPointerFailureMonitor(log, connection);
        connection.IsConnected = false;
        connection.IsConnected = true;
        Assert.Equal(2, log.Pending.Count);

        log.Pending[1].SetResult([Ordinary]);       // the newest connection: clean
        await Drain();
        log.Pending[0].SetResult([MissingExport]); // the older connection's failure, late
        await Drain();
        Assert.False(monitor.HasFailed);
    }

    [AvaloniaFact]
    public async Task AReconnectWithACleanLog_StillClearsAnEarlierLiveFailure()
    {
        var log = new DelayedLog();
        var connection = new FakeConnectionState { IsConnected = true };
        using var monitor = new PenPointerFailureMonitor(log, connection);
        log.Pending[0].SetResult([]);
        log.Send(MissingExport);
        await Drain();
        Assert.True(monitor.HasFailed);

        connection.IsConnected = false;
        connection.IsConnected = true;
        log.Pending[1].SetResult([Ordinary]);
        await Drain();
        Assert.False(monitor.HasFailed);
    }

    [AvaloniaFact]
    public async Task AfterDispose_NeitherASeedNorAQueuedMessageChangesAnything()
    {
        var log = new DelayedLog();
        var monitor = new PenPointerFailureMonitor(log, new FakeConnectionState { IsConnected = true });
        var changes = 0;
        monitor.PropertyChanged += (_, _) => changes++;

        log.Send(MissingExport); // queued, not yet run
        monitor.Dispose();
        log.Pending[0].SetResult([MissingExport]);
        await Drain();

        Assert.False(monitor.HasFailed);
        Assert.Equal(0, changes);
    }

    // The driver-conflict monitor seeds the same way and gets the same protection.

    private static LogMessage Conflict(string name) => new()
    {
        Group = "Detect",
        Message = $"'{name}' driver is detected. Processes found: [PenTablet.exe]. " +
                  "If any problems arise, visit 'https://opentabletdriver.net/Wiki/FAQ/Windows'.",
    };

    [AvaloniaFact]
    public async Task DriverConflicts_ALiveWarningDuringASeed_IsKept()
    {
        var log = new DelayedLog();
        using var monitor = new DriverConflictMonitor(log, new FakeConnectionState { IsConnected = true }, () => []);
        log.Send(Conflict("XP-Pen"));
        await Drain();
        log.Pending[0].SetResult([Conflict("Huion")]);
        await Drain();

        Assert.Equal(new[] { "Huion", "XP-Pen" }, monitor.Drivers.Select(d => d.Name).OrderBy(n => n));
        Assert.True(monitor.HasConflicts);
    }

    [AvaloniaFact]
    public async Task DriverConflicts_ALateSeedFromAnEarlierConnection_IsDropped()
    {
        var log = new DelayedLog();
        var connection = new FakeConnectionState { IsConnected = true };
        using var monitor = new DriverConflictMonitor(log, connection, () => []);
        connection.IsConnected = false;
        connection.IsConnected = true;

        log.Pending[1].SetResult([]);
        await Drain();
        log.Pending[0].SetResult([Conflict("Huion")]);
        await Drain();

        Assert.Empty(monitor.Drivers);
        Assert.False(monitor.HasConflicts);
    }
}
