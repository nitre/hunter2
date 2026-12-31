namespace Hunter.Rules;

/// <summary>THE COMMAND GAME'S SHOTS, Dune II's (OpenDUNE script/unit.c Script_Unit_Fire, unit.c Unit_CreateBullet and
/// Unit_Move, map.c Map_MakeExplosion; the numbers from table/unitinfo.c). Hunter's own shells are not used there.
/// - SCALE AND CLOCK. A Dune II square is 256 units and ours 512: every distance of its is doubled. Its units move
///   and reload on the movement tick, every 3 game ticks; 30 game ticks are 25 passes (Structures.TickPasses), so a
///   movement tick is PassesAMtick passes.
/// - THE GUN (Gun), by the unit ours stands for: how far it fires (squares), what a shot takes off, its reload - the
///   table's fireDelay doubled, in movement ticks - and whether it fires twice: every other shot then follows after 5,
///   while the unit has over half its hit points.
/// - A SHOT flies to where its target stood when it was fired; it does not follow. A bullet goes 240 a movement tick,
///   a launcher's rocket 192, a trooper's 176, a rocket turret's 144. A rocket lands off its mark (notAccurate,
///   tile.c Tile_MoveByRandom): by up to (squares away + 8) x 16 units, one time in 16 by up to 263 x 16; and it does
///   not go off before its fuse is out (8 movement ticks; a trooper's 3; the rocket turret's has none to wait for).
///   A bullet goes off where it enters a square with a building or wall on it, or a mountain square with mountain on all four
///   sides of it (a mountain's edge lets it by) - a turret's own side's buildings let its bullets by.
/// - THE BLAST (Explode): every unit of either side within one square takes the shot's hit points, shifted down by a
///   quarter of the distance in sixteenths of a square: all of it inside a quarter square, half, a quarter, an eighth
///   beyond. The building on the square it went off on takes all of it. A wall goes with 50 or more, else by chance
///   (the hit points x 256 / 50 in 256).
/// - WHAT THE PLAYER SEES (Uncover, Seen; tile.c Tile_RemoveFogInRadius, unit.c Unit_UpdateMap): ground once uncovered stays
///   so, and what stands on it is seen. His units and buildings uncover it as far as they see (fogUncoverRadius), and
///   every shot of either side two squares round whoever fired it.</summary>
public static class Shots
{
    public const int Square = 512;
    public const double PassesAMtick = 3 * Structures.TickPasses / 30.0;
    public const int TwiceAfter = 5;                                          // movement ticks to the second shot of two

    public enum Flight { Bullet, Rocket, MiniRocket, TurretRocket, DeathHand }

    /// <summary>A unit's gun. Range in squares, Delay the table's fireDelay.</summary>
    public readonly record struct GunInfo(int Range, int Damage, int Delay, bool Twice, Flight Shot);

    public static GunInfo Gun(int type) => type switch
    {
        ExtraKinds.Rifleman => new(2, 3, 45, false, Flight.Bullet),           // Soldier
        ExtraKinds.BazookaMan => new(5, 5, 50, false, Flight.Bullet),         // Trooper (a rocket past two squares: Fire)
        ExtraKinds.Runner => new(3, 5, 50, true, Flight.Bullet),              // Trike
        ExtraKinds.Tripod => new(3, 7, 50, true, Flight.Bullet),              // Quad
        ExtraKinds.Lobber => new(5, 30, 90, true, Flight.Bullet),             // Siege Tank
        ExtraKinds.Mauler => new(5, 40, 100, true, Flight.Bullet),            // Devastator
        ExtraKinds.Rocketeer => new(9, 75, 120, true, Flight.Rocket),         // Launcher
        _ => new(4, 25, 80, false, Flight.Bullet),                            // Tank (the bruiser, and Hunter's own tanks)
    };

    /// <summary>World units a pass.</summary>
    static double Speed(Flight f) => (f switch { Flight.Bullet or Flight.DeathHand => 240, Flight.Rocket => 192, Flight.MiniRocket => 176, _ => 144 }) * 2 / PassesAMtick;
    /// <summary>Movement ticks a rocket flies before it may go off.</summary>
    static int Fuse(Flight f) => f switch { Flight.Rocket => 8, Flight.MiniRocket => 3, Flight.DeathHand => 15, _ => 0 };

