namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: a harvester unloads inside its refinery, Dune II's way (script/unit.c, script/structure.c,
/// the refinery's part of BUILD.EMC and the harvester's return in UNIT.EMC).
/// - ONE AT A TIME: a refinery that is empty and that no other harvester is on its way to is kept for the harvester that
///   turns for home (GoToClosestStructure: the nearest such). With none it waits where it is and looks again every Again.
/// - INSIDE (Unit_EnterStructure) it is no map thing: nothing sees it, fires at it or picks it. The refinery holds its
///   load and hit points (Structures.Built.Inside), and it still counts as one of its side's harvesters.
/// - EMPTIED (RefineSpice) a step every Every passes: 3 of its load, less from a hurt refinery and never under 1, at 7
///   credits each - the computer's 6 to 9.
/// - PUT OUT (FindFreePosition) on the free square round the refinery nearest the spice within ten squares, facing away from
///   it, and set to harvest from there. OURS: with no spice that near it comes out on the side of the place it was sent to
///   (there: always the map's north-west).
/// - CLOSED IN, every square round the refinery taken by buildings or parked units: there a carryall takes it out, one made
///   for it when the side has none (Unit_CallUnitByType), and sets it down where it can (TransportDeliver). OURS: no
///   carryall is seen; it comes out on the nearest free square further off.
/// - THE REFINERY DESTROYED, what is inside goes with it (Structure_Destroy).</summary>
public static class Unloading
{
    /// <summary>Passes between two steps: the script waits 6 of its 5-tick turns after a step, and with its own four
    /// commands a loop, three a turn, three steps take 22 turns - 110 game ticks.</summary>
    public const double Every = 110 / 3.0 * Structures.TickPasses / 30;
    public const int Again = 60 * Structures.TickPasses / 30;                // 60 game ticks: looked at again
    public const int SpiceWithin = 10;                                       // squares

    /// <summary>A harvester in a refinery: its order, and what its record held.</summary>
    public sealed class Cargo
    {
        public required Orders.Order Order;
        public int Load, Brought, HitPoints, Fuel, Rounds;
        public double Clock;                                                 // passes to the next step
    }

    /// <summary>A harvester of this side stands somewhere, a refinery included.</summary>
    public static bool HasHarvester(WorldState s, int side) =>
        Structures.Of(s, side).Any(b => b.Inside is not null) || Orders.Units(s, side).Any(u => u.Type == ExtraKinds.Harvester);

    /// <summary>The harvester whose way to this refinery still holds.</summary>
    static Orders.Order? Coming(WorldState s, Structures.Built b) =>
        b.Coming is { } o && o.Dock == b && s.Orders.ContainsValue(o) ? o : null;

    /// <summary>The refinery this harvester goes to, kept for it; null: none is free. One sent home by hand takes the one
    /// nearest where it was sent, from a harvester that turned for home by itself too.</summary>
    public static Structures.Built? Dock(WorldState s, Entity e, Orders.Order o)
    {
        if (o.Dock is { } had && s.Structures.Contains(had) && had.Inside is null && had.Coming == o) return had;
        var sent = o.Kind == Orders.Kind.Home;
        var (x, z) = sent ? (o.X, o.Z) : (e.UW(0x4A), e.UW(0x4E));
        o.Dock = Structures.Of(s, o.Owner)
            .Where(b => b.Kind == Structures.Kind.Refinery && b.Inside is null && (Coming(s, b) is not { } other || sent && other.Kind != Orders.Kind.Home))
            .MinBy(b => Shots.Far(b.X, b.Z, x, z));
        if (o.Dock is { } b2) b2.Coming = o;
        return o.Dock;
    }

    /// <summary>It drives in: its record leaves the map, its order with it.</summary>
    public static void Enter(WorldState s, Structures.Built b, Entity e, Orders.Order o)
    {
        b.Inside = new Cargo { Order = o, Load = e.Load, Brought = e.Load, HitPoints = e.W(0x2A), Fuel = e.B[0x34], Rounds = e.B[0x33], Clock = Every };
        (b.Coming, o.Dock) = (null, null);
        if (e.Flag(2)) s.Channels.Set(1, e.W(0x98), 0);                      // its sound stops, as when a record goes back to the map (Objects.WriteBack)
        e.B[0] = 0;
        s.Orders.Remove(e);
    }

