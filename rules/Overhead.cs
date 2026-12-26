namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie): THE OVERHEAD VIEW's camera - the 3D view's free camera held above a point
/// of the ground, looking north and down at it, and the maths between its picture and the world: where a world point
/// lands on the game's 320 x 140 view (Project), and what ground lies under a pixel of it (Pick). The lens is the game's
/// own (256 pixels' focal length, the eye line on row $2E, heights drawn at half), as View3D.Relative and the card's
/// shaders place the world. Reads the world; changes nothing.</summary>
public static class Overhead
{
    public const double Pitch = 0.5;                        // radians down from level. The lens draws heights at half, so the picture
                                                            // looks steeper than this: its middle row sees the ground as from about 53 degrees up
    public const int Lowest = 1000, Highest = 21000, Start = 5300;   // the eye's height over the ground it looks at (drawn at half);
                                                            // at this pitch the eye stands half as far again from that ground as at 0.9, so two thirds of 1500, 32000, 8000
    public const int EyeRow = 0x2E, Focal = 256, MidX = 160, MidRow = 70;

    public readonly record struct View((double X, double Y, double Z) Eye, double Yaw, double Pitch);

    /// <summary>The camera looking at ground point (fx, fz) from height up: that point on the view's middle row.</summary>
    public static View Over(Ground g, double fx, double fz, double height)
    {
        var down = Pitch + Math.Atan((MidRow - EyeRow) / (double)Focal);     // the middle row looks this far down
        var back = height / 2 / Math.Tan(down);                             // heights are drawn at half
        return new((fx, g.Height((ushort)Math.Clamp(fx, 0, 65535), (ushort)Math.Clamp(fz, 0, 65535)) + height, fz - back), 0, Pitch);
    }

    /// <summary>World point (x, height y, z) on the game's view: its column and row, or null behind the eye.</summary>
    public static (double X, double Y)? Project(View v, double x, double y, double z)
    {
        var (rx, ry, rz) = View3D.Relative(v.Eye, v.Yaw, v.Pitch, x, y, z);
        if (rz >= -1) return null;                                          // -z is ahead
        return (MidX - Focal * rx / rz, EyeRow + Focal * ry / rz);
    }

    /// <summary>The world direction through the view's pixel (sx, sy): a step along it in world units (x, height, z north).</summary>
    public static (double X, double Y, double Z) Ray(View v, double sx, double sy)
    {
        double xc = (sx - MidX) / Focal, yc = (EyeRow - sy) / Focal, zc = -1;   // camera space: x right, y up (half heights), -z ahead
        double cp = Math.Cos(v.Pitch), sp = Math.Sin(v.Pitch), c = Math.Cos(v.Yaw), s = Math.Sin(v.Yaw);
        double dy = cp * yc + sp * zc, z1 = -sp * yc + cp * zc;             // Relative's tilt undone
        double dx = c * xc + s * z1, dz = -s * xc + c * z1;                 // and its turn
        return (dx, 2 * dy, -dz);
    }

    /// <summary>The ground under the view's pixel: the ray walked out till it is under the land, then halved in; null when it
    /// leaves the map or never comes down.</summary>
    public static (int X, int Z)? Pick(View v, Ground g, double sx, double sy)
    {
        var (dx, dy, dz) = Ray(v, sx, sy);
        if (dy >= 0) return null;
        var len = Math.Sqrt(dx * dx + dz * dz + dy * dy / 4);
        (dx, dy, dz) = (dx / len, dy / len, dz / len);
        bool Under(double t, out double x, out double z)
        {
            (x, z) = (v.Eye.X + dx * t, v.Eye.Z + dz * t);
            if (x < 0 || z < 0 || x > 65535 || z > 65535) return false;
            return v.Eye.Y + dy * t <= g.Height((ushort)x, (ushort)z);
        }
        const double step = 48;
        for (double t = step; t < 60000; t += step)
        {
            if (!Under(t, out _, out _)) continue;
            double lo = t - step, hi = t;
            for (var k = 0; k < 8; k++) { var mid = (lo + hi) / 2; if (Under(mid, out _, out _)) hi = mid; else lo = mid; }
            Under(hi, out var x, out var z);
            return ((int)Math.Round(x), (int)Math.Round(z));
        }
        return null;
    }

    /// <summary>What the card must draw for this view: the view-distance wedge (ViewDistance.Turn, looking north) that
    /// holds the ground the picture's four corners see - taken down to height 0, under any ground - and the rows it runs to.</summary>
    public static (ViewDistance.Turn Turn, int Rows) Cover(View v, Ground g)
    {
        double back = 0, far = 0;
        const int floor = 0;                                                // the lowest the ground goes: the widest the picture can see
        foreach (var (sx, sy) in new[] { (0.0, 0.0), (319.0, 0.0), (0.0, 139.0), (319.0, 139.0) })
        {
            var (dx, dy, dz) = Ray(v, sx, sy);
            var t = dy < 0 ? (v.Eye.Y - floor) / -dy : 0;                   // down to the ground under the eye's own height
            double ahead = dz * t, side = Math.Abs(dx * t);
            far = Math.Max(far, ahead);
            back = Math.Max(back, side / 0.625 - ahead);                    // the wedge's point this far behind the eye holds it
        }
        back += 1024;
        return (new ViewDistance.Turn(v.Eye.X, v.Eye.Z - back, 0), Math.Max(8, (int)Math.Ceiling((far + back) / 512 + 0.75) + 2));   // 8 at least: at the original's 7 the card draws nothing kept on the map
    }
}
