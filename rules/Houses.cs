namespace Hunter.Rules;

/// <summary>THE COMMAND GAME: whose colours a unit or a building wears. Every one has a house, as each does in Dune II
/// (o.houseID): the player's is Atreides, the computer's the one its scenario file has (Mission.House). Two of the files set
/// more than one house against the player, and two more send another's troopers late (Mission.Sent): those have their own on
/// the entity, the building, and whatever carries them. The picture only: the rules go by the side.
/// - A HOUSE IS KEPT as 0, the side's own, or its number + 1. What a yard places, a factory delivers or an MCV sets up is of
///   the maker's; a lost building built again is of the house it was.
/// - ON THE MAP it rides the record's byte $0F under the side bit; a harvester's load is there, so its rides byte $0E, the
///   rounds, which a harvester has no gun for (Rides + the number + 1).</summary>
public static class Houses
{
    public const int Harkonnen = 0, Atreides = 1, Ordos = 2, Fremen = 3, Sardaukar = 4;
    const int Rides = 120;

    /// <summary>A side's own house.</summary>
    public static int Main(WorldState s, int side) => side == 0 ? Atreides : s.Sortie?.House ?? Harkonnen;

    /// <summary>What the picture is told: 0 no house at all (every other game), else the house's number + 1.</summary>
    public static int Look(WorldState s, int side, int house) => !s.Commander ? 0 : house != 0 ? house : Main(s, side) + 1;
    public static int Look(WorldState s, Entity e) => Look(s, e.Side, e.House);
    internal static int Look(WorldState s, byte[] rec, int at, int type) => Look(s, rec[at + 0x0F] >> 7, Of(rec, at, type));

    /// <summary>The house a map record holds.</summary>
    internal static int Of(byte[] rec, int at, int type) =>
        type != ExtraKinds.Harvester ? rec[at + 0x0F] & 0x7F : rec[at + 0x0E] is > Rides and <= Rides + Sardaukar + 1 ? rec[at + 0x0E] - Rides : 0;

    /// <summary>The house into a map record that has its side, load and rounds.</summary>
    internal static void Put(byte[] rec, int at, int type, int house)
    {
        if (type != ExtraKinds.Harvester) rec[at + 0x0F] = (byte)(rec[at + 0x0F] & 0x80 | house);
        else if (house != 0) rec[at + 0x0E] = (byte)(Rides + house);
    }
}
