using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Reflection.Metadata;
using OpenTabletArtist.Domain;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Reads the locally installed metadata of one pen-output plugin ("Windows Ink" or "Windows Pen Pointer")
/// and queries the official OTD Plugin-Repository for its latest compatible release. The actual
/// install/uninstall is performed by the daemon (see <see cref="DaemonClient"/>);
/// this service only deals with metadata.
/// </summary>
public class PenOutputPluginService
{
    /// <summary>A service for the Windows Ink plugin, which the VMulti method uses.</summary>
    public PenOutputPluginService() : this(PenOutputBackend.VMultiWindowsInk) { }

    public PenOutputPluginService(PenOutputBackend backend) => Backend = backend;

    /// <summary>The pen-output method whose plugin this service handles.</summary>
    public PenOutputBackend Backend { get; }

    /// <summary>Folder/metadata name used by the plugin (matches metadata.json "Name").</summary>
    public string PluginName => PenOutput.PluginName(Backend);

    /// <summary>
    /// The OpenTabletDriver version this app is built against. The daemon is built
    /// from the same submodule, so this equals the running daemon's version.
    /// </summary>
    public static Version OtdVersion =>
        OtdRelease.Version;

    /// <summary>
    /// Reads the installed plugin's metadata.json from the daemon's plugin directory.
    /// Returns null if the plugin isn't installed or the metadata can't be read.
    /// </summary>
    public PluginMetadata? ReadInstalled(string? pluginDirectory)
    {
        try { return OtdHealth.Collector.FileProbes.ReadPlugin(pluginDirectory ?? "", PenOutput.PluginFolder(Backend)); }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't read installed {PluginName} metadata.", ex);
            return null;
        }
    }

    /// <summary>Full path to the installed plugin's directory (used for uninstall).</summary>
    public string GetPluginDirectoryPath(string pluginDirectory) =>
        Path.Combine(pluginDirectory, PenOutput.PluginFolder(Backend));

    /// <summary>
    /// Downloads the official Plugin-Repository and returns the newest release of this plugin compatible
    /// with the current OTD version. Returns a typed <see cref="PluginLookupResult"/> so callers can tell
    /// a genuine "reached it, nothing compatible" from a network or parse failure, rather than every case
    /// collapsing into null (#21).
    /// </summary>
    public async Task<PluginLookupResult> GetLatestCompatibleAsync()
    {
        try
        {
            var all = await PluginMetadataCollection.DownloadAsync();
            var metadata = WinInkUpdateState.SelectNewestCompatible(all, OtdVersion, PluginName);
            return metadata != null ? PluginLookupResult.Found(metadata) : PluginLookupResult.NoCompatibleRelease;
        }
        catch (Exception ex)
        {
            // Distinguish "couldn't reach the repo" from "reached it but couldn't read it" (#21). The typed
            // result drops the exception detail, so keep it in the log for diagnosing a failing check.
            AppLog.Warn($"{PluginName} plugin repository lookup failed.", ex);
            return PluginLookupResult.FromException(ex);
        }
    }

    /// <summary>True if the installed plugin declares support for the current OTD version.</summary>
    public static bool IsCompatible(PluginMetadata metadata) =>
        metadata.IsSupportedBy(OtdVersion);
}
