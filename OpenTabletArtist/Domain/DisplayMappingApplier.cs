using System;
using System.Linq;
using System.Numerics;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;

namespace OpenTabletArtist.Domain;

/// <summary>
/// Writes a tablet profile's Absolute-mode area mapping to a chosen display, aspect-locked, and finds
/// which display a profile is currently mapped to. Extracted from the tablet settings dialog so the
/// same mapping is applied whether the user picks a display in the dialog or from the system tray's
/// "Switch display" menu (#187). The geometry itself lives in <see cref="AreaMappingCalculator"/>;
/// this just reads/writes OTD's <c>AbsoluteModeSettings</c>.
/// </summary>
public static class DisplayMappingApplier
{
    // Tolerance (px) for matching a stored display area back to an enumerated monitor.
    private const float MatchTolerance = 1.5f;

    /// <summary>
    /// The stored Display-area centre for <paramref name="display"/>, given the full
    /// <paramref name="displays"/> set. OTD's Display area is in <em>0-based virtual-desktop</em>
    /// coordinates: the desktop's min (top-left-most) corner is the origin, so each monitor's position
    /// is its raw virtual-desktop position shifted by <c>-min</c>. Writing the raw monitor centre
    /// (<c>monitor.X + width/2</c>) only matched when the desktop origin was already (0,0) — i.e. the
    /// top-left-most monitor sat at 0. With a monitor at a negative offset (e.g. the primary not being
    /// top-left, which duplicating displays can produce) the raw centre landed the mapping off to the
    /// left / onto the wrong display. Shifting by <c>-min</c> places it correctly, matching OTD's own
    /// area diagram (which draws the desktop from its min corner). (#displaydup)
    /// </summary>
    public static (float X, float Y) MappedCenter(DisplayInfo display, IReadOnlyList<DisplayInfo> displays)
    {
        float minX = displays is { Count: > 0 } ? displays.Min(d => d.X) : display.X;
        float minY = displays is { Count: > 0 } ? displays.Min(d => d.Y) : display.Y;
        return (
            display.X - minX + display.Width / 2f,
            display.Y - minY + display.Height / 2f);
    }

    /// <summary>
    /// The screen position of OTD's virtual-desktop origin: the top-left-most monitor corner. Everything OTD
    /// stores or computes in its Absolute-mode space — the Display area, and
    /// <see cref="AbsolutePositionMapper.MapToDesktop"/>'s result — is 0-based from this corner (see
    /// <see cref="MappedCenter"/>), so add it to get a true screen coordinate (what
    /// <c>Visual.PointToScreen</c> speaks). It is (0,0) unless a monitor sits left of / above the primary.
    /// </summary>
    public static Vector2 DesktopOrigin(IReadOnlyList<DisplayInfo> displays) =>
        displays is { Count: > 0 }
            ? new Vector2(displays.Min(d => d.X), displays.Min(d => d.Y))
            : Vector2.Zero;

    /// <summary>
    /// Maps <paramref name="profile"/>'s active area to <paramref name="display"/>: the display area
    /// becomes the whole monitor and the tablet area becomes the largest centered sub-area matching
    /// the monitor's aspect ratio (so the 1:1 mapping is undistorted). Uses <paramref name="digitizer"/>
    /// as the full tablet size, falling back to the profile's current tablet width/height.
    /// <paramref name="displays"/> is the full monitor set, needed to place the display area in OTD's
    /// virtual-screen coordinates (see <see cref="MappedCenter"/>).
    /// </summary>
    /// <returns>true if a full mapping was written; false if the profile has no Absolute settings or
    /// the dimensions are degenerate (in which case only the display area may have been set).</returns>
    public static bool ApplyToProfile(Profile profile, (float Width, float Height)? digitizer,
        DisplayInfo display, IReadOnlyList<DisplayInfo> displays)
    {
        var abs = profile.AbsoluteModeSettings;
        if (abs == null) return false;

        // Display area = the full selected monitor, centre-positioned the way OTD's own UX stores it.
        var (cx, cy) = MappedCenter(display, displays);
        abs.Display.Width = display.Width;
        abs.Display.Height = display.Height;
        abs.Display.X = cx;
        abs.Display.Y = cy;

        // Start from the full tablet digitizer area (fall back to the profile's stored area).
        float fullWidth = digitizer?.Width ?? abs.Tablet.Width;
        float fullHeight = digitizer?.Height ?? abs.Tablet.Height;
        if (fullWidth <= 0 || fullHeight <= 0 || display.Width <= 0 || display.Height <= 0)
            return false;

        // Honour any active-area rotation so re-applying a mapping keeps the rotated fit (#199).
        int rot = (((int)System.Math.Round(abs.Tablet.Rotation) % 360) + 360) % 360;
        var area = AreaMappingCalculator.FitForRotation(fullWidth, fullHeight, display.Width, display.Height, rot);
        abs.Tablet.Width = area.Width;
        abs.Tablet.Height = area.Height;
        abs.Tablet.X = area.X;
        abs.Tablet.Y = area.Y;
        abs.LockAspectRatio = true;
        return true;
    }

