using System;
using System.Collections.Generic;
using System.Linq;

namespace Hunter;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL - OUR OWN SAND MACHINES.
/// Each is designed from its job on the sand island and Hunter's own boxy style, as Shai-Hulud was:
/// - THE CRAWLER (the harvester's picture, rules ExtraKinds.Harvester): a beetle - three shells stepping up to a hopper at the
///   rear, four separate track pods, a bubble cab off to one side, a wide scoop on arms, two vent pipes.
/// - THE RUNNER: a scout buggy - a narrow tub slung between four fat sand tyres, a roll hoop with a gun on it, a whip aerial.
/// - THE WING: the heavy lifter - a flying wing with a lift fan at each corner and four clamp legs under its belly.
/// - THE FLAPPER: a dragonfly - a bubble cab, a thin tail boom, two pairs of long wings (the front pair raised), three legs.
/// The crawler is in the game (the sand island's harvester); the runner and the flapper are kinds of their own too (rules
/// ExtraKinds: the jeep's and the helicopter's records), one of each by the start and more at the refinery (rules Refinery).
/// The wing's four fans sit down in wells and turn by the game's clock while it flies (place.gdshaderinc fan_model). The
/// flapper's four wings beat as a dragonfly's, the rear pair a quarter of a beat ahead (place.gdshaderinc flap_model). The runner's axles spin as the jeep's (channel 0), its gun is a channel
/// 1 part like the other guns here (no driver yet). The rest of the fleet is DuneModels.Fleet.cs; the knocker is here.</summary>
public static partial class DuneModels
{
    /// <summary>Our own machines' paint: sand colours, not Hunter's greens: they live on the desert island.</summary>
    static readonly Colours OwnPaint = new(Top: 8, Side: 11, Deep: 10, Dark: 9, Light: 7, Track: 9, TrackDark: 0, Under: 9, Metal: 8);
    /// <summary>The house paint over this one (GpuWorld.HousePaint).</summary>
    static int H(int paint) => GpuWorld.HousePaint(paint);
    /// <summary>Glass (the palette's dark blue) and tyres (black).</summary>
    const int Glass = 15, Tyre = 0;

    /// <summary>Our own models past the crawler, in the order PutOwn appends them, and the Hunter model each takes its header from.</summary>
    public static readonly (string Name, int From)[] Own =
    [
        ("runner", Quad), ("wing", Harvester), ("flapper", Harvester),
        // THE REST OF THE FLEET (DuneModels.Fleet.cs). The order is the rules' too
        // (ExtraKinds.OwnIndex, KnockerIndex): add at the end
        ("bruiser", Tank), ("mauler", Tank), ("lobber", Tank), ("rocketeer", Tank), ("hummer", Tank),
        ("builder", Harvester), ("tripod", Quad), ("lander", Harvester),
        ("knocker", Harvester),   // THE KNOCKER (rules Refinery; ExtraKinds.KnockerIndex is its place here): no record of its own, GameView.WithWorm draws it
        // THE COMMAND GAME'S BUILDINGS (DuneModels.Base.cs; rules Structures, ExtraKinds.OwnIndex from 12)
        ("yard", Harvester), ("windtrap", Harvester), ("silo", Harvester), ("barracks", Harvester), ("lightfactory", Harvester),
        ("heavyfactory", Harvester), ("hitech", Harvester), ("turret", Harvester), ("rocketturret", Harvester), ("outpost", Harvester),
        ("wall", Harvester), ("repair", Harvester), ("palace", Harvester),
    ];

    /// <summary>The knocker's height: its model is centred, so the picture stands it half this above the sand.</summary>
    public const int KnockerHeight = 110;

