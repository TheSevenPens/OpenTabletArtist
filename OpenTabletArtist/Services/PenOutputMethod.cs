using System;
using OtdHealth;
using OtdHealth.Collector;

namespace OpenTabletArtist.Services;

/// <summary>
/// The pen-output method this app uses on Windows: the user's <see cref="PenOutputSettings.Preference"/>
/// applied to what this PC supports. The one place actions (health fixes, and later auto-setup) ask which
/// method to set a tablet to, so they agree with the health checks, which resolve the same two inputs the
/// same way (<see cref="PenOutputChoice"/>). See docs/design/windows-pen-pointer.md.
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

    /// <summary>The method to use now. Only meaningful on Windows.</summary>
    public static PenOutputBackend Current => PenOutputChoice.Resolve(PenOutputSettings.Preference, PenPointerSupported);

    private static WindowsPointerCapability? LiveProbe() =>
        OperatingSystem.IsWindows() ? WindowsPointerCapabilityProbe.Observe() : null;
}
