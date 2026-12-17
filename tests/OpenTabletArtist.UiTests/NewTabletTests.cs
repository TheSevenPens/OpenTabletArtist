using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>Plugging in a tablet the app has no settings for, through a whole session: it is on the primary display the
/// first time anything in the app is shown it.</summary>
public class NewTabletTests
{
    private static readonly DisplayInfo[] Displays =
    [
        new(1, "Below", 1920, 1080, 2282, 2160, IsPrimary: false),
        new(2, "Left", 3840, 2160, 0, 0, IsPrimary: true),
        new(3, "Right", 3840, 2160, 3840, 0, IsPrimary: false),
    ];

    private sealed class Screens : IDisplayEnumerator
    {
        public IReadOnlyList<DisplayInfo> Enumerate() => Displays;
    }

    private static Profile DriverDefault(string tablet) => new()
    {
        Tablet = tablet,
        OutputMode = Tests.TestOtd.Output(),
        AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 7680, Height = 3240, X = 3840, Y = 1620 },
            Tablet = new AreaSettings { Width = 224, Height = 148, X = 112, Y = 74 },
        },
    };

    private static JObject Plugged(string tablet) => new()
    {
        ["Properties"] = new JObject
        {
            ["Name"] = tablet,
            ["Specifications"] = new JObject { ["Digitizer"] = new JObject { ["Width"] = 224, ["Height"] = 148 } },
        },
    };

    private static async Task PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The session did not settle.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static Settings With(params string[] tablets) =>
        new() { Profiles = new ProfileCollection(tablets.Select(DriverDefault)) };

    /// <summary>A session that has loaded, with one tablet remembered and nothing plugged in.</summary>
    private static async Task<(AppSession App, FakeDaemonTransport Daemon)> Open(Func<bool> typing)
    {
        var daemon = new FakeDaemonTransport { Settings = With("Old") };
        daemon.GetSettingsHandler = async () => { await Task.Yield(); return daemon.Settings; };
        var app = new AppSession(FakeSession.Over(daemon, new MemorySettingsFileStore { Saved = With("Old") }),
            new FakeLifecycle())
        { HasPendingEditorInput = typing };
        app.SetUpNewTablets = new TabletAutoMapper(app, app, app, () => "", _ => { }).MapNewTabletsAsync;
        daemon.Reconnect();
        await PumpUntil(() => app.Profiles.Count == 1);
        return (app, daemon);
    }

    /// <summary>An apply then would go out without what is being typed, and put the old value back in its place.</summary>
    [AvaloniaFact]
    public async Task ItWaitsForSomethingBeingTyped()
    {
        DisplayEnumerator.Use(new Screens());
        try
        {
            bool typing = true;
            var (app, daemon) = await Open(() => typing);
            using var lifetime = app;
            daemon.Tablets = [Plugged("Old")];
            await app.ReloadAsync();
            Assert.Empty(daemon.Applied);

            typing = false;
            await app.ReloadAsync();
            Assert.Single(daemon.Applied);
        }
        finally { DisplayEnumerator.Use(null); }
    }

    /// <summary>The home page showed the other tablets without a status for a few seconds, in another order.</summary>
    [AvaloniaFact]
    public async Task TheOtherTabletsKeepTheirLastSeenTime_WhenSettingsAreApplied()
    {
        DisplayEnumerator.Use(new Screens());
        try
        {
            var (app, daemon) = await Open(() => false);
            using var lifetime = app;
            daemon.Tablets = [Plugged("Old")];
            await app.ReloadAsync();                // seen now
            daemon.Tablets = [];
            await app.ReloadAsync();                // and unplugged
            var seen = app.Profiles.Single().LastSeen;
            Assert.NotNull(seen);

            var shown = new List<DateTime?>();
            app.DataLoaded += () => shown.Add(app.Profiles.First(p => p.Tablet == "Old").LastSeen);
            daemon.Settings = With("Old", "New");
            daemon.Tablets = [Plugged("New")];
            await app.ReloadAsync();
            await app.ApplySettingsAsync(app.CurrentSettings!);

            Assert.True(shown.Count > 2);
            Assert.All(shown, time => Assert.Equal(seen, time));
        }
        finally { DisplayEnumerator.Use(null); }
    }

    /// <summary>The driver says a tablet is there before it has made settings for it.</summary>
    [AvaloniaFact]
    public async Task ATabletWithoutSettingsYet_IsLookedForAgain()
    {
        DisplayEnumerator.Use(new Screens());
        try
        {
            var (app, daemon) = await Open(() => false);
            using var lifetime = app;
            app.NewTabletDelay = TimeSpan.FromMilliseconds(20);
            daemon.Tablets = [Plugged("New")];
            daemon.RaiseTabletsChanged();
            await PumpUntil(() => app.ActiveTabletName == "New");
            Assert.Empty(daemon.Applied);

            daemon.Settings = With("Old", "New");   // and no further event
            await PumpUntil(() => daemon.Applied.Count == 1);
            await PumpUntil(() => app.Profiles.Any(p => p.Tablet == "New"));

            // One that never gets any is not asked about for ever.
            daemon.Tablets = [Plugged("New"), Plugged("Odd")];
            daemon.RaiseTabletsChanged();
            int loads = 0;
            app.DataLoaded += () => loads++;
            for (int i = 0; i < 100; i++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.InRange(loads, 5, 11);
        }
        finally { DisplayEnumerator.Use(null); }
    }

    [AvaloniaFact]
    public async Task ItIsNeverShownSpreadOverEveryDisplay()
    {
        DisplayEnumerator.Use(new Screens());
        try
        {
            var (app, daemon) = await Open(() => false);
            using var lifetime = app;
            var shown = new List<int?>();
            app.DataLoaded += () =>
            {
                if (app.Profiles.FirstOrDefault(p => p.Tablet == "New") is { } item)
                    shown.Add(DisplayMappingApplier.CurrentlyMapped(item.Profile, Displays)?.Number);
            };
            daemon.Settings = With("Old", "New");   // the driver gives it a profile as it is plugged in
            daemon.Tablets = [Plugged("New")];
            await app.ReloadAsync();

            Assert.NotEmpty(shown);
            Assert.All(shown, number => Assert.Equal(2, number));
            Assert.Equal("New", app.ActiveTabletName);
            Assert.Single(daemon.Applied);
            Assert.Equal(SettingsSaveState.Unsaved, app.SaveState);
            // The one that isn't plugged in is not touched.
            Assert.Null(DisplayMappingApplier.CurrentlyMapped(app.Profiles.First(p => p.Tablet == "Old").Profile, Displays));

            await app.ReloadAsync();
            Assert.Single(daemon.Applied);
        }
        finally { DisplayEnumerator.Use(null); }
    }
}
