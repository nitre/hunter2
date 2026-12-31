namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie): THE WING, a flying crane that carries harvesters as Dune II's carryall
/// does - out to the field and home, so a harvester is on the open sand only while it gathers.
/// - IN THE GAMES WITH A SOLDIER one a player, OURS: it comes with the first harvester he sends to harvest, by his refinery.
///   THE COMMAND GAME's are built at the hi-tech factory for 800, as many as a side likes (WorldState.Wings). Each waits in
///   the air where it last set one down.
/// - THE LIFT IN THE COMMAND GAME, Dune II's (Called): a full harvester calls a carryall for the way home however near
///   home is, and one put out of the refinery calls one for the way back to its field. One to be had (Spare), it stands and
///   waits; none, it drives that way. It calls for no other way.
/// - THE LIFT IN THE GAMES WITH A SOLDIER, OURS: a harvester on a harvest order whose next leg (to a specimen, or home) is
///   longer than Far stands and asks for it (Wanted), and waits while the wing is busy. The wing flies to it (Speed: in the games with a soldier Pace a blank - Dune II's carryall goes 200 to
///   the harvester's 20, ten times ours' 3.03; in the command game Fast, the table's own), comes down over it, takes it up, carries it to where it was going and sets it down. Asked by several,
///   it takes the nearest that no other wing is on its way to, one at a time. With no wing in the world a harvester drives.
/// - A NEW ORDER, OR NONE, FOR WHAT IT CARRIES: it sets the harvester down where it is (over the sea: where it was
///   taking it), and the new order goes on from there.
/// - SHOT DOWN (the command game: Shots.HitAir, Lost): 100 hit points; a rocket turret, a trooper and a launcher of the other
///   side fire at it. It goes with all it carries.
/// - IN THE AIR neither is anything's prey or touch: the wing and what it carries are held out of the game's own movement
///   (WorldState.FerryHeld; placed here each pass, as Convoy's escorts are), pass through everything (flags bit 21) and
///   make no shake (Planet.WormPass). A harvester standing to wait makes none either.
/// - THE WING IS NO MAP THING: its record has no kind word (+$02 = 0, as a shot's), so the map screen, a save or a quit
///   free it and never store it; the next pass makes it again where it was. What it carries is stored on the ground
///   under it (Objects.WriteBack), and is taken up again when its order finds it.
/// - THE COMMAND GAME: it sets a harvester down on the middle of a free square, or on the refinery kept for it (Squares);
///   a square taken meanwhile, it looks for a free one as Dune II's does (Search).
/// Not saved: after a load there is no wing till a harvester is sent to harvest again.</summary>
public static class Ferry
{
    public const double Pace = 3.03 * 200 / 20;   // world units a blank, in the games with a soldier
    /// <summary>The command game's, worked out as its units' speeds are (Orders.Pace): the carryall's speed factor of 200 at 255
    /// of 256 is 12 sixteens of Dune II's units a movement tick.</summary>
    public const double Fast = 192 * 2 / Shots.PassesAMtick;
    /// <summary>The command game's two slower speeds, its script's (UNIT.EMC): 40 of 256 on its way to the next set-down with
    /// more still aboard, one sixteen a movement tick; 128 of 256 with a load and no place for it, six sixteens.</summary>
    public const double Between = 16 * 2 / Shots.PassesAMtick, Seeking = 96 * 2 / Shots.PassesAMtick;
    internal static double Speed(WorldState s) => s.Commander ? Fast : Pace;
    public const int Far = 2500;                  // a leg longer than this is flown
    public const int High = 600;                  // it flies this far over the ground
    /// <summary>What it carries hangs this far under it: a harvester's height, as each game draws one (UnitSize).</summary>
    internal static int Hook(WorldState s) => s.Commander ? 360 : 150;
    public const int Climb = 10;                  // height a blank, up or down
    const int Over = 40;                          // it is over a place within this

    public enum Doing { Idle, ToPick, Down, Up, Carry, Lower }

