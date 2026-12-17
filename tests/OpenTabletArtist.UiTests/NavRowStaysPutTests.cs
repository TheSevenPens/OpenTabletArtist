using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The top bar says what each page applies to (#1127), and the nav beside it does not move as that changes.
/// </summary>
/// <remarks>
/// The switcher is a pixel taller than the wordmarks, so the row once grew by a pixel on the pages that had one and the
/// whole nav rode down with it: small enough to read as the window twitching. <c>NavRowHeight</c> reserves the taller of
/// the two on every page, and the slot keeps one width on every page so the wordmarks wrap the same way everywhere.
/// These measure the real controls, so padding or a font change that outgrows either fails here.
/// </remarks>
public class NavRowStaysPutTests
{
    private sealed class TabletPageState
    {
        public Entry[] Tablets { get; } = [new("Wacom One", true)];
        public Entry? SelectedTablet { get; set; }
    }

    private sealed record Entry(string Name, bool IsDetected);

    private sealed class ShellState(ScopeKind kind)
    {
        public PageScope Scope { get; } = new(kind);
        public TabletPageState TabletPage { get; } = new();
    }

    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(800)]       // the smallest window, where the wordmarks wrap
    public void TheWordmarks_AreInTheSamePlace_WhateverThePageAppliesTo(double width)
    {
        var expected = MeasureNav(ScopeKind.None, width);
        foreach (var kind in System.Enum.GetValues<ScopeKind>())
            Assert.Equal(expected, MeasureNav(kind, width));
    }

    /// <summary>Eight wordmarks and the slot fit one row at the size the app opens at, and two at the smallest.</summary>
    [AvaloniaFact]
    public void TheWordmarks_TakeOneRowAt1280_AndTwoAt800()
    {
        Assert.Equal(1, MeasureNav(ScopeKind.Tablet, 1280).Rows);
        Assert.Equal(2, MeasureNav(ScopeKind.Tablet, 800).Rows);
    }

    [AvaloniaTheory]
    [InlineData(ScopeKind.Tablet, true, null)]
    [InlineData(ScopeKind.AllTablets, false, "All tablets")]
    [InlineData(ScopeKind.ThisPc, false, "This PC")]
    [InlineData(ScopeKind.ThisApp, false, "This app")]
    public void TheSlot_ShowsTheSwitcher_OrTheScopesName_WithOneIcon(ScopeKind kind, bool switcher, string? label)
    {
        using var errors = BindingErrors.Capture();
        var slot = new ScopeSlotView { DataContext = new ShellState(kind) };
        var window = HarnessTests.Show(slot);
        errors.AssertNone(nameof(ScopeSlotView));

        Assert.True(slot.FindControl<TextBlock>("Caption")!.IsEffectivelyVisible);
        Assert.Equal(switcher, slot.FindControl<TabletSwitcherBar>("Switcher")!.IsEffectivelyVisible);
        var words = slot.FindControl<TextBlock>("ScopeLabel")!;
        Assert.Equal(label, words.IsEffectivelyVisible ? words.Text : null);
        Assert.Equal(switcher ? 0 : 1, slot.GetVisualDescendants().OfType<PathIcon>()
            .Count(i => i.Classes.Contains("scope") && i.IsEffectivelyVisible));
        window.Close();
    }

    [AvaloniaFact]
    public void OnHomeAndHealth_TheSlotIsEmpty()
    {
        var slot = new ScopeSlotView { DataContext = new ShellState(ScopeKind.None) };
        var window = HarnessTests.Show(slot);

        Assert.DoesNotContain(slot.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>The reserved height is still the switcher's, so reserving it still hides the difference.</summary>
    /// <remarks>
    /// Separate from the test above because it fails for a different reason. That one says the nav moved;
    /// this one says why it is about to — the switcher outgrew the space held for it.
    /// </remarks>
    [AvaloniaFact]
    public void TheReservedHeight_IsStillTallEnoughForTheSwitcher()
    {
        var reserved = (double)Application.Current!.FindResource("NavRowHeight")!;

        // In a StackPanel, not as the window's content: a stretched child reports the window's height,
        // which is what this test measured first time and why it failed on its own harness.
        var switcher = new TabletSwitcherBar { Tablets = new[] { "Wacom One" } };
        var host = new StackPanel { Orientation = Orientation.Vertical };
        host.Children.Add(switcher);

        var w = new Window { Content = host, Width = 1200, Height = 700 };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var measured = switcher.Bounds.Height;
        w.Close();

        Assert.True(measured <= reserved,
            $"the switcher is {measured} tall but only {reserved} is reserved, so it will push the nav down");
    }

    /// <summary>The switcher is the dropdown alone: its refresh icon is gone. The app follows the daemon's settings
    /// on its own, and when it cannot it pauses, with a Reload on the pause screen.</summary>
    [AvaloniaFact]
    public void TheSwitcher_HasNoButtonOfItsOwn()
    {
        var switcher = new TabletSwitcherBar { Tablets = new[] { "Wacom One" } };
        var w = new Window { Content = switcher, Width = 1200, Height = 700 };
        w.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(switcher).OfType<Button>());
        w.Close();
    }

    /// <summary>The nav row as MainWindow builds it: wrapping wordmarks, and the scope slot beside them.</summary>
    private static (double WordmarkY, double NavHeight, int Rows) MeasureNav(ScopeKind kind, double width)
    {
        var wordmarks = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var label in new[] { "home", "tablet", "pen", "scribble", "presets", "driver", "app", "health" })
            wordmarks.Children.Add(new NavTab
            {
                Content = label,
                GroupName = "Wordmarks",
                Theme = (ControlTheme?)Application.Current!.FindResource("WordmarkNav"),
                Margin = new Thickness(0, 3, 22, 1),
                // The health tab with a finding is its widest.
                BadgeCount = label == "health" ? 2 : 0,
            });

        var nav = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12,
            Margin = new Thickness(24, 34, 20, 0),
            MinHeight = (double)Application.Current!.FindResource("NavRowHeight")!,
        };
        var slot = new ScopeSlotView { VerticalAlignment = VerticalAlignment.Top, DataContext = new ShellState(kind) };
        Grid.SetColumn(slot, 1);
        nav.Children.Add(wordmarks);
        nav.Children.Add(slot);

        var outer = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        outer.Children.Add(nav);

        var w = new Window { Content = outer, Width = width, Height = 700 };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var result = (wordmarks.Bounds.Y, nav.Bounds.Height, wordmarks.Children.Select(c => c.Bounds.Y).Distinct().Count());
        w.Close();
        return result;
    }
}
