using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>Scribble's Copy and Clear are icons on the canvas's top-right corner, not words among the brush
/// controls, and its live readouts are one line under the canvas.</summary>
public class ScribbleCanvasActionsTests
{
    private sealed class NoopDebugSession : IDaemonDebugSession
    {
#pragma warning disable CS0067
        public event Action<JObject>? DeviceReport;
#pragma warning restore CS0067
        public Task SetTabletDebugAsync(bool enabled) => Task.CompletedTask;
    }

    private static (Window Window, TestView View, TestViewModel Model) Show(double width = 1280)
    {
        var profile = new Profile { OutputMode = TestOtd.Output(), Tablet = "Wacom PTK-670" };
        var data = new FakeDeviceData { Profiles = [new ProfileItem(profile, IsDetected: true, LastSeen: null)] };
        var vm = new TestViewModel(new NoopDebugSession(), data);
        data.RaiseDataLoaded();
        var view = new TestView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    private static IconButton Action(Control view, string name) =>
        view.GetVisualDescendants().OfType<IconButton>().Single(b => AutomationProperties.GetName(b) == name);

    [AvaloniaFact]
    public void CopyAndClear_SitAboveTheCanvas_FlushWithItsRightEdge()
    {
        var (window, view, _) = Show();
        var canvas = view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.Canvas>().Single();
        var canvasTopLeft = canvas.TranslatePoint(default, view)!.Value;
        var canvasRight = canvasTopLeft.X + canvas.Bounds.Width;

        var copy = Action(view, "Copy drawing");
        var export = Action(view, "Export drawing as PNG");
        var clear = Action(view, "Clear canvas");
        foreach (var button in new[] { copy, export, clear })
        {
            var at = button.TranslatePoint(default, view)!.Value;
            Assert.True(at.Y + button.Bounds.Height <= canvasTopLeft.Y, "the button is above the canvas");
            Assert.True(canvasTopLeft.Y - (at.Y + button.Bounds.Height) < 12, "and right on top of it");
            Assert.True(at.X > canvasTopLeft.X + canvas.Bounds.Width / 2, "on its right half");
        }
        var clearAt = clear.TranslatePoint(default, view)!.Value;
        Assert.Equal(canvasRight, clearAt.X + clear.Bounds.Width, 0.5);
        var exportAt = export.TranslatePoint(default, view)!.Value;
        Assert.True(copy.TranslatePoint(default, view)!.Value.X < exportAt.X, "export comes right after copy");
        Assert.True(exportAt.X < clearAt.X, "and before clear");
        Assert.IsNotType<string>(export.Content); // an icon, no word

        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(),
            b => b.Content is "Clear" or "Copy");
        window.Close();
    }

    [AvaloniaFact]
    public void Clear_StillClearsTheCanvas()
    {
        var (window, view, vm) = Show();
        var cleared = 0;
        vm.ClearRequested += () => cleared++;

        PenButtonCardTests.Click(window, Action(view, "Clear canvas"));

        Assert.Equal(1, cleared);
        window.Close();
    }

