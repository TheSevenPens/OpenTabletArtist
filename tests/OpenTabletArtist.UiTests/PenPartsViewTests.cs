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
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The pen page's "tip &amp; eraser" and "buttons" tabs (#1015, #1127): the pen picture on top and a column under it for
/// each part the tab is about. With room, the columns sit side by side with a line from each part to its column; with
/// less, a button's choices stack; with less still, the columns do too and the lines go. A click on one part's choices
/// never lights another's.
/// </summary>
public class PenPartsViewTests
{
    private const string WinInk = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";

    private static TabletDetailViewModel Vm(params PluginSettingStore?[] buttons) => Vm(WinInk, buttons);

    private static TabletDetailViewModel Vm(string mode, params PluginSettingStore?[] buttons)
    {
        var profile = new Profile { Tablet = "Test Tablet", OutputMode = new PluginSettingStore(mode) { Path = mode } };
        profile.BindingSettings.TipButton = PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.Tip);
        profile.BindingSettings.EraserButton = PenSwitchBinding.MakeAdaptiveBinding(PenSwitchKind.Eraser);
        profile.BindingSettings.PenButtons = new PluginSettingStoreCollection();
        foreach (var b in buttons) profile.BindingSettings.PenButtons.Add(b!);
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        return new TabletDetailViewModel(profile, settings, applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
    }

    private static TabletDetailViewModel ThreeDefaults() =>
        Vm(PenButtonBinding.MakeDefault(1), PenButtonBinding.MakeDefault(2), PenButtonBinding.MakeDefault(3));

    private static (Window Window, PenPartsView View) Show(TabletDetailViewModel vm, double width, double height = 900,
        PenPartsShown shown = PenPartsShown.Buttons)
    {
        var view = new PenPartsView { Shown = shown, DataContext = vm, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        Relayout(window, width, height);
        return (window, view);
    }

    private static void Relayout(Window window, double width, double height)
    {
        // Twice: the view decides about its lines on SizeChanged, which fires after the first pass.
        for (int i = 0; i < 2; i++)
        {
            window.Measure(new Size(width, height));
            window.Arrange(new Rect(0, 0, width, height));
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static List<PenButtonCard> Cards(PenPartsView view) =>
        view.GetVisualDescendants().OfType<PenButtonCard>().ToList();

    private static Point At(Visual card, Visual root) => card.TranslatePoint(new Point(0, 0), root)!.Value;

    private static PenPartsDiagram Diagram(PenPartsView view) => view.FindControl<PenPartsDiagram>("Diagram")!;

    // ── Buttons that do the same thing ─────────────────────────────

    /// <summary>Two or more buttons on the Default action under Windows Ink all send the Barrel Switch. That once
    /// earned a "same as 2" tag, a note under the card and a second colour (#1045); they were taken out as noise,
    /// so every number is the accent and nothing says which buttons match.</summary>
    [AvaloniaFact]
    public void ButtonsThatShareAnAction_CarryNoTagOrNote()
    {
        var (window, view) = Show(ThreeDefaults(), 1280);
        var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? "").ToList();

        Assert.DoesNotContain(texts, t => t.StartsWith("same as", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.StartsWith("Does the same thing", StringComparison.Ordinal));
        window.Close();
    }

    // ── Three arrangements ─────────────────────────────────────────

    /// <summary>Every part's column, in reading order.</summary>
    private static List<Control> Parts(PenPartsView view) =>
        view.GetVisualDescendants().OfType<UserControl>().Where(c => c is PenButtonCard or PenSwitchCard)
            .Cast<Control>().ToList();

    private static string Name(Control part) =>
        part.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("section") && t.Text != null).Text!;

    private static bool ChoicesInARow(Control part)
    {
        var choices = part.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsVisible).ToList();
        return choices.Select(c => At(c, part).Y).Distinct().Count() == 1;
    }

    [AvaloniaTheory]
    [InlineData(1700, true)]
    [InlineData(1232, true)]        // a 1280 window
    [InlineData(1052, false)]       // the window OTA opens with: the columns fit, their choices in a row don't
    [InlineData(752, false)]        // the smallest window
    public void WithRoom_ThePartsSitSideBySide_InTheirOrderAlongThePen(double width, bool choicesInARow)
    {
        var (window, view) = Show(ThreeDefaults(), width);

        var parts = Parts(view);
        Assert.Equal(new[] { "button 1", "button 2", "button 3" }, parts.Select(Name));
        Assert.Single(parts.Select(p => At(p, view).Y).Distinct());
        Assert.Equal(parts.Select(p => At(p, view).X).OrderBy(x => x), parts.Select(p => At(p, view).X));
        Assert.True(Diagram(view).ShowConnectors);
        Assert.All(parts, p => Assert.Equal(choicesInARow, ChoicesInARow(p)));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1232)]
    [InlineData(752)]
    public void TheOtherTab_IsTheTwoEnds_WithTheButtonsStillOnThePicture(double width)
    {
        var (window, view) = Show(ThreeDefaults(), width, shown: PenPartsShown.Ends);

        Assert.Equal(new[] { "tip", "eraser" }, Parts(view).Select(Name));
        Assert.All(Parts(view), p => Assert.True(ChoicesInARow(p)));
        Assert.Equal(PenPartsShown.Ends, Diagram(view).Shown);
        Assert.Equal(3, Diagram(view).ButtonCount);
        window.Close();
    }

