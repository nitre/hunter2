namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (picked by the harvester only; the spice just counted for now): the sand
/// face's harvest. Planting is the face's own (Plant, from its seed, at Planet.Build): fields of spice flowers
/// (ExtraKinds.SpiceFlower) on open sand, never on rock, and one empty harvester (ExtraKinds.Harvester) parked on the
/// sand nearest the edge the played world joins. Driving the harvester into a spice flower takes it (Touch): the flower
/// is gone, that harvester's own load (Entity.Load) goes up one, the line says so. Nothing else picks them - on foot, in any other vehicle, a
/// shot: it goes through them as through any flower. Selling it, the HQ and the rest of Dune II's economy are later
/// (docs/extras.md, DUNE II EXTRAS).</summary>
public static class Spice
{
    /// <summary>Fields a face, flowers a field (first picks, to tune), and how far a field's flowers lie from its middle.</summary>
    public const int Fields = 10, PerField = 14, Spread = 1400;
    /// <summary>A mission's field: Dune II's circle, in squares.</summary>
    public const int CircleRadius = 5;

    /// <summary>The sand face's harvest records: the spice fields and the harvester (16-byte map records, as Fill's).</summary>
    public static List<byte[]> Plant(SandZone zone, Ground ground, int seed, int edgeToWorld, byte[] main, bool duel = false)
    {
        var recs = new List<byte[]>();
        var rng = new Random(seed ^ 0x5B1CE);
        var placed = new List<(int X, int Z)>();
        bool Free(int x, int z, int gap) => placed.All(p => Math.Max(Math.Abs(p.X - x), Math.Abs(p.Z - z)) >= gap);
        bool Open(int x, int z) => (uint)x < Faces.Width && (uint)z < Faces.Width && zone.IsSand(x, z)
                                   && zone.IsSand(x + 512, z) && zone.IsSand(x - 512, z) && zone.IsSand(x, z + 512) && zone.IsSand(x, z - 512);

        if (duel) { PlantTwo(); return recs; }
        foreach (var (rec, x, z) in ByTheStart(zone, ground, main)) { recs.Add(rec); placed.Add((x, z)); }
        // the harvester: by the start (Refinery: its loads go to the refinery there) - on rock clear of the others when there
        // is room (the start's rock is often one map cell), else on the nearest open sand, where the worm leaves it alone
        // while it stands empty (Planet.WormPass: no shake). Till 2026-12-07 it stood by the edge the played world joins -
        // NearEdge, the last fallback
        Harvester(ShaiHulud.StartSpot(zone));
        for (int f = 0, tries = 0; f < Fields && tries < 4000; tries++)
        {
            int cx = rng.Next(4096, Faces.Width - 4096), cz = rng.Next(4096, Faces.Width - 4096);
            if (!Open(cx, cz) || !Free(cx, cz, 6 * 512)) continue;
            f++;
            Sown(cx, cz);
        }
        return recs;

        // A MISSION'S FIELD, Dune II's (map.c Map_FillCircleWithSpice, radius 5): spice on every sand square nearer the
        // middle than CircleRadius - its distance the longer of the two ways plus half the shorter (tile.c
        // Tile_GetDistance) - and on half the squares at just that distance. Planted as records, each laid on its square
        // as a level (Laid)
        void Circle(int cx, int cz)
        {
            for (var dr = -CircleRadius; dr <= CircleRadius; dr++)
                for (var dc = -CircleRadius; dc <= CircleRadius; dc++)
                {
                    var far = Math.Max(Math.Abs(dc), Math.Abs(dr)) + Math.Min(Math.Abs(dc), Math.Abs(dr)) / 2;
                    if (far > CircleRadius || far == CircleRadius && rng.Next(2) == 0) continue;
                    int x = ((cx >> 9) + dc) * 512 + 256 + rng.Next(-90, 91), z = ((cz >> 9) + dr) * 512 + 256 + rng.Next(-90, 91);
                    if ((uint)x >= Faces.Width || (uint)z >= Faces.Width || !zone.IsSand(x, z) || !Free(x, z, 300)) continue;
                    recs.Add(Record(ExtraKinds.SpiceFlower, x, ground.Height((ushort)x, (ushort)z), z, energy: 2, fuel: 0, heading: 0));
                    placed.Add((x, z));
                }
        }

        void Sown(int cx, int cz)
        {
            for (int k = 0, misses = 0; k < PerField && misses < 60;)
            {
                int x = cx + rng.Next(-Spread, Spread + 1), z = cz + rng.Next(-Spread, Spread + 1);
                if (!zone.IsSand(x, z) || !Free(x, z, 300)) { misses++; continue; }
                recs.Add(Record(ExtraKinds.SpiceFlower, x, ground.Height((ushort)x, (ushort)z), z, energy: 2, fuel: 0, heading: 0));
                placed.Add((x, z));
                k++;
            }
        }

        void Harvester((int X, int Z) start)
        {
            var (hx, hz) = NearStartRock(zone, start, (x, z) => Free(x, z, 420));
            if (hx < 0) (hx, hz) = NearStart(zone, start, Open);
            if (hx < 0) (hx, hz) = NearEdge(edgeToWorld, Open);
            if (hx < 0) return;
            recs.Add(Record(ExtraKinds.Harvester, hx, ground.Height((ushort)hx, (ushort)hz), hz, energy: 40, fuel: 0x0C, heading: 0));
            placed.Add((hx, hz));
        }

        // TWO PLAYERS: a base each, then the fields in pairs - one nearer the first base, one as far from the second
        void PlantTwo()
        {
            var bases = new[] { ShaiHulud.Base(zone, 0, true), ShaiHulud.Base(zone, 1, true) };
            for (var n = 0; n < bases.Length; n++)
                foreach (var (rec, x, z) in ByTheStart(zone, ground, main, bases[n], zone.OnPlateau ? Structures.Table[Structures.Kind.Refinery].HitPoints : Refinery.DuelEnergy))
                {
                    if (zone.OnPlateau) rec[0x0F] = (byte)(n << 7);                // the command game: whose it is (Entity.Side)
                    recs.Add(rec); placed.Add((x, z));
                }
            var park = (from r in Enumerable.Range(1, 12) from o in new[] { (X: 0, Z: -r * 256), (X: r * 256, Z: 0), (X: -r * 256, Z: 0) }   // the same place by each base: the nearest that is dry and free at both
                        where bases.All(b => (zone.OnPlateau ? zone.IsRock(b.X + o.X, b.Z + o.Z) : zone.At(b.X + o.X, b.Z + o.Z) != 0) && Free(b.X + o.X, b.Z + o.Z, 420)) select o).FirstOrDefault();
            for (var n = 0; n < bases.Length; n++)
            {
                int x = bases[n].X + park.X, z = bases[n].Z + park.Z;
                var rec = Record(ExtraKinds.Harvester, x, ground.Height((ushort)x, (ushort)z), z, energy: 40, fuel: 0x0C, heading: 0);
                if (zone.OnPlateau) rec[0x0F] = (byte)(n << 7);
                recs.Add(rec);
                placed.Add((x, z));
            }
            int Away(int x, int z, int n) => Math.Max(Math.Abs(x - bases[n].X), Math.Abs(z - bases[n].Z));
            (int X, int Z)? Spot(int n, int away)                               // open sand nearer base n; away: that far from it, give or take a cell
            {
                for (var t = 0; t < 2000; t++)
                {
                    int x = rng.Next(4096, Faces.Width - 4096), z = rng.Next(4096, Faces.Width - 4096);
                    if (Open(x, z) && Free(x, z, 6 * 512) && Away(x, z, n) < Away(x, z, 1 - n) && (away < 0 || Math.Abs(Away(x, z, n) - away) <= 512)) return (x, z);
                }
                return null;
            }
            // A MISSION: a field beside each base first - the open sand nearest it (Dune II's scenarios: spice within 3 squares
            // of a building of the computer's in all 66, within 9 of the player's)
            if (zone.Mission)
                foreach (var b in bases)
                    if (NearStart(zone, b, Open) is (>= 0, _) near) Circle(near.X, near.Z);
            // the command game: Dune II's missions have 15 spice fields each (research/dune2/README.md) - seven pairs and one
            // (a mission: six pairs and one, with the two by the bases)
            var pairs = zone.Mission ? 6 : zone.OnPlateau ? 7 : Fields / 2;
            void Field(int cx, int cz) { if (zone.Mission) Circle(cx, cz); else Sown(cx, cz); }
            for (int f = 0, tries = 0; f < pairs && tries < 100; tries++)
            {
                if (Spot(0, -1) is not var (ax, az)) break;
                if (Spot(1, Away(ax, az, 0)) is not var (bx, bz)) continue;
                f++;
                Field(ax, az);
                Field(bx, bz);
            }
            for (var t = 0; zone.OnPlateau && t < 4000; t++)                    // the fifteenth: as far from the one base as the other
            {
                int x = rng.Next(4096, Faces.Width - 4096), z = rng.Next(4096, Faces.Width - 4096);
                if (!Open(x, z) || !Free(x, z, 6 * 512) || Math.Abs(Away(x, z, 0) - Away(x, z, 1)) > 2048) continue;
                Field(x, z);
                break;
            }
        }
    }

