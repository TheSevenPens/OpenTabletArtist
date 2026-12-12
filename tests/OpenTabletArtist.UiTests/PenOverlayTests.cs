using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>Scribble's crosshair is an annotation on its own layer over the canvas, not part of the ink, and the
/// driver's reports reach the UI thread in batches rather than one job each.</summary>
public class PenOverlayTests
{
    private sealed class Daemon : IDaemonDebugSession
    {
        public event Action<JObject>? DeviceReport;
        public Task SetTabletDebugAsync(bool enabled) => Task.CompletedTask;
        public void Emit(JObject report) => DeviceReport?.Invoke(report);
    }

    private static JObject Report(double x) => new()
    {
        ["Tablet"] = new JObject
        {
            ["Properties"] = new JObject
            {
                ["Name"] = "Wacom PTK-470",
                ["Specifications"] = new JObject
                {
                    ["Digitizer"] = new JObject { ["Width"] = 152.0, ["Height"] = 95.0, ["MaxX"] = 15200.0, ["MaxY"] = 9500.0 },
                    ["Pen"] = new JObject { ["MaxPressure"] = 1023.0 },
                },
            },
        },
        ["Data"] = new JObject { ["Position"] = new JObject { ["X"] = x, ["Y"] = 100.0 }, ["Pressure"] = 0.0 },
    };