    /// <summary>What a unit is worth as a target: the table's priorityTarget + priorityBuild.</summary>
    public static int Worth(int type) => type switch
    {
        ExtraKinds.Rifleman => 10 + 10, ExtraKinds.BazookaMan => 30 + 20, ExtraKinds.Runner => 50 + 50, ExtraKinds.Tripod => 60 + 60,
        ExtraKinds.Lobber => 150 + 130, ExtraKinds.Mauler => 180 + 175, ExtraKinds.Rocketeer => 150 + 100,
        ExtraKinds.Harvester or ExtraKinds.Builder => 150 + 10, ExtraKinds.Saboteur => 700, _ => 100 + 80,
    };

    /// <summary>A building's: priorityTarget, with the turrets' priorityBuild (75 and 100). A wall is no target.</summary>
    public static int Worth(Structures.Kind kind) => kind switch
    {
        Structures.Kind.Yard or Structures.Kind.Windtrap or Structures.Kind.Refinery => 300,
        Structures.Kind.HeavyFactory or Structures.Kind.Repair => 600, Structures.Kind.LightFactory or Structures.Kind.HiTech => 200,
        Structures.Kind.Outpost => 275, Structures.Kind.Palace => 400, Structures.Kind.Silo => 150, Structures.Kind.Barracks => 100,
        Structures.Kind.Turret => 150 + 75, Structures.Kind.RocketTurret => 75 + 100, _ => 0,
    };

    /// <summary>How far a unit sees, squares (fogUncoverRadius).</summary>
    public static int Sight(int type) => type switch
    {
        ExtraKinds.Rifleman or ExtraKinds.BazookaMan or ExtraKinds.Saboteur => 1, ExtraKinds.Runner or ExtraKinds.Tripod or ExtraKinds.Harvester or ExtraKinds.Builder => 2,
        ExtraKinds.Lobber or ExtraKinds.Mauler => 4, ExtraKinds.Rocketeer or ExtraKinds.Flapper => 5, _ => 3,
    };

    public static int Sight(Structures.Kind kind) => kind switch
    {
        Structures.Kind.Outpost => 10, Structures.Kind.RocketTurret or Structures.Kind.Palace => 5, Structures.Kind.Refinery => 4, Structures.Kind.Wall => 1,
        Structures.Kind.Windtrap or Structures.Kind.Barracks or Structures.Kind.Turret or Structures.Kind.Silo => 2, _ => 3,
    };

    /// <summary>Dune II's distance (tile.c Tile_GetDistance): the longer way plus half the shorter.</summary>
    public static int Far(int x, int z, int tx, int tz)
    {
        int dx = Math.Abs(x - tx), dz = Math.Abs(z - tz);
        return Math.Max(dx, dz) + Math.Min(dx, dz) / 2;
    }

    /// <summary>The squares this many round the place are uncovered for the player, for good.</summary>
    public static void Uncover(WorldState s, int x, int z, int squares)
    {
        if (s.Uncovered.Length == 0) return;
        int cx = x >> 9, cz = z >> 9;
        for (var qz = Math.Max(0, cz - squares); qz <= Math.Min(Terrain.Size - 1, cz + squares); qz++)
            for (var qx = Math.Max(0, cx - squares); qx <= Math.Min(Terrain.Size - 1, cx + squares); qx++)
                if (Far(x, z, Squares.Mid(qx), Squares.Mid(qz)) <= squares * Square) s.Uncovered[qz * Terrain.Size + qx] = true;
    }

    /// <summary>What the player's units and buildings see from where they stand is uncovered: each building step, and for a
    /// unit at every square it comes to (Squares.Step) and before it looks for a target (Orders.Best).</summary>
    public static void Look(WorldState s)
    {
        foreach (var u in Orders.Units(s, 0)) Uncover(s, u.X, u.Z, Sight(u.Type));
        foreach (var b in Structures.Of(s, 0)) Uncover(s, b.X, b.Z, Sight(b.Kind));
    }

    /// <summary>A building of the computer's is seen: one of its squares is uncovered.</summary>
    public static bool Seen(WorldState s, Structures.Built b) => Squares.Of(b).Any(q => Seen(s, q.X, q.Z, 0));