    public sealed class Wing
    {
        public int Owner;
        public int House;                         // the command game: whose colours it wears (Houses)
        public double X, Y, Z;
        public ushort Heading;
        public Doing Doing;
        public Orders.Order? Job;                 // the order of the harvester it is fetching or carrying (null: carried with no order)
        public Entity? Held;                      // the record it carries
        public (int X, int Z) To;                 // where it is taking it
        public Entity? E;                         // its own record this pass (made again whenever it is gone)
        public Airlift.Trip? Trip;                // the command game: another job than a harvester's, and what it carries on it (Airlift)
        public bool Sought;                       // the command game: the square it came to was taken, and it looks for another (Search)
        public int SearchLeft;                    // ... the passes left of the leg it is on
        public bool SearchSlow;                   // ... and that this is the slow leg
        public int Curves;                        // ... with a full harvester: the bends flown before its next look for a refinery (Refine)
        public int Hp = HitPoints;                // the command game: its hit points (Shots.HitAir)
        public (double X, double Z) Step;         // ... how far it flew a tick, its last pass
        public int Fall;                          // ... shot down: the passes it still flies on (Falls)
    }
    public const int HitPoints = 100;             // the carryall's, the table's

    static int Off(double x, double z, double tx, double tz) => (int)Math.Max(Math.Abs(x - tx), Math.Abs(z - tz));
    internal static int Ground(WorldState s, double x, double z) => s.Ground.Height((ushort)Math.Clamp(x, 0, 65535), (ushort)Math.Clamp(z, 0, 65535));

    /// <summary>This record on the map is what a wing carries, put there under it (Objects.WriteBack) till its order finds it.</summary>
    internal static bool Loaded(WorldState s, int type, int side, int x, int z) => type == ExtraKinds.Harvester && s.Wings.Any(w =>
        w is { Held: { } load } && w.Owner == side && !(load.Alive && load.W(4) == type && load.Flag(21)) && Off(w.X, w.Z, x, z) <= 2 * Over);

    /// <summary>A harvester about to go to dest: true when the wing takes (or is taking) it there, so it must not drive.</summary>
    public static bool Wanted(WorldState s, Entity e, Orders.Order o, (int X, int Z) dest)
    {
        if (o.Carried) return true;
        if (!s.Wings.Any(w => w.Owner == o.Owner && w.E is { Alive: true }) || Off(e.UW(0x4A), e.UW(0x4E), dest.X, dest.Z) <= Far) { o.Lift = null; return false; }
        o.Lift = s.Commander ? (Squares.Mid(dest.X >> 9), Squares.Mid(dest.Z >> 9)) : dest;
        e.SetW(0x3E, 0); e.B[0x18] = 0;
        return true;
    }

    /// <summary>THE COMMAND GAME: a carryall of this side's is to be had for this order - one with nothing to do, and not
    /// wanted by another that called before it (Dune II's free carryall: nothing under it and going nowhere, unit.c
    /// Unit_CallUnitByType).</summary>
    internal static bool Spare(WorldState s, Orders.Order o) =>
        s.Wings.Count(w => w.Owner == o.Owner && w.Hp > 0 && Airlift.Idle(w))
        > s.Orders.Values.Count(q => q != o && q.Owner == o.Owner && q.Lift is not null && !q.Carried && !s.Wings.Any(w => w.Job == q));

    /// <summary>THE COMMAND GAME, Dune II's call for a carryall (UNIT.EMC $0370, script/unit.c Script_Unit_CallUnitByType):
    /// a harvester going to dest - home when full, or back to its field out of the refinery - calls one, however near
    /// dest is. One to be had: it stands and waits for it (true). None: it drives, and does not call again on that way
    /// (Script_Unit_GoToClosestStructure turns it to a plain move).</summary>
    public static bool Called(WorldState s, Entity e, Orders.Order o, (int X, int Z) dest)
    {
        if (o.Carried) return true;
        if (o.Drives) return false;
        if (!(o.Lift is not null && s.Wings.Any(w => w.Job == o)) && !Spare(s, o)) { (o.Lift, o.Drives) = (null, true); return false; }
        o.Lift = (Squares.Mid(dest.X >> 9), Squares.Mid(dest.Z >> 9));
        e.SetW(0x3E, 0); e.B[0x18] = 0;
        return true;
    }

