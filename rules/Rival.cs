namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie as a command game): THE COMPUTER'S SIDE. From OpenDUNE where it is on disk,
/// ours (and said so) where Dune II keeps it in its team scripts, which we do not have.
/// - ITS BASE STANDS FROM THE START, as a Dune II scenario gives the computer its base: a yard, two windtraps, a refinery, an
///   outpost, a light and a heavy factory and two turrets (Prebuilt; the list is ours, one map).
/// - ITS YARD ONLY REBUILDS what was destroyed (structure.c Structure_AI_PickNextToBuild: ai_structureRebuild), on the
///   squares it stood on.
/// - ITS HEAVY FACTORY picks a unit as that routine does: over the units it builds, one in four at random takes the pick,
///   else the higher build priority wins (unitinfo.c: Tank 80, Launcher 100, Siege Tank 130, Devastator 175); never a
///   harvester (a side without one is sent one, Structures). OURS: it starts one whenever it stands idle with the money,
///   up to UnitCap armed machines.
/// - ITS BARRACKS the same way with the men on foot (Soldier 10, Trooper 20), under the same cap.
/// - ITS HARVESTERS work the field nearest its refinery that still has specimens, on the land they stand on (Navigate.Areas).
/// - ITS ARMED MACHINES, OURS: each guards the base's rally point; when WaveSize of them stand there they are all sent at
///   the player's nearest building. One whose target fell goes on to the player's building nearest it.</summary>
public static class Rival
{
    public const int Side = 1;
    public const int Every = 50;                 // passes between its looks
    public const int UnitCap = 8, WaveSize = 3, MostFlappers = 2;

    public static readonly Structures.Kind[] Prebuilt = [Structures.Kind.Windtrap, Structures.Kind.Windtrap, Structures.Kind.Outpost,
        Structures.Kind.LightFactory, Structures.Kind.HeavyFactory, Structures.Kind.Turret, Structures.Kind.Turret];

    static readonly (int Type, int Priority)[] Heavy = [(ExtraKinds.Bruiser, 80), (ExtraKinds.Rocketeer, 100), (ExtraKinds.Lobber, 130), (ExtraKinds.Mauler, 175)];

    static readonly (int Type, int Priority)[] Light = [(ExtraKinds.Runner, 50), (ExtraKinds.Tripod, 60)];   // Trike 50, Quad 60
    static readonly (int Type, int Priority)[] Foot = [(ExtraKinds.Rifleman, 10), (ExtraKinds.BazookaMan, 20)];   // Soldier 10, Trooper 20

    static int Off(int x, int z, int tx, int tz) => Math.Max(Math.Abs(x - tx), Math.Abs(z - tz));

    /// <summary>A new command game: its base's buildings set on the rock round its yard, whole.</summary>
    public static void NewGame(WorldState s)
    {
        foreach (var kind in s.Sortie?.RivalBase ?? Prebuilt) Structures.PutNear(s, Side, kind);
        s.RivalLost.Clear();
        (s.RivalClock, s.RivalAge) = (0, 0);
        // no flapper by the bases: nobody is there to fly one, and parked (its box is 296 across) it shut a way between buildings
        var (f0, f1) = ExtraKinds.RecordKind(ExtraKinds.Flapper);
        for (var at = 0; at + 16 <= s.Grid.Length; at += 16)
            if (s.Grid[at] == f0 && s.Grid[at + 1] == f1) s.Grid[at] = s.Grid[at + 1] = 0;
        foreach (var list in s.Overflow.Values) list.RemoveAll(rec => rec[0] == f0 && rec[1] == f1);
        if (s.Sortie is { } m)                                              // a mission's starting forces, by each side's yard
            for (var side = 0; side < 2; side++)
                if (Structures.Of(s, side).FirstOrDefault(b => b.Kind == Structures.Kind.Yard) is { } yard)
                    foreach (var type in (side == 0 ? m.Force : m.RivalForce) ?? []) Structures.Deliver(s, yard, type);
    }

