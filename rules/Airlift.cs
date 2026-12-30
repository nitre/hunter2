namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: what the carryall does besides taking harvesters to and from the spice (Ferry), Dune II's way
/// (the carryall's part of UNIT.EMC; script/unit.c Script_Unit_Pickup, Script_Unit_TransportDeliver; script/structure.c
/// Script_Structure_FindUnitByType; unit.c Unit_CallUnitByType; house.c GameLoop_House).
/// - IN THE AIR a unit is no map thing: the carryall holds it (Trip.Load) as a refinery holds the harvester inside. It takes
///   no orders and nothing fires at it. It counts as one of its side's units. What is seen hanging is a picture of it (Hung).
/// - ARRIVALS (Arrive): all a side's units due at one time come on one carryall from a random edge of the map to the
///   player's base: a free square within 7.5 of his first building. There they are set down one to a square, the last of
///   the list first.
/// - A NEW HARVESTER (Bring), for a side with a refinery and none, comes on one of its own straight into the refinery.
/// - A HURT GUARD (Call): a vehicle on guard with under half its hit points calls the nearest of its side's carryalls that has
///   nothing to do, when a repair bay is free. Till it comes the guard goes on as before. It is taken to the nearest free bay. A new
///   order, or no bay free any more, sends the carryall back to waiting. Without a carryall it stays where it is.
/// - CLOSED IN (Fetch): with no free square beside its refinery or bay a unit is taken out by the side's carryall, or when
///   that is busy or there is none by one that comes for it. A harvester goes to the field it was flown home from, the
///   computer's else to spice within 20 squares; one that was fetched to the bay, to its old post; any other to the free
///   square nearest. A square coming free first, it goes out by that and the carryall is not needed.
/// - A PLACE TAKEN meanwhile, a bay or a square: the carryall looks for a free square as Dune II's does (Ferry.Search).
/// - BETWEEN TWO SET-DOWNS, more still aboard, it flies at Ferry.Between.
/// - ONE THAT CAME FOR A JOB (WorldState.Visitors) flies off the map after it, any way. Dune II's circles a while first, and
///   looks for a free square by flying about at random; ours do neither.</summary>
public static class Airlift
{
    public const int Around = 120;                // the arrivals' place: this at most, in sixteenths of a square, off the building
    public const int SpiceWithin = 20;            // squares

    public enum Step { Fetch, Down, Up, Carry, Lower, Leave }

    /// <summary>One job of a carryall's.</summary>
    public sealed class Trip
    {
        public Step Step;
        public Orders.Order? Caller;              // the hurt guard it is on its way to
        public Structures.Built? From;            // the building it takes a unit out of, and which
        public Unloading.Cargo? Due;
        public Structures.Built? Into;            // the building it takes its load into
        public readonly List<Unloading.Cargo> Load = [];   // what it carries, the next to be set down first
        public (int X, int Z) To;
        public string? News;                      // said when the first is set down
        public bool Seek;                         // its place was taken: it looks for a free square (Ferry.Search)
        public bool Drift;                        // one set down and more aboard: it goes on the way it heads, at Ferry.Between, to the next free square
        public Entity? Hung;                      // the picture of what hangs under it (no kind word, as the carryall's own record)
    }

    static IEnumerable<Ferry.Wing> Flying(WorldState s) => s.Wings.Concat(s.Visitors).Where(w => w.Trip is not null);

    /// <summary>A carryall is out on one of these jobs.</summary>
    public static bool Any(WorldState s) => s.Visitors.Count > 0 || s.Wings.Any(w => w.Trip is not null);

    /// <summary>The units a side has in the air on these jobs.</summary>
    public static IEnumerable<Unloading.Cargo> Aloft(WorldState s, int side) => Flying(s).Where(w => w.Owner == side).SelectMany(w => w.Trip!.Load);

    /// <summary>This record is only the picture of a unit in the air.</summary>
    internal static bool Hangs(WorldState s, Entity e) => e.W(2) == 0 && Flying(s).Any(w => w.Trip!.Hung == e);

    /// <summary>The squares a carryall is setting a unit down on.</summary>
    internal static IEnumerable<(int X, int Z)> Landing(WorldState s) =>
        Flying(s).Where(w => w.Trip is { Step: Step.Lower, Into: null }).Select(w => (w.Trip!.To.X >> 9, w.Trip.To.Z >> 9));

    /// <summary>A carryall is setting a unit down into this building.</summary>
    internal static bool Lowering(WorldState s, Structures.Built b) => Flying(s).Any(w => w.Trip is { Step: Step.Lower } t && t.Into == b);