    /// <summary>No choice is cut off at the column's edge, in any arrangement.</summary>
    [AvaloniaTheory]
    [InlineData(1700)]
    [InlineData(1232)]
    [InlineData(1158)]              // the narrowest with the choices in a row
    [InlineData(1157)]              // too narrow for that, so they are stacked
    [InlineData(752)]               // the smallest window
    [InlineData(614)]               // the narrowest side by side
    public void EveryChoice_FitsInItsColumn(double width)
    {
        // Mouse output has the longest wording, "Shortcut or mouse click".
        var vm = Vm("OpenTabletDriver.Desktop.Output.AbsoluteMode",
            PenButtonBinding.MakeDefault(1), PenButtonBinding.MakeDefault(2), PenButtonBinding.MakeDefault(3));
        var (window, view) = Show(vm, width);

        foreach (var part in Parts(view))
            foreach (var choice in part.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsVisible))
            {
                double right = At(choice, part).X + choice.Bounds.Width;
                Assert.True(right <= part.Bounds.Width + 1, $"{Name(part)}: {choice.Content} ends at {right:0} of {part.Bounds.Width:0}");
                var label = choice.GetVisualDescendants().OfType<TextBlock>().First();
                Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1, $"{Name(part)}: {choice.Content} is cut off");
            }
        window.Close();
    }

    /// <summary>The picture and the columns are separate controls: each line has to end above its part's heading.</summary>
    [AvaloniaTheory]
    [InlineData(1232, PenPartsShown.Buttons)]
    [InlineData(752, PenPartsShown.Buttons)]
    [InlineData(1232, PenPartsShown.Ends)]
    [InlineData(752, PenPartsShown.Ends)]
    public void EachLine_EndsAboveItsPartsHeading(double width, PenPartsShown shown)
    {
        var (window, view) = Show(ThreeDefaults(), width, shown: shown);
        var parts = Parts(view);

        foreach (var line in PenDiagramGeometry.Connectors(Diagram(view).Bounds.Width, shown, 3))
        {
            var heading = parts[line.Part].GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("section") && t.Text != null);
            var end = Diagram(view).TranslatePoint(new Point(line.Points[^1].X, line.Points[^1].Y), view)!.Value;
            double left = At(heading, view).X;
            Assert.InRange(end.X, left, left + heading.TextLayout.Width);
            Assert.True(end.Y < At(heading, view).Y);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void NarrowerThanThePen_ThePartsStack_WithTheirChoicesInARow_AndTheLinesGo()
    {
        var (window, view) = Show(ThreeDefaults(), 600);

        var places = Parts(view).Select(p => At(p, view)).ToList();
        Assert.All(places, p => Assert.Equal(places[0].X, p.X));
        Assert.Equal(places.Select(p => p.Y).OrderBy(y => y), places.Select(p => p.Y));
        Assert.Equal(3, places.Select(p => p.Y).Distinct().Count());
        Assert.All(Parts(view), p => Assert.True(ChoicesInARow(p)));
        Assert.False(Diagram(view).ShowConnectors);
        window.Close();
    }

    [AvaloniaFact]
    public void ResizingTheWindow_SwitchesTheArrangement()
    {
        var (window, view) = Show(ThreeDefaults(), 1232);
        Assert.True(Diagram(view).ShowConnectors);

        window.Width = 600;
        Relayout(window, 600, 900);
        Assert.False(Diagram(view).ShowConnectors);

        window.Width = 1052;
        Relayout(window, 1052, 900);
        Assert.True(Diagram(view).ShowConnectors);
        Assert.False(ChoicesInARow(Parts(view)[1]));
        window.Close();
    }

    // ── Fewer buttons ──────────────────────────────────────────────

    [AvaloniaFact]
    public void ThePartCount_FollowsThePen_WhenItChanges()
    {
        var vm = ThreeDefaults();
        var (window, view) = Show(vm, 1232);

        // As when the page switches to a pen with two buttons.
        vm.PenButtonRows = vm.PenButtonRows.Take(2).ToList();
        Relayout(window, 1232, 900);

        Assert.Equal(new[] { "button 1", "button 2" }, Parts(view).Select(Name));
        Assert.Equal(2, Diagram(view).ButtonCount);
        window.Close();
    }

    // ── Cards beside each other ────────────────────────────────────

    [AvaloniaFact]
    public void AChoiceOnOneCard_NeverLightsAnotherCardsSegment()
    {
        var (window, view) = Show(ThreeDefaults(), 1280);
        var cards = Cards(view);

        PenButtonCardTests.Click(window, PenButtonCardTests.Segments(cards[1])["Disabled"]);

        // A write rebuilds the rows, so these are new cards; look again.
        cards = Cards(view);
        Assert.Equal(3, cards.Count);
        Assert.Equal(new[] { "Default action" }, PenButtonCardTests.Lit(cards[0]));
        Assert.Equal(new[] { "Disabled" }, PenButtonCardTests.Lit(cards[1]));
        Assert.Equal(new[] { "Default action" }, PenButtonCardTests.Lit(cards[2]));
        window.Close();
    }

    [AvaloniaFact]
    public void ACancelledChoice_LeavesEveryCardAsItWas()
    {
        // No editor is wired up here, so the shortcut choice backs out, and backing out writes nothing and
        // rebuilds nothing. That is the case where a click on one card could un-light the others for good.
        var (window, view) = Show(ThreeDefaults(), 1280);
        var cards = Cards(view);

        PenButtonCardTests.Click(window, PenButtonCardTests.Segments(cards[1])["Keyboard shortcut"]);

        Assert.All(cards, c => Assert.Equal(new[] { "Default action" }, PenButtonCardTests.Lit(c)));
        window.Close();
    }

    // ── Size and bindings ──────────────────────────────────────────

    [AvaloniaFact]
    public void TheWholeTab_FitsAComfortableWindow_WithAWarningAndAHint()
    {
        // The reason the cards used to hide their choices in a menu was height. With the cards across the page
        // the tab, warning and all, has to stay well inside a laptop window.
        var vm = Vm(AuxKeyBinding.MakeMouseBinding("Right"), PenButtonBinding.MakeDefault(2), PenButtonBinding.MakeDefault(3));
        var (window, view) = Show(vm, 1280, 1200);

        Assert.True(view.Bounds.Height <= 520, $"the tab is {view.Bounds.Height:0} px tall");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1232)]
    [InlineData(752)]
    [InlineData(600)]
    public void TheView_BindsCleanly_InEveryArrangement(double width)
    {
        using var errors = BindingErrors.Capture();
        var (window, _) = Show(ThreeDefaults(), width);

        errors.AssertNone($"{nameof(PenPartsView)} at {width}");
        window.Close();
    }
}
