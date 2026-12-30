namespace Hunter.Rules;

/// <summary>room for types past the original's 175. The program holds $00-$AE at
/// $D45E + type * $34 (re/kind_fields.txt); right after it, where $AF's record would be, is the copy-protection code. So
/// the port keeps its own copy of the table (GameData.Kinds): the original's 175 records byte for byte, then ours. Every
/// kind read goes through it (Arms.Kind, LivingWorld, Games, Pregame, Hunt, StartState's builder).
/// - THE HARVESTER ($AF): a vehicle you drive. Its record starts as the truck's ($00) - flags (a road vehicle you can get
///   in, burns fuel), its sound, fuel, boarding and box (the rules keep the truck's objfile models; the card draws our
///   own crawler, DuneModels.Own.cs) - then slower (top speed 4, the truck's 6) and tougher (energy 40, the truck's 20).
/// - THE SPICE FLOWER ($B0): the red flower's ($77) record with its ghost bit (21) off, so a touch registers: a harvester
///   that touches one takes it (Spice.Touch), anything else goes straight through as through any flower. Only on the sand
///   face (Spice.Plant). The card draws it blue-black.
/// - THE RUNNER ($B1): OUR OWN scout buggy (the card draws DuneModels.Own.cs's runner), a vehicle you drive. Its record is
///   the jeep's ($0D) as it is - flags, sound, fuel, speed, boarding and box (the rules keep the jeep's objfile models). One
///   stands by the Shai Hulud start (Spice.Plant).
/// - THE FLAPPER ($B2): OUR OWN dragonfly (DuneModels.Own.cs's flapper), flown as the helicopter ($05) whose record it has
///   whole. One stands by the start, west of him. Its wings do not beat yet (no channel drives them).
/// - THE WING ($B8): OUR OWN flying crane (DuneModels.Own.cs's wing), the helicopter's record ($05). Nobody flies it: Ferry
///   places it each pass and it carries harvesters, as Dune II's carryall. Never a map record.
/// - THE TRIPOD ($B3, the jeep's record), THE BRUISER, THE LOBBER and THE ROCKETEER ($B4, $B6, $B7: the tank's, $03) and THE
///   MAULER ($B5: the other tank's, $04, with twice the energy): OUR OWN, bought at the refinery (Refinery.Goods) and
///   delivered beside it. They drive and shoot as the Hunter vehicle whose record they have.
/// - THE RIFLEMAN ($C3) and THE BAZOOKA MAN ($C4): the command game's men on foot, Hunter's rifle and bazooka soldiers'
///   records ($1F, $2E) with no plan of their own - Orders moves them and has them fire.
/// The kind word of an extra type carries on the type table's last class (11, from $AE): (type - $AE) &lt;&lt; 8 | 11, so a
/// map record's rec[0] + Types[rec[1]] gives the type back as for any original one; past 256 of them the classes go on,
/// 12, 13, ... each 256 types on (TypeBase). Nothing reads the class byte. NO CEILING: types are full words everywhere the port reads them
/// (+$04, not its low byte), the kill counts and the save's extension are sized by End, so End can grow past 256.</summary>
public static class ExtraKinds
{
    public const int Original = 0xAF;            // the program's own types: $00-$AE
    public const int Harvester = 0xAF, SpiceFlower = 0xB0, Runner = 0xB1, Flapper = 0xB2,
        Tripod = 0xB3, Bruiser = 0xB4, Mauler = 0xB5, Lobber = 0xB6, Rocketeer = 0xB7, Wing = 0xB8;
    /// <summary>The command game's buildings (Structures): the stores' record ($95) each - a box to hit, hit points, no driver.</summary>
    public const int Yard = 0xB9, Windtrap = 0xBA, Silo = 0xBB, Barracks = 0xBC, LightFactory = 0xBD, HeavyFactory = 0xBE, HiTech = 0xBF,
        Turret = 0xC0, RocketTurret = 0xC1, Outpost = 0xC2;
    /// <summary>The command game's men on foot (Orders, the barracks): Hunter's own soldiers' records with no plan of their
    /// own - the rifleman the rifle soldier's ($1F: bullets), the bazooka man the bazooka soldier's ($2E: shells). They take
    /// orders as the machines do, and are no vehicle: nobody gets in.</summary>
    public const int Rifleman = 0xC3, BazookaMan = 0xC4;
    /// <summary>The command game's wall (Structures): a building of one square that only stands in the way.</summary>
    public const int Wall = 0xC5;
    /// <summary>The builder, a construction yard on tracks (Structures.Deploy): the truck's record, slower; and the repair bay.</summary>
    public const int Builder = 0xC6, RepairBay = 0xC7;
    /// <summary>The palace, and the Ordos palace's saboteur (Palace): a man on foot with no gun.</summary>
    public const int Palace = 0xC8, Saboteur = 0xC9;
    /// <summary>The Death Hand in the air (Shots): Hunter's air to surface missile ($58) as a type of its own, so the picture can
    /// draw it big (UnitSize). A shot, no vehicle.</summary>
    public const int DeathHand = 0xCA;
    /// <summary>A rocket on its way to an aircraft (Shots.Trail), a picture: the missile ($58) and a trooper's shell ($53) as
    /// types of their own, drawn bigger (UnitSize) to be seen in the air. Shots, no vehicles.</summary>
    public const int AirRocket = 0xCB, AirShell = 0xCC;
    /// <summary>One past the last type.</summary>
    public const int End = 0xCD;
    static bool IsShot(int type) => type is DeathHand or AirRocket or AirShell;
    public static bool IsBuilding(int type) => type >= Yard && type <= Outpost || type is Wall or RepairBay or Palace;
    public static bool IsOnFoot(int type) => type is Rifleman or BazookaMan or Saboteur;
    /// <summary>It fires bullets (or a man's shell) from close by, not a tank's shell from 500: the men, the runner, the tripod.</summary>
    public static bool FiresClose(int type) => IsOnFoot(type) || type is Runner or Tripod;
    /// <summary>THE COMMAND GAME'S GUN ON A LIGHT MACHINE (Dune II's trike and quad): the shot the runner fires (bullets, 2 a
    /// hit) and the tripod (tracer bullets, 5); 0 for any other type. Given to the record when it is woken there
    /// (StartState.Spawn) with the rifle soldier's time between shots - the kind itself stays the jeep's, so the runner a
    /// soldier drives in the other games has none. LightRange: how near its foe's box it fires from, that soldier's 200.</summary>
    public static int LightShot(int type) => type == Runner ? 0x52 : type == Tripod ? 0x5F : 0;
    public const int LightRange = 200, LightReload = 32;
    public const int At = 0xD45E, Size = 0x34;
    const int LastClass = 11, ClassBase = 0xAE;

