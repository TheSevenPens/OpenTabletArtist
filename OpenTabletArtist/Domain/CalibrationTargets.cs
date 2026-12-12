using System.Collections.Generic;

namespace OpenTabletArtist.Domain;

/// <summary>
/// Where the calibration screen puts its targets, normalized to the display (0..1). Shared by the real capture
/// and the developer page's simulated calibrations, so a simulated 9-point calibration has its points exactly
/// where a real one would.
/// </summary>
public static class CalibrationTargets
{
    /// <summary>The four corners, inset 10%, in the order they are tapped: top-left, top-right, bottom-right,
    /// bottom-left.</summary>
    public static List<(double X, double Y)> Corners() => new() { (0.1, 0.1), (0.9, 0.1), (0.9, 0.9), (0.1, 0.9) };

    /// <summary>A <paramref name="cols"/> by <paramref name="rows"/> lattice inset 8%, row-major.</summary>
    public static List<(double X, double Y)> Grid(int cols, int rows)
    {
        var list = new List<(double X, double Y)>(cols * rows);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                double x = cols <= 1 ? 0.5 : 0.08 + 0.84 * c / (cols - 1);
                double y = rows <= 1 ? 0.5 : 0.08 + 0.84 * r / (rows - 1);
                list.Add((x, y));
            }
        return list;
    }

    /// <summary>The targets for a capture of <paramref name="points"/> taps, as the calibration tab offers them:
    /// 4 is the corners, 9 a 3x3 grid, 25 a 5x5 grid. Null for any other count.</summary>
    public static List<(double X, double Y)>? ForPoints(int points) => points switch
    {
        4 => Corners(),
        9 => Grid(3, 3),
        25 => Grid(5, 5),
        _ => null,
    };
}
