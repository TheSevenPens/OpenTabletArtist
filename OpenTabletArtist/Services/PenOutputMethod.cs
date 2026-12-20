using System;
using OtdHealth;
using OtdHealth.Collector;

namespace OpenTabletArtist.Services;

/// <summary>
/// Whether this PC can run Windows Pen Pointer, read once per session and shared by the health checks, the
/// tablet page's output choice and auto-setup, so they agree. There is no PC-wide method: each tablet's mode
/// says which it uses (docs/design/per-tablet-pen-output.md).
/// </summary>
public static class PenOutputMethod
{
    private static readonly object Gate = new();
    private static bool _probed;
    private static WindowsPointerCapability? _capability;

    /// <summary>Replaces the live probe in tests. Null restores it.</summary>
    internal static Func<WindowsPointerCapability?>? ProbeForTests
    {
        set { lock (Gate) { _probe = value ?? LiveProbe; _probed = false; _capability = null; } }
    }

    private static Func<WindowsPointerCapability?> _probe = LiveProbe;

    /// <summary>What this PC supports, read once per session: the capability only changes with a Windows
    /// update, which needs a restart. Null off Windows, or when the probe failed outright.</summary>
    public static WindowsPointerCapability? Capability
    {
        get
        {
            lock (Gate)
            {
                if (!_probed)
                {
                    try { _capability = _probe(); }
                    catch (Exception ex)
                    {
                        AppLog.Debug("Couldn't check whether this PC supports Windows Pen Pointer.", ex);
                        _capability = null;
                    }
                    _probed = true;
                }
                return _capability;
            }
        }
    }

    /// <summary>Whether this PC can run Windows Pen Pointer; null when unknown.</summary>
    public static bool? PenPointerSupported => Capability?.PenPointerSupported;

    /// <summary>Windows Pen Pointer works on this PC, but only through Windows' older pointer call (Windows 10),
    /// which has no high-resolution pen positions (docs/dev/WINDOWS-PEN-POINTER.md).</summary>
    public static bool PenPointerLowResolution => Capability?.PenPointerLowResolution == true;

    private static WindowsPointerCapability? LiveProbe() =>
        OperatingSystem.IsWindows() ? WindowsPointerCapabilityProbe.Observe() : null;
}