    /// <summary>All nine readouts, on one line directly under the canvas, inside its width, even with the window
    /// at its minimum (800, less the shell's page padding).</summary>
    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(760)]
    public void TheReadouts_AreOneLineUnderTheCanvas(double width)
    {
        var (window, view, _) = Show(width);
        var canvas = view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.Canvas>().Single();
        var canvasAt = canvas.TranslatePoint(default, view)!.Value;
        var row = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("Readouts"));
        var items = row.Children.OfType<StackPanel>().ToList();

        Assert.Equal(["CANVAS", "RAW", "TILT", "PRESSURE", "RAW PRESSURE", "TWIST", "AZ/AL", "HOVER", "RATE"],
            items.Select(i => ((TextBlock)i.Children[0]).Text).ToArray());
        var rowAt = row.TranslatePoint(default, view)!.Value;
        Assert.True(rowAt.Y >= canvasAt.Y + canvas.Bounds.Height, "the readouts are under the canvas");
        Assert.True(rowAt.Y - (canvasAt.Y + canvas.Bounds.Height) < 12, "and right under it");
        Assert.Single(items.Select(i => i.TranslatePoint(default, view)!.Value.Y).Distinct());
        // Where its far end lands, after the shrinking that keeps it on one line in a narrow window.
        double end = row.TranslatePoint(new Point(row.Bounds.Width, 0), view)!.Value.X;
        Assert.True(end <= canvasAt.X + canvas.Bounds.Width + 0.5, $"the line ends at {end}, past the canvas");
        Assert.All(items, i => Assert.True(i.DesiredSize.Width >= ((TextBlock)i.Children[0]).DesiredSize.Width));

        // Read at a glance: well over the 10 they were, even shrunk.
        double scale = (end - rowAt.X) / row.Bounds.Width;
        Assert.InRange(scale * ((TextBlock)items[0].Children[1]).FontSize, 11, 14);
        window.Close();
    }

    /// <summary>The dynamics chips and the link to their settings are on the brush's row, after the brush picker,
    /// not on a row of their own above it.</summary>
    [AvaloniaFact]
    public void TheDynamicsLink_IsOnTheBrushRow()
    {
        var (window, view, _) = Show();
        var brush = view.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemsSource is System.Collections.Generic.IEnumerable<PenBrushMode>);
        var links = view.GetVisualDescendants().OfType<Button>()
            .Where(b => AutomationProperties.GetName(b)?.StartsWith("Adjust ") == true).ToArray();
        Assert.Equal(["Adjust pressure", "Adjust anti-jitter"], links.Select(AutomationProperties.GetName));
        var link = links[0];

        double Middle(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), view)!.Value.Y;
        Assert.All(links, l => Assert.Equal(Middle(brush), Middle(l), 2.0));
        Assert.True(link.TranslatePoint(default, view)!.Value.X > brush.TranslatePoint(new Point(brush.Bounds.Width, 0), view)!.Value.X,
            "after the brush picker");
        window.Close();
    }

    /// <summary>The debug "Reports" counters, when switched on, are the line under the readouts; off, they take
    /// no room.</summary>
    [AvaloniaFact]
    public void TheCounters_AreTheLineUnderTheReadouts_WhenSwitchedOn()
    {
        var (window, view, vm) = Show();
        var readouts = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("Readouts"));
        var counters = view.FindControl<StackPanel>("Counters")!;

        vm.CountersEnabled = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(counters.IsVisible);

        vm.CountersEnabled = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(counters.IsEffectivelyVisible);
        var readoutsBottom = readouts.TranslatePoint(new Point(0, readouts.Bounds.Height), view)!.Value.Y;
        var countersAt = counters.TranslatePoint(default, view)!.Value;
        Assert.InRange(countersAt.Y - readoutsBottom, 0, 8);
        Assert.Equal(readouts.TranslatePoint(default, view)!.Value.X, countersAt.X, 0.5);
        window.Close();
    }

    /// <summary>Record shares the icons' row above the canvas, starting at its left edge. The Mark positions
    /// checkbox that sat after it is gone.</summary>
    [AvaloniaFact]
    public void Record_StartsTheIconRow_AtTheCanvasLeftEdge()
    {
        var (window, view, _) = Show();
        var canvas = view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.Canvas>().Single();
        var canvasAt = canvas.TranslatePoint(default, view)!.Value;
        var record = view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Record");
        var copy = view.GetVisualDescendants().OfType<IconButton>()
            .Single(b => AutomationProperties.GetName(b) == "Copy drawing");

        var recordAt = record.TranslatePoint(default, view)!.Value;
        Assert.Equal(canvasAt.X, recordAt.X, 0.5);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<CheckBox>(), c => c.Content as string == "Mark positions");

        // One row: every control's vertical middle lines up, and the row ends above the canvas.
        double Middle(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), view)!.Value.Y;
        Assert.Equal(Middle(copy), Middle(record), 1.5);
        Assert.True(recordAt.Y + record.Bounds.Height <= canvasAt.Y, "the row is above the canvas");
        window.Close();
    }
}
