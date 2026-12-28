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
/// - TWO PLAYERS (WorldState.Duel): a refinery, a shelf and a bank each. A refinery pays its owner for whatever harvester stands
///   by it, the rival's too, and its door is its owner's alone. The one whose refinery is destroyed loses (Destroyed).
/// Off the sand face the stores are the original's, untouched (Here is false). The numbers are first picks to tune: Dune
/// II pays 7 a load unit (research/dune2/economy.md).</summary>
public static class Refinery
{
    public const int Capacity = 20;             // powdey a harvester holds
    public const int MinLoad = 5;               // the refinery takes this much or more at a time
    /// <summary>THE COMMAND GAME, Dune II's money (research/dune2/economy.md, script/unit.c Script_Unit_Harvest): a harvester
    /// holds 100; a specimen is one level of a spice square, about 16 load; each load unit pays Pay (7), so a full harvester
    /// pays 700; each side starts with StartMoney (the scenario files give 1000 to 2000).</summary>
    public const int DuneCapacity = 100, PerSpecimen = 16, StartMoney = 1000;

    /// <summary>What a harvester holds in this game, and what a specimen adds to its load.</summary>
    public static int CapacityOf(WorldState s) => s.Commander ? DuneCapacity : Capacity;
    public static int Picked(WorldState s) => s.Commander ? PerSpecimen : 1;
    public const int Pay = 7;                   // credits each
    public const int Radius = 700;              // world units from the refinery's middle: unloading
    public const int North = 900;               // the refinery stands this far north of the start
    public const int StoreType = 0x95;
    public const int MaxBank = 30000;
    public const int KnockerKey = 0x27;         // the raw key K
    public const int VehicleRounds = 99;        // rounds aboard each machine bought, for its own weapon
    /// <summary>TWO PLAYERS: a refinery's hit points - about twenty tank shells (31 each) or three hundred bullets (2 each) - and the
    /// blanks the game goes on after one falls (50 a second). First picks.</summary>
    public const int DuelEnergy = 600, ShowFor = 400;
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

    /// <summary>Player n's refinery.</summary>
    public static (int X, int Z) Spot(WorldState s, int n)
    {
        var (x, z) = ShaiHulud.Base(s.Planet!.Faces[s.Planet.Current].Sand!, n, s.Sides > 1);
        return (x, z + North);
    }

    /// <summary>Side n's refinery nearest (x, z): the command game's are the buildings that stand (Structures), so none when
    /// the last is gone and each one the yard builds counts; any other game's the one at its base.</summary>
    public static (int X, int Z)? Home(WorldState s, int n, int x, int z)
    {
        if (!s.Commander) return Spot(s, s.Sides > 1 ? n : 0);
        (int X, int Z)? best = null; var bd = int.MaxValue;
        foreach (var b in Structures.Of(s, n))
            if (b.Kind == Structures.Kind.Refinery && Math.Max(Math.Abs(b.X - x), Math.Abs(b.Z - z)) is var d && d < bd) (best, bd) = ((b.X, b.Z), d);
        return best;
    }

    /// <summary>TWO PLAYERS: whose refinery stands here - the nearer base's.</summary>
    public static int OwnerOf(WorldState s, Entity e)
    {
        int Off(int n) { var (x, z) = Spot(s, n); return Math.Max(Math.Abs(e.UW(0x4A) - x), Math.Abs(e.UW(0x4E) - z)); }
        return Off(0) <= Off(1) ? 0 : 1;
    }

    /// <summary>TWO PLAYERS: a refinery was destroyed (Vehicles.End) - its owner has lost. The first one to fall decides it.</summary>
    public static void Destroyed(WorldState s, Entity e)
    {
        if (s.Sides < 2 || s.Winner >= 0 || !Here(s)) return;
        var lost = OwnerOf(s, e);
        (s.Winner, s.WonAt) = (1 - lost, s.BlankCount);
        Say(s, "Your refinery is gone. You lose", lost);
        Say(s, "You destroyed their refinery. You win!", 1 - lost);
    }

    /// <summary>TWO PLAYERS: the game is won and has been shown long enough (GameView goes back to the menus).</summary>
    public static bool Over(WorldState s) => s.Winner >= 0 && s.BlankCount - s.WonAt >= ShowFor;

