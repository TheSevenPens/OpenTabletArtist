namespace OtdHealth.Tests;

/// <summary>The evaluator with per-tablet pen output (docs/design/per-tablet-pen-output.md): both stacks are
/// checked on every Windows PC, more severely when a connected tablet relies on one, and each tablet is judged
/// by its own method.</summary>
public class PenPointerHealthTests
{
    /// <summary>A healthy PC that can run Pen Pointer: both plugins and VMulti installed, one tablet on each
    /// method.</summary>
    private static HealthSnapshot Healthy() => new()
    {
        Platform = HealthPlatform.Windows,
        DaemonConnected = true,
        PenPointerSupported = true,
        PenPointerInstalled = true,
        WinInkInstalled = true,
        VMultiInstalled = true,
        WindowsVersion = "26H2 (build 26300.10075)",
        Tablets = [new("Ink", true, true), new("Pointer", true, false, OutputModeIsPenPointer: true)],
    };

    private static TabletHealthSnapshot OnInk(string name = "Ink") => new(name, true, true);
    private static TabletHealthSnapshot OnPointer(string name = "Pointer") => new(name, true, false, OutputModeIsPenPointer: true);

    private static string[] Codes(HealthSnapshot s) => HealthEvaluator.Evaluate(s).Select(f => f.Code).ToArray();

    private static HealthFinding Only(HealthSnapshot s) => Assert.Single(HealthEvaluator.Evaluate(s));

    [Fact]
    public void Healthy_IsQuiet()
    {
        Assert.Empty(Codes(Healthy()));
        Assert.Empty(Codes(Healthy() with { Tablets = [OnInk()] }));
        Assert.Empty(Codes(Healthy() with { Tablets = [OnPointer()] }));
    }

    [Fact]
    public void OffWindows_NoPenOutputChecks() =>
        Assert.Empty(Codes(Healthy() with { Platform = HealthPlatform.MacOS, PenPointerInstalled = false, VMultiInstalled = false }));

    // --- VMulti is never optional (question B) ---

    [Fact]
    public void MissingVMulti_IsBroken_WhenATabletIsOnWindowsInk()
    {
        var f = Only(Healthy() with { VMultiInstalled = false });
        Assert.Equal(("vmulti.notInstalled", HealthSeverity.Broken), (f.Code, f.Severity));
    }

    [Fact]
    public void MissingVMulti_IsStillMisconfigured_WithEveryTabletOnPenPointer()
    {
        var f = Only(Healthy() with { VMultiInstalled = false, Tablets = [OnPointer()] });
        Assert.Equal(("vmulti.notInstalled", HealthSeverity.Misconfigured), (f.Code, f.Severity));
    }

    [Fact]
    public void AnUndetectedWindowsInkTablet_DoesNotMakeVMultiBroken()
    {
        var f = Only(Healthy() with { VMultiInstalled = false, Tablets = [OnPointer(), new("Old", false, true)] });
        Assert.Equal(HealthSeverity.Misconfigured, f.Severity);
    }

    // --- The plugins: broken when relied on, a suggestion otherwise ---

    public static IEnumerable<object[]> PluginFindings()
    {
        yield return [Healthy() with { WinInkInstalled = false }, "winink.notInstalled", HealthSeverity.Broken];
        yield return [Healthy() with { WinInkInstalled = false, Tablets = [OnPointer()] }, "winink.notInstalled", HealthSeverity.Recommendation];
        yield return [Healthy() with { WinInkVersionMismatch = true }, "winink.versionMismatch", HealthSeverity.Misconfigured];
        yield return [Healthy() with { WinInkVersionMismatch = true, Tablets = [OnPointer()] }, "winink.versionMismatch", HealthSeverity.Recommendation];
        yield return [Healthy() with { PenPointerInstalled = false }, "penpointer.notInstalled", HealthSeverity.Broken];
        yield return [Healthy() with { PenPointerInstalled = false, Tablets = [OnInk()] }, "penpointer.notInstalled", HealthSeverity.Recommendation];
        yield return [Healthy() with { PenPointerVersionMismatch = true }, "penpointer.versionMismatch", HealthSeverity.Misconfigured];
        yield return [Healthy() with { PenPointerVersionMismatch = true, Tablets = [OnInk()] }, "penpointer.versionMismatch", HealthSeverity.Recommendation];
        yield return [Healthy() with { PenPointerFailed = true }, "penpointer.failed", HealthSeverity.Broken];
    }

