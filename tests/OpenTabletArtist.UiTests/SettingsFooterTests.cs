using System;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The settings footer: three ranked actions, and which of them a paused session still offers.
/// </summary>
///
/// <remarks>
/// <para>
/// Save, Reload driver settings and Revert to saved were three buttons of equal weight, with the rarest
/// reading first. They are still three buttons — ranking and weight were the whole complaint, and
/// ranking them is all it needed.
/// </para>
/// <para>
/// <b>A SplitButton was tried and withdrawn, which is why these tests exist.</b> Save and Revert need
/// an editable session; Reload does not, and a paused session is exactly when it is needed, because it
/// is the way out. Binding a SplitButton's <c>IsEnabled</c> takes the chevron with it, and so does
/// letting its command report that it cannot execute. Disabling only the primary template part looked
/// like the answer and was not: Codex found that the keyboard and automation paths still reach the
/// primary action, and a probe here confirmed it — Space and Enter each fired Save while the primary
/// half was visibly disabled. Independent buttons cannot have that problem, and these check it through
/// the real control rather than through the markup.
/// </para>
/// </remarks>
public class SettingsFooterTests
{
    private sealed class Recording : ICommand
    {
        public int Ran;
#pragma warning disable CS0067   // required by ICommand; these fakes never change availability
        public event EventHandler? CanExecuteChanged;
#pragma warning restore CS0067
        public bool CanExecute(object? p) => true;
        public void Execute(object? p) => Ran++;
    }

    /// <summary>What the footer binds, and nothing else. Inert: no session, no daemon, no timers.</summary>
    private sealed class FooterState
    {
        public SessionState SettingsSession { get; init; } = new();
        public ConnectionState Connection { get; init; } = new();
        public DaemonStatusViewModel DaemonStatus { get; init; } = null!;
        public int DaemonPageOpened;
        public Recording Save { get; } = new();
        public Recording Reload { get; } = new();
        public Recording Revert { get; } = new();
        public ICommand SaveSettingsCommand => Save;
        public ICommand ReloadSettingsCommand => Reload;
        public ICommand RevertSettingsCommand => Revert;
        public DaemonPage Daemon { get; } = new();
        public FooterActions Footer { get; init; } = FooterActions.For(true, false, false, false);
    }

    private sealed class DaemonPage
    {
        public Recording OpenOtd { get; } = new();
        public ICommand OpenOtdUxCommand => OpenOtd;
    }

    private sealed class SessionState : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public bool CanEditSettings { get; init; }
        public bool SettingsBusy { get; init; }
        public bool SettingsPaused { get; init; }
        public string SaveStatusText { get; init; } = "";

