using System;
using System.IO;
using OpenTabletArtist.Services;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>docs/design/per-tablet-pen-output.md: auto-setup installs both plugins and puts tablets with no
/// pen mode on the default method; it never moves a tablet between methods.</summary>
public class PenOutputAutoSetupTests
{
    private const PenOutputBackend PenPointer = PenOutputBackend.PenPointer;
    private const PenOutputBackend VMulti = PenOutputBackend.VMultiWindowsInk;

    // --- SetupActions.NeedsSwitch: only a tablet on no pen mode is a candidate ---

    [Theory]
    [InlineData(null, true)]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", true)]
    [InlineData("OpenTabletDriver.Desktop.Output.RelativeMode", true)]
    // On either method: left alone. The method is per tablet and only the user moves it.
    [InlineData(PenOutput.PenPointerModePath, false)]
    [InlineData(PenOutput.WinInkAbsoluteModePath, false)]
    [InlineData(PenOutput.WinInkRelativeModePath, false)]
    public void NeedsSwitch(string? mode, bool expected) =>
        Assert.Equal(expected, SetupActions.NeedsSwitch(mode));

    // --- BundledPluginSync.PenPlugins: both, unless this Windows can't run Pen Pointer; none off Windows ---

    [Theory]
    [InlineData(true)]
    [InlineData(null)]    // unknown: the plugin is harmless, and the user may pick it
    public void BothPluginsAreInstalled(bool? supported) =>
        Assert.Equal([VMulti, PenPointer], BundledPluginSync.PenPlugins(isWindows: true, supported));

    [Fact]
    public void OnAWindowsThatCantRunPenPointer_OnlyWindowsInkIsInstalled() =>
        Assert.Equal([VMulti], BundledPluginSync.PenPlugins(isWindows: true, false));

    [Fact]
    public void OffWindows_NoPenOutputPluginIsInstalled() =>
        Assert.Empty(BundledPluginSync.PenPlugins(isWindows: false, true));

    // --- PenOutputPluginService: each method reads its own plugin folder ---

    [Fact]
    public void PluginService_ReadsTheFolderOfItsMethod()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ota-penplugin-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Path.Combine(dir, "Windows Pen Pointer");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "metadata.json"),
                """{"Name":"Windows Pen Pointer","Owner":"o","Description":"d","PluginVersion":"0.5.6","SupportedDriverVersion":"0.6.8.0"}""");

            var penPointer = new PenOutputPluginService(PenPointer);
            var winInk = new PenOutputPluginService();

            Assert.Equal("Windows Pen Pointer", penPointer.PluginName);
            Assert.Equal("0.5.6", penPointer.ReadInstalled(dir)?.PluginVersion?.ToString());
            Assert.Equal(folder, penPointer.GetPluginDirectoryPath(dir));
            Assert.Equal("Windows Ink", winInk.PluginName);
            Assert.Null(winInk.ReadInstalled(dir));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