    /// <summary>What stands here is seen by this side: by the player on ground he has uncovered, by the computer within sight
    /// of one of its units or buildings.</summary>
    public static bool Seen(WorldState s, int x, int z, int bySide)
    {
        if (bySide == 0 && s.Uncovered.Length != 0) return s.Uncovered[(z >> 9 & 127) * Terrain.Size + (x >> 9 & 127)];
        foreach (var u in Orders.Units(s, bySide))
            if (Far(u.X, u.Z, x, z) <= Sight(u.Type) * Square) return true;
        foreach (var b in Structures.Of(s, bySide))
            if (Far(b.X, b.Z, x, z) <= Sight(b.Kind) * Square) return true;
        return false;
    }

    /// <summary>A rocket turret's shot at what flies: the nearest aircraft of the other side within reach of a place takes this
    /// much - a carryall of its own or one that came for a job (Ferry.Wing.Hp), an ornithopter (Raid), at once (Trail draws the shot). The
    /// player's side: only one over ground he has uncovered. False: none is there. (A trooper and a launcher pick an
    /// aircraft as any target, by its worth: Orders.Best.)</summary>
    public static bool HitAir(WorldState s, int side, int x, int z, int reach, int damage)
    {
        int Away((object Craft, int X, int Z, int Worth) a) => Math.Max(Math.Abs(a.X - x), Math.Abs(a.Z - z));
        var near = Aircraft(s, side).Where(a => Away(a) <= reach && (side != 0 || Seen(s, a.X, a.Z, 0))).OrderBy(Away).ToList();
        if (near.Count == 0) return false;
        Trail(s, x, z, near[0].Craft, Flight.TurretRocket, side);
        HurtAir(near[0].Craft, damage);
        return true;
    }

    /// <summary>The other side's aircraft as targets: each one, where it is, and its worth - the table's priorityTarget +
    /// priorityBuild, a carryall's 16 + 20 and an ornithopter's 30 + 75.</summary>
    public static IEnumerable<(object Craft, int X, int Z, int Worth)> Aircraft(WorldState s, int side)
    {
        static int On(double v) => (int)Math.Clamp(v, 0, 65535);
        foreach (var w in s.Wings.Concat(s.Visitors)) if (w.Owner != side && w.Hp > 0) yield return (w, On(w.X), On(w.Z), 16 + 20);
        foreach (var f in s.Flappers) if (f.Owner != side && f.Hp > 0) yield return (f, On(f.X), On(f.Z), 30 + 75);
    }

    /// <summary>Where an aircraft is now. Null: it is gone.</summary>
    public static (int X, int Z)? Where(WorldState s, object craft) => craft switch
    {
        Ferry.Wing w when w.Hp > 0 && (s.Wings.Contains(w) || s.Visitors.Contains(w)) => ((int)Math.Clamp(w.X, 0, 65535), (int)Math.Clamp(w.Z, 0, 65535)),
        Raid.Flapper f when f.Hp > 0 && s.Flappers.Contains(f) => ((int)Math.Clamp(f.X, 0, 65535), (int)Math.Clamp(f.Z, 0, 65535)),
        _ => null,
    };

    /// <summary>An aircraft takes this much off its hit points; at none it is lost at its next pass (Ferry.Lost, Raid.Pass).</summary>
    public static void HurtAir(object craft, int damage)
    {
        if (craft is Ferry.Wing w) w.Hp -= damage; else if (craft is Raid.Flapper f) f.Hp -= damage;
    }

    public sealed class Shot
    {
        public double X, Z, DestX, DestZ, Speed, Fuse;
        public int Damage, Owner;
        public Flight Flight;
        public bool FromTurret;
        public Entity? By;                        // the unit that fired it (a turret's: none)
        public (int, int) Was;                    // the square it was on last pass
        public Entity? E;                         // its picture this pass (Show)
        public object? Craft;                     // a picture only: the aircraft it flies up to (Trail)
        public double Y, Top;                     // ... its height, and the aircraft's when last there
    }

