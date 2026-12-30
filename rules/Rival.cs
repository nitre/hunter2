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
/// - IT WAKES ON CONTACT and its units fight by Dune II's own actions (Orders.Battle): see Pass.</summary>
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
        s.RivalLost.Clear(); s.LostHouse.Clear();
        (s.RivalClock, s.RivalAge, s.RivalAwake, s.RivalPosted) = (0, 0, false, false);
        s.Shots.Clear(); s.Wrecks.Clear(); s.Survivors.Clear(); s.Reinforced.Clear();
        // no flapper by the bases: nobody is there to fly one, and parked (its box is 296 across) it shut a way between buildings
        var (f0, f1) = ExtraKinds.RecordKind(ExtraKinds.Flapper);
        for (var at = 0; at + 16 <= s.Grid.Length; at += 16)
            if (s.Grid[at] == f0 && s.Grid[at + 1] == f1) s.Grid[at] = s.Grid[at + 1] = 0;
        foreach (var list in s.Overflow.Values) list.RemoveAll(rec => rec[0] == f0 && rec[1] == f1);
        Squares.Changed(s);
        if (s.Sortie?.Level is { } level) level.Stand(s);              // a level: its units on their squares
        else if (s.Sortie is { } m)                                         // a mission's starting forces, by each side's yard
            for (var side = 0; side < 2; side++)
                if (Structures.Of(s, side).FirstOrDefault(b => b.Kind == Structures.Kind.Yard) is { } yard)
                    foreach (var type in (side == 0 ? m.Force : m.RivalForce) ?? []) Structures.Deliver(s, yard, type, from: 2);   // two squares off every building, as most of the scenario files' own stand: none in a gap a harvester leaves by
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
        // IT WAKES when the player first sees one of its ground units (Dune II's isAIActive, unit.c
        // Unit_HouseUnitCount_Add: on ground he has uncovered, Shots.Seen). Asleep it
        // builds, rebuilds and mends nothing; its units, turrets and harvesters go on as they are
        if (!s.RivalAwake && mine.Any(u => Shots.Seen(s, u.X, u.Z, 0))) s.RivalAwake = true;
        // its armed units with no order. Those that stood there when the game began (a scenario's own units): the
        // mission's first RivalHunts of them hunt, and of the rest every third lies in ambush and the others take Area
        // Guard where they stand (the scenario files have a third to a half of them on Ambush). Whatever it gets later hunts (unitinfo.c actionAI, unit.c Unit_SetPosition)
        if (!s.RivalPosted && s.Sortie?.Level is { } posts) { posts.Post(s); s.RivalPosted = true; mine = Orders.Units(s, Side); }   // a level's: what the file has for each
        var nth = 0;
        foreach (var u in mine.Where(u => Orders.Armed(u.Type) && u.Order is null))
        {
            var kind = s.RivalPosted || nth < (s.Sortie?.RivalHunts ?? 0) ? Orders.Kind.Hunt : (nth - (s.Sortie?.RivalHunts ?? 0)) % 3 == 0 ? Orders.Kind.Ambush : Orders.Kind.AreaGuard;
            nth++;
            if (Orders.Give(s, u.Type, u.X, u.Z, Side, kind, u.X, u.Z) is null && !s.RivalPosted
                && s.Orders.Values.FirstOrDefault(o => o.Owner == Side && o.LastX == u.X && o.LastZ == u.Z) is { } posted) posted.Placed = true;
        }
        s.RivalPosted = true;
        // its harvesters with nothing to do: to harvest from where they stand - the script's own search (3, 20, 40 and 60
        // squares round, Orders.Search) finds the field
        foreach (var h in mine.Where(u => u.Type == ExtraKinds.Harvester && u.Order is null))
            Orders.Give(s, h.Type, h.X, h.Z, Side, Orders.Kind.Harvest, h.X, h.Z);
        // THE REINFORCEMENTS, awake or not (house.c GameLoop_House, every 600 game ticks): those of a side due at one time on
        // one carryall to the player's base, his own to guard there and the computer's to hunt (Airlift.Arrive)
        if (s.Sortie?.Reinforce is { } sent)
            for (var side = 0; side < 2; side++)
            {
                var due = Enumerable.Range(0, sent.Length).Where(i => sent[i].Side == side && !s.Reinforced.Contains(i) && s.RivalAge >= sent[i].At * 600 * Structures.TickPasses / 30).ToList();
                if (due.Count > 0 && Airlift.Arrive(s, side, due.Select(i => (sent[i].Type, s.Sortie.Sent?.GetValueOrDefault(i) ?? 0)), side == 0 ? "Reinforcements have arrived" : "Enemy unit approaching")) s.Reinforced.UnionWith(due);
            }
        if (!s.RivalAwake) return;
        // the yard: what was destroyed, again where it stood
        foreach (var y in Structures.Of(s, Side).Where(b => b.Kind == Structures.Kind.Yard).ToList())
        {
            if (!y.Building) y.Again = null;
            // in the order they fell, each by one yard - but its only refinery first: behind a building it could not pay for it was never reached
            var left = s.RivalLost.Where(l => !Structures.Of(s, Side).Any(o => o != y && o.Again == l)).ToList();
            if (y.Again is null && left.Count == 0) continue;
            var next = y.Again ?? left[Math.Max(0, Structures.Has(s, Side, Structures.Kind.Refinery) ? 0 : left.FindIndex(l => l.Kind == Structures.Kind.Refinery))];
            var (kind, cx, cz) = next;
            if (y.Ready)
            {
                if (Structures.Place(s, y, cx, cz) is null || Structures.PlaceNear(s, y) is null) s.RivalLost.Remove(next);
            }
            else if (!y.Building && (bank.SpiceBank >= Structures.Table[kind].Cost || kind == Structures.Kind.Refinery && !Structures.Has(s, Side, kind))
                && Structures.Start(s, y, kind) is null) y.Again = next;      // (its only refinery: built without the money, Structures.Pass)
        }
        // the heavy factory: a unit whenever it stands idle with the money
        var armed = mine.Count(u => Orders.Armed(u.Type))                    // those standing and those being built
                    + Structures.Of(s, Side).Count(b => b.Building && !b.Structure && Orders.Armed(b.Item));
        if (s.Sortie?.Level is { } level) armed = level.Count(s, Side);      // a level: every unit counts, the harvesters and those still to arrive too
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
        // the hi-tech factory: flappers, MostFlappers of them at most; where it may not build those, one carryall (both are
        // outside the armed units' count). Structure_AI_PickNextToBuild ranks the ornithopter 75 and the carryall 20, and so
        // never takes the carryall while it may build the other
        foreach (var f in Structures.Of(s, Side).Where(b => b.Kind == Structures.Kind.HiTech && !b.Building))
        {
            bool May(int type) => s.Sortie is not { } sortie || sortie.RivalBuilds.Contains(type);
            int Making(int type) => Structures.Of(s, Side).Count(b => b.Building && !b.Structure && b.Item == type);
            var type = May(ExtraKinds.Flapper) ? s.Flappers.Count(q => q.Owner == Side) + Making(ExtraKinds.Flapper) < MostFlappers ? ExtraKinds.Flapper : -1
                : May(ExtraKinds.Wing) && !s.Wings.Any(w => w.Owner == Side) && Making(ExtraKinds.Wing) == 0 ? ExtraKinds.Wing : -1;
            if (type >= 0 && bank.SpiceBank >= Structures.Unit(type).Cost) Structures.Start(s, f, type);
        }
    }
}
