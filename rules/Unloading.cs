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
///   carryall is seen; it comes out on a free square of the nearest ring further off.
/// - THE REFINERY DESTROYED, what is inside goes with it (Structure_Destroy).</summary>
public static class Unloading
{
    /// <summary>Passes between two steps: the script waits 6 of its 5-tick turns after a step, and with its own four
    /// commands a loop, three a turn, three steps take 22 turns - 110 game ticks.</summary>
    public const double Every = 110 / 3.0 * Structures.TickPasses / 30;
    public const int Again = 60 * Structures.TickPasses / 30;                // 60 game ticks: looked at again
    public const int SpiceWithin = 10;                                       // squares

    /// <summary>A harvester in a refinery, or a unit in a repair bay (Mending): its order, and what its record held.</summary>
    public sealed class Cargo
    {
        public required Orders.Order Order;
        public int Load, Brought, HitPoints, Fuel, Rounds;
        public double Clock;                                                 // passes to the next step
        public int CountDown, Whole;                                         // a repair bay: how much is still to do, and was (Mending)
    }

    /// <summary>This side has the harvesters it is always given: one, and in a level one for each of its houses with a refinery
    /// (Level.Harvesters), as far as it has refineries standing. Those inside a building count.</summary>
    public static bool HasHarvester(WorldState s, int side) =>
        Structures.Of(s, side).Count(b => b.Inside?.Order.Type == ExtraKinds.Harvester) + Orders.Units(s, side).Count(u => u.Type == ExtraKinds.Harvester)
            >= (s.Sortie?.Level is { } level ? Math.Max(1, Math.Min(level.Harvesters[side], Structures.Of(s, side).Count(b => b.Kind == Structures.Kind.Refinery))) : 1);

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

    /// <summary>It drives in, to a refinery or a repair bay: its record leaves the map, its order with it.</summary>
    public static void Enter(WorldState s, Structures.Built b, Entity e, Orders.Order o)
    {
        b.Inside = new Cargo { Order = o, Load = e.Load, Brought = e.Load, HitPoints = e.W(0x2A), Fuel = e.B[0x34], Rounds = e.B[0x33], Clock = Every };
        if (b.Kind == Structures.Kind.Repair) Mending.Begin(b.Inside);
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
            if (b.Kind != Structures.Kind.Refinery || b.Inside is not { } c || (c.Clock -= ticks) > 0) continue;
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
            if (c.Load == 0) Refinery.Say(s, $"{c.Brought} spice processed: {bank.SpiceBank} credits", b.Side);
        }
    }

    /// <summary>The building is gone, and what was inside with it.</summary>
    public static void Lost(WorldState s, Structures.Built b)
    {
        if (b.Inside is not { } c) return;
        b.Inside = null;
        Refinery.Say(s, $"The {ExtraKinds.Name(c.Order.Type)} inside is lost", b.Side);
    }

    /// <summary>The spice by a building, looked for SpiceWithin squares round its north-west square.</summary>
    internal static (int X, int Z)? SpiceBy(WorldState s, Structures.Built b) => Spice.Search(s, b.Cx, b.Cz + b.Info.H - 1, SpiceWithin);

    /// <summary>What was inside, put on a free square by the building: the one nearest toward, or any. Null: no room beside it,
    /// or no free slot for its record.</summary>
    internal static Entity? SetDown(WorldState s, Structures.Built b, Cargo c, (int X, int Z)? toward)
    {
        if (Squares.Beside(s, b, toward) is not var (x, z)) return null;
        var facing = (byte)((int)Math.Round(Math.Atan2(x - b.X, z - b.Z) * 128 / Math.PI) & 0xE0);   // one of eight ways, as there
        var rec = Spice.Record(c.Order.Type, x, s.Ground.Height((ushort)x, (ushort)z), z, c.HitPoints, c.Fuel, facing);
        rec[0x0E] = (byte)c.Rounds;
        rec[0x0F] = (byte)(c.Load | b.Side << 7);
        if (StartState.SpawnRecord(s, rec, 0) is not { } e) return null;
        Squares.Changed(s);
        return e;
    }

    /// <summary>A harvester comes out and harvests again: from where it stands - or, flown home from a field with spice still by
    /// it, with a wing to take it, back at that field. False: no room beside the refinery, or no free slot for its record.</summary>
    internal static bool PutOut(WorldState s, Structures.Built b, Cargo c)
    {
        var o = c.Order;
        if (SetDown(s, b, c, SpiceBy(s, b) ?? (o.X, o.Z)) is not { } e) return false;
        int x = e.UW(0x4A), z = e.UW(0x4E);
        (o.X, o.Z) = o.Field is var (fx, fz) && s.Wings[o.Owner] is not null ? (fx, fz) : (x, z);
        (o.Kind, o.Doing, o.There, o.LastX, o.LastZ) = (Orders.Kind.Harvest, Orders.Doing.Going, false, x, z);
        (o.Park, o.Field, o.Flower, o.Lift, o.Way, o.Round, o.Flown, o.Wait) = (null, null, null, null, null, null, false, 0);
        o.Skip.Clear();
        s.Orders[e] = o;
        return true;
    }
}
