using System;
using System.IO;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Plugin.Tablet;
using Xunit;

namespace OtdInterop.Tests;

public class SettingsSessionTests
{
    // OutputMode is a required member of Profile as of OpenTabletDriver 0.6.8.
    private static OpenTabletDriver.Desktop.Reflection.PluginSettingStore AbsoluteOutput() =>
        new(typeof(OpenTabletDriver.Desktop.Output.AbsoluteMode));

    internal static Settings Document(float width = 100) => new()
    {
        Profiles = new ProfileCollection
        {
            new Profile
            {
                Tablet = "T",
                OutputMode = AbsoluteOutput(),
                AbsoluteModeSettings = new AbsoluteModeSettings
                {
                    Tablet = new AreaSettings { Width = width, Height = 50, X = 50, Y = 25 },
                    Display = new AreaSettings { Width = 1920, Height = 1080, X = 960, Y = 540 }
                }
            }
        }
    };

    /// <summary>
    /// Closing while a write is out does not wait for it, and nothing is saved behind it (#919).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The existing close test holds the <em>preflight read</em>, which is the easy half: nothing has
    /// been sent, so refusing is free. This holds the write itself, with a Save queued behind it.
    /// </para>
    /// <para>
    /// The operation timeout is deliberately far longer than the close budget. My first version had it
    /// at 50 ms against a two-second budget, so the RPC timeout released the gate on its own and the
    /// close never had to cancel anything — the test passed with the cancellation removed, and I claimed
    /// otherwise because the mutation I checked it against changed the timeout as well as the token and
    /// I credited the wrong one. Inverted here: only cancellation can free the gate inside the budget.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ClosingDuringAWriteIsBoundedAndTheQueuedSaveNeverRuns()
    {
        var (session, daemon, store) = await Open(TimeSpan.FromSeconds(30));
        var inFlight = new TaskCompletionSource<bool>();
        daemon.SetSettingsHandler = _ => inFlight.Task;
        try
        {
            var apply = session.ApplyAsync(Document(120));
            var queued = session.SaveAsync();

            Assert.True(await session.CloseAsync(TimeSpan.FromMilliseconds(500)),
                "close must cancel the outstanding write rather than wait out its RPC timeout");
            Assert.False((await apply).IsLive);
            Assert.Equal(SettingsSaveStatus.Disconnected, (await queued).Status);
            Assert.Equal(0, store.Attempts);

            // The write lands afterwards, as it is entitled to. It must change nothing here.
            inFlight.SetResult(true);
            Assert.Equal(0, store.Attempts);
            Assert.Equal(SettingsReloadStatus.Disconnected, (await session.ReloadAsync()).Status);
        }
        finally { inFlight.TrySetResult(true); }
    }

    /// <summary>
    /// A close whose budget expires against genuinely stuck work says so rather than claiming success.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>QuitSequence</c> bounds its own stop step, but it relies on this answer being truthful about
    /// whether local work actually settled. A close that returned true regardless would make that
    /// bounding meaningless.
    /// </para>
    /// <para>
    /// The distinction being drawn: closing admits no new persistence and cancels what is queued. It
    /// cannot revoke a filesystem write already executing — nothing can — and that write may finish
    /// after the close has given up on it. What the answer reports is whether it settled in time, not
    /// whether it was stopped.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ACloseBudgetThatExpires_ReportsThatWorkDidNotSettle()
    {
        var (session, _, store) = await Open();
        using var blocked = new ManualResetEventSlim(false);
        store.BlockInsideSave = blocked;

        // Started off the test's own synchronization context. The block happens inside a synchronous file
        // write, and xUnit runs continuations on a context with limited concurrency — so blocking there
        // directly stops this test's awaits from ever resuming, which is a deadlock in the test rather
        // than a finding about the code.
        var save = Task.Run(() => session.SaveAsync());
        try
        {
            await WaitFor(() => store.Attempts > 0, "the save to reach the file");

            Assert.False(await session.CloseAsync(TimeSpan.FromMilliseconds(200)),
                "a close that could not settle its own work must not report success");
        }
        finally { blocked.Set(); }

        // It finishes afterwards, which is the point: the close reported that it had not settled, not
        // that it had been stopped.
        await save;
    }

