namespace OtdHealth.Tests;

/// <summary>The evaluator under each pen-output method (docs/design/windows-pen-pointer.md).</summary>
public class PenPointerHealthTests
{
    /// <summary>A healthy Windows Pen Pointer PC: supported, plugin installed, tablet on Pen Pointer, no VMulti.</summary>
    private static HealthSnapshot PenPointerHealthy() => new()
    {
        Platform = HealthPlatform.Windows,
        DaemonConnected = true,
        PenPointerSupported = true,
        PenPointerInstalled = true,
        WinInkInstalled = false,   // not needed, so not reported
        VMultiInstalled = false,   // not needed, so not reported
        WindowsVersion = "26H2 (build 26300.10075)",
        Tablets = [new("Tablet A", true, false, OutputModeIsPenPointer: true)],
    };

    /// <summary>A healthy VMulti + Windows Ink PC, on Windows that can't run Pen Pointer.</summary>
    private static HealthSnapshot VMultiHealthy() => new()
    {
        Platform = HealthPlatform.Windows,
        DaemonConnected = true,
        PenPointerSupported = false,
        WinInkInstalled = true,
        VMultiInstalled = true,
        WindowsVersion = "23H2 (build 22631.4890)",
        Tablets = [new("Tablet A", true, true)],
    };

    private static string[] Codes(HealthSnapshot s) => HealthEvaluator.Evaluate(s).Select(f => f.Code).ToArray();

    [Fact]
    public void PenPointerPc_IsQuietWhenHealthy_AndNeverAsksForVMultiOrWindowsInk()
    {
        Assert.Equal(PenOutputBackend.PenPointer, PenPointerHealthy().PenOutput);
        Assert.Empty(Codes(PenPointerHealthy()));
    }

    [Fact]
    public void UnknownSupport_KeepsTodaysChecks()
    {
        var s = VMultiHealthy() with { PenPointerSupported = null, VMultiInstalled = false };
        Assert.Equal(PenOutputBackend.VMultiWindowsInk, s.PenOutput);
        Assert.Equal(["vmulti.notInstalled"], Codes(s)); // and no "unsupported" note: it isn't known to be
    }

    [Fact]
    public void OffWindows_ThereIsNoMethod()
    {
        Assert.Null((PenPointerHealthy() with { Platform = HealthPlatform.Linux }).PenOutput);
        Assert.Empty(Codes(PenPointerHealthy() with { Platform = HealthPlatform.MacOS, PenPointerInstalled = false }));
    }

    public static IEnumerable<object[]> PenPointerFindings()
    {
        yield return [PenPointerHealthy() with { PenPointerInstalled = false }, "penpointer.notInstalled", HealthSeverity.Broken];
        yield return [PenPointerHealthy() with { PenPointerVersionMismatch = true }, "penpointer.versionMismatch", HealthSeverity.Misconfigured];
        yield return [PenPointerHealthy() with { PenPointerFailed = true }, "penpointer.failed", HealthSeverity.Broken];
        yield return [PenPointerHealthy() with { VMultiInstalled = true }, "vmulti.notNeeded", HealthSeverity.Recommendation];
        yield return [PenPointerHealthy() with { Tablets = [new("Tablet A", true, false)] }, "tablet.notPenPointer", HealthSeverity.Misconfigured];
        yield return [PenPointerHealthy() with { Tablets = [new("Tablet A", true, true)] }, "tablet.legacyInk", HealthSeverity.Recommendation];
    }

    [Theory]
    [MemberData(nameof(PenPointerFindings))]
    public void PenPointerPc_RaisesEachFindingAlone(HealthSnapshot s, string code, HealthSeverity severity)
    {
        var finding = Assert.Single(HealthEvaluator.Evaluate(s));
        Assert.Equal(code, finding.Code);
        Assert.Equal(severity, finding.Severity);
    }

    [Fact]
    public void FailedCarriesTheWindowsVersion()
    {
        var f = Assert.Single(HealthEvaluator.Evaluate(PenPointerHealthy() with { PenPointerFailed = true }));
        Assert.Equal("26H2 (build 26300.10075)", f.Evidence?.WindowsVersion);
    }

