namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: each unit has a square of its own, Dune II's way (unit.c Unit_GetTileEnterScore,
/// Unit_StartMovement, Unit_Move and Unit_SetPosition; script/unit.c Script_Unit_CalculateRoute; structure.c
/// Structure_FindFreePosition).
/// - STANDING, it is on the middle of its square, and nothing else may come onto that square.
/// - UNDER WAY it goes from one square's middle to the next in a straight line, one of eight ways, and holds both squares
///   till it is there. A step once begun is finished, whatever becomes of its order. Its speed is that of the ground it is
///   going onto. It turns to a new way standing.
/// - WHERE IT MAY GO: onto any square without a unit or a building - a machine not onto mountain - across a corner too. A tracked unit or a
///   harvester also goes onto the square of the other side's man, and kills him on getting there. The step onto any square
///   of the refinery it was sent to takes a harvester into it, and of its repair bay a vehicle.
/// - ITS WAY is asked for Steps squares at a time. A square of it taken meanwhile: it asks again a little later, longer
///   each time. No way over the ground at all: what it was going for is dropped.
/// - SENT TO A PLACE it ends on the free square nearest there. Several sent together: a square each (Places).
/// - SET DOWN - a new unit by its factory, a unit out of its refinery or repair bay, what the wing carries, an arrival - it is
///   always on the middle of a free square (Beside, Nearest).
/// - THE BOARD is which squares are held: filled once a pass from the units, the steps under way and the buildings. A step
///   that begins is marked on it at once, so no two units take one square in the same pass.
/// - MOUNTAIN takes only a unit on foot, slowly (table/landscapeinfo.c: 64 on foot, 0 for all else on the ground). Nothing is
///   set down or built on it.
/// - ROCK is Dune II's three (SandZone.RockWhole): a rock square's speed is its own kind's (Orders.Pace).</summary>
public static class Squares
{
    public const int Size = Terrain.Size, Sq = Structures.Square;
    public const int Steps = 14;                                             // the squares a way is asked for at a time
    public const int Waits = 500;                                            // passes it stands near where it was sent, or by spice it cannot get to, before it leaves it at that
    public const byte Slab = 5;                                              // the kind of ground a slab and a building's square are, beside SandZone's own
    const double Slant = Sq * 1.4142135623730951;                            // a step to a corner square
    const int CrushWithin = 96;                                              // of the middle: 48 of Dune II's 256
    const int Gone = 3;                                                      // a unit under way more than this many squares off is taken to be gone by the time it gets there
    public const byte Spice = 6;                                             // ... and sand or dune with spice on it
    public const byte RockEdge = 7, RockTip = 8;                             // ... and Dune II's "mostly rock" and "partial rock" (SandZone.RockWhole)
    const int Grounds = RockTip + 1;
    const byte Machine = 1, Man = 2, TheirMan = 4, Moving = 8, Building = 16, Closed = 32, Standing = 64, Steep = 128, Units = Machine | Man | TheirMan;
    static readonly int[] Dx = [0, 1, 1, 1, 0, -1, -1, -1], Dz = [1, 1, 0, -1, -1, -1, 0, 1];   // north, then clockwise

    /// <summary>A unit's step from one square to the next.</summary>
    public sealed class Body
    {
        public int Type, Side, AtX, AtZ, Fuel;                               // At: where it was last pass
        public double Pace;                                                  // world units a pass
        public (int X, int Z) From, To;                                      // squares
        public double Done, Length, Over;                                    // Over: how much further it could have gone in the pass it got there
        public bool Going, Fresh;                                            // under way; got there in the last pass
        public Structures.Built? Into;                                       // the refinery or repair bay it drives into
    }

    /// <summary>Which squares are held, and the ground they are of.</summary>
    public sealed class Board
    {
        internal bool Stale = true;                                          // something was put down or taken away: filled again when next asked
        internal SandZone? Of;
        internal int Stamp;                                                  // of the buildings Area was made for
        internal readonly byte[] Holds = new byte[Size * Size], On = new byte[Size * Size], Dir = new byte[Size * Size];
        internal readonly byte[] Walls = new byte[Size * Size];              // whose wall is there, its side + 1
        internal readonly bool[] Shut = new bool[Size * Size];               // ground nothing goes onto
        internal readonly bool[] Steep = new bool[Size * Size];              // mountain: only a unit on foot goes onto it
        internal readonly byte[] Rock = new byte[Size * Size];               // RockEdge or RockTip where the rock is that, else 0
        internal readonly int[] Walk = new int[Size * Size];                 // the piece of ground a square is of for a unit on foot, mountain with it
        internal readonly sbyte[] Dry = new sbyte[Size * Size * 8];          // the island: the line to the next square keeps to the land (0: not looked at yet)
        internal readonly int[] Area = new int[Size * Size], Room = new int[Size * Size + 1], Prev = new int[Size * Size];   // the piece of open ground a square is of, buildings left out, and its number of squares
        internal readonly double[] Cost = new double[Size * Size];
    }

