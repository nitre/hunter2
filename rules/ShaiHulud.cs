namespace Hunter.Rules;

/// <summary>SHAI HULUD (the game menu's sand island, until the planet is finished): a planet game that starts on THE SAND
/// ZONE's face with every crossing closed, so the sand island - its sand and rock, spice, harvester and worm - is the
/// whole world. The player starts on rock (the worm cannot go there), the rock point nearest the face's middle.</summary>
public static class ShaiHulud
{
    public static void Start(Planet p)
    {
        p.Open.Clear();
        p.Open.Add(SandZone.Face);                                  // at every edge he is turned back at the line
        var (x, z) = Base(p.Faces[SandZone.Face].Sand!, 0, p.Duel);
        p.Enter(SandZone.Face, x, z);
        if (p.Duel) p.PlacePlayer(1, Base(p.Faces[SandZone.Face].Sand!, 1, true));
    }

    /// <summary>TWO PLAYERS: the map columns the two bases stand nearest to (the middle row), and how far from the sea they keep,
    /// in map points. Under half a world apart: the game's 16-bit distances still tell which way the rival is.</summary>
    public const int WestColumn = 36, EastColumn = 92, OffSea = 8;

    /// <summary>Player n's base: with one player the start; with two, rock near the west or the east side.</summary>
    public static (int X, int Z) Base(SandZone sand, int n, bool duel) =>
        !duel ? StartSpot(sand)
        : sand.OnPlateau ? (n == 0 ? StartSpot(sand) : sand.Plateau2 ??= Plateau(sand, StartSpot(sand)))   // the command game: a big rock each
        : RockNear(sand, n == 0 ? WestColumn : EastColumn, 64, OffSea);

    /// <summary>The middle of the rock map point nearest the face's middle (the face's middle itself when it has no rock).</summary>
    public static (int X, int Z) StartSpot(Planet.Face f) => StartSpot(f.Sand!);

    public static (int X, int Z) StartSpot(SandZone sand) => sand.OnPlateau ? sand.Plateau ??= Plateau(sand, null) : RockNear(sand, 64, 64, 0);

    /// <summary>The second base keeps this far (world units, either axis) from the first.</summary>
    public const int BasesApart = 24000;

    /// <summary>The command game's base: the rock map point deepest in rock - the most rings of rock all round it - and of
    /// those the nearest the face's middle. Dune II's bases stand on rock: a thing on sand is the worm's. from: the
    /// other base - only rock at least BasesApart from it counts.</summary>
    static (int X, int Z) Plateau(SandZone sand, (int X, int Z)? from)
    {
        const int N = Terrain.Size;
        bool Rock(int c, int r) => (uint)c < N && (uint)r < N && sand.Kind[r * N + c] == SandZone.Rock;
        int best = -1, bd = int.MaxValue, bc = 64, br = 64;
        for (var r = 0; r < N; r++)
            for (var c = 0; c < N; c++)
            {
                if (!Rock(c, r)) continue;
                if (from is var (fx, fz) && Math.Max(Math.Abs(c * 512 + 256 - fx), Math.Abs(r * 512 + 256 - fz)) < BasesApart) continue;
                var rings = 0;
                for (var k = 1; k < 16; k++)
                {
                    var all = true;
                    for (var a = -k; a <= k && all; a++) all = Rock(c + a, r - k) && Rock(c + a, r + k) && Rock(c - k, r + a) && Rock(c + k, r + a);
                    if (!all) break;
                    rings = k;
                }
                var d = (c - 64) * (c - 64) + (r - 64) * (r - 64);
                if (rings > best || rings == best && d < bd) (best, bd, bc, br) = (rings, d, c, r);
            }
        return (bc * 512 + 256, br * 512 + 256);
    }

    static (int X, int Z) RockNear(SandZone sand, int column, int row, int offSea)
    {
        int best = int.MaxValue, bx = 32768, bz = 32768;
        for (var r = 0; r < Terrain.Size; r++)
            for (var c = 0; c < Terrain.Size; c++)
            {
                if (sand.Kind[r * Terrain.Size + c] != SandZone.Rock || sand.SeaSteps[r * Terrain.Size + c] < offSea) continue;
                var d = (c - column) * (c - column) + (r - row) * (r - row);
                if (d < best) (best, bx, bz) = (d, c * 512 + 256, r * 512 + 256);
            }
        return (bx, bz);
    }
}
