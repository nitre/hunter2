namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie as a command game): DUNE II'S BUILDINGS. Each side has a construction yard
/// that builds buildings, which are then placed on the rock; buildings make power, store money and build units. Read from
/// OpenDUNE (structure.c, house.c, table/structureinfo.c, table/unitinfo.c) and the Amiga's own tables
/// (research/dune2/amiga-tables.md); each rule names its routine.
/// - THE TABLE (Table): hit points, cost, build time, power (a windtrap makes 100), storage, footprint in squares (a map
///   cell, 512, each), what it needs first (structuresRequired) and what it builds.
/// - BUILDING (Tick, GameLoop_Structure): one thing at a time a building. Every TickPasses (the game's 30 ticks, half a
///   second) it pays cost x 256 / time, the part of a credit carried, and its count (time x 256) goes down by 256 - less
///   by the building's own hit points' share when it is hurt. No money, no step. Cancel gives back what was paid
///   (Structure_CancelBuild).
/// - PLACING (Valid, Place; Structure_IsValidBuildLocation, Structure_Place): every square rock and free, and but for a
///   construction yard one of the squares round it a building or slab of the side's own. A square with no concrete slab
///   under it costs hit points: the building starts (hit points / 2) x bare squares / squares short.
/// - POWER AND STORAGE (Power, Storage; House_CalculatePowerAndCredit): a hurt windtrap makes its hit points' share, never
///   under half. Money over the storage, a side short of power and the power bill: House (GameLoop_House).
/// - A SIDE WITH A REFINERY AND NO HARVESTER is sent one by carryall (House_EnsureHarvesterAvailable; Airlift.Bring).
/// - EACH REFINERY THE PLAYER PLACES is sent one too (Harvester).
/// - A BUILDING DESTROYED (Destroyed; Structure_Destroy) takes its share of the storage's money with it. The game's
///   end: End (opendune.c GameLoop_IsLevelFinished).
/// The buildings are map records of their own types (ExtraKinds, the stores' record: a box to hit, hit points) with the
/// list here (WorldState.Structures) beside them, matched by type and place. Not saved yet.</summary>
public static class Structures
{
    public enum Kind { Slab, Slab4, Yard, Windtrap, Refinery, Silo, Barracks, LightFactory, HeavyFactory, HiTech, Turret, RocketTurret, Outpost, Wall, Repair, Palace }

    /// <summary>One building's row of the table. Power: what it uses (a windtrap: -100). Builds: the unit types it makes.</summary>
    public readonly record struct Info(string Name, int Type, int HitPoints, int Cost, int Time, int Power, int Storage, int W, int H, Kind[] Needs, int[] Builds);

    public static readonly Dictionary<Kind, Info> Table = new()
    {
        [Kind.Slab] = new("Concrete", 0, 20, 5, 16, 0, 0, 1, 1, [], []),
        [Kind.Slab4] = new("Concrete x 4", 0, 20, 20, 16, 0, 0, 2, 2, [], []),
        [Kind.Yard] = new("Construction Yard", ExtraKinds.Yard, 400, 400, 80, 0, 0, 2, 2, [], []),
        [Kind.Windtrap] = new("Windtrap", ExtraKinds.Windtrap, 200, 300, 48, -100, 0, 2, 2, [], []),
        [Kind.Refinery] = new("Refinery", Hunter.Rules.Refinery.StoreType, 450, 400, 80, 30, 1005, 3, 2, [Kind.Windtrap], []),
        [Kind.Silo] = new("Spice Silo", ExtraKinds.Silo, 150, 150, 48, 5, 1000, 2, 2, [Kind.Refinery, Kind.Windtrap], []),
        [Kind.Outpost] = new("Outpost", ExtraKinds.Outpost, 500, 400, 80, 30, 0, 2, 2, [Kind.Windtrap], []),
        [Kind.Barracks] = new("Barracks", ExtraKinds.Barracks, 300, 300, 72, 10, 0, 2, 2, [Kind.Outpost, Kind.Windtrap], [ExtraKinds.Rifleman, ExtraKinds.BazookaMan]),
        [Kind.LightFactory] = new("Light Factory", ExtraKinds.LightFactory, 350, 400, 96, 20, 0, 2, 2, [Kind.Refinery, Kind.Windtrap], [ExtraKinds.Runner, ExtraKinds.Tripod]),
        [Kind.HeavyFactory] = new("Heavy Factory", ExtraKinds.HeavyFactory, 200, 600, 144, 35, 0, 3, 2, [Kind.Outpost, Kind.Windtrap, Kind.LightFactory],
            [ExtraKinds.Harvester, ExtraKinds.Bruiser, ExtraKinds.Rocketeer, ExtraKinds.Lobber, ExtraKinds.Mauler, ExtraKinds.Builder]),
        [Kind.HiTech] = new("Hi-Tech Factory", ExtraKinds.HiTech, 400, 500, 120, 35, 0, 3, 2, [Kind.Outpost, Kind.Windtrap, Kind.LightFactory], [ExtraKinds.Wing, ExtraKinds.Flapper]),
        // the wall, Dune II's (cost 50, hit points 50, no power, by an outpost): one square that only stands in the way.
        // It is not counted at the game's end (End), and the computer never sends a wave at one while anything else stands.
        [Kind.Wall] = new("Wall", ExtraKinds.Wall, 50, 50, 40, 0, 0, 1, 1, [Kind.Outpost], []),
        // the repair bay, Dune II's repair facility (cost 700, hit points 200, power 20, by an outpost and a light factory;
        // 3 x 2 squares): the side's vehicles are mended in it (Mending)
        [Kind.Repair] = new("Repair Bay", ExtraKinds.RepairBay, 200, 700, 80, 20, 0, 3, 2, [Kind.Outpost, Kind.LightFactory], []),
        // the palace, Dune II's (cost 999, hit points 1000, power 80; 3 x 3 squares), its weapon in Palace. OURS: there it needs
        // a starport, which is not here: it needs what the starport does
        [Kind.Palace] = new("Palace", ExtraKinds.Palace, 1000, 999, 130, 80, 0, 3, 3, [Kind.Refinery, Kind.Windtrap], []),
        [Kind.Turret] = new("Turret", ExtraKinds.Turret, 200, 125, 64, 10, 0, 1, 1, [Kind.Outpost, Kind.Windtrap], []),
        [Kind.RocketTurret] = new("Rocket Turret", ExtraKinds.RocketTurret, 200, 250, 96, 25, 0, 1, 1, [Kind.Outpost, Kind.Windtrap], []),
    };

