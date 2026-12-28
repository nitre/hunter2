namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie): ORDERS. A machine standing with nobody in it can be told to go
/// somewhere, and a harvester to work a field: it drives itself there, takes the specimens one by one, brings the load to its
/// owner's refinery when full, and goes out again till the sand is bare.
/// - WHO: any ground vehicle with no driver (Drives: not what flies or floats), on the sand island only (Units; Give by its type and place). One under orders takes
///   them from the player who gave them; getting into it ends the order.
/// - LIVE ANYWHERE: an ordered machine is not put back on the map when far from the camera (Objects.WriteBackIfFar), so it
///   works unseen. The map screen, a save and a quit put everything back as the original does; Pass finds it again by its
///   type and place and wakes it.
/// - DRIVING: its own heading (+$7E) and speed (+$3E) are set before the pass moves it, so the game's own movement,
///   shore, blocked squares and the worm's shake all apply. It turns on the spot (Turn a blank) at its slowest speed that
///   still moves it (Crawl: the game's step rounds a speed of 1 down to nothing), and goes at its top once it faces its
///   way. The way is Navigate's, asked for a leg at a time.
/// - FAR SPECIMENS are not live, so nothing touches: at one it is taken straight from where it is kept (live or on the map).
/// - FUEL: a machine under orders burns none (its tank is kept as it was when the order came): a harvester's own lasts
///   about 9000 units of driving, less than a far field and back.
/// - THE WORM: as Dune II's, a machine on orders is prey like any other on the sand, standing or moving - only rock, its
///   own pace, the wing or a guard saves it.
/// - ITS FIELD: a harvester keeps to the field it was sent to (FieldReach round the place), as Dune II's keeps to its
///   spice; the field bare, it comes home and waits for a new order.
/// - GUARD: an armed machine (Armed) sent to a place goes there and guards it - whatever foe (Foes) comes within
///   GuardReach of its post it goes for, then back to the post. ATTACK: sent at a foe it closes to FireRange, turns to
///   face it and holds its fire byte (+$1D) down, so the game's own gun, reload and shells do the rest; the foe gone, it
///   guards where it stands. A foe that is a thing is woken and kept live while fired at (WorldState.OrderKeep).
/// - FOES: with two players the rival's refinery, the rival himself and the machines on his orders; and the worm while
///   it is up, at any depth (the overhead view marks it only while its sign shows). The worm is no record, so a shell
///   cannot touch it: each shot at it from within the machine's range takes its damage off it (Gun), and under half its hit points
///   it leaves (Sandworm.Hurt).
/// - MEN ON FOOT (ExtraKinds.IsOnFoot, the command game's): they take the same orders by the same fields - a person's
///   step is the game's own too. A man fires his Hunter soldier's own shots from that soldier's own range (Reach), his
///   rounds never run out, he gets into nothing, and a machine of the other side driving into him runs him down
///   (Collisions.Respond: the game's own ram).
/// Not saved: after a load the machines stand where they were.</summary>
public static class Orders
{
    public enum Kind { Move, Harvest, Home, Guard, Attack, AreaGuard, Hunt, Ambush }
    public enum Doing { Going, Home, Waiting }

    public const int FieldReach = 2500;        // a field's specimens: this far from where it was sent
    public const int TakeReach = 120;          // a specimen is taken from this near
    public const int HomeOff = 450;            // it heads for a place this far from the refinery's middle, and is home once inside Refinery.Radius, where it is unloaded
    public const int Near = 64;                // a machine is found again within this of where it last was
    public const int WormStop = 6 * 512;       // a harvester lies still with a worm this near
    public const int WormBored = 600;          // blanks a worm with nothing to go for stays by a still harvester
    public const int Turn = 512, Crawl = 2;    // its heading's step a blank (65536 a turn), and its speed while turning hard
    public const int GiveUp = 3000;            // blanks no nearer its goal: it finds no way
    public const int HeldTicks = 40, RoundBy = 500;   // blanks held in one place before it goes round, and how far to the side
    public const int FireBack = 700;           // a unit on an attack order turns on an armed foe this near it
    public const int FireRange = 500;         // it fires from this near (a shell goes about 1000, but dips: from 850 none reached a refinery)
    public const int GuardReach = 3000;        // a guard goes for a foe this near its post
    public const int AimWithin = 0x180;        // it fires when facing its foe this closely (65536 a turn)
    public const double PassesATick = 112.0 / 80;   // our tank's gun reloads in 112 passes, Dune II's tank fires every 80 ticks
    public const int AimHigh = 30;             // the gun is aimed this far above its foe's feet
    const int MidReach = 128;
    const int NoWayQuiet = 500;                // a guard with no way to a foe looks for one again after this many blanks
    const int FootRoundBy = 60;                // a man held in one place steps this far to the side (a man's box is 24 across)
    const int FootRounds = 50;                // a man on foot under this many rounds is given twice as many

    public sealed class Order
    {
        public int Owner, Type;
        public Kind Kind;
        public int X, Z;                         // where it was sent (a harvest: its field's middle)
        public Doing Doing;
        public int LastX, LastZ;                 // its machine's place at the last pass
        public int Fuel;                         // its tank when the order came
        public int Still;                        // blanks it has lain still with an idle worm by it (-1: not hiding)
        public (int X, int Z)? Flower;           // the specimen it is going for
        public (int X, int Z)? Park;             // its place by the refinery
        public List<(int X, int Z)>? Way;
        public (int X, int Z) Leg;               // the leg's end the way was asked for
        public int Stood;                        // the buildings that stood when the way was asked for
        public int Next, Best, Slow;             // the way's next point; the nearest it has been to the leg's end, and the blanks since
        public (int X, int Z) At;                // where it last made a step, and the blanks held there
        public int Side = 1;                     // which side it goes round by (1 or -1)
        public int Quiet;                        // blanks a guard that found no way to a foe leaves foes be (it said so once, not every pass)
        public bool Spent;                       // a guard that was an attack: its target fell
        public Foe? Back;                        // an attack firing back at what came near: the target it goes back to
        public int Held, Tries;                  // the times it has gone round on this leg
        public (int X, int Z)? Round;            // the point it is going round by
        public readonly HashSet<(int, int)> Skip = [];   // specimens no way was found to
        public Foe? Foe;                         // what it was sent at
        public bool Firing;                      // it is in range, facing its foe, its fire held
        public int Rounds;                       // its rounds at the last pass (one fewer: a shell went)
        public bool Aimed;                       // its pitch byte is the gun's aim, not its tilt
        public int SinceShot = 100000;           // blanks since its last shell: it fires again when its gun's time is up (Gun)
        public (int X, int Z)? Lift;             // a harvester: where it waits for the wing to take it (Ferry)
        public bool Carried;                     // the wing has it
        public double Reload;                    // the command game: movement ticks till its gun may fire again (Shots)
        public bool Second;                      // ... its next shot is the second of two
        public int Wait;                         // ... passes till it looks for a target again
        public bool Placed;                      // ... it stood there when the game began (Dune II: byScenario)
        public bool There;                       // ... a harvester has been to where it was sent, and looks round itself
        public (int X, int Z)? Field;            // ... where it left for home with spice still within two squares
        public bool Flown;                       // ... the wing takes it home
        public Structures.Built? Dock;           // ... the refinery kept for it (Unloading)
    }

    /// <summary>Something to fire at, last seen here: the worm; the rival himself (Him); a machine on the rival's order (Of);
    /// a machine of the other side with no order (Theirs, the command game); else the rival's refinery.</summary>
    public readonly record struct Foe(bool Worm, int Type, int X, int Z, bool Him = false, Order? Of = null, bool Theirs = false, bool Building = false);

