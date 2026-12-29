using System.Text.Json;

namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: a whole level read from game_data/levels.json - its ground square by square, the spice on it, and
/// every building, slab, unit, worm and arrival on its own square - beside the missions whose ground is grown (Mission.All).
/// The file has them by Dune II's tiles (row x 64 + column, row 0 the north) and its scenario files' own names; this turns
/// them into our squares and kinds. The missions made of them are numbered on from Mission.All's last. Without the file
/// there are none.
/// - THE MAP PLAYED (Scale; map.c g_mapInfos): 0 is the 62 x 62 squares from 1,1; 1 the 32 x 32 from 16,16. What lies
///   outside is wall.
/// - BUILDINGS stand whole (scenario.c Scenario_Load_Structure). UNITS stand on their squares with the file's order.
/// - THE END (Win, Lose; opendune.c GameLoop_IsLevelFinished, GameLoop_IsLevelWon): see Ends.
/// - WHAT MAY BE BUILT goes by the mission it is a choice of (Step; the tables' availableCampaign and upgradeCampaign).
/// - WHOSE COLOURS (Mission.House, Houses): the house most of the computer's buildings are of; what is another's says so itself.
/// - AT MOST (Most): the units a side may have, all kinds, those still to arrive among them (pool/unit.c Unit_Allocate).
/// - LEFT OUT is what the file has and this does not take: kinds the game has no thing for, and what stands off the map.</summary>
public sealed class Level
{
    public required string File { get; init; }
    public required int Step { get; init; }
    public required int Scale { get; init; }
    public required int Seed { get; init; }
    public required int Win { get; init; }
    public required int Lose { get; init; }
    public required int Quota { get; init; }
    public required int[] Most { get; init; }
    /// <summary>How many harvesters each side is always given (Unloading.HasHarvester).</summary>
    public required int[] Harvesters { get; init; }
    /// <summary>The ground, 64 rows of 64, north first: . sand, ~ dunes, # rock, ^ mountain, + spice, * thick spice.</summary>
    public required string[] Ground { get; init; }
    public readonly List<(int Side, Structures.Kind Kind, int Cx, int Cz, int House)> Buildings = [];
    public readonly List<(int Side, int Cx, int Cz)> Slabs = [];
    public readonly List<(int Side, int Type, int Cx, int Cz, int Heading, Orders.Kind Order, int House)> Units = [];
    public readonly List<(int X, int Z)> Worms = [];
    public readonly List<string> LeftOut = [];

    static (int From, int To) Played(int scale) => scale == 0 ? (1, 62) : (16, 47);
    /// <summary>The squares of the face the map played goes from and to, each way.</summary>
    internal (int From, int To) Bounds => (Desert.First + Played(Scale).From, Desert.First + Played(Scale).To);
    /// <summary>A tile's square on the face.</summary>
    static (int Cx, int Cz) Square(int tile) => (Desert.First + (tile & 63), Desert.First + 63 - (tile >> 6));
    /// <summary>The square, 0..63 each way from the south-west, is on the map that is played.</summary>
    public bool On(int c, int r) => Played(Scale) is var (from, to) && c >= from && c <= to && 63 - r >= from && 63 - r <= to;
    /// <summary>The square's letter.</summary>
    public char Letter(int c, int r) => Ground[63 - r][c];