    /// <summary>Once a pass, after the orders have found their machines (live: each order's record, checked this pass) and
    /// before they step: each player's wing made if he has a harvest order and none yet, then flown.</summary>
    public static void Pass(WorldState s, int ticks, List<(Entity E, Orders.Order O)> live)
    {
        s.FerryHeld.Clear();
        foreach (var (_, o) in live)
            if (o.Kind == Orders.Kind.Harvest && !s.Wings.Any(w => w.Owner == o.Owner) && !s.Commander)   // (the command game's wing is built at the hi-tech factory)
            {
                var (rx, rz) = Refinery.Spot(s, s.Sides > 1 ? o.Owner : 0);
                s.Wings.Add(new Wing { Owner = o.Owner, X = rx + 350, Z = rz + 350, Y = Ground(s, rx + 350, rz + 350) + High });
            }
        foreach (var w in s.Wings.Concat(s.Visitors).Where(w => w.Hp <= 0).ToArray())
            if (Falls(s, w, ticks)) Lost(s, w);
        foreach (var w in s.Wings.ToArray())
        {
            if (w.Hp <= 0) continue;
            var (x, z) = (w.X, w.Z);
            if (w.Trip is not null) Airlift.Fly(s, w, ticks, live);
            else Fly(s, w, ticks, live);
            w.Step = ((w.X - x) / Math.Max(1, ticks), (w.Z - z) / Math.Max(1, ticks));
        }
        foreach (var w in s.Visitors.ToArray())
        {
            if (w.Hp <= 0) continue;
            var (x, z) = (w.X, w.Z);
            if (!Airlift.Fly(s, w, ticks, live)) s.Visitors.Remove(w);
            w.Step = ((w.X - x) / Math.Max(1, ticks), (w.Z - z) / Math.Max(1, ticks));
        }
    }

    /// <summary>HOW LONG AN AIRCRAFT SHOT DOWN FLIES ON before it goes off, Dune II's (the ornithopter's and the carryall's own
    /// parts of UNIT.EMC: a wait of `first` game ticks - 15 and 10 - then one of a throw of 0 to 59, each cut to whole
    /// script steps of 5 ticks, and a step more for each wait that is not none), in passes.</summary>
    internal static int FallPasses(WorldState s, int first)
    {
        var more = s.FlightDice.Next(256) * 60 / 256 / 5;
        return (first / 5 + 1 + (more > 0 ? more + 1 : 0)) * 5 * Structures.TickPasses / 30;
    }

    /// <summary>A carryall with no hit points left flies on as it was flying, what it carries under it, for FallPasses.
    /// True: its time is up. OURS: it sinks to the ground on the way (Dune II's ground is flat).</summary>
    static bool Falls(WorldState s, Wing w, int ticks)
    {
        if (w.Fall == 0) w.Fall = FallPasses(s, 10);
        if ((w.Fall -= ticks) <= 0) return true;
        double x = w.X + w.Step.X * ticks, z = w.Z + w.Step.Z * ticks;
        if (Edge(s, x, z) is null) (w.X, w.Z) = (x, z);
        var ground = Ground(s, w.X, w.Z);
        w.Y = Math.Max(ground, w.Y - (w.Y - ground) * ticks / (w.Fall + ticks));
        Show(s, w, moving: true);
        if (w.Held is { Alive: true } load) Hold(s, load, w.X, w.Y - Hook(s), w.Z, w.Heading, 0);
        if (w.Trip is { Hung: { Alive: true } hung } && hung.W(2) == 0) Hold(s, hung, w.X, w.Y - Hook(s), w.Z, w.Heading, 0);
        return false;
    }

    /// <summary>A carryall shot down has come down: it goes off where it is, with its type's hit points as any unit that goes
    /// off (Script_Unit_ExplosionSingle; no mark on the ground: the carryall's crash has none, table/explosion.c), and what
    /// it carries goes with it - the units of a job (Airlift) are no more, a harvester it holds falls and is destroyed.</summary>
    static void Lost(WorldState s, Wing w)
    {
        s.Wings.Remove(w); s.Visitors.Remove(w);
        var aboard = w.Trip?.Load.Count ?? 0;
        if (w.Trip is { Hung: { Alive: true } hung } && hung.W(2) == 0) hung.B[0] = 0;
        if (w.Job is { } job) (job.Carried, job.Lift) = (false, null);
        if (w.Held is { Alive: true } held) { held.SetL(6, held.Flags & ~(1 << 21)); held.SetW(0x2A, -1); aboard++; }   // (the game ends it at its next pass)
        if (w.E is { Alive: true } e && e.W(2) == 0) e.B[0] = 0;
        Shots.Explode(s, (int)w.X, (int)w.Z, HitPoints, w.Owner, null, blast: Shots.BigBlast);
        var line = $"{(w.Owner == 0 ? "Your carryall is lost" : "Their carryall is destroyed")}{(aboard > 0 ? $", {aboard} aboard" : "")}";
        Refinery.Say(s, line, 0);
        s.OrderNews.Add((0, line));
        if (s.OrderNews.Count > 16) s.OrderNews.RemoveAt(0);
    }

