namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: the palace and its house's own weapon, Dune II's (structure.c GameLoop_Structure and
/// Structure_ActivateSpecial; table/houseinfo.c; unit.c Unit_LaunchHouseMissile and Unit_EnterStructure; UNIT.EMC $0198).
/// - READY when its count (Structures.Built.Charge) is out: a step every 60 game ticks, one second. A new palace is ready at
///   once. The computer's fires as soon as it is ready, once its side is awake; the player's when he says so.
/// - THE DEATH HAND (Harkonnen, Sardaukar; 600): a missile at the first building in the list that is not its side's, no wall,
///   off its mark by up to ten squares; it goes off as 17 blasts over a circle of five squares (Shots.DeathHand). OURS: a
///   player's would go to any square - his house is Atreides, so there is no aiming.
/// - THE FREMEN (Atreides, Fremen; 300): five troopers somewhere on the map. They hunt by themselves and take no orders; they
///   are no part of the player's units (Level.Count).
/// - THE SABOTEUR (Ordos; 300): one man, out beside the palace - with no free square there it is tried again a second on. He
///   goes for the building of the other side worth most for its distance (Aim), walks into it, takes 500 off it and is gone.
///   Another side's wall does not stop him: he goes onto its square and blows up. No building left: a unit. Killed, he blows
///   up too, with 300. OURS: a unit he blows up from the square beside it, as no two units share a square here.</summary>
public static class Palace
{
    public enum Weapon { DeathHand, Fremen, Saboteur }

    public const int TickPasses = 60 * Structures.TickPasses / 30;
    public const int Again = 120 * Structures.TickPasses / 30;               // the saboteur looks for a target this long after he has none
    const int Bomb = 500, Dying = 300;
    const int Beside = Shots.Square * 3 / 2;                                 // the next square, across a corner too

    /// <summary>The weapon of this palace's house, and its count.</summary>
    public static (Weapon Weapon, int Count) Of(WorldState s, Structures.Built palace) => House(s, palace) switch
    {
        Houses.Harkonnen or Houses.Sardaukar => (Weapon.DeathHand, 600), Houses.Ordos => (Weapon.Saboteur, 300), _ => (Weapon.Fremen, 300),
    };
    public static string Name(Weapon weapon) => weapon switch { Weapon.DeathHand => "Death Hand", Weapon.Saboteur => "Saboteur", _ => "Fremen" };
    static int House(WorldState s, Structures.Built b) => b.House != 0 ? b.House - 1 : Houses.Main(s, b.Side);

    /// <summary>Every building step: the palaces' counts, the computer's weapons, and an order for what has none.</summary>
    internal static void Pass(WorldState s)
    {
        if ((s.PalaceClock += Structures.TickPasses) < TickPasses) return;
        s.PalaceClock -= TickPasses;
        if (s.Winner >= 0) return;
        foreach (var b in s.Structures.ToArray())
        {
            if (b.Kind != Structures.Kind.Palace) continue;
            if (b.Charge > 0) b.Charge--;
            if (b.Charge == 0 && b.Side != 0 && s.RivalAwake) Use(s, b);
        }
        foreach (var u in Orders.Units(s))
            if (u.Order is null && (u.Type == ExtraKinds.Saboteur || Wild(u))) Send(s, u.Side, u.Type, u.X, u.Z);
    }

    /// <summary>One of the player's side that takes no orders of his: a Fremen.</summary>
    public static bool Wild(Orders.Unit u) => u.Side == 0 && u.House == Houses.Fremen + 1;

    static void Send(WorldState s, int side, int type, int x, int z) =>
        Orders.Give(s, type, x, z, side, type == ExtraKinds.Saboteur ? Orders.Kind.Sabotage : Orders.Kind.Hunt, x, z);

    /// <summary>The palace's weapon is used. Null when done, else why not.</summary>
    public static string? Use(WorldState s, Structures.Built palace)
    {
        if (palace.Kind != Structures.Kind.Palace) return "Only a palace has that";
        if (palace.Charge > 0) return "It is not ready";
        var (weapon, count) = Of(s, palace);
        palace.Charge = count;
        var (from, to) = s.Sortie?.Level is { } level ? level.Bounds : (Desert.First, Desert.First + Desert.Side - 1);
        (int X, int Z) Anywhere() => (Squares.Mid(s.ShotDice.Next(from, to + 1)), Squares.Mid(s.ShotDice.Next(from, to + 1)));
        switch (weapon)
        {
            case Weapon.DeathHand:
                var at = Anywhere();
                if (palace.Side != 0)
                {
                    if (s.Structures.FirstOrDefault(b => b.Side != palace.Side && b.Kind != Structures.Kind.Wall) is not { } first) return null;
                    at = Corner(first);
                    Refinery.Say(s, "Missile approaching", 0);
                }
                at = Off(s, at, 160);
                Shots.Launch(s, palace.X, palace.Z, at.X, at.Z, palace.Side);
                return null;
            case Weapon.Fremen:
                var place = Anywhere();
                for (var i = 0; i < 5; i++)
                {
                    var (x, z) = Off(s, place, 32);
                    if (Squares.Nearest(s, x, z) is var (fx, fz)) Put(s, palace.Side, ExtraKinds.BazookaMan, fx, fz, Houses.Fremen + 1);
                }
                return null;
            default:
                if (Squares.Beside(s, palace, to: 1) is not var (sx, sz)) { palace.Charge = 1; return "There is no room beside the palace"; }
                Put(s, palace.Side, ExtraKinds.Saboteur, sx, sz, palace.House);
                return null;
        }
    }

    /// <summary>The middle of a building's north-west square, where Dune II has the building itself.</summary>
    static (int X, int Z) Corner(Structures.Built b) => (Squares.Mid(b.Cx), Squares.Mid(b.Cz + b.Info.H - 1));

    /// <summary>A square off this one by chance (tile.c Tile_MoveByRandom): up to most sixteenths of a square, small ones likelier;
    /// itself when that is off the map.</summary>
    static (int X, int Z) Off(WorldState s, (int X, int Z) at, int most)
    {
        var by = s.ShotDice.Next(256);
        while (by > most) by /= 2;
        var turn = s.ShotDice.Next(256) * Math.PI / 128;
        int x = at.X + (int)(Math.Sin(turn) * by * 32), z = at.Z + (int)(Math.Cos(turn) * by * 32);
        return (uint)x > 0xFFFF || (uint)z > 0xFFFF ? at : (Squares.Mid(x >> 9), Squares.Mid(z >> 9));
    }

    static void Put(WorldState s, int side, int type, int x, int z, int house)
    {
        var rec = Spice.Record(type, x, s.Ground.Height((ushort)x, (ushort)z), z, Structures.Unit(type).HitPoints, fuel: 0x40, heading: 0);
        rec[0x0E] = Refinery.VehicleRounds;
        rec[0x0F] = (byte)(side << 7);
        Houses.Put(rec, 0, type, house);
        StartState.StoreRecord(s.Grid, s.Overflow, rec);
        Squares.Changed(s);
        Send(s, side, type, x, z);
    }

    /// <summary>One pass of a saboteur's order. False: he has blown up.</summary>
    internal static bool Sabotage(WorldState s, Entity e, Orders.Order o, int ticks)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E);
        if (!o.Told && o.Owner != 0 && Shots.Seen(s, x, z, 0)) { o.Told = true; Refinery.Say(s, "Saboteur approaching", 0); }   // the pass he is first seen, between two squares too
        if (Squares.UnderWay(s, e)) return true;
        if (o.Foe is not { } foe)
        {
            if ((o.Wait -= ticks) > 0) return true;
            (o.Foe, o.Wait, o.Way) = (Aim(s, o.Owner, x, z), Again, null);
            return true;
        }
        var went = Orders.Went.NoWay;                                        // its target gone, or no way there: he looks again
        if (foe.Building)
        {
            if (s.Structures.FirstOrDefault(b => b.Side != o.Owner && b.Covers(foe.X >> 9, foe.Z >> 9)) is { } goal)
                went = Squares.Go(s, e, o, ticks, Squares.Goal.Into, (foe.X, foe.Z), at: goal);
        }
        else if (Orders.Thing(s, o, foe) is { } t)
        {
            int tx = t.UW(0x4A), tz = t.UW(0x4E);
            o.Foe = foe with { X = tx, Z = tz };
            s.OrderKeep.Add(t);
            if (Shots.Far(x, z, tx, tz) <= Beside)
            {
                End(s, e);
                Shots.Explode(s, tx, tz, Bomb, o.Owner, null, blast: Shots.BigBlast, dents: true);
                return false;
            }
            went = Squares.Go(s, e, o, ticks, Squares.Goal.Range, (tx, tz), Beside);
        }
        if (went == Orders.Went.NoWay) (o.Foe, o.Wait, o.Way) = (null, Again, null);
        return true;
    }

    /// <summary>What he goes for (unit.c Unit_FindBestTargetEncoded, mode 4): the building of the other side worth most by the
    /// squares to it, the later in the list of two alike; with none, the unit.</summary>
    static Orders.Foe? Aim(WorldState s, int side, int x, int z)
    {
        int Away(int tx, int tz) => (Shots.Far(x, z, tx, tz) + Shots.Square - 1) / Shots.Square;
        Orders.Foe? best = null; var score = 0;
        foreach (var b in Structures.Of(s, 1 - side))
        {
            var (bx, bz) = Corner(b);
            var worth = Shots.Worth(b.Kind) / Math.Max(1, Away(bx, bz));
            if (worth > 0 && worth >= score) (best, score) = (new(false, b.Info.Type, bx, bz, Building: true), worth);
        }
        if (best is not null) return best;
        foreach (var f in Orders.Foes(s, side, seen: false))
        {
            if (f.Worm || f.Building) continue;
            var worth = Away(f.X, f.Z) is var d && d != 0 ? Shots.Worth(f.Type) / d + 1 : Shots.Worth(f.Type);
            if (worth > score) (best, score) = (f, worth);
        }
        return best;
    }

    /// <summary>A saboteur is on this square: in a building of the other side, or on its wall. False: neither.</summary>
    internal static bool Arrived(WorldState s, Entity e, int side, int cx, int cz)
    {
        if (s.Structures.FirstOrDefault(b => b.Side != side && b.Covers(cx, cz)) is not { } b) return false;
        End(s, e);
        if (b.Kind == Structures.Kind.Wall) { Shots.Explode(s, Squares.Mid(cx), Squares.Mid(cz), Bomb, side, null, blast: Shots.BigBlast); return true; }
        Structures.UnderAttack(s, b);
        Structures.Hurt(s, b, Bomb);
        Shots.Picture(s, Squares.Mid(cx), Squares.Mid(cz), Shots.BigBlast);
        return true;
    }

    /// <summary>A saboteur was killed here.</summary>
    internal static void Killed(WorldState s, Orders.Order o) => Shots.Explode(s, o.LastX, o.LastZ, Dying, o.Owner, null, blast: Shots.ShellBlast, dents: true);

    static void End(WorldState s, Entity e)
    {
        if (e.Flag(2)) s.Channels.Set(1, e.W(0x98), 0);                      // its sound stops
        e.B[0] = 0;
        s.Orders.Remove(e);
        Squares.Changed(s);
    }
}
