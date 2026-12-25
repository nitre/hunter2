namespace Hunter.Rules;

/// <summary>STUNTIN': the road as a surface things stand on (ScrRoad's cross-sections). Each strip between two
/// cross-sections is a smooth patch through its four corners (bilinear, OnStrip); a point over one has the road's height there. The strips are
/// filed by the 512-unit cells they cross so a lookup reads a few. A road can pass over itself (later tracks) and over
/// the land, so the surface a thing is on is the highest road under it that is not far above it (Under).</summary>
public sealed class ScrRoadSurface
{
    /// <summary>How far above a thing the road may be and still be the surface it stands on: what a wheel climbs in one
    /// step (a road start or a ramp's foot from the land).</summary>
    public const int Climb = 192;

    readonly (double X, double Y, double Z)[] _l, _r;
    readonly Dictionary<int, List<int>> _cells = [];

    /// <summary>The start: the middle of the spawn piece's first cross-section (the original's playerSpawnSegment), and the
    /// way round the lap there (a heading word).</summary>
    public (int X, int Z) Start { get; }
    public ushort StartHeading { get; }
    public ScrRoad Road { get; }

    public ScrRoadSurface(ScrRoad road)
    {
        Road = road;
        var s = road.Sections;
        var k0 = road.SpawnSection;
        Start = ((int)Math.Round((s[k0].LX + s[k0].RX) / 2), (int)Math.Round((s[k0].LZ + s[k0].RZ) / 2));
        _l = s.Select(c => (c.LX, c.LY, c.LZ)).ToArray();
        _r = s.Select(c => (c.RX, c.RY, c.RZ)).ToArray();
        for (var i = 0; i < s.Count; i++)
        {
            var j = (i + 1) % s.Count;
            var xs = new[] { _l[i].X, _r[i].X, _l[j].X, _r[j].X };
            var zs = new[] { _l[i].Z, _r[i].Z, _l[j].Z, _r[j].Z };
            for (var cz = (int)zs.Min() >> 9; cz <= (int)zs.Max() >> 9; cz++)
                for (var cx = (int)xs.Min() >> 9; cx <= (int)xs.Max() >> 9; cx++)
                {
                    if (!_cells.TryGetValue(cz * 128 + cx, out var list)) _cells[cz * 128 + cx] = list = [];
                    list.Add(i);
                }
        }
        StartHeading = Way(k0);
        Bridge = ScrBridge.For(this);
    }

    /// <summary>Draw Bridge's moving leaves (null on the other tracks).</summary>
    public ScrBridge? Bridge { get; }

    /// <summary>A cross-section's height, both edges (world units), here and in the road (the draw bridge's leaves).</summary>
    public void SetHeight(int i, double y)
    {
        _l[i] = (_l[i].X, y, _l[i].Z);
        _r[i] = (_r[i].X, y, _r[i].Z);
        Road.SetHeight(i, y);
    }

    /// <summary>A cross-section closer than this to the next (world units) is on it: its strip has no way of its own.</summary>
    const double OnNext = 8;

    /// <summary>The way round the lap along strip i (from cross-section i to the next), as a heading word.</summary>
    public ushort Way(int i)
    {
        var k = (i + 1) % _l.Length;
        double dx = (_l[k].X + _r[k].X - _l[i].X - _r[i].X) / 2, dz = (_l[k].Z + _r[k].Z - _l[i].Z - _r[i].Z) / 2;
        if (dx * dx + dz * dz < OnNext * OnNext && k != i) return Way(k);  // a section on the next one (the lap's closing one;
                                                                             // Ski Jump's diagonal start rounds 2 units off)
        return (ushort)(int)Math.Round(Math.Atan2(dx, dz) / (2 * Math.PI) * 65536);
    }

