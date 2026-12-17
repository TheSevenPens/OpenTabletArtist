using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdHealth;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The tablet page's output tab (#1127) as drawn: three columns of two cards, every choice in view, one lit in
/// each, and what apps receive as a result under them.</summary>
public class OutputViewTests
{
    private const string NativeAbsolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private static readonly string[] Cards =
        ["NormalMovementCard", "MouseLikeMovementCard", "PressNormallyCard", "PressLikeMouseCard", "WindowsInkCard", "PenPointerCard"];

    private static TabletDetailViewModel Vm(string mode)
    {
        var profile = new Profile { Tablet = "T", OutputMode = new PluginSettingStore(mode) { Path = mode } };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        return new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
    }

    private static (Window Window, OutputView View) Show(TabletDetailViewModel vm, double width = 1232)
    {
        var view = new OutputView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static RadioButton Card(OutputView view, string name) => view.FindControl<RadioButton>(name)!;

    private static string[] Lit(OutputView view) => Cards.Where(c => Card(view, c).IsChecked == true).ToArray();

    [AvaloniaTheory]
    [InlineData(1232)]
    [InlineData(752)]       // the smallest window
    public void AllSixChoices_AreInView_InThreeColumns_AndNothingIsCutOff(double width)
    {
        if (!OperatingSystem.IsWindows()) return;       // elsewhere only movement applies
        using var errors = BindingErrors.Capture();
        var (window, view) = Show(Vm(PenOutput.WinInkAbsoluteModePath), width);
        errors.AssertNone(nameof(OutputView));

        Assert.All(Cards, c => Assert.True(Card(view, c).IsEffectivelyVisible));
        Assert.Equal(3, Cards.Select(c => Card(view, c).TranslatePoint(default, view)!.Value.X).Distinct().Count());
        foreach (var text in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"cut off: {text.Text}");
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingACard_AppliesIt_AndMovesTheLight()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        var (window, view) = Show(vm);
        Assert.Equal(["NormalMovementCard", "PressNormallyCard", "WindowsInkCard"], Lit(view));

        PenButtonCardTests.Click(window, Card(view, "MouseLikeMovementCard"));

        Assert.False(vm.IsAbsoluteMode);
        Assert.Equal(["MouseLikeMovementCard", "PressNormallyCard", "WindowsInkCard"], Lit(view));
        Assert.False(Card(view, "PenPointerCard").IsEffectivelyEnabled);
        window.Close();
    }

    /// <summary>A change that came from somewhere else (a preset, a revert), so no click lit the card.</summary>
    [AvaloniaFact]
    public void AChangeMadeElsewhere_MovesTheLight()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        var (window, view) = Show(vm);

        vm.SelectMovementCommand.Execute("relative");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["MouseLikeMovementCard", "PressNormallyCard", "WindowsInkCard"], Lit(view));
        window.Close();
    }

    /// <summary>A radio button lights itself when clicked. Clicking the card that is already lit, or one that can't be
    /// picked, must leave the light on the saved choice.</summary>
    [AvaloniaFact]
    public void AClickThatChangesNothing_LeavesTheLightWhereItWas()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Show(Vm(NativeAbsolute));
        Assert.Equal(["NormalMovementCard", "PressLikeMouseCard"], Lit(view));

        PenButtonCardTests.Click(window, Card(view, "WindowsInkCard"));         // dimmed
        PenButtonCardTests.Click(window, Card(view, "PressLikeMouseCard"));     // already lit

        Assert.Equal(["NormalMovementCard", "PressLikeMouseCard"], Lit(view));
        window.Close();
    }

    [AvaloniaFact]
    public void TheResult_FollowsTheChoices()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Show(Vm(PenOutput.WinInkAbsoluteModePath));
        string[] Values() => view.FindControl<StackPanel>("AppsGet")!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => Grid.GetColumn(t) == 1).Select(t => t.Text!).ToArray();
        Assert.Equal("Yes", Values()[0]);

        PenButtonCardTests.Click(window, Card(view, "PressLikeMouseCard"));

        Assert.Equal(["No", "No", "No"], Values());
        Assert.Equal("Pen output is off because pressing like a mouse sends clicks only.", view.FindControl<TextBlock>("Status")!.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void TheLinks_LeadToTheDriversPlugins_AndFromAboutToThisTab()
    {
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        int plugins = 0;
        vm.Links = new TabletPageLinks(OpenHotkeys: () => { }, OpenPlugins: () => plugins++);
        var page = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(page);
        Assert.True(page.FindControl<RadioButton>("AboutTab")!.IsChecked);

        page.FindControl<Button>("ChangeOnOutput")!.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.FindControl<RadioButton>("OutputTab")!.IsChecked);

        page.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PluginsLink").Command!.Execute(null);
        Assert.Equal(1, plugins);
        window.Close();
    }
}