    static bool Idle(Ferry.Wing w) => w is { Trip: null, Held: null, Job: null, Doing: Ferry.Doing.Idle };

    /// <summary>The side's own carryall with nothing to do that is nearest a place. Null: none.</summary>
    static Ferry.Wing? Free(WorldState s, int side, int x, int z) => s.Wings.Where(w => w.Owner == side && Idle(w)).MinBy(w => Shots.Far((int)w.X, (int)w.Z, x, z));

    /// <summary>A unit can be set down into it: it stands, nothing is inside, nor on its last step there.</summary>
    static bool Room(WorldState s, Structures.Built b) => s.Structures.Contains(b) && b.Inside is null && !s.Bodies.Values.Any(w => w.Into == b && (w.Going || w.Fresh));

    /// <summary>The side's free repair bay nearest a place, no other carryall on its way to it.</summary>
    static Structures.Built? Bay(WorldState s, int side, int x, int z) => Structures.Of(s, side)
        .Where(b => b.Kind == Structures.Kind.Repair && Room(s, b) && !Flying(s).Any(w => w.Trip!.Into == b)).MinBy(b => Shots.Far(b.X, b.Z, x, z));

    /// <summary>A unit on guard: when it is hurt and there is what it takes, its side's carryall sets out for it.</summary>
    internal static void Call(WorldState s, Entity e, Orders.Order o)
    {
        if (!Mending.Takes(o.Type) || e.W(0x2A) * 256 / Structures.Unit(o.Type).HitPoints >= 128) return;
        if (Free(s, o.Owner, e.UW(0x4A), e.UW(0x4E)) is not { } w || Bay(s, o.Owner, e.UW(0x4A), e.UW(0x4E)) is null) return;
        w.Trip = new Trip { Caller = o };
    }

    /// <summary>What is in this building, done there, has no square to come out on: a carryall is sent for it, once.</summary>
    internal static void Fetch(WorldState s, Structures.Built b, Unloading.Cargo c)
    {
        if (Flying(s).Any(w => w.Trip!.From == b)) return;
        var w = Free(s, b.Side, b.X, b.Z) ?? Visitor(s, b.Side, b.House);
        w.Trip = new Trip { From = b, Due = c };
    }

    /// <summary>These units of a side's come to the player's base. False: there is no place for them there.</summary>
    internal static bool Arrive(WorldState s, int side, IEnumerable<(int Type, int House)> units, string news)
    {
        if (Place(s, 0) is not { } to) return false;
        var trip = new Trip { Step = Step.Carry, To = to, News = news };
        foreach (var (type, house) in units.Reverse()) trip.Load.Add(New(side, type, house));
        Visitor(s, side, trip.Load[0].House).Trip = trip;
        return true;
    }

    /// <summary>A new harvester for a side that has none comes straight into its refinery (house.c House_EnsureHarvesterAvailable,
    /// unit.c Unit_CreateWrapper).</summary>
    internal static void Bring(WorldState s, Structures.Built refinery)
    {
        var c = New(refinery.Side, ExtraKinds.Harvester, refinery.House);
        (c.Order.X, c.Order.Z, c.Order.Kind, c.Order.Still, c.Order.Fuel) = (refinery.X, refinery.Z, Orders.Kind.Harvest, -1, 0x40);
        var trip = new Trip { Step = Step.Carry, Into = refinery, To = (refinery.X, refinery.Z) };
        trip.Load.Add(c);
        Visitor(s, refinery.Side, refinery.House).Trip = trip;
    }

    static Unloading.Cargo New(int side, int type, int house) =>
        new() { Order = new Orders.Order { Owner = side, Type = type }, HitPoints = Structures.Unit(type).HitPoints, Fuel = 0x40, Rounds = Refinery.VehicleRounds, House = house };

    /// <summary>A free square by a side's first building, or with none by its first unit (map.c Map_FindLocationTile).</summary>
    static (int X, int Z)? Place(WorldState s, int side)
    {
        int x, z;
        if (Structures.Of(s, side).FirstOrDefault(b => b.Kind != Structures.Kind.Wall) is { } b) (x, z) = (Squares.Mid(b.Cx), Squares.Mid(b.Cz + b.Info.H - 1));
        else if (Orders.Units(s, side) is [var u, ..]) (x, z) = (u.X, u.Z);
        else return null;
        for (var n = 0; n < 200; n++)
        {
            var off = s.FlightDice.Next(256);
            while (off > Around) off /= 2;
            var way = s.FlightDice.Next(256) * Math.PI / 128;
            int cx = (int)(x + Math.Sin(way) * off * Squares.Sq / 16) >> 9, cz = (int)(z + Math.Cos(way) * off * Squares.Sq / 16) >> 9;
            if (Squares.Free(s, cx, cz)) return (Squares.Mid(cx), Squares.Mid(cz));
        }
        return Squares.Nearest(s, x, z);
    }

