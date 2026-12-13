using System;
using System.Numerics;

namespace OpenTabletArtist.Domain;

/// <summary>Tablet digitizer geometry needed to scale raw report units to millimetres.</summary>
public readonly record struct TabletDigitizerSpec(float Width, float Height, float MaxX, float MaxY);

/// <summary>An OTD area (tablet input or display output), positioned by its <em>centre</em> — the
/// same convention as OTD's <c>Area</c> (its <c>Position</c> is the centre).</summary>
public readonly record struct MappingArea(float CenterX, float CenterY, float Width, float Height, float Rotation = 0);

/// <summary>
/// Replicates OpenTabletDriver's Absolute-mode transform (<c>AbsoluteOutputMode</c>) so the Test tab
/// can map a raw tablet position to the on-screen pixel where the pen points — independently of the
/// Windows Ink output stage. Mirrors OTD's exact matrix (pinned in the submodule); kept pure so it's
/// unit-tested against known cases to guard against drift.
/// </summary>
public static class AbsolutePositionMapper
{
    /// <summary>Build the raw-tablet-units → virtual-desktop-pixels matrix (OTD's
    /// <c>CalculateTransformation</c>, byte for byte).</summary>
    public static Matrix3x2 CreateMatrix(TabletDigitizerSpec digitizer, MappingArea input, MappingArea output)
    {
        // Raw tablet units → millimetres.
        var res = Matrix3x2.CreateScale(digitizer.Width / digitizer.MaxX, digitizer.Height / digitizer.MaxY);
        // Centre on the input (tablet) area.
        res *= Matrix3x2.CreateTranslation(-input.CenterX, -input.CenterY);
        // Tablet-area rotation.
        res *= Matrix3x2.CreateRotation((float)(-input.Rotation * Math.PI / 180));
        // Millimetres → output (display) pixels.
        res *= Matrix3x2.CreateScale(output.Width / input.Width, output.Height / input.Height);
        // Into virtual-desktop coordinates.
        res *= Matrix3x2.CreateTranslation(output.CenterX, output.CenterY);
        return res;
    }

    /// <summary>The top-left of the output area in OTD's virtual-desktop space: 0-based from the top-left of all
    /// connected displays, the space <see cref="MapToDesktop"/> answers in. For a whole-display mapping it is
    /// where that display starts in OTD's space, which is not its screen position whenever a display sits left
    /// of or above the primary. Every calibration path turns OTD coordinates into display-relative ones with
    /// this, never with the display's screen position (#140, #1098).</summary>
    public static System.Numerics.Vector2 OutputOrigin(MappingArea output) =>
        new(output.CenterX - output.Width / 2, output.CenterY - output.Height / 2);

    /// <summary>How many millimetres of the tablet's surface one output pixel covers, across and down the screen:
    /// the input area's size over the output's. Lengths only, so a rotated mapping gives the same answer.</summary>
    public static (float X, float Y) MmPerPixel(MappingArea input, MappingArea output) =>
        output.Width > 0 && output.Height > 0 ? (input.Width / output.Width, input.Height / output.Height) : (0, 0);

    /// <summary>Map a raw tablet point to a virtual-desktop pixel. Returns null when the inputs are
    /// degenerate, or when <paramref name="areaLimiting"/> is on and the point falls outside the
    /// output rect (matching OTD, where limiting drops the report). Clamps to the output rect when
    /// <paramref name="areaClipping"/> is on.</summary>
    public static Vector2? MapToDesktop(Vector2 raw, TabletDigitizerSpec digitizer,
        MappingArea input, MappingArea output, bool areaClipping, bool areaLimiting)
    {
        if (digitizer.MaxX <= 0 || digitizer.MaxY <= 0 || input.Width <= 0 || input.Height <= 0) return null;

        var pos = Vector2.Transform(raw, CreateMatrix(digitizer, input, output));

        var half = new Vector2(output.Width / 2, output.Height / 2);
        var center = new Vector2(output.CenterX, output.CenterY);
        var clamped = Vector2.Clamp(pos, center - half, center + half);

        if (areaLimiting && clamped != pos) return null;
        if (areaClipping) pos = clamped;
        return pos;
    }

    /// <summary>Map a virtual-desktop pixel back to raw tablet units — the inverse of
    /// <see cref="MapToDesktop"/> (no clipping/limiting). Used by calibration (#127) to find the raw
    /// position that *should* land on a given on-screen target. Returns null when the inputs are
    /// degenerate or the transform isn't invertible.</summary>
    public static Vector2? MapFromDesktop(Vector2 desktopPx, TabletDigitizerSpec digitizer,
        MappingArea input, MappingArea output)
    {
        if (digitizer.MaxX <= 0 || digitizer.MaxY <= 0 || input.Width <= 0 || input.Height <= 0) return null;
        if (!Matrix3x2.Invert(CreateMatrix(digitizer, input, output), out var inverse)) return null;
        return Vector2.Transform(desktopPx, inverse);
    }
}