    /// <summary>A step toward a place; true once over it.</summary>
    internal static bool Toward(WorldState s, Wing w, double tx, double tz, int ticks, double? pace = null)
    {
        double dx = tx - w.X, dz = tz - w.Z, far = Math.Sqrt(dx * dx + dz * dz);
        if (far <= Over) return true;
        var step = Math.Min((pace ?? Speed(s)) * ticks, far);
        (w.X, w.Z) = (w.X + dx / far * step, w.Z + dz / far * step);
        w.Heading = (ushort)((int)Math.Round(Math.Atan2(dx, dz) * 32768 / Math.PI) & 0xFFFF);
        return false;
    }

    /// <summary>THE SEARCH FOR A FREE SQUARE, Dune II's (the carryall's script with a unit aboard and nowhere to go): it turns
    /// by 45 less a throw of 0 to 128 (of 256 a full turn) and tries the square under it; with that taken it flies on for
    /// SearchLeg passes at Seeking, turns any way at all, flies SearchLeg passes at its full speed, and tries again. True:
    /// the square under it is free, and it is over its middle.</summary>
    internal static bool Search(WorldState s, Wing w, int ticks)
    {
        if (w.SearchLeft <= 0)
        {
            w.SearchSlow = !w.SearchSlow;
            if (w.SearchSlow)
            {
                w.Heading = (ushort)(w.Heading + (45 - s.FlightDice.Next(129) << 8));
                int cx = (int)w.X >> 9, cz = (int)w.Z >> 9;
                if (Squares.Free(s, cx, cz)) { (w.X, w.Z, w.SearchSlow) = (Squares.Mid(cx), Squares.Mid(cz), false); return true; }
            }
            else w.Heading = (ushort)(s.FlightDice.Next(256) << 8);
            w.SearchLeft = SearchLeg;
        }
        w.SearchLeft -= ticks;
        Along(s, w, (w.SearchSlow ? Seeking : Fast) * ticks, ticks);
        return false;
    }
    public const int SearchLeg = 25;                                          // the script's Delay 30

    /// <summary>It flies this far the way it heads. At the edge of the map (Edge) it stays where it is and turns. False: it
    /// stayed.</summary>
    internal static bool Along(WorldState s, Wing w, double far, int ticks)
    {
        var way = w.Heading * Math.PI / 32768;
        double x = w.X + Math.Sin(way) * far, z = w.Z + Math.Cos(way) * far;
        if (Edge(s, x, z) is { } turn) { w.Heading = (ushort)(w.Heading + turn * ticks); return false; }
        (w.X, w.Z) = (x, z);
        return true;
    }

    /// <summary>THE EDGE OF THE MAP for what flies, Dune II's (unit.c Unit_Move, a unit that must stay in the map): a step that
    /// would take it off the map's 64 squares is not made, and it turns by a throw of 0 to 15 (of 256 a full turn) each
    /// movement tick till one can be. Null: the place is on the map; else the turn for a pass.</summary>
    internal static int? Edge(WorldState s, double x, double z)
    {
        double low = Desert.First * Squares.Sq, high = (Desert.First + Desert.Side) * Squares.Sq - 1;
        if (x >= low && x <= high && z >= low && z <= high) return null;
        return (int)(s.FlightDice.Next(16) * 256 / Shots.PassesAMtick);
    }

    /// <summary>A FULL HARVESTER WITH NO PLACE, Dune II's (the carryall's script): three bends of 10 (of 256 a full turn),
    /// CurveLeg passes each at 200 of 255 of its speed, then a look for a refinery of its side that is free; with none, the
    /// bends again. True: it has one, and w.To is the square of it to set down on.</summary>
    static bool Refine(WorldState s, Wing w, Entity load, Orders.Order job, int ticks)
    {
        if (w.SearchLeft <= 0)
        {
            if (w.Curves >= 3)
            {
                w.Curves = 0;
                if (Unloading.Dock(s, load, job) is { } dock)
                {
                    var q = Squares.Of(dock).MinBy(q => Shots.Far(q.X, q.Z, (int)w.X, (int)w.Z));
                    w.To = (Squares.Mid(q.X >> 9), Squares.Mid(q.Z >> 9));
                    return true;
                }
            }
            w.Curves++;
            w.Heading = (ushort)(w.Heading + (10 << 8));
            w.SearchLeft = CurveLeg;
        }
        w.SearchLeft -= ticks;
        Along(s, w, Fast * 200 / 255 * ticks, ticks);
        return false;
    }
    public const int CurveLeg = 21;                                           // the script's Delay 25