    /// <summary>Each armed machine's gun against the worm, from Dune II's table (research/dune2/amiga-tables.md, unitinfo.c) for
    /// the unit it stands for: how far it reaches (squares, a map cell each), what a shot takes off the worm, how often it
    /// fires (ticks) and whether it fires twice. The bruiser the Tank (4, 25, 80); the lobber, a siege gun, the Siege Tank
    /// (5, 30, 90, twice); the mauler, the heavy, the Devastator (5, 40, 100, twice); the rocketeer the Launcher (9, 75,
    /// 120, twice). Hunter's own two tanks as the Tank. Against things its shells are the game's own and reach FireRange.</summary>
    public static (int Range, int Hurt, int Every) Gun(int type) => type switch
    {
        ExtraKinds.Rifleman => (2 * 512, 3, (int)(45 * PassesATick)),       // the Soldier (2, 3, 45)
        ExtraKinds.Runner => (3 * 512, 5, (int)(50 * PassesATick)),         // the Trike (3, 5, 50)
        ExtraKinds.Tripod => (3 * 512, 7, (int)(50 * PassesATick)),         // the Quad (3, 7, 50)
        ExtraKinds.BazookaMan => (5 * 512, 5, (int)(50 * PassesATick)),     // the Trooper (5, 5, 50)
        ExtraKinds.Lobber => (5 * 512, 2 * 30, (int)(90 * PassesATick)),
        ExtraKinds.Mauler => (5 * 512, 2 * 40, (int)(100 * PassesATick)),
        ExtraKinds.Rocketeer => (9 * 512, 2 * 75, (int)(120 * PassesATick)),
        _ => (4 * 512, 25, (int)(80 * PassesATick)),
    };

    /// <summary>The machines with a gun that fires from the ground: the tanks, and ours with their records.</summary>
    public static bool Armed(int type) => type is 0x03 or 0x04 or ExtraKinds.Bruiser or ExtraKinds.Mauler or ExtraKinds.Lobber or ExtraKinds.Rocketeer or ExtraKinds.Runner or ExtraKinds.Tripod || ExtraKinds.IsOnFoot(type);

    /// <summary>How near a thing's box it fires from. A machine: FireRange from the thing's middle. A man on foot: his
    /// Hunter soldier's own range (the kind's +$1E: the rifle 200, the bazooka 700) from the side of the thing's box he
    /// stands off (x, z: where he is) - a bullet flies 256 and a building's middle is further in than that.</summary>
    static int Reach(WorldState s, int type, Entity? thing, int x, int z)
    {
        if (!ExtraKinds.FiresClose(type)) return FireRange;
        var range = ExtraKinds.IsOnFoot(type) ? s.Data.KindWord(type, 0x1E) : ExtraKinds.LightRange;
        if (thing is null) return range;
        int hw = Math.Abs((int)thing.W(0x6E)), hd = Math.Abs((int)thing.W(0x72));
        return range + (Math.Abs(x - thing.UW(0x4A)) - hw >= Math.Abs(z - thing.UW(0x4E)) - hd ? hw : hd);
    }

    /// <summary>What player n's machines may fire at now. seen: the worm only while its sign shows (what the overhead view
    /// marks); the machines themselves know where it is at any depth, as Dune II's units fire on a worm whenever it is in range.</summary>
    public static List<Foe> Foes(WorldState s, int n, bool seen = true)
    {
        var foes = new List<Foe>();
        if (!Refinery.Here(s)) return foes;
        if (s.Planet!.Worm is { Gone: false } w && (!seen || w.Depth <= Sandworm.ShallowDepth)) foes.Add(new(true, 0, w.X, w.Z));
        if (s.Sides < 2) return foes;
        var (rx, rz) = Refinery.Spot(s, 1 - n);
        if (s.Commander)                                                     // every building of the other side
            foreach (var b in Structures.Of(s, 1 - n)) foes.Add(new(false, b.Info.Type, b.X, b.Z, Building: true));
        else foes.Add(new(false, Refinery.StoreType, rx, rz));
        if (!s.Commander && 1 - n < s.Players && s.Entities.All[1 - n] is { Alive: true } him) foes.Add(new(false, him.W(4), him.UW(0x4A), him.UW(0x4E), Him: true));
        foreach (var (e, o) in s.Orders)
            if (o.Owner != n) foes.Add(new(false, o.Type, e.UW(0x4A), e.UW(0x4E), Of: o));
        if (s.Commander)                                                     // and the other side's machines that stand with no order
            foreach (var u in Units(s, 1 - n))
                if (u.Order is null) foes.Add(new(false, u.Type, u.X, u.Z, Theirs: true));
        return foes;
    }

    /// <summary>One machine that can take orders: live, or kept on the map.</summary>
    public readonly record struct Unit(int Type, int X, int Z, int Load, Order? Order, int Y, int Side);

    static int Off(int x, int z, int tx, int tz) => Math.Max(Math.Abs(x - tx), Math.Abs(z - tz));
    static int TypeOf(WorldState s, byte[] rec, int at) => rec[at] + ExtraKinds.TypeBase(s.Data.Main, rec[at + 1]);
    static (int X, int Z) PlaceOf(byte[] rec, int at) => (rec[at + 6] << 8 | rec[at + 7], rec[at + 10] << 8 | rec[at + 11]);
    static bool Free(WorldState s, Entity e) => e.Alive && e.B[1] == 0 && e.B[0x1F] == 0 && Drives(s, e.W(4)) && Array.IndexOf(s.Entities.All, e, 0, s.Players) < 0;

    /// <summary>What takes orders: a vehicle that goes on the ground - its kind's flags bit 14 (wheels) or 13 (tracks); what
    /// flies or floats takes none - and our men on foot (the command game's).</summary>
    public static bool Drives(WorldState s, int type) => ExtraKinds.IsVehicle(type) ? (s.Data.Kinds[type * ExtraKinds.Size + 2] & 0x60) != 0 : ExtraKinds.IsOnFoot(type);

    /// <summary>Every map record: the grid's, then the full cells' lists.</summary>
    static IEnumerable<(byte[] Rec, int At, List<byte[]>? List)> Stored(WorldState s)
    {
        for (var at = 0; at + 16 <= s.Grid.Length; at += 16)
            if ((s.Grid[at] | s.Grid[at + 1]) != 0) yield return (s.Grid, at, null);
        foreach (var list in s.Overflow.Values)
            foreach (var rec in list)
                if ((rec[0] | rec[1]) != 0) yield return (rec, 0, list);
    }

    /// <summary>The machines that can take orders, wherever they are. side: only that side's (the command game), -1 all.</summary>
    public static List<Unit> Units(WorldState s, int side = -1)
    {
        var units = new List<Unit>();
        if (!Refinery.Here(s)) return units;
        if (!s.Commander) side = -1;
        foreach (var e in s.Entities.All)
            if (Free(s, e) && (side < 0 || e.Side == side)) units.Add(new(e.W(4), e.UW(0x4A), e.UW(0x4E), e.Load, s.Orders.GetValueOrDefault(e), e.W(0x4C), e.Side));
        foreach (var (rec, at, _) in Stored(s))
        {
            var type = TypeOf(s, rec, at);
            if (!Drives(s, type) || rec[at + 2] != 0) continue;
            var (x, z) = PlaceOf(rec, at);
            var theirs = s.Commander ? rec[at + 0x0F] >> 7 : 0;
            if (side >= 0 && theirs != side) continue;
            units.Add(new(type, x, z, type == ExtraKinds.Harvester ? rec[at + 0x0F] & (s.Commander ? 0x7F : 0xFF) : 0, null, (short)(rec[at + 8] << 8 | rec[at + 9]), theirs));
        }
        return units;
    }

    /// <summary>The driverless machine of this type nearest (x, z) within reach: the live one, or the map's woken. full: it
    /// is there but no slot is free to wake it into.</summary>
    static Entity? Find(WorldState s, int type, int x, int z, int reach, out bool full)
    {
        full = false;
        Entity? best = null; var bd = reach + 1;
        foreach (var e in s.Entities.All)
            if (Free(s, e) && e.W(4) == type && Off(e.UW(0x4A), e.UW(0x4E), x, z) is var d && d < bd) (best, bd) = (e, d);
        if (best is not null) return best;
        (byte[] Rec, int At, List<byte[]>? List)? kept = null;
        foreach (var r in Stored(s))
        {
            if (TypeOf(s, r.Rec, r.At) != type || r.Rec[r.At + 2] != 0) continue;
            var (rx, rz) = PlaceOf(r.Rec, r.At);
            if (Off(rx, rz, x, z) is var d && d < bd) (kept, bd) = (r, d);
        }
        if (kept is not { } k) return null;
        if (s.Players == 1 && !s.Entities.All[0].Alive) { full = true; return null; }   // the dead player's slot is free meanwhile: not into that one
        var woken = StartState.SpawnRecord(s, k.Rec, k.At);
        if (woken is null) { full = true; return null; }
        k.List?.Remove(k.Rec);
        return woken;
    }