    [Theory]
    [MemberData(nameof(PluginFindings))]
    public void EachPluginFinding_Alone_AtItsSeverity(HealthSnapshot s, string code, HealthSeverity severity)
    {
        var f = Only(s);
        Assert.Equal((code, severity), (f.Code, f.Severity));
    }

    [Fact]
    public void AFailedPenPointerDevice_MattersOnlyToATabletOnIt() =>
        Assert.Empty(Codes(Healthy() with { PenPointerFailed = true, Tablets = [OnInk()] }));

    [Fact]
    public void FailedCarriesTheWindowsVersion() =>
        Assert.Equal("26H2 (build 26300.10075)", Only(Healthy() with { PenPointerFailed = true }).Evidence?.WindowsVersion);

    // --- A Windows that can't run Pen Pointer ---

    [Fact]
    public void UnsupportedWindows_SaysSoOnce_AndSkipsThePenPointerPlugin()
    {
        var f = Only(Healthy() with { PenPointerSupported = false, PenPointerInstalled = false, Tablets = [OnInk()] });
        Assert.Equal(("windows.penPointerUnsupported", HealthSeverity.Information), (f.Code, f.Severity));
        Assert.Equal("26H2 (build 26300.10075)", f.Evidence?.WindowsVersion);
    }

    [Fact]
    public void UnsupportedWindows_WithoutAKnownVersion_HasNoEvidence() =>
        Assert.Null(Only(Healthy() with { PenPointerSupported = false, WindowsVersion = "", Tablets = [OnInk()] }).Evidence);

    [Fact]
    public void ATabletOnPenPointer_OnAWindowsThatCantRunIt_IsBroken()
    {
        var s = Healthy() with { PenPointerSupported = false, Tablets = [OnPointer()] };
        var f = Assert.Single(HealthEvaluator.Evaluate(s), f => f.Code == "tablet.penPointerUnavailable");
        Assert.Equal((HealthSeverity.Broken, "Pointer"), (f.Severity, f.TabletName));
    }

    // --- A Windows that runs it without high-resolution positions (Windows 10) ---

    [Fact]
    public void LowResolution_IsASuggestionToATabletOnIt_AndOtherwiseANote()
    {
        var pc = Healthy() with { PenPointerLowResolution = true, WindowsVersion = "22H2 (build 19045.7807)" };

        var used = Only(pc with { Tablets = [OnPointer()] });
        Assert.Equal(("windows.penPointerLowResolution", HealthSeverity.Recommendation), (used.Code, used.Severity));
        Assert.Equal("22H2 (build 19045.7807)", used.Evidence?.WindowsVersion);

        var unused = Only(pc with { Tablets = [OnInk()] });
        Assert.Equal(("windows.penPointerLowResolution", HealthSeverity.Information), (unused.Code, unused.Severity));
    }

    [Fact]
    public void LowResolution_SaysNothing_WhereThisWindowsCantRunItAtAll() =>
        Assert.Equal(["windows.penPointerUnsupported"],
            Codes(Healthy() with { PenPointerSupported = false, PenPointerLowResolution = true, Tablets = [OnInk()] }));

    [Fact]
    public void UnknownSupport_RaisesNothingAboutIt() =>
        Assert.Empty(Codes(Healthy() with { PenPointerSupported = null }));

    // --- Each tablet on its own method ---

    [Fact]
    public void ATabletOnNoPenMode_IsMisconfigured()
    {
        var f = Only(Healthy() with { Tablets = [new("Plain", true, false)] });
        Assert.Equal(("tablet.noPenMode", HealthSeverity.Misconfigured, "Plain"), (f.Code, f.Severity, f.TabletName));
    }

    [Fact]
    public void AnOptedOutTablet_IsANoteNotAMisconfiguration() =>
        Assert.Equal(["tablet.winInkOff"], Codes(Healthy() with { Tablets = [new("Plain", true, false, WinInkOptedOut: true)] }));

    [Fact]
    public void WindowsInk_IsAValidChoice_OnAPcThatCanRunPenPointer() =>
        Assert.Empty(Codes(Healthy() with { Tablets = [OnInk("A"), OnInk("B")] }));

    [Fact]
    public void SnapshotRoundTripsThroughJson()
    {
        var s = Healthy() with { PenPointerFailed = true, VMultiInstalled = false };
        var copy = System.Text.Json.JsonSerializer.Deserialize<HealthSnapshot>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.Equal(HealthEvaluator.Evaluate(s).Select(f => f.Id), HealthEvaluator.Evaluate(copy).Select(f => f.Id));
        Assert.True(copy.Tablets[1].OutputModeIsPenPointer);
    }
}
