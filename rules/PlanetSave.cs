namespace Hunter.Rules;

/// <summary>What a save carries of the planet (PlanetSave): which face the game is on, the grown faces' records (the
/// played world's ride the original's block), the harvest and the worms.</summary>
public sealed record SavedPlanet(int Current, int Spice, int WormMeals, int WormAway, byte[]? Worm, byte[]? Departing,
    List<SavedFace> Faces)
{
    /// <summary>Refinery's words (null in a save from before them): the knockers carried, the machines delivered, the shelf's
    /// ten stocks, how many knockers are planted, then each one's x and z.</summary>
    public int[]? Shelf { get; init; }
    /// <summary>The faces he may cross onto, a bit a face (null in a save from before it: the planet's default pair).</summary>
    public int? Open { get; init; }
}

/// <summary>A grown face's records: its grid's used slots (offset, 16 bytes) and its roomy extras.</summary>
public sealed record SavedFace(int Index, List<(int At, byte[] Rec)> Slots, Dictionary<int, byte> FuelLow, Dictionary<int, List<byte[]>> Overflow);

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (PLANET step 5, saves): the planet in a save. Its own block after the original's (and after
/// the roomy extension when there is one), laid out as that one: tag "HUNTPLN1", 4 payload length, the payload, a 2-byte
/// word sum. The payload:
///   1  the face the game is on (the player's record in the original's block is in that face's frame)
///   4  the spice: low word 0 (an older save's one shared load; each harvester's own now rides its record's byte $0F),
///      high word the refinery's credits (SpiceBank), 4 the worms' meals, 2 the passes till the next worm
///   4  W, then W bytes of the worm (Sandworm.Save; W = 0 none); the same for the departing worm
///   1  F, then F faces of (1 index, 2 S, S x (2 grid offset, 16 record bytes) - every slot with any byte set, emptied ones too, 2 fuel-low entries x (2 offset, 1 byte),
///      2 overflow cells x (2 cell offset, 1 count, count x 17 bytes)) - every grown face, all of its records
///   then Refinery's trailer (absent before 2026-12-07): 2 knockers carried, 2 machines delivered, 10 x 2 the shelf's stock,
///      2 K, K x (2 x, 2 z) the knockers planted
/// The played world's grid, fuel lows and overflow ride the original's block and the roomy extension as without the
/// planet - when the game is on another face they are the played world's, never the current face's (SaveGame.Write).
/// A load with this block builds the planet (whatever the setting says now: the save is a planet game), puts every
/// face's records back over the fresh ones, then goes to the face it was on (Planet.Enter, where the player stands).</summary>
public static class PlanetSave
{
    public const string Tag = "HUNTPLN1";

    public static byte[] Write(WorldState s, Planet planet)
    {
        var p = new List<byte>();
        void Two(int v) { p.Add((byte)(v >> 8)); p.Add((byte)v); }
        void Four(int v) { Two(v >> 16); Two(v); }
        void Bytes(byte[]? b) { Four(b?.Length ?? 0); if (b is not null) p.AddRange(b); }
        p.Add((byte)planet.Current);
        Four(s.SpiceBank << 16); Four(planet.WormMeals); Two(planet.WormAway);   // Refinery: the bank rides the high word (0 in an older save), the low word 0
        Bytes(planet.Worm?.Save()); Bytes(planet.Departing?.Save());
        var grown = Enumerable.Range(0, Faces.Count).Where(i => i != Planet.WorldFace).ToList();
        p.Add((byte)grown.Count);
        foreach (var i in grown)
        {
            var f = planet.Faces[i];
            p.Add((byte)i);
            var used = Enumerable.Range(0, f.Grid.Length / 16).Where(k => f.Grid.AsSpan(k * 16, 16).ContainsAnyExcept((byte)0)).ToList();   // every slot with bytes in it: an emptied one keeps its old bytes, as the game leaves them
            Two(used.Count);
            foreach (var k in used) { Two(k * 16); p.AddRange(f.Grid.AsSpan(k * 16, 16).ToArray()); }
            Two(f.FuelLow.Count);
            foreach (var (k, v) in f.FuelLow.OrderBy(kv => kv.Key)) { Two(k); p.Add(v); }
            Two(f.Overflow.Count);
            foreach (var (k, list) in f.Overflow.OrderBy(kv => kv.Key)) { Two(k); p.Add((byte)list.Count); foreach (var r in list) p.AddRange(r); }
        }
        Two(s.SpiceKnockers); Two(s.ShelfDelivered);                         // Refinery's trailer (after the faces: an older reader stops before it)
        foreach (var n in s.ShelfStock) Two(n);
        Two(planet.Knockers.Count);
        foreach (var (x, z) in planet.Knockers) { Two(x); Two(z); }
        Two(Enumerable.Range(0, Faces.Count).Where(planet.Open.Contains).Sum(i => 1 << i));   // the faces he may cross onto (a Wormie game: its own only)
        return SaveGame.Tagged(Tag, p);
    }