    /// <summary>What stands by the Shai Hulud start, with each one's place: the runner, the refinery, the flapper (a new sand
    /// face's, Plant; and a save's from before they were there, Planet.Restore).</summary>
    public static List<(byte[] Rec, int X, int Z)> ByTheStart(SandZone zone, Ground ground, byte[] main, (int X, int Z)? start = null, int refineryEnergy = 100)
    {
        // OUR OWN runner: parked on the rock beside the Shai Hulud start (ShaiHulud.StartSpot), a short walk east of him
        var (sx, sz) = start ?? ShaiHulud.StartSpot(zone);
        // THE REFINERY (Refinery): a stores building north of him, its door to the south as he walks up to it
        var (fx, fz) = (sx, sz + Refinery.North);
        // and OUR OWN flapper, the same way west of him
        return
        [
            (Record(ExtraKinds.Runner, sx + 200, ground.Height((ushort)(sx + 200), (ushort)sz), sz, energy: 15, fuel: 0x0C, heading: 0), sx + 200, sz),
            (Record(Refinery.StoreType, fx, ground.Height((ushort)fx, (ushort)fz), fz, refineryEnergy, fuel: 0, heading: 0, main), fx, fz),
            (Record(ExtraKinds.Flapper, sx - 260, ground.Height((ushort)(sx - 260), (ushort)sz), sz, energy: 15, fuel: 0x0C, heading: 0), sx - 260, sz),
        ];
    }