    /// <summary>A unit as the board finds it: live (E), or its record on the map.</summary>
    sealed record Found(Entity? E, byte[]? Rec, int At, List<byte[]>? List, int Type, int Side, int X, int Z);

    static int At(int cx, int cz) => cz * Size + cx;
    static bool In(int cx, int cz) => (uint)cx < Size && (uint)cz < Size;
    static (int X, int Z) MidOf(int i) => (Mid(i % Size), Mid(i / Size));
    /// <summary>The middle of a square, along one axis.</summary>
    public static int Mid(int c) => c * Sq + Sq / 2;
    static byte Bit(int type, int side) => !ExtraKinds.IsOnFoot(type) ? Machine : side == 0 ? Man : TheirMan;
    static bool Crushes(int type) => !ExtraKinds.IsOnFoot(type) && type is not (ExtraKinds.Runner or ExtraKinds.Tripod);

    public static bool UnderWay(WorldState s, Entity e) => s.Bodies.TryGetValue(e, out var b) && b.Going;
    static bool Lifted(WorldState s, Entity e) => s.FerryHeld.Contains(e) || s.Orders.GetValueOrDefault(e) is { Carried: true };

    /// <summary>Something was put down or taken away outside a step.</summary>
    public static void Changed(WorldState s) => s.Board.Stale = true;
    static Board Now(WorldState s) { if (s.Board.Stale) Fill(s, null); return s.Board; }
    /// <summary>Nothing is on this square and a unit may stand on it.</summary>
    public static bool Free(WorldState s, int cx, int cz) => In(cx, cz) && Now(s).Holds[At(cx, cz)] == 0;
    /// <summary>A unit stands on this square, goes onto it or leaves it.</summary>
    public static bool Held(WorldState s, int cx, int cz) => In(cx, cz) && (Now(s).Holds[At(cx, cz)] & Units) != 0;

    /// <summary>The board from the buildings, the steps under way and the units. astray: gets the units that do not stand as
    /// the rule has it, not marked; null: each is marked where it is.</summary>
    static void Fill(WorldState s, List<Found>? astray)
    {
        var b = s.Board; var h = b.Holds;
        b.Stale = false;
        if (s.Planet?.Faces[s.Planet.Current].Sand is not { } sand) { Array.Fill(h, Closed); return; }
        if (b.Of != sand) Land(s, b, sand);
        sand.Kind.CopyTo(b.On, 0);
        for (var i = 0; i < b.On.Length; i++)
            if (b.Rock[i] != 0) b.On[i] = b.Rock[i];
            else if (s.SpiceOn[i] > 0 && b.On[i] is SandZone.Sand or SandZone.Dune) b.On[i] = Spice;
        for (var i = 0; i < h.Length; i++) h[i] = b.Shut[i] ? Closed : b.Steep[i] ? Steep : (byte)0;
        foreach (var (cx, cz) in s.Slabs) if (In(cx, cz)) b.On[At(cx, cz)] = Slab;
        Array.Clear(b.Walls);
        var stamp = 17;
        foreach (var q in s.Structures)
        {
            if (q.Kind == Structures.Kind.Wall && In(q.Cx, q.Cz)) b.Walls[At(q.Cx, q.Cz)] = (byte)(q.Side + 1);
            stamp = unchecked(stamp * 31 + At(q.Cx, q.Cz) * 32 + (int)q.Kind);
            for (var dz = 0; dz < q.Info.H; dz++)
                for (var dx = 0; dx < q.Info.W; dx++)
                    if (In(q.Cx + dx, q.Cz + dz)) { h[At(q.Cx + dx, q.Cz + dz)] |= Building; b.On[At(q.Cx + dx, q.Cz + dz)] = Slab; }
        }
        if (stamp != b.Stamp) { b.Stamp = stamp; Areas(s, b); }
        foreach (var w in s.Wings)
            if (w is { Held: not null, Doing: Ferry.Doing.Lower }) h[At(w.To.X >> 9, w.To.Z >> 9)] |= Machine | Moving;
        foreach (var (cx, cz) in Airlift.Landing(s)) h[At(cx, cz)] |= Machine | Moving;
        foreach (var w in s.Bodies.Values)
            if (w.Going)
            {
                var bit = (byte)(Bit(w.Type, w.Side) | Moving);
                h[At(w.From.X, w.From.Z)] |= bit; h[At(w.To.X, w.To.Z)] |= bit;
            }
        void Stand(Found u)
        {
            int cx = u.X >> 9, cz = u.Z >> 9, i = At(cx, cz);
            var good = u.X == Mid(cx) && u.Z == Mid(cz) && (h[i] & (Closed | Building | Standing)) == 0 && ((h[i] & Steep) == 0 || ExtraKinds.IsOnFoot(u.Type))
                && (ExtraKinds.IsOnFoot(u.Type) || (h[i] & Machine) == 0);   // (a man where a tank is going: about to be run down)
            if (!good && astray is not null) { astray.Add(u); return; }
            h[i] |= (byte)(Bit(u.Type, u.Side) | Standing);
        }
        foreach (var e in s.Entities.All)
            if (Orders.Free(s, e) && !UnderWay(s, e) && !Lifted(s, e)) Stand(new(e, null, 0, null, e.W(4), e.Side, e.UW(0x4A), e.UW(0x4E)));
        foreach (var (rec, at, list) in Orders.Stored(s))
        {
            var type = Orders.TypeOf(s, rec, at);
            if (rec[at + 2] != 0 || !Orders.Drives(s, type)) continue;
            var (x, z) = Orders.PlaceOf(rec, at);
            if (Ferry.Loaded(s, type, rec[at + 0x0F] >> 7, x, z)) continue;
            if (s.Bodies.Values.Any(w => w.Going && w.Type == type && w.AtX == x && w.AtZ == z)) continue;                      // a unit under way whose record waits for a slot
            Stand(new(null, rec, at, list, type, rec[at + 0x0F] >> 7, x, z));
        }
    }