    /// <summary>The squares the map played goes from and to, each way.</summary>
    internal static (int From, int To) Played(WorldState s) => s.Sortie?.Level is { } level ? level.Bounds : (Desert.First, Desert.First + Desert.Side - 1);

    /// <summary>A carryall that comes for a job, over a random square of a random edge of the map.</summary>
    static Ferry.Wing Visitor(WorldState s, int side, int house)
    {
        var (from, to) = Played(s);
        var edge = s.FlightDice.Next(4);
        var along = Squares.Mid(s.FlightDice.Next(from, to + 1));
        var (x, z) = edge switch { 0 => (along, Squares.Mid(to)), 1 => (Squares.Mid(to), along), 2 => (along, Squares.Mid(from)), _ => (Squares.Mid(from), along) };
        var w = new Ferry.Wing { Owner = side, House = house, X = x, Z = z, Y = Ferry.Ground(s, x, z) + Ferry.High };
        s.Visitors.Add(w);
        return w;
    }

    /// <summary>The job is over: the side's own carryall waits where it is, one that came for it flies off.</summary>
    static void Done(WorldState s, Ferry.Wing w)
    {
        Unhang(w.Trip!);
        if (!s.Visitors.Contains(w)) { w.Trip = null; return; }
        w.Trip = new Trip { Step = Step.Leave };
        w.Heading = (ushort)(s.FlightDice.Next(256) << 8);
    }

    static void Unhang(Trip t)
    {
        if (t.Hung is { Alive: true } e && e.W(2) == 0) e.B[0] = 0;
        t.Hung = null;
    }