    /// <summary>The open sand point nearest the Shai Hulud start, searched outward in square rings of map cells (to 40); (-1, -1) none.</summary>
    static (int X, int Z) NearStart(SandZone zone, (int X, int Z) start, Func<int, int, bool> open)
    {
        const int step = 512;
        var (sx, sz) = start;
        int cx = sx / step * step, cz = sz / step * step;
        for (var ring = 2; ring <= 40; ring++)
            for (var a = -ring; a <= ring; a++)
                foreach (var (dx, dz) in new[] { (a, -ring), (a, ring), (-ring, a), (ring, a) })
                {
                    int x = cx + dx * step, z = cz + dz * step;
                    if (open(x, z)) return (x + step / 2, z + step / 2);
                }
        return (-1, -1);
    }

    /// <summary>A rock point near the Shai Hulud start that free allows (clear of what is placed), its neighbours 128 each way
    /// rock too, searched outward in square rings 128 apart (to 3000 out); (-1, -1) none.</summary>
    static (int X, int Z) NearStartRock(SandZone zone, (int X, int Z) start, Func<int, int, bool> free)
    {
        const int step = 128;
        var (sx, sz) = start;
        bool Rock(int x, int z) => zone.IsRock(x, z) && zone.IsRock(x + step, z) && zone.IsRock(x - step, z) && zone.IsRock(x, z + step) && zone.IsRock(x, z - step);
        for (var ring = 1; ring <= 3000 / step; ring++)
            for (var a = -ring; a <= ring; a++)
                foreach (var (dx, dz) in new[] { (a, -ring), (a, ring), (-ring, a), (ring, a) })
                {
                    int x = sx + dx * step, z = sz + dz * step;
                    if (Rock(x, z) && free(x, z) && Math.Max(Math.Abs(x - sx), Math.Abs(z - sz)) >= 300) return (x, z);
                }
        return (-1, -1);
    }

    /// <summary>The open sand point nearest the middle of an edge (0 west x = 0, 1 east x = max, 2 north z = 0, 3 south
    /// z = max), searched inward in rings; (-1, -1) none.</summary>
    static (int X, int Z) NearEdge(int edge, Func<int, int, bool> open)
    {
        const int step = 512, mid = Faces.Width / 2;
        for (var depth = 2 * step; depth < Faces.Width / 2; depth += step)
            for (var side = 0; side < Faces.Width / 2; side += step)
                foreach (var along in new[] { mid + side, mid - side })
                {
                    var (x, z) = edge switch
                    {
                        0 => (depth, along), 1 => (Faces.Width - depth, along),
                        2 => (along, depth), _ => (along, Faces.Width - depth),
                    };
                    if (open(x, z)) return (x + step / 2, z + step / 2);              // the cell's middle
                }
        return (-1, -1);
    }

