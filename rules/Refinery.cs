namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL: THE REFINERY on the sand island (Wormie).
/// - THE LOAD: each harvester carries what it picks, its own (Entity.Load, up to Capacity; a full one takes no more). Taken
///   by the worm, its load goes with it (Planet.WormPass); the other harvesters keep theirs.
/// - THE REFINERY: a stores building ($95, the game's own type, so its door, its name and its screen are the game's) north of
///   the start (Spot; Spice.Plant puts it there). Each harvester brought within Radius of it with MinLoad or more aboard is
///   unloaded: Pay credits each into WorldState.SpiceBank. With less it is told how much it takes.
/// - THE SHELF: walk in its door and the stores' own screen opens (Store). On the sand face it sells OUR OWN GOODS, not the
///   munitions (Goods, nine cells as the stores' grid has): THE KNOCKER and eight machines. A click on the bottom row buys
///   one (none without the credits, none when the shelf is out), a click on its cell in the grid puts one of this visit's
///   back for its price, CLEAR puts all of this visit's back, AUTO does nothing, END leaves - and the machines bought stand
///   in a row east of the refinery (Deliver). StorePicture draws the names, prices, stock and the credits.
/// - THE KNOCKER: a stake that thumps the sand. K plants one where he stands (Plant; on worm sand only, on foot or from a
///   vehicle). It is the loudest thing on the sand (KnockerWeight, KnockerSpeed in the worm's shake), so the worm goes for it
///   and swallows it - one of its three meals - and leaves the harvester be meanwhile. Planet.Knockers; the card draws them.
/// Off the sand face the stores are the original's, untouched (Here is false). The numbers are first picks to tune: Dune
/// II pays 7 a load unit (research/dune2/economy.md).</summary>
public static class Refinery
{
    public const int Capacity = 20;             // powdey a harvester holds
    public const int MinLoad = 5;               // the refinery takes this much or more at a time
    public const int Pay = 7;                   // credits each
    public const int Radius = 700;              // world units from the refinery's middle: unloading
    public const int North = 900;               // the refinery stands this far north of the start
    public const int StoreType = 0x95;
    public const int MaxBank = 30000;
    public const int KnockerKey = 0x27;         // the raw key K
    public const int VehicleRounds = 99;        // rounds aboard each machine bought, for its own weapon
    public const int KnockerWeight = 60000, KnockerSpeed = 12;   // against a tank's 40000 at its speed 5
    /// <summary>OUR OWN NAMES, as the game prints them: what the harvester gathers is powdey, picked from specimens (ExtraKinds.Name), and the sand island's mode is
    /// Wormie on the menu (Menus.Zones). The code keeps its names (Spice, SpiceFlower, Sandworm, ShaiHulud).</summary>
    public const string Stuff = "powdey";

    /// <summary>One thing on the shelf: its name on the grid, its four letters on the bottom row, its price in credits, how many
    /// the shelf holds at a new game, and the type delivered (-1: the knocker, carried).</summary>
    public readonly record struct Good(string Name, string Tag, int Price, int Stock, int Type);

    public static readonly Good[] Goods =
    [
        new("Knocker", "Knok", 20, 9, -1),
        new("Harvester", "Harv", 100, 2, ExtraKinds.Harvester),
        new("Runner", "Runr", 60, 2, ExtraKinds.Runner),
        new("Tripod", "Trpd", 50, 2, ExtraKinds.Tripod),
        new("Flapper", "Flap", 150, 2, ExtraKinds.Flapper),
        new("Bruiser", "Brus", 200, 2, ExtraKinds.Bruiser),
        new("Mauler", "Maul", 350, 1, ExtraKinds.Mauler),
        new("Lobber", "Lobr", 250, 1, ExtraKinds.Lobber),
        new("Rocketeer", "Rokt", 250, 1, ExtraKinds.Rocketeer),
    ];

    /// <summary>The game is on the sand island: its stores are the refinery's shelf.</summary>
    public static bool Here(WorldState s) => s.Planet is { } p && p.Current == SandZone.Face && p.Faces[p.Current].Sand is not null;

    /// <summary>Where the refinery stands: north of the Shai Hulud start.</summary>
    public static (int X, int Z) Spot(SandZone zone)
    {
        var (x, z) = ShaiHulud.StartSpot(zone);
        return (x, z + North);
    }

    /// <summary>A new game on the sand island: the shelf full, nothing banked or carried (the harvesters start empty:
    /// their records' byte $0F is 0).</summary>
    public static void NewGame(WorldState s)
    {
        for (var i = 0; i < Goods.Length; i++) s.ShelfStock[i] = Goods[i].Stock;
        s.SpiceBank = s.SpiceKnockers = s.ShelfDelivered = 0;
        Array.Clear(s.SpiceBought);
    }

    /// <summary>The powdey aboard the live harvesters, all of them together (the store's screen; parked far off, written
    /// back to the grid, they are not counted).</summary>
    public static int Aboard(WorldState s) => s.Entities.All.Where(e => e.Alive && e.W(4) == ExtraKinds.Harvester).Sum(e => e.Load);