    /// <summary>The ground nothing goes onto: sea, and in a mission all outside its desert. And the mountain inside.</summary>
    static void Land(WorldState s, Board b, SandZone sand)
    {
        (b.Of, b.Stamp) = (sand, 0);
        Array.Clear(b.Dry);
        for (var cz = 0; cz < Size; cz++)
            for (var cx = 0; cx < Size; cx++)
            {
                var kind = sand.Kind[At(cx, cz)];
                var shut = kind == SandZone.Sea || (s.Sortie is not null ? (uint)(cx - Desert.First) >= Desert.Side || (uint)(cz - Desert.First) >= Desert.Side
                    : !s.Ground.Sample((ushort)Mid(cx), (ushort)Mid(cz)).Land);
                (b.Shut[At(cx, cz)], b.Steep[At(cx, cz)]) = (shut, !shut && kind == SandZone.Mountain);
                b.Rock[At(cx, cz)] = sand.RockWhole(cx, cz) switch { 1 => RockEdge, 0 => RockTip, _ => 0 };
            }
    }

    /// <summary>The pieces of open ground: squares a unit can get to from one another when no other unit is in the way - a
    /// machine's (Area, and how many squares each has), and those of a unit on foot, which mountain does not part (Walk).</summary>
    static void Areas(WorldState s, Board b)
    {
        Array.Clear(b.Area); Array.Clear(b.Walk); Array.Clear(b.Room);
        Pieces(b.Area, Closed | Building | Steep, b.Room);
        Pieces(b.Walk, Closed | Building, null);
        void Pieces(int[] area, int shut, int[]? room)
        {
            var id = 0; var queue = new Queue<int>();
            for (var i = 0; i < Size * Size; i++)
            {
                if (area[i] != 0 || (b.Holds[i] & shut) != 0) continue;
                area[i] = ++id; queue.Enqueue(i);
                while (queue.TryDequeue(out var at))
                {
                    if (room is not null) room[id]++;
                    for (var d = 0; d < 8; d++)
                    {
                        int nx = at % Size + Dx[d], nz = at / Size + Dz[d];
                        if (!In(nx, nz) || area[At(nx, nz)] != 0 || (b.Holds[At(nx, nz)] & shut) != 0 || !Dry(s, b, at, d)) continue;
                        area[At(nx, nz)] = id; queue.Enqueue(At(nx, nz));
                    }
                }
            }
        }
    }

    /// <summary>The line from this square to the next that way is over land all along. A mission has no sea.</summary>
    static bool Dry(WorldState s, Board b, int at, int d)
    {
        if (s.Sortie is not null) return true;
        ref var known = ref b.Dry[at * 8 + d];
        if (known == 0)
        {
            known = 1;
            for (var k = 1; k <= 8 && known > 0; k++)
                if (!s.Ground.Sample((ushort)(Mid(at % Size) + Dx[d] * 64 * k), (ushort)(Mid(at / Size) + Dz[d] * 64 * k)).Land) known = -1;
        }
        return known > 0;
    }

    /// <summary>This refinery or repair bay stands, is empty and has a square there.</summary>
    static bool Takes(WorldState s, Structures.Built r, int cx, int cz) => s.Structures.Contains(r) && r.Inside is null && r.Covers(cx, cz);

