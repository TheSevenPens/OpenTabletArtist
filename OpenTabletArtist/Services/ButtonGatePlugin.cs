using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Services;

/// <summary>
/// Whether a daemon has the button-gate filter (#471). The daemon skips a filter it can't find without a word, so
/// a saved gate would look on while the pen draws freely. OTA keeps its own daemon's copy current, but not that of
/// a daemon it didn't start, and a copy can fail.
/// </summary>
public static class ButtonGatePlugin
{
    private static readonly object s_lock = new();
    private static (string Path, DateTime Written, long Length, bool Has)? s_last;

    /// <summary>True or false from the Dynamics plugin in <paramref name="pluginDirectory"/>; null when that can't
    /// be told. It reads the file, not the daemon: a plugin replaced under a running daemon isn't noticed.</summary>
    public static bool? IsIn(string? pluginDirectory)
    {
        if (string.IsNullOrEmpty(pluginDirectory) || !Directory.Exists(pluginDirectory)) return null;
        try
        {
            // Any folder: someone else's daemon may have it under another name than OTA gives it.
            var copies = Directory.GetFiles(pluginDirectory, PressurePluginPaths.DllName, SearchOption.AllDirectories);
            return copies.Any(HasFilter);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Couldn't tell whether the driver has the button gate.", ex);
            return null;
        }
    }

    private static bool HasFilter(string dll)
    {
        var file = new FileInfo(dll);
        lock (s_lock)
        {
            if (s_last is { } last && last.Path == dll && last.Written == file.LastWriteTimeUtc && last.Length == file.Length)
                return last.Has;
            // Metadata only: loading the assembly would lock the file and run OTD's plugin types in this process.
            using var stream = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(stream);
            var metadata = pe.GetMetadataReader();
            var has = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Any(t =>
                $"{metadata.GetString(t.Namespace)}.{metadata.GetString(t.Name)}" == ButtonGateProfile.FilterTypeName);
            s_last = (dll, file.LastWriteTimeUtc, file.Length, has);
            return has;
        }
    }
}