    /// <summary>An order for the driverless machine of this type at (ux, uz), from player owner. Null when given, else why not.</summary>
    public static string? Give(WorldState s, int type, int ux, int uz, int owner, Kind kind, int gx, int gz, Foe? foe = null)
    {
        if (!Refinery.Here(s)) return "No orders here";
        var e = Find(s, type, ux, uz, Near, out var full);
        if (e is null) return full ? "No room to wake it" : "Nothing there takes orders";
        if (s.Orders.TryGetValue(e, out var had) && had.Owner != owner) return "It takes the other player's orders";
        if (s.Commander && e.Side != owner) return "It is the other side's";
        if (kind == Kind.Harvest && type != ExtraKinds.Harvester) kind = Kind.Move;
        if (kind is Kind.Guard or Kind.Attack or Kind.AreaGuard or Kind.Hunt or Kind.Ambush && !Armed(type)) return "It has no gun";
        if (kind == Kind.Attack && foe is null) return "Nothing to fire at";
        if (had is { Aimed: true } && ExtraKinds.IsOnFoot(type)) e.B[0x7C] = 0;   // a man's pitch byte held his gun's aim: level again (nothing else rewrites a person's)
        s.Orders[e] = new Order { Owner = owner, Type = type, Kind = kind, X = gx & 0xFFFF, Z = gz & 0xFFFF, LastX = e.UW(0x4A), LastZ = e.UW(0x4E), Fuel = e.W(0x34), Still = -1, Foe = foe, Rounds = e.W(0x32),
            Doing = kind == Kind.Home ? Doing.Home : Doing.Going };
        return null;
    }

    /// <summary>The order ends: the machine stands, and goes back to the map when far as any other.</summary>
    public static void Cancel(WorldState s, int type, int ux, int uz, int owner)
    {
        foreach (var (e, o) in s.Orders.ToArray())
            if (o.Type == type && o.Owner == owner && Off(e.UW(0x4A), e.UW(0x4E), ux, uz) <= Near) { Stop(e); s.Orders.Remove(e); }
    }

    static void Stop(Entity e) { e.SetW(0x3E, 0); e.B[0x18] = 0; e.B[0x1D] = 0; }

    /// <summary>This record is a machine on orders and moving: a soldier it meets is not taken aboard (Collisions.Respond) -
    /// he would be carried off with nobody steering.</summary>
    public static bool Underway(WorldState s, Entity e) => e.W(0x3E) != 0 && s.Orders.ContainsKey(e);

