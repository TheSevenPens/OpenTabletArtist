using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain.Health;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// Home as two columns (#1050): your tablets alone on the left, and About on the right. Presets and health are not on
/// Home: each has its own page, and health a badge on its tab. The daemon card that
/// ended the right column is now at the start of the status bar (<see cref="SettingsFooterTests"/>).
/// </summary>
public class HomeLayoutTests
{
    /// <summary>About and nothing else. The presets were listed here too, until their page was in the menu on every page
    /// and the tray could switch them.</summary>
    [AvaloniaTheory]
    [InlineData(HealthSeverity.Broken)]
    [InlineData(HealthSeverity.Information)]
    public void TheRightColumn_IsAboutAlone_Whatever_TheHealth(HealthSeverity worst)
    {
        var page = Home(out var health, out _);
        Add(health, new HealthIssue("x", worst, "x", "", Remediation: null));
        Dispatcher.UIThread.RunJobs();

        // About has no heading, so its first link stands in for it.
        Assert.Contains("Get help", VisibleTexts(page.View));
        Assert.DoesNotContain(VisibleTexts(page.View), t => t?.Contains("preset", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain("health", VisibleTexts(page.View));
        Assert.DoesNotContain("daemon", VisibleTexts(page.View));
        page.Close();
    }

    [AvaloniaFact]
    public void YourTablets_AreTheOnlyThingOnTheLeft()
    {
        var page = Home(out _, out var tablets);
        tablets.Tablets = [Tablet("Wacom PTK-670", true)];
        tablets.HasTablets = true;
        Dispatcher.UIThread.RunJobs();

        // Neither column has a title any more: the tablet's name and About's first link stand in.
        var headings = Headings(page.View, "Wacom PTK-670", "Get help");

        Assert.True(headings["Get help"].X > headings["Wacom PTK-670"].X + 300, "About is in the right-hand column");
        Assert.DoesNotContain("your tablets", VisibleTexts(page.View));
        Assert.DoesNotContain("about", VisibleTexts(page.View));
        page.Close();
    }

    // --- The tablets -----------------------------------------------------------------------------------

    /// <summary>Every tablet is in view, in one list, the plugged-in ones above the remembered ones. A collapsible
    /// section for the remembered ones was tried and did not work in practice, so nothing is behind a row.</summary>
    [AvaloniaFact]
    public void Tablets_AreOneFlatList_PluggedInFirst()
    {
        var page = Home(out _, out var tablets);
        tablets.Tablets =
        [
            Tablet("Huion HS611", false), Tablet("Wacom PTK-670", true), Tablet("Wacom PTK-470", false), Tablet("XP-Pen Deco L", false),
        ];
        tablets.HasTablets = true;
        Dispatcher.UIThread.RunJobs();

        var names = Headings(page.View, "Wacom PTK-670", "Huion HS611", "Wacom PTK-470", "XP-Pen Deco L");

        Assert.True(names["Wacom PTK-670"].Y < names["Huion HS611"].Y, "the plugged-in tablet is first");
        Assert.True(names["Huion HS611"].Y < names["Wacom PTK-470"].Y);
        Assert.True(names["Wacom PTK-470"].Y < names["XP-Pen Deco L"].Y);
        Assert.DoesNotContain(VisibleTexts(page.View), t => t?.Contains("remembered tablet") == true);
        Assert.DoesNotContain(page.View.GetVisualDescendants().OfType<Button>(),
            b => AutomationProperties.GetName(b)?.Contains("remembered") == true);
        page.Close();
    }

    [AvaloniaFact]
    public void WithNothingPluggedIn_TheLeftSaysSo_AndListsTheRememberedOnes()
    {
        var page = Home(out _, out var tablets);
        tablets.Tablets = [Tablet("Huion HS611", false)];
        tablets.HasTablets = true;
        Dispatcher.UIThread.RunJobs();

        var texts = VisibleTexts(page.View);

        Assert.Contains("No tablet connected", texts);
        Assert.Contains("Huion HS611", texts);
        Assert.DoesNotContain("No tablets connected or remembered", texts);
        page.Close();
    }

    // --- Harness ------------------------------------------------------------------------------------------

    internal sealed record Shown(Window Window, DashboardView View, DashboardViewModel Model)
    {
        public void Close() => Window.Close();
    }

    internal static Shown Home(out HealthService health, out TabletsOverviewViewModel tablets) =>
        Home(out health, out tablets, out _);

    internal static Shown Home(out HealthService health, out TabletsOverviewViewModel tablets,
        out FakeConnectionState connection) =>
        HomeAt(1280, reported: true, out health, out tablets, out connection);

    /// <summary>Home at a given window width, with the health check either answered (with nothing found) or
    /// never answering.</summary>
    internal static Shown HomeAt(double width, bool reported, out HealthService health, out TabletsOverviewViewModel tablets,
        out FakeConnectionState connection) =>
        HomeAt(width, reported
                ? _ => Task.FromResult(new OtdHealth.Collector.HealthAnalysisReport(new OtdHealth.HealthSnapshot(), [], []))
                : _ => new TaskCompletionSource<OtdHealth.Collector.HealthAnalysisReport>().Task,
            out health, out tablets, out connection);

    /// <summary>Home with a health check that does whatever <paramref name="collect"/> says.</summary>
    internal static Shown HomeAt(double width, Func<System.Threading.CancellationToken, Task<OtdHealth.Collector.HealthAnalysisReport>> collect,
        out HealthService health, out TabletsOverviewViewModel tablets, out FakeConnectionState connection)
    {
        connection = new FakeConnectionState { IsConnected = true, DaemonVersion = "0.6.8.1" };
        health = new HealthService(connection, new FakeDeviceData(), new DriverConflictMonitor(), collect);
        health.Issues.Clear();
        tablets = new TabletsOverviewViewModel();
        var model = new DashboardViewModel(new FakeDialogService(), tablets);
        var view = new DashboardView { DataContext = model };
        var window = new Window { Content = view, Width = width, Height = 900 };
        window.Show();
        window.Measure(new Size(width, 900));
        window.Arrange(new Rect(0, 0, width, 900));
        Dispatcher.UIThread.RunJobs();
        return new Shown(window, view, model);
    }

    private static void Add(HealthService health, HealthIssue issue)
    {
        health.Issues.Add(issue);
        health.HasIssues = health.Issues.Count > 0;
    }

    private static TabletOverviewItemViewModel Tablet(string name, bool detected) =>
        new(name, detected, detected ? "Detected" : "Not detected", detected ? "CONNECTED" : "Last seen Oct 27", () => { }, () => Task.CompletedTask);

    private static List<string?> VisibleTexts(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    private static Dictionary<string, Point> Headings(Control view, params string[] names) =>
        names.ToDictionary(n => n, n =>
        {
            var block = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == n && t.IsEffectivelyVisible);
            return block.TranslatePoint(new Point(0, 0), view)!.Value;
        });
}