    /// <summary>THE PICTURE of a shot fired at an aircraft: a rocket from (x, z) that flies to where the aircraft is, climbing to
    /// its height, and ends there in a small blast - where the aircraft was, if that is gone. It is there in the passes its
    /// speed needs for the way at the start, however the aircraft flies meanwhile (Shot.Fuse: the passes left). It hurts nothing
    /// and changes nothing: the hit itself was taken when the shot was fired (HurtAir). Its record takes the last free slot,
    /// as a blast's does (Picture).</summary>
    internal static void Trail(WorldState s, int x, int z, object craft, Flight flight, int owner)
    {
        if (Where(s, craft) is not var (tx, tz)) return;
        s.Shots.Add(new Shot { X = x, Z = z, DestX = tx, DestZ = tz, Speed = Speed(flight), Flight = flight, Owner = owner, Craft = craft, Y = s.Ground.Height((ushort)x, (ushort)z) + High, Top = HeightOf(craft), Fuse = Math.Max(1, Math.Ceiling(Math.Sqrt(Math.Pow(tx - x, 2) + Math.Pow(tz - z, 2)) / Speed(flight))), Damage = 20, Was = (x >> 9, z >> 9) });
    }
    static double HeightOf(object craft) => craft is Ferry.Wing w ? w.Y : craft is Raid.Flapper f ? f.Y : 0;

    /// <summary>One pass of such a picture. False: it is over.</summary>
    static bool Follow(WorldState s, Shot q, int ticks)
    {
        if (Where(s, q.Craft!) is var (ax, az)) (q.DestX, q.DestZ, q.Top) = (ax, az, HeightOf(q.Craft!));
        if (q.Fuse <= ticks) { Picture(s, (int)q.DestX, (int)q.DestZ, 0x61, (int)q.Top); return false; }
        var share = ticks / q.Fuse;                                          // of what is left of the way, this pass
        q.X += (q.DestX - q.X) * share; q.Z += (q.DestZ - q.Z) * share; q.Y += (q.Top - q.Y) * share;
        q.Fuse -= ticks;
        Show(s, q);
        return true;
    }

    /// <summary>A shot leaves (x, z) for (tx, tz). A trooper's past two squares is a small rocket with a quarter less in it.</summary>
    public static void Fire(WorldState s, int x, int z, int tx, int tz, int damage, Flight flight, int owner, Entity? by, bool fromTurret = false)
    {
        Uncover(s, x, z, 2);
        var far = Far(x, z, tx, tz);
        if (by is not null && by.W(4) == ExtraKinds.BazookaMan && far > 2 * Square) (flight, damage) = (Flight.MiniRocket, damage - damage / 4);
        double dx = tx, dz = tz;
        if (flight == Flight.Rocket)                                         // off its mark
        {
            var most = s.ShotDice.Next(16) != 0 ? far / Square + 8 : s.ShotDice.Next(256) + 8;
            var by2 = s.ShotDice.Next(256);
            while (by2 > most) by2 /= 2;
            var turn = s.ShotDice.Next(256) * Math.PI / 128;
            dx += Math.Sin(turn) * by2 * 16 * 2; dz += Math.Cos(turn) * by2 * 16 * 2;
        }
        s.Shots.Add(new Shot { X = x, Z = z, DestX = Math.Clamp(dx, 0, 65535), DestZ = Math.Clamp(dz, 0, 65535), Speed = Speed(flight), Fuse = Fuse(flight) * PassesAMtick,
            Damage = damage, Owner = owner, Flight = flight, By = by, FromTurret = fromTurret, Was = (x >> 9, z >> 9) });
    }

    /// <summary>A Death Hand leaves a palace (Palace). It uncovers nothing.</summary>
    internal static void Launch(WorldState s, int x, int z, int tx, int tz, int owner) =>
        s.Shots.Add(new Shot { X = x, Z = z, DestX = tx, DestZ = tz, Speed = Speed(Flight.DeathHand), Fuse = Fuse(Flight.DeathHand) * PassesAMtick, Damage = 200, Owner = owner, Flight = Flight.DeathHand, Was = (x >> 9, z >> 9) });

