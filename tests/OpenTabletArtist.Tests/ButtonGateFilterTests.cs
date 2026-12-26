using System.Collections.Generic;
using System.Numerics;
using OpenTabletArtist.Dynamics;
using OpenTabletDriver.Desktop.Binding;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Tablet;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The button gate (#471), run between OpenTabletDriver's real pressure and binding stages, in the order the
/// daemon builds them (that order is pinned by <see cref="DynamicsFilterAfterPressureRewriteTests"/>).
/// </summary>
public class ButtonGateFilterTests
{
    private const uint MaxPressure = 1000;

    private sealed class RecordingBinding : IStateBinding
    {
        public List<string> Events { get; } = [];
        public void Press(TabletReference tablet, IDeviceReport report) => Events.Add("press");
        public void Release(TabletReference tablet, IDeviceReport report) => Events.Add("release");
    }

    private sealed class Pipeline
    {
        private readonly PressureRewriteFilter _first = new()
        {
            TipPressureThreshold = 1, EraserPressureThreshold = 1, MaxPenPressure = MaxPressure,
        };

        public RecordingBinding Tip { get; } = new();
        public RecordingBinding Button1 { get; } = new();
        public RecordingBinding Button2 { get; } = new();
        private ITabletReport? _last;

        public Pipeline(int gateButton, float positionSmoothing = 0)
        {
            var tablet = new TabletReference(new TabletConfiguration
            {
                Name = "Test tablet",
                Specifications = new TabletSpecifications
                {
                    Digitizer = new DigitizerSpecifications { Width = 100, Height = 50, MaxX = 1000, MaxY = 500 },
                    Pen = new PenSpecifications { MaxPressure = MaxPressure, ButtonCount = 2 },
                },
                DigitizerIdentifiers = [],
            }, []);

            var gate = new ButtonGateFilter { PenButton = gateButton };
            var dynamics = new DynamicsFilter { Tablet = tablet, PositionSmoothing = positionSmoothing };
            var bindings = new BindingHandler(tablet) { Tip = new ThresholdBindingState { Binding = Tip } };
            bindings.PenButtons[0] = new BindingState { Binding = Button1 };
            bindings.PenButtons[1] = new BindingState { Binding = Button2 };

            _first.Emit += gate.Consume;
            gate.Emit += dynamics.Consume;
            dynamics.Emit += bindings.Consume;
            bindings.Emit += r => _last = (ITabletReport)r!;
        }

        public ITabletReport Send(uint pressure, bool[] buttons, float x = 0)
        {
            ITabletReport report = new TabletReport(new byte[8])
            {
                Pressure = pressure, PenButtons = buttons, Position = new Vector2(x, 0),
            };
            _first.Consume(report);
            return _last!;
        }
    }

    [Fact]
    public void PressingWithoutTheButton_MovesButNeverPresses()
    {
        var p = new Pipeline(gateButton: 1);

        var output = p.Send(MaxPressure, [false, false], x: 400);

        Assert.Equal(0u, output.Pressure);
        Assert.Equal(400, output.Position.X);
        Assert.Empty(p.Tip.Events);
    }

    [Fact]
    public void HoldingTheButtonAlone_DoesNotPress()
    {
        var p = new Pipeline(gateButton: 1);

        Assert.Equal(0u, p.Send(0, [true, false]).Pressure);
        Assert.Empty(p.Tip.Events);
    }

    [Fact]
    public void TheButtonStartsAndEndsTheStroke_WhileThePenStaysDown()
    {
        var p = new Pipeline(gateButton: 1);

        p.Send(MaxPressure, [false, false]);
        Assert.Equal(MaxPressure, p.Send(MaxPressure, [true, false]).Pressure);
        Assert.Equal(["press"], p.Tip.Events);

        Assert.Equal(0u, p.Send(MaxPressure, [false, false]).Pressure);
        Assert.Equal(["press", "release"], p.Tip.Events);
    }

    [Fact]
    public void LiftingThePenEndsTheStroke_WhileTheButtonStaysHeld()
    {
        var p = new Pipeline(gateButton: 1);

        p.Send(MaxPressure, [true, false]);
        p.Send(0, [true, false]);

        Assert.Equal(["press", "release"], p.Tip.Events);
    }

    [Fact]
    public void TheGateButtonsOwnBindingIsSilent_AndTheOtherButtonStillWorks()
    {
        var p = new Pipeline(gateButton: 1);

        p.Send(MaxPressure, [true, true]);

        Assert.Empty(p.Button1.Events);
        Assert.Equal(["press"], p.Button2.Events);
    }

    [Fact]
    public void TheParsersButtonArrayIsLeftAlone()
    {
        var p = new Pipeline(gateButton: 1);
        bool[] shared = [true, false];

        // Two reports over one array, as the Wacom IntuosV1 parser builds them.
        p.Send(MaxPressure, shared);
        Assert.Equal(MaxPressure, p.Send(MaxPressure, shared).Pressure);

        Assert.True(shared[0]);
    }

    [Fact]
    public void GatedMovement_IsNotSmoothed()
    {
        var p = new Pipeline(gateButton: 1, positionSmoothing: 0.9f);

        p.Send(MaxPressure, [false, false], x: 0);
        Assert.Equal(1000, p.Send(MaxPressure, [false, false], x: 1000).Position.X);

        // And the stroke starts where the pen is, not dragged in from the movement before it.
        Assert.Equal(500, p.Send(MaxPressure, [true, false], x: 500).Position.X);
    }

    [Fact]
    public void Off_ChangesNothing()
    {
        var p = new Pipeline(gateButton: 0);

        Assert.Equal(MaxPressure, p.Send(MaxPressure, [true, false]).Pressure);
        Assert.Equal(["press"], p.Tip.Events);
        Assert.Equal(["press"], p.Button1.Events);
    }

    [Fact]
    public void AButtonThePenDoesNotHave_NeverPresses()
    {
        var p = new Pipeline(gateButton: 3);

        Assert.Equal(0u, p.Send(MaxPressure, [true, true]).Pressure);
        Assert.Empty(p.Tip.Events);
    }
}
