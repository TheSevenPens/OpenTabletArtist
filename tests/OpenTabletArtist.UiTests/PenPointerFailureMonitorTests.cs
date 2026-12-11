using System;
using System.Collections.Generic;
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
}
