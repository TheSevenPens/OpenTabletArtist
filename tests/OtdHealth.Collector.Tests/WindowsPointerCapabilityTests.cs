using OtdHealth.Collector;

namespace OtdHealth.Collector.Tests;

public class WindowsPointerCapabilityTests
{
    private static Func<string, object?> Registry(params (string Name, object Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;

    [Fact]
    public void ExportPresent_IsSupported_AndReadsTheBuild()
    {
        string? asked = null;
        var c = WindowsPointerCapabilityProbe.Build(
            name => { asked = name; return true; },
            Registry(("DisplayVersion", "26H2"), ("CurrentBuildNumber", "26300"), ("UBR", 10075)));

        Assert.Equal("CreateSyntheticPointerDevice2", asked);
        Assert.True(c.PenPointerSupported);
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
