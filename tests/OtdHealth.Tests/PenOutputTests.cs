namespace OtdHealth.Tests;

public class PenOutputTests
{
    [Theory]
    [InlineData("VoiDPlugins.OutputMode.WindowsPenPointerOutputMode", PenOutputBackend.PenPointer)]
    [InlineData("voidplugins.outputmode.windowspenpointeroutputmode", PenOutputBackend.PenPointer)]
    [InlineData("VoiDPlugins.OutputMode.WinInkAbsoluteMode", PenOutputBackend.VMultiWindowsInk)]
    [InlineData("VoiDPlugins.OutputMode.WinInkRelativeMode", PenOutputBackend.VMultiWindowsInk)]
    [InlineData("SomeFork.WinInkAbsoluteModeV2", PenOutputBackend.VMultiWindowsInk)] // the historical test
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", null)]
    [InlineData("OpenTabletDriver.Desktop.Output.RelativeMode", null)]
    // A path some UI tests use; it is not a real mode and has never contained "WinInk".
    [InlineData("VoiDPlugins.OutputMode.WindowsInkAbsoluteMode", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void BackendOf_ClassifiesEveryKnownPath(string? path, PenOutputBackend? expected)
    {
        Assert.Equal(expected, PenOutput.BackendOf(path));
        Assert.Equal(expected != null, PenOutput.IsPenOutput(path));
        Assert.Equal(expected == PenOutputBackend.VMultiWindowsInk, PenOutput.IsWindowsInk(path));
        Assert.Equal(expected == PenOutputBackend.PenPointer, PenOutput.IsPenPointer(path));
    }

    [Theory]
    [InlineData("VoiDPlugins.OutputMode.WindowsPenPointerOutputMode", true, false)]
    [InlineData("VoiDPlugins.OutputMode.WinInkAbsoluteMode", true, false)]
    [InlineData("VoiDPlugins.OutputMode.WinInkRelativeMode", false, true)]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", true, false)]
    [InlineData("OpenTabletDriver.Desktop.Output.RelativeMode", false, true)]
    [InlineData(null, false, false)]
    public void Direction_KnowsPenPointerIsAbsolute(string? path, bool absolute, bool relative)
    {
        Assert.Equal(absolute, PenOutput.IsAbsoluteMode(path));
        Assert.Equal(relative, PenOutput.IsRelativeMode(path));
    }

    [Fact]
    public void EachMethodNamesItsModesPluginAndFolders()
    {
        Assert.Equal(PenOutput.PenPointerModePath, PenOutput.AbsoluteModePath(PenOutputBackend.PenPointer));
        Assert.Null(PenOutput.RelativeModePath(PenOutputBackend.PenPointer));
        Assert.Equal("Windows Pen Pointer", PenOutput.PluginName(PenOutputBackend.PenPointer));
        Assert.Equal("Windows Pen Pointer", PenOutput.PluginFolder(PenOutputBackend.PenPointer));
        Assert.Equal("WindowsPenPointer", PenOutput.BundleFolder(PenOutputBackend.PenPointer));

        Assert.Equal(PenOutput.WinInkAbsoluteModePath, PenOutput.AbsoluteModePath(PenOutputBackend.VMultiWindowsInk));
        Assert.Equal(PenOutput.WinInkRelativeModePath, PenOutput.RelativeModePath(PenOutputBackend.VMultiWindowsInk));
        Assert.Equal("Windows Ink", PenOutput.PluginName(PenOutputBackend.VMultiWindowsInk));
        Assert.Equal("Windows Ink", PenOutput.PluginFolder(PenOutputBackend.VMultiWindowsInk));
        Assert.Equal("WindowsInk", PenOutput.BundleFolder(PenOutputBackend.VMultiWindowsInk));
    }

    [Fact]
    public void EveryMethodsModesClassifyBackToThatMethod()
    {
        foreach (var backend in Enum.GetValues<PenOutputBackend>())
        {
            Assert.Equal(backend, PenOutput.BackendOf(PenOutput.AbsoluteModePath(backend)));
            if (PenOutput.RelativeModePath(backend) is { } relative)
                Assert.Equal(backend, PenOutput.BackendOf(relative));
        }
    }

    [Theory]
    [InlineData(PenOutputPreference.Automatic, true, PenOutputBackend.PenPointer)]
    [InlineData(PenOutputPreference.Automatic, false, PenOutputBackend.VMultiWindowsInk)]
    [InlineData(PenOutputPreference.Automatic, null, PenOutputBackend.VMultiWindowsInk)] // unknown → never risk it
    [InlineData(PenOutputPreference.PenPointer, true, PenOutputBackend.PenPointer)]
    [InlineData(PenOutputPreference.PenPointer, false, PenOutputBackend.PenPointer)]
    [InlineData(PenOutputPreference.PenPointer, null, PenOutputBackend.PenPointer)]
    [InlineData(PenOutputPreference.VMultiWindowsInk, true, PenOutputBackend.VMultiWindowsInk)]
    [InlineData(PenOutputPreference.VMultiWindowsInk, false, PenOutputBackend.VMultiWindowsInk)]
    [InlineData(PenOutputPreference.VMultiWindowsInk, null, PenOutputBackend.VMultiWindowsInk)]
    public void Resolve_FollowsTheOverride_ElseTheCapability(PenOutputPreference preference, bool? supported,
        PenOutputBackend expected) =>
        Assert.Equal(expected, PenOutputChoice.Resolve(preference, supported));

    [Fact]
    public void EnumsSerializeByName()
    {
        Assert.Equal("\"PenPointer\"", System.Text.Json.JsonSerializer.Serialize(PenOutputBackend.PenPointer));
        Assert.Equal("\"Automatic\"", System.Text.Json.JsonSerializer.Serialize(PenOutputPreference.Automatic));
    }
}
