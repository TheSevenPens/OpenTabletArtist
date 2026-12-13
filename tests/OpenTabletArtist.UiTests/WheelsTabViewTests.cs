using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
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
/// The Wheels tab binds to its own editor, <see cref="WheelBindingsEditor"/> (#751). A binding left pointing at the
/// tablet editor's old properties fails silently, so these render the tab and hold it to the editor; and the live
/// sinks the daemon stream feeds are checked on the editor itself.
/// </summary>
public class WheelsTabViewTests
{
    private static readonly AuxBinding CtrlZ =
        new(AuxKind.Keyboard, new AuxCombo(true, false, false, "Z"), AuxKeyBinding.None, AuxKeyBinding.None);

    private static Settings Settings(int wheels)
    {
        var profile = new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = $"Wheels tab {System.Guid.NewGuid():N}" };
        for (var w = 0; w < wheels; w++)
        {
            var wheel = new WheelBindingSettings { StepSize = 15, ClockwiseRotation = AuxKeyBinding.MakeBinding(CtrlZ) };
            wheel.WheelButtons.Add(null!);
            wheel.WheelButtons.Add(null!);
            profile.BindingSettings.WheelBindings.Add(wheel);
        }
        return new Settings { Profiles = new ProfileCollection { profile } };
    }

    private static (Window Window, TabletDetailView View, TabletDetailViewModel Vm) Show(int wheels)
    {
        var settings = Settings(wheels);
        var vm = new TabletDetailViewModel(settings.Profiles[0], settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    [AvaloniaFact]
    public void TheTab_ShowsTheEditorsWheels_AndItsEnableSwitchDrivesIt()
    {
        var (window, view, vm) = Show(wheels: 2);
        var tab = view.FindControl<RadioButton>("WheelsTab")!;
        Assert.True(tab.IsVisible);
        tab.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        var panel = view.FindControl<StackPanel>("WheelsPanel")!;
        Assert.Same(vm.WheelBindings, panel.DataContext);
        var cards = panel.GetLogicalDescendants().OfType<ItemsControl>().First().ItemCount;
        Assert.Equal(2, cards);
        var toggle = view.FindControl<ToggleSwitch>("WheelEnabledSwitch")!;
        Assert.True(toggle.IsEffectivelyVisible);
        Assert.True(toggle.IsChecked);

        vm.WheelBindings.WheelEnabled = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(toggle.IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public void WithNoWheel_TheTabIsHidden()
    {
        var (window, view, _) = Show(wheels: 0);
        Assert.False(view.FindControl<RadioButton>("WheelsTab")!.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheLiveSinks_LightButtons_MoveTheGauge_AndClear()
    {
        var (window, _, vm) = Show(wheels: 2);
        var editor = vm.WheelBindings;

        editor.OnWheelButtons([[false, true], [true]]);
        Assert.Equal(new[] { false, true }, editor.Wheels[0].Buttons.Select(b => b.IsPressed));
        Assert.Equal(new[] { true, false }, editor.Wheels[1].Buttons.Select(b => b.IsPressed));
        editor.OnWheelButtons([]);
        Assert.All(editor.Wheels.SelectMany(w => w.Buttons), b => Assert.False(b.IsPressed));

        editor.OnWheelPositions([6, null, 3]); // a third entry, for a wheel the tablet doesn't have, is ignored
        Assert.Equal(6 / 24.0, editor.Wheels[0].LivePosition);
        Assert.Null(editor.Wheels[1].LivePosition);
        editor.OnWheelDeltas([0, 2]);
        Assert.NotNull(editor.Wheels[1].LivePosition);

        vm.StopLiveInput();
        Assert.All(editor.Wheels, w => Assert.Null(w.LivePosition));
        window.Close();
    }
}
