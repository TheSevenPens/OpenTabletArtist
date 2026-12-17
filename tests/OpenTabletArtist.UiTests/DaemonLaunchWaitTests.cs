using Avalonia.Headless.XUnit;
using OpenTabletArtist.Services;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// A started daemon is watched for two seconds in case it exits at once. That used to block the UI thread,
/// which held the window back for as long at every start. Now that the app is live during the wait, these
/// cover what it shows meanwhile and what may have changed by the time the answer arrives.
/// </summary>
public class DaemonLaunchWaitTests
{
    private const string Problem = "The daemon exited immediately.";

    private static (AppSession, FakeDaemonTransport, FakeLifecycle, TaskCompletionSource<string?>) Starting()
    {
        var daemon = new FakeDaemonTransport();
        var answer = new TaskCompletionSource<string?>();
        var lifecycle = new FakeLifecycle { Running = false, LaunchResult = answer.Task };
        var session = new AppSession(FakeSession.Over(daemon, new MemorySettingsFileStore()), lifecycle)
        {
            DaemonOperationTimeout = TimeSpan.FromMilliseconds(150),
        };
        return (session, daemon, lifecycle, answer);
    }

    [AvaloniaFact]
    public async Task WhileTheLaunchIsWatched_ItSaysTheDaemonIsStarting_ThenConnects()
    {
        var (session, daemon, _, answer) = Starting();
        using var lifetime = session;

        var start = session.StartAndConnectAsync();

        Assert.False(start.IsCompleted);
        Assert.True(session.IsConnecting);
        Assert.StartsWith("Starting the daemon…", session.DaemonActivityText);
        Assert.Equal(0, daemon.ConnectCalls);

        answer.SetResult(null);
        await start;

        Assert.Equal(1, daemon.ConnectCalls);
        Assert.Equal("Waiting for the daemon to respond…", session.ConnectPhase);
    }

    [AvaloniaFact]
    public async Task ADaemonThatExitsAtOnce_IsReported_AndNotConnectedTo()
    {
        var (session, daemon, _, answer) = Starting();
        using var lifetime = session;

        var start = session.StartAndConnectAsync();
        answer.SetResult(Problem);
        await start;

        Assert.Equal(Problem, session.DaemonOperationError);
        Assert.False(session.IsConnecting);
        Assert.Equal(0, daemon.ConnectCalls);
    }

    [AvaloniaTheory]
    [InlineData("startup")]
    [InlineData("start")]
    [InlineData("restart")]
    public async Task ClosingTheAppDuringTheWait_EndsItQuietly(string path)
    {
        var (session, daemon, lifecycle, answer) = Starting();
        lifecycle.StopAction = () => { };

        var running = path switch
        {
            "startup" => session.StartAndConnectAsync(),
            "start" => session.StartDaemonCommand.ExecuteAsync(null),
            _ => session.RestartDaemonCommand.ExecuteAsync(null),
        };
        for (var i = 0; i < 100 && lifecycle.LaunchCount == 0; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.Equal(1, lifecycle.LaunchCount);

        session.Dispose();
        answer.SetResult(null);
        await running;   // would throw: the session's cancellation source has been disposed

        Assert.Equal(0, daemon.ConnectCalls);
    }

    /// <summary>Start is offered throughout the wait. Pressing it attaches to the daemon just launched, and
    /// the startup attempt must not then write over what Start reported.</summary>
    [AvaloniaFact]
    public async Task PressingStartDuringTheWait_TakesOver()
    {
        var (session, daemon, lifecycle, answer) = Starting();
        using var lifetime = session;

        var startup = session.StartAndConnectAsync();
        lifecycle.Running = true;
        await session.StartDaemonCommand.ExecuteAsync(null);   // nothing answers, so it times out
        var reported = session.DaemonOperationError;
        Assert.NotEqual("", reported);

        answer.SetResult(Problem);
        await startup;

        Assert.Equal(1, lifecycle.LaunchCount);
        Assert.Equal(reported, session.DaemonOperationError);
        Assert.Equal(1, daemon.ConnectCalls);
    }

    /// <summary>The real service, on a program that exits straight away.</summary>
    [AvaloniaFact]
    public async Task TheRealLaunch_ReportsAnImmediateExit()
    {
        var program = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "whoami.exe")
            : "/usr/bin/true";

        var problem = await new DaemonLifecycleService().LaunchAsync(program);

        Assert.Contains("exited immediately (exit code 0)", problem);
    }
}
