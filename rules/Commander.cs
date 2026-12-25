namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie): THE COMMAND GAME. One player, the overhead view (godot GameView.Overhead),
/// and no soldier of his own: he picks machines and sends them (Orders), as in Dune II. WorldState.Commander.
/// - NOBODY STANDS THERE: the game still keeps the player's record in slot 0 (its camera, its live window and a visit to a
///   building are built on it), so it stays, at the base, but held: it never moves, walks, fires or boards, nothing
///   touches or hurts it (flags bit 21), the worm does not come for it (Planet.WormPass), and the view does not draw it.
/// - THE BASE ON THE ROCK: the start, the refinery north of it and the machines beside it are on the island's big rock
///   (ShaiHulud.StartSpot, SandZone.OnPlateau), and what is bought is set down on the rock too (RockPlace): standing on
///   sand is the worm's, as Dune II's.
/// - THE SHELF FROM ABOVE: Play.OpenShelf opens the refinery's stores screen with nobody at its door.
/// No saving yet.</summary>
public static class Commander
{
    /// <summary>Once a pass, in place of the player's controls: his record held at the start, standing, untouchable, whole.</summary>
    public static void Hold(WorldState s)
    {
        var e = s.Entities.All[0];
        if (!e.Alive || s.InsideView || s.Planet is not { } p || p.Faces[p.Current].Sand is not { } sand) return;
        var (x, z) = ShaiHulud.StartSpot(sand);
        var y = s.Ground.Height((ushort)x, (ushort)z);
        e.SetW(0x4A, x); e.SetW(0x4C, y); e.SetW(0x4E, z);
        e.SetW(0x50, x); e.SetW(0x52, y); e.SetW(0x54, z);
        e.SetW(0x18, 0);                                                     // no turn, no walk
        e.SetW(0x3E, 0);
        e.B[0x1D] = 0;                                                       // no fire
        e.B[0x1F] = 0;                                                       // no boarding
        e.SetL(6, e.Flags | 1 << 21);
        if (e.W(0x2A) < 1) e.SetW(0x2A, 1);
    }

    /// <summary>Where the game's k-th worm rises from: Dune II's scenarios place their worms on the map, away from the
    /// bases. Ours: the point midway between the two bases, the first 9000 south of it, the second 9000 north (the
    /// worm's own rule then takes the nearest worm sand 12 cells off that).</summary>
    public static (int X, int Z) WormSpot(WorldState s, int k)
    {
        var sand = s.Planet!.Faces[s.Planet.Current].Sand!;
        var a = ShaiHulud.Base(sand, 0, true); var b = ShaiHulud.Base(sand, 1, true);
        return ((a.X + b.X) / 2, Math.Clamp((a.Z + b.Z) / 2 + (k % 2 == 0 ? -9000 : 9000), 8192, 57344));
    }

    /// <summary>Where side n's k-th machine bought is set down: rock points round the refinery, in rings 300 apart from 500 out,
    /// each with rock 150 to every side and clear of the refinery's own box, the start and the places already given.</summary>
    public static (int X, int Z) RockPlace(WorldState s, int n, int k)
    {
        var sand = s.Planet!.Faces[s.Planet.Current].Sand!;
        var (rx, rz) = Refinery.Spot(s, n);
        var (sx, sz) = ShaiHulud.Base(sand, n, true);
        bool Rock(int x, int z) => sand.IsRock(x, z) && sand.IsRock(x + 150, z) && sand.IsRock(x - 150, z) && sand.IsRock(x, z + 150) && sand.IsRock(x, z - 150);
        var places = new List<(int X, int Z)>();
        for (var ring = 2; ring < 40 && places.Count < 48; ring++)
            for (var a = -ring; a <= ring; a++)
                foreach (var (dx, dz) in new[] { (a, -ring), (a, ring), (-ring, a), (ring, a) })
                {
                    int x = rx + dx * 300, z = rz + dz * 300;
                    if (!Rock(x, z) || places.Contains((x, z))) continue;
                    if (Math.Max(Math.Abs(x - sx), Math.Abs(z - sz)) < 500) continue;                   // the start and what stands by it
                    if (Math.Abs(x - rx) < 500 && Math.Abs(z - rz) < 420) continue;                     // the refinery's box, and room at its door
                    places.Add((x, z));
                }
        return places.Count == 0 ? (rx + 500, rz - 150) : places[k % places.Count];
    }
}
