using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>What one run of the connect step changed in the plugins folder.</summary>
public sealed record BundledPluginSyncResult(bool Installed, bool Replaced, IReadOnlyList<string> LeftForHealth)
{
    public static readonly BundledPluginSyncResult Nothing = new(false, false, []);
}

/// <summary>
/// The connect step of docs/design/bundled-plugins.md: puts the plugin versions bundled in the release into the
/// daemon's plugins folder, all three in one step and all the same way. Missing plugins are installed; a copy
/// the version policy (<see cref="BundledPluginPolicy"/>) says is OTA's to replace is replaced; anything else is
/// left for Health to report. Copies only from the release, never from the internet.
/// </summary>
public static class BundledPluginSync
{
    /// <summary>Where OTA records the version of a pen-output plugin it installed, keyed by the plugin's folder.</summary>
    internal static string RecordKey(string folder) => $"BundledPlugin:{folder}";

    /// <summary>Plugins replaced during this run of the app, by folder and the version put there. A replace that
    /// didn't take is not tried again, so a plugin that won't change can't restart the daemon over and over.</summary>
    private static readonly HashSet<string> s_replacedThisRun = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The pen-output plugins OTA keeps installed: both on Windows, except Windows Pen Pointer on a
    /// Windows known not to run it. An unknown capability still installs it: the plugin is harmless, and the
    /// user may pick it.</summary>
    internal static IReadOnlyList<PenOutputBackend> PenPlugins(bool isWindows, bool? penPointerSupported) =>
        !isWindows ? []
        : penPointerSupported == false ? [PenOutputBackend.VMultiWindowsInk]
        : [PenOutputBackend.VMultiWindowsInk, PenOutputBackend.PenPointer];

    /// <summary>The file half of the connect step, for the daemon whose plugins folder is <paramref name="pluginDirectory"/>.
    /// The caller then has the daemon pick the change up with <see cref="ApplyAsync(AppSession, BundledPluginSyncResult)"/>.</summary>
    public static Task<BundledPluginSyncResult> SyncAsync(string pluginDirectory)
    {
        if (string.IsNullOrEmpty(pluginDirectory)) return Task.FromResult(BundledPluginSyncResult.Nothing);
        var pens = PenPlugins(OperatingSystem.IsWindows(), PenOutputMethod.PenPointerSupported);
        return Task.Run(() => SyncFiles(AppContext.BaseDirectory, pluginDirectory, pens,
            AppSettings.Get, AppSettings.Set, s_replacedThisRun));
    }

    /// <summary>Have the daemon pick up what <see cref="SyncAsync"/> changed. A replaced plugin needs a restart, which
    /// rebuilds everything; an installed one needs a load and the settings sent again, so the daemon rebuilds what
    /// it set up without it.</summary>
    public static Task ApplyAsync(AppSession session, BundledPluginSyncResult result) =>
        ApplyAsync(session, result.Installed, result.Replaced);

    /// <summary>Health's Fix: put the bundled version of one pen-output plugin back, whatever is there now, and
    /// have the daemon pick it up. False when the release has no copy to restore or it couldn't be copied.</summary>
    public static async Task<bool> RestoreAsync(AppSession session, PenOutputBackend backend)
    {
        var dir = session.PluginDirectory;
        if (string.IsNullOrEmpty(dir)) return false;
        var outcome = await Task.Run(() => CopyBundled(AppContext.BaseDirectory, dir, backend, AppSettings.Set));
        if (outcome == CopyOutcome.Failed) return false;
        await ApplyAsync(session, installed: outcome == CopyOutcome.Installed, replaced: outcome == CopyOutcome.Replaced);
        return true;
    }

