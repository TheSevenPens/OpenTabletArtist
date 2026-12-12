using System.Text.Json.Serialization;

namespace OtdHealth;

/// <summary>How OTD delivers pen pressure and tilt to Windows apps. See
/// docs/design/windows-pen-pointer.md.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PenOutputBackend>))]
public enum PenOutputBackend
{
    /// <summary>The Windows Pen Pointer plugin. It injects through the Windows synthetic pointer API, so it
    /// needs no driver, but only a recent Windows 11 has the API it uses.</summary>
    PenPointer,
    /// <summary>The Windows Ink plugin, which injects through the VMulti virtual HID driver. The fallback for
    /// Windows versions that cannot use Windows Pen Pointer.</summary>
    VMultiWindowsInk,
}

/// <summary>
/// The one place that knows the pen-output plugins' names, folders, and OTD output-mode type paths, and
/// which method an output mode belongs to. Callers used to test <c>path.Contains("WinInk")</c> in many
/// places; that test cannot see Windows Pen Pointer, whose type name does not contain "WinInk".
/// </summary>
public static class PenOutput
{
    /// <summary>The method a tablet gets when it has none: VMulti + Windows Ink, the proven one
    /// (docs/design/per-tablet-pen-output.md, decision 3).</summary>
    public const PenOutputBackend DefaultBackend = PenOutputBackend.VMultiWindowsInk;

    /// <summary>The Windows Pen Pointer plugin's only output mode. It is absolute; the plugin has no
    /// relative mode.</summary>
    public const string PenPointerModePath = "VoiDPlugins.OutputMode.WindowsPenPointerOutputMode";
    /// <summary>The Windows Ink plugin's absolute output mode.</summary>
    public const string WinInkAbsoluteModePath = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";
    /// <summary>The Windows Ink plugin's relative output mode.</summary>
    public const string WinInkRelativeModePath = "VoiDPlugins.OutputMode.WinInkRelativeMode";

    /// <summary>The method an OTD output-mode type path belongs to, or null when it is not a pen-output mode
    /// (for example OTD's native absolute or relative mode). Any path containing "WinInk" counts as Windows
    /// Ink, the test the app has always used, so older or variant Windows Ink modes keep being recognised.</summary>
    public static PenOutputBackend? BackendOf(string? outputModePath)
    {
        if (string.IsNullOrEmpty(outputModePath)) return null;
        if (string.Equals(outputModePath, PenPointerModePath, StringComparison.OrdinalIgnoreCase))
            return PenOutputBackend.PenPointer;
        if (outputModePath.Contains("WinInk", StringComparison.OrdinalIgnoreCase))
            return PenOutputBackend.VMultiWindowsInk;
        return null;
    }

    /// <summary>True when the output mode sends pen pressure and tilt to Windows, by either method.</summary>
    public static bool IsPenOutput(string? outputModePath) => BackendOf(outputModePath) != null;

    /// <summary>True when the output mode is one of the Windows Ink plugin's modes.</summary>
    public static bool IsWindowsInk(string? outputModePath) =>
        BackendOf(outputModePath) == PenOutputBackend.VMultiWindowsInk;

    /// <summary>True when the output mode is the Windows Pen Pointer mode.</summary>
    public static bool IsPenPointer(string? outputModePath) =>
        BackendOf(outputModePath) == PenOutputBackend.PenPointer;

    /// <summary>True when the output mode maps the tablet absolutely. Windows Pen Pointer is absolute even
    /// though its type name does not say so; every other mode carries "Absolute" in its name.</summary>
    public static bool IsAbsoluteMode(string? outputModePath) =>
        IsPenPointer(outputModePath)
        || (outputModePath?.Contains("Absolute", StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>True when the output mode moves the pointer relatively.</summary>
    public static bool IsRelativeMode(string? outputModePath) =>
        outputModePath?.Contains("Relative", StringComparison.OrdinalIgnoreCase) ?? false;

    /// <summary>The method's absolute output mode.</summary>
    public static string AbsoluteModePath(PenOutputBackend backend) => backend switch
    {
        PenOutputBackend.PenPointer => PenPointerModePath,
        PenOutputBackend.VMultiWindowsInk => WinInkAbsoluteModePath,
        _ => throw new ArgumentOutOfRangeException(nameof(backend)),
    };

    /// <summary>The method's relative output mode, or null when it has none (Windows Pen Pointer).</summary>
    public static string? RelativeModePath(PenOutputBackend backend) => backend switch
    {
        PenOutputBackend.PenPointer => null,
        PenOutputBackend.VMultiWindowsInk => WinInkRelativeModePath,
        _ => throw new ArgumentOutOfRangeException(nameof(backend)),
    };

    /// <summary>The plugin's name in the OTD Plugin-Repository. The daemon installs a plugin into a folder of
    /// this name under its plugin directory.</summary>
    public static string PluginName(PenOutputBackend backend) => backend switch
    {
        PenOutputBackend.PenPointer => "Windows Pen Pointer",
        PenOutputBackend.VMultiWindowsInk => "Windows Ink",
        _ => throw new ArgumentOutOfRangeException(nameof(backend)),
    };

    /// <summary>The plugin's folder under the daemon's plugin directory.</summary>
    public static string PluginFolder(PenOutputBackend backend) => PluginName(backend);

    /// <summary>The folder under the app's <c>BundledPlugins</c> that holds the copy bundled for offline
    /// install.</summary>
    public static string BundleFolder(PenOutputBackend backend) => backend switch
    {
        PenOutputBackend.PenPointer => "WindowsPenPointer",
        PenOutputBackend.VMultiWindowsInk => "WindowsInk",
        _ => throw new ArgumentOutOfRangeException(nameof(backend)),
    };
}

/// <summary>The user's pen-output choice on Windows. Automatic is the default.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PenOutputPreference>))]
public enum PenOutputPreference
{
    /// <summary>Windows Pen Pointer where this PC supports it, otherwise VMulti + Windows Ink.</summary>
    Automatic,
    /// <summary>Always Windows Pen Pointer.</summary>
    PenPointer,
    /// <summary>Always VMulti + Windows Ink, even where Windows Pen Pointer would work.</summary>
    VMultiWindowsInk,
}

/// <summary>Turns the user's preference and what this PC supports into the method to use.</summary>
public static class PenOutputChoice
{
    /// <summary>The method to use. Under Automatic, an unknown capability (the probe failed) resolves to
    /// VMulti + Windows Ink: the app must never switch a tablet to a mode that may not work.</summary>
    public static PenOutputBackend Resolve(PenOutputPreference preference, bool? penPointerSupported) =>
        preference switch
        {
            PenOutputPreference.PenPointer => PenOutputBackend.PenPointer,
            PenOutputPreference.VMultiWindowsInk => PenOutputBackend.VMultiWindowsInk,
            _ => penPointerSupported == true ? PenOutputBackend.PenPointer : PenOutputBackend.VMultiWindowsInk,
        };
}