    /// <summary>The edge of the sand face the played world joins (NearEdge's numbering).</summary>
    public static int EdgeTo(int face, int other)
    {
        const int mid = Faces.Width / 2;
        var tries = new (int X, int Z)[] { (-1, mid), (Faces.Width, mid), (mid, -1), (mid, Faces.Width) };
        for (var e = 0; e < 4; e++) if (Faces.Cross(face, tries[e].X, tries[e].Z).Face == other) return e;
        return 0;
    }

    /// <summary>A map record of an extra type (16 bytes, as Fill.Add writes one; +$0D the fuel's high byte).</summary>
    public static byte[] Record(int type, int x, int y, int z, int energy, int fuel, int heading, byte[]? main = null)
    {
        var rec = new byte[16];
        (rec[0], rec[1]) = ExtraKinds.RecordKind(type);
        if (!ExtraKinds.Is(type))                                            // one of the game's own types: its class from the program's table
            for (var cls = 0; cls <= 11; cls++)
            {
                var off = type - ExtraKinds.TypeBase(main!, cls);
                if (off is >= 0 and < 256) (rec[0], rec[1]) = ((byte)off, (byte)cls);
            }
        rec[4] = (byte)(energy >> 8); rec[5] = (byte)energy;
        rec[6] = (byte)(x >> 8); rec[7] = (byte)x;
        rec[8] = (byte)(y >> 8); rec[9] = (byte)y;
        rec[10] = (byte)(z >> 8); rec[11] = (byte)z;
        rec[12] = (byte)heading;
        rec[13] = (byte)fuel;
        return rec;
    }

    /// <summary>THE COMMAND GAME: spice is no thing but an amount on a square, Dune II's three levels (map.c
    /// Map_ChangeSpiceAmount): 0 bare, Thin, Thick. This is what lies on one.</summary>
    public const int Thin = 1, Thick = 2;
    public static int On(WorldState s, int cx, int cz) => (uint)cx < Terrain.Size && (uint)cz < Terrain.Size ? s.SpiceOn[cz * Terrain.Size + cx] : 0;

    /// <summary>A level more on a square, Thick at the most; a level less.</summary>
    static void Add(WorldState s, int cx, int cz) { if (On(s, cx, cz) < Thick && s.SpiceOn[cz * Terrain.Size + cx]++ == 0) Squares.Changed(s); }
    public static void Take(WorldState s, int cx, int cz) { if (On(s, cx, cz) > 0 && --s.SpiceOn[cz * Terrain.Size + cx] == 0) Squares.Changed(s); }   // (bare or not is the ground's kind for a unit's speed)

    /// <summary>A turn of a harvester's work on the square it stands on, Dune II's (script/unit.c Script_Unit_Harvest): it
    /// gains one or nothing, as likely, and one turn in 32 the square loses a level and the work there ends - 16 a level
    /// on the average. A full one takes no turn, so the level it filled up on mostly stays. The new load, and whether it
    /// works on here.</summary>
    public static (int Load, bool More) Harvest(WorldState s, int cx, int cz, int load, int capacity)
    {
        if (load >= capacity || On(s, cx, cz) == 0) return (load, false);
        load += s.HarvestDice.Next(256) & 1;
        if ((s.HarvestDice.Next(256) & 0x1F) != 0) return (load, true);
        Take(s, cx, cz);
        return (load, false);
    }

    /// <summary>Spice laid round a square, Dune II's (map.c Map_FillCircleWithSpice): a level on every bare sand square
    /// nearer than radius - the longer of the two ways plus half the shorter - and on half of those just at it; a square
    /// with thin spice is passed over; then a level more on the middle. Radius 0: nothing.</summary>
    public static void Spill(WorldState s, int cx, int cz, int radius)
    {
        if (radius <= 0 || s.Planet?.Faces[s.Planet.Current].Sand is not { } zone) return;
        bool Takes(int x, int z) => (uint)x < Terrain.Size && (uint)z < Terrain.Size && zone.Kind[z * Terrain.Size + x] is SandZone.Sand or SandZone.Dune && !s.Structures.Any(b => b.Covers(x, z));
        for (var dz = -radius; dz <= radius; dz++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                int ax = Math.Abs(dx), az = Math.Abs(dz), far = Math.Max(ax, az) + Math.Min(ax, az) / 2;
                if (far > radius || far == radius && (s.HarvestDice.Next(256) & 1) == 0) continue;
                if (On(s, cx + dx, cz + dz) == Thin || !Takes(cx + dx, cz + dz)) continue;
                Add(s, cx + dx, cz + dz);
            }
        if (Takes(cx, cz)) Add(s, cx, cz);
    }