    public static SavedPlanet Parse(byte[] seg)
    {
        var p = 12;
        int One() => seg[p++];
        int Two() => seg[p++] << 8 | seg[p++];
        int Four() => Two() << 16 | Two();
        byte[]? Bytes() { var n = Four(); if (n == 0) return null; var b = seg[p..(p + n)]; p += n; return b; }
        int current = One(), spice = Four(), meals = Four(), away = Two();
        byte[]? worm = Bytes(), departing = Bytes();
        var faces = new List<SavedFace>();
        for (var n = One(); n > 0; n--)
        {
            var index = One();
            var slots = new List<(int, byte[])>();
            for (var m = Two(); m > 0; m--) { var at = Two(); slots.Add((at, seg[p..(p + 16)])); p += 16; }
            var fuel = new Dictionary<int, byte>();
            for (var m = Two(); m > 0; m--) { var k = Two(); fuel[k] = seg[p++]; }
            var over = new Dictionary<int, List<byte[]>>();
            for (var m = Two(); m > 0; m--)
            {
                var k = Two(); var list = new List<byte[]>();
                for (var c = One(); c > 0; c--) { list.Add(seg[p..(p + 17)]); p += 17; }
                over[k] = list;
            }
            faces.Add(new SavedFace(index, slots, fuel, over));
        }
        int[]? shelf = null;                                               // Refinery's trailer: absent in a save from before it
        var end = 12 + (seg[8] << 24 | seg[9] << 16 | seg[10] << 8 | seg[11]);
        if (p + 26 <= end)
        {
            var words = new List<int>();
            for (var k = 0; k < 13; k++) words.Add(Two());                  // knockers, delivered, 10 of stock, planted count
            for (var k = words[12] * 2; k > 0 && p + 2 <= end; k--) words.Add(Two());
            shelf = [.. words];
        }
        int? open = shelf is not null && p + 2 <= end - 2 ? Two() : null;  // the open faces (absent before 2026-12-22: the default pair); end - 2: the sum
        return new SavedPlanet(current, spice, meals, away, worm, departing, faces) { Shelf = shelf, Open = open };
    }
}

public sealed partial class Planet
{
    /// <summary>Passes till the next worm rises (for a save).</summary>
    public int WormAway => Math.Min(WormsCome, 3) << 14 | Math.Min(_wormAway, 0x3FFF);   // with the worms risen so far in its top two bits (0 in a save from before they were counted)

    /// <summary>Refinery: a save from before each harvester kept its own load holds one shared load (the spice word's low
    /// half). It goes to the player's harvester when he is in one, else into byte $0F of the first harvester record on the
    /// sand face's grid, then its overflow lists - at most Capacity. Runs before Enter: a spawn reads it from there.</summary>
    void OldSharedLoad(int load)
    {
        if (load <= 0) return;
        load = Math.Min(load, Refinery.Capacity);
        var me = _s.Entities.All[0];
        if (me.Alive && me.W(4) == ExtraKinds.Harvester) { me.Load = load; return; }
        var i = Array.FindIndex(Faces, f => f.Sand is not null);
        if (i < 0) return;
        var face = Faces[i];
        var (k0, k1) = ExtraKinds.RecordKind(ExtraKinds.Harvester);
        for (var at = 0; at + 16 <= face.Grid.Length; at += 16)
            if (face.Grid[at] == k0 && face.Grid[at + 1] == k1) { face.Grid[at + 0x0F] = (byte)load; return; }
        foreach (var (_, list) in face.Overflow.OrderBy(kv => kv.Key))
            foreach (var rec in list)
                if (rec[0] == k0 && rec[1] == k1) { rec[0x0F] = (byte)load; return; }
    }