    /// <summary>Set the active-area <paramref name="rotationDeg"/> (0/90/180/270) and re-fit the tablet
    /// area so it still fills the currently-mapped display without distortion — for 90/270 the area
    /// shrinks to the largest that fits the tablet once rotated (#199). Returns true if a rotation was
    /// written (the area is only re-fitted when the profile maps cleanly to a single monitor).
    /// The angle goes to the relative (Mouse-like) settings too: OTD keeps a separate rotation there, and the
    /// Mapping tab has one control for both (#1117).</summary>
    public static bool ApplyRotation(Profile profile, (float Width, float Height)? digitizer,
        int rotationDeg, IReadOnlyList<DisplayInfo> displays)
    {
        var abs = profile.AbsoluteModeSettings;
        if (abs?.Tablet == null) return false;

        abs.Tablet.Rotation = rotationDeg;
        (profile.RelativeModeSettings ??= RelativeModeSettings.GetDefaults()).RelativeRotation = rotationDeg;

        float fullWidth = digitizer?.Width ?? abs.Tablet.Width;
        float fullHeight = digitizer?.Height ?? abs.Tablet.Height;
        var display = CurrentlyMapped(profile, displays);
        if (display == null || fullWidth <= 0 || fullHeight <= 0 || display.Width <= 0 || display.Height <= 0)
            return true; // rotation applied; no clean single-display mapping to re-fit against

        var area = AreaMappingCalculator.FitForRotation(fullWidth, fullHeight, display.Width, display.Height, rotationDeg);
        abs.Tablet.Width = area.Width;
        abs.Tablet.Height = area.Height;
        abs.Tablet.X = area.X;
        abs.Tablet.Y = area.Y;
        abs.LockAspectRatio = true;
        return true;
    }

    /// <summary>Gives a relative (Mouse-like) profile the tablet's rotation when it has none of its own: one turned
    /// in an absolute mode and then switched, or turned before OTA wrote both (#1117). A relative rotation that is
    /// already set is kept, because OTD's own UI can set it separately, and absolute profiles are left alone.</summary>
    public static void FillRelativeRotation(Profile profile)
    {
        if (!OtdHealth.PenOutput.IsRelativeMode(profile.OutputMode?.Path)) return;
        if (profile.AbsoluteModeSettings?.Tablet is not { } tablet) return;
        float rotation = (tablet.Rotation % 360f + 360f) % 360f;
        if (rotation == 0f || profile.RelativeModeSettings is { RelativeRotation: not 0f }) return;
        (profile.RelativeModeSettings ??= RelativeModeSettings.GetDefaults()).RelativeRotation = rotation;
    }

    /// <summary>The display this profile is currently mapped to (a full-monitor match against the
    /// stored display area), or null if it isn't mapped to a whole monitor / has no Absolute settings.</summary>
    public static DisplayInfo? CurrentlyMapped(Profile profile, IReadOnlyList<DisplayInfo> displays) =>
        CurrentlyMapped(profile, displays, displays);

    /// <summary>Which of <paramref name="candidates"/> this profile is mapped to, placing each one on the
    /// whole desktop <paramref name="layout"/>. The two differ when the candidates are some of the displays,
    /// such as a display toggle cycle that leaves one out: OTD's coordinates are 0-based from the top-left of
    /// <em>every</em> connected display, so working that corner out from the candidates alone moves them all
    /// when the top-left-most display is not among them, and the match lands on the wrong one (#1094).</summary>
    public static DisplayInfo? CurrentlyMapped(Profile profile, IReadOnlyList<DisplayInfo> candidates,
        IReadOnlyList<DisplayInfo> layout)
    {
        var disp = profile.AbsoluteModeSettings?.Display;
        if (disp == null) return null;
        foreach (var d in candidates)
        {
            // Match against the same centre ApplyToProfile would store for this monitor.
            var (cx, cy) = MappedCenter(d, layout);
            if (Approx(disp.Width, d.Width) && Approx(disp.Height, d.Height)
                && Approx(disp.X, cx) && Approx(disp.Y, cy))
                return d;
        }
        return null;
    }

