namespace OpenTabletArtist.Domain;

/// <summary>A point or direction in the pen picture's space: the tablet's own axes (X right, Y toward you) and Z up
/// off its surface.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator *(Vec3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
}

/// <summary>
/// How a pen stands on the tablet, for the orientation tab's 3D picture: its tip at the origin, leaning by the azimuth
/// and altitude <see cref="TiltGeometry"/> uses, and turned about its own length by the barrel rotation. Angles are
/// degrees. Rotation is measured as if the upright pen had been tipped over without rolling it, so 0° is toward the
/// tablet's right when the pen is upright, the angle grows clockwise seen from above, and nothing jumps as the pen
/// passes through upright.
/// </summary>
public readonly struct PenPose
{
    private const double Deg2Rad = Math.PI / 180.0;
    private readonly Vec3 _zero, _quarter;

    public PenPose(double azimuthDeg, double altitudeDeg)
    {
        double up = Math.Sin(altitudeDeg * Deg2Rad), over = Math.Cos(altitudeDeg * Deg2Rad);
        double ca = Math.Cos(azimuthDeg * Deg2Rad), sa = Math.Sin(azimuthDeg * Deg2Rad);
        Axis = new Vec3(over * ca, over * sa, up);
        _zero = Tip(1, 0);
        _quarter = Tip(0, 1);

        // A flat direction carried along as the upright pen tips over: only its part along the lean changes.
        Vec3 Tip(double x, double y)
        {
            double along = x * ca + y * sa;
            return new Vec3(x + (up - 1) * along * ca, y + (up - 1) * along * sa, -over * along);
        }
    }

    /// <summary>The direction from the tip up the barrel, a unit vector.</summary>
    public Vec3 Axis { get; }

    /// <summary>The direction out of the side of the barrel at a rotation, a unit vector square to the axis.</summary>
    public Vec3 Side(double rotationDeg) =>
        _zero * Math.Cos(rotationDeg * Deg2Rad) + _quarter * Math.Sin(rotationDeg * Deg2Rad);

    /// <summary>A point <paramref name="radius"/> out from the barrel's centre line, <paramref name="along"/> from
    /// the tip, on the side that faces <paramref name="rotationDeg"/>.</summary>
    public Vec3 At(double along, double rotationDeg, double radius) => Axis * along + Side(rotationDeg) * radius;
}
