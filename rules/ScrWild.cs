namespace Hunter.Rules;

/// <summary>STUNTIN WILDLIFE: Hunter's own animals on the Stuntin' face. A herd of cows and warrens of rabbits stand in
/// the field the lap goes round, well off the road; a pair of gulls circles beside each of the track's jumps
/// (ScrRoad.Obstacles). None of them comes onto the road (Tick). The animals are the game's own records (Fill.Record) and live by their own behaviour; the gulls
/// are held on their circles as VultureGraves holds its vultures. The race cars pass through them (Collisions): the
/// original's physics knows nothing of them. Off - the default - the face has the car alone.</summary>
public static class ScrWild
{
    /// <summary>The setting (STUNTIN WILDLIFE), read when the face is built.</summary>
    public static bool On { get; set; }

    const int Keep = 1500;          // an animal's least distance from the road's middle line (the road is 576 wide)
    const int StartKeep = 4000;     // and from the start
    const int HerdOff = 4000;       // the herd's distance from the road
    const int Step = 512;           // the infield's sample grid
    const int Rise = 450;           // a gull's circle over the jump's top: just over a car's flight (it rises 250-380)
    const int PairGap = 0x180;      // the two circle centres, either side of the jump's middle along the road
    const int Side = 3000;          // the circles' distance off the road's middle line, beside the jump (a gull's loop is ~2000 across)
    const int Fence = 900;          // no animal nearer the road's middle line than this (the road is 576 wide)

    /// <summary>The jumps' circle spots (x, height, z), set by Plan for the face's tick.</summary>
    public static IReadOnlyList<(int X, int Y, int Z, int GX, int GZ)> Posts { get; private set; } = [];

    /// <summary>The face's new records: cows, rabbits, gulls. Empty when the setting is off or there is no road.</summary>
    public static List<byte[]> Plan(Ground ground, int[] typeTable)
    {
        var added = new List<byte[]>();
        Posts = [];
        if (!On || ground.Road is not { } surface) return added;
        var road = surface.Road;
        var mid = road.Sections.Select(c => ((c.LX + c.RX) / 2, (c.LZ + c.RZ) / 2)).ToArray();
        var (sx, sz) = surface.Start;

        var field = new List<(int X, int Z, double D)>();               // the infield's points, each with its distance to the road
        for (var z = Step / 2; z < 65536; z += Step)
            for (var x = Step / 2; x < 65536; x += Step)
            {
                if (!Inside(mid, x, z)) continue;
                var d = RoadDistance(mid, x, z);
                if (d < Keep || Math.Max(Math.Abs(x - sx), Math.Abs(z - sz)) < StartKeep) continue;
                field.Add((x, z, d));
            }

        int Y(int x, int z) => ScrIsland.Top(ground, x, z);
        bool Clear(int x, int z) => Inside(mid, x, z) && RoadDistance(mid, x, z) >= Keep;
        if (field.Count > 0)
        {
            var herd = field.MinBy(p => Math.Abs(p.D - HerdOff));       // the cows: in sight of the road
            foreach (var (dx, dz) in Ring(400, 5).Prepend((0, 0)))
                if (Clear(herd.X + dx, herd.Z + dz)) added.Add(Fill.Record(Fill.Cow, herd.X + dx, Y(herd.X + dx, herd.Z + dz), herd.Z + dz, typeTable));
            var taken = new List<(int X, int Z)> { (herd.X, herd.Z) };
            var deep = field.Where(p => p.D >= 2 * Keep).ToList();      // a warren's whole ring well inside the keep
            for (var w = 0; w < 3 && deep.Count > 0; w++)               // the rabbits: three warrens, each as far from the rest as the field allows
            {
                var at = deep.MaxBy(p => taken.Min(t => Math.Max(Math.Abs(p.X - t.X), Math.Abs(p.Z - t.Z))));
                taken.Add((at.X, at.Z));
                foreach (var (dx, dz) in Ring(300, 4))
                    if (Clear(at.X + dx, at.Z + dz)) added.Add(Fill.Record(Fill.Rabbit, at.X + dx, Y(at.X + dx, at.Z + dz), at.Z + dz, typeTable));
            }
        }

        var posts = new List<(int, int, int, int, int)>();
        foreach (var piece in road.Obstacles.Select(o => o.Piece).Distinct())
        {
            var secs = Enumerable.Range(0, mid.Length).Where(i => road.Piece[i] == piece).ToArray();
            if (secs.Length == 0) continue;
            var m = secs[secs.Length / 2];
            var (ax, az) = (mid[(m + 1) % mid.Length].Item1 - mid[(m + mid.Length - 1) % mid.Length].Item1,
                            mid[(m + 1) % mid.Length].Item2 - mid[(m + mid.Length - 1) % mid.Length].Item2);
            var len = Math.Sqrt(ax * ax + az * az);
            if (len == 0) continue;
            (ax, az) = (ax / len, az / len);                            // along the road; the circle stands off to its side
            var sides = new[] { 1, -1 }.Select(k => ((int)(mid[m].Item1 - k * az * Side), (int)(mid[m].Item2 + k * ax * Side))).ToArray();
            var (cx, cz) = sides.MaxBy(c => RoadDistance(mid, c.Item1, c.Item2));   // the side clear of the rest of the lap
            var top = secs.Max(i => (int)Y((int)mid[i].Item1, (int)mid[i].Item2));
            var (gx, gz) = ((int)(ax * PairGap), (int)(az * PairGap));
            posts.Add((cx, top + Rise, cz, gx, gz));
            added.Add(Fill.Record(Fill.Gull, cx + gx, top + Rise, cz + gz, typeTable));
            added.Add(Fill.Record(Fill.Gull, cx - gx, top + Rise, cz - gz, typeTable));
        }
        Posts = posts;
        _line = mid;
        Held.Clear();
        Console.WriteLine($"SCRWILD cows {added.Count(r => Kind(r, typeTable) == Fill.Cow)} rabbits {added.Count(r => Kind(r, typeTable) == Fill.Rabbit)} gulls {added.Count(r => Kind(r, typeTable) == Fill.Gull)}, infield points {field.Count}"
            + string.Concat(added.Select(r => $" | {Kind(r, typeTable):X2} {r[6] << 8 | r[7]},{(short)(r[8] << 8 | r[9])},{r[10] << 8 | r[11]} road {RoadDistance(mid, r[6] << 8 | r[7], r[10] << 8 | r[11]):F0}")));
        return added;
    }