    /// <summary>What the construction yard can be asked for, in the bar's order.</summary>
    public static readonly Kind[] Buildable = [Kind.Slab, Kind.Slab4, Kind.Windtrap, Kind.Refinery, Kind.Silo, Kind.Outpost, Kind.Barracks, Kind.LightFactory,
        Kind.HeavyFactory, Kind.HiTech, Kind.Turret, Kind.RocketTurret, Kind.Wall, Kind.Repair, Kind.Palace];

    /// <summary>What this side's yard can be asked for: Buildable, in a mission the player's only what the mission allows.</summary>
    public static Kind[] Offered(WorldState s, int side) =>
        side == 0 && s.Sortie is { } m ? [.. Buildable.Where(k => m.Builds.Contains(k))] : Buildable;

    /// <summary>The units this building can be asked for: its table's, in a mission the player's only what the mission allows.</summary>
    public static int[] Offered(WorldState s, Built b) =>
        b.Side == 0 && s.Sortie is { } m ? [.. b.Info.Builds.Where(t => m.Units.Contains(t))] : b.Info.Builds;

    /// <summary>A unit's cost, build time and hit points, from the unit table for the Dune II unit ours stands for: harvester
    /// (300, 64, 150); bruiser the Tank (300, 64, 200); lobber the Siege Tank (600, 96, 300); mauler the Devastator (800,
    /// 104, 400); rocketeer the Launcher (450, 72, 100); runner the Trike (150, 40, 100); tripod the Quad (200, 48, 130);
    /// wing the Carryall (800, 64, 100); the men on foot: the rifleman the Soldier (60, 32, 20), the bazooka man the
    /// Trooper (100, 56, 45) - Dune II builds its troopers at a building of their own, ours come from the barracks too.</summary>
    public static (int Cost, int Time, int HitPoints) Unit(int type) => type switch
    {
        ExtraKinds.Rifleman => (60, 32, 20),
        ExtraKinds.BazookaMan => (100, 56, 45),
        ExtraKinds.Saboteur => (120, 48, 10),
        ExtraKinds.Harvester => (300, 64, 150),
        ExtraKinds.Bruiser => (300, 64, 200),
        ExtraKinds.Lobber => (600, 96, 300),
        ExtraKinds.Mauler => (800, 104, 400),
        ExtraKinds.Rocketeer => (450, 72, 100),
        ExtraKinds.Runner => (150, 40, 100),
        ExtraKinds.Tripod => (200, 48, 130),
        ExtraKinds.Wing => (800, 64, 100),
        ExtraKinds.Builder => (900, 80, 150),              // Dune II's MCV
        ExtraKinds.Flapper => (600, 96, Raid.HitPoints),   // Dune II's ornithopter: 600, 96, 25
        _ => (0, 1, 1),
    };

    public const int TickPasses = 25;             // Dune II's building step: every 30 game ticks, half a second
    public const int OpenSquares = 40;            // a unit by a new building must still reach this many free squares
    public const int Square = 512;                // a Dune II square: one map cell

    /// <summary>A building standing on the map, or (Kind Yard and so on) what it is building.</summary>
    public sealed class Built
    {
        public Kind Kind;
        public int Side;
        public int House;                         // whose colours it wears, 0 its side's own (Houses)
        public int Cx, Cz;                        // its west and south squares (map cells)
        public bool Building;                     // it is building something
        public bool Structure;                    // ... a building (the yard's), else a unit of type Item
        public Kind Next;                         // the building it is making
        public int Item;                          // the unit type it is making
        public int CountDown, Remainder, Paid;
        public bool Ready;                        // the yard's building is done and waits to be placed
        public int Cool;                          // a turret: passes till it may fire again
        public bool Repairing;                    // it is being repaired: it builds nothing meanwhile (Mend)
        public bool Wears;                        // it wears by itself (Wear): one set down in the game, not one the mission starts with
        public Unloading.Cargo? Inside;           // a refinery: the harvester in it, and the one it is kept for (Unloading); a repair bay: the unit in it (Mending)
        public Orders.Order? Coming;
        public int Charge;                        // a palace: seconds till its weapon is ready (Palace)
        public (Kind Kind, int Cx, int Cz)? Again;   // the computer's yard: the lost building it is making (Rival)

        public Info Info => Table[Kind];
        public int? AtX, AtZ;                     // its record's own place, when that is not its squares' middle (the planted refinery)
        public int X => AtX ?? Cx * Square + Info.W * Square / 2;
        public int Z => AtZ ?? Cz * Square + Info.H * Square / 2;
        public bool Covers(int cx, int cz) => cx >= Cx && cx < Cx + Info.W && cz >= Cz && cz < Cz + Info.H;
    }

    static SandZone Sand(WorldState s) => s.Planet!.Faces[s.Planet.Current].Sand!;
    static int Off(int x, int z, int tx, int tz) => Math.Max(Math.Abs(x - tx), Math.Abs(z - tz));

    public static IEnumerable<Built> Of(WorldState s, int side) => s.Structures.Where(b => b.Side == side);
    public static bool Has(WorldState s, int side, Kind kind) => s.Structures.Any(b => b.Side == side && b.Kind == kind);

