namespace Hunter.Rules;

/// <summary>
/// ENHANCEMENT (HIT BOXES: TURNED, WorldState.TurnedBoxes): a thing's hit box turned with it. The original's box is half
/// its model's width and length (+$6E / +$72, SetCollisionBox $334A) and always stands along the map's axes, whichever
/// way the thing faces: a car driving east keeps the box it has facing north. Here the same half sizes stand along the
/// model's own axes as it is drawn (Objects.Yaw: heading +$7E, 0 = +z, $40 = +x; its width along (cos, -sin), its
/// length along (sin, cos)), and two boxes touch when no side of either keeps them apart (separating axes). Whole
/// numbers from the game's sine table, so every machine gets the same answer. The stored half sizes are not changed, the
/// height test stays the original's, and two things both at heading 0 get the original's own test.
/// </summary>
public static class HitBox
{
    const long One = 1 << 14;

    /// <summary>The heading's sine and cosine, times One.</summary>
    static (long S, long C) Turn(WorldState s, int heading)
    {
        var (se, sm) = s.Trig.Sin(heading * 4);
        var (ce, cm) = s.Trig.Cos(heading * 4);
        return (M68.Asr(M68.Muls(sm, (int)One), se), M68.Asr(M68.Muls(cm, (int)One), ce));
    }

    /// <summary>How far a box of half sizes (hx, hz), turned by (sn, c), reaches along the line (ux, uz) - times One squared.</summary>
    static long Reach(long hx, long hz, long sn, long c, long ux, long uz) =>
        Math.Abs(hx) * Math.Abs(ux * c - uz * sn) + Math.Abs(hz) * Math.Abs(ux * sn + uz * c);

    /// <summary>Two boxes seen from above, B's middle (dx, dz) from A's: do they touch?</summary>
    public static bool Touch(WorldState s, long dx, long dz, int hxA, int hzA, int headA, int hxB, int hzB, int headB)
    {
        var (sa, ca) = Turn(s, headA);
        var (sb, cb) = Turn(s, headB);
        ReadOnlySpan<(long X, long Z)> sides = [(ca, -sa), (sa, ca), (cb, -sb), (sb, cb)];
        foreach (var (ux, uz) in sides)
            if (Math.Abs(dx * ux + dz * uz) * One > Reach(hxA, hzA, sa, ca, ux, uz) + Reach(hxB, hzB, sb, cb, ux, uz)) return false;
        return true;
    }

    /// <summary>The shortest flat move that takes b's box clear of a's (one past touching), or null when they do not
    /// touch - along whichever side of the two boxes they overlap least on.</summary>
    public static (int X, int Z)? PushOut(WorldState s, Entity a, Entity b)
    {
        long dx = WorldState.Dist(s, b.UW(0x4A), a.UW(0x4A)), dz = WorldState.Dist(s, b.UW(0x4E), a.UW(0x4E));
        var (sa, ca) = Turn(s, a.B[0x7E]);
        var (sb, cb) = Turn(s, b.B[0x7E]);
        ReadOnlySpan<(long X, long Z)> sides = [(ca, -sa), (sa, ca), (cb, -sb), (sb, cb)];
        long best = long.MaxValue; (long X, long Z) way = (0, 0); var sign = 1;
        foreach (var (ux, uz) in sides)
        {
            var along = dx * ux + dz * uz;
            var over = Reach(a.W(0x6E), a.W(0x72), sa, ca, ux, uz) + Reach(b.W(0x6E), b.W(0x72), sb, cb, ux, uz) - Math.Abs(along) * One;
            if (over < 0) return null;                                      // this side keeps them apart
            if (over < best) { best = over; way = (ux, uz); sign = along < 0 ? -1 : 1; }
        }
        var dist = best / (One * One) + 1;                                  // the overlap in units along that side, one past it
        return ((int)(sign * way.X * dist / One), (int)(sign * way.Z * dist / One));
    }

    /// <summary>Two things' boxes touch, seen from above (Collisions.Overlap's x and z, turned).</summary>
    public static bool Touch(WorldState s, Entity a, Entity b) =>
        Touch(s, WorldState.Dist(s, b.UW(0x4A), a.UW(0x4A)), WorldState.Dist(s, b.UW(0x4E), a.UW(0x4E)),
            a.W(0x6E), a.W(0x72), a.B[0x7E], b.W(0x6E), b.W(0x72), b.B[0x7E]);

    /// <summary>The point (dx, dz) from e's middle is inside e's box (PlaceBeside's clear test, turned).</summary>
    public static bool Holds(WorldState s, Entity e, long dx, long dz) => Touch(s, dx, dz, e.W(0x6E), e.W(0x72), e.B[0x7E], 0, 0, 0);

    /// <summary>A flat offset in a thing's own frame: x across it, z along it.</summary>
    public static (long X, long Z) ToOwn(WorldState s, int heading, long dx, long dz)
    {
        var (sn, c) = Turn(s, heading);
        return ((dx * c - dz * sn) / One, (dx * sn + dz * c) / One);
    }

    /// <summary>An offset in a thing's own frame back on the map.</summary>
    public static (int X, int Z) ToMap(WorldState s, int heading, long x, long z)
    {
        var (sn, c) = Turn(s, heading);
        return ((int)((x * c + z * sn) / One), (int)((z * c - x * sn) / One));
    }

    /// <summary>How far b's box reaches across (across = true) or along a's frame.</summary>
    public static long ReachIn(WorldState s, int heading, Entity b, bool across)
    {
        var (sn, c) = Turn(s, heading);
        var (bs, bc) = Turn(s, b.B[0x7E]);
        var (ux, uz) = across ? (c, -sn) : (sn, c);
        return Reach(b.W(0x6E), b.W(0x72), bs, bc, ux, uz) / (One * One);
    }
}