    static int Kind(byte[] r, int[] typeTable) => r[0] + typeTable[r[1]];

    /// <summary>One of the kinds placed here.</summary>
    public static bool Animal(Entity e) => e.W(4) is Fill.Cow or Fill.Rabbit or Fill.Gull;

    static (double X, double Z)[] _line = [];
    /// <summary>Each animal's slot -> its last place clear of the road (kind, x, z).</summary>
    static readonly Dictionary<int, (int Kind, ushort X, ushort Z)> Held = new();

    /// <summary>Once a pass on the Stuntin' face: each live gull flies the circle of its nearest jump (VultureGraves'
    /// circling), and no animal comes onto the road - one that comes within Fence of the lap's middle line is put back
    /// where it last stood clear.</summary>
    public static void Tick(WorldState s)
    {
        if (Posts.Count == 0 || s.Ground.Road is null) return;
        var log = s.BlankCount % 100 == 0;
        var line = log ? new System.Text.StringBuilder($"SCRWILD {s.BlankCount}") : null;
        for (var i = 1; i < s.Entities.Count; i++)
        {
            var e = s.Entities.All[i];
            if (!e.Alive || !Animal(e)) { Held.Remove(i); continue; }
            var (x, z) = (e.UW(0x4A), e.UW(0x4E));
            var kind = e.W(4);
            var road = RoadDistance(_line, x, z);
            if (road < Fence)
            {
                if (Held.TryGetValue(i, out var back) && back.Kind == kind)
                {
                    e.SetW(0x4A, back.X); e.SetW(0x4E, back.Z);
                    Console.WriteLine($"SCRWILD {s.BlankCount} fence {kind:X2} {i} at {road:F0}");
                }
            }
            else Held[i] = (kind, x, z);
            if (kind == Fill.Gull)
            {
                var post = Posts.MinBy(p => Math.Max(Math.Abs(p.X - x), Math.Abs(p.Z - z)));
                var k = i % 2 == 0 ? 1 : -1;
                VultureGraves.Circle(e, post.X + k * post.GX, post.Z + k * post.GZ, post.Y);
            }
            line?.Append($" | {kind:X2} {i} road {road:F0}");
        }
        if (line is not null) Console.WriteLine(line);
    }

    /// <summary>Inside the lap's middle line (even-odd).</summary>
    static bool Inside((double X, double Z)[] line, double x, double z)
    {
        var inside = false;
        for (int i = 0, j = line.Length - 1; i < line.Length; j = i++)
        {
            var (a, b) = (line[i], line[j]);
            if (a.Z > z != b.Z > z && x < (b.X - a.X) * (z - a.Z) / (b.Z - a.Z) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>The distance from (x, z) to the lap's middle line.</summary>
    static double RoadDistance((double X, double Z)[] line, double x, double z)
    {
        var best = double.MaxValue;
        for (int i = 0, j = line.Length - 1; i < line.Length; j = i++)
        {
            var (a, b) = (line[j], line[i]);
            var (dx, dz) = (b.X - a.X, b.Z - a.Z);
            var len = dx * dx + dz * dz;
            var t = len == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (z - a.Z) * dz) / len, 0, 1);
            var (px, pz) = (a.X + t * dx - x, a.Z + t * dz - z);
            best = Math.Min(best, px * px + pz * pz);
        }
        return Math.Sqrt(best);
    }

    static IEnumerable<(int, int)> Ring(int r, int n) =>
        Enumerable.Range(0, n).Select(i => ((int)(r * Math.Cos(i * 2 * Math.PI / n)), (int)(r * Math.Sin(i * 2 * Math.PI / n))));
}