    /// <summary>A new command game: each side's planted refinery joins the list, and a construction yard is put on the rock
    /// by its base.</summary>
    public static void NewGame(WorldState s)
    {
        s.Structures.Clear(); s.Slabs.Clear();
        // the fuller world's loose stones go from the map: units go from square to square and round none of them (Squares)
        Clear(s, (rec, at) => rec[at] + ExtraKinds.TypeBase(s.Data.Main, rec[at + 1]) is Fill.Rock or Fill.Menhir);
        if (s.Sortie?.Level is { } level) { level.Build(s); return; }        // a level: its own buildings, each on its squares
        for (var side = 0; side < s.Sides; side++)
        {
            var (rx, rz) = Hunter.Rules.Refinery.Spot(s, side);
            var refinery = Table[Kind.Refinery];
            if (s.Sortie is not null)
            {
                // A MISSION STARTS WITH WHAT ITS LISTS GIVE (Desert.Mission): the runner planted by each start goes from the
                // map, and by the player's the refinery and its harvester too - he starts with a construction yard only, as
                // in every Dune II scenario file. (A refinery with no windtrap left him short of power from the first house
                // tick.)
                var own = side;
                bool Planted(byte[] rec, int at) => rec[at + 0x0F] >> 7 == own
                    && rec[at] + ExtraKinds.TypeBase(s.Data.Main, rec[at + 1]) is var type
                    && (type == ExtraKinds.Runner || own == 0 && type is Hunter.Rules.Refinery.StoreType or ExtraKinds.Harvester)
                    && Off(rec[at + 6] << 8 | rec[at + 7], rec[at + 10] << 8 | rec[at + 11], rx, rz) < 3000;
                Clear(s, Planted);
            }
            if (s.Sortie is null || side != 0)
                s.Structures.Add(new Built { Kind = Kind.Refinery, Side = side, Cx = (rx - refinery.W * Square / 2 + Square / 2) >> 9, Cz = (rz - refinery.H * Square / 2 + Square / 2) >> 9, AtX = rx, AtZ = rz });
            var (bx, bz) = ShaiHulud.Base(Sand(s), side, true);
            // the yard: the free rock squares nearest the base, clear of what stands by the start
            var spot = (from ring in Enumerable.Range(2, 12) from a in Enumerable.Range(-ring, 2 * ring + 1)
                        from d in new[] { (X: a, Z: -ring), (X: a, Z: ring), (X: -ring, Z: a), (X: ring, Z: a) }
                        let cx = (bx >> 9) + d.X let cz = (bz >> 9) + d.Z
                        where Valid(s, side, Kind.Yard, cx, cz) != 0 select (cx, cz)).FirstOrDefault();
            if (spot != default) Put(s, side, Kind.Yard, spot.cx, spot.cz, Table[Kind.Yard].HitPoints);
        }
    }

    /// <summary>The map records this holds for go from the map.</summary>
    static void Clear(WorldState s, Func<byte[], int, bool> goes)
    {
        for (var at = 0; at + 16 <= s.Grid.Length; at += 16)
            if ((s.Grid[at] | s.Grid[at + 1]) != 0 && goes(s.Grid, at)) s.Grid[at] = s.Grid[at + 1] = 0;
        foreach (var list in s.Overflow.Values) list.RemoveAll(rec => goes(rec, 0));
        Squares.Changed(s);
    }