    /// <summary>The strip that carries a thing at height y over (x, z) (the highest within climb, as Under); -1 none.</summary>
    public int StripAt(int x, int z, int y, int climb = Climb)
    {
        if (!_cells.TryGetValue((z >> 9) * 128 + (x >> 9), out var list)) return -1;
        int best = int.MinValue, at = -1;
        foreach (var i in list)
        {
            var h = OnStrip(i, x, z) is { } hd ? (int?)(int)Math.Round(hd) : null;
            if (h is { } v && v <= y + climb && v > best) (best, at) = (v, i);
        }
        return at;
    }

    /// <summary>The road's height at (x, z) on every strip there (none: empty).</summary>
    public IEnumerable<int> HeightsAt(int x, int z)
    {
        if (!_cells.TryGetValue((z >> 9) * 128 + (x >> 9), out var list)) yield break;
        foreach (var i in list)
        {
            if (OnStrip(i, x, z) is { } h) yield return (int)Math.Round(h);
        }
    }

    /// <summary>The road's height at (x, z) unrounded, on the highest strip no more than climb above y (as StripAt); null when
    /// no strip carries it - for angles taken from heights a short way apart, where whole units step.</summary>
    public double? HeightAt(double x, double z, double y, int climb = Climb) => Locate(x, z, y, climb) is var (i, u, v) ? Height(_l, _r, i, u, v) : null;

    /// <summary>The strips round the lap.</summary>
    public int Strips => _l.Length;

    /// <summary>The distance along the road's middle (world units from cross-section 0) to s = strip + the way along it, and
    /// back: the lap's strips are of very different lengths (some next to nothing), so a thing slid evenly in s would
    /// race and stall.</summary>
    public double Along(double s)
    {
        var c = Cumulative();
        var i = Math.Clamp((int)Math.Floor(s), 0, _l.Length - 1);
        return c[i] + (s - i) * (c[i + 1] - c[i]);
    }

    /// <summary>Along's inverse, for any distance (taken round the lap).</summary>
    public double FromAlong(double d)
    {
        var c = Cumulative();
        var lap = c[^1];
        d = (d % lap + lap) % lap;
        int lo = 0, hi = _l.Length - 1;
        while (lo < hi) { var mid = (lo + hi + 1) / 2; if (c[mid] <= d) lo = mid; else hi = mid - 1; }
        var len = c[lo + 1] - c[lo];
        return lo + (len > 1e-9 ? (d - c[lo]) / len : 0);
    }

    /// <summary>The lap's length along the road's middle (world units).</summary>
    public double Lap => Cumulative()[^1];

    double[] Cumulative()
    {
        if (_along is not null) return _along;
        var c = new double[_l.Length + 1];
        for (var i = 0; i < _l.Length; i++)
        {
            var j = (i + 1) % _l.Length;
            double dx = (_l[j].X + _r[j].X - _l[i].X - _r[i].X) / 2, dz = (_l[j].Z + _r[j].Z - _l[i].Z - _r[i].Z) / 2;
            c[i + 1] = c[i] + Math.Sqrt(dx * dx + dz * dz);
        }
        return _along = c;
    }
    double[]? _along;

    /// <summary>Where (x, z) is in the road's own terms: the strip (as HeightAt picks it), u across it from the left edge and v
    /// along it; null off the strips.</summary>
    public (int I, double U, double V)? Locate(double x, double z, double y, int climb = Climb)
    {
        if (!_cells.TryGetValue(((int)z >> 9) * 128 + ((int)x >> 9), out var list)) return null;
        (int, double, double)? best = null; var top = double.MinValue;
        foreach (var i in list)
        {
            var j = (i + 1) % _l.Length;
            if (PatchAt(x, z, _l[i], _r[i], _r[j], _l[j]) is not var (u, v)) continue;
            var h = Height(_l, _r, i, u, v);
            if (h <= y + climb && h > top) (top, best) = (h, (i, u, v));
        }
        return best;
    }