    private static async Task WaitFor(Func<bool> until, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!until())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting for {what}.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// A write finishing after its connection was replaced cannot reach the replacement (#919).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The uncertain-write test covers a late completion against the session that issued it. This is the
    /// other direction: the reconnect has happened, a new session owns the connection, and the old
    /// session must not be able to act on the completion.
    /// </para>
    /// <para>
    /// What the replacement sees is the more interesting half, and it is not "nothing". The late write
    /// <em>does</em> reach the daemon — <c>SetSettings</c> takes no cancellation token, so a fresh pipe
    /// is not a barrier against work already accepted. The daemon really is holding different settings
    /// afterwards, and the replacement treats that as what it is: an outside change, which pauses it
    /// rather than being quietly overwritten. That is the protection doing its job, not an accident.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AWriteCompletingAfterAReconnect_CannotWriteToTheReplacementSession()
    {
        var daemon = new FakeDaemonTransport { Settings = Document() };
        daemon.Reconnect();
        var store = new MemorySettingsFileStore { Saved = Document() };

        var old = new SettingsCoordinator(daemon, store, "settings.json", TimeSpan.FromMilliseconds(50));
        Assert.Equal(SettingsReloadStatus.Adopted, (await old.ReloadAsync()).Status);

        var inFlight = new TaskCompletionSource<bool>();
        daemon.SetSettingsHandler = _ => inFlight.Task;
        var orphaned = old.ApplyAsync(Document(180));
        Assert.False((await orphaned).IsLive, "the write never returned, so it cannot be live");

        // The connection is replaced and a fresh session takes over, as OtdSession does on reconnect.
        daemon.SetSettingsHandler = null;
        daemon.Reconnect();
        var replacement = new SettingsCoordinator(daemon, store, "settings.json");
        Assert.Equal(SettingsReloadStatus.Adopted, (await replacement.ReloadAsync()).Status);

        // The old write finally completes. It belongs to a connection that is gone — but it still lands
        // in the daemon, because nothing on this side can stop work the daemon already accepted.
        inFlight.SetResult(true);
        // The daemon records the attempt before awaiting, and only stores the settings once the write
        // completes — so waiting on Applied would wait for something that already happened.
        await WaitFor(() => SettingsCodec.Same(daemon.Settings!, Document(180)),
                      "the orphaned write to land in the daemon");

        // The old session can do nothing with that, which is the guarantee it owes.
        var before = store.Attempts;
        Assert.Equal(SettingsReloadStatus.Disconnected, (await old.ReloadAsync()).Status);
        Assert.Equal(SettingsSaveStatus.Disconnected, (await old.SaveAsync()).Status);
        Assert.Equal(before, store.Attempts);

        // And the replacement pauses on it rather than writing over it: from where it stands, this is an
        // outside change like any other, and it is right about that.
        Assert.Equal(SettingsApplyStatus.ChangedElsewhere,
            (await replacement.ApplyAsync(Document(140))).Status);
        Assert.True(replacement.IsPaused);

        // Reload is the way out, as everywhere else.
        Assert.Equal(SettingsReloadStatus.Adopted, (await replacement.ReloadAsync()).Status);
        Assert.True((await replacement.ApplyAsync(Document(140))).IsLive);

        replacement.Dispose();
        old.Dispose();
    }