    /// <summary>Whether the mapping is the one OTD gives a tablet it has no settings for: the whole tablet onto the box
    /// round every display, gaps included. With one display that is also the mapping to it.</summary>
    public static bool IsDriverDefault(Profile profile, (float Width, float Height)? digitizer,
        IReadOnlyList<DisplayInfo> displays)
    {
        if (profile.AbsoluteModeSettings is not { Display: { } disp, Tablet: { } tablet } || displays.Count == 0) return false;
        float width = displays.Max(d => d.X + d.Width) - displays.Min(d => d.X);
        float height = displays.Max(d => d.Y + d.Height) - displays.Min(d => d.Y);
        if (!Approx(disp.Width, width) || !Approx(disp.Height, height)
            || !Approx(disp.X, width / 2f) || !Approx(disp.Y, height / 2f)) return false;
        // Millimetres, so a far smaller tolerance than for pixels.
        static bool Near(float a, float b) => System.Math.Abs(a - b) <= 0.05f;
        return tablet.Rotation == 0 && (digitizer is not { } full
            || (Near(tablet.Width, full.Width) && Near(tablet.Height, full.Height)
                && Near(tablet.X, full.Width / 2f) && Near(tablet.Y, full.Height / 2f)));
    }

    private static bool Approx(float a, float b) => System.Math.Abs(a - b) <= MatchTolerance;

    /// <summary>
    /// Classify a profile's stored Absolute-mode display mapping for predictability, so the UI can flag
    /// an unusual or broken mapping instead of silently rendering it. The stored Display area is the
    /// output region in 0-based virtual-desktop coordinates (X/Y is its <em>centre</em>; see
    /// <see cref="MappedCenter"/>). Coverage is measured against the union of connected monitors:
    /// <list type="bullet">
    /// <item><see cref="DisplayMappingValidity.Clean"/> — the area matches one whole monitor.</item>
    /// <item><see cref="DisplayMappingValidity.Custom"/> — fully on-screen but not a single monitor
    /// (a sub-region, or spanning several).</item>
    /// <item><see cref="DisplayMappingValidity.OffScreen"/> — part of the area falls outside every
    /// monitor, so the pen maps to space with no screen there.</item>
    /// <item><see cref="DisplayMappingValidity.None"/> — no (or degenerate) mapping / no displays.</item>
    /// </list>
    /// </summary>
    public static DisplayMappingValidity ClassifyMapping(Profile profile, IReadOnlyList<DisplayInfo> displays) =>
        (DisplayMappingValidity)OtdHealth.Collector.ProfileInspector.ClassifyMapping(profile,
            displays.Select(d => new OtdHealth.Collector.DisplayBounds(d.X, d.Y, d.Width, d.Height)).ToArray());



}

/// <summary>The stored display-output rectangle in 0-based virtual-desktop coordinates (top-left origin,
/// the same space the display diagram lays monitors out in). Lets the mapping diagram overlay where the
/// tablet actually maps — and, for an off-screen/custom mapping, how it sits relative to the monitors.</summary>
public readonly record struct MappedOutputArea(double Left, double Top, double Width, double Height);


/// <summary>How a tablet's stored Absolute-mode display mapping relates to the connected monitors
/// (see <see cref="DisplayMappingApplier.ClassifyMapping"/>).</summary>
public enum DisplayMappingValidity
{
    /// <summary>No mapping to assess (no Absolute settings, a degenerate area, or no displays).</summary>
    None,
    /// <summary>Maps to exactly one whole monitor — the standard case.</summary>
    Clean,
    /// <summary>Fully on-screen but not a single monitor (a sub-region or spanning several).</summary>
    Custom,
    /// <summary>Part of the mapped area falls outside every monitor — the pen hits off-screen dead zones.</summary>
    OffScreen,
}