    /// <summary>The road's point on strip i at u across and v along (Locate's terms): its corners' bilinear place, the road's height.</summary>
    public (double X, double Y, double Z) At(int i, double u, double v)
    {
        var j = (i + 1) % _l.Length;
        (double X, double Y, double Z) a = _l[i], b = _r[i], c = _r[j], d = _l[j];
        double P(double pa, double pb, double pc, double pd) => (1 - u) * (1 - v) * pa + u * (1 - v) * pb + u * v * pc + (1 - u) * v * pd;
        return (P(a.X, b.X, c.X, d.X), Height(_l, _r, i, u, v), P(a.Z, b.Z, c.Z, d.Z));
    }

    /// <summary>The road's direction under a thing at height y over (x, z), as a heading word (65536 a turn, 0 toward +z,
    /// a quarter toward +x - Movement.Vector's): the way round the lap of the strip that carries it (the highest within
    /// Climb, as Under); null when no road carries it. Each strip's own way, so on a corner it turns strip by strip.</summary>
    public ushort? Direction(int x, int z, int y) => StripAt(x, z, y) is var at && at >= 0 ? Way(at) : null;

    /// <summary>The surface for a thing at height y over (x, z): the highest road there no more than Climb above it,
    /// or the land's height when that is higher or there is no such road.</summary>
    public int Under(int x, int z, int y, int land, int climb = Climb)
    {
        var best = land;
        foreach (var h in HeightsAt(x, z))
            if (h <= y + climb && h > best) best = h;
        return best;
    }

    /// <summary>The road's height at (px, pz) on strip i (cross-section i to the next), null when the point is off it: the strip
    /// a smooth twisted surface through its four corners (bilinear: u across from the left edge, v along to the next cross-section),
    /// as RoadMesh draws it (a grid of small quads on the same surface). The physics rides it too (ScrDrive.Smooth).</summary>
    double? OnStrip(int i, double px, double pz)
    {
        var j = (i + 1) % _l.Length;
        if (PatchAt(px, pz, _l[i], _r[i], _r[j], _l[j]) is not var (u, v)) return null;
        return Height(_l, _r, i, u, v);
    }

    /// <summary>THE ROAD'S HEIGHT on strip i at u across (0 the left edge) and v along (0 cross-section i, 1 the next): straight
    /// across between the two edges, and along each edge a smooth curve through the cross-sections' heights (Edge) - the road
    /// keeps its shape (bankings, crests, ramps) without bending sharply at every cross-section. The drawn road (RoadMesh)
    /// and every lookup use this, the physics too.</summary>
    public static double Height(IReadOnlyList<(double X, double Y, double Z)> l, IReadOnlyList<(double X, double Y, double Z)> r, int i, double u, double v) =>
        (1 - u) * Edge(l, i, v) + u * Edge(r, i, v);

    /// <summary>A jump's face: a height step this big (world units) between two cross-sections is a drop or a gap, kept sharp -
    /// RoadMesh.GapStep ($280 ground units) in world height.</summary>
    const double Face = 0x280 * ScrRoad.Rise;
    static readonly bool StraightEdges = Environment.GetEnvironmentVariable("HUNTER_ROADEDGE") == "straight";   // checks only: every strip straight along, the original's shape

    /// <summary>A sharp corner: a cross-section where the edge's slope (height per unit along) changes by this much or more - a
    /// lip before a drop, the foot of a landing, the top and foot of a wall. The tracks' corners fall in two groups: bankings,
    /// gentle crests and gradual curves change by 0.63 at most, lips and walls by 1.87 or more.</summary>
    const double Corner = 1.0;

