using OpenTabletArtist.Domain.Health;
using OtdHealth;
using CoreSeverity = OtdHealth.HealthSeverity;
using AppHealthEvaluator = OpenTabletArtist.Domain.Health.HealthEvaluator;

namespace OpenTabletArtist.Tests;

/// <summary>The Windows Pen Pointer cards and their actions (docs/design/windows-pen-pointer.md).</summary>
public class PenPointerHealthPresentationTests
{
    private static HealthIssue Card(string code, string? tablet = null, string? version = null) =>
        Assert.Single(HealthIssuePresenter.Present([new(code, CoreSeverity.Recommendation, tablet,
            version == null ? null : new HealthEvidence { WindowsVersion = version }, tablet)]));

    [Theory]
    [InlineData(HealthCheckCodes.PenPointerNotInstalled, RemediationArea.PenPointer)]
    [InlineData(HealthCheckCodes.PenPointerVersionMismatch, RemediationArea.PenPointer)]
    [InlineData(HealthCheckCodes.PenPointerFailed, RemediationArea.UseVMultiInstead)]
    [InlineData(HealthCheckCodes.VMultiNotNeeded, RemediationArea.VMulti)]
    public void SystemCards_LeadToTheRightPlace(string code, RemediationArea area) =>
        Assert.Equal(area, Card(code).Remediation!.Area);

    [Fact]
    public void Unsupported_IsAnExplanationWithNoButton_NamingTheVersionWhenKnown()
    {
        var card = Card(HealthCheckCodes.WindowsPenPointerUnsupported, version: "23H2 (build 22631.4890)");
        Assert.Null(card.Remediation);
        Assert.Contains("(23H2 (build 22631.4890))", card.Detail);
        Assert.Contains("24H2", card.Detail);
        Assert.DoesNotContain("()", Card(HealthCheckCodes.WindowsPenPointerUnsupported).Detail);
    }

    [Fact]
    public void Failed_OffersVMulti_AndNamesTheVersion()
    {
        var card = Card(HealthCheckCodes.PenPointerFailed, version: "24H2 (build 26100.1000)");
        Assert.Equal("Use VMulti", card.Remediation!.ActionLabel);
        Assert.Contains("24H2 (build 26100.1000)", card.Detail);
    }

    [Fact]
    public void NotPenPointer_RestoresPenBehavior_WithAReview()
    {
        var card = Card(HealthCheckCodes.TabletNotPenPointer, "Tablet A");
        Assert.Equal("tablet.notPenPointer:Tablet A", card.Id);
        Assert.Equal(new Remediation("Fix", RemediationArea.RestorePenBehavior, "Tablet A"), card.Remediation);
        Assert.Equal(RemediationArea.TabletPenBehavior, card.Secondary!.Area);
    }

    [Fact]
    public void LegacyInk_OffersASwitch_AndWarnsAboutMouseButtons()
    {
        var card = Card(HealthCheckCodes.TabletLegacyInk, "Tablet A");
        Assert.Equal(new Remediation("Switch", RemediationArea.SwitchTabletToPenPointer, "Tablet A"), card.Remediation);
        Assert.Contains("mouse click", card.Detail);
        Assert.Equal(RemediationArea.TabletPenBehavior, card.Secondary!.Area);   // the tablet's own mode
    }

    [Fact]
    public void OnAPenPointerPc_NoVMultiOrWindowsInkCardIsShown()
    {
        var issues = AppHealthEvaluator.Evaluate(new HealthInputs
        {
            IsWindows = true,
            DaemonConnected = true,
            PenPointerSupported = true,
            PenPointerInstalled = true,
            WinInkInstalled = false,
            VMultiInstalled = false,
            Tablets = [new TabletHealthInput("Tablet A", true, false, OutputModeIsPenPointer: true)],
        });
        Assert.Empty(issues);
    }

    [Fact]
    public void OnAPcWithUnknownSupport_TheVMultiCardsAreUnchanged()
    {
        var issues = AppHealthEvaluator.Evaluate(new HealthInputs
        {
            IsWindows = true,
            DaemonConnected = true,
            WinInkInstalled = true,
            VMultiInstalled = false,
            Tablets = [new TabletHealthInput("Tablet A", true, true)],
        });
        Assert.Equal(["vmulti.notInstalled"], issues.Select(i => i.Id));
    }

    [Fact]
    public void ThePreferenceReachesTheEvaluator()
    {
        var inputs = new HealthInputs
        {
            IsWindows = true,
            DaemonConnected = true,
            PenPointerSupported = true,
            PenPointerInstalled = true,
            WinInkInstalled = true,
            VMultiInstalled = false,
            Tablets = [new TabletHealthInput("Tablet A", true, true)],
        };
        Assert.Equal(["tablet.legacyInk:Tablet A"], AppHealthEvaluator.Evaluate(inputs).Select(i => i.Id));
        Assert.Equal(["vmulti.notInstalled"], AppHealthEvaluator.Evaluate(
            inputs with { PenOutputPreference = PenOutputPreference.VMultiWindowsInk }).Select(i => i.Id));
    }
}