    /// <summary>A turn of the work comes every 25 game ticks (UNIT.EMC's harvest loop: the turn, a wait of 5 and a wait of
    /// 10, a script step every 5 ticks): TurnPasses / TurnOf passes, 20.8.</summary>
    public const int TurnPasses = 25 * Structures.TickPasses, TurnOf = 30;

    /// <summary>The command game: a planted record that is spice is laid on its square as a level of it, and is no record.</summary>
    internal static bool Laid(WorldState s, byte[] rec)
    {
        if (!s.Commander || (rec[0], rec[1]) != ExtraKinds.RecordKind(ExtraKinds.SpiceFlower)) return false;
        Add(s, rec[6] >> 1, rec[10] >> 1);
        return true;
    }

    /// <summary>The middles of the squares with spice, one with two levels twice.</summary>
    public static IEnumerable<(int X, int Z)> Levels(WorldState s)
    {
        for (var i = 0; i < s.SpiceOn.Length; i++)
            for (var k = 0; k < s.SpiceOn[i]; k++) yield return (Squares.Mid(i % Terrain.Size), Squares.Mid(i / Terrain.Size));
    }

    /// <summary>Dune II's search for spice round a square (map.c Map_SearchSpice): radius squares each way, and by the longer way
    /// plus half the shorter one more at the most. Thick spice under ThickWithin squares off comes before thin; thick spice
    /// further off is not looked at. Never a square something stands on, the searcher's own among them. Of several as near
    /// the last, the rows gone through north to south and each west to east. skip: middles left out.</summary>
    public static (int X, int Z)? Search(WorldState s, int cx, int cz, int radius, IReadOnlySet<(int, int)>? skip = null)
    {
        (int X, int Z)? thin = null, thick = null;
        int thinAt = radius + 1, thickAt = radius + 1;
        for (var z = cz + radius; z >= cz - radius; z--)
            for (var x = cx - radius; x <= cx + radius; x++)
            {
                var on = On(s, x, z);
                if (on == 0 || !Squares.Free(s, x, z)) continue;
                var at = (Squares.Mid(x), Squares.Mid(z));
                if (skip?.Contains(at) == true) continue;
                int dx = Math.Abs(x - cx), dz = Math.Abs(z - cz), far = Math.Max(dx, dz) + Math.Min(dx, dz) / 2;
                if (on == Thick && far < ThickWithin && far <= thickAt) (thick, thickAt) = (at, far);
                if (on == Thin && far <= thinAt) (thin, thinAt) = (at, far);
            }
        return thickAt <= radius ? thick : thin;
    }
    const int ThickWithin = 4;

    /// <summary>There is spice on a square nothing stands on, this many squares each way at the most.</summary>
    public static bool Near(WorldState s, int cx, int cz, int radius)
    {
        for (var z = cz - radius; z <= cz + radius; z++)
            for (var x = cx - radius; x <= cx + radius; x++)
                if (On(s, x, z) > 0 && Squares.Free(s, x, z)) return true;
        return false;
    }

    public static bool IsFlower(Entity e) => e.Alive && e.W(4) == ExtraKinds.SpiceFlower;

    /// <summary>A touch with a spice flower (Collisions.Respond, before anything else it does). A harvester takes it -
    /// the flower's record freed, no wreck; that harvester's Load + 1 and the line says so. Anything else: nothing, it goes
    /// through. True when the pair was a spice flower's (the touch is handled).</summary>
    public static bool Touch(WorldState s, Entity a, Entity b)
    {
        var (flower, other) = IsFlower(a) ? (a, b) : IsFlower(b) ? (b, a) : (null, null);
        if (flower is null) return false;
        if (other!.W(4) != ExtraKinds.Harvester) return true;                // through it, as through any flower
        var slot = Array.IndexOf(s.Entities.All, other);
        var order = s.Orders.GetValueOrDefault(other);                       // one working by itself: its owner's lines, and none for each specimen
        var who = slot < s.Players ? slot : order?.Owner ?? 0;               // the one driving it reads the lines
        if (other.Load >= Refinery.CapacityOf(s))                              // Refinery: a full harvester takes no more (said once for it, till it or another is told or takes)
        {
            if (s.SpiceFullTold != slot) { s.SpiceFullTold = slot; Refinery.Say(s, "The harvester is full", who); }
            return true;
        }
        s.SpiceFullTold = -1;
        flower.B[0] = 0;
        other.Load++;
        if (order is null) Refinery.Say(s, $"You have {other.Load} {Refinery.Stuff}", who);
        return true;
    }
}
