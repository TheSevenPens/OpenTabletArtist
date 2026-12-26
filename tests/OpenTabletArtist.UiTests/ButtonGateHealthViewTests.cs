using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdHealth.Collector;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The "hold a button to draw" health card's two buttons (#471), as drawn.</summary>
public class ButtonGateHealthViewTests
{
    private static Settings Gated()
    {
        var profile = new Profile { Tablet = "T", OutputMode = TestOtd.Output() };
        profile.BindingSettings.PenButtons = new() { null, null };
        ButtonGateProfile.Write(profile, 2);
        return new Settings { Profiles = new ProfileCollection { profile } };
    }

    [AvaloniaFact]
    public async Task Review_OpensTheButtonsTab_AndTurnOff_TurnsItOff()
    {
        var daemon = new FakeDaemonTransport { Settings = Gated() };
        using var app = new AppSession(FakeSession.Over(daemon, new MemorySettingsFileStore { Saved = Gated() }), new FakeLifecycle());
        daemon.Reconnect();
        await PumpUntil(() => app.CurrentSettings is not null);
        var connection = new FakeConnectionState { IsConnected = true };
        var data = new FakeDeviceData { Profiles = [new ProfileItem(Gated().Profiles.First(), true, null)] };
        using var health = new HealthService(connection, data, new DriverConflictMonitor(),
            _ => new TaskCompletionSource<HealthAnalysisReport>().Task);
        data.RaiseDataLoaded();
        var opened = new List<(string, TabletDetailTab?)>();
        var view = new HealthView
        {
            DataContext = new HealthPageViewModel(app, new DaemonStatusViewModel(connection), health,
                navigateToTablet: (_, _) => { }, navigateToPen: (name, tab) => opened.Add((name, tab))),
        };
        var window = HarnessTests.Show(view);
        Button Named(string text) => view.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == text);

        Named("Review").Command!.Execute(Named("Review").CommandParameter);
        Assert.Equal([("T", TabletDetailTab.PenButtons)], opened);

        Named("Turn off").Command!.Execute(Named("Turn off").CommandParameter);
        await PumpUntil(() => ButtonGateProfile.Read(app.CurrentSettings!.Profiles.First()) == 0);
        Assert.Equal(0, ButtonGateProfile.Read(daemon.Settings!.Profiles.First()));
        window.Close();
    }

    private static async Task PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "UI did not settle.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