    /// <summary>Once a pass, before anything is decided: every step's unit found again, what got to its building taken in, and
    /// the board filled. A unit that does not stand as the rule has it - put on the map off a middle, on another's square, on
    /// a building's or on closed ground - goes to the free square nearest.</summary>
    public static void Pass(WorldState s)
    {
        foreach (var (was, b) in s.Bodies.ToArray())
        {
            var e = was;
            if (!(Orders.Free(s, e) && e.W(4) == b.Type && Math.Max(Math.Abs(e.UW(0x4A) - b.AtX), Math.Abs(e.UW(0x4E) - b.AtZ)) <= Orders.Near))
            {
                var found = Orders.Find(s, b.Type, b.AtX, b.AtZ, Orders.Near, out var full);
                if (found is null && full) continue;                         // on the map, and no slot for it yet
                s.Bodies.Remove(was);
                if (found is null || s.Bodies.ContainsKey(found)) continue;  // it is gone
                s.Bodies[e = found] = b;
            }
            if (b.Going)
            {
                e.SetW(0x3E, Speed(b)); e.B[0x18] = 0;
                if (e.W(0x34) < b.Fuel) e.SetW(0x34, b.Fuel);
                continue;
            }
            if (!b.Fresh) { s.Bodies.Remove(e); continue; }
            b.Fresh = false; e.SetW(0x3E, 0);
            if (b.Type == ExtraKinds.Saboteur && Palace.Arrived(s, e, b.Side, b.To.X, b.To.Z)) { s.Bodies.Remove(e); continue; }
            if (b.Into is not { } home || !Takes(s, home, b.To.X, b.To.Z)) continue;
            s.Bodies.Remove(e);
            Unloading.Enter(s, home, e, s.Orders.GetValueOrDefault(e)
                ?? new Orders.Order { Owner = e.Side, Type = b.Type, Kind = Orders.Kind.Harvest, X = b.AtX, Z = b.AtZ, LastX = b.AtX, LastZ = b.AtZ, Fuel = e.W(0x34), Still = -1, Rounds = e.W(0x32) });
        }
        var astray = new List<Found>();
        Fill(s, astray);
        foreach (var u in astray)
            if (Nearest(s, u.X, u.Z) is var (x, z)) { Put(s, u, x, z); s.Board.Holds[At(x >> 9, z >> 9)] |= (byte)(Bit(u.Type, u.Side) | Standing); }
    }

    /// <summary>A unit put standing on a square's middle.</summary>
    static void Put(WorldState s, Found u, int x, int z)
    {
        var y = s.Ground.Height((ushort)x, (ushort)z);
        if (u.E is { } e)
        {
            e.SetW(0x4A, x); e.SetW(0x4C, y); e.SetW(0x4E, z); e.SetW(0x50, x); e.SetW(0x52, y); e.SetW(0x54, z);
            e.SetW(0x74, y); e.SetW(0x76, 0); e.SetW(0x3E, 0); e.B[0x18] = 0; e.B[0x1E] = 0xFF;
            if (s.Orders.TryGetValue(e, out var o)) (o.LastX, o.LastZ, o.Way) = (x, z, null);
            return;
        }
        var rec = u.Rec!.AsSpan(u.At, 16).ToArray();
        u.Rec![u.At] = u.Rec[u.At + 1] = 0;
        if (u.List is null) s.FuelLow.Remove(u.At); else u.List.Remove(u.Rec);
        (rec[6], rec[7], rec[8], rec[9], rec[10], rec[11]) = ((byte)(x >> 8), (byte)x, (byte)(y >> 8), (byte)y, (byte)(z >> 8), (byte)z);
        StartState.StoreRecord(s.Grid, s.Overflow, rec);
        foreach (var o in s.Orders.Values)
            if (o.Type == u.Type && Math.Max(Math.Abs(o.LastX - u.X), Math.Abs(o.LastZ - u.Z)) <= Orders.Near) (o.LastX, o.LastZ, o.Way) = (x, z, null);
    }

    /// <summary>A unit under way moved on by a pass: how far, for Movement to settle it there. Null: it is not under way.</summary>
    public static (short X, short Y, short Z)? Step(WorldState s, Entity e, int ticks)
    {
        if (!s.Bodies.TryGetValue(e, out var b) || !b.Going) return null;
        b.Done += b.Pace * ticks;
        int fx = Mid(b.From.X), fz = Mid(b.From.Z), x = Mid(b.To.X), z = Mid(b.To.Z);
        if (b.Done < b.Length) (x, z) = (fx + (int)Math.Round((x - fx) * b.Done / b.Length), fz + (int)Math.Round((z - fz) * b.Done / b.Length));
        else
        {
            (b.Over, b.Going, b.Fresh) = (b.Done - b.Length, false, true);
            if (b.Side == 0) Shots.Uncover(s, x, z, Shots.Sight(b.Type));
        }
        (b.AtX, b.AtZ) = (x, z);
        if (s.Orders.TryGetValue(e, out var o)) (o.LastX, o.LastZ) = (x, z);
        if (Crushes(b.Type) && b.Length - b.Done < CrushWithin && (Now(s).Holds[At(b.To.X, b.To.Z)] & Bit(ExtraKinds.Rifleman, 1 - b.Side)) != 0)
            foreach (var man in Orders.Units(s, 1 - b.Side))
                if (ExtraKinds.IsOnFoot(man.Type) && man.X >> 9 == b.To.X && man.Z >> 9 == b.To.Z) Orders.Hurt(s, man, 30000);
        return ((short)(x - e.UW(0x4A)), (short)(s.Ground.Height((ushort)x, (ushort)z) - e.W(0x4C)), (short)(z - e.UW(0x4E)));
    }

