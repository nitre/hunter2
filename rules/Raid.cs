namespace Hunter.Rules;

/// <summary>THE FLAPPER IN THE COMMAND GAME: an attack aircraft that flies itself, as Dune II's ornithopter does - the
/// player builds it at the hi-tech factory and gives it no orders.
/// - A SORTIE, OURS: from over its factory it goes for the thing of the other side nearest it (an armed or unarmed
///   unit, a building), stands off Strike from it and fires Shots times, in twos. THE SHOT is Dune II's (unitinfo.c): the
///   trooper's small rocket with 50 in it, fired twice, a fire delay of 50 - it flies and goes off as any shot (Shots).
///   Then it flies home and rests Rest passes. Its target gone, it takes the next within Again of where that stood,
///   or goes home.
/// - WHAT STOPS IT: a rocket turret's missile, when the turret has nothing on the ground to fire at (Structures.Turrets,
///   AirReach), and a trooper and a launcher that pick it (Orders.Best). HitPoints of them, the table's 25, and it is lost.
/// - NO MAP THING, as the wing (Ferry): its record has no kind word, the game does not move it (WorldState.FerryHeld),
///   it passes through everything and is made again whenever the map screen, a save or a quit has freed it.
/// Not saved.</summary>
public static class Raid
{
    public const double Pace = 12;                // world units a pass
    public const int High = 700;                  // over the ground
    public const int Strike = 450, Again = 1500;  // it fires from this near; a next target within this of the last
    public const int Hurts = 50, Shots = 4, Rest = 1200;                // a shot's 50 is the table's; four to a sortie and the rest are ours
    public const int Reload = 250, Second = 13;                         // passes: the table's fire delay of 50, doubled, in movement ticks; the second of two after 5
    public const int HitPoints = 25;                                    // the table's
    public const int AirReach = 1400;             // a rocket turret's missile reaches a flapper this near it
    const int Over = 40;

    public enum Doing { Rest, Out, Fire, Back }

    public sealed class Flapper
    {
        public int Owner;
        public int House;                         // whose colours it wears (Houses)
        public double X, Y, Z;
        public ushort Heading;
        public int Hp = HitPoints;
        public Doing Doing;
        public int Wait, Left;
        public (int X, int Z) Home, Aim;
        public Entity? E;                         // its own record this pass (made again whenever it is gone)
    }

    static int Off(double x, double z, double tx, double tz) => (int)Math.Max(Math.Abs(x - tx), Math.Abs(z - tz));

    /// <summary>The thing of the other side nearest (x, z), within reach of it: a unit, else a building.</summary>
    static (Orders.Unit? Unit, Structures.Built? Building, int X, int Z)? Nearest(WorldState s, int owner, double x, double z, int reach)
    {
        (Orders.Unit? Unit, Structures.Built? Building, int X, int Z)? best = null; var bd = reach + 1;
        foreach (var u in Orders.Units(s, 1 - owner))
            if (Off(u.X, u.Z, x, z) is var d && d < bd) (best, bd) = ((u, null, u.X, u.Z), d);
        foreach (var b in Structures.Of(s, 1 - owner))
            if (Off(b.X, b.Z, x, z) is var d && d < bd) (best, bd) = ((null, b, b.X, b.Z), d);
        return best;
    }

    /// <summary>Once a pass in the command game, after the orders: every flapper flown.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        for (var i = s.Flappers.Count - 1; i >= 0; i--)
        {
            var f = s.Flappers[i];
            if (f.Hp > 0 && s.Winner < 0) { Fly(s, f, ticks); continue; }
            if (f.Hp > 0) { Show(s, f, moving: false); continue; }              // the game is over: it hangs where it is
            if (f.E is { Alive: true } gone) { s.FerryHeld.Remove(gone); gone.B[0] = 0; }
            s.Flappers.RemoveAt(i);
            Refinery.Say(s, f.Owner == 0 ? "Your ornithopter is lost" : "Their ornithopter is destroyed", 0);
        }
    }

    static void Fly(WorldState s, Flapper f, int ticks)
    {
        bool Toward(double tx, double tz, int within)                         // a step that way; true once that near
        {
            double dx = tx - f.X, dz = tz - f.Z, far = Math.Sqrt(dx * dx + dz * dz);
            if (far > 1) f.Heading = (ushort)((int)Math.Round(Math.Atan2(dx, dz) * 32768 / Math.PI) & 0xFFFF);
            if (far <= within) return true;
            var step = Math.Min(Pace * ticks, far - within + 1);
            (f.X, f.Z) = (f.X + dx / far * step, f.Z + dz / far * step);
            return false;
        }
        var moving = false;
        switch (f.Doing)
        {
            case Doing.Rest:
                if ((f.Wait -= ticks) > 0) break;
                if (Nearest(s, f.Owner, f.X, f.Z, int.MaxValue - 1) is { } first) (f.Aim, f.Left, f.Doing) = ((first.X, first.Z), Shots, Doing.Out);
                else f.Wait = Rest;
                break;
            case Doing.Out:
            case Doing.Fire:
                if (Nearest(s, f.Owner, f.Aim.X, f.Aim.Z, Again) is not { } at) { f.Doing = Doing.Back; break; }
                f.Aim = (at.X, at.Z);
                if (!Toward(at.X, at.Z, Strike)) { moving = true; f.Doing = Doing.Out; break; }
                if (f.Doing == Doing.Out) (f.Doing, f.Wait) = (Doing.Fire, Second);
                if ((f.Wait -= ticks) > 0) break;
                Hunter.Rules.Shots.Fire(s, (int)f.X, (int)f.Z, at.X, at.Z, Hurts, Hunter.Rules.Shots.Flight.MiniRocket, f.Owner, null);
                f.Wait = f.Left % 2 == 0 ? Second : Reload;                   // it fires twice: the second close on the first
                if (--f.Left <= 0) f.Doing = Doing.Back;
                break;
            case Doing.Back:
                moving = true;
                if (Toward(f.Home.X, f.Home.Z, Over)) (f.Doing, f.Wait) = (Doing.Rest, Rest);
                break;
        }
        var cruise = s.Ground.Height((ushort)Math.Clamp(f.X, 0, 65535), (ushort)Math.Clamp(f.Z, 0, 65535)) + High;
        f.Y = f.Y < cruise ? Math.Min(cruise, f.Y + 10 * ticks) : Math.Max(cruise, f.Y - 10 * ticks);
        Show(s, f, moving);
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
        e.SetW(0x3E, moving ? (int)Pace : 1);                                // never 0: a machine with no speed holds its parts still
        e.SetL(6, e.Flags | 1 << 21);
        s.FerryHeld.Add(e);
    }
}
