namespace Hunter.Rules;

/// <summary>THE FLAPPER IN THE COMMAND GAME: an attack aircraft that flies itself, as Dune II's ornithopter does - the
/// player builds it at the hi-tech factory and gives it no orders. Its flying is that game's own (the ornithopter's part of
/// UNIT.EMC; the numbers from table/unitinfo.c):
/// - IT NEVER STANDS STILL and has no home: it flies the way it faces, and turns toward the way it wants.
/// - A TARGET is the best anywhere, chosen as any hunting unit chooses (Orders.Best, mode 0), kept till it is gone.
/// - AT IT at full speed. Within Near of it, it fires as soon as its shot is ready - and till then flies on as it faces, over
///   and past. Having fired, it flies straight AWAY from it, looking every AwayLook passes, till it is more than Far off;
///   then at it again.
/// - WITH NO TARGET it flies a slow curve - a tenth of a quarter turn more, three times, Curve passes each - and looks for
///   one again; finding none, it waits Idle passes more.
/// - THE SHOT: the trooper's small rocket, the table's 50 less the quarter every such rocket loses (Script_Unit_Fire): 38,
///   fired twice - the second ready Second passes after the first, the
///   next pair after Reload - while it has over half its hit points. It flies and goes off as any shot (Shots).
/// - SPEED, as the units' is worked out (Orders.Pace): speed factor 150 at 255 of 256 toward a target, at 200 else.
/// - WHAT STOPS IT: a rocket turret's missile, when the turret has nothing on the ground to fire at (Structures.Turrets,
///   AirReach), and a trooper and a launcher that pick it (Orders.Best). HitPoints of them, the table's 25, and it is lost:
///   it flies on as it was flying for Ferry.FallPasses, then goes off where it is with its 25 hit points as any unit that
///   goes off (Script_Unit_ExplosionSingle). No mark on the ground and no soldier (its crash has none; spawnChance 0).
/// - NO MAP THING, as the wing (Ferry): its record has no kind word, the game does not move it (WorldState.FerryHeld),
///   it passes through everything and is made again whenever the map screen, a save or a quit has freed it.
/// OURS: how fast it turns (Turn). At the map's edge it stays and turns, as Dune II's (Ferry.Edge).
/// Not saved.</summary>
public static class Raid
{
    public const double Fast = 144 * 2 / Shots.PassesAMtick, Slow = 112 * 2 / Shots.PassesAMtick;   // world units a pass: at a target, and else
    public const int High = 700;                  // over the ground
    public const int Near = 6 * 512, Far = 7 * 512;                     // it fires within Near of its target; flying away, it turns back beyond Far
    public const int AwayLook = 25, Curve = 21, Idle = 50;              // passes: the script's waits of 30, 25 and 60 game ticks
    public const int Hurts = 50 - 50 / 4;                               // a shot's: the table's 50, a quarter off as every small rocket
    public const int Reload = 250, Second = 13;                         // passes: the table's fire delay of 50, doubled, in movement ticks; the second of two after 5
    public const int HitPoints = 25;                                    // the table's
    public const int AirReach = 1400;             // a rocket turret's missile reaches a flapper this near it
    public const int Turn = 0x400;                // its heading's step a pass (65536 a turn)

    public enum Doing { Rest, Out, Fire, Back }   // no target; at its target; within Near, its shot not ready; away from it

    public sealed class Flapper
    {
        public int Owner;
        public int House;                         // whose colours it wears (Houses)
        public double X, Y, Z;
        public ushort Heading;
        public int Hp = HitPoints;
        public (double X, double Z) Step;         // how far it flew a tick, its last pass
        public int Fall;                          // shot down: the passes it still flies on (Down)
        public Doing Doing;
        public int Wait;                          // passes till it looks again: for a target, or how far off it has got
        public int Curves;                        // the bends of its curve still to fly before it looks for a target
        public int Ready;                         // passes till its shot is ready
        public bool Twice;                        // its next shot is the second of two
        public ushort Want;                       // the way it wants to face
        public Orders.Foe? Foe;                   // its target
        public Orders.Order? As;                  // the order it chooses its target by (its side, its type)
        public (int X, int Z) Home, Aim;          // where it was made; where its target was last
        public Entity? E;                         // its own record this pass (made again whenever it is gone)
    }