    /// <summary>A save's planet back over the freshly built one (StartState.For): every grown face's records in place of the
    /// planted ones, the harvest and the worms, then the face the game was on - entered where the player stands.</summary>
    /// <summary>Refinery: a save from before the refinery stood on the sand has none on its sand face (and no runner or
    /// flapper beside the start): they are put there as a new game has them. Told by the refinery itself - it never moves
    /// and nothing takes it away, so a face without one was saved before there was one.</summary>
    void OldRefinery()
    {
        if (Array.Find(Faces, f => f.Sand is not null) is not { } face) return;
        var things = Spice.ByTheStart(face.Sand!, face.Ground, _s.Data.Main);
        var (k0, k1) = (things[1].Rec[0], things[1].Rec[1]);                 // the refinery's record kind
        for (var at = 0; at + 16 <= face.Grid.Length; at += 16)
            if (face.Grid[at] == k0 && face.Grid[at + 1] == k1) return;
        if (face.Overflow.Values.Any(list => list.Any(rec => rec[0] == k0 && rec[1] == k1))) return;
        if (Current == face.Index && _s.Entities.All.Any(e => e.Alive && e.W(4) == Refinery.StoreType)) return;   // live: he stands by it
        foreach (var (rec, _, _) in things) StartState.StoreRecord(face.Grid, face.Overflow, rec);
    }

    public void Restore(SavedPlanet saved)
    {
        foreach (var f in saved.Faces)
        {
            if (f.Index == WorldFace || f.Index >= Faces.Length) continue;
            var face = Faces[f.Index];
            Array.Clear(face.Grid);
            foreach (var (at, rec) in f.Slots) rec.CopyTo(face.Grid, at);
            face.FuelLow.Clear(); foreach (var (k, v) in f.FuelLow) face.FuelLow[k] = v;
            face.Overflow.Clear(); foreach (var (k, v) in f.Overflow) face.Overflow[k] = v;
        }
        OldRefinery();
        OldSharedLoad(saved.Spice & 0xFFFF);
        _s.SpiceBank = saved.Spice >> 16 & 0x7FFF;
        Knockers.Clear();
        if (saved.Shelf is { } sh)                                           // Refinery: what he carries, the shelf, the planted knockers
        {
            (_s.SpiceKnockers, _s.ShelfDelivered) = (sh[0], sh[1]);
            for (var k = 0; k < 10; k++) _s.ShelfStock[k] = sh[2 + k];
            for (var k = 13; k + 1 < sh.Length; k += 2) Knockers.Add((sh[k], sh[k + 1]));
        }
        else                                                                 // a save from before the shelf: a full one
            for (var k = 0; k < Refinery.Goods.Length; k++) _s.ShelfStock[k] = Refinery.Goods[k].Stock;
        if (saved.Open is { } open and > 0)                                  // the faces open as saved: a Wormie game stays on its sand
        {
            Open.Clear();
            for (var i = 0; i < Faces.Length; i++) if ((open >> i & 1) != 0) Open.Add(i);
        }
        WormMeals = saved.WormMeals;
        (_wormAway, WormsCome) = (saved.WormAway & 0x3FFF, saved.WormAway >> 14 & 3);
        Worm = saved.Worm is { } w ? Sandworm.Load(w) : null;
        Departing = saved.Departing is { } d ? Sandworm.Load(d) : null;
        if (saved.Current != WorldFace && saved.Current < Faces.Length)
        {
            var p = _s.Entities.All[0];
            Enter(saved.Current, p.UW(0x4A), p.UW(0x4E));
        }
    }
}
