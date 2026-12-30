namespace Hunter.Rules;

/// <summary>THE COMMAND GAME's units as big on the map as Dune II draws its own: how many times its model's size each is drawn
/// (the overhead view, the card's place.gdshaderinc big_of). Only the picture: a unit's square (Squares) is the same for all.
/// Worked out from Dune II's own pictures, 16 pixels to a square, against the length of our model (a model's unit is half a
/// map unit):
/// - a machine's from the picture that shows it side on, hull and turret laid together as viewport.c lays them: the tank 15
///   pixels long, the siege tank and the devastator 16, the launcher 13, the quad and the trike 14, the harvester 21, the
///   MCV 24;
/// - a man's from his height, 6 to 7;
/// - a flier's from the area of its picture, our wings being wider and thinner than theirs: the carryall 20 x 19, the
///   ornithopter 23 x 16;
/// - the Death Hand, OURS: a square long (Dune II's picture of it is in a frame of 24 pixels);
/// - a rocket on its way to an aircraft, OURS: five times, the missile near half a square long.</summary>
public static class UnitSize
{
    public static readonly (int Type, float Times)[] All =
    [
        (ExtraKinds.Bruiser, 3.04f), (ExtraKinds.Lobber, 3.39f), (ExtraKinds.Mauler, 2.61f), (ExtraKinds.Rocketeer, 3.20f),
        (ExtraKinds.Tripod, 3.76f), (ExtraKinds.Runner, 3.58f), (ExtraKinds.Harvester, 3.45f), (ExtraKinds.Builder, 3.49f),
        (ExtraKinds.Rifleman, 3.4f), (ExtraKinds.BazookaMan, 3.4f), (ExtraKinds.Saboteur, 3.4f), (ExtraKinds.DeathHand, 11f), (ExtraKinds.AirRocket, 5f), (ExtraKinds.AirShell, 5f), (ExtraKinds.Wing, 2.39f), (ExtraKinds.Flapper, 2.86f),
    ];
}
