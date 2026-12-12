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
/// controls.</summary>
public class ScribbleCanvasActionsTests
{
    private sealed class NoopDebugSession : IDaemonDebugSession
    {
#pragma warning disable CS0067
        public event Action<JObject>? DeviceReport;
#pragma warning restore CS0067
        public Task SetTabletDebugAsync(bool enabled) => Task.CompletedTask;
    }

    private static (Window Window, TestView View, TestViewModel Model) Show()
    {
        var profile = new Profile { OutputMode = TestOtd.Output(), Tablet = "Wacom PTK-670" };
        var data = new FakeDeviceData { Profiles = [new ProfileItem(profile, IsDetected: true, LastSeen: null)] };
        var vm = new TestViewModel(new NoopDebugSession(), data);
        data.RaiseDataLoaded();
        var view = new TestView { DataContext = vm };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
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
}