    public static bool Is(int type) => type >= Original && type < End;

    /// <summary>A record of this type is a vehicle a driver sits in - the original's test (type below $1E: "not in a vehicle"
    /// at $2FE8, "boarded a X" at $2EA0, a fall at $2C92) and the harvester. The original's tests that read "past the
    /// people and items: an end" ($2EC4 type >= $35) skip it the same way (IsEnd).</summary>
    public static bool IsVehicle(int type) => type < 0x1E || (Is(type) && type != SpiceFlower && !IsShot(type) && !IsBuilding(type) && !IsOnFoot(type));

    /// <summary>The player's record became an end - an explosion, a grave ($2EC4: type $35 or more) - not the harvester.</summary>
    public static bool IsEnd(int type) => type >= 0x35 && !(Is(type) && type != SpiceFlower && !IsShot(type) && !IsBuilding(type));

    /// <summary>The kind word of an extra type (KindForType's carry-on): index &lt;&lt; 8 | class.</summary>
    public static int KindWord(int type) { var (i, c) = RecordKind(type); return i << 8 | c; }

    /// <summary>A map record's first two bytes for a type (its kind word): class 11 from $AE, then a class every 256 types.</summary>
    public static (byte Index, byte Class) RecordKind(int type) => ((byte)((type - ClassBase) % 256), (byte)(LastClass + (type - ClassBase) / 256));

    /// <summary>The type a record's class starts at ($81BA's word for the program's 0-11; ours, 256 types each, from 12 on -
    /// the program's word 12 is the walk's end mark $7FFF, never a record's class).</summary>
    public static int TypeBase(byte[] main, int cls) =>
        cls <= LastClass ? main[0x81BA - 0x800 + cls * 2] << 8 | main[0x81BA - 0x800 + cls * 2 + 1] : ClassBase + (cls - LastClass) * 256;

    /// <summary>How many types the port's per-type tables hold (the kill counts, the save's): every type, at least the original's 256 bytes.</summary>
    public static int Slots => Math.Max(256, End);

    /// <summary>The type's name as the game prints it (the names list, Text table 1), for the extra types.</summary>
    public static string? Name(int type) => type switch { Harvester => "harvester", SpiceFlower => "specimen", Runner => "trike", Flapper => "ornithopter",
        Tripod => "quad", Bruiser => "tank", Mauler => "devastator", Lobber => "siege tank", Rocketeer => "launcher", Wing => "carryall",
        Yard => "construction yard", Windtrap => "windtrap", Silo => "spice silo", Barracks => "barracks", LightFactory => "light factory",
        HeavyFactory => "heavy factory", HiTech => "hi-tech factory", Turret => "turret", RocketTurret => "rocket turret", Outpost => "outpost",
        Rifleman => "soldier", BazookaMan => "trooper", Wall => "wall", Builder => "MCV", RepairBay => "repair bay", Palace => "palace", Saboteur => "saboteur", DeathHand => "Death Hand", _ => null };

