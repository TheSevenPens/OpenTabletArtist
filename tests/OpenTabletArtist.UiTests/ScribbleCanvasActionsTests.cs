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
        var clear = Action(view, "Clear canvas");
        foreach (var button in new[] { copy, clear })
        {
            var at = button.TranslatePoint(default, view)!.Value;
            Assert.True(at.Y + button.Bounds.Height <= canvasTopLeft.Y, "the button is above the canvas");
            Assert.True(canvasTopLeft.Y - (at.Y + button.Bounds.Height) < 12, "and right on top of it");
            Assert.True(at.X > canvasTopLeft.X + canvas.Bounds.Width / 2, "on its right half");
        }
        var clearAt = clear.TranslatePoint(default, view)!.Value;
        Assert.Equal(canvasRight, clearAt.X + clear.Bounds.Width, 0.5);
        Assert.True(copy.TranslatePoint(default, view)!.Value.X < clearAt.X, "copy comes before clear");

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

    /// <summary>All eight readouts, on one line directly under the canvas, inside its width, even with the window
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

        Assert.Equal(["Canvas", "Raw", "Tilt", "Pressure", "Twist", "Az/Al", "Hover", "Rate"],
            items.Select(i => ((TextBlock)i.Children[0]).Text).ToArray());
        var rowAt = row.TranslatePoint(default, view)!.Value;
        Assert.True(rowAt.Y >= canvasAt.Y + canvas.Bounds.Height, "the readouts are under the canvas");
        Assert.True(rowAt.Y - (canvasAt.Y + canvas.Bounds.Height) < 12, "and right under it");
        Assert.Single(items.Select(i => i.TranslatePoint(default, view)!.Value.Y).Distinct());
        Assert.True(rowAt.X + row.DesiredSize.Width <= canvasAt.X + canvas.Bounds.Width + 0.5,
            $"the line ({row.DesiredSize.Width}) fits in the canvas's width ({canvas.Bounds.Width})");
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

    /// <summary>Record, then Mark positions, share the icons' row above the canvas, starting at its left edge.
    /// </summary>
    [AvaloniaFact]
    public void RecordThenMarkPositions_StartTheIconRow_AtTheCanvasLeftEdge()
    {
        var (window, view, _) = Show();
        var canvas = view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.Canvas>().Single();
        var canvasAt = canvas.TranslatePoint(default, view)!.Value;
        var record = view.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Record");
        var marks = view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Mark positions");
        var copy = view.GetVisualDescendants().OfType<IconButton>()
            .Single(b => AutomationProperties.GetName(b) == "Copy drawing");

        var recordAt = record.TranslatePoint(default, view)!.Value;
        var marksAt = marks.TranslatePoint(default, view)!.Value;
        Assert.Equal(canvasAt.X, recordAt.X, 0.5);
        Assert.True(marksAt.X > recordAt.X + record.Bounds.Width, "Mark positions comes after Record");

        // One row: every control's vertical middle lines up, and the row ends above the canvas.
        double Middle(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), view)!.Value.Y;
        Assert.Equal(Middle(copy), Middle(record), 1.5);
        Assert.Equal(Middle(copy), Middle(marks), 1.5);
        Assert.True(recordAt.Y + record.Bounds.Height <= canvasAt.Y, "the row is above the canvas");
        window.Close();
    }
}
