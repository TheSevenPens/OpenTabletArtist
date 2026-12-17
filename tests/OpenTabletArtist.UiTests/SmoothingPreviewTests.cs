using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The smoothing tab's canvas: each stroke as the pen drew it and as the smoothing leaves it.</summary>
public class SmoothingPreviewTests
{
    private static double Roughness(IReadOnlyList<Point> line) => Enumerable.Range(1, line.Count - 2)
        .Sum(i => { var d = line[i - 1] + line[i + 1] - line[i] * 2; return d.X * d.X + d.Y * d.Y; });

    /// <summary>The line shown has to be the line the driver would draw, so it is held to the filter's processor.</summary>
    [Fact]
    public void TheSmoothedLine_IsTheFiltersOwn()
    {
        Point[] pen = [new(10, 10), new(20, 12), new(30, 5), new(45, 30)];
        var filter = new PenDynamicsProcessor { Settings = PenDynamicsSettings.Default with { PositionSmoothing = 0.2 } };

        Assert.Equal(pen.Select(p => filter.ProcessPosition(p.X, p.Y)), SmoothingPreview.Smooth(pen, 0.2).Select(p => (p.X, p.Y)));
        Assert.Equal(pen, SmoothingPreview.Smooth(pen, 0));
    }

    /// <summary>The sample stroke shows both things the slider does: more of it is steadier, and ends further from
    /// the pen.</summary>
    [Fact]
    public void TheSampleStroke_ShowsTheSteadying_AndTheLag()
    {
        var pen = SmoothingPreview.SampleStroke(new Size(650, 300));
        var light = SmoothingPreview.Smooth(pen, 0.05);
        var heavy = SmoothingPreview.Smooth(pen, PenSmoothing.MaxPositionSmoothingAmount);

        Assert.True(Roughness(light) < Roughness(pen) && Roughness(heavy) < Roughness(light) / 2);
        Assert.InRange(Point.Distance(heavy[^1], pen[^1]), 10, 40);
        Assert.True(Point.Distance(light[^1], pen[^1]) < Point.Distance(heavy[^1], pen[^1]));
        Assert.All(pen, p => Assert.True(new Rect(0, 0, 650, 300).Contains(p)));
    }

    [AvaloniaFact]
    public void OldStrokesGo_WhenThereAreTooManyPoints_ButNeverTheOneBeingDrawn()
    {
        var preview = new SmoothingPreview();
        preview.AddPoint(new Point(1, 1));
        preview.EndStroke();
        for (int i = 0; i < SmoothingPreview.MaxPoints + 5; i++) preview.AddPoint(new Point(i, 2));

        Assert.Equal(SmoothingPreview.MaxPoints + 5, Assert.Single(preview.Strokes).Count);
    }

    // ── On the page ────────────────────────────────────────────────