    /// <summary>Where a Death Hand's 17 blasts are, from where it lands, in Dune II's units (unit.c Unit_Move): the middle, eight
    /// a square off and eight two squares off.</summary>
    static readonly (int X, int Z)[] Hand = [(0, 0), (0, -256), (200, -200), (256, 0), (200, 200), (0, 256), (-200, 200), (-256, 0), (-200, -200),
        (0, -512), (400, -400), (512, 0), (400, 400), (0, 512), (-400, 400), (-512, 0), (-400, -400)];
    static void DeathHand(WorldState s, int x, int z, Shot q)
    {
        foreach (var (dx, dz) in Hand)
            if ((uint)(x + 2 * dx) <= 0xFFFF && (uint)(z + 2 * dz) <= 0xFFFF) Explode(s, x + 2 * dx, z + 2 * dz, q.Damage, q.Owner, null, reach: 32, blast: BigBlast, dents: true);
    }

    /// <summary>Once a pass in the command game: every shot flown, and gone off where it ends.</summary>
    public static void Pass(WorldState s, int ticks)
    {
        var sand = s.Planet?.Faces[s.Planet.Current].Sand;
        if (s.Wrecks.Count > 0)
        {
            var wrecks = s.Wrecks.ToArray();
            s.Wrecks.Clear();
            foreach (var w in wrecks) Wrecked(s, w.Type, w.X, w.Z, w.Load, w.Side, w.House);
        }
        if (s.Survivors.Count > 0) Survivors(s, ticks);
        for (var i = s.Shots.Count - 1; i >= 0; i--)
        {
            var q = s.Shots[i];
            if (q.Craft is not null)                                         // the picture of a shot at an aircraft
            {
                if (Follow(s, q, ticks)) continue;
                if (q.E is { Alive: true } shown) { s.FerryHeld.Remove(shown); shown.B[0] = 0; }
                s.Shots.RemoveAt(i);
                continue;
            }
            double left = Math.Sqrt(Math.Pow(q.DestX - q.X, 2) + Math.Pow(q.DestZ - q.Z, 2)), step = q.Speed * ticks;
            q.Fuse -= ticks;
            var there = left <= step;
            if (there) (q.X, q.Z) = (q.DestX, q.DestZ);
            else { q.X += (q.DestX - q.X) / left * step; q.Z += (q.DestZ - q.Z) / left * step; }
            var on = ((int)q.X >> 9, (int)q.Z >> 9);
            var burst = there && q.Fuse <= 0;
            if (!burst && q.Flight == Flight.Bullet && on != q.Was)          // a bullet entering a built square, or mountain with mountain all round it (unit.c Unit_Move)
                burst = sand is not null && sand.MountainAllRound(on.Item1, on.Item2)
                        || s.Structures.Any(b => b.Covers(on.Item1, on.Item2) && !(q.FromTurret && b.Side == q.Owner));
            q.Was = on;
            if (!burst) { Show(s, q); continue; }
            if (q.E is { Alive: true } e) { s.FerryHeld.Remove(e); e.B[0] = 0; }
            s.Shots.RemoveAt(i);
            if (q.Flight == Flight.DeathHand) DeathHand(s, (int)q.X, (int)q.Z, q);
            else Explode(s, (int)q.X, (int)q.Z, q.Damage, q.Owner, q.By, blast: q.Flight switch { Flight.Rocket or Flight.TurretRocket => 0x62, Flight.MiniRocket => 0x61, _ => q.Damage < 20 ? 0 : ShellBlast }, dents: Dents(q.Flight, q.Damage));
        }
    }

    /// <summary>A unit destroyed by what it took (not one a worm swallowed), Dune II's: a harvester's load is spilt round it
    /// as spice (unit.c Unit_Damage); a vehicle goes off (UNIT.EMC's Die for the table's explodeOnDeath: every vehicle,
    /// not the men) - a blast that marks the ground, with the full hit points of its kind as what it takes off
    /// (script/unit.c Script_Unit_ExplosionSingle), and one time in four, a harvester one in two, leaves a soldier of its side
    /// behind. No picture of ours: the unit's own end is drawn already.</summary>
    static void Wrecked(WorldState s, int type, int x, int z, int load, int side, int house)
    {
        if (type == ExtraKinds.Harvester) Spice.Spill(s, x >> 9, z >> 9, load / 32);
        if (!GoesOff(type)) return;
        Explode(s, x, z, Structures.Unit(type).HitPoints, side, null, dents: true);
        // a soldier of its side may be left where it stood (Script_Unit_RandomSoldier: the table's spawnChance of 256)
        if (s.ShotDice.Next(256) < (type == ExtraKinds.Harvester ? 128 : 64)) s.Survivors.Add((x >> 9, z >> 9, side, house, SurvivorWaits));
    }

