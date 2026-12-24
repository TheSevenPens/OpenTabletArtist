using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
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

/// <summary>The tablet page's basics tab (#1127) as drawn: three choices under one heading, each a labelled dropdown that
/// opens to its cards, one lit in each; what the tablet is; the features apps receive as a result, and the plugins and
/// drivers that rests on.</summary>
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
            Name = "Wacom PTH-860",
            WidthMm = 311.5f,
            HeightMm = height,
            LpMm = 200,
            Lpi = 5080,
            MaxPressure = 8191,
            PenButtons = 2,
            ExpressKeys = 8,
            MouseButtons = 5,
            WheelCount = 1,
            StripCount = 2,
            HasTouch = true,
        };
        vm.TabletFacts = TabletAboutFacts.BuildFacts(info);
        vm.TabletFeatures = TabletAboutFacts.BuildFeatures(info, MeasurementUnits.Metric);
        vm.ActiveAreaFacts = TabletAboutFacts.BuildActiveAreaFacts(info, MeasurementUnits.Metric);
        vm.ShowActiveArea(info, MeasurementUnits.Metric);
        return vm;
    }

    /// <summary>The PC's pen output status, which the plugins and drivers rows come from.</summary>
    private static TabletDetailViewModel WithPcStatus(TabletDetailViewModel vm)
    {
        vm.PcPenOutput = new PenOutputStatusViewModel(new object(), new object(),
            snapshot: () => new HealthSnapshot
            {
                WinInkInstalled = true,
                VMultiInstalled = false,
                PenPointerInstalled = false,
                PenPointerSupported = true,
            }, vmulti: () => null);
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

    private static readonly string[] Pickers = ["MovementPicker", "PressingPicker", "PenOutputPicker"];

    private static ChoiceDropdown Picker(TabletBasicsView view, string name) => view.FindControl<ChoiceDropdown>(name)!;

    private static ChoiceDropdown PickerOf(TabletBasicsView view, string card) =>
        view.GetLogicalDescendants().OfType<ChoiceDropdown>().Single(d => d.Choices.Contains(Card(view, card)));

    /// <summary>As a person does it: click the dropdown, then the card in it. Returns whether the dropdown closed itself;
    /// one left open (a card that can't be picked) is closed after, so the next pick starts clean.</summary>
    private static bool Pick(Window window, TabletBasicsView view, string card)
    {
        var picker = PickerOf(view, card);
        PenButtonCardTests.Click(window, picker);
        Assert.True(picker.IsDropDownOpen);
        var target = Card(view, card);
        Assert.NotNull(TopLevel.GetTopLevel(target));
        var root = TopLevel.GetTopLevel(target)!;
        var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), root)!.Value;
        root.MouseDown(center, MouseButton.Left);
        root.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        bool closed = !picker.IsDropDownOpen;
        picker.IsDropDownOpen = false;
        Dispatcher.UIThread.RunJobs();
        return closed;
    }

    [AvaloniaTheory]
    [InlineData(1232)]
    [InlineData(752)]       // the smallest window
    public void TheThreeChoices_AreDropdowns_InTheirColumns_AndNothingIsCutOff(double width)
    {
        if (!OperatingSystem.IsWindows()) return;       // elsewhere only movement applies
        using var errors = BindingErrors.Capture();
        var vm = WithPcStatus(Connected(PenOutput.WinInkAbsoluteModePath));
        vm.IsConfigOverride = true;     // the notice too
        var (window, view) = Show(vm, width);
        errors.AssertNone(nameof(TabletBasicsView));

        Assert.All(Pickers, p => Assert.True(Picker(view, p).IsEffectivelyVisible));
        Assert.All(Cards, c => Assert.Null(TopLevel.GetTopLevel(Card(view, c))));      // not on screen until a dropdown opens
        // Three columns: what the tablet is; movement, pressing and pen output, one under another, with the plugins and
        // drivers they rest on under them; and the features.
        double X(string name) => view.FindControl<Control>(name)!.TranslatePoint(default, view)!.Value.X;
        double Y(string name) => view.FindControl<Control>(name)!.TranslatePoint(default, view)!.Value.Y;
        Assert.Equal(X("AboutTablet"), X("ActiveArea"));
        Assert.Equal(X("Movement"), X("Pressing"));
        Assert.Equal(X("Movement"), X("PenOutput"));
        Assert.Equal(X("Movement"), X("PluginsAndDrivers"));
        Assert.True(Y("PenOutput") < Y("PluginsAndDrivers"));
        Assert.True(X("AboutTablet") < X("Movement") && X("Movement") < X("AppsGet"));
        Assert.True(Y("AboutTablet") < Y("ActiveArea") && Y("Movement") < Y("Pressing") && Y("Pressing") < Y("PenOutput"));
        // Each label sits on its dropdown's left, and the three dropdowns line up at one width.
        Assert.All(Pickers, p => Assert.Equal(X("MovementPicker"), X(p)));
        Assert.All(Pickers, p => Assert.Equal(Picker(view, "MovementPicker").Bounds.Width, Picker(view, p).Bounds.Width));
        Assert.True(X("Movement") < X("MovementPicker"));
        foreach (var text in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"cut off: {text.Text}");
        // Bounds say nothing about a neighbour drawn over it, so each section must end inside its third.
        foreach (var name in new[] { "AboutTablet", "ActiveArea", "Movement", "Pressing", "PenOutput", "AppsGet", "PluginsAndDrivers" })
        {
            var column = view.FindControl<Control>(name)!;
            foreach (var part in column.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
                Assert.True(part.TranslatePoint(new Point(part.Bounds.Width, 0), column)!.Value.X <= column.Bounds.Width + 1,
                    $"{name} runs over: {part} {(part as TextBlock)?.Text}");
        }
        // Open, each shows its two cards in full, in a list at least as wide as the closed box and wide enough that the
        // cards read easily: no bullet wraps, and no wrapped line leaves one word on a line of its own.
        var listWidths = new System.Collections.Generic.HashSet<double>();
        foreach (var name in Pickers)
        {
            var picker = Picker(view, name);
            picker.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            Assert.All(picker.Choices, c =>
            {
                Assert.True(c.IsEffectivelyVisible);
                // At least as wide as the closed box, less the panel's padding and border.
                Assert.True(c.Bounds.Width >= picker.Bounds.Width - 24, $"{name}: narrower than its box");
                foreach (var text in c.GetVisualDescendants().OfType<TextBlock>())
                {
                    Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"cut off: {text.Text}");
                    var lines = text.TextLayout.TextLines;
                    if (text.Text is not { } t || lines.Count < 2) continue;
                    Assert.False(text.FindAncestorOfType<ItemsControl>() != null, $"a bullet wraps: {t}");
                    var last = t.Substring(lines[^1].FirstTextSourceIndex).Trim();
                    Assert.True(last.Contains(' '), $"one word on its own line: {t}");
                }
            });
            listWidths.Add(picker.Choices[0].Bounds.Width);
            picker.IsDropDownOpen = false;
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Single(listWidths);      // the three lists open to one width
        window.Close();
    }

    /// <summary>The middle column has one heading; each dropdown under it has a label on the same row, to its left. Under
    /// them are the plugins and drivers, and the right column is headed "features".</summary>
    [AvaloniaFact]
    public void TheChoicesShareOneHeading_AndEachHasALabel()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Show(WithPcStatus(Connected(PenOutput.WinInkAbsoluteModePath)));
        string[] Headings(string panel) => view.FindControl<StackPanel>(panel)!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains("section") && t.IsEffectivelyVisible).Select(t => t.Text!).ToArray();

        Assert.Equal(["configuration", "plugins and drivers"], Headings("Configuration"));
        Assert.Equal(["features"], Headings("AppsGet"));
        Assert.Equal(["plugins and drivers"], Headings("PluginsAndDrivers"));
        foreach (var (label, picker) in new[] { ("MovementLabel", "MovementPicker"), ("PressingLabel", "PressingPicker"), ("PenOutputLabel", "PenOutputPicker") })
        {
            var text = view.FindControl<TextBlock>(label)!;
            Assert.True(text.IsEffectivelyVisible);
            var p = Picker(view, picker);
            var at = text.TranslatePoint(new Point(text.Bounds.Width, text.Bounds.Height / 2), view)!.Value;
            var box = p.TranslatePoint(default, view)!.Value;
            Assert.True(at.X < box.X, $"{label} isn't left of its dropdown");
            Assert.InRange(at.Y, box.Y, box.Y + p.Bounds.Height);     // on the dropdown's row
        }
        Assert.Equal(["Movement", "Pressing", "Pen output"],
            new[] { "MovementLabel", "PressingLabel", "PenOutputLabel" }.Select(n => view.FindControl<TextBlock>(n)!.Text));
        window.Close();
    }

    /// <summary>Each pen output card lists the same facts as bullets under its line (VMulti, movement, rotation), so the
    /// two compare at a glance.</summary>
    [AvaloniaFact]
    public void ThePenOutputCards_ListTheirFacts()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Show(Vm(PenOutput.WinInkAbsoluteModePath));
        var picker = Picker(view, "PenOutputPicker");
        picker.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        string[] Texts(string card) => Card(view, card).GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text!).ToArray();

        Assert.Equal(["Windows Pen Pointer", "The new method.", "\u2022", "Requires VMulti: No",
            "\u2022", "Movement: Normal only", "\u2022", "Rotation: Yes"], Texts("PenPointerCard"));
        Assert.Equal(["Windows Ink (VMulti)", "The proven method.", "\u2022", "Requires VMulti: Yes",
            "\u2022", "Movement: Normal and Mouse-like", "\u2022", "Rotation: No"], Texts("WindowsInkCard"));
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
        Assert.True(notice.TranslatePoint(default, view)!.Value.Y < Picker(view, "MovementPicker").TranslatePoint(default, view)!.Value.Y);
        window.Close();
    }

    /// <summary>The point of one page: in the window the app opens with (1100 × 720), the choices and the facts of an
    /// ordinary tablet are all in view. The shell leaves this page 1052 × 498 of it.</summary>
    [AvaloniaFact]
    public void InTheDefaultWindow_NothingNeedsScrolling()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = WithPcStatus(Connected(PenOutput.WinInkAbsoluteModePath, height: 205));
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
        Assert.True(Picker(view, "MovementPicker").IsEffectivelyVisible);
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

        Assert.True(Pick(window, view, "MouseLikeMovementCard"));

        Assert.False(vm.IsAbsoluteMode);
        Assert.Equal(["MouseLikeMovementCard", "PressNormallyCard", "WindowsInkCard"], Lit(view));
        Assert.False(Card(view, "PenPointerCard").IsEffectivelyEnabled);
        window.Close();
    }

    /// <summary>Closed, each dropdown names the lit choice, and follows it when it changes.</summary>
    [AvaloniaFact]
    public void ClosedADropdownNamesTheChoice_AndEscapeClosesIt()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        var (window, view) = Show(vm);
        string[] Shown() => Pickers.Select(p => Picker(view, p).GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.IsEffectivelyVisible).Text!).ToArray();
        Assert.Equal(["Normal (Absolute)", "Normal (Pressure)", "Windows Ink (VMulti)"], Shown());

        vm.SelectMovementCommand.Execute("relative");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Mouse-like (Relative)", Shown()[0]);

        var picker = Picker(view, "PressingPicker");
        PenButtonCardTests.Click(window, picker);
        Assert.True(picker.IsDropDownOpen);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(picker.IsDropDownOpen);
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

        Assert.False(Pick(window, view, "WindowsInkCard"));     // dimmed, so the dropdown stays open
        Assert.True(Pick(window, view, "PressLikeMouseCard"));  // already lit

        Assert.Equal(["NormalMovementCard", "PressLikeMouseCard"], Lit(view));
        window.Close();
    }

    [AvaloniaFact]
    public void TheResult_FollowsTheChoices()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Vm(PenOutput.WinInkAbsoluteModePath);
        var (window, view) = Show(vm);
        string[] Values() => view.FindControl<ItemsControl>("AppsGetRows")!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => Grid.GetColumn(t) == 2).Select(t => t.Text!).ToArray();
        Assert.Equal("Yes", Values()[0]);

        WithPcStatus(vm);       // a PC where Windows Ink isn't set up: no matter once the tablet is on no method
        Pick(window, view, "PressLikeMouseCard");

        Assert.Equal(["No", "None", "No", "No", "No", "Mouse clicks only", "Yes", "Yes"], Values());
        var status = view.FindControl<TextBlock>("Status")!;
        Assert.Equal("Pen output is off because Pressing is set to Mouse-like (Click).", status.Text);
        // Beside the choice it explains, not among the features.
        Assert.Contains(status, view.FindControl<StackPanel>("Configuration")!.GetVisualDescendants());
        // With no method lit, the closed dropdown says so; blank, it looked like it had failed to draw.
        Assert.Equal("Off", Picker(view, "PenOutputPicker").SelectedTitle);
        // No method, but the section stays, with nothing in use: gone, it looked like something had broken.
        Assert.True(view.FindControl<StackPanel>("PluginsAndDrivers")!.IsEffectivelyVisible);
        var setup = view.FindControl<ItemsControl>("SetupRows")!.GetVisualDescendants().OfType<TextBlock>().ToArray();
        Assert.Equal(["Installed, not in use", "Not installed", "Not installed"],
            setup.Where(t => t.Name == "Value").Select(t => t.Text!).ToArray());
        Assert.DoesNotContain(setup, t => t.Classes.Contains("warning") && t.IsEffectivelyVisible);     // it needs none of them

        Pick(window, view, "MouseLikeMovementCard");

        Assert.Equal("No (needs Normal movement)", Values()[^1]);       // the display mapping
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

    /// <summary>The plugin and the driver are rows under the configuration: their states line up, and one that is wrong is
    /// marked. On Windows Ink the Pen Pointer plugin follows, since rotation needs it, and is never marked.</summary>
    [AvaloniaFact]
    public void WhatTheMethodRestsOn_IsInRows_InLineWithTheOthers()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Show(WithPcStatus(Vm(PenOutput.WinInkAbsoluteModePath)));
        Assert.True(view.FindControl<StackPanel>("PluginsAndDrivers")!.IsEffectivelyVisible);
        var rows = view.FindControl<ItemsControl>("SetupRows")!.GetVisualDescendants().OfType<TextBlock>().ToArray();

        Assert.Equal(["Windows Ink plugin", "Pen Pointer plugin", "VMulti driver"],
            rows.Where(t => Grid.GetColumn(t) == 0).Select(t => t.Text));
        var values = rows.Where(t => t.Name == "Value").ToArray();
        Assert.Equal(["Installed, in use", "Not installed", "Not installed"], values.Select(t => t.Text));
        Assert.Equal([false, false, true], rows.Where(t => t.Classes.Contains("warning")).Select(t => t.IsVisible));
        // Every row starts its state at one place: the mark where there is one, otherwise the state itself.
        var starts = rows.Where(t => Grid.GetColumn(t) > 0 && t.IsVisible).GroupBy(t => t.Parent)
            .Select(g => g.Min(t => t.TranslatePoint(default, view)!.Value.X));
        Assert.Single(starts.Distinct());
        window.Close();
    }
}