    private static (Window Window, PenDetailView View, TabletDetailViewModel Vm) Page(string mode = "OpenTabletDriver.Desktop.Output.AbsoluteMode")
    {
        var profile = new Profile
        {
            Tablet = "Test Tablet", OutputMode = new PluginSettingStore(mode) { Path = mode },
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Tablet = new AreaSettings { Width = 100, Height = 50, X = 50, Y = 25 },
                Display = new AreaSettings { Width = 2000, Height = 1000, X = 1000, Y = 500 },
            },
        };
        var data = new FakeDeviceData();
        data.DigitizerSpecs["Test Tablet"] = new TabletDigitizerSpec(100, 50, 2000, 1000);   // one raw unit, one pixel
        var vm = new TabletDetailViewModel(profile, new Settings { Profiles = new ProfileCollection { profile } },
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live), deviceData: data, displays: () => []);
        var view = new PenDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1232, Height = 600 };
        window.Show();
        Select(view, "SmoothingTab");
        return (window, view, vm);
    }

    private static void Select(PenDetailView view, string tab)
    {
        view.FindControl<RadioButton>(tab)!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }

    private static SmoothingPreview Canvas(PenDetailView view) => view.GetVisualDescendants().OfType<SmoothingPreview>().Single();

    private static void Pen(TabletDetailViewModel vm, SmoothingPreview canvas, double x, double y, double pressure = 0.5)
    {
        var at = canvas.PointToScreen(new Point(x, y));
        vm.OnPenSample(new PenSample(0, 0, at.X, at.Y, pressure, 0, 0, 0, IsDown: pressure > 0));
    }

    [AvaloniaFact]
    public void ThePenDraws_WhereItIs_AndLiftingOrLeavingEndsTheStroke()
    {
        var (window, view, vm) = Page();
        var canvas = Canvas(view);
        Assert.False(canvas.HasStrokes);

        Pen(vm, canvas, 20, 30); Pen(vm, canvas, 40, 35);
        Pen(vm, canvas, 40, 35, pressure: 0);
        Pen(vm, canvas, 60, 70);
        Pen(vm, canvas, -5, 70);
        Pen(vm, canvas, 80, 90);

        Assert.Equal([2, 1, 1], canvas.Strokes.Select(s => s.Count));
        Assert.Equal(new Point(40, 35), canvas.Strokes[0][1]);
        Assert.True(canvas.HasStrokes);
        window.Close();
    }

    /// <summary>Where the curve cuts the pressure to nothing, the driver starts the smoothing afresh: not a stroke.</summary>
    [AvaloniaFact]
    public void PressureInTheDeadzone_DrawsNothing()
    {
        var (window, view, vm) = Page();
        vm.Dynamics.Deadzone = 0.3;

        Pen(vm, Canvas(view), 20, 30, pressure: 0.1);

        Assert.False(Canvas(view).HasStrokes);
        window.Close();
    }

    [AvaloniaFact]
    public void TheSlider_ReachesTheCanvas_AndClearBringsTheSampleBack()
    {
        var (window, view, vm) = Page();
        var canvas = Canvas(view);
        var clear = view.GetVisualDescendants().OfType<SmoothingView>().Single().GetVisualDescendants().OfType<Button>()
            .Single(b => Equals(b.Content, "Clear"));
        Assert.False(clear.IsEffectivelyVisible);

        vm.Dynamics.PositionSmoothing = 0.2;
        Pen(vm, canvas, 20, 30);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0.2, canvas.Amount);
        Assert.True(clear.IsEffectivelyVisible);

        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(canvas.HasStrokes);
        Assert.Empty(canvas.Strokes);
        Assert.False(clear.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>The pen stream is one for the whole page, and the tabs' canvases lie on top of one another.</summary>
    [AvaloniaFact]
    public void AStrokeGoesOnlyToTheTabOnScreen()
    {
        var (window, view, vm) = Page();
        Select(view, "PressureTab");
        var pressure = view.GetVisualDescendants().OfType<DynamicsView>().Single().FindControl<PenTestCanvas>("PreviewCanvas")!;
        int onPressure = 0;
        pressure.SampleObserved += _ => onPressure++;
        var at = pressure.PointToScreen(new Point(30, 30));
        var sample = new PenSample(0, 0, at.X, at.Y, 0.5, 0, 0, 0, IsDown: true);

        vm.OnPenSample(sample);
        Assert.Equal(1, onPressure);
        Assert.False(Canvas(view).HasStrokes);

        Select(view, "SmoothingTab");
        vm.OnPenSample(sample);
        Assert.Equal(1, onPressure);
        Assert.True(Canvas(view).HasStrokes);
        window.Close();
    }

    /// <summary>A mouse-like tablet has no place on the screen to draw at, so the page doesn't invite it to.</summary>
    [AvaloniaTheory]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", true)]
    [InlineData("OpenTabletDriver.Desktop.Output.RelativeMode", false)]
    public void TheInvitationToDraw_IsThereOnlyWhenThePenCan(string mode, bool invited)
    {
        var (window, view, _) = Page(mode);

        Assert.Equal(invited, view.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Text == "Draw here to try your own.").IsEffectivelyVisible);
        window.Close();
    }
}
