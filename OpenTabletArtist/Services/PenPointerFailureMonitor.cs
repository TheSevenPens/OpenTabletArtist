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
/// </summary>
public partial class PenPointerFailureMonitor : ObservableObject, IDisposable
{
    private readonly IDaemonLogSource? _log;
    private readonly IConnectionState? _connection;

    /// <summary>The daemon has reported a Windows Pen Pointer device failure since it last connected.</summary>
    [ObservableProperty] private bool _hasFailed;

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
        var log = await _log.GetCurrentLogAsync();
        bool failed = false;
        foreach (var m in log)
            if (PenPointerFailureParser.IsDeviceCreationFailure(m)) { failed = true; break; }
        Dispatcher.UIThread.Post(() => HasFailed = failed);
    }

    private void OnLogReceived(LogMessage message)
    {
        if (!PenPointerFailureParser.IsDeviceCreationFailure(message)) return;
        Dispatcher.UIThread.Post(() => HasFailed = true);
    }

    public void Dispose()
    {
        if (_log != null) _log.LogReceived -= OnLogReceived;
        if (_connection != null) _connection.PropertyChanged -= OnConnectionChanged;
    }
}