    /// <summary>THE KNOCKER: a stake in the sand with a heavy yellow head that thumps - a foot plate, a pole, the weight.</summary>
    static Shape KnockerShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-24, 24, 0, 6, -24, 24, c.Metal, c.Dark, bottom: c.Dark);
        s.Drum(0, 0, [(7, 6), (7, 82)], 6, c.Metal, c.Dark, bottom: c.Dark);
        s.Drum(0, 0, [(20, 82), (26, 98), (14, KnockerHeight)], 8, c.Light, c.Top, bottom: c.Deep);
        return s;
    }

    /// <summary>The runner, the wing and the flapper appended to the store (the caller lays it out); returns the first one's number.</summary>
    public static int PutOwn(CardModels store, Dictionary<int, int[]>? origins = null, List<string>? notes = null)
    {
        var c = OwnPaint with { Light = H(OwnPaint.Light) };
        var first = store.Models.Length;
        foreach (var (name, from) in Own)
        {
            var s = BaseShape(name, c) ?? name switch
            {
                "runner" => RunnerShape(c), "wing" => WingShape(c), "flapper" => FlapperShape(c),
                "bruiser" => BruiserShape(c), "mauler" => MaulerShape(c), "lobber" => LobberShape(c), "rocketeer" => RocketeerShape(c),
                "hummer" => HummerShape(c), "builder" => BuilderShape(c), "tripod" => TripodShape(c), "knocker" => KnockerShape(OwnPaint), _ => LanderShape(c),
            };
            var model = store.AppendCopy(from);
            s.Into(store.Models[model], true);
            notes?.Add($"model {model} ({name}): {s.Corners.Count} corners, {s.Edges.Count} edges, {s.Faces.Count} faces");
            if (name is "runner" or "tripod") RoundWheels.Make(store, [model], notes, null);
            if (origins is not null) origins[model] = new int[store.Models[model].Faces.Length];
        }
        return first;
    }

    /// <summary>THE CRAWLER: 248 wide, 390 long, 214 to the pipes' tops (the rules keep the truck's box for it; not measured against it).</summary>
    static Shape CrawlerShape(Colours c)
    {
        var s = new Shape(c.Under);
        foreach (var sx in new[] { -1, 1 })                                                    // four track pods, each on its own, their ends sloped
            foreach (var (z0, z1) in new[] { (-184, -36), (20, 150) })
                s.Box(Math.Min(sx * 84, sx * 124), Math.Max(sx * 84, sx * 124), 0, 52, z0, z1, c.Track, c.TrackDark, bottom: c.TrackDark, zt0: z0 + 18, zt1: z1 - 18);
        s.Box(-84, 84, 26, 64, -176, 146, c.Under, c.Dark, bottom: c.Under);                   // the frame between them
        s.Taper(-88, 88, 56, 144, 64, -58, 58, 60, 116, 118, c.Top, c.Side, front: c.Deep, back: c.Dark);      // the front shell, low
        s.Taper(-98, 98, -52, 60, 64, -72, 72, -48, 56, 148, c.Top, c.Side, front: c.Deep, back: c.Dark);      // the middle shell
        s.Taper(-104, 104, -186, -48, 64, -78, 78, -172, -56, 172, c.Light, c.Side, front: c.Deep, back: c.Dark);   // the hopper, highest
        s.Box(-10, 10, 172, 182, -168, -60, H(c.Top), H(c.Deep));                              // its ridge
        s.Drum(-30, 88, [(30, 118), (30, 134), (20, 148)], 8, Glass, c.Metal, bottom: c.Dark);     // the bubble cab, off to the left
        foreach (var sx in new[] { -1, 1 })                                                    // the scoop's arms
            s.Box(Math.Min(sx * 66, sx * 82), Math.Max(sx * 66, sx * 82), 34, 52, 140, 172, H(c.Metal), c.Dark, bottom: c.Dark);
        s.Taper(-110, 110, 160, 204, 6, -110, 110, 160, 184, 50, c.Metal, c.Dark, bottom: c.Metal, front: 0);   // the scoop, its mouth dark
        foreach (var z in new[] { -150, -112 })                                                // two vent pipes on the hopper's right
            s.Drum(52, z, [(11, 172), (11, 214)], 6, c.Metal, 0, bottom: c.Metal);
        return s;
    }

    /// <summary>THE RUNNER: 232 wide, 250 long, 140 to the hoop (the jeep's size; its header is the quad's source, the jeep).</summary>
    static Shape RunnerShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Taper(-34, 34, -104, 118, 36, -46, 46, -108, 84, 78, c.Top, c.Light, bottom: c.Under, front: c.Side, back: c.Dark);   // the tub, its nose raked
        s.Box(-34, 34, 78, 82, -36, 36, c.Dark, c.Dark);                                       // the open cockpit, dark
        s.Box(-36, 36, 78, 104, -52, -38, c.Light, c.Side, back: c.Dark);                      // the seat back
        s.Box(-40, 40, 78, 100, -106, -60, c.Metal, c.Deep, back: 0);                          // the engine behind it
        foreach (var sx in new[] { -1, 1 })                                                    // the roll hoop's posts
            s.Box(Math.Min(sx * 38, sx * 46), Math.Max(sx * 38, sx * 46), 78, 132, -60, -52, c.Metal, c.Metal);
        s.Box(-46, 46, 132, 140, -60, -52, c.Metal, c.Metal);                                  // and its bar
        s.Box(40, 43, 78, 190, -100, -97, c.Dark, c.Dark);                                     // the whip aerial
        foreach (var sx in new[] { -1, 1 })                                                    // the axle beams out to the wheels
            foreach (var z in new[] { 72, -72 })
                s.Box(Math.Min(sx * 34, sx * 62), Math.Max(sx * 34, sx * 62), 40, 52, z - 6, z + 6, c.Dark, c.Dark, bottom: c.Dark);
        s.BeginPart(Turret, 0, 140, -56);                                                      // the gun on the hoop turns about y (channel 1)
        s.Box(-7, 7, 140, 152, -70, -34, c.Light, c.Side, front: c.Deep);
        s.Box(-3, 3, 143, 149, -34, 44, c.Dark, c.Metal);
        s.Axle(44, 72, [(-112, -68, 44), (68, 112, 44)], Tyre, c.Metal);                     // fat sand tyres, the rear pair fatter
        s.Axle(48, -72, [(-116, -66, 48), (66, 116, 48)], Tyre, c.Metal);
        return s;
    }

    /// <summary>THE WING: 720 across, 380 long, standing 150 high on its clamp legs.</summary>
    static Shape WingShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Taper(-56, 56, -170, 190, 70, -40, 40, -160, 130, 112, c.Top, c.Side, bottom: c.Under, front: c.Deep, back: c.Dark);   // the spine
        s.Taper(-30, 30, 60, 150, 112, -22, 22, 66, 120, 128, c.Metal, Glass, front: Glass);  // the flight deck's glass
        foreach (var sx in new[] { -1, 1 })
        {
            double X(double x) => sx * x;
            (double, double, double)[] Q(double xi, double xo, double yi, double yo, double zi0, double zi1, double zo0, double zo1) => sx > 0
                ? [(xi, yi, zi0), (xo, yo, zo0), (xo, yo, zo1), (xi, yi, zi1)]
                : [(-xo, yo, zo0), (-xi, yi, zi0), (-xi, yi, zi1), (-xo, yo, zo1)];
            s.Hull(Q(50, 360, 78, 96, -150, 170, -190, -40), Q(50, 360, 100, 106, -140, 150, -186, -50), c.Top, c.Side, bottom: c.Under, front: c.Deep, back: c.Dark);   // the wing, swept back, thinning to the tip
            s.Drum(X(150), 96, [(52, 72), (52, 112), (46, 112), (46, 96)], 8, c.Metal, 0, bottom: 0);   // the lift fans, each a well with its fan down in it: one forward at the root,
            s.Drum(X(290), -112, [(46, 80), (46, 112), (40, 112), (40, 96)], 8, c.Metal, 0, bottom: 0);   // one aft at the tip
            s.Taper(X(352) - 5, X(352) + 5, -196, -90, 100, X(352) - 3, X(352) + 3, -200, -150, 168, c.Light, c.Light, back: c.Dark);   // the tip fin
            foreach (var z in new[] { -110, 110 })                                             // the clamp legs under the belly, each with a claw turned in
            {
                s.Box((int)Math.Min(X(130), X(146)), (int)Math.Max(X(130), X(146)), 14, 84, z - 8, z + 8, c.Metal, c.Dark, bottom: c.Dark);   // 260 apart inside: wider than the crawler (248)
                s.Box((int)Math.Min(X(104), X(146)), (int)Math.Max(X(104), X(146)), 0, 14, z - 8, z + 8, c.Metal, c.Dark, bottom: c.Dark);
            }
        }
        // the fans' blades, last: each fan a part of its own that turns about its hub (y) on channel 0, which the card turns by
        // the game's clock while the record has a speed (place.gdshaderinc fan_model) - two crossed blades and a hub cap down in the well, under its rim
        foreach (var (x, z, r) in new[] { (150, 96, 42), (-150, 96, 42), (290, -112, 36), (-290, -112, 36) })
        {
            s.BeginPart(FanFlag, x, 102, z);
            s.Box(x - r, x + r, 100, 104, z - 6, z + 6, c.Metal, c.Dark, bottom: c.Dark);
            s.Box(x - 6, x + 6, 100, 104, z - r, z + r, c.Metal, c.Dark, bottom: c.Dark);
            s.Drum(x, z, [(12, 97), (9, 109)], 6, c.Dark, c.Top, bottom: c.Dark);
        }
        return s;
    }
    /// <summary>A fan's part flag: kind 1 (turn), axis 1 (about y), channel 0.</summary>
    const int FanFlag = 0x10 | 1 << 2;

    /// <summary>THE FLAPPER: the body 330 long, the front wings 560 tip to tip and raised, standing 60 off the ground on three legs.</summary>
    static Shape FlapperShape(Colours c)
    {
        var s = new Shape(c.Under);
        const double Cy = 86;
        int[] R(double z, double r, double lift = 0) => s.Ring([0, Cy + lift, z], [0, 0, 1], r);
        int[][] rings = [R(150, 10, -8), R(122, 34), R(70, 46), R(16, 42), R(-36, 22, 6), R(-110, 12, 10), R(-180, 7, 14)];
        s.Tube([rings[0], rings[1], rings[2]], Glass);                                        // the bubble: glass
        s.Tube([rings[2], rings[3], rings[4]], c.Side);                                        // the body behind it
        s.Tube([rings[4], rings[5], rings[6]], c.Deep);                                        // the tail boom
        s.Face(Glass, rings[0]);
        s.Face(c.Deep, rings[^1].Reverse().ToArray());
        s.Taper(-3, 3, -196, -150, Cy + 14, -2, 2, -200, -176, Cy + 62, c.Light, c.Light, back: c.Dark);     // the tail fin
        s.Taper(-44, 44, -192, -160, Cy + 12, -44, 44, -190, -166, Cy + 16, c.Light, c.Side);                // and tailplane
        foreach (var sx in new[] { -1, 1 })
            s.Hull(sx > 0 ? [(34, 0, 20), (46, 0, 20), (46, 0, 32), (34, 0, 32)] : [(-46, 0, 20), (-34, 0, 20), (-34, 0, 32), (-46, 0, 32)],   // the two main legs, splayed
                   sx > 0 ? [(20, Cy - 30, 20), (30, Cy - 30, 20), (30, Cy - 30, 32), (20, Cy - 30, 32)] : [(-30, Cy - 30, 20), (-20, Cy - 30, 20), (-20, Cy - 30, 32), (-30, Cy - 30, 32)],
                   c.Metal, c.Metal, bottom: c.Dark);
        s.Box(-5, 5, 0, (int)Cy - 14, -70, -60, c.Metal, c.Metal, bottom: c.Dark);              // the tail leg
        // the wings, last: each a part of its own that turns about its root (z), one channel each - the front right, front left,
        // rear right, rear left on 0 to 3 - which the card beats by the game's clock while the record has a speed (place.gdshaderinc flap_model)
        foreach (var sx in new[] { 1, -1 })
        {
            // a wing as three panels root to tip, light and dark by turns (its ribs): a = the root's and b = the tip's (x, y, z back, z front)
            void Wing(int channel, (double X, double Y, double Z0, double Z1) a, (double X, double Y, double Z0, double Z1) b)
            {
                s.BeginPart(WingFlag | channel, sx * a.X, a.Y, (a.Z0 + a.Z1) / 2);
                for (var k = 0; k < 3; k++)
                {
                    (double X, double Y, double Z0, double Z1) At(double t) => (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z0 + (b.Z0 - a.Z0) * t, a.Z1 + (b.Z1 - a.Z1) * t);
                    var (i, o) = (At(k / 3.0), At((k + 1) / 3.0));
                    (double, double, double)[] Q(double dy) => sx > 0
                        ? [(i.X, i.Y + dy, i.Z0), (o.X, o.Y + dy, o.Z0), (o.X, o.Y + dy, o.Z1), (i.X, i.Y + dy, i.Z1)]
                        : [(-o.X, o.Y + dy, o.Z0), (-i.X, i.Y + dy, i.Z0), (-i.X, i.Y + dy, i.Z1), (-o.X, o.Y + dy, o.Z1)];
                    var paint = k % 2 == 0 ? c.Light : c.Top;
                    s.Hull(Q(0), Q(4), paint, c.Side, bottom: paint);
                }
            }
            Wing(sx > 0 ? 0 : 1, (24, Cy + 40, 34, 66), (280, Cy + 150, 4, 74));               // the front pair, raised
            Wing(sx > 0 ? 2 : 3, (22, Cy + 34, -30, 2), (250, Cy + 70, -84, -24));             // the rear pair, flatter and swept back
        }
        return s;
    }
    /// <summary>A wing's part flag: kind 1 (turn), axis 2 (about z); its channel is added.</summary>
    const int WingFlag = 0x10 | 2 << 2;
}
