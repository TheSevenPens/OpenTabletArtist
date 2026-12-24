using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OtdHealth.Collector;

/// <summary>
/// Whether this Windows PC can run the Windows Pen Pointer plugin, and which Windows it is.
/// </summary>
/// <remarks>
/// The plugin picks one of two Windows calls by build number, with no fallback from either, so this follows the
/// same rule (docs/dev/WINDOWS-PEN-POINTER.md):
/// <list type="bullet">
/// <item>build 22000 and later (Windows 11): <c>CreateSyntheticPointerDevice2</c>, which carries high-resolution
/// pen positions. Microsoft added it for Windows 11 24H2 and later through a 2026 update, so an older Windows 11
/// has no working call at all;</item>
/// <item>below build 22000 (Windows 10): <c>CreateSyntheticPointerDevice</c>, there since version 1809, which
/// carries whole-pixel positions only.</item>
/// </list>
/// </remarks>
/// <param name="SyntheticPointerDevice2">Whether <c>user32.dll</c> exports
/// <c>CreateSyntheticPointerDevice2</c>. Null when it could not be determined.</param>
/// <param name="DisplayVersion">The Windows version name, such as "26H2". For display only.</param>
/// <param name="Build">The OS build, such as 26300. It decides which call the plugin makes.</param>
/// <param name="Ubr">The update build revision, such as 10075. For display only.</param>
public sealed record WindowsPointerCapability(bool? SyntheticPointerDevice2, string? DisplayVersion, int? Build, int? Ubr)
{
    /// <summary>The first build on which the plugin makes the newer call: Windows 11. The plugin's own number
    /// (<c>PointerDevice.UseModernPointer</c> in VoiDPlugins).</summary>
    public const int ModernPointerBuild = 22000;

    /// <summary>Whether <c>user32.dll</c> exports <c>CreateSyntheticPointerDevice</c>, the older call. Null when
    /// it could not be determined.</summary>
    public bool? SyntheticPointerDevice { get; init; }

    /// <summary>Whether the plugin makes the older call here. Null when the build is unknown.</summary>
    public bool? UsesOlderCall => Build is { } build ? build < ModernPointerBuild : null;

    /// <summary>Whether the Windows Pen Pointer plugin can work here: whether Windows has the call the plugin
    /// makes on this build. Null when unknown.</summary>
    public bool? PenPointerSupported => UsesOlderCall switch
    {
        true => SyntheticPointerDevice,
        false => SyntheticPointerDevice2,
        // Build unknown. Only Windows 11 has the newer call, so finding it settles the matter; finding neither
        // does too. The older call alone could be Windows 10 (works) or an older Windows 11 (doesn't).
        null => SyntheticPointerDevice2 == true ? true
            : SyntheticPointerDevice2 == false && SyntheticPointerDevice == false ? false
            : null,
    };

    /// <summary>The plugin works here, but through the older call: pen positions are whole pixels, so strokes may
    /// look rougher in some apps than on a Windows with the newer call.</summary>
    public bool PenPointerLowResolution => UsesOlderCall == true && SyntheticPointerDevice == true;

    /// <summary>The build as Windows shows it, such as "26300.10075", or null when unknown.</summary>
    public string? BuildText => Build is { } b ? (Ubr is { } u ? $"{b}.{u}" : b.ToString()) : null;

    /// <summary>"26H2 (build 26300.10075)", or whichever parts are known; empty when none are.</summary>
    public string VersionText => !string.IsNullOrWhiteSpace(DisplayVersion)
        ? (BuildText is { } b ? $"{DisplayVersion} (build {b})" : DisplayVersion!)
        : (BuildText is { } build ? $"build {build}" : "");
}

/// <summary>Reads <see cref="WindowsPointerCapability"/>. Read-only: it looks up two exports and reads a few
/// registry values. Nothing is created and no elevation is needed.</summary>
public static class WindowsPointerCapabilityProbe
{
    /// <summary>The export the Windows Pen Pointer plugin calls on Windows 11.</summary>
    public const string RequiredExport = "CreateSyntheticPointerDevice2";

    /// <summary>The export it calls on Windows 10.</summary>
    public const string OlderExport = "CreateSyntheticPointerDevice";

    private const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>The live probe. Throws <see cref="ProbeUnavailableException"/> off Windows.</summary>
    public static WindowsPointerCapability Observe()
    {
        if (!OperatingSystem.IsWindows()) throw new ProbeUnavailableException("Windows Pen Pointer requires Windows.", true);
        return Build(HasUser32Export, ReadCurrentVersion);
    }

    /// <summary>Combines the two reads. Either may throw; a failure leaves that part unknown (null) rather
    /// than failing the probe, and never reads as "not supported".</summary>
    public static WindowsPointerCapability Build(Func<string, bool> hasUser32Export,
        Func<string, object?> readCurrentVersionValue)
    {
        bool? Export(string name)
        {
            try { return hasUser32Export(name); }
            catch { return null; }
        }

        return new(Export(RequiredExport),
            Read(readCurrentVersionValue, "DisplayVersion") as string,
            ParseInt(Read(readCurrentVersionValue, "CurrentBuildNumber") ?? Read(readCurrentVersionValue, "CurrentBuild")),
            ParseInt(Read(readCurrentVersionValue, "UBR")))
        { SyntheticPointerDevice = Export(OlderExport) };
    }

    private static object? Read(Func<string, object?> read, string name)
    {
        try { return read(name); }
        catch { return null; }
    }

    private static int? ParseInt(object? value) => value switch
    {
        int i => i,
        string s when int.TryParse(s, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var i) => i,
        _ => null,
    };

    private static bool HasUser32Export(string name)
    {
        // user32 is always loaded in a desktop process; GetModuleHandle does not load or pin anything.
        nint module = GetModuleHandle("user32.dll");
        if (module == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return GetProcAddress(module, name) != 0;
    }

    private static object? ReadCurrentVersion(string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Registry.LocalMachine.OpenSubKey(CurrentVersionKey);
        return key?.GetValue(name);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandle(string moduleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetProcAddress(nint module, string procName);
}