    /// <summary>One pass of a carryall on a job. live: this pass's units under orders; one it takes is dropped from there.
    /// False: it has left the map.</summary>
    internal static bool Fly(WorldState s, Ferry.Wing w, int ticks, List<(Entity E, Orders.Order O)> live)
    {
        var t = w.Trip!;
        var caller = t.Caller is { } o ? live.FirstOrDefault(p => p.O == o).E : null;
        if (t.Step is Step.Fetch or Step.Down && !(t.From is { } b
                ? s.Structures.Contains(b) && b.Inside is { } c && c == t.Due
                : caller is not null && t.Caller!.Kind == Orders.Kind.Guard && Bay(s, w.Owner, caller.UW(0x4A), caller.UW(0x4E)) is not null))
        {
            Done(s, w);
            if (w.Trip is null) { Ferry.Show(s, w, moving: false); return true; }
            t = w.Trip;
        }
        var cruise = Ferry.Ground(s, w.X, w.Z) + Ferry.High;
        var moving = false;
        switch (t.Step)
        {
            case Step.Fetch:
            case Step.Down:
                var (x, z) = t.From is { } at ? (at.X, at.Z) : (caller!.UW(0x4A), caller.UW(0x4E));
                if (t.Step == Step.Fetch)
                {
                    Ferry.Height(w, cruise, ticks);
                    moving = true;
                    if (Ferry.Toward(s, w, x, z, ticks)) t.Step = Step.Down;
                    break;
                }
                (w.X, w.Z) = (x, z);
                if (!Ferry.Height(w, Ferry.Ground(s, x, z) + Ferry.Hook(s), ticks) || caller is not null && s.Bodies.ContainsKey(caller)) break;
                if (t.From is { } from)
                {
                    from.Inside = null;
                    t.Load.Add(t.Due!);
                    t.To = Back(s, from, t.Due!);
                }
                else
                {
                    t.Into = Bay(s, w.Owner, x, z)!;
                    t.To = (t.Into.X, t.Into.Z);
                    var cargo = Unloading.Take(s, caller!, t.Caller!);
                    cargo.Back = (x, z);
                    t.Load.Add(cargo);
                    live.RemoveAll(p => p.E == caller);
                    Squares.Changed(s);
                }
                (t.Caller, t.From, t.Due, t.Step) = (null, null, null, Step.Up);
                break;
            case Step.Up:
                if (Ferry.Height(w, cruise, ticks)) t.Step = Step.Carry;
                break;
            case Step.Carry:
                Ferry.Height(w, cruise, ticks);
                moving = true;
                if (t.Seek)
                {
                    if (!Ferry.Search(s, w, ticks)) break;
                    (t.To, t.Seek) = (((int)w.X, (int)w.Z), false);
                }
                else if (t.Drift)
                {
                    if (!Ferry.Along(s, w, Ferry.Between * ticks)) { (t.Drift, t.Seek) = (false, true); break; }
                    if (!Squares.Free(s, (int)w.X >> 9, (int)w.Z >> 9)) break;
                    (t.To, t.Drift) = ((Squares.Mid((int)w.X >> 9), Squares.Mid((int)w.Z >> 9)), false);
                }
                else
                {
                    if (!Ferry.Toward(s, w, t.To.X, t.To.Z, ticks)) break;
                    if (t.Into is { } into)
                    {
                        if (!Room(s, into)) { (t.Into, t.Seek) = (null, true); break; }
                    }
                    else if (!Squares.Free(s, t.To.X >> 9, t.To.Z >> 9)) { t.Seek = true; break; }
                    else t.To = (Squares.Mid(t.To.X >> 9), Squares.Mid(t.To.Z >> 9));
                }
                (w.X, w.Z) = t.To;
                t.Step = Step.Lower;
                Squares.Changed(s);
                break;
            case Step.Lower:
                if (!Ferry.Height(w, Ferry.Ground(s, w.X, w.Z) + Ferry.Hook(s), ticks)) break;
                var next = t.Load[0];
                if (t.Into is { } home)
                {
                    if (!Room(s, home)) { (t.Into, t.Step, t.Seek) = (null, Step.Carry, true); break; }
                    Unloading.Into(home, next);
                }
                else
                {
                    if (Unloading.Land(s, w.Owner, next, t.To.X, t.To.Z, w.Heading >> 8) is not { } down) break;   // no free slot for its record yet
                    Unloading.Settle(s, down, next);
                }
                if (t.News is { } news) Refinery.Say(s, news, 0);
                (t.News, t.Into) = (null, null);
                t.Load.RemoveAt(0);
                Unhang(t);
                (t.Step, t.Drift) = (Step.Carry, true);                      // the next one: slowly on, to the next free square
                if (t.Load.Count == 0) Done(s, w);
                Squares.Changed(s);
                break;
            case Step.Leave:
                Ferry.Height(w, cruise, ticks);
                moving = true;
                var way = w.Heading * Math.PI / 32768;
                (w.X, w.Z) = (w.X + Math.Sin(way) * Ferry.Speed(s) * ticks, w.Z + Math.Cos(way) * Ferry.Speed(s) * ticks);
                var (first, last) = Played(s);
                if (Math.Min(w.X, w.Z) >= (first - 1) * Squares.Sq && Math.Max(w.X, w.Z) < (last + 2) * Squares.Sq) break;
                if (w.E is { Alive: true } gone && gone.W(2) == 0) gone.B[0] = 0;
                return false;
        }
        Ferry.Show(s, w, moving);
        if (w.Trip is { Load: [var top, ..] } now) Hang(s, w, now, top);
        return true;
    }

    /// <summary>Where a unit taken out of a building goes.</summary>
    static (int X, int Z) Back(WorldState s, Structures.Built b, Unloading.Cargo c) =>
        c.Order.Type != ExtraKinds.Harvester ? c.Back ?? (b.X, b.Z)
        : c.Order.Field ?? (b.Side != 0 ? Spice.Search(s, b.Cx, b.Cz + b.Info.H - 1, SpiceWithin) : null) ?? (b.X, b.Z);

    /// <summary>The picture of what it carries, made again whenever it is gone (the map screen, a save and a quit free it).</summary>
    static void Hang(WorldState s, Ferry.Wing w, Trip t, Unloading.Cargo c)
    {
        var type = c.Order.Type;
        if (t.Hung is not { Alive: true } had || had.W(4) != type || had.W(2) != 0)
        {
            Unhang(t);
            t.Hung = s.Players == 1 && !s.Entities.All[0].Alive ? null
                : StartState.SpawnInFreeSlot(s, (int)w.X, (int)w.Y, (int)w.Z, type, 0, 0);
        }
        if (t.Hung is not { } e) return;
        (e.Side, e.House) = (w.Owner, c.House);
        Ferry.Hold(s, e, w.X, w.Y - Ferry.Hook(s), w.Z, w.Heading, 0);
    }
}
