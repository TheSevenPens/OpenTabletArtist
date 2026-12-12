using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The tray offers "Switch display" in every absolute mode. It missed Windows Pen Pointer, whose
/// type name does not contain "Absolute".</summary>
public class TraySwitchDisplayTests
{
    [Theory]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", true)]
    [InlineData(OtdHealth.PenOutput.WinInkAbsoluteModePath, true)]
    [InlineData(OtdHealth.PenOutput.PenPointerModePath, true)]
    [InlineData("OpenTabletDriver.Desktop.Output.RelativeMode", false)]
    [InlineData(OtdHealth.PenOutput.WinInkRelativeModePath, false)]
    public void OfferedInEveryAbsoluteMode(string mode, bool offered)
    {
        var profile = new Profile
        {
            Tablet = "Wacom PTH-660",
            OutputMode = new PluginSettingStore(mode) { Path = mode },
            AbsoluteModeSettings = new AbsoluteModeSettings { Tablet = new AreaSettings(), Display = new AreaSettings() },
        };

        Assert.Equal(offered, AppTray.IsAbsoluteMappable(profile));
    }
}