    /// <summary>Structure_AI_PickNextToBuild for a factory's units.</summary>
    static int Pick(WorldState s, (int Type, int Priority)[] units)
    {
        var type = -1; var priority = 0;
        foreach (var (t, p) in units)
        {
            if (s.Sortie is { } m && !m.RivalBuilds.Contains(t)) continue;  // a mission: only what its factory may build
            if (s.RivalDice.Next(4) == 0) (type, priority) = (t, p);
            if (type >= 0 && p <= priority) continue;
            (type, priority) = (t, p);
        }
        return type;
    }

    /// <summary>Once a pass in the command game; every Every passes it looks at its side.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        s.RivalAge += ticks;
        if ((s.RivalClock += ticks) < Every || s.Winner >= 0) return;
        s.RivalClock -= Every;
        var bank = s.PlayerAt(Side);
        var mine = Orders.Units(s, Side);
        var yard = Structures.Of(s, Side).FirstOrDefault(b => b.Kind == Structures.Kind.Yard);
        // the yard: what was destroyed, again where it stood
        if (yard is not null && s.RivalLost.Count > 0)
        {
            // in the order they fell - but its only refinery first: behind a building it could not pay for it was never reached
            var at = yard.Ready || yard.Building ? s.RivalLost.FindIndex(l => l.Kind == yard.Next) : Structures.Has(s, Side, Structures.Kind.Refinery) ? 0 : s.RivalLost.FindIndex(l => l.Kind == Structures.Kind.Refinery);
            if (at < 0) at = 0;
            var (kind, cx, cz) = s.RivalLost[at];
            if (yard.Ready)
            {
                if (Structures.Place(s, yard, cx, cz) is null || Structures.PlaceNear(s, yard) is null) s.RivalLost.RemoveAt(at);
            }
            else if (!yard.Building && (bank.SpiceBank >= Structures.Table[kind].Cost || kind == Structures.Kind.Refinery && !Structures.Has(s, Side, kind)))
                Structures.Start(s, yard, kind);                              // (its only refinery: built without the money, Structures.Pass)
        }
        // the heavy factory: a unit whenever it stands idle with the money
        var armed = mine.Count(u => Orders.Armed(u.Type))                    // those standing and those being built
                    + Structures.Of(s, Side).Count(b => b.Building && !b.Structure && Orders.Armed(b.Item));
        var cap = s.Sortie?.RivalUnits ?? UnitCap;                           // a mission: its own most
        foreach (var f in Structures.Of(s, Side).Where(b => b.Kind == Structures.Kind.HeavyFactory && !b.Building))
        {
            if (armed >= cap) break;
            var type = Pick(s, Heavy);
            if (type >= 0 && bank.SpiceBank >= Structures.Unit(type).Cost) { Structures.Start(s, f, type); armed++; }
        }
        // the light factory: a light machine the same way
        foreach (var f in Structures.Of(s, Side).Where(b => b.Kind == Structures.Kind.LightFactory && !b.Building))
        {
            if (armed >= cap) break;
            var type = Pick(s, Light);
            if (type >= 0 && bank.SpiceBank >= Structures.Unit(type).Cost) { Structures.Start(s, f, type); armed++; }
        }
        // the barracks: a man the same way
        foreach (var f in Structures.Of(s, Side).Where(b => b.Kind == Structures.Kind.Barracks && !b.Building))
        {
            if (armed >= cap) break;
            var type = Pick(s, Foot);
            if (type >= 0 && bank.SpiceBank >= Structures.Unit(type).Cost) { Structures.Start(s, f, type); armed++; }
        }
        // the hi-tech factory: a flapper, MostFlappers of them at most (they are outside the armed units' count)
        foreach (var f in Structures.Of(s, Side).Where(b => b.Kind == Structures.Kind.HiTech && !b.Building))
            if ((s.Sortie is not { } sortie || sortie.RivalBuilds.Contains(ExtraKinds.Flapper) && s.RivalAge >= sortie.RivalWaits / 2)   // (a mission: none in the first half of its wait)
                && bank.SpiceBank >= Structures.Unit(ExtraKinds.Flapper).Cost
                && s.Flappers.Count(q => q.Owner == Side) + Structures.Of(s, Side).Count(b => b.Building && !b.Structure && b.Item == ExtraKinds.Flapper) < MostFlappers)
                Structures.Start(s, f, ExtraKinds.Flapper);
        // the harvesters with nothing to do: the field nearest its refinery
        if (Structures.Of(s, Side).FirstOrDefault(b => b.Kind == Structures.Kind.Refinery) is { } refinery)
            foreach (var h in mine.Where(u => u.Type == ExtraKinds.Harvester && u.Order is null))
            {
                var areas = Navigate.Areas(s);                                // only a field on the land it stands on: there is a way to it
                int Area(int x, int z) => areas[(z >> 9 & Navigate.Size - 1) * Navigate.Size + (x >> 9 & Navigate.Size - 1)];
                var field = Orders.Specimens(s).Where(f => Area(f.X, f.Z) == Area(h.X, h.Z)).OrderBy(f => Off(f.X, f.Z, refinery.X, refinery.Z)).Cast<(int X, int Z)?>().FirstOrDefault();
                if (field is var (fx, fz)) Orders.Give(s, h.Type, h.X, h.Z, Side, Orders.Kind.Harvest, fx, fz);
            }
        // the armed ones: to the rally point; enough of them there, at the player
        if (yard is null && !Structures.Of(s, Side).Any()) return;
        var home = yard ?? Structures.Of(s, Side).First();
        var rally = Orders.FreeNear(s, home.X, home.Z - 1400) ?? (X: home.X, Z: home.Z - 1400);   // never on a building's square
        foreach (var u in mine.Where(u => Orders.Armed(u.Type) && u.Order is null))
            Orders.Give(s, u.Type, u.X, u.Z, Side, Orders.Kind.Guard, rally.X + s.RivalDice.Next(-500, 501), rally.Z + s.RivalDice.Next(-300, 301));
        // an attack whose target fell leaves its unit on guard where it stands (Orders.Fight, Spent): on to the player's
        // building nearest it
        if (s.RivalAge >= (s.Sortie?.RivalWaits ?? 0))
            foreach (var (e, o) in s.Orders.Where(kv => kv.Value.Owner == Side && kv.Value.Kind == Orders.Kind.Guard && kv.Value.Spent && kv.Value.Foe is null && kv.Value.Quiet <= 0).ToList())
                if (Structures.Of(s, 0).OrderBy(b => b.Kind == Structures.Kind.Wall).ThenBy(b => Off(b.X, b.Z, e.UW(0x4A), e.UW(0x4E))).FirstOrDefault() is { } next)   // (a wall only when nothing else stands)
                    Orders.Give(s, o.Type, e.UW(0x4A), e.UW(0x4E), Side, Orders.Kind.Attack, next.X, next.Z, new Orders.Foe(false, next.Info.Type, next.X, next.Z, Building: true));
        var waiting = s.Orders.Where(kv => kv.Value.Owner == Side && kv.Value.Kind == Orders.Kind.Guard && kv.Value.Foe is null
                                           && Off(kv.Key.UW(0x4A), kv.Key.UW(0x4E), rally.X, rally.Z) < 1200).ToList();
        if (waiting.Count < WaveSize || s.RivalAge < (s.Sortie?.RivalWaits ?? 0)) return;
        var target = Structures.Of(s, 0).OrderBy(b => b.Kind == Structures.Kind.Wall).ThenBy(b => Off(b.X, b.Z, rally.X, rally.Z)).FirstOrDefault();
        if (target is null) return;
        foreach (var (e, o) in waiting)
            Orders.Give(s, o.Type, e.UW(0x4A), e.UW(0x4E), Side, Orders.Kind.Attack, target.X, target.Z, new Orders.Foe(false, target.Info.Type, target.X, target.Z, Building: true));
    }
}
