namespace Hunter.Rules;

/// <summary>STUNTIN': A TRAINED DRIVER - a small net that reads the road ahead and the car and gives the stick and the boost.
/// The road: Ahead strips from the car's, Channels values each (height over the car's strip, turn, bank, the original's listed
/// jump speed on its piece). The car: Scalars values (speed, slide speed, climb, lane, heading off the road's way, pitch,
/// roll, fuel, yaw rate, height over the road, wheels down, the slide flag, damage, Draw Bridge's leaves). Net: conv 8 (5
/// wide, step 2) -> conv 8 (4 wide, step 2) -> with the car's values dense 24 -> steer, throttle, boost (tanh). Its weights
/// come from a file (trained outside the game against this same code).</summary>
public sealed class ScrNet(double[] w)
{
    public const int Ahead = 96, Channels = 4, Scalars = 17;
    const int C0 = Channels, L0 = Ahead, C1 = 8, K1 = 5, L1 = (L0 - K1) / 2 + 1, C2 = 8, K2 = 4, L2 = (L1 - K2) / 2 + 1, D = 24, O = 3;
    const int F = C2 * L2 + Scalars;
    public static readonly int Size = C1 * C0 * K1 + C1 + C2 * C1 * K2 + C2 + D * F + D + O * D + O;
    public readonly double[] W = w.Length == Size ? w : throw new ArgumentException($"a driver net has {Size} weights, not {w.Length}");

    /// <summary>The autopilot's net, when HUNTER_SCR_NET names a weights file (a check switch; null: the rule driver).</summary>
    public static readonly ScrNet? Driver = Environment.GetEnvironmentVariable("HUNTER_SCR_NET") is { Length: > 0 } p && File.Exists(p) ? Load(p) : null;

    public static ScrNet Random(Random r)
    {
        var w = new double[Size];
        var o = 0;
        void Fill(int count, int fanIn) { var s = 1 / Math.Sqrt(fanIn); for (var i = 0; i < count; i++) w[o++] = (r.NextDouble() * 2 - 1) * s; }
        Fill(C1 * C0 * K1, C0 * K1); o += C1;
        Fill(C2 * C1 * K2, C1 * K2); o += C2;
        Fill(D * F, F); o += D;
        Fill(O * D, D); o += O;
        w[o - 3 + 1] = 0.5;                                                  // throttle on to begin with
        return new ScrNet(w);
    }

    public void Save(string path) { using var b = new BinaryWriter(File.Create(path)); b.Write(W.Length); foreach (var v in W) b.Write((float)v); }
    public static ScrNet Load(string path) { using var b = new BinaryReader(File.OpenRead(path)); var w = new double[b.ReadInt32()]; for (var i = 0; i < w.Length; i++) w[i] = b.ReadSingle(); return new ScrNet(w); }

    public (double Steer, double Throttle, double Boost) Forward(double[] x, double[] s)
    {
        var o = 0;
        Span<double> a1 = stackalloc double[C1 * L1], a2 = stackalloc double[C2 * L2], d = stackalloc double[D];
        int wb = o; o += C1 * C0 * K1; int bb = o; o += C1;
        for (var c = 0; c < C1; c++)
            for (var t = 0; t < L1; t++)
            {
                var v = W[bb + c];
                for (var ci = 0; ci < C0; ci++)
                    for (var k = 0; k < K1; k++) v += W[wb + (c * C0 + ci) * K1 + k] * x[ci * L0 + t * 2 + k];
                a1[c * L1 + t] = Math.Tanh(v);
            }
        wb = o; o += C2 * C1 * K2; bb = o; o += C2;
        for (var c = 0; c < C2; c++)
            for (var t = 0; t < L2; t++)
            {
                var v = W[bb + c];
                for (var ci = 0; ci < C1; ci++)
                    for (var k = 0; k < K2; k++) v += W[wb + (c * C1 + ci) * K2 + k] * a1[ci * L1 + t * 2 + k];
                a2[c * L2 + t] = Math.Tanh(v);
            }
        wb = o; o += D * F; bb = o; o += D;
        for (var j = 0; j < D; j++)
        {
            var v = W[bb + j];
            for (var i = 0; i < C2 * L2; i++) v += W[wb + j * F + i] * a2[i];
            for (var i = 0; i < Scalars; i++) v += W[wb + j * F + C2 * L2 + i] * s[i];
            d[j] = Math.Tanh(v);
        }
        wb = o; o += O * D; bb = o;
        Span<double> outs = stackalloc double[O];
        for (var q = 0; q < O; q++) { var v = W[bb + q]; for (var j = 0; j < D; j++) v += W[wb + q * D + j] * d[j]; outs[q] = Math.Tanh(v); }
        return (outs[0], outs[1], outs[2]);
    }

    /// <summary>The original's input flags for a pass (accelerate 1, brake 2, steer 4 / 8, boost $10): the steering held on
    /// for its share of each 8 passes.</summary>
    public static int Flags(double steer, double throttle, double boost, long pass) =>
        (throttle > 0.33 ? 1 : throttle < -0.33 ? 2 : 0)
        | (Math.Abs(steer) > ((pass % 8) + 0.5) / 8 ? (steer > 0 ? 4 : 8) : 0)
        | (boost > 0 ? 0x10 : 0);

    /// <summary>The input flags this net gives the car on that strip at that pass.</summary>
    public int Act(ScrCar c, ScrRoadSurface road, int strip, long pass)
    {
        var x = new double[Channels * Ahead]; var s = new double[Scalars];
        Features(c, road, strip, x, s);
        var (steer, throttle, boost) = Forward(x, s);
        return Flags(steer, throttle, boost, pass);
    }