    /// <summary>
    /// The daemon builds a tablet's pipeline only when it receives settings, so one built before a plugin it
    /// needed was loaded stays without it. An apply of unchanged settings sends nothing; a resend sends them.
    /// </summary>
    [Fact]
    public async Task UnchangedSettings_AnApplySendsNothing_AResendSendsThem()
    {
        var (session, daemon, _) = await Open();

        Assert.Equal(SettingsApplyStatus.NoChange, (await session.ApplyAsync(Document())).Status);
        Assert.Empty(daemon.Applied);

        Assert.Equal(SettingsApplyStatus.AppliedLive, (await session.ResendAsync()).Status);
        var sent = Assert.Single(daemon.Applied);
        Assert.True(SettingsCodec.Same(Document(), sent));
    }

    /// <summary>A resend is a write like any other: settings changed outside the app stop it, as they stop an apply.</summary>
    [Fact]
    public async Task AResend_IsRefusedWhenTheDaemonChangedElsewhere()
    {
        var (session, daemon, _) = await Open();
        daemon.Settings = Document(150);

        Assert.Equal(SettingsApplyStatus.ChangedElsewhere, (await session.ResendAsync()).Status);
        Assert.Empty(daemon.Applied);
    }

    private static async Task<(SettingsCoordinator Session, FakeDaemonTransport Daemon, MemorySettingsFileStore Store)>
        Open(TimeSpan? timeout = null)
    {
        var daemon = new FakeDaemonTransport { Settings = Document() };
        daemon.Reconnect();
        var store = new MemorySettingsFileStore { Saved = Document() };
        var session = new SettingsCoordinator(daemon, store, "settings.json", timeout);
        Assert.Equal(SettingsReloadStatus.Adopted, (await session.ReloadAsync()).Status);
        return (session, daemon, store);
    }