    /// <summary>Once a pass, before the records move: each ordered machine found (woken again when the map took it), then driven a step.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        s.OrderKeep.Clear();
        if (!Refinery.Here(s)) { s.Orders.Clear(); s.FerryHeld.Clear(); return; }
        var live = new List<(Entity E, Order O)>();                          // each order's machine, found and checked this pass
        foreach (var (was, o) in s.Orders.ToArray())
        {
            var e = was;
            if (!(Free(s, e) && e.W(4) == o.Type && Off(e.UW(0x4A), e.UW(0x4E), o.LastX, o.LastZ) <= Near))
            {
                s.Orders.Remove(was);
                var found = Find(s, o.Type, o.LastX, o.LastZ, Near, out var full);
                if (found is null && full) { s.Orders[was] = o; continue; }      // on the map, no slot yet: tried again next pass
                if (found is null || s.Orders.ContainsKey(found))
                {
                    var boarded = Enumerable.Range(0, s.Players).Any(n => s.Entities.All[n] is { Alive: true } p && p.W(4) == o.Type && Off(p.UW(0x4A), p.UW(0x4E), o.LastX, o.LastZ) <= 2 * Near);
                    if (!boarded) Tell(s, o, $"Your {ExtraKinds.Name(o.Type) ?? "machine"} is lost");
                    continue;
                }
                s.Orders[e = found] = o;
            }
            live.Add((e, o));
        }
        Ferry.Pass(s, ticks, live);                                          // the wings first: what one carries does not step
        foreach (var (e, o) in live)
        {
            (o.LastX, o.LastZ) = (e.UW(0x4A), e.UW(0x4E));
            if (e.W(0x34) < o.Fuel) e.SetW(0x34, o.Fuel);
            if (!Step(s, e, o, ticks)) { Stop(e); s.Orders.Remove(e); }
        }
        if (s.Commander) Crush(s, live);
    }

    /// <summary>One pass of an order. False: it is over.</summary>
    static bool Step(WorldState s, Entity e, Order o, int ticks)
    {
        var name = ExtraKinds.Name(o.Type) ?? "machine";
        if (o.Carried) return true;                                          // in the air under the wing
        if (e.Flag(26) && e.W(0x34) <= 0) { Tell(s, o, $"Your {name} is out of fuel"); return false; }
        o.Still = -1;
        if (o.Kind is not (Kind.Move or Kind.Harvest or Kind.Home) && s.Commander) return Battle(s, e, o, ticks, name);
        if (o.Kind is Kind.Guard or Kind.Attack) return Fight(s, e, o, ticks, name);
        if (o.Kind == Kind.Move)
            switch (Drive(s, e, o, ticks, (o.X, o.Z), TakeReach))
            {
                case Went.NoWay: Tell(s, o, $"Your {name} finds no way there"); return false;
                case Went.There:
                    if (o.Type == ExtraKinds.Builder) Tell(s, o, Structures.Deploy(s, e, o.Owner) ?? "A construction yard is set up");   // the builder sets up where it was sent
                    if (s.Commander && Armed(o.Type))                        // the command game: there, it guards - the computer's hunts (Dune II's Move)
                    {
                        (o.Kind, o.X, o.Z, o.Foe) = (o.Owner == 0 ? Kind.Guard : Kind.Hunt, e.UW(0x4A), e.UW(0x4E), null);
                        return true;
                    }
                    return false;
                default: return true;
            }
        if (o.Doing == Doing.Going)                                          // a harvest: out to the field
        {
            if (e.Load >= Refinery.CapacityOf(s)) { Leave(s, e, o); return true; }
            if (o.Flower is { } f && !Flowers(s).Contains(f)) o.Flower = null;   // taken meanwhile
            if (s.Commander)                                                 // THE COMMAND GAME: Dune II's harvest script (Search)
            {
                int hx0 = e.UW(0x4A), hz0 = e.UW(0x4E);
                if (o.Flower is null && !o.There && Shots.Far(hx0, hz0, o.X, o.Z) > Shots.Square)   // first to where it was sent
                {
                    if (Ferry.Wanted(s, e, o, (o.X, o.Z))) return true;
                    var went = Drive(s, e, o, ticks, (o.X, o.Z), Shots.Square / 2);
                    if (went == Went.NoWay) Tell(s, o, $"Your {name} finds no way there");
                    if (went != Went.Going) o.There = true;
                    return true;
                }
                o.There = true;
                o.Flower ??= Search(s, e, o, 3) ?? (o.Owner == 0 ? null : Search(s, e, o, 20) ?? Search(s, e, o, 40) ?? Search(s, e, o, 60));
                if (o.Flower is null)
                {
                    if (e.Load > 0) { Leave(s, e, o); return true; }         // nothing near: home with what it has ...
                    Stop(e);                                                 // ... or empty, it stops where it is
                    Tell(s, o, $"Your {name} finds no spice near it: send it to a field");
                    return false;
                }
            }
            else o.Flower ??= Choose(s, e, o);
            if (o.Flower is not { } at) { o.Doing = Doing.Home; return true; }   // the sand is bare
            if (Ferry.Wanted(s, e, o, at)) return true;                      // a long way: the wing takes it
            switch (Drive(s, e, o, ticks, at, TakeReach))
            {
                case Went.NoWay: o.Skip.Add(at); o.Flower = null; break;
                case Went.There: Take(s, at); e.Load = Math.Min(Refinery.CapacityOf(s), e.Load + Refinery.Picked(s)); o.Flower = null; break;
            }
            return true;
        }
        if (o.Doing == Doing.Home && s.Commander)                            // THE COMMAND GAME: into a refinery kept for it (Unloading)
        {
            if (!Structures.Has(s, o.Owner, Structures.Kind.Refinery)) { Tell(s, o, $"Your {name} has no refinery to go to"); return false; }
            if (o.Dock is null && (o.Wait -= ticks) > 0) { Stop(e); return true; }
            if (Unloading.Dock(s, e, o) is not { } dock)                     // every one is taken: it waits where it is
            {
                Stop(e);
                (o.Wait, o.Lift, o.Park, o.Way, o.Round) = (Unloading.Again, null, null, null, null);
                return true;
            }
            o.Park = (dock.X, dock.Z);
            if (Off(e.UW(0x4A), e.UW(0x4E), dock.X, dock.Z) <= Refinery.Radius) { Unloading.Enter(s, dock, e, o); return false; }
            if (Ferry.Wanted(s, e, o, o.Park.Value)) { o.Flown = true; return true; }
            if (!o.Flown) o.Field = null;                                    // one that drives home forgets its field (unit.c: cleared as it drives into the refinery)
            if (Drive(s, e, o, ticks, o.Park.Value, MidReach / 2) == Went.NoWay) { Tell(s, o, $"Your {name} finds no way home"); return false; }
            return true;
        }
        if (o.Doing == Doing.Home)
        {
            var (hx, hz) = Refinery.Spot(s, s.Sides > 1 ? o.Owner : 0);
            o.Park ??= Park(s, e, o.Owner);                                  // near enough to be unloaded: home, whoever stands on its place
            if (Off(e.UW(0x4A), e.UW(0x4E), hx, hz) > Refinery.Radius && Ferry.Wanted(s, e, o, Spread(s, o, o.Park.Value))) return true;
            if (Off(e.UW(0x4A), e.UW(0x4E), hx, hz) <= Refinery.Radius) { Stop(e); (o.Way, o.Round, o.Doing) = (null, null, Doing.Waiting); return true; }
            switch (Drive(s, e, o, ticks, o.Park.Value, MidReach / 2))
            {
                case Went.NoWay: Tell(s, o, $"Your {name} finds no way home"); return false;
                case Went.There:
                    Stop(e);
                    o.Doing = Doing.Waiting;
                    break;
            }
            return true;
        }
        Stop(e);                                                             // by the refinery: it is unloaded at the pass's end (Refinery.Pass)
        if (o.Kind == Kind.Home) return false;
        if (e.Load >= Refinery.MinLoad) return true;
        if (e.Load < Refinery.CapacityOf(s) && Choose(s, e, o) is not null) { (o.Doing, o.Park) = (Doing.Going, null); return true; }
        Tell(s, o, $"Your {name}'s field is bare: it waits by the refinery");
        return false;
    }

    /// <summary>Script ticks as passes (30 game ticks are 25 passes).</summary>
    static int Ticks(int gameTicks) => gameTicks * Structures.TickPasses / 30;

    /// <summary>The middles of a building's squares.</summary>
    static IEnumerable<(int X, int Z)> Squares(Structures.Built b)
    {
        for (var dz = 0; dz < b.Info.H; dz++)
            for (var dx = 0; dx < b.Info.W; dx++) yield return ((b.Cx + dx) * 512 + 256, (b.Cz + dz) * 512 + 256);
    }

    /// <summary>The best target for the order's unit at (x, z), Dune II's (unit.c Unit_FindBestTargetEncoded): a unit
    /// scores its worth (Shots.Worth) / squares away + 1, a building its worth / squares away, and a building wins a tie.
    /// mode 0: anywhere; 1: within its fire range of the unit; 2: within twice that of its post. The computer's side sees
    /// everything of the player's; the player's only what is in sight of his own (Shots.Seen). A worm in reach is the
    /// last choice of modes 1 and 2.</summary>
    static Foe? Best(WorldState s, Order o, int x, int z, int mode)
    {
        var range = Shots.Gun(o.Type).Range * Shots.Square;
        Foe? best = null; var score = 0;
        bool In(int tx, int tz) => mode switch { 1 => Shots.Far(x, z, tx, tz) <= range, 2 => Shots.Far(o.X, o.Z, tx, tz) <= 2 * range, _ => true };
        int Away(int tx, int tz) => (Shots.Far(x, z, tx, tz) + Shots.Square / 2) / Shots.Square;
        foreach (var f in Foes(s, o.Owner, seen: false))
        {
            if (!In(f.X, f.Z)) continue;
            if (f.Worm) { if (mode != 0 && score < 1) (best, score) = (f, 1); continue; }
            if (o.Owner == 0 && !Shots.Seen(s, f.X, f.Z, 0)) continue;
            if (f.Building)
            {
                if (s.Structures.FirstOrDefault(b => b.Side != o.Owner && Off(b.X, b.Z, f.X, f.Z) < 64) is not { } built || Shots.Worth(built.Kind) is not (> 0 and var worth)) continue;
                var sc = Math.Min(32000, worth / Math.Max(1, Away(f.X, f.Z)));
                if (sc >= score && sc > 0) (best, score) = (f, sc);
            }
            else
            {
                var d = Away(f.X, f.Z);
                var sc = d != 0 ? Shots.Worth(f.Type) / d + 1 : Shots.Worth(f.Type);
                if (sc > score) (best, score) = (f, sc);
            }
        }
        return best;
    }

    /// <summary>A unit of the computer's is hit by a unit of the other side (map.c Map_MakeExplosion, unit.c Unit_Damage):
    /// one that stood on guard from the game's start goes hunting; one in ambush attacks; and its target becomes the unit
    /// that hit it when it has none, or when it hunts one that is out of its reach.</summary>
    public static void Struck(WorldState s, Unit u, Entity? by)
    {
        if (!s.Commander || u.Side == 0 || u.Order is not { } o || !Armed(u.Type) || by is not { Alive: true } || by.Side == u.Side) return;
        if (!s.Orders.TryGetValue(by, out var theirs)) return;
        if (o.Placed && o.Kind == Kind.Guard) o.Kind = Kind.Hunt;
        if (o.Kind == Kind.Ambush) o.Kind = Kind.Attack;
        if (o.Kind is Kind.Move or Kind.Harvest or Kind.Home) return;
        if (o.Foe is not null && o.Kind != Kind.Hunt) return;
        if (o.Foe is { } f && Shots.Far(u.X, u.Z, f.X, f.Z) <= Shots.Gun(u.Type).Range * Shots.Square) return;
        (o.Foe, o.Way) = (new Foe(false, theirs.Type, by.UW(0x4A), by.UW(0x4E), Of: theirs), null);
    }

    /// <summary>THE COMMAND GAME: one pass of a fighting order, as Dune II's unit scripts have it (UNIT.EMC, read with
    /// research/dune2/tools/d2emc.py; research/dune2/scripts.md) and with its shots (Shots).
    /// - GUARD: at its post it stands. With no target it takes the best within its own fire range, looking again after
    ///   120 to 300 ticks; one that leaves its range is dropped. It turns to it and fires. A guard sent to a post goes
    ///   there first (Dune II: Move, then Guard).
    /// - AREA GUARD: the best target within twice its range of its post; it goes at one out of range, but once it is
    ///   itself more than twice its range from its post it drops it and goes back.
    /// - HUNT: the best target anywhere; it goes at it and fires in range. Its target gone, it waits 120 ticks and
    ///   picks again.
    /// - ATTACK: as Hunt at the one target it was given; that gone, it guards where it stands.
    /// - AMBUSH: it stands till the other side sees it, then hunts.
    /// The gun: Shots.Gun. It fires when turned to within 8 of 256 of its target and its reload is out.</summary>
    static bool Battle(WorldState s, Entity e, Order o, int ticks, string name)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E);
        var gun = Shots.Gun(o.Type);
        var range = gun.Range * Shots.Square;
        if (o.Reload > 0) o.Reload -= ticks / Shots.PassesAMtick;
        if (o.Wait > 0) o.Wait -= ticks;
        if (o.Aimed) { e.B[0x7C] = 0; o.Aimed = false; }
        o.Firing = false;
        if (o.Kind == Kind.Ambush)
        {
            Stop(e);
            if (o.Wait > 0) return true;
            if (Shots.Seen(s, x, z, 1 - o.Owner)) o.Kind = Kind.Hunt;
            else o.Wait = Ticks(60 + s.ShotDice.Next(60));
            return true;
        }
        (int X, int Z)? at = null;                                           // its target, where it is now
        if (o.Foe is { Worm: true }) { if (s.Planet!.Worm is { Gone: false } w) at = (w.X, w.Z); }
        else if (o.Foe is { } f && Thing(s, o, f) is { } t)
        {
            o.Foe = f with { X = t.UW(0x4A), Z = t.UW(0x4E) };
            s.OrderKeep.Add(t);
            at = (t.UW(0x4A), t.UW(0x4E));
        }
        if (at is null && o.Foe is not null) { o.Foe = null; if (o.Kind == Kind.Hunt) o.Wait = Ticks(120); }
        if (at is not { } foe)
        {
            switch (o.Kind)
            {
                case Kind.Attack: (o.Kind, o.X, o.Z, o.Spent) = (Kind.Guard, x, z, true); Stop(e); return true;
                case Kind.Hunt:
                    Stop(e);
                    if (o.Wait <= 0 && (o.Foe = Best(s, o, x, z, 0)) is null) o.Wait = Ticks(120);
                    return true;
                case Kind.AreaGuard:
                    if (o.Wait <= 0 && (o.Foe = Best(s, o, x, z, 2)) is null) o.Wait = Ticks(60);
                    if (o.Foe is not null) return true;
                    break;
                default:
                    if (Off(x, z, o.X, o.Z) <= TakeReach && o.Wait <= 0 && (o.Foe = Best(s, o, x, z, 1)) is null) o.Wait = Ticks(120 + s.ShotDice.Next(180));
                    if (o.Foe is not null) return true;
                    break;
            }
            // no target: to its post, and stand there. A post on a building's square: the free square nearest it
            if (s.Structures.Any(b => b.Covers(o.X >> 9, o.Z >> 9))) (o.X, o.Z) = FreeNear(s, o.X, o.Z) ?? (x, z);
            switch (Drive(s, e, o, ticks, (o.X, o.Z), TakeReach))
            {
                case Went.NoWay: (o.X, o.Z) = (x, z); Stop(e); break;
                case Went.There: Stop(e); break;
            }
            return true;
        }
        var aim = foe;                                                       // a building: the square of it nearest the unit
        if (o.Foe is { Building: true } && s.Structures.FirstOrDefault(b => b.Side != o.Owner && Off(b.X, b.Z, foe.X, foe.Z) < 64) is { } built)
            aim = Squares(built).MinBy(q => Shots.Far(x, z, q.X, q.Z));
        var inRange = Shots.Far(x, z, aim.X, aim.Z) <= range;
        if (!inRange)
        {
            if (o.Kind == Kind.Guard) { o.Foe = null; Stop(e); return true; }
            if (o.Kind == Kind.AreaGuard && Shots.Far(x, z, o.X, o.Z) > 2 * range) { (o.Foe, o.Way, o.Wait) = (null, null, Ticks(60)); return true; }
            var goal = o.Way is not null && Off(o.Leg.X, o.Leg.Z, aim.X, aim.Z) <= 300 ? o.Leg : aim;
            if (Drive(s, e, o, ticks, goal, Math.Max(100, (range - 100) * 2 / 3)) == Went.NoWay)   // (Drive counts the longer way only: two thirds of the range is in range on any slant)
            {
                Tell(s, o, $"Your {name} finds no way to it");
                (o.Foe, o.Way, o.Wait) = (null, null, NoWayQuiet);
                if (o.Kind == Kind.Attack) (o.Kind, o.X, o.Z) = (Kind.Guard, x, z);
            }
            return true;
        }
        Stop(e);                                                             // in range: turn to it, then fire
        (o.Way, o.Round) = (null, null);
        var want = (ushort)((int)Math.Round(Math.Atan2(aim.X - x, aim.Z - z) * 32768 / Math.PI) & 0xFFFF);
        var heading = (ushort)(e.UW(0x7E) + Math.Clamp((int)(short)(want - e.UW(0x7E)), -Turn * ticks, Turn * ticks));
        e.SetW(0x7E, heading); e.HeadingFine = heading;
        if (Math.Abs((short)(want - heading)) >= 0x800) return true;         // (8 of Dune II's 256 a turn)
        o.Firing = true;
        if (o.Reload > 0) return true;
        Shots.Fire(s, x, z, aim.X, aim.Z, gun.Damage, gun.Shot, o.Owner, e);
        o.Reload = gun.Delay * 2;
        if (gun.Twice && e.W(0x2A) > Structures.Unit(o.Type).HitPoints / 2) { o.Second = !o.Second; if (o.Second) o.Reload = Shots.TwiceAfter; }
        else o.Second = false;
        o.Reload += s.ShotDice.Next(2);
        return true;
    }

    /// <summary>One pass of a guard or an attack. A guard never ends by itself.</summary>
    static bool Fight(WorldState s, Entity e, Order o, int ticks, string name)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E);
        var shot = e.W(0x32) < o.Rounds;                                     // a shell went since the last pass
        var gun = Gun(o.Type);
        o.SinceShot = shot ? 0 : Math.Min(o.SinceShot + ticks, 100000);
        if (ExtraKinds.FiresClose(o.Type) && e.W(0x32) < FootRounds) e.SetW(0x32, 2 * FootRounds);   // a man's rounds never run out, as Dune II's units'
        o.Rounds = e.W(0x32);
        if (o.Quiet > 0) o.Quiet -= ticks;
        if (o.Kind == Kind.Guard && o.Foe is null && o.Quiet <= 0)           // at its post: the nearest foe within reach of it
        {
            var near = Foes(s, o.Owner, seen: false).Where(f => Off(f.X, f.Z, o.X, o.Z) <= GuardReach || f.Worm && Off(f.X, f.Z, x, z) <= gun.Range).OrderBy(f => Off(f.X, f.Z, x, z)).ToList();
            if (near.Count > 0) o.Foe = near[0];
        }
        if (o.Kind == Kind.Attack && o.Foe is { Worm: false } sentAt)        // on its way to its target it fires back: an armed unit or a
        {                                                                    // turret of the other side within FireBack of it is dealt with first
            if (o.Back is { } first && Off(sentAt.X, sentAt.Z, x, z) > 2 * FireBack) { (o.Foe, o.Back, o.Way) = (first, null, null); }   // (it got away: the target again)
            else if (o.Back is null && o.Quiet <= 0)
            {
                Foe? near = null; var nd = FireBack + 1;
                foreach (var f in Foes(s, o.Owner, seen: false))
                    if (!f.Worm && (f.Building ? f.Type is ExtraKinds.Turret or ExtraKinds.RocketTurret : Armed(f.Type)) && Off(f.X, f.Z, x, z) is var d && d < nd) (near, nd) = (f, d);
                if (near is { } threat && !(threat.Building == sentAt.Building && threat.Of == sentAt.Of && Off(threat.X, threat.Z, sentAt.X, sentAt.Z) < Near)) (o.Back, o.Foe, o.Way) = (sentAt, threat, null);   // (not its own target)
            }
        }
        (int X, int Z)? at = null;
        int? foeY = null;                                                    // a thing's height: the gun is aimed down or up at it
        Entity? thing = null;
        if (o.Aimed) { e.B[0x7C] = 0; o.Aimed = false; }
        if (o.Foe is { Worm: true })
        {
            if (s.Planet!.Worm is { Gone: false } w)
            {
                if (shot && o.Firing && Off(w.X, w.Z, x, z) <= gun.Range + 100)
                {
                    w.Hurt(gun.Hurt);
                    if (w.Gone) Tell(s, o, "Wormie is driven off");
                }
                if (!w.Gone && (o.Kind == Kind.Attack || Off(w.X, w.Z, o.X, o.Z) <= GuardReach || Off(w.X, w.Z, x, z) <= gun.Range)) at = (w.X, w.Z);   // near its post, or near itself on the way there
            }
        }
        else if (o.Foe is { } f)
        {
            if (Thing(s, o, f) is { } t)
            {
                o.Foe = f with { X = t.UW(0x4A), Z = t.UW(0x4E) };
                s.OrderKeep.Add(t);
                if (o.Kind == Kind.Attack || Off(t.UW(0x4A), t.UW(0x4E), o.X, o.Z) <= GuardReach) (at, foeY, thing) = ((t.UW(0x4A), t.UW(0x4E)), t.W(0x4C) + AimHigh, t);
            }
        }
        o.Firing = false;
        if (at is not { } foe)                                               // no foe (left): an attack becomes a guard where it stands
        {
            if (o.Kind == Kind.Attack && o.Back is { } target) { (o.Foe, o.Back, o.Way) = (target, null, null); return true; }   // what it fired back at is gone: its target again
            if (o.Kind == Kind.Attack) (o.Kind, o.X, o.Z, o.Spent) = (Kind.Guard, x, z, true);
            o.Foe = null;
            // its post on a building's square (built on while it was away, or given so): the free square nearest it
            // (among a building's squares it has no way out to the next foe)
            if (s.Commander && s.Structures.Any(b => b.Covers(o.X >> 9, o.Z >> 9))) (o.X, o.Z) = FreeNear(s, o.X, o.Z) ?? (x, z);
            switch (Drive(s, e, o, ticks, (o.X, o.Z), TakeReach))
            {
                case Went.NoWay: (o.X, o.Z) = (x, z); Stop(e); break;        // its post is where it stands
                case Went.There: Stop(e); break;
            }
            return true;
        }
        if (e.W(0x32) <= 0) { Tell(s, o, $"Your {name} is out of rounds"); return false; }
        var range = o.Foe is { Worm: true } ? gun.Range : Reach(s, o.Type, thing, x, z);
        var outOfRange = Off(x, z, foe.X, foe.Z) > range;
        if (thing is not null && ExtraKinds.FiresClose(o.Type))             // a man (and the light machines' bullets): the straight distance to the thing's box, as his bullet flies -
        {                                                                    // off a corner the longer side's measure left him firing short for good
            double gx = Math.Max(Math.Abs(x - thing.UW(0x4A)) - Math.Abs((int)thing.W(0x6E)), 0), gz = Math.Max(Math.Abs(z - thing.UW(0x4E)) - Math.Abs((int)thing.W(0x72)), 0);
            outOfRange = Math.Sqrt(gx * gx + gz * gz) > (ExtraKinds.IsOnFoot(o.Type) ? s.Data.KindWord(o.Type, 0x1E) : ExtraKinds.LightRange);
            if (outOfRange) range = 100;                                     // (Drive below stops at range - 100: he walks on till he is in reach)
        }
        if (outOfRange)                                                      // closing: the way asked again only when the foe has moved well off it
        {
            var goal = o.Way is not null && Off(o.Leg.X, o.Leg.Z, foe.X, foe.Z) <= 300 ? o.Leg : foe;
            if (Drive(s, e, o, ticks, goal, range - 100) == Went.NoWay)
            {
                Tell(s, o, $"Your {name} finds no way to it");
                (o.Kind, o.X, o.Z, o.Foe, o.Quiet) = (Kind.Guard, x, z, null, NoWayQuiet);
            }
            return true;
        }
        Stop(e);                                                             // in range: face it, then fire
        (o.Way, o.Round) = (null, null);
        var want = (ushort)((int)Math.Round(Math.Atan2(foe.X - x, foe.Z - z) * 32768 / Math.PI) & 0xFFFF);
        var diff = (short)(want - e.UW(0x7E));
        var heading = (ushort)(e.UW(0x7E) + Math.Clamp((int)diff, -Turn * ticks, Turn * ticks));
        e.SetW(0x7E, heading); e.HeadingFine = heading;
        if (Math.Abs((short)(want - heading)) > AimWithin) return true;
        if (foeY is { } ty)                                                  // the shell leaves along its pitch byte (+$7C, Weapons.Fire): level, it goes over a low thing
        {
            double drop = e.W(0x64) + e.W(0x4C) + e.W(0x7A) - ty, far = Math.Sqrt(Math.Pow(foe.X - x, 2) + Math.Pow(foe.Z - z, 2));
            e.B[0x7C] = (byte)(Math.Clamp((int)Math.Round(Math.Atan2(drop, Math.Max(far, 1)) * 128 / Math.PI), -24, 40)
                + Arms.Flight(s, e.W(0x26)).Trim);                           // ... plus the shot's own pitch trim (its flight turns by the pitch less it: a tracer's sent it up at 48 degrees)
            o.Aimed = true;
        }
        o.Firing = true;
        if (o.SinceShot >= gun.Every) e.B[0x1D] = 0xFF;                      // its gun's own time between shots (never under the game's reload)
        return true;
    }

    /// <summary>The foe as a live record. The rival himself: his own slot while he lives. A machine on the rival's order: that
    /// order's machine while the order stands. The rival's refinery: the building within 600 of where it stands, the map's
    /// woken when it is kept there. Null: gone. Never anything of the shooter's own side.</summary>
    static Entity? Thing(WorldState s, Order o, Foe f)
    {
        if (f.Him) return s.Players > 1 && s.Entities.All[1 - o.Owner] is { Alive: true } him && !ExtraKinds.IsEnd(him.W(4)) ? him : null;
        if (f.Of is { } theirs) return s.Orders.FirstOrDefault(kv => kv.Value == theirs).Key;
        if (f.Type != Refinery.StoreType && !f.Theirs && !f.Building) return null;
        Entity? best = null; var bd = 601;
        foreach (var e in s.Entities.All)
            if (e.Alive && e.W(4) == f.Type && (!f.Theirs || e.Side != o.Owner && Free(s, e)) && (!f.Building || e.Side != o.Owner) && Off(e.UW(0x4A), e.UW(0x4E), f.X, f.Z) is var d && d < bd) (best, bd) = (e, d);
        if (best is not null) return best;
        if (s.Players == 1 && !s.Entities.All[0].Alive) return null;
        foreach (var r in Stored(s))
        {
            if (TypeOf(s, r.Rec, r.At) != f.Type || f.Theirs && r.Rec[r.At + 0x0F] >> 7 == o.Owner) continue;
            var (rx, rz) = PlaceOf(r.Rec, r.At);
            if (Off(rx, rz, f.X, f.Z) > 600) continue;
            var woken = StartState.SpawnRecord(s, r.Rec, r.At);
            if (woken is not null) r.List?.Remove(r.Rec);
            return woken;
        }
        return null;
    }

    static void Tell(WorldState s, Order o, string line)
    {
        Refinery.Say(s, line, o.Owner);
        s.OrderNews.Add((o.Owner, line));
        if (s.OrderNews.Count > 16) s.OrderNews.RemoveAt(0);
    }

    /// <summary>The specimens, live and on the map.</summary>
    static IEnumerable<(int X, int Z)> Flowers(WorldState s)
    {
        foreach (var e in s.Entities.All)
            if (Spice.IsFlower(e)) yield return (e.UW(0x4A), e.UW(0x4E));
        var (k0, k1) = ExtraKinds.RecordKind(ExtraKinds.SpiceFlower);
        foreach (var (rec, at, _) in Stored(s))
            if (rec[at] == k0 && rec[at + 1] == k1) yield return PlaceOf(rec, at);
    }

    /// <summary>A machine takes this much off its hit points, wherever it is kept. None left and it is destroyed, as Dune II's
    /// (unit.c Unit_Damage: hit points 0): its live record's go under 0, where the game ends it at its next pass; its map
    /// record goes from the map.</summary>
    public static void Hurt(WorldState s, Unit u, int damage)
    {
        foreach (var e in s.Entities.All)
            if (Free(s, e) && e.W(4) == u.Type && e.UW(0x4A) == u.X && e.UW(0x4E) == u.Z) { e.SetW(0x2A, e.W(0x2A) > damage ? e.W(0x2A) - damage : -1); return; }
        foreach (var (rec, at, list) in Stored(s))
        {
            if (TypeOf(s, rec, at) != u.Type || PlaceOf(rec, at) != (u.X, u.Z)) continue;
            var hp = (short)(rec[at + 4] << 8 | rec[at + 5]) - damage;
            if (hp <= 0) { rec[at] = rec[at + 1] = 0; list?.Remove(rec); }
            else { rec[at + 4] = (byte)(hp >> 8); rec[at + 5] = (byte)hp; }
            return;
        }
    }

    /// <summary>A machine's hit points, wherever it is kept; 0: not found.</summary>
    public static int HitPointsOf(WorldState s, Unit u)
    {
        foreach (var e in s.Entities.All)
            if (Free(s, e) && e.W(4) == u.Type && e.UW(0x4A) == u.X && e.UW(0x4E) == u.Z) return e.W(0x2A);
        foreach (var (rec, at, _) in Stored(s))
            if (TypeOf(s, rec, at) == u.Type && PlaceOf(rec, at) == (u.X, u.Z)) return (short)(rec[at + 4] << 8 | rec[at + 5]);
        return 0;
    }

    /// <summary>Every specimen's place.</summary>
    public static List<(int X, int Z)> Specimens(WorldState s) => [.. Flowers(s)];

    /// <summary>A specimen stands within reach of (x, z).</summary>
    public static bool SpecimenNear(WorldState s, int x, int z, int reach) => Flowers(s).Any(f => Off(f.X, f.Z, x, z) <= reach);

    /// <summary>THE COMMAND GAME: Dune II's spice search (map.c Map_SearchSpice) round the harvester - the nearest specimen
    /// within `squares` squares each way of it (and squares + 1 by the longer way plus half the shorter), not one on a built
    /// square, not one no way was found to. The harvest script (UNIT.EMC $02EF) looks 3 squares round; finding none, a
    /// harvester that is not the player's looks 20, then 40, then 60; still none, it goes home with what it has or, empty,
    /// stops. A full one goes home.</summary>
    static (int X, int Z)? Search(WorldState s, Entity e, Order o, int squares)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E), reach = squares * Shots.Square;
        (int X, int Z)? best = null; var bd = int.MaxValue;
        foreach (var f in Flowers(s))
        {
            if (Math.Abs(f.X - x) > reach || Math.Abs(f.Z - z) > reach || o.Skip.Contains(f)) continue;
            if (Shots.Far(f.X, f.Z, x, z) is var d && d < bd && d <= reach + Shots.Square && !s.Structures.Any(b => b.Covers(f.X >> 9, f.Z >> 9))) (best, bd) = (f, d);
        }
        return best;
    }

    /// <summary>A harvester turns for home. THE COMMAND GAME: it remembers the place when spice is still within two squares
    /// of it (script/unit.c Script_Unit_Pickup: the field a carryall brings it back to).</summary>
    static void Leave(WorldState s, Entity e, Order o)
    {
        (o.Doing, o.Flown) = (Doing.Home, false);
        if (s.Commander) o.Field = Search(s, e, o, 2) is null ? null : (e.UW(0x4A), e.UW(0x4E));
    }

    /// <summary>The next specimen: the nearest to the harvester in its field. Null: none left there it can get to.</summary>
    static (int X, int Z)? Choose(WorldState s, Entity e, Order o)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E);
        (int X, int Z)? inField = null, any = null;
        long fd = long.MaxValue, ad = long.MaxValue;
        foreach (var f in Flowers(s))
        {
            if (o.Skip.Contains(f)) continue;
            long d = (long)(f.X - x) * (f.X - x) + (long)(f.Z - z) * (f.Z - z);
            if (d < ad) (any, ad) = (f, d);
            if (Off(f.X, f.Z, o.X, o.Z) <= FieldReach && d < fd) (inField, fd) = (f, d);
        }
        return inField;
    }

    /// <summary>The specimen at this place taken away: its live record freed, or its map record cleared.</summary>
    static void Take(WorldState s, (int X, int Z) at)
    {
        foreach (var e in s.Entities.All)
            if (Spice.IsFlower(e) && (e.UW(0x4A), e.UW(0x4E)) == at) { e.B[0] = 0; return; }
        var (k0, k1) = ExtraKinds.RecordKind(ExtraKinds.SpiceFlower);
        foreach (var (rec, i, list) in Stored(s))
            if (rec[i] == k0 && rec[i + 1] == k1 && PlaceOf(rec, i) == at)
            {
                rec[i] = rec[i + 1] = 0;
                list?.Remove(rec);
                return;
            }
    }

    /// <summary>Where it parks by its owner's refinery: west, south or north of it, the dry one nearest where it is.</summary>
    static (int X, int Z) Park(WorldState s, Entity e, int n)
    {
        var (rx, rz) = Refinery.Spot(s, s.Sides > 1 ? n : 0);
        var sand = s.Planet!.Faces[s.Planet.Current].Sand!;
        return new[] { (X: rx - HomeOff, Z: rz), (X: rx, Z: rz - HomeOff), (X: rx, Z: rz + HomeOff) }
            .Where(p => sand.At(p.X, p.Z) != SandZone.Sea)
            .OrderBy(p => Off(p.X, p.Z, e.UW(0x4A), e.UW(0x4E)))
            .DefaultIfEmpty((rx - HomeOff, rz)).First();
    }

    /// <summary>Where the wing sets this harvester down by the refinery: its parking place, each of the player's harvesters 280
    /// further along that side of it, so no two are put on one spot and none into the building.</summary>
    static (int X, int Z) Spread(WorldState s, Order o, (int X, int Z) park)
    {
        var (rx, rz) = Refinery.Spot(s, s.Sides > 1 ? o.Owner : 0);
        var k = s.Orders.Values.Where(q => q.Owner == o.Owner && q.Kind == Kind.Harvest).TakeWhile(q => q != o).Count() % 5;
        var by = 280 * ((k + 1) / 2) * (k % 2 == 0 ? -1 : 1);                // 0, 280, -280, 560, -560: along the refinery's side, inside its radius
        return Math.Abs(park.X - rx) > Math.Abs(park.Z - rz) ? (park.X, park.Z + by) : (park.X + by, park.Z);
    }

    /// <summary>THE COMMAND GAME: a unit's speed where it stands, world units a pass, Dune II's (unit.c
    /// Unit_StartMovement and Unit_SetSpeed, table/unitinfo.c movingSpeedFactor, table/landscapeinfo.c): the ground's
    /// speed for its kind of movement - on foot, tracked, a harvester, wheeled - a quarter less under half its hit
    /// points, a harvester's times (255 - its load) / 256; its speed factor times that / 256 is what it goes a movement
    /// tick in Dune II's units, in whole sixteens from 16 up. A building's square and a concrete slab count as slab.
    /// (A top speed word is that many world units a pass: measured, 2 to 16.)</summary>
    static int Pace(WorldState s, Entity e, int type)
    {
        var (factor, move) = type switch
        {
            ExtraKinds.Rifleman => (8, 0), ExtraKinds.BazookaMan => (15, 0), ExtraKinds.Runner => (45, 3), ExtraKinds.Tripod => (40, 3),
            ExtraKinds.Lobber => (20, 1), ExtraKinds.Mauler => (10, 1), ExtraKinds.Rocketeer => (30, 1), ExtraKinds.Harvester => (20, 2),
            ExtraKinds.Builder => (20, 1), _ => (25, 1),
        };
        int x = e.UW(0x4A), z = e.UW(0x4E);
        var on = s.Planet?.Faces[s.Planet.Current].Sand?.At(x, z) ?? SandZone.Sand;
        var land = s.Slabs.Contains((x >> 9, z >> 9)) || s.Structures.Any(b => b.Covers(x >> 9, z >> 9)) ? 255
            : on == SandZone.Rock ? (move == 1 || move == 2 ? 160 : 112)
            : on == SandZone.Dune ? (move == 0 ? 112 : 160)
            : on == SandZone.Mountain ? 64
            : move == 3 ? 160 : 112;
        if (e.W(0x2A) < Structures.Unit(type).HitPoints / 2) land -= land / 4;
        if (type == ExtraKinds.Harvester) land = (255 - Math.Clamp(e.Load, 0, 100)) * land / 256;
        var v = factor * land / 256;
        if (v >= 16) v = (v >> 4) * 16;
        return Math.Max(Crawl, (int)Math.Round(v * 2 / Shots.PassesAMtick));
    }

    /// <summary>THE COMMAND GAME: a tracked unit or a harvester under way kills a man of the other side it drives onto
    /// (unit.c Unit_Move; wheeled units do not). Ours: a man within CrushReach of it.</summary>
    public const int CrushReach = 150;
    static void Crush(WorldState s, List<(Entity E, Order O)> live)
    {
        foreach (var (e, o) in live)
        {
            if (e.W(0x3E) == 0 || ExtraKinds.IsOnFoot(o.Type) || o.Type is ExtraKinds.Runner or ExtraKinds.Tripod) continue;
            foreach (var man in Units(s, 1 - o.Owner))
                if (ExtraKinds.IsOnFoot(man.Type) && Off(man.X, man.Z, e.UW(0x4A), e.UW(0x4E)) <= CrushReach) Hurt(s, man, 30000);
        }
    }

    /// <summary>The squares a way keeps off: a mission's mountain (Desert.Shun) and, in the command game, every square a
    /// building stands on - but not the square the goal is in (a building to fire at, a place by the refinery). The way
    /// finder knows only the ground; led straight through its own base a harvester stood against a building for good.
    /// Nor the building the unit stands on (from): it came onto the refinery's squares by any side and leaves by any -
    /// unloading on the side of a yard closed in by later buildings, a harvester had no way out for the rest of the game.
    /// unloading: this side's harvester, on a square beside its refinery: that one is not kept off either - put out into a
    /// gap that other buildings close in, it leaves across the refinery.</summary>
    static Func<int, int, bool>? Keep(WorldState s, (int X, int Z) goal, (int X, int Z) from, int unloading = -1)
    {
        var shun = Desert.Shun(s);
        if (!s.Commander || s.Structures.Count == 0) return shun;
        var built = new HashSet<(int, int)>();
        foreach (var b in s.Structures)
        {
            if (b.Covers(from.X >> 9, from.Z >> 9)) continue;                // the building it stands on: off it by any side
            if (b.Side == unloading && b.Kind == Structures.Kind.Refinery && (from.X >> 9) - b.Cx is >= -1 and var over && over <= b.Info.W && (from.Z >> 9) - b.Cz is >= -1 and var up && up <= b.Info.H) continue;
            if (b.Covers(goal.X >> 9, goal.Z >> 9)) continue;                // the building the goal is at: come at it from any side (kept off
            for (var dz = 0; dz < b.Info.H; dz++)                            // all but the goal's own square, every unit went round to that one
                for (var dx = 0; dx < b.Info.W; dx++) built.Add((b.Cx + dx, b.Cz + dz));   // square's side and queued there)
        }
        built.Remove((goal.X >> 9, goal.Z >> 9));
        var at = (goal.X >> 9, goal.Z >> 9);                                 // (the goal's own square is never kept off: a foe that has strayed onto a mountain's edge can still be gone for)
        return (x, z) => built.Contains((x >> 9, z >> 9)) || (x >> 9, z >> 9) != at && shun?.Invoke(x, z) == true;
    }

    /// <summary>The middle of the square nearest (x, z), itself first, that no building stands on and that is not a
    /// mission's mountain; null: none within six squares.</summary>
    public static (int X, int Z)? FreeNear(WorldState s, int x, int z)
    {
        var shun = Desert.Shun(s);
        int cx = x >> 9, cz = z >> 9;
        for (var ring = 0; ring <= 6; ring++)
        {
            (int X, int Z)? best = null; var bd = int.MaxValue;
            for (var dz = -ring; dz <= ring; dz++)
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
                    int qx = cx + dx, qz = cz + dz, mx = qx * 512 + 256, mz = qz * 512 + 256;
                    if ((uint)qx >= Terrain.Size || (uint)qz >= Terrain.Size || s.Structures.Any(b => b.Covers(qx, qz)) || shun?.Invoke(mx, mz) == true) continue;
                    if (ring == 0) return (x, z);
                    if (Shots.Far(mx, mz, x, z) is var d && d < bd) (best, bd) = ((mx, mz), d);
                }
            if (best is not null) return best;
        }
        return null;
    }

    /// <summary>A machine can be set down on this square: no building, sea, mountain or other unit on it, nor a unit so near
    /// its middle that the two would touch.</summary>
    public static bool Open(WorldState s, List<Unit> units, int cx, int cz)
    {
        if ((uint)cx >= Terrain.Size || (uint)cz >= Terrain.Size || s.Structures.Any(b => b.Covers(cx, cz))) return false;
        int x = cx * 512 + 256, z = cz * 512 + 256;
        if (s.Planet!.Faces[s.Planet.Current].Sand!.At(x, z) is SandZone.Sea or SandZone.Mountain || Desert.Shun(s)?.Invoke(x, z) == true) return false;
        return !units.Any(u => u.X >> 9 == cx && u.Z >> 9 == cz || Off(u.X, u.Z, x, z) < 280);
    }

    enum Went { Going, There, NoWay }

    /// <summary>A step toward goal: the way asked for when the goal is new, its heading turned to the next point of it. Held
    /// where it is (a parked machine, a building, a put-back at the shore: the way knows only the ground) it goes round - a
    /// point to one side then the other, wider each time. No nearer the goal for GiveUp blanks: no way.</summary>
    static Went Drive(WorldState s, Entity e, Order o, int ticks, (int X, int Z) goal, int reach)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E);
        var foot = ExtraKinds.IsOnFoot(o.Type);
        var top = s.Commander ? Pace(s, e, o.Type) : (int)e.W(0x36);
        if (Off(x, z, goal.X, goal.Z) <= reach) { (o.Way, o.Round) = (null, null); return Went.There; }
        if (o.Way is null || o.Leg != goal || o.Stood != s.Structures.Count)     // (a building more or less: the way is asked for again)
        {
            o.Stood = s.Structures.Count;
            var keep = Keep(s, goal, (x, z), o.Type == ExtraKinds.Harvester ? o.Owner : -1);                                // round the mountain (a mission) and the buildings
            // it stands on mountain (it went for a foe on the mountain's edge), where no way starts, or on a square of a
            // building it is not going to (led across it, it stood against its wall for good): first straight to the nearest
            // square that is neither, then the way from there
            var shunned = Desert.Shun(s)?.Invoke(x, z) == true;
            if (shunned || s.Commander && s.Structures.Any(b => b.Covers(x >> 9, z >> 9) && !b.Covers(goal.X >> 9, goal.Z >> 9)))
            {
                if (FreeNear(s, x, z) is var (ex, ez) && Navigate.Way(s, ex, ez, goal.X, goal.Z, avoid: Keep(s, goal, (ex, ez), o.Type == ExtraKinds.Harvester ? o.Owner : -1)) is { } on) o.Way = [(ex, ez), .. on];
                else o.Way = Navigate.Way(s, x, z, goal.X, goal.Z, avoid: shunned ? null : keep);
            }
            else o.Way = Navigate.Way(s, x, z, goal.X, goal.Z, avoid: keep);
            (o.Leg, o.Next, o.Best, o.Slow, o.Held, o.Tries, o.Round, o.At) = (goal, 0, int.MaxValue, 0, 0, 0, null, (x, z));
            if (o.Way is null) return Went.NoWay;
        }
        var p = o.Way[o.Next];
        while (o.Next < o.Way.Count - 1 && Off(x, z, p.X, p.Z) <= MidReach) p = o.Way[++o.Next];
        var left = Off(x, z, goal.X, goal.Z);
        if (left < o.Best - 16) (o.Best, o.Slow) = (left, 0);
        else if ((o.Slow += ticks) > GiveUp) { o.Way = null; return Went.NoWay; }
        var facing = o.Round ?? p;                                           // turning on the spot is not being held: a half turn takes 64
        var turning = Math.Abs((int)(short)((ushort)((int)Math.Round(Math.Atan2(facing.X - x, facing.Z - z) * 32768 / Math.PI) & 0xFFFF) - e.UW(0x7E))) > 0x1000;   // blanks, more than HeldTicks, and each "held" sent it round the other way: it swung for ever
        if (turning) (o.At, o.Held) = ((x, z), 0);
        else if ((o.Held += ticks) > HeldTicks && Off(x, z, o.At.X, o.At.Z) > Math.Max(12, o.Held * Math.Max(Crawl, top) / 4))
            (o.At, o.Held) = ((x, z), 0);                                    // HeldTicks on, it has come a quarter of what its speed gives or more: not held
        else if (o.Held > HeldTicks)                                         // held: round it, the other side from the last try. (By its own speed,
        {                                                                    // so a tank behind a man of its own side is held, and passes him.)
            o.At = (x, z);
            double wx = p.X - x, wz = p.Z - z, len = Math.Max(1, Math.Sqrt(wx * wx + wz * wz));
            var by = foot ? FootRoundBy : RoundBy;                           // a man steps round a man: a machine's 500 takes him far from where he was going
            if (o.Round is not null) o.Side = -o.Side;                       // held on its way round: the other side. Held again after it got round (the
            (int X, int Z) Aside(int side) => ((int)(x - wz / len * side - wx / len * by / 4) & 0xFFFF, (int)(z + wx / len * side - wz / len * by / 4) & 0xFFFF);
            o.Round = Aside(o.Side * by);                                    // next one of a file stood there too): the same side once more, from where it is -
                                                                             // turn about each time, it came back behind the first
            if (Desert.Shun(s) is { } off && !off(x, z) && off(o.Round.Value.X, o.Round.Value.Z))   // not onto a mission's mountain: the other side, or no step
            {
                o.Side = -o.Side;
                o.Round = Aside(o.Side * by);
                if (off(o.Round.Value.X, o.Round.Value.Z)) o.Round = null;
            }
            (o.Held, o.Tries) = (0, o.Tries + 1);
        }
        if (o.Round is { } r && Off(x, z, r.X, r.Z) <= (foot ? FootRoundBy / 4 : MidReach)) o.Round = null;
        var to = o.Round ?? p;
        double dx = to.X - x, dz = to.Z - z;
        var want = (ushort)((int)Math.Round(Math.Atan2(dx, dz) * 32768 / Math.PI) & 0xFFFF);
        var diff = (short)(want - e.UW(0x7E));
        var heading = (ushort)(e.UW(0x7E) + Math.Clamp((int)diff, -Turn * ticks, Turn * ticks));
        e.SetW(0x7E, heading); e.HeadingFine = heading;
        e.B[0x18] = 0;
        e.SetW(0x3E, Math.Abs((int)diff) > 0x1000 ? Crawl : Math.Max(Crawl, top));
        return Went.Going;
    }
}
