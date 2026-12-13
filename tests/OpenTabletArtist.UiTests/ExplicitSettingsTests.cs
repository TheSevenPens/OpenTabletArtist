using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

public class ExplicitSettingsTests
{
    private static Settings Document(bool pressureDisabled = false) => new()
    {
        Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = "T",
            BindingSettings = new BindingSettings { DisablePressure = pressureDisabled } } }
    };

    private static async Task PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "UI did not settle.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<(AppSession App, FakeDaemonTransport Daemon, MemorySettingsFileStore Store)>
        Open()
    {
        var daemon = new FakeDaemonTransport { Settings = Document() };
        daemon.GetSettingsHandler = async () => { await Task.Yield(); return daemon.Settings; };
        var store = new MemorySettingsFileStore { Saved = Document() };
        var app = new AppSession(FakeSession.Over(daemon, store), new FakeLifecycle());
        daemon.Reconnect();
        await PumpUntil(() => app.CurrentSettings is not null);
        return (app, daemon, store);
    }

    [AvaloniaFact]
    public async Task BackgroundRefreshDoesNotHideAFailedSaveOrRetryIt()
    {
        var (app, _, store) = await Open();
        using var lifetime = app;
        await app.ApplySettingsAsync(Document(true));
        store.SaveSucceeds = false;
        Assert.False(await app.SaveSettingsAsync());
        await app.ReloadAsync();
        Assert.Equal(SettingsSaveState.Failed, app.SaveState);
        Assert.Equal(1, store.Attempts);
        store.SaveSucceeds = true;
        Assert.True(await app.SaveSettingsAsync());
        Assert.Equal(SettingsSaveState.Saved, app.SaveState);
    }

    [AvaloniaFact]
    public async Task AppliedUnsavedThenExplicitSavedStateIsReportedOnUiThread()
    {
        var (app, _, store) = await Open();
        using var lifetime = app;
        var offThread = new List<string>();
        app.PropertyChanged += (_, e) =>
        {
            if (!Dispatcher.UIThread.CheckAccess()) offThread.Add(e.PropertyName ?? "");
        };
        Assert.True((await app.ApplySettingsAsync(Document(true))).IsLive);
        Assert.Equal(SettingsSaveState.Unsaved, app.SaveState);
        Assert.Equal(0, store.Attempts);
        Assert.True(await app.SaveSettingsAsync());
        Assert.Equal(SettingsSaveState.Saved, app.SaveState);
        Assert.False(app.HasUnsavedChanges);
        Assert.Empty(offThread);
    }

    [AvaloniaFact]
    public async Task ExternalEditPausesAllSettingsUntilReloadWithoutOverwritingIt()
    {
        var (app, daemon, store) = await Open();
        using var lifetime = app;
        daemon.Settings = Document(true);
        await app.ReloadAsync();
        Assert.True(app.SettingsPaused);
        Assert.False(app.CanEditSettings);
        Assert.False(app.CurrentSettings!.Profiles[0].BindingSettings.DisablePressure);
        Assert.False((await app.ApplySettingsAsync(Document())).IsLive);
        await app.ReloadSettingsAsync();
        Assert.True(app.CanEditSettings);
        Assert.True(app.CurrentSettings!.Profiles[0].BindingSettings.DisablePressure);
        Assert.Empty(daemon.Applied);
        Assert.Equal(0, store.Attempts);
    }

    [AvaloniaFact]
    public async Task ReconnectReplacesWorkspaceAndNotifiesAboutLostUnsavedState()
    {
        var (app, daemon, store) = await Open();
        using var lifetime = app;
        await app.ApplySettingsAsync(Document(true));
        daemon.RaiseDisconnected();
        await PumpUntil(() => !app.IsConnected);
        Assert.Equal(AppSession.DisconnectedWithUnsavedChangesMessage, app.DiscardedChangeNotice);
        daemon.Settings = Document();
        daemon.Reconnect();
        await PumpUntil(() => app.CurrentSettings?.Profiles[0].BindingSettings.DisablePressure == false);
        Assert.True(app.IsConnected);
        Assert.True(app.CanEditSettings);
        // The "reconnecting" warning must not outlive the reconnect it was warning about.
        Assert.Equal(AppSession.ReconnectedReplacedUnsavedChangesMessage, app.DiscardedChangeNotice);
        Assert.Single(daemon.Applied);
        Assert.Equal(0, store.Attempts);
    }

    /// <summary>Reconnect with unsaved changes open, so the reconnect notice is up.</summary>
    private static async Task<(AppSession App, FakeDaemonTransport Daemon, MemorySettingsFileStore Store)>
        OpenReconnected()
    {
        var (app, daemon, store) = await Open();
        await app.ApplySettingsAsync(Document(true));
        daemon.RaiseDisconnected();
        await PumpUntil(() => !app.IsConnected);
        daemon.Settings = Document();
        daemon.Reconnect();
        await PumpUntil(() => app.IsConnected && app.CanEditSettings);
        Assert.Equal(AppSession.ReconnectedReplacedUnsavedChangesMessage, app.DiscardedChangeNotice);
        Assert.True(app.HasSettingsNotice);
        return (app, daemon, store);
    }

    /// <summary>
    /// The reconnect notice describes something over and asks for nothing, so the artist can put it
    /// away — it used to stay for the session, since its only clear was a Reload offered only while paused.
    /// </summary>
    [AvaloniaFact]
    public async Task TheReconnectNoticeCanBeDismissed()
    {
        var (app, _, _) = await OpenReconnected();
        using var lifetime = app;
        app.DismissSettingsNoticesCommand.Execute(null);
        Assert.False(app.HasSettingsNotice);
        Assert.Equal("", app.DiscardedChangeNotice);
    }

    /// <summary>An edit of the artist's landing makes the notice history; so does a save.</summary>
    [AvaloniaFact]
    public async Task TheReconnectNoticeGoesWhenTheArtistMovesOn()
    {
        var (app, _, _) = await OpenReconnected();
        using var lifetime = app;
        Assert.True((await app.ApplySettingsAsync(Document(true))).IsLive);
        Assert.False(app.HasSettingsNotice);

        var (saved, _, _) = await OpenReconnected();
        using var lifetime2 = saved;
        Assert.True(await saved.SaveSettingsAsync());
        Assert.False(saved.HasSettingsNotice);
    }

    /// <summary>
    /// A restarted daemon finishes detecting its tablets after OTA has reconnected, and the adoption
    /// that follows said "settings refreshed" right under "reconnected" — two sentences about one event.
    /// The reconnect line already says the daemon's current settings are showing, so it stands alone.
    /// </summary>
    [AvaloniaFact]
    public async Task ARefreshUnderTheReconnectNoticeDoesNotAddASecondLine()
    {
        var (app, daemon, _) = await OpenReconnected();
        using var lifetime = app;
        app.HasPendingEditorInput = () => false;    // idle, so the driver's change is adopted, not paused
        daemon.Settings = Document(true);
        await app.ReloadAsync();
        Assert.True(app.CurrentSettings!.Profiles[0].BindingSettings.DisablePressure);   // adopted
        Assert.Equal("", app.SettingsRefreshedNotice);
        Assert.Equal(AppSession.ReconnectedReplacedUnsavedChangesMessage, app.DiscardedChangeNotice);
    }

    /// <summary>On its own, the refresh notice still appears — and leaves when the artist edits.</summary>
    [AvaloniaFact]
    public async Task TheRefreshNoticeAppearsOnItsOwnAndGoesWhenTheArtistEdits()
    {
        var (app, daemon, _) = await Open();
        using var lifetime = app;
        app.HasPendingEditorInput = () => false;
        daemon.Settings = Document(true);
        await app.ReloadAsync();
        Assert.True(app.HasSettingsRefreshedNotice);
        Assert.True(app.HasSettingsNotice);

        Assert.True((await app.ApplySettingsAsync(Document())).IsLive);
        Assert.False(app.HasSettingsNotice);
    }

    [AvaloniaFact]
    public async Task StopCanBeCancelledByUnsavedChangesPrompt()
    {
        var (app, _, _) = await Open();
        using var lifetime = app;
        await app.ApplySettingsAsync(Document(true));
        var asked = false;
        app.ResolveUnsavedChanges = () => { asked = true; return Task.FromResult(false); };
        await app.StopDaemonCommand.ExecuteAsync(null);
        Assert.True(asked);
        Assert.True(app.IsConnected);
    }

    [AvaloniaFact]
    public async Task SaveFlushesSliderInputAndReloadDropsItWithoutAWrite()
    {
        var (app, daemon, store) = await Open();
        using var lifetime = app;
        var settings = app.CurrentSettings!;
        using var editor = new TabletDetailViewModel(settings.Profiles[0], settings,
            applyAction: s => app.ApplyProfileAsync(s.Profiles[0]));
        editor.Dynamics.PressureSmoothing = 0.25;
        Assert.True(editor.HasPendingEdits);
        Assert.Empty(daemon.Applied);
        await editor.FlushPendingEditsAsync();
        Assert.True(await app.SaveSettingsAsync());
        Assert.Equal(0.25, PressureCurveProfile.Read(store.Saved, "T")!.Value.Dynamics.PressureSmoothing);
        var writes = daemon.Applied.Count;
        editor.Dynamics.PressureSmoothing = 0.5;
        editor.ResetPendingEdits();
        await app.ReloadSettingsAsync();
        editor.ReconcileExternalChange(app.CurrentSettings, app.CurrentSettings!.Profiles[0]);
        await editor.FlushPendingEditsAsync();
        Assert.Equal(0.25, editor.Dynamics.PressureSmoothing);
        Assert.Equal(writes, daemon.Applied.Count);
        Assert.False(editor.HasPendingEdits);
    }

    [AvaloniaFact]
    public async Task RestartRelaunchesTheConnectedExecutableInsteadOfANewSelection()
    {
        var daemon = new FakeDaemonTransport { Settings = Document() };
        var lifecycle = new FakeLifecycle
        {
            StopAction = () => daemon.RaiseDisconnected(),
            LaunchAction = () => daemon.Reconnect(),
        };
        using var app = new AppSession(FakeSession.Over(daemon), lifecycle);
        daemon.Reconnect();
        await PumpUntil(() => app.CurrentSettings is not null);
        lifecycle.Expected = "selected-for-next-start.exe";
        await app.RestartDaemonCommand.ExecuteAsync(null);
        Assert.Equal("daemon.exe", lifecycle.Launched);
        Assert.True(app.IsConnected);
    }

    /// <summary>
    /// A dialog holding the settings open stops a background refresh adopting under it (#922).
    /// </summary>
    /// <remarks>
    /// Calibration captures the whole document when it opens and submits a profile from it when the
    /// artist finishes. It contributes nothing to the editor-input predicate, because it is not an
    /// editor — so an outside change arriving while it was open was adopted, and its eventual submit
    /// put the captured values back over the top, reverting settings nobody had touched in calibration.
    /// </remarks>
    [AvaloniaFact]
    public async Task WhileADialogHoldsTheSettings_ABackgroundRefreshDoesNotAdopt()
    {
        var (app, daemon, _) = await Open();
        using var lifetime = app;
        app.HasPendingEditorInput = () => false;   // no half-moved slider anywhere

        using var editing = app.ReserveEditing();
        Assert.True(editing.StillCurrent);

        daemon.Settings = Document(true);
        await app.ReloadAsync();

        Assert.True(app.SettingsPaused,
            "a refresh adopted while a dialog was holding the settings open");
        Assert.False(app.CurrentSettings!.Profiles[0].BindingSettings.DisablePressure);
    }

    /// <summary>
    /// And a dialog whose document was replaced anyway cannot submit what it captured (#922).
    /// </summary>
    /// <remarks>
    /// The hold stops automatic adoption, not an explicit Reload or a reconnect. Refusing loses that
    /// dialog's work, which is the lesser harm: it is one dialog's worth and the artist is present to
    /// repeat it. Applying it silently reverts whatever they changed in between, with nothing to say it
    /// happened.
    /// </remarks>
    [AvaloniaFact]
    public async Task ADialogWhoseDocumentWasReplaced_CannotSubmitWhatItCaptured()
    {
        var (app, daemon, store) = await Open();
        using var lifetime = app;

        using var editing = app.ReserveEditing();
        var captured = app.CurrentSettings!;

        // The artist reloads explicitly while the dialog is still open.
        daemon.Settings = Document(true);
        await app.ReloadSettingsAsync();
        Assert.False(editing.StillCurrent, "the document was replaced under this scope");

        var outcome = await editing.ApplyProfileAsync(captured.Profiles[0]);

        Assert.Equal(SettingsApplyStatus.ChangedElsewhere, outcome.Status);
        Assert.Empty(daemon.Applied);
        Assert.Equal(0, store.Attempts);
        Assert.True(app.CurrentSettings!.Profiles[0].BindingSettings.DisablePressure,
            "the dialog's captured values were written back over the reloaded document");
    }

    /// <summary>
    /// A whole-document write by anyone else also ends the dialog's claim on it (#923).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reload and reconnect are not the only ways the ground moves. A preset hotkey reaches
    /// <c>ProfileSwitchService</c> while the overlay is up, the tray swaps the mapped display, the
    /// monitor cycle fires — each replaces the whole document through the ordinary apply, which does not
    /// look like a replacement from the outside. Codex reproduced the consequence with the real preset
    /// service: calibration's Cancel put back a tilt setting the preset had just changed.
    /// </para>
    /// <para>
    /// So the count moves on every wholesale write, and a scope keeps up only with the one write it made
    /// itself. Two writes between its submissions, or one it did not make, leave it behind.
    /// </para>
    /// </remarks>
    [AvaloniaFact]
    public async Task AWholeDocumentWriteByAnotherHand_EndsTheDialogsClaim()
    {
        var (app, daemon, store) = await Open();
        using var lifetime = app;

        using var editing = app.ReserveEditing();
        var captured = app.CurrentSettings!;

        // What a preset hotkey, a tray remap or the monitor cycle all do: replace the whole document.
        Assert.True((await app.ApplySettingsAsync(Document(true))).IsLive);
        Assert.False(editing.StillCurrent, "the document this scope opened over has been replaced");

        var outcome = await editing.ApplyProfileAsync(captured.Profiles[0]);

        Assert.Equal(SettingsApplyStatus.ChangedElsewhere, outcome.Status);
        Assert.Single(daemon.Applied);
        Assert.Equal(0, store.Attempts);
        Assert.True(app.CurrentSettings!.Profiles[0].BindingSettings.DisablePressure,
            "the dialog's captured values were written back over the other hand's");
    }

    /// <summary>
    /// The dialog's own writes do not invalidate it (#923).
    /// </summary>
    /// <remarks>
    /// Calibration applies as it goes: each preview is a write. A rule that treated every wholesale write
    /// as somebody else's would make the second preview impossible, which is not a safe default but a
    /// broken dialog.
    /// </remarks>
    [AvaloniaFact]
    public async Task ADialogsOwnWritesLeaveItStillCurrent()
    {
        var (app, _, _) = await Open();
        using var lifetime = app;

        using var editing = app.ReserveEditing();
        var settings = app.CurrentSettings!;
        settings.Profiles[0].BindingSettings.DisablePressure = true;

        Assert.True((await editing.ApplyProfileAsync(settings.Profiles[0])).IsLive);
        Assert.True(editing.StillCurrent, "a scope invalidated by its own write");

        settings.Profiles[0].BindingSettings.DisableTilt = true;
        Assert.True((await editing.ApplyProfileAsync(settings.Profiles[0])).IsLive);
        Assert.True(editing.StillCurrent);
    }

    /// <summary>
    /// A competing write during the dialog's own apply leaves the dialog behind (#923).
    /// </summary>
    /// <remarks>
    /// The interval that makes "keep up with my own write" harder than it sounds. A preset hotkey landing
    /// while calibration's preview is in flight moves the count twice, and a scope that simply adopted
    /// whatever it found afterwards would take the preset's document as its own and carry on writing over
    /// it. Advancing by exactly one step, and only the step this call caused, is what distinguishes them.
    /// </remarks>
    [AvaloniaFact]
    public async Task AWriteThatLandsDuringTheDialogsOwnApply_StillLeavesItBehind()
    {
        var (app, daemon, _) = await Open();
        using var lifetime = app;

        using var editing = app.ReserveEditing();
        var mine = app.CurrentSettings!;
        mine.Profiles[0].BindingSettings.DisableTilt = true;

        var held = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        daemon.SetSettingsHandler = _ =>
        {
            daemon.SetSettingsHandler = null;   // only the dialog's own write waits
            reached.TrySetResult();
            return held.Task;
        };

        var previewing = editing.ApplyProfileAsync(mine.Profiles[0]);
        await PumpUntil(() => reached.Task.IsCompleted);

        // The preset hotkey fires while that preview is still out.
        var theirs = app.ApplySettingsAsync(Document(true));

        held.SetResult(true);
        await previewing;
        await theirs;

        Assert.False(editing.StillCurrent, "the scope adopted a document another hand had written");
        Assert.Equal(SettingsApplyStatus.ChangedElsewhere,
            (await editing.ApplyProfileAsync(mine.Profiles[0])).Status);
    }

    /// <summary>
    /// A scope is not stale to itself while its own write is in flight (#924).
    /// </summary>
    /// <remarks>
    /// The count moves when a write is submitted, and the scope used to catch up only once the driver
    /// answered — so between those two moments it reported that somebody else owned the document, and
    /// the somebody else was itself. Calibration met this as a Cancel that would not undo the preview it
    /// was cancelling; sequencing its commands keeps it out of the interval, and claiming the step where
    /// it actually happens removes the interval.
    /// </remarks>
    [AvaloniaFact]
    public async Task AScopeIsNotStaleToItselfWhileItsOwnWriteIsOut()
    {
        var (app, daemon, _) = await Open();
        using var lifetime = app;

        using var editing = app.ReserveEditing();
        var mine = app.CurrentSettings!;
        mine.Profiles[0].BindingSettings.DisableTilt = true;

        var held = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        daemon.SetSettingsHandler = _ =>
        {
            daemon.SetSettingsHandler = null;
            reached.TrySetResult();
            return held.Task;
        };

        var applying = editing.ApplyProfileAsync(mine.Profiles[0]);
        await PumpUntil(() => reached.Task.IsCompleted);

        Assert.True(editing.StillCurrent, "a scope called itself stale over its own unfinished write");

        held.SetResult(true);
        Assert.True((await applying).IsLive);
        Assert.True(editing.StillCurrent);
    }

    /// <summary>
    /// A released hold cannot still write (#925).
    /// </summary>
    /// <remarks>
    /// Disposal gave back the reservation and left everything else about the scope working, so a dialog
    /// that had been closed and released could still reach the settings through the object it had been
    /// handed. Giving up the hold and losing the ability to use it are the same event.
    /// </remarks>
    [AvaloniaFact]
    public async Task AReleasedScopeCannotStillWrite()
    {
        var (app, daemon, store) = await Open();
        using var lifetime = app;

        var editing = app.ReserveEditing();
        var captured = app.CurrentSettings!;
        captured.Profiles[0].BindingSettings.DisablePressure = true;

        editing.Dispose();

        Assert.False(editing.StillCurrent, "a released scope still claimed the document");
        Assert.Equal(SettingsApplyStatus.ChangedElsewhere,
            (await editing.ApplyProfileAsync(captured.Profiles[0])).Status);
        Assert.Empty(daemon.Applied);
        Assert.Equal(0, store.Attempts);
    }

    /// <summary>
    /// What the footer says as an edit is made and saved.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The line has one job: say whether anything would be lost if the driver restarted. "Unsaved
    /// changes" names that. Its predecessor, "Applied — not saved", tried to explain the whole model in
    /// four words and mostly raised the question of what "applied" meant.
    /// </para>
    /// <para>
    /// And a saved session says nothing at all. A standing "Saved" is a label for the ordinary state of
    /// the app, which is the state that needs no label; silence after "Saving…" is the confirmation.
    /// </para>
    /// </remarks>
    [AvaloniaFact]
    public async Task TheFooterNamesUnsavedChangesAndIsSilentOnceSaved()
    {
        var (app, _, _) = await Open();
        using var lifetime = app;

        Assert.True((await app.ApplySettingsAsync(Document(true))).IsLive);
        Assert.Equal("Unsaved changes", app.SaveStatusText);

        Assert.True(await app.SaveSettingsAsync());
        Assert.Equal("", app.SaveStatusText);
    }

    /// <summary>
    /// What the footer says in each settings state, at a glance.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This line shares one row with the buttons and is read in passing, so each state gets about as
    /// many words as a glance carries. They were sentences: "Couldn't save — changes may be lost when
    /// the driver restarts", "Driver settings changed. Reload to continue. Attaching a new tablet can
    /// cause this, as can another settings app."
    /// </para>
    /// <para>
    /// The two that ask for a reload name the button that does it, in the words on the button. They used
    /// to say "Reload" while the control said "Reload driver settings" — one action under two names,
    /// with the control not even in the same part of the window.
    /// </para>
    /// <para>
    /// What was cut is not gone: <c>SettingsPausedView</c> is on screen for both paused states and says
    /// what caused the pause and what leaving it costs, with room to do it. While it is, this line says
    /// nothing at all (<see cref="WhilePaused_TheFooterLineIsSilent"/>); the reload wording here is for a
    /// state that outlives its pause.
    /// </para>
    /// </remarks>
    [AvaloniaTheory]
    [InlineData(SettingsSaveState.None, "")]
    [InlineData(SettingsSaveState.Saved, "")]
    [InlineData(SettingsSaveState.Unsaved, "Unsaved changes")]
    [InlineData(SettingsSaveState.Applying, "Applying…")]
    [InlineData(SettingsSaveState.Saving, "Saving…")]
    [InlineData(SettingsSaveState.Failed, "Save failed")]
    [InlineData(SettingsSaveState.ApplyFailed, "Change not applied")]
    [InlineData(SettingsSaveState.Disconnected, "")]   // the daemon's own place in the status bar says it
    [InlineData(SettingsSaveState.ChangedElsewhere, "Reload settings to continue")]
    [InlineData(SettingsSaveState.CouldNotCheck, "Reload settings")]
    public async Task TheFooterSaysEachStateInAGlance(SettingsSaveState state, string expected)
    {
        var (app, _, _) = await Open();
        using var lifetime = app;

        app.SaveState = state;

        Assert.Equal(expected, app.SaveStatusText);
    }

    /// <summary>
    /// What the pause panel gives as the cause. A change the artist made that the daemon did not keep is
    /// theirs and is said to be: "something changed the settings while you were working" was the line a
    /// preset load showed, with nothing else in motion.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(SettingsSaveState.ApplyFailed, "The change you just made did not take.")]
    [InlineData(SettingsSaveState.ChangedElsewhere, "Something changed the OTD daemon's settings while you were working.")]
    [InlineData(SettingsSaveState.CouldNotCheck, "Something changed the OTD daemon's settings while you were working.")]
    public async Task ThePausePanelNamesTheCause(SettingsSaveState state, string expectedStart)
    {
        var (app, _, _) = await Open();
        using var lifetime = app;

        app.SaveState = state;

        Assert.StartsWith(expectedStart, app.SettingsPauseCauseText);
    }

    /// <summary>
    /// While paused, the footer line says nothing: the pause panel already fills the page with what happened
    /// and the button to press, and "Reload settings to continue" under it was the same thing again.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(SettingsSaveState.ChangedElsewhere)]
    [InlineData(SettingsSaveState.CouldNotCheck)]
    [InlineData(SettingsSaveState.ApplyFailed)]
    public async Task WhilePaused_TheFooterLineIsSilent(SettingsSaveState state)
    {
        var (app, _, _) = await Open();
        using var lifetime = app;
        DeveloperSettings.Instance.ForcePaused = true;
        try
        {
            app.SaveState = state;

            Assert.True(app.SettingsPaused);
            Assert.Equal("", app.SaveStatusText);
        }
        finally
        {
            DeveloperSettings.Instance.ForcePaused = false;
        }
    }

    /// <summary>
    /// The panel's title says what happened in the daemon. "Editing paused" named the app's reaction and left
    /// the cause to the paragraph under it.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(SettingsSaveState.ApplyFailed, "The OTD daemon did not take your change")]
    [InlineData(SettingsSaveState.ChangedElsewhere, "The OTD daemon has new settings")]
    [InlineData(SettingsSaveState.CouldNotCheck, "The OTD daemon has new settings")]
    public async Task ThePausePanelsTitleSaysWhatHappened(SettingsSaveState state, string expected)
    {
        var (app, _, _) = await Open();
        using var lifetime = app;

        app.SaveState = state;

        Assert.Equal(expected, app.SettingsPauseTitle);
    }

    [AvaloniaFact]
    public async Task TheCauseTextFollowsTheState()
    {
        var (app, _, _) = await Open();
        using var lifetime = app;
        var changed = new System.Collections.Generic.List<string?>();
        app.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        app.SaveState = SettingsSaveState.ApplyFailed;

        Assert.Contains(nameof(app.SettingsPauseCauseText), changed);
        Assert.Contains(nameof(app.SettingsPauseTitle), changed);
    }
}
