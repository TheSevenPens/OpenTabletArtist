using System;
using System.IO;
using OpenTabletArtist.Domain;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// The pen-output plugin versions Health compares: what the release bundles, and what is installed when it isn't
/// that (docs/design/bundled-plugins.md). Read from files, so off the UI thread, with each collection.
/// </summary>
public sealed record PluginVersions(string WinInkBundled, string WinInkUntested, string PenPointerBundled,
    string PenPointerUntested)
{
    public static readonly PluginVersions Unknown = new("", "", "", "");

    public static PluginVersions Read(string baseDir, string pluginDirectory)
    {
        var (inkBundled, inkUntested) = Read(baseDir, pluginDirectory, PenOutputBackend.VMultiWindowsInk);
        var (ppBundled, ppUntested) = Read(baseDir, pluginDirectory, PenOutputBackend.PenPointer);
        return new PluginVersions(inkBundled, inkUntested, ppBundled, ppUntested);
    }

    private static (string Bundled, string Untested) Read(string baseDir, string pluginDirectory, PenOutputBackend backend)
    {
        try
        {
            var bundleDir = BundledPluginInstaller.BundlePath(baseDir, backend);
            var bundled = File.Exists(Path.Combine(bundleDir, "metadata.json"))
                ? BundledPluginInstaller.ReadBundleMetadata(bundleDir)?.PluginVersion : null;
            var installed = string.IsNullOrEmpty(pluginDirectory) ? null
                : OtdHealth.Collector.FileProbes.ReadPlugin(pluginDirectory, PenOutput.PluginFolder(backend))?.PluginVersion;
            return (bundled?.ToString() ?? "",
                BundledPluginPolicy.IsUntested(installed, bundled) ? installed!.ToString() : "");
        }
        catch (Exception ex)
        {
            AppLog.Debug($"Couldn't compare the {PenOutput.PluginName(backend)} plugin's version with the bundled one.", ex);
            return ("", "");
        }
    }
}
