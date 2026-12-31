namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie's missions): A MISSION'S OWN GROUND. A desert of Side x Side squares (a map
/// cell, 512, each) in the middle of the sand face - sand, dunes, rock shelves to build on and mountain - grown from the
/// mission's seed by a routine of our own. Round it the face is mountain to its edges: the wall.
/// - THE SHAPE (Grow): one smooth field over the squares - three layers of noise (a random value at every 16th, 8th and
///   4th square, eased between; weights 55, 30, 15). The squares are ranked by it: the top MountainShare are mountain,
///   the next RockShare rock, so mountain stands inside rock. A second field ranks what is left: its top DuneShare are
///   dunes, the rest sand.
/// - THE BASES: a round shelf of rock, ShelfRadius squares, at each of the mission's two base squares, whatever grew there.
/// - ONE LAND: a square that is not mountain and has no way to the first base but over mountain becomes mountain, so
///   every square a machine may stand on can be reached from both bases.
/// - THE HEIGHTS (Height, map steps): sand SandLevel with a ripple, dunes rolling up to DuneRise over it, a rock shelf
///   RockRise up and nearly flat, mountain from MountainRise up; the wall WallHeight.
/// Mountain takes only a unit on foot; a machine's way goes round it (Squares).</summary>
public sealed class Desert
{
    public const int Side = 64, First = (Terrain.Size - Side) / 2;      // the desert's squares: map cells First..First + Side - 1
    // of a hundred squares; dunes of the hundred left. Mountain as Dune II's maps have it: 2.8 in a hundred squares at
    // the most over its 66 scenarios, under 1 in most (five, our first pick, put more on the straight line between
    // the bases than any of them has); the three squares taken off it are rock
    public const int MountainShare = 2, RockShare = 29, DuneShare = 20;
    public const int ShelfRadius = 7;
    public const int SandLevel = 40, DuneRise = 8, RockRise = 10, MountainRise = 34, WallHeight = 110;

    /// <summary>Per face map point (128 x 128), SandZone's kinds.</summary>
    public readonly byte[] Kind = new byte[Terrain.Size * Terrain.Size];
    readonly double[] _field = new double[Side * Side], _second = new double[Side * Side];
    readonly bool[] _wall = new bool[Side * Side];                           // squares of a level off the map that is played
    /// <summary>The two bases' middles, world units.</summary>
    public readonly (int X, int Z)[] Bases = new (int, int)[2];

    static uint Mix(uint v) { v ^= v >> 16; v *= 0x7FEB352D; v ^= v >> 15; v *= 0x846CA68B; v ^= v >> 16; return v; }
    /// <summary>A value 0..1 for a lattice point of a layer.</summary>
    static double At(int seed, int layer, int x, int y) => Mix((uint)seed * 0x9E3779B1u ^ Mix((uint)(layer * 73856093 ^ x * 19349663 ^ y * 83492791))) / 4294967296.0;

    /// <summary>The layer's value at square (c, r): its lattice every `every` squares, eased between the four points round it.</summary>
    static double Layer(int seed, int layer, int every, int c, int r)
    {
        int x = c / every, y = r / every;
        double fx = (c % every + 0.5) / every, fy = (r % every + 0.5) / every;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        double a = At(seed, layer, x, y), b = At(seed, layer, x + 1, y), d = At(seed, layer, x, y + 1), e = At(seed, layer, x + 1, y + 1);
        return (a + (b - a) * fx) * (1 - fy) + (d + (e - d) * fx) * fy;
    }

    /// <summary>All wall, the two fields of this seed under it.</summary>
    Desert(int seed)
    {
        Array.Fill(Kind, SandZone.Mountain);                                 // the wall: the face round the desert
        for (var r = 0; r < Side; r++)
            for (var c = 0; c < Side; c++)
            {
                _field[r * Side + c] = 0.55 * Layer(seed, 1, 16, c, r) + 0.30 * Layer(seed, 2, 8, c, r) + 0.15 * Layer(seed, 3, 4, c, r);
                _second[r * Side + c] = 0.6 * Layer(seed, 4, 12, c, r) + 0.4 * Layer(seed, 5, 5, c, r);
            }
    }

    /// <summary>A mission's ground: a level's own squares, or grown from its seed.</summary>
    public static Desert Of(Mission m)
    {
        if (m.Level is not { } level) return Grow(m.Seed, m.Mine, m.Theirs);
        var d = new Desert(level.Seed);
        for (var r = 0; r < Side; r++)
            for (var c = 0; c < Side; c++)
                if (level.On(c, r))
                    d.Kind[(r + First) * Terrain.Size + c + First] = level.Letter(c, r) switch { '^' => SandZone.Mountain, '#' => SandZone.Rock, '~' => SandZone.Dune, _ => SandZone.Sand };
                else d._wall[r * Side + c] = true;
        for (var n = 0; n < 2; n++) d.Bases[n] = (((n == 0 ? m.Mine : m.Theirs).C + First) * 512 + 256, ((n == 0 ? m.Mine : m.Theirs).R + First) * 512 + 256);
        return d;
    }

    /// <summary>The desert of this seed, its bases at these squares (0..Side - 1 each way).</summary>
    public static Desert Grow(int seed, (int C, int R) mine, (int C, int R) theirs)
    {
        var d = new Desert(seed);
        var kind = new byte[Side * Side];
        var ranked = Enumerable.Range(0, Side * Side).OrderByDescending(i => d._field[i]).ThenBy(i => i).ToArray();
        int mountains = Side * Side * MountainShare / 100, rocks = Side * Side * RockShare / 100;
        for (var k = 0; k < ranked.Length; k++) kind[ranked[k]] = k < mountains ? SandZone.Mountain : k < mountains + rocks ? SandZone.Rock : SandZone.Sand;
        var open = ranked.Skip(mountains + rocks).OrderByDescending(i => d._second[i]).ThenBy(i => i).ToArray();
        for (var k = 0; k < open.Length * DuneShare / 100; k++) kind[open[k]] = SandZone.Dune;
        var bases = new[] { mine, theirs };
        foreach (var (bc, br) in bases)
            for (var r = 0; r < Side; r++)
                for (var c = 0; c < Side; c++)
                    if ((c - bc) * (c - bc) + (r - br) * (r - br) <= ShelfRadius * ShelfRadius) kind[r * Side + c] = SandZone.Rock;
        // one land: what the first base cannot reach without crossing mountain is mountain
        var seen = new bool[Side * Side];
        var queue = new Queue<int>([mine.R * Side + mine.C]);
        seen[mine.R * Side + mine.C] = true;
        while (queue.TryDequeue(out var at))
            foreach (var (dc, dr) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int c = at % Side + dc, r = at / Side + dr;
                if ((uint)c >= Side || (uint)r >= Side || seen[r * Side + c] || kind[r * Side + c] == SandZone.Mountain) continue;
                seen[r * Side + c] = true; queue.Enqueue(r * Side + c);
            }
        for (var i = 0; i < kind.Length; i++) if (!seen[i]) kind[i] = SandZone.Mountain;
        for (var r = 0; r < Side; r++)
            for (var c = 0; c < Side; c++)
                d.Kind[(r + First) * Terrain.Size + c + First] = kind[r * Side + c];
        for (var n = 0; n < 2; n++) d.Bases[n] = ((bases[n].C + First) * 512 + 256, (bases[n].R + First) * 512 + 256);
        return d;
    }

    /// <summary>The second base can be reached from the first (Grow makes everything else that is not mountain so).</summary>
    public bool Joined => Kind[(Bases[1].Z >> 9) * Terrain.Size + (Bases[1].X >> 9)] != SandZone.Mountain;

    /// <summary>A face map point's height, map steps.</summary>
    public int Height(int col, int row)
    {
        int c = col - First, r = row - First;
        if ((uint)c >= Side || (uint)r >= Side || _wall[r * Side + c]) return WallHeight;
        double f = _field[r * Side + c], g = _second[r * Side + c];
        return Kind[row * Terrain.Size + col] switch
        {
            SandZone.Mountain => SandLevel + MountainRise + (int)(f * 60),
            SandZone.Rock => SandLevel + RockRise + (int)(f * 4),
            SandZone.Dune => SandLevel + 2 + (int)(g * DuneRise),
            _ => SandLevel + (int)(g * 3),
        };
    }

    /// <summary>The face's land from the desert: every point land (no sea), its heights the desert's.</summary>
    public Terrain Land() => Terrain.Shaped(Height, 0);

    /// <summary>The desert as text, a square a letter: . sand, ~ dunes, # rock, ^ mountain, 1 and 2 the bases.</summary>
    public string Text()
    {
        var rows = new List<string>();
        for (var r = First; r < First + Side; r++)
        {
            var row = new char[Side];
            for (var c = First; c < First + Side; c++)
                row[c - First] = Kind[r * Terrain.Size + c] switch { SandZone.Mountain => '^', SandZone.Rock => '#', SandZone.Dune => '~', _ => '.' };
            rows.Add(new string(row));
        }
        for (var n = 0; n < 2; n++)
        {
            int c = (Bases[n].X >> 9) - First, r = (Bases[n].Z >> 9) - First;
            rows[r] = rows[r][..c] + (char)('1' + n) + rows[r][(c + 1)..];
        }
        return string.Join("\n", rows);
    }
}

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie's missions): THE MISSIONS, ours - each its own ground (Desert, from its seed
/// and base squares), each side's money, what the computer's base starts with and which units its barracks and heavy
/// factory may build, and what the player's yard and factories may be asked for (Builds, Units; Structures.Offered).
/// Mission one is riflemen against riflemen: no turret and no machine to buy on either side - a turret's shot ends a
/// rifleman from far outside his reach - and no worm (Worms: how many come in the game; Dune II's scenario files give
/// each house's first four missions none) - and the computer keeps four armed units at most (RivalUnits; eight, its own
/// most, was a game nobody could win: the men lost were built again as fast as they fell). Every number here is our
/// own pick, to tune.
/// THE GOAL (Quota), as Dune II's first missions (their scenario files: Quota 1000 with WinFlags 6 - the level is over
/// when the player's credits reach the quota or his buildings are gone, opendune.c GameLoop_IsLevelFinished): the
/// mission is won when the player's bank reaches it (Structures.Pass); 0: none, only the last building. Destroying
/// every building of the other side wins as before. STARTING FORCES (Force, RivalForce), as a Dune II scenario's units:
/// set down by each side's yard as the mission starts. RivalWaits: the passes before the computer sends its first wave
/// (in mission two its machines were at the player's base by pass 3000 and an idle player had lost by 10048).
/// Mission three brings the heavy factory and its first tank, the bruiser, to both sides, a harvester to buy, and no
/// goal in credits: only their base. Mission four brings the rocketeer and the rocket turret, two of them standing in
/// the computer's base from the start. Mission five brings the lobber and the first worm; mission
/// six the mauler, the hi-tech factory with its wing, and two worms; mission seven the flapper (Raid) and the wall;
/// mission eight the builder (a yard on tracks, Structures.Deploy) and the repair bay.
/// THE CREDITS, GOALS AND ARRIVALS are those of the Dune II scenario file each mission follows (research/dune2/scenarios:
/// mission one 001, two 002, three 005, four 008, five 011, six 014, seven 017, eight 020), 1:1 with our units for
/// theirs - a trooper and a troopers squad the bazooka man, infantry the rifleman, trike runner, quad tripod, tank
/// bruiser, siege tank lobber, launcher rocketeer, devastator mauler; the deviator and the sonic tank, which we have
/// not, are left out. The grounds, the bases and where things stand are our own.
/// - CREDITS, player / computer: 1000 / 0, 1200 / 0, 1500 / 300, 1500 / 400, 1500 / 700, 1700 / 825, 2000 / 1000,
///   2000 / 1000. GOALS: 1000 and 2700. The player starts with a construction yard only (Structures.NewGame).
/// - ARRIVALS (Reinforce: side, unit, At in house reinforcement ticks, 600 game ticks, 500 passes each): from mission
///   three. The computer's come down by the PLAYER's base, where they hunt; the player's by his own yard.
/// - WHOSE THE COMPUTER'S ARE (House; Houses): the file's one enemy; 020 has two, Harkonnen and Ordos, and ours has one base,
///   Harkonnen. Sent: the arrivals of another house than that, by their place in Reinforce, each its number + 1.
/// - RivalHunts: how many of the computer's units hunt from the start - 3 of 12 in file 001 (ours: 1 of 4), none in
///   any later one, where they stand in ambush or on area guard (Rival.Pass).
/// TUNED AWAY FROM THE FILES, ours: RivalUnits (the files' MaxUnit is 15 to 25), and what stands in each base.
/// THE BRIEFING (Brief): our own words, five lines of the command
/// panel's readout, shown as the mission starts.</summary>
public sealed record Mission(string Name, int Seed, (int C, int R) Mine, (int C, int R) Theirs, int Money, int RivalMoney,
    Structures.Kind[] RivalBase, int[] RivalBuilds, Structures.Kind[] Builds, int[] Units, int Worms, int RivalUnits, int Quota, string[] Brief, int[]? Force = null, int[]? RivalForce = null, int RivalWaits = 0,
    int RivalHunts = 0, (int Side, int Type, int At)[]? Reinforce = null, Level? Level = null, int House = Houses.Harkonnen, IReadOnlyDictionary<int, int>? Sent = null)
{
    public static readonly Mission[] All =
    [
        new("The Salt Pan", 0x5A17, (13, 51), (50, 13), 1000, 0,
            [Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks],
            [ExtraKinds.Rifleman],
            [Structures.Kind.Slab, Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks],
            [ExtraKinds.Rifleman],
            Worms: 0, RivalUnits: 4, Quota: 1000,
            RivalHunts: 1, House: Houses.Ordos, Brief: ["THE SALT PAN", "Hold 1000 credits. Build a windtrap, then a", "refinery: a harvester comes with it.",
                "Their soldiers will come for your base. Train", "your own at a barracks. Any key to begin."]),
        new("The Narrows", 0x2B0E, (12, 14), (51, 48), 1200, 0,
            [Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod],
            [Structures.Kind.Slab, Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.Turret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod],
            Worms: 0, RivalUnits: 4, Quota: 2700, RivalWaits: 12000,
            Force: [ExtraKinds.Runner, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Rifleman, ExtraKinds.Rifleman],
            RivalForce: [ExtraKinds.Runner, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            House: Houses.Ordos, Brief: ["THE NARROWS", "They have machines now, trikes and quads,", "and troopers. Build a light factory,",
                "and turrets to hold your base. Bring in 2700", "credits or break their base. Any key to begin."]),
        new("The Iron Shelf", 0x71C3, (10, 33), (53, 30), 1500, 300,
            [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory, Structures.Kind.HeavyFactory],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Bruiser],
            [Structures.Kind.Slab, Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.Turret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Harvester, ExtraKinds.Bruiser],
            Worms: 0, RivalUnits: 4, Quota: 0, RivalWaits: 15000,
            Force: [ExtraKinds.Bruiser, ExtraKinds.Bruiser, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            RivalForce: [ExtraKinds.Bruiser, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            Reinforce: [(1, ExtraKinds.BazookaMan, 5), (1, ExtraKinds.BazookaMan, 5), (1, ExtraKinds.BazookaMan, 10), (1, ExtraKinds.BazookaMan, 10), (1, ExtraKinds.BazookaMan, 20), (1, ExtraKinds.BazookaMan, 20), (0, ExtraKinds.Runner, 6), (0, ExtraKinds.Rifleman, 6), (0, ExtraKinds.Rifleman, 11), (0, ExtraKinds.Rifleman, 11)],
            Brief: ["THE IRON SHELF", "They bring tanks now, built in a heavy", "factory. Build one of your own, and a second",
                "harvester to pay for it. No credits will win", "this one: break their base. Any key to begin."]),
        new("The Rocket Line", 0x3D52, (32, 9), (31, 54), 1500, 400,
            [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory, Structures.Kind.HeavyFactory,
                Structures.Kind.Turret, Structures.Kind.RocketTurret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Bruiser, ExtraKinds.Rocketeer],
            [Structures.Kind.Slab, Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.Turret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Harvester, ExtraKinds.Bruiser, ExtraKinds.Rocketeer],
            Worms: 0, RivalUnits: 4, Quota: 0, RivalWaits: 20000,
            Force: [ExtraKinds.Bruiser, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            RivalForce: [ExtraKinds.Bruiser, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            Reinforce: [(1, ExtraKinds.BazookaMan, 11), (1, ExtraKinds.BazookaMan, 11), (1, ExtraKinds.BazookaMan, 20), (1, ExtraKinds.BazookaMan, 20), (1, ExtraKinds.BazookaMan, 20), (1, ExtraKinds.BazookaMan, 20), (0, ExtraKinds.Bruiser, 12), (0, ExtraKinds.Tripod, 12), (0, ExtraKinds.Bruiser, 21), (0, ExtraKinds.Bruiser, 21)],
            Sent: new Dictionary<int, int> { [2] = Houses.Sardaukar + 1, [3] = Houses.Sardaukar + 1, [4] = Houses.Sardaukar + 1, [5] = Houses.Sardaukar + 1 }, Brief: ["THE ROCKET LINE", "Their base stands behind rocket turrets that", "reach further than your tanks. Gather your",
                "force first, break the turrets together, then", "take the base. Any key to begin."]),
        new("Wormsign", 0x64A9, (9, 10), (54, 54), 1500, 700,
            [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory, Structures.Kind.HeavyFactory,
                Structures.Kind.Turret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber],
            [Structures.Kind.Slab, Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.Turret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Harvester, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber],
            Worms: 1, RivalUnits: 4, Quota: 0, RivalWaits: 26000,
            Force: [ExtraKinds.Bruiser, ExtraKinds.Bruiser, ExtraKinds.Lobber, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            RivalForce: [ExtraKinds.Bruiser, ExtraKinds.Lobber, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            Reinforce: [(1, ExtraKinds.BazookaMan, 11), (1, ExtraKinds.BazookaMan, 11), (1, ExtraKinds.BazookaMan, 11), (1, ExtraKinds.Tripod, 20), (1, ExtraKinds.Bruiser, 20), (0, ExtraKinds.Bruiser, 12), (0, ExtraKinds.Tripod, 12), (0, ExtraKinds.Bruiser, 21), (0, ExtraKinds.Bruiser, 21)],
            House: Houses.Ordos, Brief: ["WORMSIGN", "A worm hunts this sand. It takes what moves", "on open sand; only rock is safe. It will cost",
                "you harvesters; a new one is always sent.", "Both sides bring siege tanks now. Any key."]),
        new("The Deep Desert", 0x1F6B, (54, 32), (9, 31), 1700, 825,
            [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory, Structures.Kind.HeavyFactory,
                Structures.Kind.Turret, Structures.Kind.RocketTurret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber, ExtraKinds.Mauler],
            [Structures.Kind.Slab, Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.HiTech, Structures.Kind.Turret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Harvester, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber,
                ExtraKinds.Mauler, ExtraKinds.Wing],
            Worms: 2, RivalUnits: 4, Quota: 0, RivalWaits: 26000,
            Force: [ExtraKinds.Mauler, ExtraKinds.Bruiser, ExtraKinds.Bruiser, ExtraKinds.Lobber, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            RivalForce: [ExtraKinds.Mauler, ExtraKinds.Bruiser, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            Reinforce: [(1, ExtraKinds.BazookaMan, 12), (1, ExtraKinds.Tripod, 12), (1, ExtraKinds.BazookaMan, 12), (1, ExtraKinds.BazookaMan, 20), (1, ExtraKinds.Lobber, 20), (0, ExtraKinds.Bruiser, 13), (0, ExtraKinds.Rocketeer, 13), (0, ExtraKinds.Lobber, 21), (0, ExtraKinds.Lobber, 21)],
            Brief: ["THE DEEP DESERT", "Devastators, the heaviest tanks, take the field.", "A hi-tech factory builds the carryall: it lifts",
                "harvesters over the worm's sand. Two worms", "hunt here. Break their base. Any key."]),
        // (thirteen buildings are one more than the panel's buttons: the single slab is left out, the four-slab stays)
        new("The Open Sky", 0x7C21, (32, 54), (31, 9), 2000, 1000,
            [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory,
                Structures.Kind.HeavyFactory, Structures.Kind.HiTech, Structures.Kind.Turret, Structures.Kind.RocketTurret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber, ExtraKinds.Mauler,
                ExtraKinds.Flapper],
            [Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.HiTech, Structures.Kind.Turret, Structures.Kind.RocketTurret, Structures.Kind.Wall],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Harvester, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber,
                ExtraKinds.Mauler, ExtraKinds.Wing, ExtraKinds.Flapper],
            Worms: 1, RivalUnits: 4, Quota: 0, RivalWaits: 26000,
            Force: [ExtraKinds.Mauler, ExtraKinds.Bruiser, ExtraKinds.Bruiser, ExtraKinds.Lobber, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            RivalForce: [ExtraKinds.Mauler, ExtraKinds.Bruiser, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            Reinforce: [(1, ExtraKinds.BazookaMan, 12), (1, ExtraKinds.Tripod, 12), (1, ExtraKinds.BazookaMan, 12), (1, ExtraKinds.Lobber, 20), (1, ExtraKinds.Bruiser, 20), (0, ExtraKinds.Bruiser, 13), (0, ExtraKinds.Rocketeer, 13), (0, ExtraKinds.Lobber, 21)],
            House: Houses.Ordos, Brief: ["THE OPEN SKY", "Ornithopters fly on their own and strike what", "is nearest. Only rocket turrets down one.",
                "Walls shut a gap; nothing drives through one.", "Break their base. Any key to begin."]),
        new("The Second Base", 0x51D8, (10, 12), (53, 51), 2000, 1000,
            [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost, Structures.Kind.Barracks, Structures.Kind.LightFactory,
                Structures.Kind.HeavyFactory, Structures.Kind.HiTech, Structures.Kind.Turret, Structures.Kind.RocketTurret],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber, ExtraKinds.Mauler,
                ExtraKinds.Flapper],
            [Structures.Kind.Slab4, Structures.Kind.Windtrap, Structures.Kind.Refinery, Structures.Kind.Silo, Structures.Kind.Outpost, Structures.Kind.Barracks,
                Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.HiTech, Structures.Kind.Turret, Structures.Kind.RocketTurret, Structures.Kind.Wall,
                Structures.Kind.Repair],
            [ExtraKinds.Rifleman, ExtraKinds.BazookaMan, ExtraKinds.Runner, ExtraKinds.Tripod, ExtraKinds.Harvester, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber,
                ExtraKinds.Mauler, ExtraKinds.Builder, ExtraKinds.Wing, ExtraKinds.Flapper],
            Worms: 1, RivalUnits: 3, Quota: 0, RivalWaits: 26000,
            Force: [ExtraKinds.Mauler, ExtraKinds.Bruiser, ExtraKinds.Bruiser, ExtraKinds.Lobber, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan, ExtraKinds.Builder],
            RivalForce: [ExtraKinds.Mauler, ExtraKinds.Bruiser, ExtraKinds.Tripod, ExtraKinds.BazookaMan, ExtraKinds.BazookaMan],
            Reinforce: [(1, ExtraKinds.BazookaMan, 12), (1, ExtraKinds.Lobber, 12), (1, ExtraKinds.BazookaMan, 14), (1, ExtraKinds.Mauler, 14), (1, ExtraKinds.Rocketeer, 21), (1, ExtraKinds.BazookaMan, 30), (1, ExtraKinds.BazookaMan, 30), (1, ExtraKinds.BazookaMan, 30), (1, ExtraKinds.BazookaMan, 30), (0, ExtraKinds.Lobber, 13), (0, ExtraKinds.Rocketeer, 13), (0, ExtraKinds.Rifleman, 22), (0, ExtraKinds.Lobber, 22)],
            Sent: new Dictionary<int, int> { [1] = Houses.Ordos + 1, [4] = Houses.Ordos + 1, [5] = Houses.Sardaukar + 1, [6] = Houses.Sardaukar + 1, [7] = Houses.Sardaukar + 1, [8] = Houses.Sardaukar + 1 }, Brief: ["THE SECOND BASE", "An MCV is a yard on tracks: send it to open", "rock and it sets up where it stops. A repair",
                "bay mends one vehicle at a time: send it in.", "Break their base. Any key."]),
    ];

    /// <summary>Mission n (1 the first), the levels of the game data numbered on from the last here; null: none, the sand
    /// island's own game.</summary>
    public static Mission? Number(int n, GameData d) => n >= 1 && n <= All.Length ? All[n - 1] : n > All.Length && n <= All.Length + d.Levels.Count ? d.Levels[n - All.Length - 1] : null;

    /// <summary>What wins it, for the panel.</summary>
    public string Goal => Quota > 0 ? $"Goal: bring in {Quota} credits" + (Level is { Win: var w } && (w & 1) != 0 ? " or destroy their base" : "") : "Goal: destroy their base";
}
