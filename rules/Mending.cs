namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: a vehicle is mended inside its side's repair bay, Dune II's way (unit.c Unit_EnterStructure and
/// Unit_IsValidMovementIntoStructure; structure.c GameLoop_Structure; the repair facility's part of BUILD.EMC).
/// - WHO: what the facility's enter filter lets in (Takes) - no man, and no MCV. A whole one may go in too.
/// - ONE AT A TIME: sent onto the bay (a Move to one of its squares) it drives in when the bay is empty. With another inside
///   it goes as near as it can get and stops there, as at any building; it is not kept a turn. OURS: with another on its
///   last step into the bay it waits too - there a second one could drive in on top of the first.
/// - INSIDE it is no map thing, as a harvester in its refinery (Unloading.Enter). Its time is the share of its hit points
///   that is gone times a quarter of its build time, in building steps - longer in a hurt bay.
/// - PAID each building step: twice its price / 256. The bank must hold more than that, or the step is not made. Nothing is
///   done while the bay is itself being repaired (Structures.Mend).
/// - DONE it is whole, and comes out on a free square by the bay, on guard (the computer's hunts); a harvester goes
///   harvesting from there. Closed in: as out of a refinery (Unloading).
/// - THE BAY DESTROYED, what is inside goes with it.</summary>
public static class Mending
{
    /// <summary>A unit of this type can be mended in a bay.</summary>
    public static bool Takes(int type) => type is ExtraKinds.Harvester or ExtraKinds.Runner or ExtraKinds.Tripod or ExtraKinds.Bruiser
        or ExtraKinds.Lobber or ExtraKinds.Mauler or ExtraKinds.Rocketeer;

    /// <summary>The bay of this side's on that square, for a unit of this type. Null: none.</summary>
    public static Structures.Built? At(WorldState s, int side, int type, int cx, int cz) =>
        Takes(type) ? Structures.Of(s, side).FirstOrDefault(b => b.Kind == Structures.Kind.Repair && b.Covers(cx, cz)) : null;

    /// <summary>A unit can start on its way in: nothing is inside, nor on its last step there.</summary>
    internal static bool Open(WorldState s, Structures.Built bay) => bay.Inside is null && !s.Bodies.Values.Any(w => w.Into == bay && (w.Going || w.Fresh));

    /// <summary>It is in: how long it takes (256 a building step from a whole bay), from the hit points it came with.</summary>
    internal static void Begin(Unloading.Cargo c)
    {
        var (_, time, full) = Structures.Unit(c.Order.Type);
        c.CountDown = c.Whole = Math.Max(1, (full - c.HitPoints) * 256 / full * (time << 6) / 256);
        c.HitPoints = full;
    }

    /// <summary>A bay's building step.</summary>
    internal static void Step(WorldState s, Structures.Built bay)
    {
        if (bay.Inside is not { } c) return;
        if (c.CountDown > 0)
        {
            var bank = s.PlayerAt(bay.Side);
            var cost = 2 * Structures.Unit(c.Order.Type).Cost / 256;
            if (cost >= bank.SpiceBank) return;
            bank.SpiceBank -= cost;
            var hp = Structures.HitPoints(s, bay);
            c.CountDown = Math.Max(0, c.CountDown - (hp < bay.Info.HitPoints ? hp * 256 / bay.Info.HitPoints : 256));
            if (c.CountDown > 0) return;
            Refinery.Say(s, $"Your {ExtraKinds.Name(c.Order.Type)} is repaired", bay.Side);
        }
        if (Out(s, bay, c)) bay.Inside = null;
    }

    static bool Out(WorldState s, Structures.Built bay, Unloading.Cargo c)
    {
        var type = c.Order.Type;
        if (type == ExtraKinds.Harvester) return Unloading.PutOut(s, bay, c);
        if (Unloading.SetDown(s, bay, c, null) is not { } e) return false;
        int x = e.UW(0x4A), z = e.UW(0x4E);
        Orders.Give(s, type, x, z, bay.Side, bay.Side == 0 ? Orders.Kind.Guard : Orders.Kind.Hunt, x, z);
        return true;
    }
}
