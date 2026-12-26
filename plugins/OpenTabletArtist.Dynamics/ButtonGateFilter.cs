using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.Output;
using OpenTabletDriver.Plugin.Tablet;

namespace OpenTabletArtist.Dynamics;

/// <summary>
/// OpenTabletDriver filter that makes the pen press only while a chosen pen button is held (#471).
/// Without the button, a pen touching the tablet still moves the cursor but reports zero pressure, which
/// every later stage treats as hovering: the tip binding stays released and the output sends no contact.
///
/// <para>The button is taken over by the gate: it is reported as released to everything after this filter,
/// so its own binding (a right click, usually) does not fire during a stroke.</para>
///
/// <para>Order it <em>before</em> the Pen Dynamics filter (also PreTransform). Dynamics smooths position only
/// while the pen is drawing, so it has to see the gated pressure; the other way round it would smooth
/// movement that is meant to be hover.</para>
/// </summary>
[PluginName("OpenTabletArtist - Button Gate")]
public class ButtonGateFilter : IPositionedPipelineElement<IDeviceReport>
{
    [Property("Pen Button"), DefaultPropertyValue(0),
     ToolTip("The pen presses only while this pen button is held (1 = first button). 0 = off.")]
    public int PenButton { get; set; }

    public PipelinePosition Position => PipelinePosition.PreTransform;

    public event Action<IDeviceReport?>? Emit;

    public void Consume(IDeviceReport? value)
    {
        if (PenButton > 0 && value is ITabletReport report)
        {
            int index = PenButton - 1;
            bool held = report.PenButtons is { } buttons && index < buttons.Length && buttons[index];

            if (held)
            {
                // Replace the array, never edit it: some parsers (Wacom IntuosV1) keep a reference to it and
                // reuse it for the next rotation report, which would then look like the button was let go.
                var passedOn = (bool[])report.PenButtons.Clone();
                passedOn[index] = false;
                report.PenButtons = passedOn;
            }
            else
            {
                report.Pressure = 0;
            }
        }

        Emit?.Invoke(value);
    }
}