    /// <summary>OUR OWN machines' place in the card's list of them (godot DuneModels.Own, the order PutOwn appends them: runner,
    /// wing, flapper, bruiser, mauler, lobber, rocketeer, hummer, builder, tripod, lander, knocker), -1 for any other type: the
    /// card draws a record of the type as that model (GpuWorld.ExtraModel).</summary>
    public static int OwnIndex(int type) => type switch { Runner => 0, Wing => 1, Flapper => 2, Bruiser => 3, Mauler => 4, Lobber => 5, Rocketeer => 6, Tripod => 9,
        Yard => 12, Windtrap => 13, Silo => 14, Barracks => 15, LightFactory => 16, HeavyFactory => 17, HiTech => 18, Turret => 19, RocketTurret => 20, Outpost => 21,
        Wall => 22, Builder => 8, RepairBay => 23, Palace => 24, _ => -1 };
    /// <summary>The knocker's place in that list (Refinery: the planted lure, no record of its own).</summary>
    public const int KnockerIndex = 11;

    /// <summary>The whole table: the program's 175 records, then the extra ones.</summary>
    public static byte[] Table(byte[] main)
    {
        var t = new byte[End * Size];
        Array.Copy(main, At - 0x800, t, 0, Original * Size);
        Make(t, Harvester, from: 0x00, r =>
        {
            Word(r, 0x0A, 40);                   // energy: twice the truck's
            Word(r, 0x12, 4);                    // top speed: the truck's 6, a tank's 5 - it is a slow, heavy thing
            Word(r, 0x32, 30);                   // kill score: the truck's 20
        });
        Make(t, SpiceFlower, from: 0x77, r =>
        {
            var flags = (r[0] << 24 | r[1] << 16 | r[2] << 8 | r[3]) & ~(1 << 21);   // not a ghost: its touch counts
            r[0] = (byte)(flags >> 24); r[1] = (byte)(flags >> 16); r[2] = (byte)(flags >> 8); r[3] = (byte)flags;
        });
        Make(t, Runner, from: 0x0D, _ => { });   // the jeep's, whole (its gun in the command game: LightShot)
        Make(t, Flapper, from: 0x05, _ => { });  // the helicopter's, whole
        Make(t, Tripod, from: 0x0D, _ => { });   // the jeep's
        Make(t, Bruiser, from: 0x03, _ => { });  // the tanks' ($03, $04): they drive and fire as Hunter's
        Make(t, Mauler, from: 0x04, r => Word(r, 0x0A, 2 * (r[0x0A] << 8 | r[0x0B])));   // twice its tank's energy
        Make(t, Lobber, from: 0x03, _ => { });
        Make(t, Rocketeer, from: 0x03, _ => { });
        Make(t, Wing, from: 0x05, _ => { });     // the helicopter's: Ferry flies it itself
        for (var b = Yard; b <= Outpost; b++) Make(t, b, from: 0x95, _ => { });   // the stores'
        Make(t, Rifleman, from: 0x1F, OnOrders);
        Make(t, BazookaMan, from: 0x2E, OnOrders);
        Make(t, Wall, from: 0x95, _ => { });     // the stores', as the other buildings
        Make(t, RepairBay, from: 0x95, _ => { });
        Make(t, Palace, from: 0x95, _ => { });
        Make(t, Saboteur, from: 0x1F, OnOrders);
        Make(t, DeathHand, from: 0x58, _ => { });
        Make(t, AirRocket, from: 0x58, _ => { });
        Make(t, AirShell, from: 0x53, _ => { });
        Make(t, Builder, from: 0x00, r => Word(r, 0x12, 3));   // the truck's, at half its speed: a yard on tracks
        return t;
    }

    /// <summary>A Hunter soldier's record for a man who takes orders: no plan of his own (+$1A; with one he would go for the
    /// player's record) and nothing he notices (+$1D, the mask); his model the olive soldier's (+$05: 1; the other side's
    /// is given when he is woken, StartState).</summary>
    static void OnOrders(byte[] r)
    {
        Word(r, 0x1A, 0);
        r[0x1D] = 0;
        r[0x05] = 1;
    }

    static void Make(byte[] t, int type, int from, Action<byte[]> change)
    {
        Array.Copy(t, from * Size, t, type * Size, Size);
        var r = new byte[Size];
        Array.Copy(t, type * Size, r, 0, Size);
        change(r);
        r.CopyTo(t, type * Size);
    }

    static void Word(byte[] r, int off, int v) { r[off] = (byte)(v >> 8); r[off + 1] = (byte)v; }
}
