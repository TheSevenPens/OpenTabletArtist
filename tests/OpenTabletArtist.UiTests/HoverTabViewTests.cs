using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The Hover tab binds to its own editor, <see cref="HoverLimitEditor"/> (#751), not to the tablet editor. A binding
/// left pointing at the old properties fails silently, so these render the tab and hold each control to the editor.
/// (The tab's pivot is hidden in the shipped UI while the feature is validated, #318; its content still renders.)
/// </summary>
public class HoverTabViewTests
{
    private static (Window Window, TabletDetailView View, TabletDetailViewModel Vm) Show(bool canEdit = true)
    {
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { Tablet = "T", OutputMode = Tests.TestOtd.Output() } } };
        HoverProfile.Write(settings, "T", 64, enable: true, nearProximityOnly: true);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: canEdit ? _ => Task.FromResult(SettingsApplyOutcome.Live) : null);
        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        view.FindControl<RadioButton>("HoverTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    [AvaloniaFact]
    public void TheTab_ShowsTheStoredLimit_FromTheHoverEditor()
    {
        var (window, view, vm) = Show();

        Assert.Same(vm.HoverLimit, view.FindControl<StackPanel>("HoverPanel")!.DataContext);
        Assert.True(view.FindControl<ToggleSwitch>("HoverLimitSwitch")!.IsChecked);
        Assert.True(view.FindControl<ToggleSwitch>("NearProximitySwitch")!.IsChecked);
        var slider = view.FindControl<LabeledSlider>("MaxHoverSlider")!;
        Assert.Equal(64, slider.Value);
        Assert.Equal(HoverProfile.MaxDistance, slider.Maximum);
        Assert.True(view.FindControl<StackPanel>("HoverPanel")!.IsEnabled);
        Assert.Equal(1.0, view.FindControl<Control>("HoverControls")!.Opacity);
        window.Close();
    }

    [AvaloniaFact]
    public void TheControls_EditTheHoverEditor_AndFollowIt()
    {
        var (window, view, vm) = Show();
        var limit = view.FindControl<ToggleSwitch>("HoverLimitSwitch")!;
        var slider = view.FindControl<LabeledSlider>("MaxHoverSlider")!;

        limit.IsChecked = false;
        slider.Value = 90;
        view.FindControl<ToggleSwitch>("NearProximitySwitch")!.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.HoverLimit.HoverLimitEnabled);
        Assert.Equal(90, vm.HoverLimit.MaxHoverDistance);
        Assert.False(vm.HoverLimit.NearProximityOnly);
        Assert.Equal(0.4, view.FindControl<Control>("HoverControls")!.Opacity);
        Assert.False(view.FindControl<Control>("HoverControls")!.IsEnabled);

        vm.HoverLimit.HoverLimitEnabled = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(limit.IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public void AReadOnlyEditor_DisablesTheTab()
    {
        var (window, view, _) = Show(canEdit: false);
        Assert.False(view.FindControl<StackPanel>("HoverPanel")!.IsEnabled);
        window.Close();
    }
}
