using System;
using System.Collections.Generic;
using System.Linq;

namespace Hunter;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL - OUR OWN SAND MACHINES, THE REST OF THE FLEET.
/// Ours as the first four are (DuneModels.Own.cs): each from its job, in Hunter's boxy style, nothing measured from
/// Dune II's art. The bruiser, mauler, lobber, rocketeer and tripod are kinds of their own (rules ExtraKinds: Hunter's tanks'
/// and jeep's records), bought at the refinery (rules Refinery); the hummer, builder and lander are MODELS ONLY (the live
/// "pose" shows them):
/// - THE BRUISER, the battle tank: a low hull with a raked nose on two tracks, a round turret set back, one long gun.
/// - THE MAULER, the heavy: four track pods, a slab hull with a power hump and stacks at the rear, a wide turret, two guns.
/// - THE LOBBER, the siege gun: the bruiser's chassis with an open cradle and a fat barrel pointing up, a spade behind.
/// - THE ROCKETEER, the launcher: the chassis with a tilted box of tubes on a pedestal.
/// - THE HUMMER, the sound tank: the chassis with a mast and a great horn.
/// - THE BUILDER, the base on tracks: a long deck with a glass cab at the front, a stack of folded frames, a crane.
/// - THE TRIPOD, the light three-wheeler: one wheel ahead, two fat ones behind, a seat, a gun.
/// - THE LANDER, the ship that sets down: a blunt hull on four legs, a bridge on top, a ramp under the nose, three thrusters.
/// The turrets, cradle, pod and horn are turn-about-y parts on channel 1 as the other guns here (no driver yet); the tripod's
/// axles spin on channel 0 as the jeep's. Each tracked one takes its header from Hunter's tank.</summary>
public static partial class DuneModels
{
    /// <summary>Two tracks, their ends sloped: the inner and outer x, the height, the ends.</summary>
    static void Tracks(Shape s, Colours c, int xin, int xout, int h, int z0, int z1)
    {
        foreach (var sx in new[] { -1, 1 })
            s.Box(Math.Min(sx * xin, sx * xout), Math.Max(sx * xin, sx * xout), 0, h, z0, z1, c.Track, c.TrackDark, bottom: c.TrackDark, zt0: z0 + 18, zt1: z1 - 18);
    }

    /// <summary>The chassis the lobber, the rocketeer and the hummer share: the bruiser's tracks under a flat deck, its nose raked.</summary>
    static Shape Carrier(Colours c, int hull)
    {
        var s = new Shape(c.Under);
        Tracks(s, c, 64, 100, 44, -130, 130);
        s.Taper(-70, 70, -124, 124, 22, -66, 66, -118, 100, 60, c.Top, hull, bottom: c.Under, front: c.Deep, back: c.Dark);
        s.Taper(-40, 40, 56, 100, 60, -34, 34, 60, 92, 78, c.Metal, Glass, front: Glass, back: c.Dark);       // the driver's hood at the front
        return s;
    }

    /// <summary>THE BRUISER: 200 wide, 316 long with the gun, 106 high.</summary>
    static Shape BruiserShape(Colours c)
    {
        var s = new Shape(c.Under);
        Tracks(s, c, 64, 100, 44, -130, 130);
        s.Taper(-70, 70, -124, 124, 22, -62, 62, -112, 84, 70, c.Top, H(c.Side), bottom: c.Under, front: c.Deep, back: c.Dark);   // the hull, its nose raked
        s.Box(-50, 50, 70, 78, -108, -64, c.Metal, c.Dark, back: 0);                                           // the engine deck's grille
        s.BeginPart(Turret, 0, 70, -10);
        s.Drum(0, -10, [(52, 70), (46, 98)], 8, c.Light, H(c.Top), bottom: c.Dark);                               // the round turret
        s.Drum(-18, -24, [(12, 98), (12, 106)], 6, c.Metal, c.Dark, bottom: c.Dark);                           // its hatch
        s.Box(-14, 14, 74, 94, 30, 52, c.Deep, c.Dark);                                                        // the gun's mantlet
        s.Box(-6, 6, 79, 89, 52, 170, c.Metal, c.Dark, bottom: c.Dark);                                        // the gun
        s.Box(-9, 9, 76, 92, 170, 186, c.Metal, c.Dark, front: 0);                                             // its muzzle
        return s;
    }

