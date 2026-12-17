using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The menu across the top: five pages as large words, three in the corner, and what the page applies to (#1127).
/// </summary>
/// <remarks>
/// The words must not move from page to page, and everything must fit one line down to the smallest window, whatever
/// the tablet is called. These measure the real control, so a font or spacing change that outgrows it fails here.
/// </remarks>
public class PageMenuTests
{
    private const string Long = "XP-Pen Artist Pro 16TP (Gen 2) Extra Long Edition";

    private sealed record Entry(string Name, bool IsDetected);

    private sealed class TabletPageState
    {
        public Entry[] Tablets { get; init; } = [new("Wacom PTH-660", true), new("Wacom CTL-472", false)];
        public Entry? SelectedTablet { get; set; }
    }

    private sealed class BadgeState
    {
        public HealthBadgeTier Tier => HealthBadgeTier.Misconfigured;
        public int Count => 2;
        public string Summary => "Health: 2 findings";
    }

    private sealed class Leaf(string label, bool selected)
    {
        public string Label => label;
        public string Page => label;
        public bool IsVisible => true;
        public bool IsSelected => selected;
        public BadgeState? Badge { get; } = label == "HEALTH" ? new() : null;
    }

    private sealed class Run(Action<object?> act) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => act(parameter);
    }

    private sealed class Shell(ScopeKind kind, string selected = "TABLET", string tablet = "Wacom PTH-660")
    {
        private Leaf[] Leaves(params string[] labels) => labels.Select(l => new Leaf(l, l == selected)).ToArray();
        public IReadOnlyList<Leaf> MainPages => Leaves("HOME", "TABLET", "PEN", "SCRIBBLE", "PRESETS");
        public IReadOnlyList<Leaf> CornerPages => Leaves("DRIVER", "APP", "HEALTH");
        public List<object?> Went { get; } = [];
        public ICommand NavigateCommand => new Run(Went.Add);
        public PageScope Scope { get; } = new(kind);
        public TabletPageState TabletPage { get; } = Tablets(tablet);

        private static TabletPageState Tablets(string name)
        {
            var mine = new Entry(name, true);
            return new() { Tablets = [mine, new("Wacom CTL-472", false)], SelectedTablet = mine };
        }
    }

    private static (PageMenuView View, Window Window) Show(object shell, double width)
    {
        // In a row that takes its own height, as the window has it.
        var view = new PageMenuView { DataContext = shell };
        var outer = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { view } };
        var window = new Window { Content = outer, Width = width, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (view, window);
    }

    private static Rect In(Control c, Visual root) => new(c.TranslatePoint(default, root)!.Value, c.Bounds.Size);
    private static NavTab[] Words(PageMenuView v) => v.GetVisualDescendants().OfType<NavTab>().ToArray();
    private static TextBlock Word(Control tab) => tab.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "Word");

    [AvaloniaFact]
    public void FivePagesAreLargeWords_AndThreeAreSmallCapitalsInTheCorner()
    {
        using var errors = BindingErrors.Capture();
        var (view, window) = Show(new Shell(ScopeKind.ThisPc, "DRIVER"), 1100);

        Assert.Equal(["DRIVER", "APP", "HEALTH", "home", "tablet", "pen", "scribble", "presets"],
            Words(view).Select(w => Word(w).Text));
        Assert.All(Words(view), w => Assert.Equal(w.Classes.Contains("page") ? 34 : 13, Word(w).FontSize));
        // Clear of the window's own four buttons (not drawn headless; measured live at 187), and level with them.
        var corner = In(view.FindControl<ItemsControl>("Corner")!, window);
        Assert.True(corner.Right <= 1100 - 190 && corner.Bottom <= 34, $"{corner}");
        Assert.DoesNotContain(errors.Messages, m => !m.Contains("Badge"));
        window.Close();
    }

    /// <summary>The page on screen is marked by color alone, in the large words and in the small ones: a change of weight
    /// looks like a change of size.</summary>
    [AvaloniaTheory]
    [InlineData("TABLET", nameof(FontWeight.Light))]
    [InlineData("DRIVER", nameof(FontWeight.Bold))]
    public void ThePageOnScreen_IsMarked(string page, string weight)
    {
        var (view, window) = Show(new Shell(ScopeKind.ThisPc, page), 1100);
        var on = Assert.Single(Words(view), w => w.IsChecked == true);
        var off = Words(view).First(w => w.IsChecked != true && w.Classes.Contains("page") == on.Classes.Contains("page"));

        Assert.Equal(page, Word(on).Text, ignoreCase: true);
        Assert.Equal((weight, weight), (Word(on).FontWeight.ToString(), Word(off).FontWeight.ToString()));
        Assert.NotEqual(Word(off).Foreground!.ToString(), Word(on).Foreground!.ToString());
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(1000)]
    [InlineData(800)]       // the smallest window
    public void NothingMoves_FromPageToPage(double width)
    {
        Rect[] Places(ScopeKind kind, string page, string tablet)
        {
            var (view, window) = Show(new Shell(kind, page, tablet), width);
            var places = Words(view).Select(w => In(w, window)).Append(view.Bounds).ToArray();
            window.Close();
            return places;
        }

        var expected = Places(ScopeKind.None, "HOME", "Wacom PTH-660");
        foreach (var kind in Enum.GetValues<ScopeKind>())
            foreach (var page in new[] { "TABLET", "DRIVER", "APP", "HEALTH" })
                foreach (var tablet in new[] { "Wacom PTH-660", Long })
                    Assert.Equal(expected, Places(kind, page, tablet));
    }

    [AvaloniaTheory]
    [InlineData(1280, "Wacom PTH-660", true)]
    [InlineData(800, "Wacom PTH-660", true)]
    [InlineData(1280, Long, true)]
    [InlineData(800, Long, false)]
    public void TheTabletsName_SharesTheLine_AndIsCutShortOnlyWhenItMust(double width, string tablet, bool whole)
    {
        var (view, window) = Show(new Shell(ScopeKind.Tablet, tablet: tablet), width);

        var slot = In(view.GetVisualDescendants().OfType<ScopeSlotView>().Single(), window);
        var last = In(Words(view).Single(w => Word(w).Text == "presets"), window);
        Assert.True(slot.X >= last.Right, $"the name at {slot.X} runs into the menu, which ends at {last.Right}");
        Assert.True(slot.Right <= width - 20);
        Assert.True(slot.Y < last.Bottom, "the name is on a line of its own");

        var name = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == tablet.ToUpperInvariant());
        Assert.Equal(whole, !name.TextLayout.TextLines[0].HasCollapsed);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(ScopeKind.None, null)]
    [InlineData(ScopeKind.Tablet, "WACOM PTH-660")]
    [InlineData(ScopeKind.AllTablets, "ALL TABLETS")]
    [InlineData(ScopeKind.ThisPc, "THIS PC")]
    [InlineData(ScopeKind.ThisApp, "THIS APP")]
    public void TheSlot_SaysWhatThePageAppliesTo(ScopeKind kind, string? says)
    {
        var (view, window) = Show(new Shell(kind), 1280);
        var slot = view.GetVisualDescendants().OfType<ScopeSlotView>().Single();

        string[] expected = says == null ? [] : ["APPLIES TO", says];
        Assert.Equal(expected, slot.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text));
        Assert.Equal(kind == ScopeKind.Tablet, slot.FindControl<TabletSwitcherBar>("Switcher")!.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingTheTabletsName_DropsDownTheOthers_AndPickingOneSelectsIt()
    {
        var shell = new Shell(ScopeKind.Tablet);
        var (view, window) = Show(shell, 1280);
        var box = view.GetVisualDescendants().OfType<ComboBox>().Single();

        Click(window, box);
        Assert.True(box.IsDropDownOpen);
        var other = (ComboBoxItem)box.ContainerFromIndex(1)!;
        Assert.Contains(other.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "WACOM CTL-472");

        box.SelectedIndex = 1;
        Assert.Equal("Wacom CTL-472", shell.TabletPage.SelectedTablet!.Name);
        window.Close();
    }

    [AvaloniaFact]
    public void EveryWord_OpensItsPage_AndHealthKeepsItsCount()
    {
        var shell = new Shell(ScopeKind.None, "HOME");
        var (view, window) = Show(shell, 800);

        foreach (var word in Words(view)) Click(window, word);
        Assert.Equal(["DRIVER", "APP", "HEALTH", "HOME", "TABLET", "PEN", "SCRIBBLE", "PRESETS"], shell.Went);

        var badge = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_Badge" && b.IsEffectivelyVisible);
        Assert.Contains(badge.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "2");
        window.Close();
    }

    /// <summary>The strip that drags the window is under the menu, so the menu's empty parts must not take the press.</summary>
    [AvaloniaFact]
    public void TheEmptyPartOfTheTitleBar_IsLeftForDraggingTheWindow()
    {
        var (view, window) = Show(new Shell(ScopeKind.Tablet), 1280);

        AvaloniaHeadlessPlatform.ForceRenderTimerTick();    // hit testing reads the last frame drawn
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(view.InputHitTest(In(Words(view)[0], view).Center));
        Assert.Null(view.InputHitTest(new Point(400, 10)));
        window.Close();
    }

    /// <summary>Tabs are small capitals on one line even when a tablet shows every one of them. They are lettered
    /// alike, so the row doesn't look like two sizes of type, and color alone marks the selected one.</summary>
    [AvaloniaFact]
    public void Tabs_FitOneLineInTheSmallestWindow_AndDifferOnlyInColor()
    {
        var row = new WrapPanel();
        foreach (var t in new[] { "basics", "mapping", "display toggle", "calibration", "buttons", "wheels", "filters", "json" })
            row.Children.Add(new RadioButton { Content = t, Theme = (Avalonia.Styling.ControlTheme)Application.Current!.FindResource("PivotTab")! });
        var window = new Window { Content = new Border { Padding = new Thickness(24, 0), Child = row }, Width = 800, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var before = row.Children.Select(c => c.Bounds).ToArray();
        Assert.Single(before.Select(b => b.Y).Distinct());

        var tab = (RadioButton)row.Children[2];
        tab.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DISPLAY TOGGLE", Word(tab).Text);
        Assert.All(row.Children, c => Assert.Equal((13d, FontWeight.Bold), (Word(c).FontSize, Word(c).FontWeight)));
        var colors = row.Children.Select(c => Word(c).Foreground!.ToString()).ToArray();
        Assert.Single(colors, c => c == colors[2]);
        Assert.Equal(2, colors.Distinct().Count());
        Assert.Equal(before, row.Children.Select(c => c.Bounds));
        window.Close();
    }

    private static void Click(Window window, Control target)
    {
        var at = In(target, window).Center;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
