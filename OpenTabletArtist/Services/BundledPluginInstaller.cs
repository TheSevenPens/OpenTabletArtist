using System;
using System.IO;
using Newtonsoft.Json;
using OpenTabletDriver.Desktop.Reflection.Metadata;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Where a pen-output plugin's copy bundled with the app lives (<c>BundledPlugins/WindowsInk/</c> or
/// <c>BundledPlugins/WindowsPenPointer/</c>), and its manifest. The bundle holds the plugin DLLs plus the manifest
/// as <c>metadata.json</c>, so a plain copy into the daemon's plugin directory is a complete, recognised install.
/// The copy itself is <see cref="BundledPluginSync"/>'s (docs/design/bundled-plugins.md).
/// </summary>
public static class BundledPluginInstaller
{
    /// <summary>The bundle directory next to the app, or null when it isn't bundled (e.g. dev builds).</summary>
    public static string? BundleDirectory(PenOutputBackend backend = PenOutputBackend.VMultiWindowsInk) =>
        BundleDirectory(AppContext.BaseDirectory, backend);

    /// <summary>The bundle directory under <paramref name="baseDir"/>, or null when it holds no manifest.</summary>
    public static string? BundleDirectory(string baseDir, PenOutputBackend backend)
    {
        var dir = BundlePath(baseDir, backend);
        return File.Exists(Path.Combine(dir, "metadata.json")) ? dir : null;
    }

    /// <summary>Where the plugin's bundle lives under <paramref name="baseDir"/>, whether or not it exists.</summary>
    public static string BundlePath(string baseDir, PenOutputBackend backend) =>
        Path.Combine(baseDir, "BundledPlugins", PenOutput.BundleFolder(backend));

    /// <summary>The bundle's manifest, or null when it's absent or unparseable. A corrupt manifest is a
    /// broken bundle — the daemon reads the same file, so copying it in would produce an install that
    /// can't be recognised or updated.</summary>
    public static PluginMetadata? ReadBundleMetadata(string sourceDir)
    {
        var path = Path.Combine(sourceDir, "metadata.json");
        if (!File.Exists(path)) return null;
        try
        {
            var metadata = JsonConvert.DeserializeObject<PluginMetadata>(File.ReadAllText(path));
            if (metadata == null)
                AppLog.Warn($"The bundled plugin manifest at {path} is empty.");
            return metadata;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't read the bundled plugin manifest at {path}.", ex);
            return null;
        }
    }
}