    /// <summary>THE MAULER: 264 wide, 390 long with the guns, 150 high.</summary>
    static Shape MaulerShape(Colours c)
    {
        var s = new Shape(c.Under);
        foreach (var (z0, z1) in new[] { (-176, -24), (24, 176) }) Tracks(s, c, 84, 132, 58, z0, z1);          // four pods
        s.Taper(-94, 94, -166, 166, 30, -84, 84, -156, 128, 92, c.Top, c.Side, bottom: c.Under, front: c.Deep, back: c.Dark);   // the slab hull
        s.Taper(-62, 62, -152, -76, 92, -50, 50, -146, -84, 130, c.Light, c.Deep, back: c.Dark);               // the power hump
        foreach (var x in new[] { -30, 30 }) s.Drum(x, -116, [(11, 130), (11, 156)], 6, c.Metal, 0, bottom: c.Metal);   // its stacks
        s.BeginPart(Turret, 0, 92, 10);
        s.Box(-60, 60, 92, 128, -50, 62, c.Light, c.Side, front: c.Deep, back: c.Dark, zt1: 48);               // the wide turret, its face raked
        s.Drum(26, -14, [(13, 128), (13, 136)], 6, c.Metal, c.Dark, bottom: c.Dark);                           // its hatch
        foreach (var sx in new[] { -1, 1 })                                                                    // two guns
        {
            s.Box(Math.Min(sx * 16, sx * 30), Math.Max(sx * 16, sx * 30), 100, 114, 56, 200, c.Metal, c.Dark, bottom: c.Dark);
            s.Box(Math.Min(sx * 13, sx * 33), Math.Max(sx * 13, sx * 33), 97, 117, 200, 216, c.Metal, c.Dark, front: 0);
        }
        return s;
    }

    /// <summary>THE LOBBER: the carrier with a fat barrel raised about 20 degrees in an open cradle, a spade behind; 178 to its muzzle's top.</summary>
    static Shape LobberShape(Colours c)
    {
        var s = Carrier(c, c.Side);
        s.Box(-60, 60, 0, 30, -150, -128, c.Metal, c.Dark, bottom: c.Dark);                                    // the spade
        s.BeginPart(Turret, 0, 60, -30);
        foreach (var sx in new[] { -1, 1 })                                                                    // the cradle's cheeks
            s.Box(Math.Min(sx * 30, sx * 44), Math.Max(sx * 30, sx * 44), 60, 112, -76, 4, c.Light, c.Side, back: c.Dark);
        s.Box(-24, 24, 64, 106, -92, -44, c.Metal, c.Dark, back: 0);                                           // the breech
        s.Hull([(-16, 74, -44), (16, 74, -44), (16, 132, 130), (-16, 132, 130)], [(-16, 106, -44), (16, 106, -44), (16, 164, 130), (-16, 164, 130)],
               c.Metal, c.Deep, bottom: c.Dark);                                                               // the barrel, raised
        s.Hull([(-22, 126, 130), (22, 126, 130), (22, 134, 152), (-22, 134, 152)], [(-22, 170, 130), (22, 170, 130), (22, 178, 152), (-22, 178, 152)],
               c.Light, c.Dark, bottom: c.Dark, front: 0);                                                     // its muzzle ring
        return s;
    }