    /// <summary>Once a pass: every refinery with a harvester inside.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        foreach (var b in s.Structures)
        {
            if (b.Inside is not { } c || (c.Clock -= ticks) > 0) continue;
            if (c.Load <= 0)
            {
                if (PutOut(s, b, c)) b.Inside = null;
                else c.Clock = Again;
                continue;
            }
            var step = Math.Clamp(Structures.HitPoints(s, b) * 256 / b.Info.HitPoints * 3 / 256, 1, c.Load);
            var pay = Refinery.Pay + (b.Side == 0 ? 0 : s.RivalDice.Next(4) - 1);
            var bank = s.PlayerAt(b.Side);
            bank.SpiceBank = Math.Min(Refinery.MaxBank, bank.SpiceBank + step * pay);   // (what is over the storage goes at the side's next house tick, Structures.House)
            c.Load -= step;
            c.Clock += Every;
            if (c.Load == 0) Refinery.Say(s, $"{c.Brought} {Refinery.Stuff} processed: {bank.SpiceBank} credits", b.Side);
        }
    }

    /// <summary>The refinery is gone, and what was inside with it.</summary>
    public static void Lost(WorldState s, Structures.Built b)
    {
        if (b.Inside is null) return;
        b.Inside = null;
        Refinery.Say(s, "The harvester inside is lost", b.Side);
    }

    /// <summary>The place it comes out on: round the refinery, or on the nearest ring of squares further out with a free one;
    /// null: none is free anywhere.</summary>
    static (int X, int Z)? Beside(WorldState s, Structures.Built b, Orders.Order o)
    {
        var units = Orders.Units(s);
        var spice = Orders.Specimens(s).Where(f => Shots.Far(f.X, f.Z, b.X, b.Z) <= SpiceWithin * Shots.Square)
            .OrderBy(f => Shots.Far(f.X, f.Z, b.X, b.Z)).Cast<(int X, int Z)?>().FirstOrDefault();
        var (tx, tz) = spice ?? (o.X, o.Z);
        (int X, int Z)? best = null; var bd = int.MaxValue;
        for (var ring = 1; ring < Terrain.Size && best is null; ring++)
            for (var cz = b.Cz - ring; cz < b.Cz + b.Info.H + ring; cz++)
                for (var cx = b.Cx - ring; cx < b.Cx + b.Info.W + ring; cx++)
                {
                    if (cz > b.Cz - ring && cz < b.Cz + b.Info.H + ring - 1 && cx > b.Cx - ring && cx < b.Cx + b.Info.W + ring - 1) continue;   // the squares inside the ring: looked at before
                    if (!Orders.Open(s, units, cx, cz)) continue;
                    int x = cx * Structures.Square + Structures.Square / 2, z = cz * Structures.Square + Structures.Square / 2;
                    if (Shots.Far(x, z, tx, tz) is var d && d < bd) (best, bd) = ((x, z), d);
                }
        return best;
    }

    /// <summary>It comes out empty and harvests again: from where it stands - or, flown home from a field with spice still by
    /// it, with a wing to take it, back at that field. False: no room beside the refinery, or no free slot for its record.</summary>
    static bool PutOut(WorldState s, Structures.Built b, Cargo c)
    {
        var o = c.Order;
        if (Beside(s, b, o) is not var (x, z)) return false;
        var facing = (byte)((int)Math.Round(Math.Atan2(x - b.X, z - b.Z) * 128 / Math.PI) & 0xE0);   // one of eight ways, as there
        var rec = Spice.Record(ExtraKinds.Harvester, x, s.Ground.Height((ushort)x, (ushort)z), z, c.HitPoints, c.Fuel, facing);
        rec[0x0E] = (byte)c.Rounds;
        rec[0x0F] = (byte)(b.Side << 7);
        if (StartState.SpawnRecord(s, rec, 0) is not { } e) return false;
        if (o.Field is var (fx, fz) && s.Wings[o.Owner] is not null) (o.X, o.Z, o.There) = (fx, fz, false);
        else (o.X, o.Z, o.There) = (x, z, true);
        (o.Kind, o.Doing, o.LastX, o.LastZ) = (Orders.Kind.Harvest, Orders.Doing.Going, x, z);
        (o.Park, o.Field, o.Flower, o.Lift, o.Way, o.Round, o.Flown, o.Wait) = (null, null, null, null, null, null, false, 0);
        o.Skip.Clear();
        s.Orders[e] = o;
        return true;
    }
}
