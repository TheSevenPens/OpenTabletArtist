using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Services;
using OtdHealth;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The daemon builds a tablet's output mode only when settings are applied. A tablet set to the Windows Ink mode
/// while the plugin was missing got no output mode, and loading the plugin afterwards left it that way: the pen
/// did nothing until something else changed the settings. After a plugin is loaded, the settings are sent again
/// when a tablet uses it, and only then.
/// </summary>
public class PluginResendTests
{
    private const PenOutputBackend WinInk = PenOutputBackend.VMultiWindowsInk;
    private const PenOutputBackend PenPointer = PenOutputBackend.PenPointer;

    private static Settings With(params string?[] modes)
    {
        var profiles = new ProfileCollection();
        var i = 0;
        foreach (var mode in modes)
        {
            // As SetupActions does it: the constructor resolves the path through the loaded plugins and keeps
            // none when the type isn't loaded, so the path is set after. Null is a profile with no mode yet.
            var store = mode is null ? null : new PluginSettingStore(mode, true) { Path = mode };
            profiles.Add(new Profile { Tablet = $"Tablet {i++}", OutputMode = store! });
        }
        return new Settings { Profiles = profiles };
    }

    [Theory]
    [InlineData(PenOutput.WinInkAbsoluteModePath, WinInk, true)]
    [InlineData(PenOutput.WinInkRelativeModePath, WinInk, true)]
    [InlineData(PenOutput.PenPointerModePath, PenPointer, true)]
    // A tablet on the other method, or on a mode of the driver's own, doesn't need the plugin that was loaded.
    [InlineData(PenOutput.PenPointerModePath, WinInk, false)]
    [InlineData(PenOutput.WinInkAbsoluteModePath, PenPointer, false)]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", WinInk, false)]
    [InlineData(null, WinInk, false)]
    public void UsesPlugin(string? mode, PenOutputBackend loaded, bool expected) =>
        Assert.Equal(expected, PluginInstallApplier.UsesPlugin(With(mode), loaded));

    [Fact]
    public void AnyTabletUsingThePluginCounts() =>
        Assert.True(PluginInstallApplier.UsesPlugin(
            With("OpenTabletDriver.Desktop.Output.AbsoluteMode", PenOutput.WinInkAbsoluteModePath), WinInk));

    [Fact]
    public async Task ATabletOnTheLoadedPlugin_GetsTheSettingsSentAgain()
    {
        var sends = 0;
        Assert.True(await PluginInstallApplier.ResendIfUsedAsync(With(PenOutput.WinInkAbsoluteModePath), WinInk,
            () => { sends++; return Task.FromResult(SettingsApplyOutcome.Live); }));
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task NoTabletOnTheLoadedPlugin_NothingIsSent()
    {
        var sends = 0;
        Assert.False(await PluginInstallApplier.ResendIfUsedAsync(With(PenOutput.WinInkAbsoluteModePath), PenPointer,
            () => { sends++; return Task.FromResult(SettingsApplyOutcome.Live); }));
        Assert.Equal(0, sends);
    }

    [Fact]
    public async Task NoSettingsYet_NothingIsSent()
    {
        var sends = 0;
        Assert.False(await PluginInstallApplier.ResendIfUsedAsync(null, WinInk,
            () => { sends++; return Task.FromResult(SettingsApplyOutcome.Live); }));
        Assert.Equal(0, sends);
    }
}