    static readonly Dictionary<string, Structures.Kind> Kinds = new()
    {
        ["Const Yard"] = Structures.Kind.Yard, ["Windtrap"] = Structures.Kind.Windtrap, ["Refinery"] = Structures.Kind.Refinery, ["Spice Silo"] = Structures.Kind.Silo,
        ["Outpost"] = Structures.Kind.Outpost, ["Barracks"] = Structures.Kind.Barracks, ["WOR"] = Structures.Kind.Barracks, ["Light Fctry"] = Structures.Kind.LightFactory,
        ["Heavy Fctry"] = Structures.Kind.HeavyFactory, ["Hi-Tech"] = Structures.Kind.HiTech, ["Repair"] = Structures.Kind.Repair, ["Turret"] = Structures.Kind.Turret,
        ["R-Turret"] = Structures.Kind.RocketTurret, ["Wall"] = Structures.Kind.Wall, ["Palace"] = Structures.Kind.Palace,
    };
    static readonly Dictionary<string, int> Types = new()
    {
        ["Soldier"] = ExtraKinds.Rifleman, ["Infantry"] = ExtraKinds.Rifleman, ["Trooper"] = ExtraKinds.BazookaMan, ["Troopers"] = ExtraKinds.BazookaMan,
        ["Trike"] = ExtraKinds.Runner, ["Raider Trike"] = ExtraKinds.Runner, ["Quad"] = ExtraKinds.Tripod, ["Tank"] = ExtraKinds.Bruiser, ["Launcher"] = ExtraKinds.Rocketeer,
        ["Siege Tank"] = ExtraKinds.Lobber, ["Devastator"] = ExtraKinds.Mauler, ["Harvester"] = ExtraKinds.Harvester, ["MCV"] = ExtraKinds.Builder,
    };
    static readonly Dictionary<string, Orders.Kind> Does = new()
        { ["Guard"] = Orders.Kind.Guard, ["Area Guard"] = Orders.Kind.AreaGuard, ["Ambush"] = Orders.Kind.Ambush, ["Hunt"] = Orders.Kind.Hunt };

    /// <summary>The mission each building and unit comes in, for the player.</summary>
    static readonly (Structures.Kind Kind, int From)[] BuildsFrom =
    [
        (Structures.Kind.Slab, 1), (Structures.Kind.Slab4, 4), (Structures.Kind.Windtrap, 1), (Structures.Kind.Refinery, 1), (Structures.Kind.Silo, 2), (Structures.Kind.Outpost, 2),
        (Structures.Kind.Barracks, 2), (Structures.Kind.LightFactory, 2), (Structures.Kind.HeavyFactory, 4), (Structures.Kind.HiTech, 5), (Structures.Kind.Turret, 5),
        (Structures.Kind.RocketTurret, 6), (Structures.Kind.Wall, 4), (Structures.Kind.Repair, 5), (Structures.Kind.Palace, 8),
    ];
    static readonly (int Type, int From)[] UnitsFrom =
    [
        (ExtraKinds.Rifleman, 2), (ExtraKinds.Runner, 2), (ExtraKinds.Tripod, 3), (ExtraKinds.Harvester, 4), (ExtraKinds.Bruiser, 4), (ExtraKinds.Builder, 4),
        (ExtraKinds.Rocketeer, 5), (ExtraKinds.Lobber, 6), (ExtraKinds.Wing, 5), (ExtraKinds.Flapper, 7),
    ];
    /// <summary>The same for the computer's factories, which stand from the start; the devastator and the ornithopter only beside a House of IX.</summary>
    static readonly (int Type, int From, bool Ix)[] TheirsFrom =
    [
        (ExtraKinds.Rifleman, 1, false), (ExtraKinds.BazookaMan, 1, false), (ExtraKinds.Runner, 1, false), (ExtraKinds.Tripod, 3, false), (ExtraKinds.Bruiser, 1, false),
        (ExtraKinds.Rocketeer, 5, false), (ExtraKinds.Lobber, 6, false), (ExtraKinds.Mauler, 1, true), (ExtraKinds.Flapper, 7, true), (ExtraKinds.Wing, 1, false),
    ];

