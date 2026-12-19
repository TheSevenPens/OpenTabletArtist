using System;
using System.Collections.Generic;
using System.IO;
using OpenTabletArtist.Services;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// Copying a bundled pen-output plugin into the daemon's plugins folder, and the compatibility gate in front of it
/// (#739): a plugin built for another OpenTabletDriver would break the pen, so it is refused.
/// </summary>
public class BundledPluginInstallerTests
{
    private static readonly Version Otd = new(0, 6, 4, 0);
    private static readonly Action<string, string> NoRecord = (_, _) => { };

    /// <summary>Writes an app folder whose bundle manifest declares the given supported range; returns the app folder.</summary>
    private static string App(string dir, string? min, string? max = null,
        PenOutputBackend backend = PenOutputBackend.VMultiWindowsInk)
    {
        var app = Path.Combine(dir, "app");
        var src = BundledPluginInstaller.BundlePath(app, backend);
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "WindowsInk.dll"), "dll");
        File.WriteAllText(Path.Combine(src, "VMulti.dll"), "dll2");
        // Name, Owner, Description, PluginVersion and SupportedDriverVersion are all [JsonRequired] as of OTD 0.6.8.
        var fields = new List<string> { "\"Name\": \"Windows Ink\"", "\"Owner\": \"o\"", "\"Description\": \"d\"", "\"PluginVersion\": \"1.2.3\"" };
        if (min != null) fields.Add($"\"SupportedDriverVersion\": \"{min}\"");
        if (max != null) fields.Add($"\"MaxSupportedDriverVersion\": \"{max}\"");
        File.WriteAllText(Path.Combine(src, "metadata.json"), "{" + string.Join(",", fields) + "}");
        return app;
    }

    private static BundledPluginSync.CopyOutcome Copy(string app, string pluginDir,
        PenOutputBackend backend = PenOutputBackend.VMultiWindowsInk) =>
        BundledPluginSync.CopyBundled(app, pluginDir, backend, NoRecord, Otd);

    [Fact]
    public void FreshInstall_CopiesEveryFile_IntoTheWindowsInkFolder()
    {
        var dir = TempDir();
        try
        {
            var pluginDir = Path.Combine(dir, "plugins");

            Assert.Equal(BundledPluginSync.CopyOutcome.Installed, Copy(App(dir, min: "0.6.0"), pluginDir));

            var destDir = Path.Combine(pluginDir, "Windows Ink");
            Assert.True(File.Exists(Path.Combine(destDir, "WindowsInk.dll")));
            Assert.True(File.Exists(Path.Combine(destDir, "VMulti.dll")));
            Assert.True(File.Exists(Path.Combine(destDir, "metadata.json")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OverAnExistingInstall_ReportsReplaced()
    {
        var dir = TempDir();
        try
        {
            var app = App(dir, min: "0.6.0");
            var pluginDir = Path.Combine(dir, "plugins");

            Assert.Equal(BundledPluginSync.CopyOutcome.Installed, Copy(app, pluginDir));
            // The daemon has the first one loaded: a replace takes a restart.
            Assert.Equal(BundledPluginSync.CopyOutcome.Replaced, Copy(app, pluginDir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void NoBundle_Fails() =>
        Assert.Equal(BundledPluginSync.CopyOutcome.Failed,
            Copy(Path.Combine("C:", "nope"), Path.Combine("C:", "plugins")));

    // --- Compatibility gate on the bundle (#739) ---

    [Fact]
    public void ASupportedBundle_IsInstalled() =>
        WithDir(dir => Assert.Equal(BundledPluginSync.CopyOutcome.Installed,
            Copy(App(dir, min: "0.6.0"), Path.Combine(dir, "plugins"))));

    /// <summary>
    /// The regression: the release workflow picked the plugin with the highest directory version without
    /// consulting the OTD version shipping beside it, and the offline installer copied whatever it found.
    /// A plugin built for a newer driver would go in and break the pen, so refuse it.
    /// </summary>
    [Theory]
    [InlineData("0.7.0", null)]      // needs a newer driver
    [InlineData("0.5.0", "0.6.3")]   // capped below ours
    [InlineData("0.5.0", null)]      // another driver line: upstream compares major and minor for equality
    [InlineData("1.6.0", null)]      // another major
    [InlineData(null, null)]         // no declared minimum: upstream's IsSupportedBy would throw on it
    public void ABundleThatDoesntSupportOurDriver_IsRefused_AndCopiesNothing(string? min, string? max) =>
        WithDir(dir =>
        {
            var pluginDir = Path.Combine(dir, "plugins");
            Assert.Equal(BundledPluginSync.CopyOutcome.Failed, Copy(App(dir, min, max), pluginDir));
            Assert.False(Directory.Exists(Path.Combine(pluginDir, "Windows Ink")));
        });

    /// <summary>Spelled to four parts on purpose: Version treats an unspecified revision as -1, so a cap written
    /// "0.6.4" compares BELOW the running 0.6.4.0 and would be refused. That is upstream's rule.</summary>
    [Fact]
    public void ABundleCappedAtOurDriver_IsInstalled() =>
        WithDir(dir => Assert.Equal(BundledPluginSync.CopyOutcome.Installed,
            Copy(App(dir, min: "0.6.0", max: "0.6.4.0"), Path.Combine(dir, "plugins"))));

    /// <summary>A corrupt manifest is a broken bundle: the daemon reads the same file, so copying it in would
    /// produce an install that can't be recognised.</summary>
    [Fact]
    public void ACorruptManifest_Fails_AndCopiesNothing() =>
        WithDir(dir =>
        {
            var app = App(dir, min: "0.6.0");
            File.WriteAllText(Path.Combine(BundledPluginInstaller.BundlePath(app, PenOutputBackend.VMultiWindowsInk),
                "metadata.json"), "{ truncated");
            var pluginDir = Path.Combine(dir, "plugins");

            Assert.Equal(BundledPluginSync.CopyOutcome.Failed, Copy(app, pluginDir));
            Assert.False(Directory.Exists(Path.Combine(pluginDir, "Windows Ink")));
        });

    // --- Windows Pen Pointer (docs/design/windows-pen-pointer.md) ---

    [Fact]
    public void PenPointerBundle_IsCopied_IntoTheWindowsPenPointerFolder() =>
        WithDir(dir =>
        {
            var pluginDir = Path.Combine(dir, "plugins");

            Assert.Equal(BundledPluginSync.CopyOutcome.Installed,
                Copy(App(dir, min: "0.6.0", backend: PenOutputBackend.PenPointer), pluginDir, PenOutputBackend.PenPointer));

            Assert.True(File.Exists(Path.Combine(pluginDir, "Windows Pen Pointer", "metadata.json")));
            Assert.False(Directory.Exists(Path.Combine(pluginDir, "Windows Ink")));
        });

    [Fact]
    public void PenPointerBundle_IsFoundWhereTheReleaseWorkflowPutsIt() =>
        WithDir(dir =>
        {
            Assert.Null(BundledPluginInstaller.BundleDirectory(dir, PenOutputBackend.PenPointer));

            var bundle = Path.Combine(dir, "BundledPlugins", "WindowsPenPointer");
            Directory.CreateDirectory(bundle);
            File.WriteAllText(Path.Combine(bundle, "metadata.json"), "{}");

            Assert.Equal(bundle, BundledPluginInstaller.BundleDirectory(dir, PenOutputBackend.PenPointer));
            Assert.Null(BundledPluginInstaller.BundleDirectory(dir, PenOutputBackend.VMultiWindowsInk));
        });

    private static void WithDir(Action<string> body)
    {
        var dir = TempDir();
        try { body(dir); }
        finally { Directory.Delete(dir, true); }
    }

    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), $"winink_{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }
}