    /// <summary>The soldier a wreck leaves stands up once its square is free - the wreck itself holds it a few passes; a
    /// square still held after SurvivorWaits passes leaves none.</summary>
    const int SurvivorWaits = 100;
    static void Survivors(WorldState s, int ticks)
    {
        for (var i = s.Survivors.Count - 1; i >= 0; i--)
        {
            var (cx, cz, side, house, left) = s.Survivors[i];
            if (Squares.Free(s, cx, cz)) { s.Survivors.RemoveAt(i); Survivor(s, cx, cz, side, house); }
            else if (left <= ticks) s.Survivors.RemoveAt(i);
            else s.Survivors[i] = (cx, cz, side, house, left - ticks);
        }
    }
    static void Survivor(WorldState s, int cx, int cz, int side, int house)
    {
        int mx = Squares.Mid(cx), mz = Squares.Mid(cz);
        var rec = Spice.Record(ExtraKinds.Rifleman, mx, s.Ground.Height((ushort)mx, (ushort)mz), mz, Structures.Unit(ExtraKinds.Rifleman).HitPoints, fuel: 0x40, heading: 0);
        rec[0x0E] = Refinery.VehicleRounds;
        rec[0x0F] = (byte)(side << 7);
        if (house != 0) Houses.Put(rec, 0, ExtraKinds.Rifleman, house);
        StartState.StoreRecord(s.Grid, s.Overflow, rec);
        Squares.Changed(s);
        Orders.Give(s, ExtraKinds.Rifleman, mx, mz, side, side == 0 ? Orders.Kind.Guard : Orders.Kind.Hunt, mx, mz);
    }
    public static bool GoesOff(int type) => type is ExtraKinds.Harvester or ExtraKinds.Bruiser or ExtraKinds.Lobber or ExtraKinds.Mauler or ExtraKinds.Rocketeer
        or ExtraKinds.Runner or ExtraKinds.Tripod or ExtraKinds.Builder;

    /// <summary>A shot's blast is one of the two that mark the ground (unit.c Unit_Move: the shot's own blast number plus a
    /// twentieth of what it takes off, its low two bits; 2 and 3 are the large ones, table/explosion.c). A launcher's and a
    /// rocket turret's start at 3, a trooper's and an ornithopter's at 2, a shell's at 0: so a shell of 40 to 79 does.</summary>
    public static bool Dents(Flight f, int damage) =>
        ((f switch { Flight.Rocket or Flight.TurretRocket => 3, Flight.MiniRocket => 2, _ => 0 }) + damage / 20 & 3) >= 2;

    /// <summary>Hunter's own blasts, as pictures: a tank shell's ($65) and the big ground blast ($66).</summary>
    public const int ShellBlast = 0x65, BigBlast = 0x66;

    /// <summary>A blast's picture at a place: one of Hunter's own blast records ($61 to $66), which ends by itself, with the bit
    /// that lets nothing touch it (21) - Hunter's blasts hurt what they touch, and the hurt here is Explode's alone. It takes
    /// the LAST free slot, not the first: the first would move every later record to another slot, and with the order the
    /// records are stepped in the game's course (mission eight ended 16000 passes earlier).</summary>
    internal static void Picture(WorldState s, int x, int z, int type, int? y = null)
    {
        if (type == 0) return;
        if (Last(s, x, y ?? s.Ground.Height((ushort)x, (ushort)z) + 20, z, type) is { } e) e.SetL(6, e.Flags | 1 << 21);
    }

    /// <summary>A record made in the last free slot. Null: there is none, or the player's own slot is the free one.</summary>
    static Entity? Last(WorldState s, int x, int y, int z, int type)
    {
        if (s.Players == 1 && !s.Entities.All[0].Alive) return null;
        var all = s.Entities.All;
        var slot = Array.FindLastIndex(all, s.Entities.Spawnable - 1, s.Entities.Spawnable - s.Players, e => !e.Alive);
        if (slot < 0) return null;
        StartState.Construct(s, slot, x, y, z, type, 0, 0);
        return all[slot];
    }