    /// <summary>Structure_IsValidBuildLocation: 0 it may not stand there; 1 it may, all on concrete; under 0: it may, that
    /// many of its squares bare (each costs it hit points). but: the square of the builder that sets up there.</summary>
    public static int Valid(WorldState s, int side, Kind kind, int cx, int cz, (int X, int Z)? but = null)
    {
        var info = Table[kind];
        var sand = Sand(s);
        var bare = 0;
        for (var dz = 0; dz < info.H; dz++)
            for (var dx = 0; dx < info.W; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if ((uint)x >= Terrain.Size || (uint)z >= Terrain.Size || sand.RockWhole(x, z) < 1) return 0;   // rock, not Dune II's "partial rock"
                if (s.Structures.Any(b => b.Covers(x, z))) return 0;
                if (kind is not (Kind.Slab or Kind.Slab4) && but != (x, z) && Squares.Held(s, x, z)) return 0;   // a unit is there (Object_GetByPackedTile)
                if (kind is Kind.Slab or Kind.Slab4 ? s.Slabs.Contains((x, z)) : false) return 0;
                if (!s.Slabs.Contains((x, z))) bare++;
            }
        if (kind != Kind.Yard)                                               // next to one of the side's own
        {
            var beside = false;
            for (var dz = -1; dz <= info.H && !beside; dz++)
                for (var dx = -1; dx <= info.W && !beside; dx++)
                {
                    if (dx >= 0 && dx < info.W && dz >= 0 && dz < info.H) continue;
                    int x = cx + dx, z = cz + dz;
                    beside = s.Structures.Any(b => b.Side == side && b.Covers(x, z)) || s.Slabs.Contains((x, z)) && s.SlabSide.GetValueOrDefault((x, z)) == side;
                }
            if (!beside) return 0;
        }
        if (kind is not (Kind.Slab or Kind.Slab4))                           // OURS: not where it would wall a machine or a man in. From
            foreach (var u in Orders.Units(s))                               // each one standing by it, the free squares it could still
            {                                                                // get to (four ways, no building, no mountain) must number
                int ux = u.X >> 9, uz = u.Z >> 9;                            // OpenSquares at least: a base built tight round its first
                if (but == (ux, uz)) continue;
                if (ux < cx - 2 || ux > cx + info.W + 1 || uz < cz - 2 || uz > cz + info.H + 1) continue;   // units left them shut in for the game
                bool Shut(int x, int z) => (uint)x >= Terrain.Size || (uint)z >= Terrain.Size || sand.Kind[z * Terrain.Size + x] == SandZone.Mountain
                    || x >= cx && x < cx + info.W && z >= cz && z < cz + info.H || s.Structures.Any(b => b.Covers(x, z));
                var seen = new HashSet<(int, int)> { (ux, uz) };
                var todo = new Queue<(int X, int Z)>([(ux, uz)]);
                while (todo.Count > 0 && seen.Count < OpenSquares)
                {
                    var (x, z) = todo.Dequeue();
                    foreach (var (nx, nz) in new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) })
                        if (!Shut(nx, nz) && seen.Add((nx, nz))) todo.Enqueue((nx, nz));
                }
                if (seen.Count < OpenSquares) return 0;
            }
        return kind is Kind.Slab or Kind.Slab4 || bare == 0 ? 1 : -bare;
    }

    /// <summary>A building set on the map: its list entry and its map record, with these hit points.</summary>
    internal static Built Put(WorldState s, int side, Kind kind, int cx, int cz, int hitPoints, int house = 0)
    {
        var b = new Built { Kind = kind, Side = side, House = house, Cx = cx, Cz = cz };
        s.Structures.Add(b);
        Squares.Changed(s);
        var rec = Spice.Record(b.Info.Type, b.X, s.Ground.Height((ushort)b.X, (ushort)b.Z), b.Z, hitPoints, fuel: 0, heading: 0, s.Data.Main);
        rec[0x0F] = (byte)(side << 7);
        Houses.Put(rec, 0, b.Info.Type, house);
        StartState.StoreRecord(s.Grid, s.Overflow, rec);
        return b;
    }

    /// <summary>A builder at the end of its drive sets up: it goes, and a construction yard stands there whole, one of its four
    /// squares the builder's (script/unit.c Script_Unit_MCVDeploy: the first of the four ways that is good ground). Null
    /// when done, else why not.</summary>
    public static string? Deploy(WorldState s, Entity e, int side)
    {
        int ux = e.UW(0x4A) >> 9, uz = e.UW(0x4E) >> 9;
        foreach (var (cx, cz) in new[] { (ux, uz - 1), (ux - 1, uz - 1), (ux, uz), (ux - 1, uz) })
        {
            if (Valid(s, side, Kind.Yard, cx, cz, (ux, uz)) == 0) continue;
            e.B[0] = 0;                                                      // the machine is the yard now
            Put(s, side, Kind.Yard, cx, cz, Table[Kind.Yard].HitPoints, e.House).Wears = true;
            return null;
        }
        return "The MCV needs open rock to set up";
    }

    /// <summary>The valid squares for this kind nearest the side's yard, in rings.</summary>
    static (int Cx, int Cz)? Near(WorldState s, int side, Kind kind)
    {
        if (Of(s, side).FirstOrDefault(b => b.Kind == Kind.Yard) is not { } yard) return null;
        foreach (var ring in Enumerable.Range(0, 16))
            for (var a = -ring; a <= ring; a++)
                foreach (var (dx, dz) in new[] { (a, -ring), (a, ring), (-ring, a), (ring, a) })
                    if (Valid(s, side, kind, yard.Cx + dx, yard.Cz + dz) != 0) return (yard.Cx + dx, yard.Cz + dz);
        return null;
    }

    /// <summary>A check's aid (the live tool): a building of this side set down whole by its yard. Null: no room there.</summary>
    public static Built? Grant(WorldState s, int side, Kind kind) => PutNear(s, side, kind);

    /// <summary>A building set down whole by the side's yard, where it first fits (a scenario's given base).</summary>
    internal static Built? PutNear(WorldState s, int side, Kind kind) =>
        Near(s, side, kind) is var (cx, cz) ? Put(s, side, kind, cx, cz, Table[kind].HitPoints) : null;

    /// <summary>The yard's finished building placed where it first fits. Null when placed, else why not.</summary>
    public static string? PlaceNear(WorldState s, Built yard) =>
        yard.Ready && Near(s, yard.Side, yard.Next) is var (cx, cz) ? Place(s, yard, cx, cz) : "Nowhere to place it";

    /// <summary>What the side's power is: made (the windtraps, a hurt one its hit points' share and never under half) and used.</summary>
    public static (int Made, int Used) Power(WorldState s, int side)
    {
        int made = 0, used = 0;
        foreach (var b in Of(s, side))
        {
            var p = b.Info.Power;
            if (p >= 0) { used += p; continue; }
            var hp = HitPoints(s, b);
            made += hp >= b.Info.HitPoints ? -p : hp <= b.Info.HitPoints / 2 ? -p / 2 : -p * hp / b.Info.HitPoints;
        }
        return (made, used);
    }

    /// <summary>What the side can hold: its refineries' and silos' storage, 32000 at most (House_UpdateCreditsStorage).</summary>
    public static int Storage(WorldState s, int side) => Math.Min(32000, Of(s, side).Sum(b => b.Info.Storage));

    /// <summary>This record is the building's.</summary>
    static bool IsOf(WorldState s, Built b, byte[] rec, int at) =>
        Orders.TypeOf(s, rec, at) == b.Info.Type && Orders.PlaceOf(rec, at) is var (x, z) && Off(x, z, b.X, b.Z) < 64;

    /// <summary>A building's hit points now: its live record's, or its map record's, in the grid or in a full cell's list.</summary>
    public static int HitPoints(WorldState s, Built b)
    {
        foreach (var e in s.Entities.All)
            if (e.Alive && e.W(4) == b.Info.Type && Off(e.UW(0x4A), e.UW(0x4E), b.X, b.Z) < 64) return e.W(0x2A);
        foreach (var (rec, at, _) in Orders.Stored(s))
            if (IsOf(s, b, rec, at)) return (short)(rec[at + 4] << 8 | rec[at + 5]);
        return b.Info.HitPoints;
    }

    /// <summary>What the building may be asked to build now: the yard, every building whose needs stand; a factory, its units.</summary>
    public static bool Needs(WorldState s, int side, Kind kind) => Table[kind].Needs.All(n => Has(s, side, n));

    /// <summary>Structure_BuildObject: the yard starts a building. Null when started, else why not.</summary>
    public static string? Start(WorldState s, Built yard, Kind kind)
    {
        if (yard.Kind != Kind.Yard) return "Only a construction yard builds buildings";
        if (!Buildable.Contains(kind)) return "It does not build that";
        if (!Offered(s, yard.Side).Contains(kind)) return "Not in this mission";
        if (yard.Building) return "It is building already";
        if (!(yard.Side != 0 && s.Sortie?.Level is not null) && !Needs(s, yard.Side, kind)) return $"It needs {string.Join(" and ", Table[kind].Needs.Where(n => !Has(s, yard.Side, n)).Select(n => Table[n].Name.ToLowerInvariant()))} first";
        (yard.Building, yard.Structure, yard.Next, yard.CountDown, yard.Remainder, yard.Paid, yard.Ready) = (true, true, kind, Table[kind].Time << 8, 0, 0, false);
        return null;
    }

    /// <summary>A factory starts a unit. Null when started, else why not.</summary>
    public static string? Start(WorldState s, Built factory, int type)
    {
        if (!factory.Info.Builds.Contains(type)) return "It does not build that";
        if (!Offered(s, factory).Contains(type)) return "Not in this mission";
        if (factory.Building) return "It is building already";
        if (factory.Side == 0 && s.Sortie?.Level is { } level && type != ExtraKinds.Flapper && level.Count(s, 0) >= level.Most[0]) return "You can have no more units";
        (factory.Building, factory.Structure, factory.Item, factory.CountDown, factory.Remainder, factory.Paid, factory.Ready) = (true, false, type, Unit(type).Time << 8, 0, 0, false);
        return null;
    }

    /// <summary>Structure_CancelBuild: what it was building is dropped, what was paid given back.</summary>
    public static void Cancel(WorldState s, Built b)
    {
        if (!b.Building) return;
        s.PlayerAt(b.Side).SpiceBank += b.Paid;
        (b.Building, b.Ready, b.Paid) = (false, false, 0);
    }

    /// <summary>Structure_Place: the yard's finished building set on the map at these squares. Null when placed, else why not.</summary>
    public static string? Place(WorldState s, Built yard, int cx, int cz)
    {
        if (!yard.Building || !yard.Structure || !yard.Ready) return "Nothing is ready to place";
        var kind = yard.Next;
        var valid = Valid(s, yard.Side, kind, cx, cz);
        if (valid == 0) return "It cannot stand there";
        var info = Table[kind];
        if (kind is Kind.Slab or Kind.Slab4)
        {
            for (var dz = 0; dz < info.H; dz++)
                for (var dx = 0; dx < info.W; dx++) { s.Slabs.Add((cx + dx, cz + dz)); s.SlabSide[(cx + dx, cz + dz)] = yard.Side; }
            Squares.Changed(s);
        }
        else
        {
            var hp = info.HitPoints - (valid < 0 ? info.HitPoints / 2 * -valid / (info.W * info.H) : 0);
            var put = Put(s, yard.Side, kind, cx, cz, hp, yard.Again is { } lost ? s.LostHouse.GetValueOrDefault(lost, yard.House) : yard.House);
            put.Wears = true;
            if (kind == Kind.Refinery && yard.Side == 0 && !Harvester(s, put)) s.HarvestersOwed++;
        }
        (yard.Building, yard.Ready, yard.Paid) = (false, false, 0);
        return null;
    }

    /// <summary>A refinery the player places is sent a harvester of its own by carryall (viewport.c GUI_Widget_Viewport_Click,
    /// unit.c Unit_CreateWrapper). False: he has all the units he may have - it is owed him, and comes at a house tick once he
    /// has fewer (house.c GameLoop_House, harvestersIncoming).</summary>
    static bool Harvester(WorldState s, Built refinery)
    {
        if (s.Sortie?.Level is { } level && level.Count(s, 0) >= level.Most[0]) return false;
        Airlift.Bring(s, refinery);
        Hunter.Rules.Refinery.Say(s, "A harvester is heading to the refinery", 0);
        return true;
    }

    /// <summary>BUILDINGS WEAR BY THEMSELVES, Dune II's (structure.c GameLoop_Structure, tickDegrade): from the third
    /// campaign on, every 10800 game ticks each building set down in the game (Structure_Place marks it; one the scenario
    /// starts with is not marked, a wall never wears) that has over half its hit points loses its house's
    /// degradingAmount - Harkonnen 3, Ordos 2, the others 1 (table/houseinfo.c). So a base sinks to half unless mended.</summary>
    public const int WearEvery = 10800 * TickPasses / 30;
    static void Wear(WorldState s)
    {
        if (Campaign(s) < 2) return;
        foreach (var b in s.Structures.ToArray())
        {
            if (!b.Wears || b.Kind == Kind.Wall || HitPoints(s, b) <= b.Info.HitPoints / 2) continue;
            var house = b.House != 0 ? b.House - 1 : Houses.Main(s, b.Side);
            Hurt(s, b, house == Houses.Harkonnen ? 3 : house == Houses.Ordos ? 2 : 1);
        }
    }

    /// <summary>Once a pass in the command game: every TickPasses the builds go on and a side without a harvester is sent one.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        Unloading.Pass(s, ticks);
        if ((s.StructureClock += ticks) < TickPasses) return;
        s.StructureClock -= TickPasses;
        Shots.Look(s);
        Palace.Pass(s);
        if ((s.WearClock += TickPasses) >= WearEvery) { s.WearClock -= WearEvery; Wear(s); }
        foreach (var b in s.Structures.ToArray())
        {
            // OURS: not its turrets and rocket turrets - mended, they came back faster than launchers could wear them down
            // the computer mends what is under half its hit points, while it has any credits (structure.c GameLoop_Structure)
            if (b.Side != 0 && s.RivalAwake && !b.Repairing && b.Kind is not (Kind.Wall or Kind.Turret or Kind.RocketTurret) && s.PlayerAt(b.Side).SpiceBank != 0 && HitPoints(s, b) < b.Info.HitPoints / 2) b.Repairing = true;
            if (b.Repairing) { Mend(s, b); continue; }
            if (b.Kind == Kind.Repair) { Mending.Step(s, b); continue; }
            if (!b.Building || b.Ready) continue;
            if (!b.Structure && b.CountDown == 0) { Out(s, b); continue; }   // the unit is done and waits for a square to come out on
            var (cost, time) = b.Structure ? (Table[b.Next].Cost, Table[b.Next].Time) : (Unit(b.Item).Cost, Unit(b.Item).Time);
            var hp = HitPoints(s, b);
            var speed = hp < b.Info.HitPoints ? Math.Max(1, hp * 256 / b.Info.HitPoints) : 256;
            if (b.Side != 0) speed = Math.Min(speed, Campaign(s) * 20 + 95);  // the computer builds slower in all but the last campaign
            var step = cost * 256 / time;
            if (speed < 256) step = speed * step / 256;
            step += b.Remainder;
            var bank = s.PlayerAt(b.Side);
            // OURS: a yard's refinery for a side that has none goes on without the money, taking what there is - a side
            // that lost its only refinery with under its price in the bank had no income and no way back to one
            // ... and so does a factory's harvester for a side that has none: the one sent to such a side (EnsureHarvester)
            // waits while one is being built, and unpaid that one never came
            var free = b.Structure ? b.Next == Kind.Refinery && !Has(s, b.Side, Kind.Refinery)
                : b.Item == ExtraKinds.Harvester && !Unloading.HasHarvester(s, b.Side);
            var owed = free ? Math.Min(step / 256, bank.SpiceBank) : step / 256;
            if (owed > bank.SpiceBank) continue;                             // no money, no step
            b.Remainder = step & 0xFF;
            bank.SpiceBank -= owed;
            b.Paid += owed;
            if (speed < b.CountDown) { b.CountDown -= speed; continue; }
            (b.CountDown, b.Remainder) = (0, 0);
            if (b.Structure) b.Ready = true;
            else Out(s, b);
        }
        for (var side = 0; side < s.Sides; side++) EnsureHarvester(s, side);
        House(s);
        End(s);
        Turrets(s);
    }

    /// <summary>The turrets fire (script/structure.c Script_Structure_Fire): a turret's bullet does 20 with the tank's time
    /// between shots; a rocket turret's missile 30 with the launcher's, on a target 3 squares off or more, else it fires
    /// as a turret. The script that picks the range is not on disk: ours, the tank's reach for the turret and the
    /// launcher's for the rocket turret - 4 and 9 in Dune II's table, and in OUR measure: a machine here fires from
    /// Orders.FireRange (its shells are the game's own), so the turret reaches that and the rocket turret 9/4 of it, its
    /// missile from 3/4 of it out. (At 4 and 9 squares a turret reached four to nine times as far as any machine: a tank
    /// was gone before it was a third of the way in.) The nearest machine of the other side in range is hit
    /// (FindTargetUnit); its hit points go down at once - no shell flies.</summary>
    static void Turrets(WorldState s)
    {
        foreach (var t in s.Structures.ToArray())
        {
            if (t.Kind is not (Kind.Turret or Kind.RocketTurret)) continue;
            if ((t.Cool -= TickPasses) > 0) continue;
            // Dune II's (BUILD.EMC, script/structure.c): a turret reaches 5 squares and a rocket turret 8; the nearest
            // unit of the other side in sight (the original takes the last it finds - a slip of its own); a rocket
            // turret's rocket (30) from 3 squares, else the gun (20); 120 ticks and 80 to the next shot; nothing there:
            // it looks again after 120
            var range = (t.Kind == Kind.RocketTurret ? 8 : 5) * Shots.Square;
            var target = Orders.Units(s, 1 - t.Side).Where(u => Shots.Far(u.X, u.Z, t.X, t.Z) < range && (t.Side != 0 || Shots.Seen(s, u.X, u.Z, 0)))
                .OrderBy(u => Shots.Far(u.X, u.Z, t.X, t.Z)).Cast<Orders.Unit?>().FirstOrDefault();
            if (target is not { } u2)
            {
                // nothing on the ground: a rocket turret's missile goes for an aircraft of the other side over it - an
                // ornithopter or a carryall (Raid.AirReach, Shots.HitAir)
                if (t.Kind == Kind.RocketTurret) Shots.HitAir(s, t.Side, t.X, t.Z, Raid.AirReach, 30);
                t.Cool = 120 * TickPasses / 30;
                continue;
            }
            var rocket = t.Kind == Kind.RocketTurret && Shots.Far(u2.X, u2.Z, t.X, t.Z) >= 3 * Shots.Square;
            t.Cool = (rocket ? 120 : 80) * TickPasses / 30;
            Shots.Fire(s, t.X, t.Z, u2.X, u2.Z, rocket ? 30 : 20, rocket ? Shots.Flight.TurretRocket : Shots.Flight.Bullet, t.Side, null, fromTurret: true);
        }
    }

    /// <summary>House_EnsureHarvesterAvailable: a side with a refinery and no harvester anywhere (nor one being built) is sent one.</summary>
    static void EnsureHarvester(WorldState s, int side)
    {
        if (Of(s, side).FirstOrDefault(b => b.Kind == Kind.Refinery) is not { } refinery) return;
        if (Of(s, side).Any(b => b.Building && !b.Structure && b.Item == ExtraKinds.Harvester)) return;
        if (Unloading.HasHarvester(s, side)) return;
        Airlift.Bring(s, refinery);
        if (side == 0 && s.HarvestersOwed > 0) s.HarvestersOwed--;           // (the one owed him for that refinery: not sent twice)
        Hunter.Rules.Refinery.Say(s, "A harvester is heading to the refinery", side);
    }

    /// <summary>A factory's finished unit comes out onto a free square next to it. None is free: it stays inside, and nothing
    /// more is built there till one is (Dune II's factories hold it too).</summary>
    static void Out(WorldState s, Built factory)
    {
        if (Deliver(s, factory, factory.Item, to: 1)) (factory.Building, factory.Paid) = (false, 0);
    }

    /// <summary>A unit set down by a building of its side, with the unit table's hit points: on a free square of the ring
    /// `from` squares off, or one further out as far as `to` (Structure_FindFreePosition: anywhere in the ring; a harvester
    /// nearest the spice). The wing is no map thing: the side's ferry starts there (Ferry). False: no square is free.</summary>
    internal static bool Deliver(WorldState s, Built maker, int type, int from = 1, int to = Squares.Size)
    {
        if (type == ExtraKinds.Wing)
        {
            s.Wings.Add(new Ferry.Wing { Owner = maker.Side, House = maker.House, X = maker.X, Z = maker.Z, Y = s.Ground.Height((ushort)maker.X, (ushort)maker.Z) + Ferry.High });
            return true;
        }
        if (type == ExtraKinds.Flapper)                                      // no map thing either: it flies itself from over its factory (Raid)
        {
            s.Flappers.Add(new Raid.Flapper { Owner = maker.Side, House = maker.House, X = maker.X, Z = maker.Z, Y = s.Ground.Height((ushort)maker.X, (ushort)maker.Z) + Raid.High, Home = (maker.X, maker.Z) });
            return true;
        }
        if (Squares.Beside(s, maker, type == ExtraKinds.Harvester ? Unloading.SpiceBy(s, maker) : null, from, to) is not var (x, z)) return false;
        var rec = Spice.Record(type, x, s.Ground.Height((ushort)x, (ushort)z), z, Unit(type).HitPoints, fuel: 0x40, heading: 0);
        rec[0x0E] = Hunter.Rules.Refinery.VehicleRounds;
        rec[0x0F] = (byte)(maker.Side << 7);
        Houses.Put(rec, 0, type, maker.House);
        StartState.StoreRecord(s.Grid, s.Overflow, rec);
        Squares.Changed(s);
        // the player's armed unit guards where it is set down, as a Dune II unit's first action is to guard: standing with
        // no order it did not fire back (the computer gives its own their orders, Rival)
        if (maker.Side == 0 && Orders.Armed(type)) Orders.Give(s, type, x, z, 0, Orders.Kind.Guard, x, z);
        // a harvester harvests from where it is set down, either side's (unit.c Unit_SetPosition)
        if (type == ExtraKinds.Harvester) Orders.Give(s, type, x, z, maker.Side, Orders.Kind.Harvest, x, z);
        return true;
    }

    /// <summary>Structure_Destroy: a building's record ended (Vehicles.End). It leaves the list, its share of the side's
    /// storage goes with it, and a side with no building left has lost.</summary>
    public static void Destroyed(WorldState s, Entity e)
    {
        if (s.Structures.FirstOrDefault(b => b.Info.Type == e.W(4) && Off(e.UW(0x4A), e.UW(0x4E), b.X, b.Z) < 64) is { } gone) Gone(s, gone);
    }

    /// <summary>A building takes this much off its hit points, wherever it is kept (a flapper's shot, Raid): its live record's
    /// go under 0, where the game ends it at its next pass; its map record goes from the map and the building from the list.</summary>
    public static void Hurt(WorldState s, Built b, int damage)
    {
        foreach (var e in s.Entities.All)
            if (e.Alive && e.W(4) == b.Info.Type && Off(e.UW(0x4A), e.UW(0x4E), b.X, b.Z) < 64) { e.SetW(0x2A, e.W(0x2A) > damage ? e.W(0x2A) - damage : -1); return; }
        foreach (var (rec, at, list) in Orders.Stored(s))
        {
            if (!IsOf(s, b, rec, at)) continue;
            var hp = (short)(rec[at + 4] << 8 | rec[at + 5]) - damage;
            if (hp > 0) { rec[at + 4] = (byte)(hp >> 8); rec[at + 5] = (byte)hp; return; }
            rec[at] = rec[at + 1] = 0;
            list?.Remove(rec);
            Hunter.Rules.Refinery.Say(s, $"{(b.Side == 0 ? "Your" : "Their")} {b.Info.Name.ToLowerInvariant()} is destroyed", 0);
            Gone(s, b);
            return;
        }
    }

    /// <summary>A shot hits a building of the player's: he is told, once in 8 house ticks (structure.c Structure_HouseUnderAttack).</summary>
    public static void UnderAttack(WorldState s, Built b)
    {
        if (b.Side != 0 || s.AttackTold > 0) return;
        Hunter.Rules.Refinery.Say(s, "Base is under attack", 0);
        s.AttackTold = 8;
    }

    static void Gone(WorldState s, Built gone)
    {
        var bank = s.PlayerAt(gone.Side);
        var storage = Storage(s, gone.Side);
        bank.SpiceBank -= storage == 0 ? bank.SpiceBank : Math.Min(bank.SpiceBank, bank.SpiceBank * 256 / storage * gone.Info.Storage / 256);
        s.Structures.Remove(gone);
        Squares.Changed(s);
        Unloading.Lost(s, gone);
        if (gone.Side != 0) bank.SpiceBank += gone.Info.Cost / 2;             // the computer is paid half a lost building's cost: OURS - paid all of it, each building knocked down bought its own replacement and no attack wore it down
        if (gone.Side == Rival.Side) s.LostHouse[(gone.Kind, gone.Cx, gone.Cz)] = gone.House;
        if (gone.Side == Rival.Side && gone.Kind is not (Kind.Yard or Kind.Wall)) s.RivalLost.Add((gone.Kind, gone.Cx, gone.Cz));   // its yard builds it again
    }

    /// <summary>Dune II's campaign number for the handicaps that go by it: the mission less one; the island's game the last.</summary>
    public static int Campaign(WorldState s) => s.Sortie is { } m ? m.Level is { } level ? level.Step - 1 : Math.Max(0, Array.FindIndex(Mission.All, x => x.Name == m.Name)) : 8;

    /// <summary>A building's repair switched on or off (Structure_SetRepairingState): only one that is hurt. Null when
    /// done, else why not.</summary>
    public static string? Repair(WorldState s, Built b)
    {
        if (b.Kind == Kind.Wall) return "A wall is not repaired";
        if (!b.Repairing && HitPoints(s, b) >= b.Info.HitPoints) return "It is not damaged";
        b.Repairing = !b.Repairing;
        return null;
    }

    /// <summary>One building step of a repair, Dune II's (structure.c GameLoop_Structure): it costs
    /// ((2 x 256 / hit points) x cost + 128) / 256 credits and mends 5 hit points - the computer's 3 before the fourth
    /// campaign. Whole again, or the credits short, and the repair is over.</summary>
    static void Mend(WorldState s, Built b)
    {
        var bank = s.PlayerAt(b.Side);
        int full = b.Info.HitPoints, cost = (2 * 256 / full * b.Info.Cost + 128) / 256, now = HitPoints(s, b);
        if (cost > bank.SpiceBank || now >= full) { b.Repairing = false; return; }
        bank.SpiceBank -= cost;
        var add = b.Side == 0 || Campaign(s) >= 3 ? 5 : 3;
        Hurt(s, b, -Math.Min(add, full - now));
        if (now + add >= full) b.Repairing = false;
    }

    public const int HouseTick = 900 * TickPasses / 30, PowerTick = 10800 * TickPasses / 30;   // Dune II's 900 and 10800 game ticks

    /// <summary>The sides' house tick and power bill, Dune II's (house.c GameLoop_House), the first of each at the game's
    /// start as there.
    /// - MONEY OVER STORAGE, every HouseTick: the computer's credits are cut to its storage; the player's to the larger of
    ///   his storage and the credits he started with (WorldState.NoSilo), and once his storage passes those the floor is
    ///   gone for good.
    /// - SHORT OF POWER, every HouseTick (structure.c Structure_CalculateHitpointsMax): a building's top hit points are
    ///   its own times power made / used, never under half; one above that loses 1. A hurt building builds slower (Pass)
    ///   and a hurt windtrap makes less (Power). Walls are left out.
    /// - THE POWER BILL, every PowerTick: power used / 32 + 1 credits, or what the side has.</summary>
    static void House(WorldState s)
    {
        if (s.HouseClock <= 0)
        {
            s.HouseClock = HouseTick;
            if (s.AttackTold > 0) s.AttackTold--;
            if (s.HarvestersOwed > 0 && Of(s, 0).FirstOrDefault(b => b.Kind == Kind.Refinery) is { } first && Harvester(s, first)) s.HarvestersOwed--;
            for (var side = 0; side < s.Sides; side++)
            {
                var bank = s.PlayerAt(side);
                var storage = Storage(s, side);
                if (side != 0) bank.SpiceBank = Math.Min(bank.SpiceBank, storage);
                else
                {
                    var most = Math.Max(storage, s.NoSilo);
                    if (bank.SpiceBank > most) { bank.SpiceBank = most; Hunter.Rules.Refinery.Say(s, "Insufficient spice storage: spice is lost", side); }
                    if (storage > s.NoSilo) s.NoSilo = 0;
                }
                var (made, used) = Power(s, side);
                var share = used == 0 ? 256 : Math.Min(made * 256 / used, 256);
                foreach (var b in Of(s, side).Where(b => b.Kind != Kind.Wall).ToList())
                    if (Math.Max(b.Info.HitPoints * share / 256, b.Info.HitPoints / 2) < HitPoints(s, b)) Hurt(s, b, 1);
            }
        }
        s.HouseClock -= TickPasses;
        if (s.PowerClock <= 0)
        {
            s.PowerClock = PowerTick;
            for (var side = 0; side < s.Sides; side++)
            {
                var bank = s.PlayerAt(side);
                bank.SpiceBank -= Math.Min(bank.SpiceBank, Power(s, side).Used / 32 + 1);
            }
        }
        s.PowerClock -= TickPasses;
    }

    public const int NoEndBefore = 7200 * TickPasses / 30;                   // Dune II's 7200 game ticks, two minutes

    /// <summary>The game's end, Dune II's (opendune.c GameLoop_IsLevelFinished, GameLoop_IsLevelWon), looked at every
    /// building step: nothing ends in the first NoEndBefore passes; a side whose buildings are all gone has lost - walls,
    /// turrets and rocket turrets are not counted (nor slabs, which are no buildings here); a mission with a goal in
    /// credits is won when the player's bank reaches it.</summary>
    static void End(WorldState s)
    {
        if (s.Winner >= 0 || s.RivalAge < NoEndBefore) return;
        static bool Counted(Built b) => b.Kind is not (Kind.Wall or Kind.Turret or Kind.RocketTurret);
        if (s.Sortie?.Level is { } level)                                    // a level: what the file's flags say
        {
            bool mine = Of(s, 0).Any(Counted), theirs = Of(s, 1).Any(Counted);
            if (level.Ends(mine, theirs, s.PlayerAt(0).SpiceBank) is not { } won) return;
            (s.Winner, s.WonAt) = (won, s.BlankCount);
            Hunter.Rules.Refinery.Say(s, !mine ? "Your last building is gone. You lose" : won != 0 ? "You lose" : !theirs ? "Their last building is gone. You win!" : $"{level.Quota} credits brought in. You win!", 0);
            return;
        }
        for (var side = 0; side < s.Sides; side++)
        {
            if (Of(s, side).Any(Counted)) continue;
            (s.Winner, s.WonAt) = (1 - side, s.BlankCount);
            Hunter.Rules.Refinery.Say(s, side == 0 ? "Your last building is gone. You lose" : "Their last building is gone. You win!", 0);
            return;
        }
        if (s.Sortie is { Quota: > 0 } goal && s.PlayerAt(0).SpiceBank >= goal.Quota)
        {
            (s.Winner, s.WonAt) = (0, s.BlankCount);
            Hunter.Rules.Refinery.Say(s, $"{goal.Quota} credits brought in. You win!", 0);
        }
    }
}