    /// <summary>A new game on the sand island: the shelf full, nothing banked or carried (the harvesters start empty:
    /// their records' byte $0F is 0).</summary>
    public static void NewGame(WorldState s)
    {
        for (var n = 0; n < s.Sides; n++)
        {
            var me = s.PlayerAt(n);
            for (var i = 0; i < Goods.Length; i++) me.ShelfStock[i] = Goods[i].Stock;
            me.SpiceBank = me.SpiceKnockers = me.ShelfDelivered = 0;
            if (s.Commander) me.SpiceBank = s.Sortie is { } m ? (n == 0 ? m.Money : m.RivalMoney) : StartMoney;
            if (s.Commander && n == 0) (s.NoSilo, s.HouseClock, s.PowerClock) = (me.SpiceBank, 0, 0);   // (scenario.c: g_playerCreditsNoSilo = the player's starting credits)
            Array.Clear(me.SpiceBought);
        }
    }

    /// <summary>The powdey aboard the live harvesters, all of them together (the store's screen; parked far off, written
    /// back to the grid, they are not counted).</summary>
    public static int Aboard(WorldState s) => s.Entities.All.Where(e => e.Alive && e.W(4) == ExtraKinds.Harvester).Sum(e => e.Load);

    /// <summary>A line in player n's message box.</summary>
    public static void Say(WorldState s, string line, int n = 0)
    {
        if (n >= s.Players) return;                                          // the computer's side reads nothing
        (n == 0 ? s.Panel : s.Panel2 ?? s.Panel).Text.Print(System.Text.Encoding.ASCII.GetBytes("]" + line + "*"));
    }

    /// <summary>A harvester's top speed with this load: Dune II's speed x (255 - percent full) / 256 (unit.c Unit_SetSpeed),
    /// about 61% when full. Our speeds are whole and few - 4 goes 3.03 units a pass, 3 goes 2 - so it is 4 while that
    /// factor is over 5/6 (a load under 9) and 3 from there on: 66% of its pace.</summary>
    public static int TopSpeed(int load, int capacity = Capacity) => (255 - 100 * Math.Min(load, capacity) / capacity) * 6 > 256 * 5 ? 4 : 3;

    /// <summary>Once a pass on the sand face (Planet.Pass): each live harvester within Radius of the refinery with MinLoad or
    /// more aboard is unloaded, its own load paid for; one with less is told once, as it comes in.</summary>
    public static void Pass(WorldState s)
    {
        if (!Here(s)) return;
        foreach (var e in s.Entities.All)                                    // Dune II: the fuller it is, the slower it drives
            if (e.Alive && e.W(4) == ExtraKinds.Harvester) e.SetW(0x36, TopSpeed(e.Load, CapacityOf(s)));
        for (var n = 0; n < s.Sides; n++) Pay1(s, n);
    }

    static void Pay1(WorldState s, int n)
    {
        var (rx, rz) = Spot(s, n);
        var fixedSpot = (rx, rz);
        var me = s.PlayerAt(n);
        bool paid = false, little = false;
        foreach (var e in s.Entities.All)
        {
            if (!e.Alive || e.W(4) != ExtraKinds.Harvester) continue;
            if (s.Commander)                                                 // the command game: its own side's refinery that stands, the nearest
            {
                if (e.Side != n || Home(s, n, e.UW(0x4A), e.UW(0x4E)) is not var (hx, hz)) continue;
                (rx, rz) = (hx, hz);
            }
            else (rx, rz) = fixedSpot;
            if (Math.Max(Math.Abs(e.UW(0x4A) - rx), Math.Abs(e.UW(0x4E) - rz)) > Radius) continue;
            if (e.Load <= 0) continue;
            if (e.Load < MinLoad) { little = true; continue; }
            me.SpiceBank = Math.Min(MaxBank, me.SpiceBank + e.Load * Pay);   // (the command game: what is over the storage goes at the side's next house tick, Structures.House)
            Say(s, $"{e.Load} {Stuff} processed: {me.SpiceBank} credits", n);
            e.Load = 0;
            paid = true;
        }
        var came = little && !me.SpiceAtRefinery;                            // keyed on a too-light one near: an empty one parked by it does not hush the line
        me.SpiceAtRefinery = little;
        if (paid) s.SpiceFullTold = -1;
        else if (came) Say(s, $"The refinery takes {MinLoad} {Stuff} or more", n);
    }