    public static void Say(WorldState s, string line) => s.Panel.Text.Print(System.Text.Encoding.ASCII.GetBytes("]" + line + "*"));

    /// <summary>Once a pass on the sand face (Planet.Pass): each live harvester within Radius of the refinery with MinLoad or
    /// more aboard is unloaded, its own load paid for; one with less is told once, as it comes in.</summary>
    public static void Pass(WorldState s)
    {
        if (!Here(s)) return;
        var (rx, rz) = Spot(s.Planet!.Faces[s.Planet.Current].Sand!);
        bool paid = false, little = false;
        foreach (var e in s.Entities.All)
        {
            if (!e.Alive || e.W(4) != ExtraKinds.Harvester) continue;
            if (Math.Max(Math.Abs(e.UW(0x4A) - rx), Math.Abs(e.UW(0x4E) - rz)) > Radius) continue;
            if (e.Load <= 0) continue;
            if (e.Load < MinLoad) { little = true; continue; }
            s.SpiceBank = Math.Min(MaxBank, s.SpiceBank + e.Load * Pay);
            Say(s, $"{e.Load} {Stuff} processed: {s.SpiceBank} credits");
            e.Load = 0;
            paid = true;
        }
        var came = little && !s.SpiceAtRefinery;                             // keyed on a too-light one near: an empty one parked by it does not hush the line
        s.SpiceAtRefinery = little;
        if (paid) s.SpiceFullTold = false;
        else if (came) Say(s, $"The refinery takes {MinLoad} {Stuff} or more");
    }

    /// <summary>K: a knocker into the sand where he stands - when he has one, and only on sand the worm can reach.</summary>
    public static void Plant(WorldState s)
    {
        var p = s.Planet!;
        var me = s.Entities.All[0];
        if (!me.Alive || s.InsideView) return;
        if (s.SpiceKnockers <= 0) { Say(s, "You have no knocker"); return; }
        int x = me.UW(0x4A), z = me.UW(0x4E);
        if (!p.Faces[p.Current].Sand!.IsWormSand(x, z)) { Say(s, "A knocker needs open sand"); return; }
        s.SpiceKnockers--;
        p.Knockers.Add((x, z));
        Say(s, $"Knocker planted: {s.SpiceKnockers} left");
    }

    /// <summary>The store's screen opens (Store.Open): nothing bought this visit yet.</summary>
    public static void Opened(WorldState s) => Array.Clear(s.SpiceBought);

    /// <summary>The bottom row's cell i was clicked: one of good i bought, when the shelf has one and the bank its price.</summary>
    public static void Buy(WorldState s, int i)
    {
        if (i >= Goods.Length || s.ShelfStock[i] <= 0 || s.SpiceBank < Goods[i].Price) return;
        s.SpiceBank -= Goods[i].Price;
        s.ShelfStock[i]--;
        s.SpiceBought[i]++;
        if (Goods[i].Type < 0) s.SpiceKnockers++;
    }

    /// <summary>The grid's cell i was clicked: one of this visit's good i back on the shelf, its price paid back.</summary>
    public static void PutBack(WorldState s, int i)
    {
        if (i >= Goods.Length || s.SpiceBought[i] <= 0) return;
        s.SpiceBank = Math.Min(MaxBank, s.SpiceBank + Goods[i].Price);
        s.ShelfStock[i]++;
        s.SpiceBought[i]--;
        if (Goods[i].Type < 0) s.SpiceKnockers--;
    }

    /// <summary>END (Store.Close): each machine bought this visit stands in a row east of the refinery, 380 apart, the row
    /// going on from the last delivery's. Map records in the face's grid, as the ones planted at the start.</summary>
    public static void Deliver(WorldState s)
    {
        if (!Here(s)) return;
        var (rx, rz) = Spot(s.Planet!.Faces[s.Planet.Current].Sand!);
        for (var i = 0; i < Goods.Length; i++)
        {
            var g = Goods[i];
            if (g.Type < 0) continue;
            for (; s.SpiceBought[i] > 0; s.SpiceBought[i]--)
            {
                int x = rx + 500 + 380 * (s.ShelfDelivered % 8), z = rz - 150 - 420 * (s.ShelfDelivered / 8 % 4);
                s.ShelfDelivered++;
                var energy = g.Type is ExtraKinds.Harvester or ExtraKinds.Mauler ? 40 : g.Type is ExtraKinds.Bruiser or ExtraKinds.Lobber or ExtraKinds.Rocketeer ? 30 : 15;
                var rec = Spice.Record(g.Type, x, s.Ground.Height((ushort)x, (ushort)z), z, energy, fuel: 0x40, heading: 0);
                rec[0x0E] = VehicleRounds;                                      // its own weapon's rounds (the record's +$32; 99 in the world files)
                StartState.StoreRecord(s.Grid, s.Overflow, rec);
                Say(s, $"Your {g.Name.ToLowerInvariant()} stands east of the refinery");
            }
        }
        Array.Clear(s.SpiceBought);
    }
}