    /// <summary>A unit of this type and side may go onto the square now. into: the building it is sent into. A saboteur also
    /// goes onto the other side's walls.</summary>
    static bool Opens(Board b, int i, int type, int side, Structures.Built? into)
    {
        var h = b.Holds[i];
        if ((h & Closed) != 0 || (h & Steep) != 0 && !ExtraKinds.IsOnFoot(type)) return false;
        if ((h & Building) != 0) return into is not null && into.Covers(i % Size, i / Size) || type == ExtraKinds.Saboteur && b.Walls[i] == 2 - side;
        return (h & Units) == 0 || Crushes(type) && (h & Units) == Bit(ExtraKinds.Rifleman, 1 - side);
    }

    /// <summary>What a unit goes for: the free square nearest a place; that very square; any square its target is in range
    /// from; a building's square, to go in.</summary>
    internal enum Goal { Near, On, Range, Into }

    /// <summary>A standing unit's next move toward its goal: it turns, and takes the next square of its way when that is free.
    /// to: the place. at: the building that is fired at or gone into. range: world units.</summary>
    internal static Orders.Went Go(WorldState s, Entity e, Orders.Order o, int ticks, Goal goal, (int X, int Z) to, int range = 0, Structures.Built? at = null)
    {
        int cx = e.UW(0x4A) >> 9, cz = e.UW(0x4E) >> 9, own = At(cx, cz), end = At(to.X >> 9, to.Z >> 9);
        var into = goal == Goal.Into ? at : null;
        if (goal is Goal.Near or Goal.On && own == end) { o.Way = null; return Orders.Went.There; }
        if (goal == Goal.Range ? Shots.Far(o.Leg.X, o.Leg.Z, to.X, to.Z) > 2 * Sq : o.Leg != to)   // a new goal. (A target that moves: its way holds while it is within two squares of where it was.)
        {
            (o.Way, o.Leg, o.Slow) = (null, to, 0);
            if (goal != Goal.Range) (o.Held, o.Tries) = (0, 0);
        }
        o.Slow += ticks;                                                     // since its last step
        if (goal == Goal.Near && o.Slow > Waits && Shots.Far(Mid(cx), Mid(cz), to.X, to.Z) <= 3 * Sq) { o.Way = null; return Orders.Went.There; }
        if (o.Slow > (goal == Goal.On ? Waits : Orders.GiveUp)) { (o.Way, o.Slow) = (null, 0); return Orders.Went.NoWay; }
        if (o.Held > 0 && (o.Held -= ticks) > 0) return Orders.Went.Going;   // it waits before it asks again
        if (o.Way is null || o.Next >= o.Way.Count || o.Stood != s.Structures.Count)   // (a building more or less: asked again)
        {
            o.Stood = s.Structures.Count;
            var way = Ask(s, e, o.Type, own, goal, end, to, range, at, out var there);
            if (there || way is null) { o.Way = null; return there ? Orders.Went.There : Orders.Went.NoWay; }
            (o.Way, o.Next) = (way, 0);
            if (way.Count == 0) { Refused(o); return Orders.Went.Going; }
        }
        int nx = o.Way[o.Next].X >> 9, nz = o.Way[o.Next].Z >> 9;
        if (Math.Max(Math.Abs(nx - cx), Math.Abs(nz - cz)) != 1 || !Opens(Now(s), At(nx, nz), o.Type, e.Side, into)) { Refused(o); return Orders.Went.Going; }
        var d = 0;
        while (Dx[d] != nx - cx || Dz[d] != nz - cz) d++;
        var turn = (short)((d << 13) - e.UW(0x7E));
        var heading = (ushort)(e.UW(0x7E) + Math.Clamp((int)turn, -Orders.TurnOf(o.Type) * ticks, Orders.TurnOf(o.Type) * ticks));
        e.SetW(0x7E, heading); e.HeadingFine = heading;
        if (heading != (ushort)(d << 13)) return Orders.Went.Going;
        var over = s.Bodies.TryGetValue(e, out var had) ? had.Over : 0;
        var pace = Orders.Pace(e, o.Type, s.Board.On[At(nx, nz)]);
        s.Bodies[e] = new Body
        {
            Type = o.Type, Side = e.Side, AtX = Mid(cx), AtZ = Mid(cz), From = (cx, cz), To = (nx, nz), Done = over, Length = (d & 1) != 0 ? Slant : Sq,
            Pace = pace, Fuel = e.W(0x34), Going = true, Into = into is not null && into.Covers(nx, nz) ? into : null,
        };
        e.SetW(0x3E, Speed(s.Bodies[e])); e.B[0x18] = 0;
        s.Board.Holds[At(nx, nz)] |= (byte)(Bit(o.Type, e.Side) | Moving);
        (o.Next, o.Slow, o.Held, o.Tries) = (o.Next + 1, 0, 0, 0);
        return Orders.Went.Going;
    }