    /// <summary>K: a knocker into the sand where he stands - when he has one, and only on sand the worm can reach.</summary>
    public static void Plant(WorldState s, int n = 0)
    {
        var p = s.Planet!;
        var me = s.Entities.All[n];
        var own = s.PlayerAt(n);
        if (!me.Alive || s.InsideView) return;
        if (own.SpiceKnockers <= 0) { Say(s, "You have no knocker", n); return; }
        int x = me.UW(0x4A), z = me.UW(0x4E);
        if (!p.Faces[p.Current].Sand!.IsWormSand(x, z)) { Say(s, "A knocker needs open sand", n); return; }
        own.SpiceKnockers--;
        p.Knockers.Add((x, z));
        Say(s, $"Knocker planted: {own.SpiceKnockers} left", n);
    }

    /// <summary>The store's screen opens (Store.Open): nothing bought this visit yet.</summary>
    public static void Opened(WorldState s) => Array.Clear(s.PlayerAt(s.Visitor).SpiceBought);

    /// <summary>The bottom row's cell i was clicked: one of good i bought, when the shelf has one and the bank its price.</summary>
    public static void Buy(WorldState s, int i)
    {
        var me = s.PlayerAt(s.Visitor);
        if (i >= Goods.Length || me.ShelfStock[i] <= 0 || me.SpiceBank < Goods[i].Price) return;
        me.SpiceBank -= Goods[i].Price;
        me.ShelfStock[i]--;
        me.SpiceBought[i]++;
        if (Goods[i].Type < 0) me.SpiceKnockers++;
    }

    /// <summary>The grid's cell i was clicked: one of this visit's good i back on the shelf, its price paid back.</summary>
    public static void PutBack(WorldState s, int i)
    {
        var me = s.PlayerAt(s.Visitor);
        if (i >= Goods.Length || me.SpiceBought[i] <= 0) return;
        me.SpiceBank = Math.Min(MaxBank, me.SpiceBank + Goods[i].Price);
        me.ShelfStock[i]++;
        me.SpiceBought[i]--;
        if (Goods[i].Type < 0) me.SpiceKnockers--;
    }

    /// <summary>END (Store.Close): each machine bought this visit stands in a row east of the refinery, 380 apart, the row
    /// going on from the last delivery's. Map records in the face's grid, as the ones planted at the start.</summary>
    public static void Deliver(WorldState s)
    {
        if (!Here(s)) return;
        var me = s.PlayerAt(s.Visitor);
        var (rx, rz) = Spot(s, s.Visitor);
        for (var i = 0; i < Goods.Length; i++)
        {
            var g = Goods[i];
            if (g.Type < 0) continue;
            for (; me.SpiceBought[i] > 0; me.SpiceBought[i]--)
            {
                int x = rx + 500 + 380 * (me.ShelfDelivered % 8), z = rz - 150 - 420 * (me.ShelfDelivered / 8 % 4);
                if (s.Commander) (x, z) = Commander.RockPlace(s, s.Visitor, me.ShelfDelivered);   // the command game: on the rock, where the worm cannot come
                me.ShelfDelivered++;
                var energy = g.Type is ExtraKinds.Harvester or ExtraKinds.Mauler ? 40 : g.Type is ExtraKinds.Bruiser or ExtraKinds.Lobber or ExtraKinds.Rocketeer ? 30 : 15;
                var rec = Spice.Record(g.Type, x, s.Ground.Height((ushort)x, (ushort)z), z, energy, fuel: 0x40, heading: 0);
                rec[0x0E] = VehicleRounds;                                      // its own weapon's rounds (the record's +$32; 99 in the world files)
                if (s.Commander) rec[0x0F] = (byte)(s.Visitor << 7);            // whose it is
                StartState.StoreRecord(s.Grid, s.Overflow, rec);
                Say(s, $"Your {g.Name.ToLowerInvariant()} stands east of the refinery", s.Visitor);
            }
        }
        Array.Clear(me.SpiceBought);
    }
}
