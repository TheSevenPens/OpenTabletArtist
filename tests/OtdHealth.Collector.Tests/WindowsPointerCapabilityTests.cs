using OtdHealth.Collector;

namespace OtdHealth.Collector.Tests;

public class WindowsPointerCapabilityTests
{
    private static Func<string, object?> Registry(params (string Name, object Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;

    [Fact]
    public void ExportPresent_IsSupported_AndReadsTheBuild()
    {
        var asked = new List<string>();
        var c = WindowsPointerCapabilityProbe.Build(
            name => { asked.Add(name); return true; },
            Registry(("DisplayVersion", "26H2"), ("CurrentBuildNumber", "26300"), ("UBR", 10075)));

        Assert.Equal(["CreateSyntheticPointerDevice", "CreateSyntheticPointerDevice2"], asked.Order());
        Assert.True(c.PenPointerSupported);
        Assert.False(c.PenPointerLowResolution);
        Assert.Equal("26H2", c.DisplayVersion);
        Assert.Equal(26300, c.Build);
        Assert.Equal(10075, c.Ubr);
        Assert.Equal("26300.10075", c.BuildText);
    }

    [Fact]
    public void ExportMissing_IsNotSupported_WhateverTheVersionSays()
    {
        // A 24H2 build without the 2026 update: the version alone would say yes; the export says no.
        var c = WindowsPointerCapabilityProbe.Build(_ => false,
            Registry(("DisplayVersion", "24H2"), ("CurrentBuildNumber", "26100"), ("UBR", 1000)));

        Assert.False(c.PenPointerSupported);
        Assert.Equal("26100.1000", c.BuildText);
    }

    /// <summary>The plugin makes the older call below build 22000 and the newer one from there on, with no
    /// fallback either way, so only the export for this build counts (docs/dev/WINDOWS-PEN-POINTER.md).</summary>
    [Theory]
    // Windows 10: the older call is what the plugin makes, so it works, without high-resolution positions.
    [InlineData("19045", true, false, true, true)]
    [InlineData("17763", true, false, true, true)]
    // Windows 10 before 1809 has neither call.
    [InlineData("17134", false, false, false, false)]
    // Windows 11 without the newer call: the older one is there, but the plugin never makes it.
    [InlineData("22631", true, false, false, false)]
    [InlineData("26100", true, false, false, false)]
    // Windows 11 with it.
    [InlineData("26100", true, true, true, false)]
    [InlineData("22000", true, true, true, false)]
    public void TheBuildPicksWhichCallCounts(string build, bool older, bool newer, bool supported, bool lowResolution)
    {
        var c = WindowsPointerCapabilityProbe.Build(
            name => name == WindowsPointerCapabilityProbe.OlderExport ? older : newer,
            Registry(("CurrentBuildNumber", build)));

        Assert.Equal(supported, c.PenPointerSupported);
        Assert.Equal(lowResolution, c.PenPointerLowResolution);
    }

    /// <summary>With no build, the older call alone could be Windows 10 (works) or an older Windows 11 (doesn't).</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, null)]
    [InlineData(false, false, false)]
    public void WithNoBuild_OnlyWhatIsCertainIsSaid(bool older, bool newer, bool? supported)
    {
        var c = WindowsPointerCapabilityProbe.Build(
            name => name == WindowsPointerCapabilityProbe.OlderExport ? older : newer, Registry());

        Assert.Equal(supported, c.PenPointerSupported);
        Assert.False(c.PenPointerLowResolution);
    }

    [Fact]
    public void AFailedExportLookup_IsUnknown_NotUnsupported()
    {
        var c = WindowsPointerCapabilityProbe.Build(_ => throw new InvalidOperationException("boom"), Registry());
        Assert.Null(c.PenPointerSupported);
    }

    [Fact]
    public void RegistryFailures_LeaveOnlyTheDisplayFieldsUnknown()
    {
        var c = WindowsPointerCapabilityProbe.Build(_ => true, _ => throw new UnauthorizedAccessException());

        Assert.True(c.PenPointerSupported);
        Assert.Null(c.DisplayVersion);
        Assert.Null(c.Build);
        Assert.Null(c.Ubr);
        Assert.Null(c.BuildText);
    }

    [Fact]
    public void FallsBackToCurrentBuild_AndIgnoresJunk()
    {
        var c = WindowsPointerCapabilityProbe.Build(_ => true,
            Registry(("CurrentBuild", "22631"), ("UBR", "not a number"), ("DisplayVersion", 5)));

        Assert.Equal(22631, c.Build);
        Assert.Null(c.Ubr);
        Assert.Null(c.DisplayVersion);
        Assert.Equal("22631", c.BuildText);
    }

    [Fact]
    public void OffWindows_TheLiveProbeIsNotApplicable()
    {
        if (OperatingSystem.IsWindows()) return;
        var ex = Assert.Throws<ProbeUnavailableException>(() => WindowsPointerCapabilityProbe.Observe());
        Assert.Contains("Windows", ex.Message);
    }

    [Fact]
    public void OnWindows_TheLiveProbeAnswers()
    {
        if (!OperatingSystem.IsWindows()) return;
        var c = WindowsPointerCapabilityProbe.Observe();
        Assert.NotNull(c.PenPointerSupported); // user32 is always loaded, so the lookup itself must succeed
        Assert.NotNull(c.Build);
    }
}
