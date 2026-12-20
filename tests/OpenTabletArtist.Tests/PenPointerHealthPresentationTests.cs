using OpenTabletArtist.Domain.Health;
using OtdHealth;
using CoreSeverity = OtdHealth.HealthSeverity;
using AppHealthEvaluator = OpenTabletArtist.Domain.Health.HealthEvaluator;

namespace OpenTabletArtist.Tests;

/// <summary>The pen-output cards and their actions, with per-tablet pen output
/// (docs/design/per-tablet-pen-output.md).</summary>
public class PenPointerHealthPresentationTests
{
    private static HealthIssue Card(string code, string? tablet = null, string? version = null,
        CoreSeverity severity = CoreSeverity.Recommendation) =>
        Assert.Single(HealthIssuePresenter.Present([new(code, severity, tablet,
            version == null ? null : new HealthEvidence { WindowsVersion = version }, tablet)]));

    [Theory]
    // A missing or incompatible plugin's Fix puts the bundled one back (docs/design/bundled-plugins.md).
    [InlineData(HealthCheckCodes.PenPointerNotInstalled, RemediationArea.RestorePenPointer)]
    [InlineData(HealthCheckCodes.PenPointerVersionMismatch, RemediationArea.RestorePenPointer)]
    [InlineData(HealthCheckCodes.WinInkNotInstalled, RemediationArea.RestoreWindowsInk)]
    [InlineData(HealthCheckCodes.WinInkVersionMismatch, RemediationArea.RestoreWindowsInk)]
    [InlineData(HealthCheckCodes.PenPointerFailed, RemediationArea.PenPointer)]
    [InlineData(HealthCheckCodes.VMultiNotInstalled, RemediationArea.VMulti)]
    public void SystemCards_LeadToTheRightPlace(string code, RemediationArea area) =>
        Assert.Equal(area, Card(code).Remediation!.Area);

    [Fact]
    public void Unsupported_IsAnExplanationWithNoButton_NamingTheVersionWhenKnown()
    {
        var card = Card(HealthCheckCodes.WindowsPenPointerUnsupported, version: "23H2 (build 22631.4890)");
        Assert.Null(card.Remediation);
        Assert.Contains("(23H2 (build 22631.4890))", card.Detail);
        Assert.Contains("24H2", card.Detail);
        Assert.Contains("Windows 10 version 1809", card.Detail);
        Assert.DoesNotContain("()", Card(HealthCheckCodes.WindowsPenPointerUnsupported).Detail);
    }

    /// <summary>Windows 10: it works, so there is no button, and the card says the one thing that differs.</summary>
    [Fact]
    public void LowResolution_NamesTheCostAndWhatAvoidsIt_WithNoButton()
    {
        var card = Card(HealthCheckCodes.WindowsPenPointerLowResolution, version: "22H2 (build 19045.7807)");
        Assert.Equal("windows.penPointerLowResolution", card.Id);
        Assert.Null(card.Remediation);
        Assert.Contains("(22H2 (build 19045.7807))", card.Detail);
        Assert.Contains("high-resolution pen positions", card.Detail);
        Assert.Contains("Windows 11", card.Detail);
        Assert.Contains("Windows Ink", card.Detail);
        Assert.DoesNotContain("()", Card(HealthCheckCodes.WindowsPenPointerLowResolution).Detail);
    }

    [Fact]
    public void Failed_PointsAtWindowsInk_AndNamesTheVersion()
    {
        var card = Card(HealthCheckCodes.PenPointerFailed, version: "24H2 (build 26100.1000)");
        Assert.Contains("Windows Ink", card.Detail);
        Assert.Contains("24H2 (build 26100.1000)", card.Detail);
    }

    /// <summary>VMulti must not read as optional (question B): the Misconfigured copy says why it matters even
    /// with no tablet on Windows Ink, and the Broken copy names the tablets that need it.</summary>
    [Fact]
    public void MissingVMulti_SaysWhyItMatters_AtEitherSeverity()
    {
        var spare = Card(HealthCheckCodes.VMultiNotInstalled, severity: CoreSeverity.Misconfigured);
        Assert.Equal(OpenTabletArtist.Domain.Health.HealthSeverity.Misconfigured, spare.Severity);
        Assert.Contains("safe fallback", spare.Detail);
        Assert.Contains("proven", spare.Detail);
        Assert.Equal("Install", spare.Remediation!.ActionLabel);

        var needed = Card(HealthCheckCodes.VMultiNotInstalled, severity: CoreSeverity.Broken);
        Assert.Contains("Tablets on Windows Ink", needed.Detail);
    }

    [Fact]
    public void NoPenMode_RestoresPenBehavior_AndReviewsTheTabletsOutput()
    {
        var card = Card(HealthCheckCodes.TabletNoPenMode, "Tablet A");
        Assert.Equal("tablet.noPenMode:Tablet A", card.Id);
        Assert.Equal(new Remediation("Fix", RemediationArea.RestorePenBehavior, "Tablet A"), card.Remediation);
        Assert.Equal(new Remediation("Review", RemediationArea.TabletOutput, "Tablet A"), card.Secondary);
    }

    [Fact]
    public void PenPointerUnavailable_MovesTheTabletToWindowsInk()
    {
        var card = Card(HealthCheckCodes.TabletPenPointerUnavailable, "Tablet A");
        Assert.Equal("tablet.penPointerUnavailable:Tablet A", card.Id);
        Assert.Equal(new Remediation("Use Windows Ink", RemediationArea.SwitchTabletToWindowsInk, "Tablet A"), card.Remediation);
        Assert.Equal(RemediationArea.TabletOutput, card.Secondary!.Area);
    }

    [Fact]
    public void ATabletOnPenPointer_WithNoVMulti_StillGetsTheVMultiCard()
    {
        var issues = AppHealthEvaluator.Evaluate(new HealthInputs
        {
            IsWindows = true,
            DaemonConnected = true,
            PenPointerSupported = true,
            PenPointerInstalled = true,
            WinInkInstalled = true,
            VMultiInstalled = false,
            Tablets = [new TabletHealthInput("Tablet A", true, false, OutputModeIsPenPointer: true)],
        });
        var card = Assert.Single(issues);
        Assert.Equal(("vmulti.notInstalled", OpenTabletArtist.Domain.Health.HealthSeverity.Misconfigured), (card.Id, card.Severity));
    }

    [Fact]
    public void ATabletOnWindowsInk_OnAPcThatCanRunPenPointer_RaisesNothing()
    {
        var issues = AppHealthEvaluator.Evaluate(new HealthInputs
        {
            IsWindows = true,
            DaemonConnected = true,
            PenPointerSupported = true,
            PenPointerInstalled = true,
            WinInkInstalled = true,
            VMultiInstalled = true,
            Tablets = [new TabletHealthInput("Tablet A", true, true)],
        });
        Assert.Empty(issues);
    }
}
