using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Domain.Health;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The pen page as three tabs, basics · pressure · buttons: what each one holds, that buttons is last and goes
/// away on a pen with no barrel buttons, that the pressure switch and the tilt choice are greyed out (with the
/// reason) while the pen presses like a mouse, and that the tip card says "Disabled". Bindings are checked
/// on every tab, since a tab's content only shows once it is selected.
/// </summary>
public class PenTabsTests
{
    private const string WinInkAbsolute = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";
    private const string PenPointer = OtdHealth.PenOutput.PenPointerModePath;
    private const string NativeAbsolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";

    private static TabletDetailViewModel Vm(string outputMode, int penButtons = 3, bool tipBound = true)
    {
        var profile = new Profile { Tablet = "Test Tablet", OutputMode = new PluginSettingStore(outputMode) { Path = outputMode } };
        profile.BindingSettings.TipButton = tipBound ? PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.Tip) : null!;
        profile.BindingSettings.EraserButton = PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.Eraser);
        profile.BindingSettings.PenButtons = new PluginSettingStoreCollection();
        for (int i = 1; i <= penButtons; i++)
            profile.BindingSettings.PenButtons.Add(PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.PenButton, i));
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        return new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
    }

    private static (Window Window, PenDetailView View) Page(TabletDetailViewModel vm)
    {
        var view = new PenDetailView { DataContext = vm };
        return (HarnessTests.Show(view), view);
    }

    private static void Select(PenDetailView view, string tab)
    {
        view.FindControl<RadioButton>(tab)!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }

    private static IEnumerable<T> Visible<T>(Control c) where T : Control =>
        c.GetVisualDescendants().OfType<T>().Where(x => x.IsEffectivelyVisible);

    private static string?[] TabNames(PenDetailView view) =>
        view.VisibleTabButtons().Select(r => r.Content as string).ToArray();

    // ── The tabs ───────────────────────────────────────────────────

    [AvaloniaFact]
    public void TheTabs_AreBasicsPressureOrientationButtons_InThatOrder_OpeningOnBasics()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Assert.Equal(new[] { "basics", "pressure", "orientation", "buttons" }, TabNames(view));
        Assert.True(view.FindControl<RadioButton>("MovementTab")!.IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public void APenWithNoBarrelButtons_HasNoButtonsTab()
    {
        var (window, view) = Page(Vm(WinInkAbsolute, penButtons: 0));

        Assert.Equal(new[] { "basics", "pressure", "orientation" }, TabNames(view));
        window.Close();
    }

    [AvaloniaFact]
    public void Basics_HoldsTheTipAndEraser_NotTheButtons()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Assert.Equal(2, Visible<PenSwitchCard>(view).Count());   // the tip's and the eraser's
        Assert.Empty(Visible<PenButtonCard>(view));
        var headings = Visible<TextBlock>(view).Where(t => t.Classes.Contains("section")).Select(t => t.Text).ToList();
        Assert.Contains("tip", headings);
        Assert.Contains("eraser", headings);
        Assert.DoesNotContain("tip and eraser", headings);      // two sections now, one for each
        Assert.Contains("movement", headings);
        Assert.DoesNotContain("tilt", headings);                // tilt is on the orientation tab
        Assert.DoesNotContain("pen input", headings);
        if (OperatingSystem.IsWindows()) Assert.Contains("pressing", headings);
        window.Close();
    }

    // ── The tip and the eraser, a section each ─────────────────────

    private static double Top(PenDetailView view, Visual control) => control.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.Y;

    private static TextBlock Heading(PenDetailView view, string text) =>
        Visible<TextBlock>(view).Single(t => t.Classes.Contains("section") && t.Text == text);

    private static PenSwitchCard Card(PenDetailView view, string label) =>
        Visible<PenSwitchCard>(view).Single(c => ((PenSwitchRowViewModel)c.DataContext!).SectionLabel == label);

    [AvaloniaFact]
    public void TheTipSection_IsOneCard_OfDefaultActionAndDisabled_WithNoSeparateSwitch()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        var tip = Card(view, "PEN TIP");

        Assert.True(Top(view, Heading(view, "tip")) < Top(view, tip), "the tip card is under the tip heading");
        Assert.Equal(new[] { "Default action", "Disabled" }, PenButtonCardTests.Segments(tip).Keys.ToArray());
        Assert.Equal(new[] { "Default action" }, PenButtonCardTests.Lit(tip));
        Assert.DoesNotContain(Visible<ToggleSetting>(view), t => t.Label == "Disable pen tip");
        window.Close();
    }

    private static double Left(PenDetailView view, Visual control) => control.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.X;

    [AvaloniaFact]
    public void TheTipAndEraserChoices_StartAtTheLeftEdgeOfTheirHeadings()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        foreach (var (heading, label) in new[] { ("tip", "PEN TIP"), ("eraser", "ERASER") })
        {
            var bar = PenButtonCardTests.Segments(Card(view, label))["Default action"];
            Assert.Equal(Left(view, Heading(view, heading)), Left(view, bar), 1);
        }
        window.Close();
    }

    // The Enabled | Disabled and Default action | Disabled bars say what they do by their names: nothing is
    // written under them, apart from the notice for a setting made elsewhere.
    private static readonly string[] Captions =
    {
        "Draws", "Erases", "Does nothing", "Sent to apps", "Not sent",
        "Touching the tablet with the pen draws.", "Touching the tablet with the eraser end erases.",
        "Apps receive the angle the pen is held at.", "Apps receive no tilt from this tablet.",
        "Apps receive how hard you press.", "Strokes are flat, with no pressure.",
    };

    [AvaloniaTheory]
    [InlineData("MovementTab", false)]
    [InlineData("DynamicsTab", false)]
    [InlineData("OrientationTab", false)]
    [InlineData("MovementTab", true)]
    [InlineData("DynamicsTab", true)]
    [InlineData("OrientationTab", true)]
    public void TheBars_HaveNoCaptionUnderThem_WhicheverChoiceIsLit(string tab, bool disabled)
    {
        var vm = Vm(WinInkAbsolute, tipBound: !disabled);
        if (disabled) { vm.DisableTilt = true; vm.DisablePressure = true; }
        var (window, view) = Page(vm);
        Select(view, tab);

        Assert.DoesNotContain(Visible<TextBlock>(view), t => Captions.Contains(t.Text));
        window.Close();
    }

    [AvaloniaFact]
    public void TheTiltChoice_StartsAtTheLeftEdgeOfItsHeading()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        var bar = TiltSegments(view)["Enabled"];

        Assert.Equal(Left(view, Heading(view, "tilt")), Left(view, bar), 1);
        window.Close();
    }

    [AvaloniaFact]
    public void Basics_PutsTipAndEraserSideBySide_ThenMovementAndPressingUnderneath()
    {
        var view = new PenDetailView { DataContext = Vm(WinInkAbsolute) };
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        window.Show();
        window.Measure(new Size(1000, 700));
        window.Arrange(new Rect(0, 0, 1000, 700));
        Dispatcher.UIThread.RunJobs();

        double Left(Visual c) => c.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.X;

        double tip = Left(Heading(view, "tip"));
        double movement = Left(Heading(view, "movement"));
        double eraser = Left(Heading(view, "eraser"));

        Assert.True(tip < eraser, "the eraser is the second column, right of the tip");
        Assert.Equal(Top(view, Heading(view, "tip")), Top(view, Heading(view, "eraser")), 1);
        Assert.Equal(tip, movement, 1);
        Assert.True(Top(view, Heading(view, "movement")) > Top(view, Card(view, "PEN TIP")),
            "movement is under the tip and eraser, not beside them");
        if (OperatingSystem.IsWindows())
        {
            Assert.True(Left(Heading(view, "pressing")) > movement, "pressing is beside movement");
            Assert.Equal(Top(view, Heading(view, "movement")), Top(view, Heading(view, "pressing")), 1);
        }
        window.Close();
    }

    /// <summary>The pen picture of the buttons tab, with a line from each end of the pen to the column that sets
    /// it: the nib's to the tip, the eraser's to the eraser. Each line ends above its column's heading.</summary>
    [AvaloniaFact]
    public void Basics_DrawsThePen_WithALineFromEachEndToItsColumn()
    {
        var view = new PenDetailView { DataContext = Vm(WinInkAbsolute) };
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        window.Show();
        window.Measure(new Size(1000, 700));
        window.Arrange(new Rect(0, 0, 1000, 700));
        Dispatcher.UIThread.RunJobs();

        var diagram = Visible<PenButtonsDiagram>(view).Single();
        Assert.True(diagram.PointAtEnds);
        Assert.Equal(0, diagram.ButtonCount);
        Assert.True(diagram.ShowConnectors, "at this width the columns sit side by side, so the lines are drawn");

        var lines = PenDiagramGeometry.EndConnectors(diagram.Bounds.Width, diagram.CardGap);
        double origin = diagram.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.X;
        foreach (var (line, heading, inset) in new[]
                 {
                     (lines[0], "tip", PenDiagramGeometry.TipPoint.X),
                     (lines[1], "eraser", PenDiagramGeometry.EndHeadingInset),
                 })
        {
            double headingLeft = Left(view, Heading(view, heading));
            Assert.Equal(headingLeft + inset, origin + line.Points[^1].X, 1);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void TheEraserSection_IsOneCard_OfDefaultActionAndDisabled()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        var eraser = Card(view, "ERASER");

        Assert.Equal(new[] { "Default action", "Disabled" }, PenButtonCardTests.Segments(eraser).Keys.ToArray());
        Assert.Equal(new[] { "Default action" }, PenButtonCardTests.Lit(eraser));
        window.Close();
    }

    [AvaloniaFact]
    public void ChoosingDisabledOnTheEraser_DisablesIt_AndLeavesTheTipAlone()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);

        PenButtonCardTests.Click(window, PenButtonCardTests.Segments(Card(view, "ERASER"))["Disabled"]);

        Assert.True(vm.PenEraserRow!.IsDisabled);
        Assert.True(vm.PenTipRow!.IsRecommended);
        Assert.Equal(new[] { "Disabled" }, PenButtonCardTests.Lit(Card(view, "ERASER")));

        PenButtonCardTests.Click(window, PenButtonCardTests.Segments(Card(view, "ERASER"))["Default action"]);

        Assert.True(vm.PenEraserRow!.IsRecommended);
        window.Close();
    }

    [AvaloniaFact]
    public void TheEraserSection_HoldsTheEraserCard_UnderItsHeading()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Assert.True(Top(view, Heading(view, "eraser")) < Top(view, Card(view, "ERASER")));
        window.Close();
    }

    [AvaloniaFact]
    public void ChoosingDisabled_DisablesTheTip_AndDefaultActionPutsItBack()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        var tip = Card(view, "PEN TIP");

        PenButtonCardTests.Click(window, PenButtonCardTests.Segments(tip)["Disabled"]);

        Assert.True(vm.PenTipRow!.IsDisabled);
        Assert.Equal(new[] { "Disabled" }, PenButtonCardTests.Lit(Card(view, "PEN TIP")));

        PenButtonCardTests.Click(window, PenButtonCardTests.Segments(Card(view, "PEN TIP"))["Default action"]);

        Assert.True(vm.PenTipRow!.IsRecommended);
        Assert.Equal(new[] { "Default action" }, PenButtonCardTests.Lit(Card(view, "PEN TIP")));
        window.Close();
    }

    [AvaloniaFact]
    public void Buttons_HoldsTheBarrelButtonsAndDiagram_NotTheTipOrEraser()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Select(view, "ButtonsTab");

        Assert.Equal(3, Visible<PenButtonCard>(view).Count());
        Assert.Empty(Visible<PenSwitchCard>(view));
        Assert.NotEmpty(Visible<PenButtonsDiagram>(view));          // the pen picture
        Assert.DoesNotContain(Visible<TextBlock>(view), t => t.Text == "movement");
        window.Close();
    }

    [AvaloniaFact]
    public void TheButtonCards_RunOneTwoThree_FromTheTip()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));
        Select(view, "ButtonsTab");

        // Reading order, so it holds whether the cards sit side by side or stack at this width.
        var labels = Visible<PenButtonCard>(view)
            .Select(c => (Card: c, At: c.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value))
            .OrderBy(x => x.At.Y).ThenBy(x => x.At.X)
            .Select(x => ((PenButtonRowViewModel)x.Card.DataContext!).SectionLabel)
            .ToArray();

        Assert.Equal(new[] { "BUTTON 1", "BUTTON 2", "BUTTON 3" }, labels);
        window.Close();
    }

    [AvaloniaFact]
    public void LosingTheButtons_WhileOnTheButtonsTab_FallsBackToBasics()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        Select(view, "ButtonsTab");
        Assert.True(view.FindControl<RadioButton>("ButtonsTab")!.IsChecked);

        // As if the page switched to a pen with no barrel buttons while this tab was open.
        vm.PenButton1Row = null;
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.FindControl<RadioButton>("ButtonsTab")!.IsVisible);
        Assert.True(view.FindControl<RadioButton>("MovementTab")!.IsChecked);
        Assert.NotEmpty(Visible<PenSwitchCard>(view));                 // basics' content is showing
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("MovementTab")]
    [InlineData("DynamicsTab")]
    [InlineData("OrientationTab")]
    [InlineData("ButtonsTab")]
    public void EveryTab_BindsAgainstItsViewModel(string tab)
    {
        var vm = Vm(WinInkAbsolute);

        using var errors = BindingErrors.Capture();
        var (window, view) = Page(vm);
        Select(view, tab);

        errors.AssertNone($"{nameof(PenDetailView)}.{tab}");
        window.Close();
    }

    // ── A pen that presses like a mouse ────────────────────────────

    private static ToggleSetting Toggle(PenDetailView view, string label) =>
        view.GetVisualDescendants().OfType<ToggleSetting>().Single(t => t.Label == label);

    // The orientation tab's two Enabled / Disabled bars.
    private static Dictionary<string, RadioButton> TiltSegments(PenDetailView view)
    {
        Select(view, "OrientationTab");
        return view.FindControl<StackPanel>("TiltChoice")!.GetVisualDescendants().OfType<RadioButton>()
            .ToDictionary(r => (string)r.Content!);
    }

    [AvaloniaFact]
    public void PressesLikeAMouse_GreysOutTilt_AndSaysWhy()
    {
        if (!OperatingSystem.IsWindows()) return; // "presses like a mouse" is the Windows-only plain output
        var (window, view) = Page(Vm(NativeAbsolute));

        Assert.All(PenButtonCardTests.Segments(Card(view, "PEN TIP")).Values,
            r => Assert.True(r.IsEffectivelyEnabled));                          // the tip still works as a button
        Assert.All(TiltSegments(view).Values, r => Assert.False(r.IsEffectivelyEnabled));
        Assert.Contains(Visible<TextBlock>(view), t => t.Text == "Tilt is off while the pen presses like a mouse.");
        window.Close();
    }

    [AvaloniaFact]
    public void TheTiltChoice_IsOneBar_OfEnabledAndDisabled_OpeningOnEnabled()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        var segments = TiltSegments(view);

        Assert.Equal(new[] { "Enabled", "Disabled" }, segments.Keys.ToArray());
        Assert.Equal(new[] { "Enabled" }, segments.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray());
        Assert.Contains(Visible<TextBlock>(view), t => t.Text == "tilt");
        Assert.DoesNotContain(Visible<ToggleSetting>(view), t => t.Label == "Disable tilt");
        window.Close();
    }

    private static Dictionary<string, RadioButton> RotationSegments(PenDetailView view)
    {
        Select(view, "OrientationTab");
        return view.FindControl<StackPanel>("RotationChoice")!.GetVisualDescendants().OfType<RadioButton>()
            .ToDictionary(r => (string)r.Content!);
    }

    [AvaloniaFact]
    public void ChoosingDisabledForRotation_DisablesOnlyRotation_AndEnabledPutsItBack()
    {
        var profile = new Profile { Tablet = "Test Tablet", OutputMode = new PluginSettingStore(PenPointer) { Path = PenPointer } };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        var vm = new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        var (window, view) = Page(vm);
        string[] Lit() => RotationSegments(view).Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray();
        Assert.Equal(new[] { "Enabled" }, Lit());

        PenButtonCardTests.Click(window, RotationSegments(view)["Disabled"]);
        Assert.True(profile.BindingSettings.DisableRotation);
        Assert.False(profile.BindingSettings.DisableTilt);
        Assert.Equal(new[] { "Disabled" }, Lit());

        PenButtonCardTests.Click(window, RotationSegments(view)["Enabled"]);
        Assert.False(profile.BindingSettings.DisableRotation);
        Assert.Equal(new[] { "Enabled" }, Lit());
        window.Close();
    }

    [AvaloniaFact]
    public void ASavedDisabledRotation_LoadsAsDisabled()
    {
        var profile = new Profile { Tablet = "Test Tablet", OutputMode = new PluginSettingStore(PenPointer) { Path = PenPointer } };
        profile.BindingSettings.DisableRotation = true;
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        var (window, view) = Page(new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live)));

        Assert.True(RotationSegments(view)["Disabled"].IsChecked);
        window.Close();
    }

    /// <summary>The Windows Ink plugin has no rotation handler, so the choice would change nothing there.</summary>
    [AvaloniaTheory]
    [InlineData(PenPointer, true)]
    [InlineData(WinInkAbsolute, false)]
    [InlineData(NativeAbsolute, false)]
    public void TheRotationChoice_IsLiveOnlyWhereTheOutputSendsRotation(string mode, bool live)
    {
        if (!OperatingSystem.IsWindows()) return;
        var vm = Vm(mode);
        var (window, view) = Page(vm);

        Assert.All(RotationSegments(view).Values, r => Assert.Equal(live, r.IsEffectivelyEnabled));
        Assert.Equal(!live, Visible<TextBlock>(view).Any(t => t.Text == vm.RotationNote && t.Text != ""));
        window.Close();
    }

    [AvaloniaFact]
    public void TheOrientationTab_ShowsThePenIn3D_FollowingItsTiltAndRotation()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        Select(view, "OrientationTab");
        var pen = Visible<PenPoseDiagram>(view).Single();
        Assert.False(pen.HasPen);
        Assert.Equal("Bring the pen near the tablet", pen.Prompt);

        vm.OnPenSample(new PenSample(0.5, 0.5, 0, 0, 0, 0, 30, 135, false, HasTilt: true, HasTwist: true));
        Dispatcher.UIThread.RunJobs();

        Assert.True(pen.HasPen);
        Assert.Equal(135, pen.Rotation);
        Assert.Equal(90, pen.Azimuth!.Value, 0.001);
        Assert.Equal(60, pen.Altitude!.Value, 0.001);
        var glyphs = Visible<PenAngleGlyph>(view).ToDictionary(g => g.Kind, g => g.Angle);
        Assert.Equal(135, glyphs[PenAngleKind.Rotation]);
        Assert.Equal(pen.Azimuth, glyphs[PenAngleKind.Azimuth]);
        Assert.Equal(pen.Altitude, glyphs[PenAngleKind.Altitude]);
        foreach (var number in new[] { "135°", "90°", "60°" })
            Assert.Contains(Visible<TextBlock>(view), t => t.Text == number);
        var quarter = PenAngleGlyph.OnDial(new Avalonia.Point(0, 0), 10, 90);   // a quarter turn points down
        Assert.Equal(0, quarter.X, 0.001);
        Assert.Equal(10, quarter.Y, 0.001);
        window.Close();
    }

    [AvaloniaFact]
    public void APenWithNoTiltOrRotation_IsNotDrawn_AndThePromptSaysWhy()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        Select(view, "OrientationTab");

        vm.OnPenSample(new PenSample(0.5, 0.5, 0, 0, 0, 0, 0, 0, false));
        Dispatcher.UIThread.RunJobs();

        var pen = Visible<PenPoseDiagram>(view).Single();
        Assert.False(pen.HasPen);
        Assert.Equal("This pen reports no tilt or rotation", pen.Prompt);
        window.Close();
    }

    /// <summary>Every pose a tablet can report stays inside the picture, or within the little it may run past the top:
    /// the top of the pen and all of the ring. An upright pen stays inside.</summary>
    [AvaloniaFact]
    public void ThePenPicture_HoldsThePenAtEveryLean()
    {
        var room = new Avalonia.Rect(0, -PenPoseDiagram.Overshoot, PenPoseDiagram.NaturalWidth,
            PenPoseDiagram.NaturalHeight + PenPoseDiagram.Overshoot);
        Assert.InRange(PenPoseDiagram.Project(new PenPose(0, 90).At(PenPoseDiagram.PenLength, 270, PenPoseDiagram.TopRadius)).Y, 0, 8);
        for (int azimuth = 0; azimuth < 360; azimuth += 15)
            for (int altitude = 20; altitude <= 90; altitude += 5)
            {
                var pose = new PenPose(azimuth, altitude);
                for (int d = 0; d < 360; d += 30)
                {
                    var top = PenPoseDiagram.Project(pose.At(PenPoseDiagram.PenLength, d, PenPoseDiagram.TopRadius));
                    var ring = PenPoseDiagram.Project(pose.At(PenPoseDiagram.RingAt, d, PenPoseDiagram.RingRadius));
                    Assert.True(room.Contains(top) && room.Contains(ring), $"{azimuth}/{altitude}/{d}: {top} {ring}");
                }
            }
    }

    [AvaloniaFact]
    public void TheTiltChoice_IsAboveTheRotationChoice_AndThePictureFillsTheRestOfThePage()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));
        Select(view, "OrientationTab");
        view.UpdateLayout();

        var pen = Visible<PenPoseDiagram>(view).Single();
        var charts = Visible<PenAngleGlyph>(view).ToList();
        Assert.True(Top(view, Heading(view, "tilt")) < Top(view, Heading(view, "rotation")));
        Assert.DoesNotContain(Visible<TextBlock>(view), t => t.Text == "barrel rotation");
        Assert.Equal(new[] { PenAngleKind.Azimuth, PenAngleKind.Altitude, PenAngleKind.Rotation }, charts.Select(g => g.Kind));
        Assert.All(charts, g => Assert.True(Top(view, g) >= Top(view, pen) + pen.Bounds.Height));
        // The charts are drawn smaller on a narrow page, so find the bottom edge where it lands, not from their height.
        double Bottom(Visual g) => g.TranslatePoint(new Avalonia.Point(0, g.Bounds.Height), view)!.Value.Y;
        Assert.All(charts, g => Assert.InRange(Bottom(g), Top(view, g) + 1, view.Bounds.Height));

        var bar = view.FindControl<PressureLevelBar>("RawPressureBar")!;
        Assert.All(charts, g => Assert.True(Bottom(g) <= Top(view, bar), "the pressure bar is under the charts"));
        Assert.InRange(Bottom(bar), Top(view, bar) + 1, view.Bounds.Height);

        // It grows with the window until one side of it runs out of room.
        double before = pen.Bounds.Width;
        window.Width += 400;
        window.Height += 300;
        Dispatcher.UIThread.RunJobs();
        Assert.True(pen.Bounds.Width > before * 1.2, $"{before} -> {pen.Bounds.Width}");
        window.Close();
    }

    /// <summary>The pressure tab's bar with the raw reading alone, and a dash while the pen is up.</summary>
    [AvaloniaFact]
    public void TheOrientationTab_ShowsTheRawPressureOnly()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        Select(view, "OrientationTab");
        var bar = view.FindControl<PressureLevelBar>("RawPressureBar")!;
        Assert.Null(bar.Raw);
        Assert.Contains(Visible<TextBlock>(view), t => t.Text == vm.LiveInputText);

        vm.OnPenSample(new PenSample(0.5, 0.5, 0, 0, Pressure: 0.25, 0, 0, 0, IsDown: true));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0.25, bar.Raw);
        Assert.False(bar.ShowProcessed);
        Assert.Contains(Visible<TextBlock>(view), t => t.Text == vm.LiveInputText && t.Text != "—");
        window.Close();
    }

    /// <summary>Each chart is matched to its arc in the picture by colour, so the two must agree and no two angles
    /// may share one, in every skin.</summary>
    [AvaloniaFact]
    public void EachAngle_HasAColourOfItsOwn_TheSameInThePictureAndItsChart()
    {
        var skins = new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark,
            Services.ThemeService.AnimeVariant, Services.ThemeService.DarkSakuraVariant, Services.ThemeService.CustomVariant };
        var (window, view) = Page(Vm(WinInkAbsolute));
        Select(view, "OrientationTab");
        foreach (var skin in skins)
        {
            window.RequestedThemeVariant = skin;
            Dispatcher.UIThread.RunJobs();

            static Avalonia.Media.Color Of(Avalonia.Media.IBrush? b) => Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(b).Color;
            var pen = Visible<PenPoseDiagram>(view).Single();
            var charts = Visible<PenAngleGlyph>(view).ToDictionary(g => g.Kind, g => Of(g.ArcBrush));
            Assert.Equal(Of(pen.AzimuthBrush), charts[PenAngleKind.Azimuth]);
            Assert.Equal(Of(pen.AltitudeBrush), charts[PenAngleKind.Altitude]);
            Assert.Equal(Of(pen.RotationBrush), charts[PenAngleKind.Rotation]);
            Assert.Equal(3, charts.Values.Distinct().Count());
        }
        window.Close();
    }

    [AvaloniaFact]
    public void ThePenPicture_IsNotOnBasics()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Assert.Empty(Visible<PenPoseDiagram>(view));
        window.Close();
    }

    [AvaloniaFact]
    public void ChoosingDisabledForTilt_DisablesOnlyTilt_AndEnabledPutsItBack()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);

        PenButtonCardTests.Click(window, TiltSegments(view)["Disabled"]);

        Assert.True(vm.DisableTilt);
        Assert.False(vm.DisableRotation);
        Assert.Equal(new[] { "Disabled" }, TiltSegments(view).Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray());

        PenButtonCardTests.Click(window, TiltSegments(view)["Enabled"]);

        Assert.False(vm.DisableTilt);
        Assert.Equal(new[] { "Enabled" }, TiltSegments(view).Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray());
        window.Close();
    }

    // The pressure tab's Enabled / Disabled bar. Only that tab is showing when these are read.
    private static Dictionary<string, RadioButton> PressureSegments(PenDetailView view)
    {
        Select(view, "DynamicsTab");
        view.UpdateLayout();
        return Visible<RadioButton>(view).Where(r => r.Classes.Contains("segment"))
            .ToDictionary(r => (string)r.Content!);
    }

    [AvaloniaFact]
    public void OnThePressureTab_ThePressureBarIsGreyedOut_WithTheReasonRightUnderIt()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Page(Vm(NativeAbsolute));

        var bar = PressureSegments(view)["Enabled"];
        var reason = Visible<TextBlock>(view).Single(t => t.Text == "The pen is set to press like a mouse, so this curve has no effect right now.");

        Assert.All(PressureSegments(view).Values, r => Assert.False(r.IsEffectivelyEnabled));
        Assert.True(Top(view, bar) < Top(view, reason));
        window.Close();
    }

    [AvaloniaFact]
    public void ThePressureTab_IsOneBar_OfEnabledAndDisabled_OpeningOnEnabled()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        var segments = PressureSegments(view);

        Assert.Equal(new[] { "Enabled", "Disabled" }, segments.Keys.ToArray());
        Assert.Equal(new[] { "Enabled" }, segments.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray());
        Assert.DoesNotContain(Visible<ToggleSetting>(view), t => t.Label == "Disable pressure sensitivity");
        window.Close();
    }

    [AvaloniaFact]
    public void UnderWindowsInk_PressureAndTiltAreLive_WithNoNote()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Assert.All(TiltSegments(view).Values, r => Assert.True(r.IsEffectivelyEnabled));
        Assert.DoesNotContain(Visible<TextBlock>(view),
            t => t.Text == "Tilt is off while the pen presses like a mouse.");

        Assert.All(PressureSegments(view).Values, r => Assert.True(r.IsEffectivelyEnabled));
        window.Close();
    }

    // ── Health links open the tab that holds the switch ────────────

    [AvaloniaFact]
    public void ThePressureHealthLink_LandsOnThePressureTab()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        Select(view, "ButtonsTab");                             // start somewhere else

        vm.RequestTab(HealthPageViewModel.PenTabFor(RemediationArea.TabletPenPressure));
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.FindControl<RadioButton>("DynamicsTab")!.IsChecked);
        Assert.Contains(Visible<RadioButton>(view), r => r.Classes.Contains("segment") && (string?)r.Content == "Enabled");
        window.Close();
    }

    [AvaloniaFact]
    public void TheTiltHealthLink_LandsOnTheOrientationTab()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);

        vm.RequestTab(HealthPageViewModel.PenTabFor(RemediationArea.TabletPenTilt));
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.FindControl<RadioButton>("OrientationTab")!.IsChecked);
        Assert.Contains(Visible<RadioButton>(view), r => r.Classes.Contains("segment") && (string?)r.Content == "Enabled");
        window.Close();
    }

    [AvaloniaFact]
    public void ThePenTipHealthLink_LandsOnBasics_WhereTheTipCardIs()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        Select(view, "ButtonsTab");                             // start somewhere else

        vm.RequestTab(HealthPageViewModel.PenTabFor(RemediationArea.TabletPenInputs));
        Dispatcher.UIThread.RunJobs();

        Assert.NotEmpty(Visible<PenSwitchCard>(view));
        window.Close();
    }

    // ── Pressure sensitivity, on the pressure tab ──────────────────

    [AvaloniaFact]
    public void ThePressureBar_IsOnThePressureTab_NotOnBasics()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Assert.DoesNotContain(Visible<RadioButton>(view), r => (string?)r.Content == "Enabled");

        Select(view, "DynamicsTab");

        Assert.Contains(Visible<RadioButton>(view), r => r.Classes.Contains("segment") && (string?)r.Content == "Enabled");
        window.Close();
    }

    [AvaloniaFact]
    public void ThePressureTab_OpensAtTheTop_NotScrolledDownToTheDrawingCanvas()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        Select(view, "DynamicsTab");
        view.UpdateLayout();

        var showing = view.GetVisualDescendants().OfType<ScrollViewer>().Single(sv => sv.IsEffectivelyVisible);
        Assert.True(showing.Extent.Height > showing.Viewport.Height, "the tab is taller than the window, so it can scroll");
        Assert.Equal(0, showing.Offset.Y);
        window.Close();
    }

    [AvaloniaFact]
    public void ThePressureBar_SitsAboveTheCurve_ItOverrides()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        var bar = PressureSegments(view)["Enabled"];
        var chart = Visible<PressureCurveChart>(view).Single();

        Assert.True(Top(view, bar) < Top(view, chart));
        window.Close();
    }

    [AvaloniaFact]
    public void ChoosingDisabledOnThePressureTab_DisablesPressure_FlagsTheCurve_AndEnabledPutsItBack()
    {
        var vm = Vm(WinInkAbsolute);
        var (window, view) = Page(vm);
        const string note = "Pressure sensitivity is disabled, so this curve has no effect right now.";
        Assert.DoesNotContain(Visible<TextBlock>(view), t => t.Text == note);

        PenButtonCardTests.Click(window, PressureSegments(view)["Disabled"]);

        Assert.True(vm.DisablePressure);
        Assert.Equal(new[] { "Disabled" }, PressureSegments(view).Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray());
        Assert.Contains(Visible<TextBlock>(view), t => t.Text == note);

        PenButtonCardTests.Click(window, PressureSegments(view)["Enabled"]);

        Assert.False(vm.DisablePressure);
        Assert.DoesNotContain(Visible<TextBlock>(view), t => t.Text == note);
        window.Close();
    }

    [AvaloniaFact]
    public void ThePressureTab_SaysTheCurveDoesNothing_WhenThePenPressesLikeAMouse()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (window, view) = Page(Vm(NativeAbsolute));
        Select(view, "DynamicsTab");

        Assert.Contains(Visible<TextBlock>(view),
            t => t.Text == "The pen is set to press like a mouse, so this curve has no effect right now.");
        window.Close();
    }

    [AvaloniaFact]
    public void ThePressureTab_HasNoMouseNote_UnderWindowsInk()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));
        Select(view, "DynamicsTab");

        Assert.DoesNotContain(Visible<TextBlock>(view),
            t => t.Text == "The pen is set to press like a mouse, so this curve has no effect right now.");
        window.Close();
    }

    // ── The tip card ───────────────────────────────────────────────

    [AvaloniaFact]
    public void ADisabledTip_LightsDisabled_WithoutCallingItACustomAction()
    {
        var (window, view) = Page(Vm(WinInkAbsolute, tipBound: false));

        var tip = Card(view, "PEN TIP");

        Assert.Equal(new[] { "Disabled" }, PenButtonCardTests.Lit(tip));
        Assert.DoesNotContain(Visible<TextBlock>(tip), t => t.Text?.Contains("custom action") == true);
        window.Close();
    }

    [AvaloniaFact]
    public void ATipSetElsewhere_LightsNeitherChoice_AndSaysWhatItDoesNow()
    {
        var vm = Vm(WinInkAbsolute);
        vm.PenTipRow = new PenSwitchRowViewModel(PenSwitchKind.Tip, 1, AuxKeyBinding.MakeMouseBinding("Left"), true,
            (_, _, _) => Task.CompletedTask, () => Task.CompletedTask);
        var (window, view) = Page(vm);

        var tip = Card(view, "PEN TIP");

        Assert.Empty(PenButtonCardTests.Lit(tip));
        Assert.Contains(Visible<TextBlock>(tip), t => t.Text == "Currently: Mouse button");
        Assert.Contains(Visible<TextBlock>(tip), t => t.Text?.Contains("custom action") == true);
        window.Close();
    }

    [AvaloniaFact]
    public void TheWindowsInkNotice_SitsWithPressing_NotWithMovement()
    {
        var (window, view) = Page(Vm(WinInkAbsolute));

        // The text names the pen mode the Fix uses, which depends on the PC (Windows Ink here, on Linux).
        var notice = view.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Text?.StartsWith("Pressure and tilt need the ", StringComparison.Ordinal) == true);
        var pressing = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "pressing");

        // Same panel as the Pressing heading, which is inside the column that holds the Pressing dropdown.
        Assert.Same(pressing.GetVisualParent(), notice.GetVisualParent());
        window.Close();
    }
}
