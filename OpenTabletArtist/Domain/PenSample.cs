namespace OpenTabletArtist.Domain;

/// <summary>
/// One pen reading fed to the Test canvas, normalized so the canvas doesn't care which source
/// produced it. <see cref="X"/>/<see cref="Y"/> are 0..1 across the drawing surface;
/// <see cref="Pressure"/> is 0..1; tilt/twist are in degrees. <see cref="RawX"/>/<see cref="RawY"/>
/// carry the source's pre-normalization coordinates (tablet units for Driver input, control DIPs
/// for App input) — shown in the readouts to help debug coordinate mapping.
/// <see cref="HoverDistance"/> is the driver's 0–255 hover height (null for App input and for
/// tablets/reports that don't carry proximity data).
/// <see cref="Timestamp"/> is when the daemon event reached the app, in <c>Stopwatch</c> ticks (0 =
/// unstamped) — taken before the sample is queued to the UI thread, so report-rate measurement isn't
/// skewed by UI scheduling.
/// <see cref="RawPressure"/> is the device's own pressure count (<see cref="Pressure"/> is that over the tablet's
/// maximum, clamped); <see cref="HasTilt"/> is whether the report carried tilt at all, so tilt 0 can be told apart
/// from tilt the tablet does not measure. Both are 0/false for hand-built samples.
/// <see cref="HasTwist"/> is whether the report carried barrel rotation (pens such as Wacom's Art Pen), so a twist
/// of 0 can be told apart from a pen that doesn't measure it.
/// </summary>
public readonly record struct PenSample(
    double X,
    double Y,
    double RawX,
    double RawY,
    double Pressure,
    double TiltX,
    double TiltY,
    double Twist,
    bool IsDown,
    int? HoverDistance = null,
    long Timestamp = 0,
    double RawPressure = 0,
    bool HasTilt = false,
    bool HasTwist = false,
    uint PenButtons = 0)
{
    /// <summary>Whether this sample can press with the button gate set to <paramref name="gateButton"/> (#471):
    /// always when it is 0 (off), else only while that button, counted from 1, is held. The daemon sends its
    /// reports before any filter runs, so the app's previews apply the gate filter's rule themselves.</summary>
    public bool PassesGate(int gateButton) =>
        gateButton <= 0 || (gateButton <= 32 && (PenButtons >> (gateButton - 1) & 1) != 0);
}

/// <summary>Where the Test canvas gets its pen data.</summary>
public enum PenInputSourceKind
{
    /// <summary>OS pointer input (Windows Ink) — what a drawing app actually receives.</summary>
    App,
    /// <summary>The OTD daemon's DeviceReport stream — the driver's view, before the output stage.</summary>
    Driver,
}

/// <summary>How the Test canvas renders a pen reading (mirrors the web tablet tester's modes).</summary>
public enum PenBrushMode
{
    PressureToSize,
    AzimuthToRotation,
    AltitudeToSize,
    TwistToRotation,
    /// <summary>A small crosshair at every report while the pen touches: black, every tenth one red.</summary>
    Reports,
    PointerOnly,
}