    /// <summary>Up or down toward that height; true once at it.</summary>
    internal static bool Height(Wing w, double y, int ticks)
    {
        w.Y = w.Y < y ? Math.Min(y, w.Y + Climb * ticks) : Math.Max(y, w.Y - Climb * ticks);
        return w.Y == y;
    }

    static void Fly(WorldState s, Wing w, int ticks, List<(Entity E, Orders.Order O)> live)
    {
        Entity? Of(Orders.Order o) => live.FirstOrDefault(p => p.O == o).E;
        var sand = s.Planet!.Faces[s.Planet.Current].Sand!;
        if (w.Held is { } had)                                               // carrying
        {
            if (w.Job is { } job && Of(job) is { } still) w.Held = still;    // its order's record (the same, or woken again from the map)
            else if (had.Alive && had.W(4) == ExtraKinds.Harvester && had.Flag(21) && Off(had.UW(0x4A), had.UW(0x4E), w.X, w.Z) <= 2 * Over)
            {                                                                // its order is gone or another's taken its place: set down
                var lost = w.Job is not null;                                // (this pass; with no order at all it comes here every pass)
                if (w.Job is { } old) (old.Carried, old.Lift) = (false, null);
                w.Job = live.FirstOrDefault(p => p.E == had).O;
                if (w.Job is { } now) now.Carried = true;
                if (s.Commander)                                             // the command game: on the free square nearest
                {
                    if (lost)
                    {
                        if (w.Doing == Doing.Lower) Squares.Changed(s);
                        (w.To, w.Doing) = ((Squares.Mid((int)w.X >> 9), Squares.Mid((int)w.Z >> 9)), Doing.Carry);
                    }
                }
                else
                {
                    if (sand.At((int)w.X, (int)w.Z) != SandZone.Sea) w.To = ((int)w.X, (int)w.Z);
                    if (w.Doing is Doing.Up or Doing.Carry && w.To == ((int)w.X, (int)w.Z)) w.Doing = Doing.Lower;
                }
            }
            else                                                             // it is gone: the map took it with no order, or it was wrecked
            {
                if (w.Job is { } old) (old.Carried, old.Lift) = (false, null);
                (w.Held, w.Job, w.Doing) = (null, null, Doing.Idle);
            }
        }
        else if (w.Job is { } fetching && (Of(fetching) is null || fetching.Lift is null))   // on its way to one that no longer asks
            (w.Job, w.Doing) = (null, Doing.Idle);
        if (w.Doing == Doing.Idle && w.Held is null && live.Where(p => p.O.Owner == w.Owner && p.O.Lift is not null && !p.O.Carried && !s.Wings.Any(other => other != w && other.Job == p.O))   // (no other is on its way to it)
                .OrderBy(p => Off(p.E.UW(0x4A), p.E.UW(0x4E), w.X, w.Z)).FirstOrDefault().O is { } next)
            (w.Job, w.Doing) = (next, Doing.ToPick);
        var target = w.Held is null && w.Job is { } asked ? Of(asked) : null;

        var cruise = Ground(s, w.X, w.Z) + High;
        bool Toward(double tx, double tz) => Ferry.Toward(s, w, tx, tz, ticks);
        bool Height(double y) => Ferry.Height(w, y, ticks);
        var moving = false;
        switch (w.Doing)
        {
            case Doing.Idle: Height(cruise); break;
            case Doing.ToPick when target is not null:
                Height(cruise);
                moving = true;
                if (Toward(target.UW(0x4A), target.UW(0x4E))) w.Doing = Doing.Down;
                break;
            case Doing.Down when target is not null:
                (w.X, w.Z) = (target.UW(0x4A), target.UW(0x4E));
                if (Height(target.W(0x4C) + Hook(s)))
                {
                    (w.Held, w.Job!.Carried, w.To, w.Doing) = (target, true, w.Job.Lift ?? ((int)w.X, (int)w.Z), Doing.Up);
                }
                break;
            case Doing.Up when w.Held is not null:
                if (Height(cruise)) w.Doing = Doing.Carry;
                break;
            case Doing.Carry when w.Held is not null:
                Height(cruise);
                moving = true;
                if (w.Sought && s.Commander)                                 // the command game, its square taken: it looks for a free one
                {
                    if (w.Held is { Load: > 0 } full && w.Job is { } home)   // a full harvester: to a free refinery
                    {
                        if (Refine(s, w, full, home, ticks)) w.Sought = false;
                        break;
                    }
                    if (!Search(s, w, ticks)) break;
                    w.To = ((int)w.X, (int)w.Z);
                }
                else
                {
                    if (!Toward(w.To.X, w.To.Z)) break;
                    if (s.Commander && !(w.Job?.Dock is { Inside: null } dock && s.Structures.Contains(dock) && dock.Covers(w.To.X >> 9, w.To.Z >> 9)) && !Squares.Free(s, w.To.X >> 9, w.To.Z >> 9))
                    {                                                        // another is on that square
                        (w.Sought, w.SearchLeft, w.SearchSlow, w.Curves) = (true, 0, false, 0);
                        break;
                    }
                }
                (w.X, w.Z) = w.To;
                w.Doing = Doing.Lower;
                if (s.Commander) Squares.Changed(s);
                break;
            case Doing.Lower when w.Held is { } down:
                if (Height(Ground(s, w.X, w.Z) + Hook(s)))                      // down: it stands on the ground again, the wing free
                {
                    Place(down, w.X, Ground(s, w.X, w.Z), w.Z, w.Heading, onGround: true);
                    down.SetL(6, down.Flags & ~(1 << 21));
                    if (w.Job is { } done) (done.Carried, done.Lift) = (false, null);
                    (w.Held, w.Job, w.Doing, w.Sought) = (null, null, Doing.Idle, false);
                    if (s.Commander) Squares.Changed(s);
                }
                break;
            default: (w.Job, w.Doing) = (null, Doing.Idle); break;           // a state with nothing to act on
        }

        Show(s, w, moving);
        if (w.Held is { } load) Hold(s, load, w.X, w.Y - Hook(s), w.Z, w.Heading, 0);   // what it carries hangs under it
    }

