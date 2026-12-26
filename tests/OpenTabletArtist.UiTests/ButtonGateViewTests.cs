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
}
