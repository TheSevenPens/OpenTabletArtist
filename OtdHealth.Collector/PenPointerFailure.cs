using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Logging;

namespace OtdHealth.Collector;

/// <summary>
/// Recognises the daemon log entries that mean the Windows Pen Pointer device could not be created, so the
/// pen cannot work. The plugin (VoiDPlugins <c>PointerDevice</c>) has no fallback; when the Windows call is
/// missing or fails, it throws while the output mode is being set up, and the daemon logs the exception:
/// <list type="bullet">
/// <item>the export is missing: an <c>EntryPointNotFoundException</c> naming
/// <c>CreateSyntheticPointerDevice2</c> (or <c>CreateSyntheticPointerDevice</c>);</item>
/// <item>the call returned no device: <c>"Failed to create handle."</c>, thrown from the plugin's
/// <c>PenPointer</c> library.</item>
/// </list>
/// Injection failures (<c>"Input injection failed"</c>) are deliberately not counted. Windows refuses
/// injection into some windows, such as elevated ones, while the device itself is fine, so they would
/// raise a false alarm.
/// </summary>
public static class PenPointerFailureParser
{
    private const string PenPointerLibrary = "VoiDPlugins.Library.PenPointer";

    /// <summary>True when <paramref name="message"/> reports that the pen device could not be created.</summary>
    public static bool IsDeviceCreationFailure(LogMessage? message)
    {
        if (message == null || message.Level < LogLevel.Warning) return false;
        var text = message.Message ?? "";
        var stack = message.StackTrace ?? "";

        if (text.Contains("CreateSyntheticPointerDevice", StringComparison.Ordinal)) return true;
        return text.Contains("Failed to create handle", StringComparison.OrdinalIgnoreCase)
            && stack.Contains(PenPointerLibrary, StringComparison.Ordinal);
    }
}
