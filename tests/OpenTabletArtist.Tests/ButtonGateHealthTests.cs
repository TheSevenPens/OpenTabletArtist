using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Domain.Health;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop.Profiles;
using OtdHealth.Collector;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The health message that "hold a button to draw" is on (#471), for someone who has forgotten turning it
/// on and wonders why the pen won't draw.</summary>
public class ButtonGateHealthTests
{
    private static HealthIssue[] Gates(HealthInputs i) =>
        HealthEvaluator.Evaluate(i).Where(x => x.Id.StartsWith("experimental.buttonGate")).ToArray();

    private static HealthInputs On(params ButtonGateInput[] gates) =>
        new() { DaemonConnected = true, WinInkInstalled = true, VMultiInstalled = true, ButtonGates = gates };

    [Fact]
    public void WhileItIsOn_ItIsInformation_SaysWhichButton_AndOffersTheWayOut()
    {
        var issue = Assert.Single(Gates(On(new ButtonGateInput("Wacom", 2))));

        Assert.Equal(HealthSeverity.Information, issue.Severity);
        Assert.Contains("Experimental", issue.Title);
        Assert.Contains("button 2", issue.Detail);
        Assert.Contains("Wacom", issue.Detail);
        Assert.Equal(new Remediation("Turn off", RemediationArea.TurnOffButtonGate, "Wacom"), issue.Remediation);
        Assert.Equal(new Remediation("Review", RemediationArea.TabletPenButtons, "Wacom"), issue.Secondary);
        Assert.Equal(TabletDetailTab.PenButtons, HealthPageViewModel.TabFor(issue.Secondary!.Area));
    }

    [Fact]
    public void APenThatCantDrawAtAll_IsMoreThanInformation() =>
        Assert.Equal(HealthSeverity.Misconfigured,
            Assert.Single(Gates(On(new ButtonGateInput("Wacom", 3, PenLacksButton: true)))).Severity);

    [Fact]
    public void OffOrNotConnected_SaysNothing_AndTwoTabletsAreTwoMessages()
    {
        Assert.Empty(Gates(On()));
        Assert.Empty(Gates(On(new ButtonGateInput("A", 1)) with { DaemonConnected = false }));
        Assert.Equal(2, Gates(On(new ButtonGateInput("A", 1), new ButtonGateInput("B", 1))).Select(i => i.Id).Distinct().Count());
    }

    [Theory]
    [InlineData(2, 2, true, null, HealthSeverity.Information)]
    [InlineData(2, 1, true, null, HealthSeverity.Misconfigured)] // the pen lacks the button
    [InlineData(0, 2, true, null, null)]                         // off
    [InlineData(2, 2, false, null, null)]                        // a tablet that isn't connected
    [InlineData(2, 2, true, false, null)]                        // a driver without the filter: the pen draws normally
    public void TheService_ReadsItFromTheConnectedTablets(int gate, int buttons, bool detected, bool? hasGate, HealthSeverity? expected)
    {
        var profile = new Profile { Tablet = "Wacom", OutputMode = TestOtd.Output() };
        profile.BindingSettings.PenButtons = new();
        for (int i = 0; i < buttons; i++) profile.BindingSettings.PenButtons.Add(null);
        ButtonGateProfile.Write(profile, gate);
        var data = new FakeDeviceData { HasButtonGate = hasGate, Profiles = [new ProfileItem(profile, detected, null)] };
        using var service = new HealthService(new FakeConnectionState { IsConnected = true }, data, new DriverConflictMonitor(),
            collectForTest: _ => new TaskCompletionSource<HealthAnalysisReport>().Task);

        data.RaiseDataLoaded();
        HealthSeverity? Shown() => service.Issues.SingleOrDefault(i => i.Id == "experimental.buttonGate:Wacom")?.Severity;
        Assert.Equal(expected, Shown());

        // And it goes when it is turned off.
        ButtonGateProfile.Write(profile, 0);
        data.RaiseDataLoaded();
        Assert.Null(Shown());
    }
}