    /// <summary>A step's speed as the record's word has it: whole units.</summary>
    static int Speed(Body b) => Math.Max(1, (int)Math.Round(b.Pace));

    /// <summary>The next square is taken: the way is dropped, and asked for again 8 passes on, then 16, 32 and 64.</summary>
    static void Refused(Orders.Order o) => (o.Way, o.Held, o.Tries) = (null, 8 << Math.Min(o.Tries, 3), o.Tries + 1);

    /// <summary>The way to a goal: the middles of its next Steps squares. With no way through as the units stand now, the way
    /// to the nearest it can get; an empty one: it is there already. Null: the ground itself has none. there: its own
    /// square is the one it was sent to.</summary>
    static List<(int X, int Z)>? Ask(WorldState s, Entity e, int type, int own, Goal goal, int end, (int X, int Z) to, int range, Structures.Built? at, out bool there)
    {
        var b = Now(s);
        there = false;
        var area = ExtraKinds.IsOnFoot(type) ? b.Walk : b.Area;
        var solid = (byte)(Moving | Standing | Closed | Building | (ExtraKinds.IsOnFoot(type) ? 0 : Steep));
        if (goal == Goal.Near && (end = Target(b, area, own, end)) == own) { there = true; return []; }
        (int X, int Z)[] aims = goal is Goal.Near or Goal.On ? [MidOf(end)] : at is null ? [to] : [.. Of(at)];
        var into = goal == Goal.Into ? at : null;
        double Left(int i)                                                   // at least this far still, straight there
        {
            var least = double.MaxValue;
            var (x, z) = MidOf(i);
            foreach (var (ax, az) in aims) { int dx = Math.Abs(x - ax), dz = Math.Abs(z - az); least = Math.Min(least, Math.Max(dx, dz) + 0.41421356 * Math.Min(dx, dz)); }
            return goal == Goal.Range ? Math.Max(0, least - range) : least;
        }
        bool InRange(int i) => aims.Any(q => Shots.Far(Mid(i % Size), Mid(i / Size), q.X, q.Z) <= range);
        bool Ends(int i) => goal switch { Goal.Into => at!.Covers(i % Size, i / Size), Goal.Range => InRange(i), _ => i == end };
        var pace = new double[Grounds];
        for (var k = 0; k < Grounds; k++) pace[k] = Orders.Pace(e, type, (byte)k);
        var turnPasses = 0x2000 / (double)Orders.TurnOf(type);              // an eighth of a turn, standing
        var fast = pace.Max();
        Array.Fill(b.Cost, double.MaxValue);
        int ox = own % Size, oz = own / Size, best = own;
        var near = Left(own); var found = false;
        (b.Cost[own], b.Prev[own], b.Dir[own]) = (0, -1, (byte)((e.UW(0x7E) + 0x1000 >> 13) & 7));
        var open = new PriorityQueue<int, double>();
        open.Enqueue(own, near / fast);
        while (open.TryDequeue(out var q, out var f))
        {
            var left = Left(q);
            if (f > b.Cost[q] + left / fast + 1e-6) continue;                // come to by a better way since
            if (q != own && Ends(q)) { (best, found) = (q, true); break; }
            if (left < near - 1) (best, near) = (q, left);
            for (var d = 0; d < 8; d++)
            {
                int nx = q % Size + Dx[d], nz = q / Size + Dz[d];
                if (!In(nx, nz)) continue;
                var n = At(nx, nz);
                if (!Opens(b, n, type, e.Side, into)
                    && !((b.Holds[n] & solid) == Moving && Math.Max(Math.Abs(nx - ox), Math.Abs(nz - oz)) > Gone)) continue;
                if (!Dry(s, b, q, d)) continue;
                var turn = Math.Abs(d - b.Dir[q]);
                var c = b.Cost[q] + ((d & 1) != 0 ? Slant : Sq) / pace[b.On[n]] + Math.Min(turn, 8 - turn) * turnPasses;
                if (c >= b.Cost[n]) continue;
                (b.Cost[n], b.Prev[n], b.Dir[n]) = (c, q, (byte)d);
                open.Enqueue(n, c + Left(n) / fast);
            }
        }
        if (!found)
        {
            var mine = area[own];
            if (!(goal switch
            {
                Goal.Into => Round(at!, 1).Any(r => In(r.X, r.Z) && area[At(r.X, r.Z)] == mine),
                Goal.Range => Enumerable.Range(0, Size * Size).Any(i => area[i] == mine && InRange(i)),
                _ => area[end] == mine,
            })) return null;
        }
        var way = new List<(int X, int Z)>();
        for (var i = best; i != own; i = b.Prev[i]) way.Add(MidOf(i));
        way.Reverse();
        if (way.Count > Steps) way.RemoveRange(Steps, way.Count - Steps);
        return way;
    }

