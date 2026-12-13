using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletDriver.Plugin.Logging;
using OtdHealth.Collector;
using OtdInterop;

namespace OpenTabletArtist.Services;

/// <summary>
/// Watches the daemon log for the Windows Pen Pointer device failing to start
/// (<see cref="PenPointerFailureParser"/>), which the health check reports as <c>penpointer.failed</c>. The
/// plugin has no fallback, so without this a PC whose Windows lacks the needed call just has a pen that
/// doesn't move. Modelled on <see cref="DriverConflictMonitor"/>: seeds from the daemon's buffered log on
/// (re)connect, then follows live messages. A reconnect starts afresh, since the daemon may have restarted
/// with a different output mode.
/// <para>A seed is a snapshot taken at one moment, so it must not undo anything learnt after it began
/// (#1096): a live failure that arrives while a seed is in flight stays latched, a seed from an earlier
/// connection that finishes late is dropped, and nothing changes once the monitor is disposed. All of this
/// state lives on the UI thread.</para>
/// </summary>
public partial class PenPointerFailureMonitor : ObservableObject, IDisposable
{
    private readonly IDaemonLogSource? _log;
    private readonly IConnectionState? _connection;

    /// <summary>The daemon has reported a Windows Pen Pointer device failure since it last connected.</summary>
    [ObservableProperty] private bool _hasFailed;

    private int _generation;            // bumped as each seed starts; only the newest may publish
    private bool _liveFailureSinceSeed; // a live failure arrived after the newest seed began
    private bool _disposed;

    public PenPointerFailureMonitor(IDaemonLogSource? log = null, IConnectionState? connection = null)
    {
        _log = log;
        _connection = connection;
        if (_log != null) _log.LogReceived += OnLogReceived;
        if (_connection != null)
        {
            _connection.PropertyChanged += OnConnectionChanged;
            if (_connection.IsConnected) _ = SeedAsync();
        }
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IConnectionState.IsConnected) && _connection!.IsConnected)
            _ = SeedAsync();
    }

    private async Task SeedAsync()
    {
        if (_log == null) return;
        int generation = 0;
        await OnUiThread(() =>
        {
            generation = ++_generation;
            _liveFailureSinceSeed = false;
        });
        var log = await _log.GetCurrentLogAsync();
        bool failed = false;
        foreach (var m in log)
            if (PenPointerFailureParser.IsDeviceCreationFailure(m)) { failed = true; break; }
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || generation != _generation) return; // a newer connection has seeded since
            HasFailed = failed || _liveFailureSinceSeed;
        });
    }

    private void OnLogReceived(LogMessage message)
    {
        if (!PenPointerFailureParser.IsDeviceCreationFailure(message)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            _liveFailureSinceSeed = true;
            HasFailed = true;
        });
    }

    /// <summary>Run <paramref name="action"/> on the UI thread: at once when already there, otherwise queued
    /// ahead of anything posted later, so a seed is counted as started before later live messages land.</summary>
    internal static Task OnUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) { action(); return Task.CompletedTask; }
        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    public void Dispose()
    {
        _disposed = true;
        if (_log != null) _log.LogReceived -= OnLogReceived;
        if (_connection != null) _connection.PropertyChanged -= OnConnectionChanged;
    }
}