    private static async Task ApplyAsync(AppSession session, bool installed, bool replaced)
    {
        try
        {
            if (replaced)
                await session.RestartDaemonCommand.ExecuteAsync(null);
            else if (installed)
            {
                await session.Daemon.LoadPluginsAsync();
                // The daemon built every tablet's output mode and filters when it started, without the plugins
                // that were missing, and loading them later doesn't revisit that. Sending the settings again does.
                await session.ResendSettingsAsync();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Couldn't have the daemon pick up the bundled plugins.", ex);
        }
    }

    /// <summary>The file half of the connect step, apart from the daemon so it can be tested on a folder.</summary>
    internal static BundledPluginSyncResult SyncFiles(string baseDir, string pluginDirectory,
        IReadOnlyList<PenOutputBackend> pens, Func<string, string?> getRecord, Action<string, string> setRecord,
        ISet<string> replacedThisRun)
    {
        bool installed = false, replaced = false;
        var leftForHealth = new List<string>();

        switch (SyncDynamics(baseDir, pluginDirectory, replacedThisRun))
        {
            case CopyOutcome.Installed: installed = true; break;
            case CopyOutcome.Replaced: replaced = true; break;
        }

        foreach (var backend in pens)
        {
            var name = PenOutput.PluginName(backend);
            var folder = PenOutput.PluginFolder(backend);
            var bundleDir = BundledPluginInstaller.BundlePath(baseDir, backend);
            var bundled = File.Exists(Path.Combine(bundleDir, "metadata.json"))
                ? BundledPluginInstaller.ReadBundleMetadata(bundleDir)?.PluginVersion : null;
            var installedVersion = ReadInstalledVersion(pluginDirectory, folder);
            var recorded = Version.TryParse(getRecord(RecordKey(folder)), out var r) ? r : null;

            var action = BundledPluginPolicy.Decide(installedVersion, bundled, recorded);
            if (action == BundledPluginAction.Warn)
            {
                AppLog.Info($"Leaving the {name} plugin v{installedVersion} in place: OTA bundles v{bundled}, " +
                            "and OTA didn't install this one. Health reports it.");
                leftForHealth.Add(name);
                continue;
            }
            if (action == BundledPluginAction.None) continue;
            if (action == BundledPluginAction.Replace && !replacedThisRun.Add($"{folder}|{bundled}"))
            {
                AppLog.Warn($"The {name} plugin is still v{installedVersion} after OTA replaced it with v{bundled} " +
                            "this session; not replacing it again. Health reports it.");
                leftForHealth.Add(name);
                continue;
            }

            switch (CopyBundled(baseDir, pluginDirectory, backend, setRecord))
            {
                case CopyOutcome.Installed: installed = true; break;
                case CopyOutcome.Replaced: replaced = true; break;
            }
        }
        return new BundledPluginSyncResult(installed, replaced, leftForHealth);
    }

    internal enum CopyOutcome { Failed, Installed, Replaced }

    /// <summary>Copy the bundled pen-output plugin over whatever is in its folder, after checking the bundle
    /// supports the OpenTabletDriver this build ships, and record the version put there. The old folder is
    /// emptied first, so files a newer or older version had and this one doesn't are not left behind.</summary>
    internal static CopyOutcome CopyBundled(string baseDir, string pluginDirectory, PenOutputBackend backend,
        Action<string, string> setRecord, Version? otdVersion = null)
    {
        otdVersion ??= PenOutputPluginService.OtdVersion;
        var name = PenOutput.PluginName(backend);
        var folder = PenOutput.PluginFolder(backend);
        var bundleDir = BundledPluginInstaller.BundlePath(baseDir, backend);
        var metadata = File.Exists(Path.Combine(bundleDir, "metadata.json"))
            ? BundledPluginInstaller.ReadBundleMetadata(bundleDir) : null;
        if (metadata?.PluginVersion is null)
        {
            AppLog.Info($"This build has no bundled {name} plugin to install.");
            return CopyOutcome.Failed;
        }
        // A manifest with no declared minimum can't be judged: upstream's IsSupportedBy dereferences
        // SupportedDriverVersion unconditionally and throws on it (#739).
        if (metadata.SupportedDriverVersion is null || !metadata.IsSupportedBy(otdVersion))
        {
            AppLog.Warn($"Not installing the bundled {name} plugin v{metadata.PluginVersion}: it doesn't support " +
                        $"the OpenTabletDriver this build ships ({otdVersion}).");
            return CopyOutcome.Failed;
        }

        var dest = Path.Combine(pluginDirectory, folder);
        try
        {
            var existed = Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any();
            if (Directory.Exists(dest)) Directory.Delete(dest, recursive: true);
            Directory.CreateDirectory(dest);
            foreach (var file in Directory.GetFiles(bundleDir))
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
            setRecord(RecordKey(folder), metadata.PluginVersion.ToString());
            AppLog.Info($"{(existed ? "Replaced" : "Installed")} the {name} plugin with the bundled v{metadata.PluginVersion}.");
            return existed ? CopyOutcome.Replaced : CopyOutcome.Installed;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't copy the bundled {name} plugin into {pluginDirectory}.", ex);
            return CopyOutcome.Failed;
        }
    }

    /// <summary>Dynamics is OTA's own code: any copy that isn't byte for byte the bundled one is replaced,
    /// whoever put it there, and nothing is recorded or warned about.</summary>
    private static CopyOutcome SyncDynamics(string baseDir, string pluginDirectory, ISet<string> replacedThisRun)
    {
        var source = PressurePluginPaths.SourceCandidates(baseDir).FirstOrDefault(File.Exists);
        var destDir = Path.Combine(pluginDirectory, PressurePluginPaths.PluginFolderName);
        var dest = Path.Combine(destDir, PressurePluginPaths.DllName);
        try
        {
            var exists = File.Exists(dest);
            var action = BundledPluginPolicy.DecideDynamics(source is not null, exists,
                identical: source is not null && exists && SameContent(source, dest));
            if (action == BundledPluginAction.None) return CopyOutcome.Failed;
            if (action == BundledPluginAction.Replace && !replacedThisRun.Add($"{PressurePluginPaths.PluginFolderName}|{new FileInfo(source!).Length}"))
            {
                AppLog.Warn("The Dynamics plugin still differs from OTA's copy after replacing it this session; not replacing it again.");
                return CopyOutcome.Failed;
            }
            Directory.CreateDirectory(destDir);
            File.Copy(source!, dest, overwrite: true);
            AppLog.Info($"{(exists ? "Replaced" : "Installed")} the OpenTabletArtist Dynamics plugin with OTA's own copy.");
            return exists ? CopyOutcome.Replaced : CopyOutcome.Installed;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't copy the Dynamics plugin into {pluginDirectory}.", ex);
            return CopyOutcome.Failed;
        }
    }

    private static Version? ReadInstalledVersion(string pluginDirectory, string folder)
    {
        try { return OtdHealth.Collector.FileProbes.ReadPlugin(pluginDirectory, folder)?.PluginVersion; }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't read the installed {folder} plugin's manifest.", ex);
            return null;
        }
    }

    private static bool SameContent(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }
}