        // Observable, unlike the rest: the footer must follow this live, and a test says so by flipping it.
        private bool _hasUnsavedChanges;
        public bool HasUnsavedChanges
        {
            get => _hasUnsavedChanges;
            set
            {
                _hasUnsavedChanges = value;
                PropertyChanged?.Invoke(this, new(nameof(HasUnsavedChanges)));
            }
        }
    }

    private sealed class ConnectionState
    {
        public string DiscardedChangeNotice { get; init; } = "";
        public bool HasDiscardedChangeNotice => DiscardedChangeNotice.Length > 0;
        public string SettingsRefreshedNotice { get; init; } = "";
        public bool HasSettingsRefreshedNotice => SettingsRefreshedNotice.Length > 0;
        public bool HasSettingsNotice => HasDiscardedChangeNotice || HasSettingsRefreshedNotice;
        public Recording Dismiss { get; } = new();
        public ICommand DismissSettingsNoticesCommand => Dismiss;
    }

    private static (Window Window, FooterState State, Button[] Buttons) Footer(
        bool canEdit, bool busy = false, bool paused = false, string status = "", double width = 1100,
        bool unsaved = false, string notice = "", string refreshed = "", FakeConnectionState? daemon = null,
        bool holdsSettings = true)
    {
        FooterState? opened = null;
        var state = new FooterState
        {
            DaemonStatus = new DaemonStatusViewModel(daemon ?? new FakeConnectionState { IsConnected = true },
                () => opened!.DaemonPageOpened++),
            Footer = FooterActions.For(holdsSettings, unsaved, paused, onlyUnsaved: status == "Unsaved changes"),
            SettingsSession = new SessionState
            {
                CanEditSettings = canEdit,
                SettingsBusy = busy,
                SettingsPaused = paused,
                SaveStatusText = status,
                HasUnsavedChanges = unsaved,
            },
            Connection = new ConnectionState { DiscardedChangeNotice = notice, SettingsRefreshedNotice = refreshed },
        };
        opened = state;
        var footer = new SettingsFooterView();
        var window = new Window { Content = footer, DataContext = state, Width = width };
        window.Show();
        window.Measure(new Size(width, 600));
        window.Arrange(new Rect(0, 0, width, 600));
        Dispatcher.UIThread.RunJobs();

        // The two actions. The notices' Dismiss link, the daemon's state and OTD are Buttons too, and have their
        // own tests below.
        var buttons = footer.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Name is not ("DismissNotices" or "DaemonStatus" or "OtdButton")).ToArray();
        return (window, state, buttons);
    }

    private static Button DismissOf(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DismissNotices");

    /// <summary>What a footer button is called: its accessible name, without the ", unsaved changes" Save adds.
    /// The buttons are icons, so the name is the only label they carry.</summary>
    private static string Label(Button b) =>
        (Avalonia.Automation.AutomationProperties.GetName(b) ?? "").Split(',')[0];

    private static Button Named(Button[] buttons, string label) => buttons.Single(b => Label(b) == label);

    // ── OpenTabletDriver's own window ────────────────────────────────────────────────────────────

    /// <summary>On every page and whatever the settings are doing: opening OTD's window doesn't touch them.</summary>
    [AvaloniaTheory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]    // disconnected
    [InlineData(false, true, false)]     // busy
    [InlineData(false, false, true)]     // paused, when Save and Revert are gone
    public void TheOtdButton_IsAlwaysThere_AndOpensOpenTabletDriver(bool canEdit, bool busy, bool paused)
    {
        var (window, state, buttons) = Footer(canEdit, busy, paused);
        var otd = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OtdButton");

        Assert.Equal("OTD", otd.Content);
        // The box with an arrow leaving it, after the word, in the word's color: another window opens.
        var icon = otd.GetVisualDescendants().OfType<PathIcon>().Single();
        Assert.True(icon.IsEffectivelyVisible);
        Assert.Same(Resource("IconOpenInNew"), icon.Data);
        Assert.Equal(BrushColor(otd.Foreground), BrushColor(icon.Foreground));
        Assert.True(otd.IsEffectivelyVisible);
        Assert.True(otd.IsEffectivelyEnabled);
        Assert.Equal(ResourceColor(otd, "AccentBrush"), BrushColor(otd.Foreground));
        Assert.Equal(ResourceColor(otd, "AccentMutedBrush"), BrushColor(otd.Background));
        otd.Command!.Execute(null);
        Assert.Equal(1, state.Daemon.OpenOtd.Ran);
        if (!paused)
            Assert.All(buttons, b => Assert.True(
                b.TranslatePoint(default, window)!.Value.X < otd.TranslatePoint(default, window)!.Value.X));
        window.Close();
    }

    // ── icons, and the unsaved-changes signal on Save ────────────────────────────────────────────

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private static object? Resource(string key) => Application.Current!.FindResource(key);

    private static Color BrushColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static Color ResourceColor(Control c, string key)
    {
        Assert.True(c.TryFindResource(key, c.ActualThemeVariant, out var found));
        return Assert.IsAssignableFrom<ISolidColorBrush>(found).Color;
    }

    /// <summary>
    /// The two are icons, not words: a floppy disk and the undo arrow. Each still says what it does in
    /// its tooltip and accessible name.
    /// </summary>
    [AvaloniaFact]
    public void TheActionsAreIcons_EachNamedInItsTooltipAndAccessibleName()
    {
        var (window, _, buttons) = Footer(canEdit: true);

        Assert.All(buttons, b => Assert.IsType<OpenTabletArtist.Controls.IconButton>(b));
        Assert.All(buttons, b => Assert.Empty(b.GetVisualDescendants().OfType<TextBlock>()));
        Assert.Equal(new[] { "IconContentSave", "IconUndo" }.Select(Resource),
            buttons.Select(b => (object?)((OpenTabletArtist.Controls.IconButton)b).Icon));
        Assert.All(buttons, b => Assert.False(string.IsNullOrEmpty(ToolTip.GetTip(b) as string)));
        Assert.Contains("Revert to saved", (string)ToolTip.GetTip(Named(buttons, "Revert to saved"))!);
        window.Close();
    }

    /// <summary>
    /// The tooltips say which way each one moves settings. Every edit reaches the daemon as it is made,
    /// so Save writes what is in use to the settings file, and Revert puts the daemon back to that file.
    /// Said as "replace live settings" and "read the live settings again", Revert and a third button,
    /// Reload, read as the same thing; Reload left the footer for that reason.
    /// </summary>
    [AvaloniaFact]
    public void TheTooltipsSayWhichWayTheSettingsGo()
    {
        var (window, _, buttons) = Footer(canEdit: true);

        var save = (string)ToolTip.GetTip(Named(buttons, "Save"))!;
        var revert = (string)ToolTip.GetTip(Named(buttons, "Revert to saved"))!;
        Assert.Contains("write the settings you are using now to the OTD daemon’s settings file", save);
        Assert.Contains("put the OTD daemon back to the settings in its settings file", revert);
        Assert.Contains("undoing every change since you last saved", revert);
        window.Close();
    }

    /// <summary>
    /// Save, Revert and OTD share one soft look, a light accent tint behind an accent icon or word, so none of them
    /// pulls the eye to the corner of the page. Two of them used to be solid.
    /// </summary>
    [AvaloniaFact]
    public void TheThreeButtons_ShareOneSoftLook()
    {
        var (window, _, buttons) = Footer(canEdit: true, unsaved: false);
        var otd = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OtdButton");
        var tint = ResourceColor(otd, "AccentMutedBrush");
        var accent = ResourceColor(otd, "AccentBrush");

        Assert.All(buttons.Append(otd), b =>
        {
            Assert.Equal(tint, BrushColor(b.Background));
            Assert.Equal(accent, BrushColor(b.Foreground));
        });
        window.Close();
    }

    /// <summary>
    /// With something to save, Save gains an accent outline, and keeps the tint of its neighbours: the outline is the
    /// signal, and hover, which fills, can't be mistaken for it.
    /// </summary>
    [AvaloniaFact]
    public void WithUnsavedChanges_SaveIsOutlined()
    {
        var (window, _, buttons) = Footer(canEdit: true, unsaved: true);
        var save = Named(buttons, "Save");
        var revert = Named(buttons, "Revert to saved");

        Assert.Equal(ResourceColor(save, "AccentBrush"), BrushColor(save.BorderBrush));
        Assert.True(save.BorderThickness.Left > 0);
        Assert.NotEqual(ResourceColor(save, "AccentBrush"), BrushColor(revert.BorderBrush));
        Assert.Equal(BrushColor(revert.Background), BrushColor(save.Background));
        window.Close();
    }

    /// <summary>With nothing to save, Save looks exactly like Revert.</summary>
    [AvaloniaFact]
    public void WithNothingToSave_SaveLooksLikeItsNeighbours()
    {
        var (window, _, buttons) = Footer(canEdit: true, unsaved: false);
        var save = Named(buttons, "Save");
        var revert = Named(buttons, "Revert to saved");

        Assert.Equal(BrushColor(revert.Foreground), BrushColor(save.Foreground));
        Assert.Equal(BrushColor(revert.Background), BrushColor(save.Background));
        Assert.Equal(BrushColor(revert.BorderBrush), BrushColor(save.BorderBrush));
        window.Close();
    }

    /// <summary>
    /// The outline follows the state while the footer is on screen, not only when it is built.
    /// </summary>
    [AvaloniaFact]
    public void TheOutlineAppearsAndGoesAsChangesAreMadeAndSaved()
    {
        var (window, state, buttons) = Footer(canEdit: true, unsaved: false);
        var save = Named(buttons, "Save");
        var accent = ResourceColor(save, "AccentBrush");

        Assert.NotEqual(accent, BrushColor(save.BorderBrush));
        state.SettingsSession.HasUnsavedChanges = true;
        Settle();
        Assert.Equal(accent, BrushColor(save.BorderBrush));
        state.SettingsSession.HasUnsavedChanges = false;
        Settle();
        Assert.NotEqual(accent, BrushColor(save.BorderBrush));
        window.Close();
    }

    /// <summary>
    /// The signal is in words as well as a picture: the tooltip and the accessible name say it.
    /// </summary>
    [AvaloniaFact]
    public void TheSignalIsAlsoInTheTooltipAndTheAccessibleName()
    {
        var (w1, state, buttons) = Footer(canEdit: true, unsaved: false);
        var save = Named(buttons, "Save");

        Assert.DoesNotContain("unsaved changes", (string)ToolTip.GetTip(save)!);
        Assert.Equal("Save", Avalonia.Automation.AutomationProperties.GetName(save));

        state.SettingsSession.HasUnsavedChanges = true;
        Settle();
        Assert.Contains("unsaved changes", (string)ToolTip.GetTip(save)!);
        Assert.Contains("Ctrl+S", (string)ToolTip.GetTip(save)!);
        Assert.Equal("Save, unsaved changes", Avalonia.Automation.AutomationProperties.GetName(save));

        state.SettingsSession.HasUnsavedChanges = false;      // and it goes back
        Settle();
        Assert.DoesNotContain("unsaved changes", (string)ToolTip.GetTip(save)!);
        Assert.Equal("Save", Avalonia.Automation.AutomationProperties.GetName(save));
        w1.Close();
    }

    [AvaloniaFact]
    public void OnlySaveCarriesTheSignal()
    {
        var (window, _, buttons) = Footer(canEdit: true, unsaved: true);
        var accent = ResourceColor(buttons[0], "AccentBrush");
        Assert.NotEqual(accent, BrushColor(Named(buttons, "Revert to saved").Background));
        window.Close();
    }

    /// <summary>Ranked, and in the order the app uses everywhere else: affirmative first (#502).</summary>
    /// <remarks>
    /// Two, not three. Reload lives in <c>SettingsPausedView</c>, where the pause it answers is explained.
    /// It reads the daemon's settings into the app and changes nothing in the daemon, so outside a pause
    /// there is nothing for it to do; in the footer, beside Revert, it read as a second Revert.
    /// </remarks>
    [AvaloniaFact]
    public void TheTwoActionsReadInOrderOfHowOftenTheyAreWanted()
    {
        var (_, _, buttons) = Footer(canEdit: true);

        Assert.Equal(["Save", "Revert to saved"], buttons.Select(Label));
    }

    /// <summary>
    /// A paused footer offers nothing at all.
    /// </summary>
    /// <remarks>
    /// Neither of these can run while paused — Save is refused by the coordinator, Revert needs an
    /// editable session — so leaving them greyed would be two dead controls competing for attention
    /// with the one live one above. The way out of a pause is in <c>SettingsPausedView</c>, beside the
    /// explanation of what it costs.
    /// </remarks>
    [AvaloniaFact]
    public void WhilePaused_TheFooterOffersNothing()
    {
        var (_, _, buttons) = Footer(canEdit: false, paused: true);

        Assert.All(buttons, b => Assert.False(b.IsEffectivelyVisible));
    }

    // ── What Save acts on (#1127) ────────────────────────────────────────────────────────────────

    private static TextBlock Line(Window window, string name) =>
        window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == name);

    /// <summary>Save writes every tablet's settings, not only the one in the switcher. Its tooltip says so; a label
    /// beside it read as a stray word.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavesTooltip_SaysItIsForAllTablets(bool unsaved)
    {
        var (window, _, buttons) = Footer(canEdit: true, unsaved: unsaved);

        Assert.Contains("all your tablets", ToolTip.GetTip(buttons.Single(b => b.Name == "SaveButton")) as string);
        Assert.Equal("", Line(window, "SaveScope").Text);
        window.Close();
    }

    /// <summary>Save is a filled box when there is something to save, beside OTD's filled box: the same height, on the
    /// same line, with icons of one size.</summary>
    [AvaloniaFact]
    public void SaveAndRevert_MatchTheOtdButton()
    {
        var (window, _, buttons) = Footer(canEdit: true, unsaved: true);
        var otd = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OtdButton");

        Assert.Equal(2, buttons.Length);
        Assert.All(buttons, b => Assert.Equal(Box(otd), Box(b)));
        window.Close();

        (double Top, double Height, Size Icon) Box(Button b) => (b.TranslatePoint(default, window)!.Value.Y, b.Bounds.Height,
            b.GetVisualDescendants().OfType<PathIcon>().Single().Bounds.Size);
    }

    /// <summary>Save, Revert and OTD read as one row: the gap before OTD is the same as the one between Save and Revert.</summary>
    [AvaloniaFact]
    public void TheThreeButtons_AreEvenlySpaced()
    {
        var (window, _, _) = Footer(canEdit: true, unsaved: true);
        Button Named(string name) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
        double Left(Button b) => b.TranslatePoint(default, window)!.Value.X;
        double Right(Button b) => Left(b) + b.Bounds.Width;
        var (save, revert, otd) = (Named("SaveButton"), Named("RevertButton"), Named("OtdButton"));

        Assert.Equal(Left(revert) - Right(save), Left(otd) - Right(revert), 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public void OnAPageWithNothingToSave_TheActionsGiveWayToALineThatSaysSo()
    {
        var (window, _, buttons) = Footer(canEdit: true, holdsSettings: false);

        Assert.All(buttons, b => Assert.False(b.IsEffectivelyVisible));
        Assert.Equal("Nothing to save on this page", Line(window, "SaveScope").Text);
        window.Close();
    }

    /// <summary>The footer keeps its height from page to page, or the page above it would jump.</summary>
    [AvaloniaFact]
    public void TheFooter_IsAsTallWithNothingToSave()
    {
        var (window, _, _) = Footer(canEdit: true);
        var (other, _, _) = Footer(canEdit: true, holdsSettings: false);

        Assert.Equal(Height(window), Height(other));
        window.Close();
        other.Close();

        static double Height(Window w) =>
            w.GetVisualDescendants().OfType<SettingsFooterView>().Single().DesiredSize.Height;
    }

    /// <summary>Changes made on another page are still unsaved here, so Save comes back, and it is said once.</summary>
    [AvaloniaFact]
    public void WithUnsavedChangesFromAnotherPage_TheActionsComeBack()
    {
        var (window, _, buttons) = Footer(canEdit: true, holdsSettings: false, unsaved: true, status: "Unsaved changes");

        Assert.All(buttons, b => Assert.True(b.IsEffectivelyVisible));
        Assert.Equal("Unsaved tablet changes", Line(window, "SaveScope").Text);
        Assert.False(Line(window, "SaveStatus").IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>
    /// Unavailable is not the same as paused: a disconnected session still shows what it cannot do.
    /// </summary>
    /// <remarks>
    /// Hiding a control teaches nothing, so it is reserved for the state where there is a better place
    /// to look. Disconnected has no such place, and a greyed Save is the honest answer there.
    /// </remarks>
    [AvaloniaFact]
    public void WhenSettingsCannotBeEditedButAreNotPaused_TheActionsStayVisibleAndDark()
    {
        var (_, _, buttons) = Footer(canEdit: false);

        Assert.All(buttons, b => Assert.True(b.IsEffectivelyVisible));
        Assert.All(buttons, b => Assert.False(b.IsEffectivelyEnabled));
    }

    /// <summary>
    /// And an unavailable Save cannot be reached by keyboard either.
    /// </summary>
    /// <remarks>
    /// This is the defect that ended the SplitButton: it disabled the primary half's appearance and its
    /// pointer path, while Space and Enter went on firing Save through the parent control. A plain
    /// disabled Button has no second path to close, and this says so rather than assuming it.
    /// </remarks>
    [AvaloniaFact]
    public void AnUnavailableSaveCannotBeActivatedByKeyboard()
    {
        var (_, state, buttons) = Footer(canEdit: false);
        var save = Named(buttons, "Save");

        foreach (var key in new[] { Key.Space, Key.Enter })
        {
            save.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = key,
                Source = save,
            });
            save.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = key,
                Source = save,
            });
        }
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, state.Save.Ran);
    }

    /// <summary>Everything stops while an operation is in flight.</summary>
    /// <remarks>
    /// The busy gate is a different thing from a pause: it means an operation of ours is running, and
    /// starting a second one would race it.
    /// </remarks>
    [AvaloniaFact]
    public void WhileBusy_NothingIsOffered()
    {
        var (_, _, buttons) = Footer(canEdit: true, busy: true);

        Assert.All(buttons, b => Assert.False(b.IsEffectivelyEnabled));
    }

    /// <summary>The status line shows what the session says, and nothing when it says nothing.</summary>
    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("Unsaved changes")]
    public void TheStatusLineShowsWhatTheSessionSays(string status)
    {
        var (window, _, _) = Footer(canEdit: true, status: status);

        var line = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SaveStatus");
        Assert.Equal(status, line.Text);
    }

    /// <summary>
    /// The actions survive the narrowest window the app allows, next to its longest message.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The status column takes what it needs and the actions take the rest, so a long message is the
    /// thing that can squeeze them. The longest is the one that appears when the driver's settings
    /// change underneath the artist; the footer's own actions are hidden by then, but the message is
    /// still the widest thing this row is ever asked to hold beside them.
    /// </para>
    /// <para>
    /// 800 is <c>MainWindow.MinWidth</c>. Below that the window cannot go, so this is the worst case
    /// rather than an arbitrary narrow one.
    /// </para>
    /// </remarks>
    [AvaloniaFact]
    public void AtTheNarrowestWindow_TheLongestMessageDoesNotSqueezeOutTheActions()
    {
        const string longest = "Driver settings changed. Reload to continue. Attaching a new tablet "
            + "can cause this, as can another settings app.";

        var (window, _, buttons) = Footer(canEdit: false, status: longest, width: 800);

        foreach (var button in buttons)
        {
            Assert.True(button.Bounds.Width > 0, $"'{Label(button)}' was squeezed to nothing");
            var right = button.TranslatePoint(new Point(button.Bounds.Width, 0), window);
            Assert.True(right is { } p && p.X <= window.Width,
                $"'{Label(button)}' runs past the window edge at 800px");
        }
    }

    // ── the notices, and the way to make them go ─────────────────────────────────────────────────

    /// <summary>
    /// A notice describes something that already happened and asks for nothing, so it comes with a way
    /// to put it away. Without a notice there is nothing to dismiss, and no control pretending otherwise.
    /// </summary>
    [AvaloniaFact]
    public void ANoticeComesWithDismiss_AndNoNoticeDoesNot()
    {
        var (quiet, _, _) = Footer(canEdit: true);
        Assert.False(DismissOf(quiet).IsEffectivelyVisible);

        var (reconnected, _, _) = Footer(canEdit: true, notice: "Reconnected to the OTD daemon.");
        Assert.True(DismissOf(reconnected).IsEffectivelyVisible);

        var (refreshed, _, _) = Footer(canEdit: true, refreshed: "OTD daemon settings refreshed.");
        Assert.True(DismissOf(refreshed).IsEffectivelyVisible);
        quiet.Close(); reconnected.Close(); refreshed.Close();
    }

    [AvaloniaFact]
    public void DismissRunsTheConnectionsCommand_AndNothingElse()
    {
        var (window, state, _) = Footer(canEdit: true, notice: "Reconnected to the OTD daemon.");

        // Through the control, as the keyboard test above does: raising ClickEvent alone bypasses the
        // button's own OnClick, which is where the command is invoked.
        var dismiss = DismissOf(window);
        dismiss.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = dismiss });
        dismiss.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter, Source = dismiss });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, state.Connection.Dismiss.Ran);
        Assert.Equal(0, state.Save.Ran);
        Assert.Equal(0, state.Revert.Ran);
        window.Close();
    }

    // --- The daemon, first in the status bar ------------------------------------------------------------

    private static (Window Window, SettingsFooterView View, FooterState State, FakeConnectionState Daemon) FooterWithDaemon(
        bool connected, string status = "")
    {
        var daemon = new FakeConnectionState { IsConnected = connected, DaemonVersion = "0.6.8.1" };
        var (window, state, _) = Footer(canEdit: connected, status: status, daemon: daemon);
        return (window, (SettingsFooterView)window.Content!, state, daemon);
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>
    /// The status bar starts with the daemon, always: a dot and the state in a word. It was a card at the end of
    /// Home, which could be seen only from Home; the connection matters on every page.
    /// </summary>
    [AvaloniaFact]
    public void TheDaemonComesFirst_AndFollowsTheConnection()
    {
        var (window, view, _, daemon) = FooterWithDaemon(connected: true, status: "Unsaved changes");

        var state = Named<TextBlock>(view, "DaemonState");
        var saveStatus = Named<TextBlock>(view, "SaveStatus");
        Assert.Equal("CONNECTED", state.Text);
        Assert.True(state.IsEffectivelyVisible);
        Assert.True(state.TranslatePoint(default, view)!.Value.X < saveStatus.TranslatePoint(default, view)!.Value.X,
            "the daemon comes before the settings state");
        Assert.Equal("OTD daemon: Connected",
            Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "DaemonStatus")));

        daemon.IsConnected = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("NOT CONNECTED", state.Text);
        window.Close();
    }

    /// <summary>The dot carries the state too: green connected, red not, as Home's card had it. It shares a box with the
    /// word, edged in the same color, so that it doesn't read as a mark between "daemon" and the state.</summary>
    [AvaloniaFact]
    public void TheDot_IsGreenConnected_AndRedNot()
    {
        var (window, view, _, daemon) = FooterWithDaemon(connected: true);
        Color Dot() => BrushColor(Named<Button>(view, "DaemonStatus").GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>()
            .Single(e => e.IsEffectivelyVisible).Fill);

        var pill = Named<Border>(view, "DaemonPill");
        Assert.Contains(Named<TextBlock>(view, "DaemonState"), pill.GetVisualDescendants());
        Assert.Single(pill.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>(), e => e.IsEffectivelyVisible);
        Assert.Equal(ResourceColor(view, "SuccessBrush"), Dot());
        Assert.Equal(Dot(), BrushColor(pill.BorderBrush));

        daemon.IsConnected = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ResourceColor(view, "ErrorBrush"), Dot());
        Assert.Equal(Dot(), BrushColor(pill.BorderBrush));
        window.Close();
    }

    /// <summary>It leads to the Daemon page, as the card's Details link did.</summary>
    [AvaloniaFact]
    public void TheDaemon_OpensTheDaemonPage()
    {
        var (window, view, state, _) = FooterWithDaemon(connected: false);

        Named<Button>(view, "DaemonStatus").Command!.Execute(null);

        Assert.Equal(1, state.DaemonPageOpened);
        window.Close();
    }
}