    /// <summary>One edge's height between cross-section i and the next, at v: a monotone cubic through the cross-sections
    /// (Fritsch-Carlson - it passes through every one, never overshoots, is flat where the road is flat and at a gentle crest's
    /// or dip's own cross-section) by distance along the edge. A face stays a straight step; at a face's end and at a sharp
    /// corner (Corner) the strips either side keep their own slope up to it, so a lip launches and a landing's foot meets the
    /// car as the straight strips do.</summary>
    public static double Edge(IReadOnlyList<(double X, double Y, double Z)> e, int i, double v)
    {
        var n = e.Count;
        int P(int k) => ((k % n) + n) % n;
        double Len(int k) { var a = e[P(k)]; var b = e[P(k + 1)]; return Math.Max(1e-3, Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z))); }
        double Rise(int k) => e[P(k + 1)].Y - e[P(k)].Y;
        bool IsFace(int k) => Math.Abs(Rise(k)) >= Face;
        double y0 = e[P(i)].Y, y1 = e[P(i + 1)].Y;
        if (StraightEdges || IsFace(i)) return y0 + (y1 - y0) * v;
        double Tangent(int k, bool leaving)                                  // the slope at cross-section k (height per unit along), for the strip leaving it or the one arriving
        {
            double hin = Len(k - 1), hout = Len(k), din = Rise(k - 1) / hin, dout = Rise(k) / hout;
            if (IsFace(k - 1) || IsFace(k) || Math.Abs(din - dout) >= Corner) return leaving ? dout : din;   // each strip its own slope
            if (din * dout <= 0) return 0;
            double w1 = 2 * hout + hin, w2 = hout + 2 * hin;
            return (w1 + w2) / (w1 / din + w2 / dout);
        }
        double h = Len(i), m0 = Tangent(i, true) * h, m1 = Tangent(i + 1, false) * h, v2 = v * v, v3 = v2 * v;
        return (2 * v3 - 3 * v2 + 1) * y0 + (v3 - 2 * v2 + v) * m0 + (-2 * v3 + 3 * v2) * y1 + (v3 - v2) * m1;
    }

    /// <summary>Where (px, pz) lies on the patch a (u 0, v 0), b (1, 0), c (1, 1), d (0, 1) (its corners' bilinear map); null off it.</summary>
    public static (double U, double V)? PatchAt(double px, double pz, (double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c, (double X, double Y, double Z) d)
    {
        double ex = b.X - a.X, ez = b.Z - a.Z, fx = d.X - a.X, fz = d.Z - a.Z, gx = a.X - b.X + c.X - d.X, gz = a.Z - b.Z + c.Z - d.Z, hx = px - a.X, hz = pz - a.Z;
        static double Cross(double ax, double az, double bx, double bz) => ax * bz - az * bx;
        double k2 = Cross(gx, gz, fx, fz), k1 = Cross(ex, ez, fx, fz) + Cross(hx, hz, gx, gz), k0 = Cross(hx, hz, ex, ez);
        double? U(double v)
        {
            double dx = ex + gx * v, dz = ez + gz * v;
            if (Math.Abs(dx) < 1e-9 && Math.Abs(dz) < 1e-9) return null;
            return Math.Abs(dx) >= Math.Abs(dz) ? (hx - fx * v) / dx : (hz - fz * v) / dz;
        }
        const double e = 1e-6;
        static bool In(double t) => t >= -e && t <= 1 + e;
        (double, double)? At(double v) => In(v) && U(v) is { } u && In(u) ? (Math.Clamp(u, 0, 1), Math.Clamp(v, 0, 1)) : null;
        if (Math.Abs(k2) < 1e-9) return Math.Abs(k1) < 1e-12 ? null : At(-k0 / k1);
        var w = k1 * k1 - 4 * k0 * k2;
        if (w < 0) return null;
        w = Math.Sqrt(w);
        return At((-k1 - w) / (2 * k2)) ?? At((-k1 + w) / (2 * k2));
    }

    static int? OnTriangle(double px, double pz, (double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c)
    {
        var d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
        if (Math.Abs(d) < 1e-9) return null;
        var u = ((b.Z - c.Z) * (px - c.X) + (c.X - b.X) * (pz - c.Z)) / d;
        var v = ((c.Z - a.Z) * (px - c.X) + (a.X - c.X) * (pz - c.Z)) / d;
        var w = 1 - u - v;
        const double e = -1e-6;
        if (u < e || v < e || w < e) return null;
        return (int)Math.Round(u * a.Y + v * b.Y + w * c.Y);
    }
}