    static double ToWorld(double ground) => ScrRoad.Offset + ground * ScrRoad.Scale;

    /// <summary>The strip under the car (our road, the highest within reach of its eye), kept near the last one: a strip found
    /// further than 4 back or 30 on (a road above or below) is not taken. -1: none.</summary>
    public static int StripOf(ScrCar c, ScrRoadSurface road, int last)
    {
        double gx = c.L(ScrCar.cameraWorldX) / 4096.0, gz = c.L(ScrCar.cameraWorldZ) / 4096.0;
        var eye = (int)((c.L(ScrCar.cameraWorldY) >> 8) * ScrRoad.Rise / 32);
        var s = road.StripAt((int)ToWorld(gx), (int)ToWorld(gz), eye, 4000);
        if (s < 0 || last < 0) return s;
        var n = road.Road.Sections.Count;
        var d = (s - last + n) % n;
        return d <= 30 || n - d <= 4 ? s : last;
    }

    static readonly Dictionary<ScrRoad, (double[] Listed, int Bridge)> _extra = [];
    /// <summary>Per strip the original's listed jump speed on its piece (/128, 0 none); the bridge's first strip (-1 none).</summary>
    static (double[] Listed, int Bridge) Extra(ScrRoadSurface s)
    {
        lock (_extra)
        {
            if (_extra.TryGetValue(s.Road, out var e)) return e;
            var rd = s.Road;
            var listed = new double[rd.Sections.Count];
            for (var i = 0; i < listed.Length; i++)
                foreach (var o in rd.Obstacles) if (o.Piece == rd.Piece[i]) listed[i] = (o.Speed & 0x7F) / 128.0;
            var bridge = s.Bridge is null ? -1 : rd.Piece.ToList().IndexOf(ScrBridge.First);
            return _extra[rd] = (listed, bridge);
        }
    }

    /// <summary>What the net sees on that strip (input: Channels x Ahead road values; scal: Scalars car values).</summary>
    public static void Features(ScrCar c, ScrRoadSurface road, int strip, double[] input, double[] scal)
    {
        var rd = road.Road;
        int n = rd.Sections.Count;
        var (listed, bridgeStrip) = Extra(road);
        double H(int i) { var s = rd.Sections[i % n]; return (s.LY + s.RY) / 2; }
        var h0 = H(strip);
        for (var k = 0; k < Ahead; k++)
        {
            int i = (strip + k) % n;
            var sec = rd.Sections[i];
            input[k] = (H(i) - h0) / 2000.0;
            input[Ahead + k] = (short)(road.Way((i + 1) % n) - road.Way(i)) / 1024.0;
            input[2 * Ahead + k] = (sec.LY - sec.RY) / 1000.0;
            input[3 * Ahead + k] = listed[i];
        }
        var eye = (c.L(ScrCar.cameraWorldY) >> 8) * ScrRoad.Rise / 32;
        scal[8] = c.W(ScrCar.rotationSpeedY) / 2000.0;
        scal[9] = Math.Clamp((eye - h0) / 1000.0, -2, 4);
        scal[10] = ((c.W(ScrCar.suspensionTravelFrontLeft) >= 0 ? 1 : 0) + (c.W(ScrCar.suspensionTravelFrontRight) >= 0 ? 1 : 0) + (c.W(ScrCar.suspensionTravelRear) >= 0 ? 1 : 0)) / 3.0;
        scal[11] = c.B(ScrCar.rollTransitionFlag) != 0 ? 1 : 0;
        scal[12] = c.B(ScrCar.accumulatedCarDamage) / 240.0;
        if (bridgeStrip >= 0)
        {
            var ph = c.B(ScrCar.drawBridgeAnimationPhase) / 32.0 * 2 * Math.PI;
            scal[13] = Math.Cos(ph); scal[14] = Math.Sin(ph);
            scal[15] = c.B(ScrCar.drawBridgeActive) != 0 ? 1 : -1;
            scal[16] = Math.Min(1, ((bridgeStrip - strip + n) % n) / 200.0);
        }
        else { scal[13] = scal[14] = scal[15] = 0; scal[16] = 1; }
        var s0 = rd.Sections[strip];
        double ax = s0.RX - s0.LX, az = s0.RZ - s0.LZ, w = Math.Sqrt(ax * ax + az * az);
        double x = ToWorld(c.L(ScrCar.cameraWorldX) / 4096.0), z = ToWorld(c.L(ScrCar.cameraWorldZ) / 4096.0);
        scal[0] = c.W(ScrCar.carLocalVelocityZ) / 20000.0;
        scal[1] = c.W(ScrCar.carLocalVelocityX) / 4000.0;
        scal[2] = c.W(ScrCar.worldYSpeed) / 6000.0;
        scal[3] = ((x - (s0.LX + s0.RX) / 2) * ax + (z - (s0.LZ + s0.RZ) / 2) * az) / w / w * 2;   // -1 left edge .. +1 right
        scal[4] = (short)(road.Way(strip) - (ushort)c.W(ScrCar.cameraAngleY)) / 4096.0;
        scal[5] = c.W(ScrCar.cameraAngleX) / 8192.0;
        scal[6] = c.W(ScrCar.cameraAngleZ) / 8192.0;
        scal[7] = c.B(ScrCar.boostFuelLevel) / 50.0;
    }
}
