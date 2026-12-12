using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The Reports brush marks every report the pen makes while touching with a small crosshair: black, and
/// every tenth one red.</summary>
public class ReportsBrushTests
{
    private const int Size = 400;

    private static (Window Window, PenTestCanvas Canvas) Show()
    {
        var canvas = new PenTestCanvas { BrushMode = PenBrushMode.Reports, Width = Size, Height = Size };
        var window = new Window { Content = canvas, Width = Size, Height = Size };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, canvas);
    }

    private static PenSample At(int i, bool down = true) =>
        new(X: (20 + i * 15) / (double)Size, Y: 0.5, RawX: 0, RawY: 0, Pressure: down ? 0.5 : 0, TiltX: 0, TiltY: 0,
            Twist: 0, IsDown: down);

    /// <summary>The colour at a report's centre, and at the end of its right arm.</summary>
    private static ((byte B, byte G, byte R) Centre, (byte B, byte G, byte R) Arm) Mark(
        (byte[] Bgra, int Width, int Height) snap, int i)
    {
        (byte, byte, byte) At(int x, int y)
        {
            var o = (y * snap.Width + x) * 4;
            return (snap.Bgra[o], snap.Bgra[o + 1], snap.Bgra[o + 2]);
        }
        int cx = 20 + i * 15, cy = Size / 2;
        return (At(cx, cy), At(cx + (int)PenTestCanvas.ReportCrossArm - 1, cy));
    }

    [AvaloniaFact]
    public void EveryReport_GetsABlackCrosshair_AndEveryTenthARedOne()
    {
        var (window, canvas) = Show();
        for (var i = 0; i < 20; i++) Assert.True(canvas.AddSample(At(i)), $"report {i + 1} put a mark down");
        var snap = canvas.Snapshot()!.Value;

        for (var i = 0; i < 20; i++)
        {
            var (centre, arm) = Mark(snap, i);
            var expected = (i + 1) % PenTestCanvas.ReportCrossEvery == 0 ? ((byte)0, (byte)0, (byte)255) : ((byte)0, (byte)0, (byte)0);
            Assert.Equal(expected, centre);
            Assert.Equal(expected, arm);
        }
        Assert.Equal(20, canvas.ReportCrossCount);
        window.Close();
    }

    /// <summary>Hovering marks nothing and isn't counted; only reports while the pen touches are.</summary>
    [AvaloniaFact]
    public void HoverReports_MarkNothing_AndDontCount()
    {
        var (window, canvas) = Show();
        var blank = canvas.Snapshot()!.Value.Bgra.ToArray();

        Assert.False(canvas.AddSample(At(0, down: false)));
        Assert.Equal(blank, canvas.Snapshot()!.Value.Bgra);
        Assert.Equal(0, canvas.ReportCrossCount);
        window.Close();
    }

    /// <summary>Clearing the canvas starts the count again, so the next tenth crosshair is ten reports on.</summary>
    [AvaloniaFact]
    public void Clearing_StartsTheCountAgain()
    {
        var (window, canvas) = Show();
        for (var i = 0; i < 7; i++) canvas.AddSample(At(i));
        canvas.Clear();
        Assert.Equal(0, canvas.ReportCrossCount);

        for (var i = 0; i < 10; i++) canvas.AddSample(At(i));
        var snap = canvas.Snapshot()!.Value;
        Assert.Equal(((byte)0, (byte)0, (byte)0), Mark(snap, 2).Centre);   // would be red if the count had carried on
        Assert.Equal(((byte)0, (byte)0, (byte)255), Mark(snap, 9).Centre);
        window.Close();
    }
}