    /// <summary>Its own record put where it is: made again whenever it is gone (the map screen, a save and a quit free it).</summary>
    internal static void Show(WorldState s, Wing w, bool moving)
    {
        if (w.E is not { Alive: true } || w.E.W(4) != ExtraKinds.Wing || w.E.W(2) != 0)
            w.E = s.Players == 1 && !s.Entities.All[0].Alive ? null
                : StartState.SpawnInFreeSlot(s, (int)w.X, (int)w.Y, (int)w.Z, ExtraKinds.Wing, 0, 0);
        if (w.E is not { } e) return;
        e.House = Houses.Look(s, w.Owner, w.House);                          // (its record has no side of its own)
        Hold(s, e, w.X, w.Y, w.Z, w.Heading, moving ? (int)Pace : 1);        // never 0: a machine with no speed holds its parts still
    }

    /// <summary>A record in the air, held out of the game's own movement this pass.</summary>
    internal static void Hold(WorldState s, Entity e, double x, double y, double z, ushort heading, int speed)
    {
        Place(e, x, y, z, heading, onGround: false);
        e.SetW(0x74, Ground(s, x, z));
        e.SetW(0x3E, speed);
        e.SetL(6, e.Flags | 1 << 21);
        s.FerryHeld.Add(e);
    }

    /// <summary>A record put at a place: where it was first (the in-between pictures read the step), then where it is.</summary>
    static void Place(Entity e, double x, double y, double z, ushort heading, bool onGround)
    {
        e.SetW(0x50, e.W(0x4A)); e.SetW(0x52, e.W(0x4C)); e.SetW(0x54, e.W(0x4E));
        e.SetW(0x4A, (int)Math.Round(x)); e.SetW(0x4C, (int)Math.Round(y)); e.SetW(0x4E, (int)Math.Round(z));
        e.SetW(0x76, 0);                                                     // no fall
        e.B[0x1E] = (byte)(onGround ? 0xFF : 0);
        e.SetW(0x7E, heading); e.HeadingFine = heading;
        e.B[0x7C] = 0;
    }
}