    /// <summary>The squares of one piece of ground outward from a place, the nearest over the ground first; from a place not of
    /// it, from its squares nearest there.</summary>
    static IEnumerable<(int I, double D)> Out(int[] areas, int end, int area)
    {
        var seen = new HashSet<int>(); var open = new PriorityQueue<int, double>();
        for (var ring = 0; ring < Size && open.Count == 0; ring++)
            foreach (var (dx, dz) in Ring(ring))
                if (In(end % Size + dx, end / Size + dz) && At(end % Size + dx, end / Size + dz) is var i && areas[i] == area) open.Enqueue(i, ring + Math.Min(Math.Abs(dx), Math.Abs(dz)) / 2.0);
        while (open.TryDequeue(out var at, out var far))
        {
            if (!seen.Add(at)) continue;
            yield return (at, far);
            for (var d = 0; d < 8; d++)
            {
                int nx = at % Size + Dx[d], nz = at / Size + Dz[d];
                if (In(nx, nz) && areas[At(nx, nz)] == area && !seen.Contains(At(nx, nz))) open.Enqueue(At(nx, nz), far + ((d & 1) != 0 ? 1.414 : 1));
            }
        }
    }

    /// <summary>The steps from a square to every square of the ring that far round it.</summary>
    static IEnumerable<(int X, int Z)> Ring(int ring)
    {
        if (ring == 0) { yield return (0, 0); yield break; }
        for (var dz = -ring; dz <= ring; dz++)
            for (var dx = -ring; dx <= ring; dx += Math.Abs(dz) == ring ? 1 : 2 * ring) yield return (dx, dz);
    }

    /// <summary>The square a unit sent to a place ends on: the free one nearest there, its own when no free one is nearer.</summary>
    static int Target(Board b, int[] areas, int own, int end)
    {
        var free = -1; var fd = 0.0;
        foreach (var (i, d) in Out(areas, end, areas[own]))
        {
            if (free >= 0 && d > fd + 0.01) break;
            if (i == own) return own;
            if (free < 0 && (b.Holds[i] & Units) == 0) (free, fd) = (i, d);
        }
        return free < 0 ? own : free;
    }

    /// <summary>A unit can be set down here: a free square, and not in a hole closed in by buildings.</summary>
    static bool Sits(Board b, int cx, int cz) => In(cx, cz) && b.Holds[At(cx, cz)] == 0 && b.Room[b.Area[At(cx, cz)]] >= Structures.OpenSquares;

    /// <summary>The middle of the free square nearest a place, the place's own first. Null: there is none.</summary>
    public static (int X, int Z)? Nearest(WorldState s, int x, int z)
    {
        var b = Now(s);
        for (var ring = 0; ring < Size; ring++)
        {
            (int X, int Z)? best = null; var bd = int.MaxValue;
            foreach (var (dx, dz) in Ring(ring))
                if (Sits(b, (x >> 9) + dx, (z >> 9) + dz) && (X: Mid((x >> 9) + dx), Z: Mid((z >> 9) + dz)) is var q && Shots.Far(q.X, q.Z, x, z) is var d && d < bd) (best, bd) = (q, d);
            if (best is not null) return best;
        }
        return null;
    }

    /// <summary>The middles of a building's squares.</summary>
    internal static IEnumerable<(int X, int Z)> Of(Structures.Built b)
    {
        for (var dz = 0; dz < b.Info.H; dz++)
            for (var dx = 0; dx < b.Info.W; dx++) yield return (Mid(b.Cx + dx), Mid(b.Cz + dz));
    }

    /// <summary>How many squares off the building this one is: 1 next to it, 0 its own.</summary>
    static int Apart(Structures.Built b, int cx, int cz) =>
        Math.Max(Math.Max(b.Cx - cx, cx - (b.Cx + b.Info.W - 1)), Math.Max(Math.Max(b.Cz - cz, cz - (b.Cz + b.Info.H - 1)), 0));

    /// <summary>This square is next to the building.</summary>
    public static bool By(Structures.Built b, int cx, int cz) =>
        Apart(b, cx, cz) == 1;

    /// <summary>The squares of the ring that far round a building, in order round it from its south-west corner.</summary>
    public static IEnumerable<(int X, int Z)> Round(Structures.Built b, int ring)
    {
        int x0 = b.Cx - ring, z0 = b.Cz - ring, x1 = b.Cx + b.Info.W - 1 + ring, z1 = b.Cz + b.Info.H - 1 + ring;
        for (var x = x0; x < x1; x++) yield return (x, z0);
        for (var z = z0; z < z1; z++) yield return (x1, z);
        for (var x = x1; x > x0; x--) yield return (x, z1);
        for (var z = z1; z > z0; z--) yield return (x0, z);
    }

