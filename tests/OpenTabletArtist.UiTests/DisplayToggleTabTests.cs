using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The tablet page's Display toggle tab: where it sits, its default, and that arranging the cycle (from
/// the tray, the keyboard, Clear and Reset) is saved for this tablet and shows in the strip. The cycle is drawn as a filmstrip; its written form
/// ("Display 1 → Display 2 → Display 1") is the strip's accessible name, which is what these read.
/// </summary>
[Collection("AppSettingsFile")]
public class DisplayToggleTabTests
{
    private const string Tablet = "Display Toggle Tab Test Tablet";

    private static readonly DisplayInfo[] TwoDisplays =
    [
        new(1, "Monitor 1", 1920, 1080, 0, 0, IsPrimary: true),
        new(2, "Monitor 2", 2560, 1440, 1920, 0, IsPrimary: false),
    ];

    private static readonly DisplayInfo ThirdDisplay = new(3, "Monitor 3", 1920, 1080, 4480, 0, IsPrimary: false);

    private static TabletDetailViewModel NewEditor(Profile profile, Settings settings, System.Func<IReadOnlyList<DisplayInfo>> displays) =>
        new(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((settings, profile)),
            tabletDigitizer: (200f, 120f),
            displays: displays);

    private static Settings NewSettings(System.Action<Profile>? arrange = null)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = Tablet } } };
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 200, Height = 120, X = 100, Y = 60 },
        };
        arrange?.Invoke(settings.Profiles.First());
        return settings;
    }

    // The editor reads the connected displays through this, at construction and again when the view attaches
    // (and on a hot-plug), so a test changes what is "connected" here and then refreshes.
    private static IReadOnlyList<DisplayInfo> _connected = TwoDisplays;

    private static (Window Window, TabletDetailView View, TabletDetailViewModel Vm) Show(System.Action<Profile>? arrange = null)
    {
        _connected = TwoDisplays;
        var settings = NewSettings(arrange);
        var vm = NewEditor(settings.Profiles.First(), settings, () => _connected);

        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1100, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        view.FindControl<RadioButton>("DisplayToggleTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    [AvaloniaFact]
    public void TheTab_SitsRightAfterMapping()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, _) = Show();

        var names = view.FindControl<WrapPanel>("TabRail")!.Children.Select(c => c.Name).ToList();
        Assert.Equal(names.IndexOf("MappingTab") + 1, names.IndexOf("DisplayToggleTab"));
        Assert.Equal("display toggle", view.FindControl<RadioButton>("DisplayToggleTab")!.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void ByDefault_TheToggleStepsThroughEachDisplay()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, vm) = Show();

        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.Equal(new[] { 1, 2 }, strip.StopNumbers);
        Assert.Equal(new[] { 1, 2 }, view.FindControl<DisplayToggleTray>("DisplayToggleTray")!.StopNumbers);
        Assert.Equal("Display 1 → Display 2 → Display 1", AutomationProperties.GetName(strip));
        Assert.Null(DisplayToggleSettings.StopOrder(Tablet)); // follows the connected displays until arranged
        window.Close();
    }

    [AvaloniaFact]
    public void PressingADisplayInTheTray_PutsItOnTheEnd_AndPressingAgainTakesItOut()
    {
        DisplayToggleSettings.SetStopOrder(Tablet, [2]);
        var (window, view, vm) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;

        vm.DisplayToggle.ToggleStopCommand.Execute(1);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { 2, 1 }, DisplayToggleSettings.StopOrder(Tablet));
        Assert.Equal("Display 2 → Display 1 → Display 2", AutomationProperties.GetName(strip));

        vm.DisplayToggle.ToggleStopCommand.Execute(1);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { 2 }, strip.StopNumbers);
        DisplayToggleSettings.Reset(Tablet);
        window.Close();
    }

    /// <summary>A display in the cycle has no card in the tray: drawn in both places, it made the page hard to take in.
    /// The tray keeps its height, so nothing moves under the pointer. ShowUsed brings the dimmed cards back.</summary>
    [AvaloniaFact]
    public void TheTray_HoldsOnlyWhatIsNotInTheCycle()
    {
        DisplayToggleSettings.SetStopOrder(Tablet, [2]);
        var (window, view, _) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        var tray = view.FindControl<DisplayToggleTray>("DisplayToggleTray")!;
        int[] Cards() => tray.Cards.Select(c => c.Number).ToArray();
        double height = tray.Bounds.Height;
        Assert.Equal([1], Cards());

        // Display 1's card is the first in the tray, so that is where a press lands.
        var at = tray.TranslatePoint(DisplayToggleTray.CardRects(TwoDisplays, tray.Bounds.Width)[0].Center, window)!.Value;
        void Press()
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Press();
        Assert.Equal(new[] { 2, 1 }, strip.StopNumbers);
        Assert.Empty(Cards());
        Assert.Equal(height, tray.Bounds.Height);

        Press();    // nothing is there now
        Assert.Equal(new[] { 2, 1 }, strip.StopNumbers);

        tray.ShowUsed = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([1, 2], Cards());
        Press();    // and a dimmed card comes out when pressed
        Assert.Equal(new[] { 2 }, strip.StopNumbers);
        DisplayToggleSettings.Reset(Tablet);
        window.Close();
    }

    /// <summary>The tray's first card isn't the first display once that one is in the cycle: a drag has to carry the card
    /// that was pressed, not the display with its number in the row.</summary>
    [AvaloniaFact]
    public void DraggingACardUp_AddsThatDisplay()
    {
        DisplayToggleSettings.SetStopOrder(Tablet, [1]);
        var (window, view, _) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        var tray = view.FindControl<DisplayToggleTray>("DisplayToggleTray")!;
        var from = tray.TranslatePoint(DisplayToggleTray.CardRects(TwoDisplays, tray.Bounds.Width)[0].Center, window)!.Value;
        var to = strip.TranslatePoint(new Point(2, strip.Bounds.Height / 2), window)!.Value;

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X, from.Y - 20));
        window.MouseMove(to);
        Assert.Equal(2, strip.DraggingStop);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { 2, 1 }, strip.StopNumbers);
        DisplayToggleSettings.Reset(Tablet);
        window.Close();
    }

    [AvaloniaFact]
    public void TheKeyboard_MovesAStop_AndTakesItOut()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, _) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        strip.Focus();
        Dispatcher.UIThread.RunJobs();

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Control); // Display 1 one place on
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { 2, 1 }, strip.StopNumbers);

        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None); // the focus followed Display 1
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { 2 }, strip.StopNumbers);
        Assert.True(view.FindControl<TextBlock>("DisplayToggleNeedsMore")!.IsEffectivelyVisible);
        DisplayToggleSettings.Reset(Tablet);
        window.Close();
    }

    [AvaloniaFact]
    public void Clear_EmptiesTheCycle_AndAsksForTwo_ResetBringsBackEachDisplay()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, _) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        double height = strip.Bounds.Height;

        view.FindControl<Button>("DisplayToggleClear")!.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(strip.StopNumbers!);
        Assert.True(view.FindControl<TextBlock>("DisplayToggleNeedsMore")!.IsEffectivelyVisible);
        Assert.True(strip.Bounds.Height > 0, "the empty strip still draws its placeholder frame and loop");
        // The strip keeps one height as stops go in and out, so the tray under it does not move mid-drag.
        Assert.Equal(height, strip.Bounds.Height);

        view.FindControl<Button>("DisplayToggleReset")!.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { 1, 2 }, strip.StopNumbers);
        Assert.Null(DisplayToggleSettings.StopOrder(Tablet));
        Assert.False(view.FindControl<TextBlock>("DisplayToggleNeedsMore")!.IsEffectivelyVisible,
            "two stops are enough: the request to add more goes away");
        window.Close();
    }

    private sealed class FakeMonitorHotkey : IMonitorCycleHotkey
    {
        public HotkeyChord? Chord;
        public HotkeyChord? GetChord() => Chord;
        public HotkeySetResult SetHotkey(HotkeyChord c) { Chord = c; return HotkeySetResult.Ok; }
        public void ClearHotkey() => Chord = null;
    }

    private sealed class NoProfileHotkeys : IProfileHotkeys
    {
        public HotkeyChord? GetChord(string s) => null;
        public HotkeySetResult SetHotkey(string s, HotkeyChord c) => HotkeySetResult.Ok;
        public void ClearHotkey(string s) { }
        public void Sync(System.Collections.Generic.IEnumerable<string> names) { }
        public void RenameSnapshot(string o, string n) { }
    }

    [AvaloniaFact]
    public void TheShortcut_IsHidden_WithoutTheHotkeysPage()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, _) = Show();
        Assert.False(view.FindControl<TextBlock>("DisplayToggleShortcut")!.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>The shortcut belongs to the app, not to this tablet, so the tab only says what it is and links to where
    /// it is set.</summary>
    [AvaloniaFact]
    public async Task TheShortcut_IsSaidHere_AndSetOnTheHotkeysTab()
    {
        DisplayToggleSettings.Reset(Tablet);
        var monitor = new FakeMonitorHotkey();
        var dialogs = new Tests.FakeDialogService();
        var hotkeys = new HotkeysViewModel(new NoProfileHotkeys(), monitor, dialogs, new Tests.FakeDeviceData());
        await hotkeys.LoadAsync();
        var (window, view, vm) = Show();
        vm.DisplayToggle.Hotkeys = hotkeys;
        int opened = 0;
        vm.Links = new TabletPageLinks(OpenHotkeys: () => opened++);
        Dispatcher.UIThread.RunJobs();
        var line = view.FindControl<TextBlock>("DisplayToggleShortcut")!;
        Assert.True(line.IsEffectivelyVisible);
        Assert.Equal("No shortcut is set.", line.Text);

        dialogs.HotkeyResult = new HotkeyChord(KeyModifiers.Control | KeyModifiers.Alt, Key.M);
        await hotkeys.AssignMonitorHotkeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith($"{dialogs.HotkeyResult.Display} moves to the next display, and ", line.Text);
        Assert.EndsWith(" goes back.", line.Text);

        view.FindControl<Button>("DisplayToggleHotkeysLink")!.Command!.Execute(null);
        Assert.Equal(1, opened);
        window.Close();
    }

    [AvaloniaFact]
    public void TheTab_BindsThroughItsOwnEditor()
    {
        // The tab's controls reach the display toggle through TabletDetailViewModel.DisplayToggle (#751). A
        // binding left on the old name shows nothing rather than failing the build, so check each one.
        DisplayToggleSettings.Reset(Tablet);
        var hotkeys = new HotkeysViewModel(new NoProfileHotkeys(), new FakeMonitorHotkey(), new Tests.FakeDialogService(),
            new Tests.FakeDeviceData());
        var (window, view, vm) = Show();
        vm.DisplayToggle.Hotkeys = hotkeys;
        Dispatcher.UIThread.RunJobs();
        var editor = vm.DisplayToggle;
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        var tray = view.FindControl<DisplayToggleTray>("DisplayToggleTray")!;

        Assert.Same(editor.PlaceStopCommand, strip.PlaceCommand);
        Assert.Same(editor.RemoveStopCommand, strip.RemoveCommand);
        Assert.Same(editor.ToggleStopCommand, tray.ToggleCommand);
        Assert.Same(editor.PlaceStopCommand, tray.PlaceCommand);
        Assert.Same(editor.ClearCommand, view.FindControl<Button>("DisplayToggleClear")!.Command);
        Assert.Same(editor.ResetCommand, view.FindControl<Button>("DisplayToggleReset")!.Command);
        Assert.Equal(hotkeys.MonitorHotkeySentence, view.FindControl<TextBlock>("DisplayToggleShortcut")!.Text);
        Assert.Equal(new[] { 1, 2 }, strip.StopNumbers);
        Assert.Equal(new[] { 1, 2 }, tray.StopNumbers);
        Assert.Same(vm.Mapping.Displays, strip.Displays);
        Assert.Same(vm.Mapping.Displays, tray.Displays);
        window.Close();
    }

    [AvaloniaFact]
    public void TheStrip_MarksTheDisplayTheTabletIsOn_AndFollowsAPickOnTheMappingTab()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, vm) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;

        vm.Mapping.SelectedDisplayNumber = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, strip.CurrentStop);

        vm.Mapping.SelectedDisplayNumber = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, strip.CurrentStop);
        window.Close();
    }

    [AvaloniaFact]
    public void OneDisplay_SaysThereIsNothingToToggle_AndGreysOutTheStrip()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, vm) = Show();

        _connected = [TwoDisplays[0]]; // unplugged: the view's Refresh (or a display change) re-reads
        vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!.IsEffectivelyEnabled);
        Assert.False(view.FindControl<DisplayToggleTray>("DisplayToggleTray")!.IsEffectivelyVisible);
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.StartsWith("Only one display is connected", AutomationProperties.GetName(strip));
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text?.StartsWith("Only one display is connected") == true);
        window.Close();
    }
    [AvaloniaFact]
    public void PluggingInAThirdDisplay_AddsItToTheCycle()
    {
        DisplayToggleSettings.Reset(Tablet);
        var (window, view, vm) = Show();
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;

        _connected = [.. TwoDisplays, ThirdDisplay];
        vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { 1, 2, 3 }, strip.StopNumbers);
        Assert.Equal(new[] { 1, 2, 3 }, view.FindControl<DisplayToggleTray>("DisplayToggleTray")!.StopNumbers);
        Assert.Equal("Display 1 → Display 2 → Display 3 → Display 1", AutomationProperties.GetName(strip));
        window.Close();
    }

    [AvaloniaFact]
    public void AMappingChangedElsewhere_MovesTheStrip()
    {
        // The display toggle's hotkey, the tray and another window all change the mapping outside this page;
        // the page adopts the new profile, and the strip has to move with it.
        DisplayToggleSettings.Reset(Tablet);
        DisplayToggleSettings.SetStopOrder(Tablet, [1, 2]);
        var (window, view, vm) = Show(p => DisplayMappingApplier.ApplyToProfile(p, (200f, 120f), TwoDisplays[0], TwoDisplays));
        var strip = view.FindControl<DisplayToggleFilmstrip>("DisplayToggleCycle")!;
        Assert.Equal(1, strip.CurrentStop);

        var onTwo = NewSettings(p => DisplayMappingApplier.ApplyToProfile(p, (200f, 120f), TwoDisplays[1], TwoDisplays));
        vm.ReconcileExternalChange(onTwo, onTwo.Profiles.First());
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, strip.CurrentStop);

        // An area that is no display's marks no stop: here, one covering both, as v0.86.0 could set.
        var both = new DisplayInfo(0, "", 1920 + 2560, 1440, 0, 0, IsPrimary: false);
        var onBoth = NewSettings(p => DisplayMappingApplier.ApplyToProfile(p, (200f, 120f), both, TwoDisplays));
        vm.ReconcileExternalChange(onBoth, onBoth.Profiles.First());
        Dispatcher.UIThread.RunJobs();
        Assert.Null(strip.CurrentStop);

        DisplayToggleSettings.Reset(Tablet);
        window.Close();
    }
}