    /// <summary>A shot goes off at (x, z) (Map_MakeExplosion). reach: the units it reaches, in sixteenths of a square. blast: the
    /// blast drawn there, 0 none. dents: it marks the ground, and so takes a level of spice off its square - on ground the
    /// player has uncovered only (explosion.c Explosion_Func_TileDamage).</summary>
    public static void Explode(WorldState s, int x, int z, int damage, int owner, Entity? by, int reach = 16, int blast = 0, bool dents = false)
    {
        if (damage <= 0) return;
        Picture(s, x, z, blast);
        if (dents && Seen(s, x, z, 0)) Spice.Take(s, x >> 9, z >> 9);
        foreach (var u in Orders.Units(s))
        {
            var d = Far(u.X, u.Z, x, z) / 2 >> 4;                            // sixteenths of a Dune II square
            if (d >= reach) continue;
            var takes = damage >> (d >> 2);
            if (takes <= 0) continue;
            Orders.Hurt(s, u, takes);
            Orders.Struck(s, u, by);
        }
        if (s.Planet?.Worm is { Gone: false } w && Far(w.X, w.Z, x, z) / 2 >> 4 is var wd && wd < reach) w.Hurt(damage >> (wd >> 2));
        if (s.Structures.FirstOrDefault(b => b.Covers(x >> 9, z >> 9)) is not { } hit) return;
        if (hit.Kind != Structures.Kind.Wall) { Structures.UnderAttack(s, hit); Structures.Hurt(s, hit, damage); }
        else if (damage >= 50 || s.ShotDice.Next(256) <= damage * 256 / 50) Structures.Hurt(s, hit, 10000);
    }

    public const int High = 70;                                               // a shot flies this far over the ground

    /// <summary>The shot's picture, as the flapper's (Raid.Show): a record of one of Hunter's own shot types with no kind
    /// word, put where the shot is each pass and held out of the game's own movement (WorldState.FerryHeld), so nothing of
    /// Hunter's flies it or lands it - a tracer for the small guns, the 80mm shell for the tanks' and the turret's, the
    /// bazooka shell for a trooper's rocket, the air to surface missile for a launcher's and a rocket turret's, and the same
    /// missile drawn big for a Death Hand (ExtraKinds.DeathHand).</summary>
    static void Show(WorldState s, Shot q)
    {
        var type = q.Craft is not null ? q.Flight == Flight.MiniRocket ? ExtraKinds.AirShell : ExtraKinds.AirRocket : q.Flight switch { Flight.DeathHand => ExtraKinds.DeathHand, Flight.Rocket or Flight.TurretRocket => 0x58, Flight.MiniRocket => 0x53, _ => q.Damage < 20 ? 0x5F : 0x59 };
        int x = (int)Math.Round(q.X), z = (int)Math.Round(q.Z), ground = s.Ground.Height((ushort)x, (ushort)z), y = q.Craft is null ? ground + High : (int)Math.Round(q.Y);
        if (q.E is not { Alive: true } || q.E.W(4) != type || q.E.W(2) != 0)
            q.E = q.Craft is not null ? Last(s, x, y, z, type) : s.Players == 1 && !s.Entities.All[0].Alive ? null : StartState.SpawnInFreeSlot(s, x, y, z, type, 0, 0);
        if (q.E is not { } e) return;
        e.SetW(0x50, e.W(0x4A)); e.SetW(0x52, e.W(0x4C)); e.SetW(0x54, e.W(0x4E));   // where it was first: the in-between pictures read the step
        e.SetW(0x4A, x); e.SetW(0x4C, y); e.SetW(0x4E, z);
        e.SetW(0x76, 0);
        e.B[0x1E] = 0;
        var heading = (ushort)((int)Math.Round(Math.Atan2(q.DestX - q.X, q.DestZ - q.Z) * 32768 / Math.PI) & 0xFFFF);
        e.SetW(0x7E, heading); e.HeadingFine = heading;
        e.B[0x7C] = 0;
        e.SetW(0x74, ground);
        e.SetW(0x3E, 1);
        e.SetL(6, e.Flags | 1 << 21);
        s.FerryHeld.Add(e);
    }
}