    [Fact]
    public void AMissingPlugin_SuppressesThePerTabletChecks()
    {
        var s = PenPointerHealthy() with { PenPointerInstalled = false, Tablets = [new("Tablet A", true, false)] };
        Assert.Equal(["penpointer.notInstalled"], Codes(s));
    }

    [Fact]
    public void VMultiIsStillNeeded_WhileATabletIsOnWindowsInk()
    {
        var s = PenPointerHealthy() with { VMultiInstalled = true, Tablets = [new("Tablet A", true, true)] };
        Assert.Equal(["tablet.legacyInk"], Codes(s));
    }

    [Fact]
    public void AnUndetectedWindowsInkTablet_DoesNotKeepVMultiNeeded()
    {
        var s = PenPointerHealthy() with
        {
            VMultiInstalled = true,
            Tablets = [new("Tablet A", true, false, OutputModeIsPenPointer: true), new("Old", false, true)],
        };
        Assert.Equal(["vmulti.notNeeded"], Codes(s));
    }

    [Fact]
    public void AnOptedOutTablet_IsANoteNotAMisconfiguration()
    {
        var s = PenPointerHealthy() with { Tablets = [new("Tablet A", true, false, WinInkOptedOut: true)] };
        Assert.Equal(["tablet.winInkOff"], Codes(s));
    }

    [Fact]
    public void VMultiPc_ExplainsWhyVMultiIsNeeded()
    {
        var f = Assert.Single(HealthEvaluator.Evaluate(VMultiHealthy()));
        Assert.Equal("windows.penPointerUnsupported", f.Code);
        Assert.Equal(HealthSeverity.Information, f.Severity);
        Assert.Equal("23H2 (build 22631.4890)", f.Evidence?.WindowsVersion);
    }

    [Fact]
    public void VMultiPc_WithoutAKnownVersion_HasNoEvidence()
    {
        var f = Assert.Single(HealthEvaluator.Evaluate(VMultiHealthy() with { WindowsVersion = "" }));
        Assert.Null(f.Evidence);
    }

    [Fact]
    public void VMultiPc_ATabletOnPenPointer_IsNotWindowsInk()
    {
        var s = VMultiHealthy() with { Tablets = [new("Tablet A", true, false, OutputModeIsPenPointer: true)] };
        Assert.Contains("tablet.notWinInk", Codes(s));
    }

    [Fact]
    public void ForcedVMulti_OnAPenPointerPc_UsesTheVMultiChecks_WithoutExplaining()
    {
        var s = VMultiHealthy() with { PenPointerSupported = true, PenOutputPreference = PenOutputPreference.VMultiWindowsInk };
        Assert.Equal(PenOutputBackend.VMultiWindowsInk, s.PenOutput);
        Assert.Empty(Codes(s));
        Assert.Equal(["vmulti.notInstalled"], Codes(s with { VMultiInstalled = false }));
    }

    [Fact]
    public void ForcedPenPointer_OnAnUnsupportedPc_UsesThePenPointerChecks()
    {
        var s = PenPointerHealthy() with { PenPointerSupported = false, PenOutputPreference = PenOutputPreference.PenPointer };
        Assert.Equal(PenOutputBackend.PenPointer, s.PenOutput);
        Assert.Empty(Codes(s));
    }

    [Fact]
    public void SnapshotRoundTripsThroughJson_AndResolvesTheSame()
    {
        var s = PenPointerHealthy() with { PenOutputPreference = PenOutputPreference.PenPointer, PenPointerFailed = true };
        var copy = System.Text.Json.JsonSerializer.Deserialize<HealthSnapshot>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.Equal(HealthEvaluator.Evaluate(s).Select(f => f.Id), HealthEvaluator.Evaluate(copy).Select(f => f.Id));
        Assert.Equal(PenOutputBackend.PenPointer, copy.PenOutput);
        Assert.True(copy.Tablets[0].OutputModeIsPenPointer);
    }
}