    [Fact]
    public async Task SaveRepairsInvalidAreasAndConfirmsThemBeforeWriting()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        daemon.Settings!.Profiles[0].AbsoluteModeSettings = null!;
        await session.ReloadAsync();
        Assert.True((await session.SaveAsync()).IsSaved);
        Assert.NotNull(daemon.Settings.Profiles[0].AbsoluteModeSettings!.Display);
        Assert.NotNull(store.Saved!.Profiles[0].AbsoluteModeSettings!.Tablet);
    }

    [Fact]
    public async Task ExplicitRestoreAdoptsTheCurrentFileAsItsSavedBaseline()
    {
        var (session, _, store) = await Open();
        using var lifetime = session;
        store.Saved = Document(160);
        Assert.True((await session.RestoreSavedAsync()).IsRestored);
        Assert.False(session.HasUnsavedChanges);
        Assert.Equal(160, session.GetCurrent()!.Settings.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
        Assert.Equal(0, store.Attempts);
    }

    [Fact]
    public async Task RestoreWithoutAReadableSourceDoesNotApplyOrPause()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        store.Saved = null;
        Assert.Equal(SettingsRestoreStatus.SourceUnavailable, (await session.RestoreSavedAsync()).Status);
        Assert.Empty(daemon.Applied);
        Assert.False(session.IsPaused);
    }

    [Fact]
    public async Task ApplyIsLiveOnlyAndExplicitSavePersistsConfirmedValues()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        Assert.False(session.HasUnsavedChanges);
        var outcome = await session.ApplyAsync(Document(120));
        Assert.True(outcome.IsLive);
        Assert.Equal(120, daemon.Settings!.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
        Assert.Equal(0, store.Attempts);
        Assert.True(session.HasUnsavedChanges);
        Assert.True((await session.SaveAsync()).IsSaved);
        Assert.Equal(1, store.Attempts);
        Assert.Equal(120, store.Saved!.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
        Assert.False(session.HasUnsavedChanges);
    }

    [Fact]
    public async Task DocumentSnapshotsAreDetachedAndAdmissionCopiesQueuedInput()
    {
        var (session, daemon, _) = await Open();
        using var lifetime = session;
        session.GetCurrent()!.Settings.Profiles[0].Tablet = "mutated";
        Assert.Equal("T", session.GetCurrent()!.Settings.Profiles[0].Tablet);
        var release = new TaskCompletionSource<bool>();
        daemon.SetSettingsHandler = _ => release.Task;
        var first = session.ApplyAsync(Document(120));
        var input = Document(140);
        var second = session.ApplyAsync(input);
        input.Profiles[0].Tablet = "mutated";
        release.SetResult(true);
        Assert.True((await first).IsLive);
        Assert.True((await second).IsLive);
        Assert.Equal("T", daemon.Settings!.Profiles[0].Tablet);
        Assert.Equal(140, daemon.Settings.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
    }

    [Fact]
    public async Task SaveWaitsForAllAdmittedApplies()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        var release = new TaskCompletionSource<bool>();
        daemon.SetSettingsHandler = _ => release.Task;
        var apply = session.ApplyAsync(Document(120));
        var save = session.SaveAsync();
        Assert.False(save.IsCompleted);
        Assert.Equal(0, store.Attempts);
        release.SetResult(true);
        await apply;
        Assert.True((await save).IsSaved);
        Assert.Equal(120, store.Saved!.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutsideChangesPauseUntilExplicitReload(bool inDaemon)
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        if (inDaemon) daemon.Settings = Document(160);
        else store.Saved = Document(160);
        Assert.Equal(SettingsSaveStatus.Paused, (await session.SaveAsync()).Status);
        Assert.True(session.IsPaused);
        Assert.Equal(SettingsApplyStatus.ChangedElsewhere, (await session.ApplyAsync(Document(120))).Status);
        Assert.Empty(daemon.Applied);
        Assert.Equal(0, store.Attempts);
        Assert.Equal(SettingsReloadStatus.Adopted, (await session.ReloadAsync()).Status);
        Assert.False(session.IsPaused);
        Assert.True((await session.ApplyAsync(Document(120))).IsLive);
    }

    [Fact]
    public async Task RefreshObservesWithoutDiscardingTheAppDocument()
    {
        var (session, daemon, _) = await Open();
        using var lifetime = session;
        daemon.Settings = Document(160);
        Assert.Equal(SettingsReloadStatus.Paused, (await session.RefreshAsync()).Status);
        Assert.Equal(100, session.GetCurrent()!.Settings.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
        Assert.Equal(160, (await session.ReloadAsync()).Adopted!.Settings.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
    }

    [Fact]
    public async Task FailedSaveRemainsDirtyAndOnlyExplicitSaveRetries()
    {
        var (session, _, store) = await Open();
        using var lifetime = session;
        await session.ApplyAsync(Document(120));
        store.SaveSucceeds = false;
        Assert.Equal(SettingsSaveStatus.Failed, (await session.SaveAsync()).Status);
        await session.RefreshAsync();
        await session.ApplyAsync(Document(140));
        Assert.Equal(1, store.Attempts);
        Assert.True(session.HasUnsavedChanges);
        store.SaveSucceeds = true;
        Assert.True((await session.SaveAsync()).IsSaved);
        Assert.Equal(2, store.Attempts);
    }

    [Fact]
    public async Task SuccessfulRpcWithRejectedValuesIsNotSuccess()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        daemon.Readback = _ => Document();
        Assert.Equal(SettingsApplyStatus.ApplyFailed, (await session.ApplyAsync(Document(120))).Status);
        Assert.True(session.IsPaused);
        Assert.Equal(SettingsSaveStatus.Paused, (await session.SaveAsync()).Status);
        Assert.Equal(0, store.Attempts);
    }

    [Fact]
    public async Task FailedPreflightNeverSendsOrSaves()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        daemon.GetSettingsHandler = () => Task.FromException<Settings?>(new IOException("read failed"));
        Assert.Equal(SettingsApplyStatus.CouldNotCheck, (await session.ApplyAsync(Document(120))).Status);
        Assert.Empty(daemon.Applied);
        Assert.True(session.IsPaused);
        Assert.Equal(0, store.Attempts);
    }

    [Fact]
    public async Task UncertainWriteClosesSessionSoLateCompletionCannotRaceSaveOrReload()
    {
        var (session, daemon, store) = await Open(TimeSpan.FromMilliseconds(50));
        using var lifetime = session;
        var release = new TaskCompletionSource<bool>();
        daemon.SetSettingsHandler = _ => release.Task;
        Assert.Equal(SettingsApplyStatus.ApplyFailed, (await session.ApplyAsync(Document(120))).Status);
        release.SetResult(true);
        Assert.Equal(SettingsReloadStatus.Disconnected, (await session.ReloadAsync()).Status);
        Assert.Equal(SettingsSaveStatus.Disconnected, (await session.SaveAsync()).Status);
        Assert.Equal(SettingsApplyStatus.Disconnected, (await session.ApplyAsync(Document(140))).Status);
        Assert.Equal(0, store.Attempts);
    }

    /// <summary>
    /// The driver editing its own settings pauses us the same as another application would (#919).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not hypothetical. On a device arriving, and after sleep, OTD runs <c>DetectTablets()</c> and then
    /// <c>SetSettings(Settings)</c>; reaching a profile for a tablet it has not seen generates one and
    /// adds it (<c>ProfileCollection.GetProfile</c>), and <c>MatchSpecifications</c> adjusts binding
    /// collections. The serialized settings genuinely differ afterwards, so the next observation pauses
    /// — and the artist did nothing but plug in a tablet.
    /// </para>
    /// <para>
    /// Pinned as the behaviour rather than fixed. Accepting differences seen near a detection would
    /// accept an unrelated edit that happened to arrive at the same moment, since nothing in the
    /// notification says which difference came from where. The cost is an extra Reload after attaching a
    /// new tablet; what this test guards is that the cost is deliberate and that the way out works.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ADriverThatAddsAProfileForANewTablet_PausesLikeAnyOtherOutsideChange()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;

        // What OTD does to itself when a tablet it has not seen is attached.
        var withNewTablet = Document();
        withNewTablet.Profiles.Add(new Profile { Tablet = "A tablet OTD had not seen", OutputMode = AbsoluteOutput() });
        daemon.Settings = withNewTablet;

        Assert.Equal(SettingsApplyStatus.ChangedElsewhere, (await session.ApplyAsync(Document(120))).Status);
        Assert.True(session.IsPaused);
        Assert.Empty(daemon.Applied);
        Assert.Equal(0, store.Attempts);

        // And Reload is the way out, taking the driver's new profile with it.
        Assert.Equal(SettingsReloadStatus.Adopted, (await session.ReloadAsync()).Status);
        Assert.False(session.IsPaused);
        Assert.Equal(2, session.GetCurrent()!.Settings.Profiles.Count);

        // Edited from what the reload gave us, which is what the app does — it holds one document and
        // submits the whole of it. Editing from a snapshot taken before the detection would drop the
        // driver's new profile on the next write, and asserting that here would be pinning a mistake
        // the app does not make.
        var edited = session.GetCurrent()!.Settings;
        edited.Profiles[0].AbsoluteModeSettings!.Tablet.Width = 120;

        Assert.True((await session.ApplyAsync(edited)).IsLive);
        Assert.Equal(2, session.GetCurrent()!.Settings.Profiles.Count);
    }

    /// <summary>
    /// A write that returned and a read back that failed is recoverable: Reload is a way out (#919).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both halves used to share one catch and one answer — close the session, tell the artist to restart
    /// their driver. Only one of them earns that. A write that has not returned may still be running
    /// inside the daemon, and nothing on this side can stop it: <c>SetSettings</c> takes no cancellation
    /// token and OTD's RPC host serves every connection against the same daemon object, so a fresh pipe
    /// is not a barrier. Restarting the daemon is the remedy because it is the only one that works.
    /// </para>
    /// <para>
    /// A verification read that failed is a different situation wearing the same exception. The write
    /// finished; only our knowledge of the result is missing, and another read supplies it. Closing there
    /// spent the artist's daemon restart on a question a Reload could answer.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AWriteThatLandedButCouldNotBeVerified_IsPausedRatherThanClosed()
    {
        var (session, daemon, store) = await Open(TimeSpan.FromMilliseconds(50));
        using var lifetime = session;

        // The write returns; the read back after it does not.
        var reads = 0;
        daemon.GetSettingsHandler = () => ++reads == 2
            ? new TaskCompletionSource<Settings?>().Task    // the verification read, never answered
            : Task.FromResult<Settings?>(Document());

        var applied = await session.ApplyAsync(Document(120));
        Assert.Equal(SettingsApplyStatus.CouldNotCheck, applied.Status);
        Assert.True(session.IsPaused, "an unverified apply should pause");

        // Not closed: a read that works establishes the baseline again.
        daemon.GetSettingsHandler = null;
        daemon.Settings = Document(120);
        var reloaded = await session.ReloadAsync();

        Assert.Equal(SettingsReloadStatus.Adopted, reloaded.Status);
        Assert.False(session.IsPaused, "Reload should have resolved it");
        Assert.Equal(0, store.Attempts);

        // And editing works again.
        Assert.True((await session.ApplyAsync(Document(140))).IsLive);
    }

    [Fact]
    public async Task DisconnectInvalidatesQueuedWorkAndNeverWritesToReplacement()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        var read = new TaskCompletionSource<Settings?>();
        daemon.GetSettingsHandler = () => read.Task;
        var apply = session.ApplyAsync(Document(120));
        var queued = session.SaveAsync();
        daemon.Reconnect();
        read.SetResult(Document());
        Assert.False((await apply).IsLive);
        Assert.Equal(SettingsSaveStatus.Disconnected, (await queued).Status);
        Assert.Empty(daemon.Applied);
        Assert.Equal(0, store.Attempts);
    }

    [Fact]
    public async Task ClosingCancelsWaitingReadsAndQueuedOperationsWithoutPersisting()
    {
        var (session, daemon, store) = await Open();
        var read = new TaskCompletionSource<Settings?>();
        daemon.GetSettingsHandler = () => read.Task;
        var apply = session.ApplyAsync(Document(120));
        var queued = session.SaveAsync();
        Assert.True(await session.CloseAsync(TimeSpan.FromSeconds(2)));
        Assert.False((await apply).IsLive);
        Assert.Equal(SettingsSaveStatus.Disconnected, (await queued).Status);
        Assert.Equal(0, store.Attempts);
        read.SetResult(Document());
    }

    [Fact]
    public async Task RestoreSavedAppliesWithoutWritingAndClearsDirtyState()
    {
        var (session, daemon, store) = await Open();
        using var lifetime = session;
        await session.ApplyAsync(Document(120));
        Assert.True((await session.RestoreSavedAsync()).IsRestored);
        Assert.False(session.HasUnsavedChanges);
        Assert.Equal(0, store.Attempts);
        Assert.Equal(100, daemon.Settings!.Profiles[0].AbsoluteModeSettings!.Tablet.Width);
    }

    // --- The saved file as the daemon loads it (DaemonLoadNormalizer) ---

    /// <summary>
    /// A tablet as GetTablets returns it, with the specification the daemon matches profiles to. Through
    /// text, as the wire delivers it: OTD's decimal converter leaves a raw token in an in-memory tree.
    /// </summary>
    private static JArray Detected(string name, uint penButtons = 2, uint auxButtons = 4, int wheels = 1) =>
        JArray.Parse(JsonConvert.SerializeObject(new[] { new TabletReference(new TabletConfiguration
        {
            Name = name,
            Specifications = new TabletSpecifications
            {
                Digitizer = new DigitizerSpecifications { Width = 100, Height = 50, MaxX = 1000, MaxY = 500 },
                Pen = new PenSpecifications { MaxPressure = 8191, ButtonCount = penButtons },
                AuxiliaryButtons = new ButtonSpecifications { ButtonCount = auxButtons },
                Wheels = Enumerable.Range(0, wheels)
                    .Select(_ => new WheelSpecifications { RelativeWheelSteps = 24, ButtonCount = 0 }).ToList(),
            },
            DigitizerIdentifiers = [],
        }, []) }));

    /// <summary>What the daemon holds after loading <paramref name="saved"/> with <paramref name="tablets"/> attached.</summary>
    private static Settings LoadedByTheDaemon(Settings saved, JArray tablets, string revision)
    {
        var live = SettingsCodec.Clone(saved);
        live.Revision = revision;
        foreach (var tablet in tablets)
        {
            var properties = tablet.ToObject<TabletReference>()!.Properties;
            live.Profiles.GetProfile(properties.Name)!.BindingSettings.MatchSpecifications(properties.Specifications);
        }
        return live;
    }

    private static async Task<(SettingsCoordinator Session, FakeDaemonTransport Daemon, MemorySettingsFileStore Store)>
        OpenWith(Settings saved, Settings live, JArray tablets)
    {
        var daemon = new FakeDaemonTransport { Settings = live, Tablets = tablets };
        daemon.Reconnect();
        var store = new MemorySettingsFileStore { Saved = saved };
        var session = new SettingsCoordinator(daemon, store, "settings.json");
        Assert.Equal(SettingsReloadStatus.Adopted, (await session.ReloadAsync()).Status);
        return (session, daemon, store);
    }

    /// <summary>
    /// The daemon stamps the file's revision with its own version on load and never writes it back. A
    /// file saved under the previous version is not something the artist changed.
    /// </summary>
    [Fact]
    public async Task AFileTheDaemonRestampsOnLoadIsNotUnsaved()
    {
        var saved = Document();
        saved.Revision = "0.6.6";
        var (session, _, _) = await OpenWith(saved, LoadedByTheDaemon(saved, [], "0.6.7"), []);
        using var lifetime = session;
        Assert.False(session.HasUnsavedChanges);

        // What the artist does change is still unsaved, measured against the same baseline.
        Assert.True((await session.ApplyAsync(Document(120))).IsLive);
        Assert.True(session.HasUnsavedChanges);
    }

    /// <summary>
    /// On load the daemon matches each detected tablet's profile to its specification: button slots,
    /// wheel step size, a zero wheel threshold forced to one. The file does not get those back, so
    /// compared raw it was "unsaved" from the first connect — the launch-time prompt about changes
    /// nobody made.
    /// </summary>
    [Fact]
    public async Task AProfileTheDaemonMatchesToItsTabletOnLoadIsNotUnsaved()
    {
        var tablets = Detected("T");
        var saved = Document();
        saved.Profiles[0].BindingSettings.WheelBindings.Add(new WheelBindingSettings());  // thresholds 0, no step size
        var live = LoadedByTheDaemon(saved, tablets, saved.Revision);
        Assert.False(SettingsCodec.Same(saved, live), "the fixture must differ raw for the test to mean anything");

        var (session, _, _) = await OpenWith(saved, live, tablets);
        using var lifetime = session;
        Assert.False(session.HasUnsavedChanges);
    }

    /// <summary>Only a detected tablet's profile is matched, because that is all the daemon matches.</summary>
    [Fact]
    public async Task AProfileForATabletThatIsNotDetectedIsComparedAsWritten()
    {
        var saved = Document();
        saved.Profiles[0].BindingSettings.WheelBindings.Add(new WheelBindingSettings());
        var live = LoadedByTheDaemon(saved, Detected("T"), saved.Revision);

        var (session, _, _) = await OpenWith(saved, live, []);
        using var lifetime = session;
        Assert.True(session.HasUnsavedChanges);
    }

    /// <summary>
    /// Revert applies the file as the daemon would load it. The daemon matches profiles on SetSettings
    /// too, so a raw file read back different from the request and the apply reported a rejection.
    /// </summary>
    [Fact]
    public async Task RestoreAppliesTheFileAsTheDaemonLoadsItAndIsThenSaved()
    {
        var tablets = Detected("T");
        var saved = Document();
        saved.Profiles[0].BindingSettings.WheelBindings.Add(new WheelBindingSettings());
        var live = LoadedByTheDaemon(saved, tablets, saved.Revision);
        var (session, daemon, _) = await OpenWith(saved, live, tablets);
        using var lifetime = session;
        Assert.True((await session.ApplyAsync(LoadedByTheDaemon(Document(120), tablets, saved.Revision))).IsLive);
        Assert.True(session.HasUnsavedChanges);

        Assert.True((await session.RestoreSavedAsync()).IsRestored);
        var wheel = daemon.Applied[^1].Profiles[0].BindingSettings.WheelBindings[0];
        Assert.Equal(1, wheel.ClockwiseActivationThreshold);
        Assert.Equal(15, wheel.StepSize);
        Assert.Equal(4, daemon.Applied[^1].Profiles[0].BindingSettings.AuxButtons.Count);
        Assert.False(session.HasUnsavedChanges);
    }

    /// <summary>
    /// A preset is applied as the daemon would load it, so the daemon's own matching of a profile to its
    /// tablet is not read back as a rejection. The raw document, applied the ordinary way, is the control: it
    /// is rejected, which is what paused editing for a preset saved before a tablet's specification changed
    /// (#1060).
    /// </summary>
    [Fact]
    public async Task AFileIsAppliedAsTheDaemonLoadsIt_SoItsMatchingIsNotARejection()
    {
        var tablets = Detected("T");
        var live = LoadedByTheDaemon(Document(), tablets, Document().Revision);
        var preset = Document(120);
        preset.Profiles[0].BindingSettings.WheelBindings.Add(new WheelBindingSettings());   // thresholds 0, no step size

        var (loadedSession, loadedDaemon, _) = await OpenWith(Document(), live, tablets);
        using var loadedLifetime = loadedSession;
        loadedDaemon.Readback = sent => LoadedByTheDaemon(sent, tablets, sent.Revision);
        var loaded = await loadedSession.ApplyLoadedAsync(preset);

        Assert.True(loaded.IsLive, "the daemon's matching is not a rejection");
        Assert.False(loadedSession.IsPaused);
        Assert.Equal(15, loadedDaemon.Applied[^1].Profiles[0].BindingSettings.WheelBindings[0].StepSize);
        Assert.Equal(120, loadedDaemon.Settings!.Profiles[0].AbsoluteModeSettings!.Tablet.Width);

        var (rawSession, rawDaemon, _) = await OpenWith(Document(), live, tablets);
        using var rawLifetime = rawSession;
        rawDaemon.Readback = sent => LoadedByTheDaemon(sent, tablets, sent.Revision);
        var raw = await rawSession.ApplyAsync(preset);

        Assert.False(raw.IsLive);
        Assert.True(rawSession.IsPaused);
    }

    /// <summary>It is still an apply: a paused session refuses it, and a change made outside is noticed.</summary>
    [Fact]
    public async Task AFileIsRefused_WhenTheDaemonChangedUnderneath()
    {
        var tablets = Detected("T");
        var (session, daemon, _) = await OpenWith(Document(), LoadedByTheDaemon(Document(), tablets, Document().Revision), tablets);
        using var lifetime = session;
        daemon.Settings = LoadedByTheDaemon(Document(150), tablets, Document().Revision);   // an outside edit

        var applied = await session.ApplyLoadedAsync(Document(120));

        Assert.Equal(SettingsApplyStatus.ChangedElsewhere, applied.Status);
        Assert.Empty(daemon.Applied);
    }
}