    /// <summary>THE ROCKETEER: the carrier with a box of tubes tilted up on a pedestal; 160 high.</summary>
    static Shape RocketeerShape(Colours c)
    {
        var s = Carrier(c, H(c.Side));
        s.Box(-26, 26, 60, 86, -50, 0, c.Metal, c.Dark);                                                       // the pedestal
        s.BeginPart(Turret, 0, 86, -25);
        s.Hull([(-58, 86, -96), (58, 86, -96), (58, 112, 50), (-58, 112, 50)], [(-58, 132, -104), (58, 132, -104), (58, 158, 42), (-58, 158, 42)],
               H(c.Top), c.Light, bottom: c.Under, front: 0, back: c.Dark);                                       // the pod: its mouth dark
        foreach (var x in new[] { -20, 20 })                                                                   // the bars between its tubes
            s.Hull([(x - 3, 113, 51), (x + 3, 113, 51), (x + 3, 113.4, 53), (x - 3, 113.4, 53)], [(x - 3, 157, 43), (x + 3, 157, 43), (x + 3, 157.4, 45), (x - 3, 157.4, 45)],
                   c.Light, c.Light, bottom: c.Light, front: c.Light);
        s.Hull([(-58, 133, 47), (58, 133, 47), (58, 133.4, 49), (-58, 133.4, 49)], [(-58, 139, 46), (58, 139, 46), (58, 139.4, 48), (-58, 139.4, 48)],
               c.Light, c.Light, bottom: c.Light, front: c.Light);
        return s;
    }

    /// <summary>THE HUMMER: the carrier with a mast and a horn 140 across its mouth; 190 high.</summary>
    static Shape HummerShape(Colours c)
    {
        var s = Carrier(c, H(c.Side));
        s.Box(-18, 18, 60, 104, -66, -30, c.Metal, c.Dark);                                                    // the mast
        s.Box(-40, 40, 60, 76, -110, -70, c.Light, c.Deep, back: 0);                                           // the power pack behind it
        s.BeginPart(Turret, 0, 104, -48);
        const double Cy = 120;
        int[] R(double z, double r) => s.Ring([0, Cy, z], [0, 0, 1], r);
        int[][] horn = [R(-70, 12), R(-30, 20), R(30, 36), R(110, 70)];
        s.Tube(horn, c.Light);                                                                                 // the horn, flaring
        int[][] throat = [R(110, 62), R(40, 26)];
        s.Tube([horn[3], throat[0]], c.Metal);                                                                 // its lip
        s.Tube(throat, c.Dark);                                                                                // down its throat
        s.Face(0, throat[1]);
        s.Face(c.Dark, horn[0].Reverse().ToArray());
        return s;
    }

    /// <summary>THE BUILDER: 248 wide, 440 long, 200 to the crane's top.</summary>
    static Shape BuilderShape(Colours c)
    {
        var s = new Shape(c.Under);
        Tracks(s, c, 84, 124, 54, -220, 220);
        s.Box(-92, 92, 28, 72, -214, 214, c.Under, c.Dark, bottom: c.Under);                                   // the deck
        s.Taper(-84, 84, 118, 214, 72, -72, 72, 126, 190, 136, c.Top, c.Side, front: Glass, back: c.Dark);     // the cab, glass ahead
        s.Box(-78, 78, 72, 150, -200, 60, c.Light, c.Side, back: c.Dark, front: c.Deep);                       // the stack of folded frames
        foreach (var z in new[] { -150, -70, 10 }) s.Box(-82, 82, 72, 154, z - 5, z + 5, c.Metal, c.Metal);    // its straps
        s.Drum(56, 88, [(14, 72), (14, 196)], 6, c.Metal, c.Dark, bottom: c.Dark);                             // the crane's mast
        s.Box(48, 64, 184, 196, -170, 96, c.Light, c.Deep, bottom: c.Dark);                                    // its jib, laid back over the stack
        s.Box(53, 59, 160, 184, -168, -162, c.Dark, c.Dark);                                                   // the hook's line
        return s;
    }

