using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;

namespace OpenTabletArtist.UiTests;

/// <summary>The button gate on the pen page (#471): clicking a segment saves it and lights only that one, and the
/// tip tab then says why the tip does nothing by itself.</summary>
public class ButtonGateViewTests
{
    private const string WinInkAbsolute = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";

    [AvaloniaFact]
    public void ClickingAButton_LightsOnlyIt_AndTheTipTabExplains()
    {
        var profile = new Profile { Tablet = "T", OutputMode = new PluginSettingStore(WinInkAbsolute) { Path = WinInkAbsolute } };
        profile.BindingSettings.TipButton = PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.Tip);
        profile.BindingSettings.EraserButton = PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.Eraser);
        profile.BindingSettings.PenButtons = new PluginSettingStoreCollection();
        for (int i = 1; i <= 2; i++) profile.BindingSettings.PenButtons.Add(PenButtonBinding.MakeDefault(i));
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        var vm = new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        var view = new PenDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1232, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var note = view.FindControl<Grid>("GateNote")!;
        Assert.False(note.IsEffectivelyVisible);

        view.FindControl<RadioButton>("ButtonsTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        RadioButton[] Segments() => view.FindControl<StackPanel>("ButtonGate")!.GetVisualDescendants().OfType<RadioButton>().ToArray();
        Assert.Equal(["Off"], Segments().Where(s => s.IsChecked == true).Select(s => s.Content));

        // It says it is an experiment, and where to send feedback, before anyone turns it on.
        var gate = view.FindControl<StackPanel>("ButtonGate")!;
        Assert.Contains(gate.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "EXPERIMENTAL");
        var feedback = view.FindControl<Button>("GateFeedbackLink")!;
        Assert.True(feedback.IsEffectivelyVisible);
        Assert.Same(vm.SendGateFeedbackCommand, feedback.Command);

        var target = Segments().Single(s => (string?)s.Content == "Button 2");
        var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, ButtonGateProfile.Read(profile));
        Assert.Equal(["Button 2"], Segments().Where(s => s.IsChecked == true).Select(s => s.Content));

        view.FindControl<RadioButton>("EndsTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(note.IsEffectivelyVisible);
        window.Close();
    }

    private static (Window Window, PenDetailView View, Profile Profile, TabletDetailViewModel Vm) Show(
        int saved = 0, int buttons = 2, bool live = true, bool? hasGate = null, double width = 1232)
    {
        var profile = new Profile { Tablet = "T", OutputMode = new PluginSettingStore(WinInkAbsolute) { Path = WinInkAbsolute } };
        profile.BindingSettings.PenButtons = new PluginSettingStoreCollection();
        for (int i = 1; i <= buttons; i++) profile.BindingSettings.PenButtons.Add(PenButtonBinding.MakeDefault(i));
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        ButtonGateProfile.Write(profile, saved);
        // The session hands back a fresh profile on a refresh, so a change that didn't take isn't in it.
        var vm = new TabletDetailViewModel(profile, settings, deviceData: new Tests.FakeDeviceData { HasButtonGate = hasGate },
            applyAction: async s =>
            {
                await Task.Yield(); // the driver takes a moment, and the page must not disable the segment meanwhile
                if (!live) ButtonGateProfile.Write(s.Profiles.First(), saved);
                return live ? SettingsApplyOutcome.Live : SettingsApplyOutcome.ChangedElsewhere;
            });
        var view = new PenDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view, profile, vm);
    }

    private static void Open(PenDetailView view, string tab)
    {
        view.FindControl<RadioButton>(tab)!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }

    private static RadioButton Segment(PenDetailView view, string label) => view.FindControl<StackPanel>("ButtonGate")!
        .GetVisualDescendants().OfType<RadioButton>().Single(s => (string?)s.Content == label);

    private static string[] Lit(PenDetailView view) => view.FindControl<StackPanel>("ButtonGate")!
        .GetVisualDescendants().OfType<RadioButton>().Where(s => s.IsChecked == true).Select(s => (string)s.Content!).ToArray();

    [AvaloniaFact]
    public void ChoosingByKeyboard_KeepsTheFocus_AndAScreenReaderHearsWhatItIs()
    {
        var (window, view, profile, _) = Show();
        Open(view, "ButtonsTab");
        var target = Segment(view, "Button 1");
        target.Focus(NavigationMethod.Tab);

        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, ButtonGateProfile.Read(profile));
        Assert.Equal(["Button 1"], Lit(view));
        Assert.Same(target, window.FocusManager!.GetFocusedElement());
        Assert.Equal("Hold button 1 to draw", Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(target).GetName());
        window.Close();
    }

    [AvaloniaFact]
    public void AChangeThatDoesntTake_LeavesTheSavedChoiceLit()
    {
        var (window, view, _, _) = Show(live: false);
        Open(view, "ButtonsTab");
        var target = Segment(view, "Button 2");
        target.Focus(NavigationMethod.Tab);

        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Off"], Lit(view));
        window.Close();
    }

    [AvaloniaFact]
    public void TheNoteIsOnTheTabsWhoseTipOrPreviewWaitsForTheButton()
    {
        var (window, view, _, _) = Show(saved: 1);
        var note = view.FindControl<Grid>("GateNote")!;
        var shown = new[] { "EndsTab", "ButtonsTab", "PressureTab", "SmoothingTab", "OrientationTab" }.Where(tab =>
        {
            Open(view, tab);
            return note.IsEffectivelyVisible;
        });

        Assert.Equal(["EndsTab", "PressureTab", "SmoothingTab"], shown);
        Assert.False(view.FindControl<Button>("ClearGate")!.IsVisible); // nothing is wrong: it is changed on its own tab
        window.Close();
    }

    [AvaloniaFact]
    public void APenWithNoButtons_CanStillTurnItOff()
    {
        var (window, view, profile, _) = Show(saved: 2, buttons: 0);
        Assert.False(view.FindControl<RadioButton>("ButtonsTab")!.IsVisible);
        var clear = view.FindControl<Button>("ClearGate")!;
        Assert.True(clear.IsEffectivelyVisible);
        var at = clear.TranslatePoint(new Point(clear.Bounds.Width / 2, clear.Bounds.Height / 2), window)!.Value;

        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, ButtonGateProfile.Read(profile));
        Assert.False(view.FindControl<Grid>("GateNote")!.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ADriverWithoutTheFilter_CanOnlyBeSetToOff()
    {
        var (window, view, _, _) = Show(hasGate: false);
        Open(view, "ButtonsTab");

        Assert.True(view.FindControl<Grid>("GateProblem")!.IsEffectivelyVisible);
        Assert.True(Segment(view, "Off").IsEffectivelyEnabled);
        Assert.False(Segment(view, "Button 1").IsEffectivelyEnabled);
        window.Close();
    }
}