    /// <summary>The levels of a file, as missions, in its order.</summary>
    internal static IReadOnlyList<Mission> Read(string path)
    {
        if (!System.IO.File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        return [.. doc.RootElement.GetProperty("levels").EnumerateArray().Select(Of)];
    }

    static Mission Of(JsonElement j)
    {
        int N(string key) => j.GetProperty(key).GetInt32();
        int[] Pair(string key) => [.. j.GetProperty(key).EnumerateArray().Select(v => v.GetInt32())];
        string[] Words(string key) => [.. j.GetProperty(key).EnumerateArray().Select(v => v.GetString()!)];
        var level = new Level
        {
            File = j.GetProperty("file").GetString()!, Step = N("step"), Scale = N("scale"), Seed = N("seed"), Win = N("win"), Lose = N("lose"), Quota = N("quota"),
            Most = Pair("most"), Harvesters = Pair("harvesters"), Ground = Words("ground"),
        };
        void Out(int side, string what, int tile) => level.LeftOut.Add($"{(side == 0 ? "mine" : "theirs")}: {what} at {tile}");
        bool Fits(int cx, int cz, int w, int h) => level.On(cx - Desert.First, cz - Desert.First) && level.On(cx - Desert.First + w - 1, cz - Desert.First + h - 1);
        int House(JsonElement row, int at) => row.GetArrayLength() > at ? row[at].GetInt32() + 1 : 0;   // the last of a row, only where it is not its side's own
        void Build(int side, string name, int tile, int house)
        {
            if (!Kinds.TryGetValue(name, out var kind)) { Out(side, name, tile); return; }
            var info = Structures.Table[kind];
            var (cx, top) = Square(tile);
            var cz = top - (info.H - 1);                                     // the file's tile is its north-west one
            if (!Fits(cx, cz, info.W, info.H)) { Out(side, $"{name} (off the map)", tile); return; }
            level.Buildings.Add((side, kind, cx, cz, house));
        }
        foreach (var b in j.GetProperty("buildings").EnumerateArray()) Build(b[0].GetInt32(), b[1].GetString()!, b[2].GetInt32(), House(b, 3));
        foreach (var b in j.GetProperty("slabs").EnumerateArray())
        {
            var (side, name, tile) = (b[0].GetInt32(), b[1].GetString()!, b[2].GetInt32());
            if (name == "Concrete") { var (cx, cz) = Square(tile); if (Fits(cx, cz, 1, 1)) level.Slabs.Add((side, cx, cz)); else Out(side, $"{name} (off the map)", tile); }
            else Build(side, name, tile, House(b, 3));
        }
        foreach (var u in j.GetProperty("units").EnumerateArray())
        {
            var (side, name, tile) = (u[0].GetInt32(), u[1].GetString()!, u[2].GetInt32());
            var (cx, cz) = Square(tile);
            if (!Types.TryGetValue(name, out var type)) Out(side, name, tile);
            else if (!Fits(cx, cz, 1, 1)) Out(side, $"{name} (off the map)", tile);
            else level.Units.Add((side, type, cx, cz, u[3].GetInt32(), Does.GetValueOrDefault(u[4].GetString()!, Orders.Kind.Guard), House(u, 5)));
        }
        foreach (var w in Pair("worms")) { var (cx, cz) = Square(w); level.Worms.Add((Squares.Mid(cx), Squares.Mid(cz))); }
        var sent = new List<(int Side, int Type, int At)>();
        var others = new Dictionary<int, int>();
        foreach (var a in j.GetProperty("arrivals").EnumerateArray())
            if (Types.TryGetValue(a[1].GetString()!, out var type))
            {
                if (House(a, 4) is > 0 and var house) others[sent.Count] = house;
                sent.Add((a[0].GetInt32(), type, a[3].GetInt32()));
            }
            else level.LeftOut.Add($"{(a[0].GetInt32() == 0 ? "mine" : "theirs")}: {a[1].GetString()} to arrive at {a[3].GetInt32()}");
        var money = Pair("credits");
        var ix = j.GetProperty("buildings").EnumerateArray().Any(b => b[0].GetInt32() != 0 && b[1].GetString() == "IX");
        (int C, int R) Base(int side)                                        // its first yard, or with none its first building
        {
            var b = level.Buildings.Where(b => b.Side == side).OrderBy(b => b.Kind != Structures.Kind.Yard).First();
            return (b.Cx - Desert.First, b.Cz - Desert.First);
        }
        return new Mission(j.GetProperty("name").GetString()!, level.Seed, Base(0), Base(1), money[0], money[1], [],
            [.. TheirsFrom.Where(t => t.From <= level.Step && (ix || !t.Ix)).Select(t => t.Type)],
            [.. BuildsFrom.Where(t => t.From <= level.Step).Select(t => t.Kind)], [.. UnitsFrom.Where(t => t.From <= level.Step).Select(t => t.Type)],
            Worms: level.Worms.Count, RivalUnits: level.Most[1], Quota: (level.Win & 4) != 0 ? level.Quota : 0, Brief: Words("brief"), Reinforce: [.. sent], Level: level, House: N("house"), Sent: others);
    }

    /// <summary>The spice on its squares (WorldState.SpiceOn).</summary>
    internal void Sow(WorldState s)
    {
        for (var r = 0; r < Desert.Side; r++)
            for (var c = 0; c < Desert.Side; c++)
                if (On(c, r) && Letter(c, r) is '+' or '*') s.SpiceOn[(r + Desert.First) * Terrain.Size + c + Desert.First] = (byte)(Letter(c, r) == '*' ? Spice.Thick : Spice.Thin);
    }

    /// <summary>The slabs laid and the buildings set up; none whose north-west square is built on.</summary>
    internal void Build(WorldState s)
    {
        foreach (var (side, cx, cz) in Slabs) { s.Slabs.Add((cx, cz)); s.SlabSide[(cx, cz)] = side; }
        foreach (var (side, kind, cx, cz, house) in Buildings)
            if (!s.Structures.Any(b => b.Covers(cx, cz + Structures.Table[kind].H - 1))) Structures.Put(s, side, kind, cx, cz, Structures.Table[kind].HitPoints, house);
        Squares.Changed(s);
    }

    /// <summary>The units on their squares.</summary>
    internal void Stand(WorldState s)
    {
        foreach (var (side, type, cx, cz, heading, _, house) in Units)
        {
            int x = Squares.Mid(cx), z = Squares.Mid(cz);
            var rec = Spice.Record(type, x, s.Ground.Height((ushort)x, (ushort)z), z, Structures.Unit(type).HitPoints, fuel: 0x40, heading);
            rec[0x0E] = Refinery.VehicleRounds;
            rec[0x0F] = (byte)(side << 7);
            Houses.Put(rec, 0, type, house);
            StartState.StoreRecord(s.Grid, s.Overflow, rec);
        }
        Squares.Changed(s);
    }

    /// <summary>The order the file has for each, as the computer first looks at its side (Rival.Pass); not for one that has had
    /// another since.</summary>
    internal void Post(WorldState s)
    {
        var idle = Orders.Units(s).Where(u => u.Order is null).Select(u => (u.Side, u.Type, u.X, u.Z)).ToHashSet();
        foreach (var (side, type, cx, cz, _, order, _) in Units)
        {
            int x = Squares.Mid(cx), z = Squares.Mid(cz);
            if (Orders.Armed(type) && idle.Contains((side, type, x, z)) && Orders.Give(s, type, x, z, side, order, x, z) is null
                && s.Orders.Values.FirstOrDefault(o => o.Owner == side && o.LastX == x && o.LastZ == z) is { } given) given.Placed = side != 0;
        }
    }

    /// <summary>The units a side has, of every kind: standing, in a refinery, in the making, in the air and still to arrive.</summary>
    public int Count(WorldState s, int side) =>
        Orders.Units(s, side).Count(u => !Palace.Wild(u)) + Structures.Of(s, side).Count(b => b.Inside is not null) + Structures.Of(s, side).Count(b => b.Building && !b.Structure)
        + s.Wings.Count(w => w.Owner == side) + s.Visitors.Count(w => w.Owner == side) + Airlift.Aloft(s, side).Count() + s.Flappers.Count(f => f.Owner == side)
        + (s.Sortie?.Reinforce is { } sent ? Enumerable.Range(0, sent.Length).Count(i => sent[i].Side == side && !s.Reinforced.Contains(i)) : 0);

    /// <summary>The level is over, and who has won: null while it goes on. Win ends it (1: no building of theirs, 2: none of the
    /// player's, 4: the quota in his bank), Lose says whether he has won then (1: only with none of theirs, 2: only with one
    /// of his; and if not so, 4: with the quota).</summary>
    public int? Ends(bool mine, bool theirs, int bank)
    {
        var rich = bank >= Quota;
        if (!((Win & 1) != 0 && !theirs || (Win & 2) != 0 && !mine || (Win & 4) != 0 && rich)) return null;
        var won = (Lose & 3) != 0 && ((Lose & 1) == 0 || !theirs) && ((Lose & 2) == 0 || mine) || (Lose & 4) != 0 && rich;
        return won ? 0 : 1;
    }
}