    /// <summary>The middle of a free square by a building, in the ring from round it or, with none there, in the next ones as
    /// far as to: the nearest to toward, or with no such place the first from anywhere in the ring on. No nearer than from to
    /// any other building either: with 2 it stands in no gap between two. Null: there is none.</summary>
    public static (int X, int Z)? Beside(WorldState s, Structures.Built b, (int X, int Z)? toward = null, int from = 1, int to = Size)
    {
        var board = Now(s);
        for (var ring = from; ring <= to; ring++)
        {
            var round = Round(b, ring).ToList();
            var start = toward is null ? s.ShotDice.Next(round.Count) : 0;
            var free = Enumerable.Range(0, round.Count).Select(k => round[(start + k) % round.Count])
                .Where(q => Sits(board, q.X, q.Z) && (from < 2 || s.Structures.All(o => Apart(o, q.X, q.Z) >= from))).Select(q => (X: Mid(q.X), Z: Mid(q.Z))).ToList();
            if (free.Count > 0) return toward is var (tx, tz) ? free.MinBy(q => Shots.Far(q.X, q.Z, tx, tz)) : free[0];
        }
        return null;
    }

    /// <summary>A square each for units sent to one place together: the squares nearest there, each to the unit nearest it
    /// that has none yet. In the units' order.</summary>
    public static List<(int X, int Z)> Places(WorldState s, int x, int z, List<(int X, int Z)> units)
    {
        var b = Now(s);
        var own = units.Select(u => At(u.X >> 9, u.Z >> 9)).ToList();
        var places = units.Select(_ => (x, z)).ToList();
        foreach (var group in Enumerable.Range(0, units.Count).GroupBy(k => b.Area[own[k]]))
        {
            if (group.Key == 0) continue;
            var left = group.ToList();
            foreach (var (i, _) in Out(b.Area, At(x >> 9, z >> 9), group.Key))
            {
                if ((b.Holds[i] & Units) != 0 && !own.Contains(i)) continue;
                var (mx, mz) = MidOf(i);
                var k = left.MinBy(k => Shots.Far(units[k].X, units[k].Z, mx, mz));
                places[k] = (mx, mz);
                left.Remove(k);
                if (left.Count == 0) break;
            }
        }
        return places;
    }

    /// <summary>What stands against the rule now, for a check: a square two units hold, a unit standing off its square's middle,
    /// on closed ground or on a building.</summary>
    public static List<string> Faults(WorldState s)
    {
        var faults = new List<string>();
        var held = new Dictionary<(int, int), List<(int Type, int Side, bool Going)>>();
        void Hold((int, int) at, int type, int side, bool going)
        {
            if (!held.TryGetValue(at, out var list)) held[at] = list = [];
            foreach (var h in list)
                if (!((h.Going || going) && h.Side != side && (Crushes(type) && ExtraKinds.IsOnFoot(h.Type) || Crushes(h.Type) && ExtraKinds.IsOnFoot(type))))   // (a man being run down)
                    faults.Add($"square {at}: {ExtraKinds.Name(h.Type)} of side {h.Side}{(h.Going ? " under way" : "")} and {ExtraKinds.Name(type)} of side {side}{(going ? " under way" : "")}");
            list.Add((type, side, going));
        }
        Fill(s, null);
        foreach (var w in s.Bodies.Values)
            if (w.Going) { Hold(w.From, w.Type, w.Side, true); Hold(w.To, w.Type, w.Side, true); }
        foreach (var u in Orders.Units(s))
        {
            int cx = u.X >> 9, cz = u.Z >> 9;
            if (s.Bodies.Values.Any(w => w.Going && w.Type == u.Type && w.AtX == u.X && w.AtZ == u.Z)
                || u.Order is { Carried: true } || Ferry.Loaded(s, u.Type, u.Side, u.X, u.Z)
                || s.Wings.Any(w => w is { Held: { Alive: true } load } && (load.UW(0x4A), load.UW(0x4E)) == (u.X, u.Z))) continue;
            var name = $"{ExtraKinds.Name(u.Type)} of side {u.Side} at {u.X},{u.Z}";
            if (u.X != Mid(cx) || u.Z != Mid(cz)) faults.Add($"{name}: off its middle");
            if ((s.Board.Holds[At(cx, cz)] & Closed) != 0 || (s.Board.Holds[At(cx, cz)] & Steep) != 0 && !ExtraKinds.IsOnFoot(u.Type)) faults.Add($"{name}: on closed ground");
            if ((s.Board.Holds[At(cx, cz)] & Building) != 0 && !(u.Order is { Dock: { } dock } && dock.Covers(cx, cz)) && !s.Bodies.Values.Any(w => w.Fresh && w.Into is { } home && home.Covers(cx, cz))) faults.Add($"{name}: on a building");
            Hold((cx, cz), u.Type, u.Side, false);
        }
        return faults;
    }
}