    /// <summary>THE TRIPOD: 200 wide, 250 long, 104 high.</summary>
    static Shape TripodShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Taper(-40, 40, -96, 30, 40, -34, 34, -90, 12, 84, c.Top, c.Light, bottom: c.Under, front: c.Side, back: c.Dark);   // the body over the rear axle
        s.Taper(-18, 18, 30, 86, 46, -10, 10, 30, 74, 70, c.Top, c.Light, bottom: c.Under, front: c.Side);     // the spar to the front wheel
        foreach (var sx in new[] { -1, 1 })                                                                    // the fork
            s.Box(Math.Min(sx * 18, sx * 24), Math.Max(sx * 18, sx * 24), 36, 72, 84, 96, c.Metal, c.Metal, bottom: c.Dark);
        s.Taper(-26, 26, -6, 14, 84, -20, 20, -14, 2, 104, c.Metal, Glass, front: Glass, back: Glass);         // the windscreen
        s.Box(-30, 30, 84, 100, -70, -56, c.Light, c.Side, back: c.Dark);                                      // the seat back
        foreach (var sx in new[] { -1, 1 })                                                                    // the axle beam
            s.Box(Math.Min(sx * 40, sx * 60), Math.Max(sx * 40, sx * 60), 42, 54, -66, -54, c.Dark, c.Dark, bottom: c.Dark);
        s.BeginPart(Turret, 34, 84, -30);                                                                      // the gun at his right hand
        s.Box(28, 40, 84, 96, -50, -10, c.Light, c.Side, front: c.Deep);
        s.Box(31, 37, 87, 93, -10, 70, c.Dark, c.Metal);
        s.Axle(48, -60, [(-100, -60, 48), (60, 100, 48)], Tyre, c.Metal);
        s.Axle(40, 90, [(-16, 16, 40)], Tyre, c.Metal);
        return s;
    }

    /// <summary>THE LANDER: 440 wide (560 over its fins), 840 long with the ramp down, 296 to the bridge's roof.</summary>
    static Shape LanderShape(Colours c)
    {
        var s = new Shape(c.Under);
        foreach (var sx in new[] { -1, 1 })
            foreach (var z in new[] { -250, 190 })                                                             // four legs and their pads
            {
                s.Box(Math.Min(sx * 170, sx * 196), Math.Max(sx * 170, sx * 196), 14, 100, z - 13, z + 13, c.Metal, c.Dark, bottom: c.Dark);
                s.Box(Math.Min(sx * 150, sx * 216), Math.Max(sx * 150, sx * 216), 0, 14, z - 34, z + 34, c.Metal, c.Dark, bottom: c.Dark);
            }
        s.Taper(-200, 200, -370, 290, 96, -156, 156, -340, 230, 250, c.Top, c.Side, bottom: c.Under, front: c.Deep, back: c.Dark);   // the hull
        s.Taper(-150, 150, 290, 380, 110, -96, 96, 290, 330, 214, c.Top, c.Side, bottom: c.Under, front: c.Deep);                   // the blunt nose
        s.Taper(-74, 74, 70, 210, 250, -54, 54, 90, 180, 296, c.Metal, Glass, front: Glass, back: c.Dark);     // the bridge
        s.Box(-110, 110, 250, 262, -300, -60, c.Light, c.Deep);                                                // the cargo hatch on its back
        foreach (var sx in new[] { -1, 1 })                                                                    // the side fins, swept
            s.Hull(sx > 0 ? [(196, 150, -360), (280, 150, -400), (280, 150, -300), (196, 150, -200)] : [(-280, 150, -400), (-196, 150, -360), (-196, 150, -200), (-280, 150, -300)],
                   sx > 0 ? [(190, 164, -360), (280, 160, -400), (280, 160, -300), (190, 164, -200)] : [(-280, 160, -400), (-190, 164, -360), (-190, 164, -200), (-280, 160, -300)],
                   c.Light, c.Light, bottom: c.Deep, back: c.Dark);
        s.Hull([(-70, 0, 300), (70, 0, 300), (70, 0, 470), (-70, 0, 470)], [(-70, 100, 300), (70, 100, 300), (70, 8, 470), (-70, 8, 470)],
               c.Metal, c.Dark, bottom: c.Dark, back: 0);                                                      // the ramp, down
        foreach (var x in new[] { -110, 0, 110 })                                                              // three thrusters under the tail
            s.Drum(x, -300, [(52, 40), (34, 96)], 8, c.Metal, c.Dark, bottom: 0);
        return s;
    }
}
