using System;
using System.IO;
using OpenTabletArtist.Services;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>Phase 3 of docs/design/windows-pen-pointer.md: which plugin auto-setup installs, and which
/// tablets it moves onto which mode.</summary>
public class PenOutputAutoSetupTests
{
    private const PenOutputBackend PenPointer = PenOutputBackend.PenPointer;
    private const PenOutputBackend VMulti = PenOutputBackend.VMultiWindowsInk;

    // --- SetupActions.NeedsSwitch: which tablets are candidates ---

    [Theory]
    // No pen mode: always moved onto the method in use.
    [InlineData(null, PenPointer, false, true)]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", PenPointer, false, true)]
    [InlineData("OpenTabletDriver.Desktop.Output.RelativeMode", VMulti, false, true)]
    // Already on the method in use: left alone.
    [InlineData(PenOutput.PenPointerModePath, PenPointer, true, false)]
    [InlineData(PenOutput.WinInkAbsoluteModePath, VMulti, true, false)]
    [InlineData(PenOutput.WinInkRelativeModePath, VMulti, true, false)]
    // On the other method: moved only when asked to (decision 3: Windows Ink is never silently replaced).
    [InlineData(PenOutput.WinInkAbsoluteModePath, PenPointer, false, false)]
    [InlineData(PenOutput.WinInkAbsoluteModePath, PenPointer, true, true)]
    [InlineData(PenOutput.PenPointerModePath, VMulti, false, false)]
    [InlineData(PenOutput.PenPointerModePath, VMulti, true, true)]
    public void NeedsSwitch(string? mode, PenOutputBackend target, bool replaceOther, bool expected) =>
        Assert.Equal(expected, SetupActions.NeedsSwitch(mode, target, replaceOther));

    // --- PenOutputAutoSetup.Plan: whether to switch at all ---

    [Fact]
    public void PenPointer_SwitchesWithoutVMulti_ButNeverReplacesWindowsInk()
    {
        var plan = PenOutputAutoSetup.Plan(PenPointer, PenOutputPreference.Automatic, penPointerSupported: true,
            vmultiFunctional: false, penPointerFailed: false);

        Assert.True(plan.Switch);
        Assert.False(plan.ReplaceOtherPenOutput);
    }

    [Fact]
    public void PenPointer_StopsSwitchingOnceThePluginHasFailedToStart()
    {
        var plan = PenOutputAutoSetup.Plan(PenPointer, PenOutputPreference.Automatic, true,
            vmultiFunctional: false, penPointerFailed: true);

        Assert.False(plan.Switch);
    }

    [Theory]
    [InlineData(PenOutputPreference.Automatic, false)]
    [InlineData(PenOutputPreference.VMultiWindowsInk, true)]
    public void VMulti_WaitsForAFunctionalDriver(PenOutputPreference preference, bool? supported)
    {
        var plan = PenOutputAutoSetup.Plan(VMulti, preference, supported, vmultiFunctional: false, penPointerFailed: false);

        Assert.False(plan.Switch);
        Assert.False(plan.ReplaceOtherPenOutput);
    }

    [Theory]
    // The user chose VMulti (for example with "Use VMulti" after Pen Pointer failed): Pen Pointer tablets move.
    [InlineData(PenOutputPreference.VMultiWindowsInk, true, true)]
    // This Windows can't run Pen Pointer: a tablet on it has no pen at all, so it moves.
    [InlineData(PenOutputPreference.Automatic, false, true)]
    // Unknown capability: not enough to undo Pen Pointer on a PC where it may work.
    [InlineData(PenOutputPreference.Automatic, null, false)]
    public void VMulti_ReplacesPenPointer_OnlyWhenPenPointerCantBeWanted(
        PenOutputPreference preference, bool? supported, bool replaces)
    {
        var plan = PenOutputAutoSetup.Plan(VMulti, preference, supported, vmultiFunctional: true, penPointerFailed: false);

        Assert.True(plan.Switch);
        Assert.Equal(replaces, plan.ReplaceOtherPenOutput);
    }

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
