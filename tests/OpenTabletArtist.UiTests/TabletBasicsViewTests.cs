using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdHealth;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The tablet page's basics tab (#1127) as drawn: three columns of two cards, every choice in view, one lit in
/// each, and under them what the tablet is and what apps receive as a result.</summary>
public class TabletBasicsViewTests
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

    /// <summary>A connected tablet with the longest facts there are, and a square area, the tallest the drawing gets.</summary>
    private static TabletDetailViewModel Connected(string mode, float height = 311.5f)
    {
        var vm = Vm(mode);
        var info = new TabletAboutInfo
        {
            Name = "Wacom PTH-860", WidthMm = 311.5f, HeightMm = height, LpMm = 200, Lpi = 5080, MaxPressure = 8191,
            PenButtons = 2, ExpressKeys = 8, MouseButtons = 5, WheelCount = 1, StripCount = 2, HasTouch = true,
        };
        vm.TabletFacts = TabletAboutFacts.BuildFacts(info);
        vm.TabletFeatures = TabletAboutFacts.BuildFeatures(info);
        vm.ActiveAreaFacts = TabletAboutFacts.BuildActiveAreaFacts(info, MeasurementUnits.Metric);
        vm.ShowActiveArea(info, MeasurementUnits.Metric);
        return vm;
    }

    private static (Window Window, TabletBasicsView View) Show(TabletDetailViewModel vm, double width = 1232)
    {
        var view = new TabletBasicsView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static RadioButton Card(TabletBasicsView view, string name) => view.FindControl<RadioButton>(name)!;

    private static string[] Lit(TabletBasicsView view) => Cards.Where(c => Card(view, c).IsChecked == true).ToArray();

    [AvaloniaTheory]
    [InlineData(1232)]
    [InlineData(752)]       // the smallest window
    public void AllSixChoices_AreInView_InTheirColumns_AndNothingIsCutOff(double width)
    {
        if (!OperatingSystem.IsWindows()) return;       // elsewhere only movement applies
        using var errors = BindingErrors.Capture();
        var vm = Connected(PenOutput.WinInkAbsoluteModePath);
        vm.IsConfigOverride = true;     // the notice too
        var (window, view) = Show(vm, width);
        errors.AssertNone(nameof(TabletBasicsView));

        Assert.All(Cards, c => Assert.True(Card(view, c).IsEffectivelyVisible));
        // Three columns: what the tablet is, then movement over pressing, then pen output over what apps get.
        double X(string name) => view.FindControl<Control>(name)!.TranslatePoint(default, view)!.Value.X;
        double Y(string name) => view.FindControl<Control>(name)!.TranslatePoint(default, view)!.Value.Y;
        Assert.Equal(X("AboutTablet"), X("ActiveArea"));
        Assert.Equal(X("Movement"), X("Pressing"));
        Assert.Equal(X("PenOutput"), X("AppsGet"));
        Assert.True(X("AboutTablet") < X("Movement") && X("Movement") < X("PenOutput"));
        Assert.True(Y("AboutTablet") < Y("ActiveArea") && Y("Movement") < Y("Pressing") && Y("PenOutput") < Y("AppsGet"));
        Assert.Equal(2, Cards.Select(c => Card(view, c).TranslatePoint(default, view)!.Value.X).Distinct().Count());
        foreach (var text in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"cut off: {text.Text}");
        // Bounds say nothing about a neighbour drawn over it, so each section must end inside its third.
        foreach (var name in new[] { "AboutTablet", "ActiveArea", "Movement", "Pressing", "PenOutput", "AppsGet" })
        {
            var column = view.FindControl<StackPanel>(name)!;
            foreach (var part in column.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
                Assert.True(part.TranslatePoint(new Point(part.Bounds.Width, 0), column)!.Value.X <= column.Bounds.Width + 1,
                    $"{name} runs over: {part} {(part as TextBlock)?.Text}");
        }
        window.Close();
    }

    /// <summary>The page fills the default window, so a notice under the facts would be out of sight.</summary>
    [AvaloniaFact]
    public void TheCustomConfigNotice_IsAboveTheChoices_AndOnlyThereWhenItApplies()
    {
        var vm = Connected(PenOutput.WinInkAbsoluteModePath);
        var (window, view) = Show(vm);
        var notice = view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "ConfigNotice");
        Assert.False(notice.IsEffectivelyVisible);

        vm.IsConfigOverride = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(notice.IsEffectivelyVisible);
        Assert.True(notice.TranslatePoint(default, view)!.Value.Y < Card(view, "NormalMovementCard").TranslatePoint(default, view)!.Value.Y);
        window.Close();
    }

    /// <summary>The point of one page: in the window the app opens with (1100 × 720), the choices and the facts of an
    /// ordinary tablet are all in view. The shell leaves this page 1052 × 498 of it.</summary>
    [AvaloniaFact]
    public void InTheDefaultWindow_NothingNeedsScrolling()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Connected(PenOutput.WinInkAbsoluteModePath, height: 205);
        vm.TabletFeatures = vm.TabletFeatures.Take(5).ToArray();
        var (window, view) = Show(vm, 1052);
        double height = ((Control)view.Content!).DesiredSize.Height;
        Assert.True(height <= 498, $"the page is {height:0} tall");
        window.Close();
    }

    [AvaloniaFact]
    public void ATabletThatIsNotConnected_KeepsItsChoices_AndAsksForTheTablet()
    {
        var (window, view) = Show(Vm(PenOutput.WinInkAbsoluteModePath));
        Assert.True(Card(view, "NormalMovementCard").IsEffectivelyVisible);
        Assert.True(view.FindControl<TextBlock>("ConnectHint")!.IsEffectivelyVisible);
        Assert.False(view.FindControl<StackPanel>("ActiveArea")!.IsEffectivelyVisible);
        window.Close();

        (window, view) = Show(Connected(PenOutput.WinInkAbsoluteModePath));
        Assert.False(view.FindControl<TextBlock>("ConnectHint")!.IsEffectivelyVisible);
        Assert.True(view.FindControl<StackPanel>("ActiveArea")!.IsEffectivelyVisible);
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
        string[] Values() => view.FindControl<ItemsControl>("AppsGetRows")!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => Grid.GetColumn(t) == 2).Select(t => t.Text!).ToArray();
        Assert.Equal("Yes", Values()[0]);

        PenButtonCardTests.Click(window, Card(view, "PressLikeMouseCard"));

        Assert.Equal(["No", "No", "No"], Values());
        Assert.Equal("Pen output is off because pressing like a mouse sends clicks only.", view.FindControl<TextBlock>("Status")!.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void BasicsIsTheFirstTab()
    {
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        var page = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(page);
        Assert.True(page.FindControl<RadioButton>("BasicsTab")!.IsChecked);

        window.Close();
    }

    /// <summary>The plugin and the driver are rows like the ones above them: the states line up, and one that is wrong is
    /// marked. On Windows Ink the Pen Pointer plugin follows, since rotation needs it, and is never marked.</summary>
    [AvaloniaFact]
    public void WhatTheMethodRestsOn_IsInRows_InLineWithTheOthers()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        vm.PcPenOutput = new PenOutputStatusViewModel(new object(), new object(),
            snapshot: () => new HealthSnapshot
            {
                WinInkInstalled = true, VMultiInstalled = false, PenPointerInstalled = false, PenPointerSupported = true,
            }, vmulti: () => null);
        var (window, view) = Show(vm);
        var rows = view.FindControl<ItemsControl>("SetupRows")!.GetVisualDescendants().OfType<TextBlock>().ToArray();

        Assert.Equal(["Windows Ink plugin", "Pen Pointer plugin", "VMulti driver"],
            rows.Where(t => Grid.GetColumn(t) == 0).Select(t => t.Text));
        var values = rows.Where(t => t.Name == "Value").ToArray();
        Assert.Equal(["Installed, in use", "Not installed", "Not installed"], values.Select(t => t.Text));
        Assert.Equal([false, false, true], rows.Where(t => t.Classes.Contains("warning")).Select(t => t.IsVisible));
        var pressure = view.FindControl<ItemsControl>("AppsGetRows")!.GetVisualDescendants().OfType<TextBlock>().First(t => Grid.GetColumn(t) == 2);
        Assert.Equal(pressure.TranslatePoint(default, view)!.Value.X, values[0].TranslatePoint(default, view)!.Value.X);
        window.Close();
    }
}