    private static (Window Window, TestView View, TestViewModel Model) Show()
    {
        var profile = new Profile { OutputMode = TestOtd.Output(), Tablet = "Wacom PTK-670" };
        var data = new FakeDeviceData { Profiles = [new ProfileItem(profile, IsDetected: true, LastSeen: null)] };
        var vm = new TestViewModel(new Daemon(), data);
        data.RaiseDataLoaded();
        var view = new TestView { DataContext = vm };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view, vm);
    }

    // --- The overlay ---------------------------------------------------------------------------------------

    /// <summary>The overlay lies exactly over the paint canvas, above it, and lets the pointer through.</summary>
    [AvaloniaFact]
    public void TheOverlay_CoversTheCanvasExactly_AboveIt_AndIgnoresThePointer()
    {
        var (window, view, _) = Show();
        var canvas = view.FindControl<PenTestCanvas>("PaintCanvas")!;
        var overlay = view.FindControl<PenOverlay>("Overlay")!;

        Assert.Equal(canvas.TranslatePoint(default, view), overlay.TranslatePoint(default, view));
        Assert.Equal(canvas.Bounds.Size, overlay.Bounds.Size);
        var layers = ((Panel)canvas.Parent!).Children;
        Assert.True(layers.IndexOf(overlay) > layers.IndexOf(canvas), "the overlay is drawn over the canvas");
        Assert.False(overlay.IsHitTestVisible);
        window.Close();
    }

    /// <summary>The crosshair is shown and hidden on the overlay; the canvas has no crosshair of its own.</summary>
    [AvaloniaFact]
    public void TheCrosshair_LivesOnTheOverlay()
    {
        var overlay = new PenOverlay();
        Assert.Null(overlay.Crosshair);
        overlay.ShowCrosshair(new Point(40, 30));
        Assert.Equal(new Point(40, 30), overlay.Crosshair);
        overlay.HideCrosshair();
        Assert.Null(overlay.Crosshair);

        var canvasState = typeof(PenTestCanvas).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Where(f => f.Name.Contains("cursor", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(canvasState);
    }

    /// <summary>Switching away from the crosshair brush takes the crosshair away at once.</summary>
    [AvaloniaFact]
    public void LeavingTheCrosshairBrush_HidesTheCrosshair()
    {
        var (window, view, vm) = Show();
        var overlay = view.FindControl<PenOverlay>("Overlay")!;
        vm.BrushMode = PenBrushMode.PointerOnly;
        overlay.ShowCrosshair(new Point(10, 10));

        vm.BrushMode = PenBrushMode.PressureToSize;
        Assert.Null(overlay.Crosshair);
        window.Close();
    }

    // --- The Tilt Azimuth brush's ellipse ------------------------------------------------------------------

    private static PenSample Tilted(double tiltX, double tiltY) =>
        new(X: 0.5, Y: 0.5, RawX: 0, RawY: 0, Pressure: 0, TiltX: tiltX, TiltY: tiltY, Twist: 0, IsDown: false);

    /// <summary>The ellipse points the way the pen leans (0 toward +X, turning toward +Y), with the stamp's
    /// proportions at twice its size.</summary>
    [AvaloniaTheory]
    [InlineData(30, 0, 0)]
    [InlineData(0, 30, 90)]
    [InlineData(-30, 0, 180)]
    [InlineData(0, -30, 270)]
    [InlineData(30, 30, 45)]
    public void TheAzimuthEllipse_PointsTheWayThePenLeans(double tiltX, double tiltY, double azimuth)
    {
        var mark = PenOverlay.AzimuthMarkFor(new Point(50, 60), tiltX, tiltY);

        Assert.Equal(new Point(50, 60), mark.Center);
        Assert.Equal(azimuth, mark.AngleDeg, 0.01);
        Assert.True(mark.ShowsDirection);
        Assert.Equal(PenTestCanvas.OvalBrushRadius * 2, mark.RadiusY, 0.001);
        Assert.Equal(PenTestCanvas.OvalBrushRadius * PenTestCanvas.OvalBrushElongation * 2, mark.RadiusX, 0.001);
    }

    /// <summary>An upright pen has no lean, so the ellipse shows no direction.</summary>
    [AvaloniaFact]
    public void AnUprightPen_ShowsNoDirection() =>
        Assert.False(PenOverlay.AzimuthMarkFor(default, 0, 0).ShowsDirection);

    /// <summary>The Barrel Rotation brush's ellipse turns with the barrel; a pen without rotation shows no direction.
    /// </summary>
    [AvaloniaFact]
    public void TheTwistEllipse_TurnsWithTheBarrel()
    {
        var mark = PenOverlay.TwistMarkFor(new Point(5, 6), 135, hasTwist: true);
        Assert.Equal(135, mark.AngleDeg);
        Assert.True(mark.ShowsDirection);
        Assert.Equal(PenOverlay.AzimuthMarkFor(new Point(5, 6), 30, 0) with { AngleDeg = 135 }, mark);  // same size

        Assert.False(PenOverlay.TwistMarkFor(default, 0, hasTwist: false).ShowsDirection);
    }

    /// <summary>The Full Tilt brush's ellipse is twice its stamp: a circle with the pen upright, showing no
    /// direction, and longer along the lean the further the pen tilts.</summary>
    [AvaloniaFact]
    public void TheFullTiltEllipse_GrowsAlongTheLean_AsThePenTilts()
    {
        var upright = PenOverlay.FullTiltMarkFor(default, 0, 0);
        Assert.Equal(PenTestCanvas.FullTiltBrushRadius * 2, upright.RadiusX, 0.001);
        Assert.Equal(upright.RadiusX, upright.RadiusY, 0.001);
        Assert.False(upright.ShowsDirection);

        var previous = upright.RadiusX;
        foreach (var tilt in new[] { 10.0, 25, 40, 55, 70 })
        {
            var mark = PenOverlay.FullTiltMarkFor(default, 0, tilt);
            Assert.True(mark.RadiusX > previous, $"tilted {tilt}°, the ellipse is longer than at less tilt");
            Assert.Equal(upright.RadiusY, mark.RadiusY, 0.001);
            Assert.Equal(90, mark.AngleDeg, 0.01);   // along the lean, as the other tilt brush
            Assert.True(mark.ShowsDirection);
            Assert.Equal(mark.RadiusY * PenTestCanvas.FullTiltElongation(0, tilt), mark.RadiusX, 0.001);  // the stamp's shape
            previous = mark.RadiusX;
        }
    }

    /// <summary>Each brush shows its own annotation, hovering or drawing, and none off the canvas: the ellipse with
    /// the Tilt Azimuth brush, the crosshair with the crosshair brush, nothing with the others.</summary>
    [AvaloniaFact]
    public void EachBrush_ShowsItsOwnAnnotation()
    {
        var (window, view, vm) = Show();
        var overlay = view.FindControl<PenOverlay>("Overlay")!;
        var at = new Point(100, 80);

        vm.BrushMode = PenBrushMode.AzimuthToRotation;
        view.ShowAnnotations(Tilted(0, 30), at);
        Assert.Equal(90, overlay.Orientation!.AngleDeg, 0.01);
        Assert.Equal(at, overlay.Orientation.Center);
        Assert.Null(overlay.Crosshair);

        vm.BrushMode = PenBrushMode.PointerOnly;
        Assert.Null(overlay.Orientation);   // gone as soon as the brush changes
        view.ShowAnnotations(Tilted(0, 30), at);
        Assert.Equal(at, overlay.Crosshair);
        Assert.Null(overlay.Orientation);

        vm.BrushMode = PenBrushMode.AltitudeToSize;
        view.ShowAnnotations(Tilted(0, 30), at);
        Assert.Equal(PenOverlay.FullTiltMarkFor(at, 0, 30), overlay.Orientation);
        Assert.Null(overlay.Crosshair);

        vm.BrushMode = PenBrushMode.TwistToRotation;
        view.ShowAnnotations(Tilted(0, 30) with { Twist = 200, HasTwist = true }, at);
        Assert.Equal(200, overlay.Orientation!.AngleDeg, 0.01);   // the barrel's turn, not the lean
        Assert.Null(overlay.Crosshair);

        vm.BrushMode = PenBrushMode.PressureToSize;
        view.ShowAnnotations(Tilted(0, 30), at);
        Assert.Null(overlay.Crosshair);
        Assert.Null(overlay.Orientation);

        vm.BrushMode = PenBrushMode.AzimuthToRotation;
        view.ShowAnnotations(Tilted(0, 30), at);
        view.ShowAnnotations(Tilted(0, 30), at: null);   // the pen left the canvas
        Assert.Null(overlay.Orientation);
        window.Close();
    }

    // --- Batched hand-off ----------------------------------------------------------------------------------

    /// <summary>A burst of reports posts one job to the UI thread, which still raises every sample, in order.</summary>
    [AvaloniaFact]
    public async Task ABurstOfReports_ReachesTheUiAsOneBatch_EverySampleInOrder()
    {
        var daemon = new Daemon();
        var source = new DaemonPenInputSource(daemon);
        await source.StartAsync();
        var got = new List<double>();
        source.Sample += s => got.Add(s.RawX);

        for (var i = 0; i < 50; i++) daemon.Emit(Report(100 + i));
        Assert.Equal(1, source.DrainsPosted);
        Assert.Empty(got);

        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Enumerable.Range(100, 50).Select(i => (double)i), got);

        daemon.Emit(Report(500));
        Assert.Equal(2, source.DrainsPosted);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(500, got[^1]);
    }

    /// <summary>A report that arrives while a batch is being handled waits for the next batch, so a stream
    /// faster than the UI can't keep one job running forever.</summary>
    [AvaloniaFact]
    public async Task AReportArrivingDuringABatch_WaitsForTheNextOne()
    {
        var daemon = new Daemon();
        var source = new DaemonPenInputSource(daemon);
        await source.StartAsync();
        var got = new List<double>();
        source.Sample += s =>
        {
            got.Add(s.RawX);
            if (s.RawX != 100) return;
            // A marker job queued before the new report: it runs between the two batches only if the first
            // batch stops at what it started with.
            Dispatcher.UIThread.Post(() => got.Add(-1));
            daemon.Emit(Report(200));
        };

        daemon.Emit(Report(100));
        daemon.Emit(Report(101));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([100, 101, -1, 200], got);
        Assert.Equal(2, source.DrainsPosted);
    }
}