    /// <summary>Once a pass in the command game, after the orders: every flapper flown.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        for (var i = s.Flappers.Count - 1; i >= 0; i--)
        {
            var f = s.Flappers[i];
            if (f.Hp > 0 && s.Winner < 0) { Fly(s, f, ticks); continue; }
            if (f.Hp > 0) { Show(s, f, moving: false); continue; }              // the game is over: it hangs where it is
            if (f.Fall == 0) f.Fall = Ferry.FallPasses(s, 15);
            if ((f.Fall -= ticks) > 0) { Down(s, f, ticks); continue; }
            if (f.E is { Alive: true } gone) { s.FerryHeld.Remove(gone); gone.B[0] = 0; }
            s.Flappers.RemoveAt(i);
            Shots.Explode(s, (int)f.X, (int)f.Z, HitPoints, f.Owner, null, blast: Shots.BigBlast);
            Refinery.Say(s, f.Owner == 0 ? "Your ornithopter is lost" : "Their ornithopter is destroyed", 0);
        }
    }

    /// <summary>Shot down, it flies on as it was flying till its time is up (Ferry.FallPasses). OURS: it sinks to the
    /// ground on the way.</summary>
    static void Down(WorldState s, Flapper f, int ticks)
    {
        double x = f.X + f.Step.X * ticks, z = f.Z + f.Step.Z * ticks;
        if (Ferry.Edge(s, x, z) is null) (f.X, f.Z) = (x, z);
        var ground = Ferry.Ground(s, f.X, f.Z);
        f.Y = Math.Max(ground, f.Y - (f.Y - ground) * ticks / (f.Fall + ticks));
        Show(s, f, moving: true);
    }

    static ushort Way(double dx, double dz) => (ushort)((int)Math.Round(Math.Atan2(dx, dz) * 32768 / Math.PI) & 0xFFFF);

    /// <summary>Where its target is now. Null: it is gone.</summary>
    static (int X, int Z)? Target(WorldState s, Flapper f)
    {
        if (f.Foe is not { } foe) return null;
        if (foe.Worm) return s.Planet?.Worm is { Gone: false } w ? (w.X, w.Z) : null;
        if (foe.Building) return s.Structures.Any(b => b.Side != f.Owner && Math.Max(Math.Abs(b.X - foe.X), Math.Abs(b.Z - foe.Z)) < 64) ? (foe.X, foe.Z) : null;
        if (Orders.Thing(s, f.As!, foe) is not { } t) return null;
        f.Foe = foe with { X = t.UW(0x4A), Z = t.UW(0x4E) };
        s.OrderKeep.Add(t);
        return (t.UW(0x4A), t.UW(0x4E));
    }

    static void Fly(WorldState s, Flapper f, int ticks)
    {
        f.As ??= new Orders.Order { Owner = f.Owner, Type = ExtraKinds.Flapper };
        if (f.Ready > 0) f.Ready -= ticks;
        var speed = Slow;
        if (Target(s, f) is var (tx, tz))
        {
            f.Aim = (tx, tz);
            var far = Shots.Far((int)f.X, (int)f.Z, tx, tz);
            if (f.Doing == Doing.Back)                                       // away from it, till far enough off
            {
                f.Want = Way(f.X - tx, f.Z - tz);
                if ((f.Wait -= ticks) <= 0) { f.Wait = AwayLook; if (far > Far) f.Doing = Doing.Out; }
            }
            else
            {
                speed = Fast;
                if (far > Near) (f.Want, f.Doing) = (Way(tx - f.X, tz - f.Z), Doing.Out);
                else if (f.Ready > 0) f.Doing = Doing.Fire;                  // over it, its shot not ready: on as it faces
                else
                {
                    Shots.Fire(s, (int)f.X, (int)f.Z, tx, tz, Hurts, Shots.Flight.MiniRocket, f.Owner, null);
                    f.Twice = f.Hp > HitPoints / 2 && !f.Twice;
                    (f.Ready, f.Doing, f.Wait) = (f.Twice ? Second : Reload, Doing.Back, AwayLook);
                }
            }
        }
        else                                                                 // none: a slow curve, then a look for one
        {
            (f.Foe, f.Doing) = (null, Doing.Rest);
            if ((f.Wait -= ticks) <= 0)
            {
                if (f.Curves > 0) { f.Curves--; f.Want = (ushort)(f.Heading + 10 * 256); f.Wait = Curve; }
                else
                {
                    f.Foe = Orders.Best(s, f.As, (int)f.X, (int)f.Z, 0);
                    (f.Curves, f.Wait) = (3, f.Foe is null ? Idle : 0);
                }
            }
        }
        f.Heading = (ushort)(f.Heading + Math.Clamp((int)(short)(f.Want - f.Heading), -Turn * ticks, Turn * ticks));
        var way = f.Heading * Math.PI / 32768;
        double nx = f.X + Math.Sin(way) * speed * ticks, nz = f.Z + Math.Cos(way) * speed * ticks;
        if (Ferry.Edge(s, nx, nz) is { } turn) (f.Heading, f.Step) = ((ushort)(f.Heading + turn * ticks), default);   // the map's edge: it stays, and turns
        else (f.X, f.Z, f.Step) = (nx, nz, (Math.Sin(way) * speed, Math.Cos(way) * speed));
        var cruise = s.Ground.Height((ushort)f.X, (ushort)f.Z) + High;
        f.Y = f.Y < cruise ? Math.Min(cruise, f.Y + 10 * ticks) : Math.Max(cruise, f.Y - 10 * ticks);
        Show(s, f, moving: true);
    }

    /// <summary>Its own record put where it is: made again whenever it is gone.</summary>
    static void Show(WorldState s, Flapper f, bool moving)
    {
        if (f.E is not { Alive: true } || f.E.W(4) != ExtraKinds.Flapper || f.E.W(2) != 0)
            f.E = s.Players == 1 && !s.Entities.All[0].Alive ? null : StartState.SpawnInFreeSlot(s, (int)f.X, (int)f.Y, (int)f.Z, ExtraKinds.Flapper, 0, 0);
        if (f.E is not { } e) return;
        e.House = Houses.Look(s, f.Owner, f.House);                          // (its record has no side of its own)
        e.SetW(0x50, e.W(0x4A)); e.SetW(0x52, e.W(0x4C)); e.SetW(0x54, e.W(0x4E));   // where it was first: the in-between pictures read the step
        e.SetW(0x4A, (int)Math.Round(f.X)); e.SetW(0x4C, (int)Math.Round(f.Y)); e.SetW(0x4E, (int)Math.Round(f.Z));
        e.SetW(0x76, 0);                                                     // no fall
        e.B[0x1E] = 0;
        e.SetW(0x7E, f.Heading); e.HeadingFine = f.Heading;
        e.B[0x7C] = 0;
        e.B[1] = (byte)f.Owner;                                              // the other side's in its red look
        e.SetW(0x74, s.Ground.Height((ushort)Math.Clamp(f.X, 0, 65535), (ushort)Math.Clamp(f.Z, 0, 65535)));
        e.SetW(0x3E, moving ? 12 : 1);                                       // never 0: a machine with no speed holds its parts still
        e.SetL(6, e.Flags | 1 << 21);
        s.FerryHeld.Add(e);
    }
}
