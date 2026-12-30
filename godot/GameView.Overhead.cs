using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Hunter.Rules;

namespace Hunter;

// Wormie's OVERHEAD VIEW (O on the sand island): the 3D view's camera held above the ground looking down at it, slid with
// the stick and zoomed with the wheel. A click picks a machine standing with nobody in it (shift: one more, or one fewer),
// a drag picks all in the box; a right click sends the picked ones (rules/Orders.cs): at a foe to attack it, else to the
// ground there. The soldier stands where he is meanwhile. The maths is rules/Overhead.cs.
public partial class GameView
{
    /// <summary>One picked machine: its order while it has one, else its type and where it stands.</summary>
    sealed class OverPick { public Orders.Order? Order; public (int Type, int X, int Z) At; }

    bool overheadOn;
    bool overUnitShadows;                  // live "rts shadows on": the units' shadows back, for a check
    double overX, overZ, overHigh = Overhead.Start;
    Overhead.View overView;
    readonly List<OverPick> overPicks = [];
    Vector2? overDrag;                                     // a left press on the view, till it is let go
    Vector2? overGrab;                                     // the middle button held on the view: the ground is dragged with the pointer
    int overNext;                                          // Tab: the machine it last went to
    Structures.Built? overBuilding;                        // the command game: the building of his that is picked (its bar shows)
    (int Cx, int Cz, int Valid)? overPlace;                // where the yard's finished building would stand, under the pointer
    OverheadOverlay? overOverlay;
    string overSaid = "";
    bool overBriefed;                            // the mission's briefing has been put away
    bool overKeys;                               // the command game: the keys' page is up (H)
    static readonly string[] OverKeys = ["THE KEYS  (H puts them away)", "Click or drag: pick   Shift: more   Tab: next",
        "Right click: send or attack   S: stop", "B: build   R: repair   C: cancel   1 2 3: the bar", "Wheel: zoom   Edge or stick: slide   Home: base"];
    /// <summary>Places round the point a group is sent to, one a machine, 400 apart.</summary>
    static readonly (int X, int Z)[] OverSpread = [(0, 0), (400, 0), (-400, 0), (0, 400), (0, -400), (400, 400), (-400, 400), (400, -400), (-400, -400), (800, 0), (-800, 0), (0, 800), (0, -800)];

    // on foot only: the stick is the view's, and a machine he drove would go on with nobody steering
    bool OverheadCan => real3d is not null && !split && !Demo && ScrTrack < 0 && cinema is null && !play.State.InsideView && Refinery.Here(play.State)
        && play.State.Entities.All[0] is { Alive: true } me && me.Bit(0x08, 15);

    void OverheadSet(bool on)
    {
        if (on == overheadOn || on && !OverheadCan || !on && play.State.Commander) return;   // (the command game has no other view)
        overheadOn = on;
        (overDrag, overGrab) = (null, null);
        if (on)
        {
            var me = play.State.Entities.All[0];
            (overX, overZ) = (me.UW(0x4A), me.UW(0x4E));
            overView = Overhead.Over(play.State.Ground, overX, overZ, overHigh);
            if (overOverlay is null) AddChild(overOverlay = new OverheadOverlay());
            // the command game starts with the pointer in the middle of the view: at an edge, where the window happened to
            // come up under the mouse, the view slid off at once
            if (play.State.Commander && !scripted)
            {
                (mouseX, mouseY) = (160, Play.PanelTop / 2);
                if (GetWindow().HasFocus())
                {
                    var o = Display.I.ToGame(Vector2.Zero);
                    var s = Display.I.ToGame(Vector2.One) - o;               // game pixels per window pixel
                    Input.WarpMouse(new Vector2((mouseX - o.X) / s.X, (mouseY - o.Y) / s.Y));
                }
            }
        }
        else if (real3d is not null) real3d.Free = null;
        if (overOverlay is not null) overOverlay.Visible = on;
        GD.Print($"HUNTER: overhead view {(on ? "on" : "off")} at frame {Audio.Frame}");
    }

    /// <summary>The view higher or lower by a factor, the ground under the view's pixel (gx, gy) kept under it.</summary>
    void OverheadZoom(double factor, double gx, double gy)
    {
        var g = play.State.Ground;
        var held = Overhead.Pick(overView, g, gx, gy);
        overHigh = Math.Clamp(overHigh * factor, Overhead.Lowest, Overhead.Highest);
        overView = Overhead.Over(g, overX, overZ, overHigh);
        if (held is var (hx, hz) && Overhead.Pick(overView, g, gx, gy) is var (nx, nz))
            (overX, overZ) = (Math.Clamp(overX + hx - nx, 0, 65535), Math.Clamp(overZ + hz - nz, 0, 65535));
        overView = Overhead.Over(g, overX, overZ, overHigh);
    }

    /// <summary>Once a frame in play: the stick slides the view, and so does the pointer at an edge of the screen (faster
    /// from higher up, three times with shift); the zoom keys bring it nearer or farther; the camera is placed.</summary>
    void OverheadStep(Joystick j, bool zoomOut, bool zoomIn)
    {
        if (!OverheadCan) { OverheadSet(false); if (!overheadOn) return; }
        var pace = overHigh / 50 * (Input.IsKeyPressed(Key.Shift) ? 3 : 1);
        int dx = (j.Right ? 1 : 0) - (j.Left ? 1 : 0), dz = (j.Up ? 1 : 0) - (j.Down ? 1 : 0);
        if (!scripted && overGrab is null && overDrag is null && GetWindow().HasFocus() && GetViewport().GetVisibleRect().HasPoint(GetViewport().GetMousePosition()))
        {                                                                    // the pointer at an edge of the screen
            if (mouseX <= 1) dx--; else if (mouseX >= 318) dx++;
            if (mouseY <= 1) dz++; else if (mouseY >= 198) dz--;
        }
        overX = Math.Clamp(overX + Math.Sign(dx) * pace, 0, 65535);
        overZ = Math.Clamp(overZ + Math.Sign(dz) * pace, 0, 65535);
        overView = Overhead.Over(play.State.Ground, overX, overZ, overHigh);
        if (zoomIn != zoomOut) OverheadZoom(zoomIn ? 1 / 1.03 : 1.03, Overhead.MidX, Overhead.MidRow);
        if (overOverlay is not null) overOverlay.Visible = true;            // only over the view in play (Frame hides it each frame)
        OverheadMarks();
    }

    static int OverOff(int x, int z, int tx, int tz) => Math.Max(Math.Abs(x - tx), Math.Abs(z - tz));

    /// <summary>The picked machines now: where each is, its type, order and load. Ones taken, boarded or gone drop out.</summary>
    List<(int X, int Z, int Type, Orders.Order? Order, int Load)> OverheadPicked()
    {
        var s = play.State;
        var now = new List<(int, int, int, Orders.Order?, int)>();
        var units = Orders.Units(s, 0);
        foreach (var p in overPicks.ToArray())
        {
            if (p.Order is { } o)
            {
                var e = s.Orders.FirstOrDefault(kv => kv.Value == o).Key;
                if (e is not null) { now.Add((e.UW(0x4A), e.UW(0x4E), o.Type, o, e.Load)); continue; }
                (p.Order, p.At) = (null, (o.Type, o.LastX, o.LastZ));            // the order is over: it stands where it was
            }
            var still = units.Where(u => u.Type == p.At.Type && OverOff(u.X, u.Z, p.At.X, p.At.Z) <= Orders.Near).ToList();
            if (still.Count == 0) { overPicks.Remove(p); continue; }
            p.At = (p.At.Type, still[0].X, still[0].Z);                        // (its order over, it still goes on to its square's middle)
            if (still[0].Order is { } taken) p.Order = taken;                  // (it has one again)
            now.Add((still[0].X, still[0].Z, p.At.Type, p.Order, still[0].Load));
        }
        return now;
    }

    Vector2? OverheadPixel(int x, int z) => OverheadPixel(x, play.State.Ground.Height((ushort)x, (ushort)z), z);
    Vector2? OverheadPixel(int x, int y, int z) => Overhead.Project(overView, x, y, z) is var (px, py) ? new Vector2((float)px, (float)py) : null;
    /// <summary>A machine's pixel: at its own height (one the wing carries is in the air).</summary>
    Vector2? OverheadPixel(Orders.Unit u) => OverheadPixel(u.X, u.Y, u.Z);

    /// <summary>How near a click must be to a unit's place on the picture, in pixels: 16. In the command game a unit fills its
    /// square: six tenths of a square when that is more, but four tenths on one of his buildings.</summary>
    float OverheadReach(double gx, double gy)
    {
        if (!play.State.Commander || Overhead.Pick(overView, play.State.Ground, gx, gy) is not var (x, z)
            || OverheadPixel(x - Squares.Sq / 2, z) is not { } west || OverheadPixel(x + Squares.Sq / 2, z) is not { } east) return 16f;
        var square = west.DistanceTo(east);
        return Structures.Of(play.State, 0).Any(b => b.Covers(x >> 9, z >> 9)) ? 0.4f * square : Math.Max(16f, 0.6f * square);
    }

    /// <summary>The view put over a place.</summary>
    void OverheadGo(int x, int z)
    {
        (overX, overZ) = (x, z);
        overView = Overhead.Over(play.State.Ground, overX, overZ, overHigh);
    }

    /// <summary>The units that take the player's orders: his own, and no Fremen (Palace.Wild).</summary>
    List<Orders.Unit> OverheadMine() => [.. Orders.Units(play.State, 0).Where(u => !Palace.Wild(u))];

    /// <summary>Tab: the next machine that takes orders is picked alone and the view put over it.</summary>
    string OverheadNext()
    {
        var units = OverheadMine().OrderBy(u => u.Type).ThenBy(u => u.X).ThenBy(u => u.Z).ToList();
        if (units.Count == 0) return overSaid = "no machines";
        var unit = units[overNext++ % units.Count];
        overPicks.Clear();
        OverheadAdd(unit, false);
        OverheadGo(unit.X, unit.Z);
        return overSaid = OverheadCount();
    }

    /// <summary>S: the picked machines stop where they are, their orders over.</summary>
    string OverheadStop()
    {
        var n = 0;
        foreach (var sel in OverheadPicked())
            if (sel.Order is not null) { Orders.Cancel(play.State, sel.Type, sel.X, sel.Z, 0); n++; }
        return overSaid = n == 0 ? "none of them has an order" : $"{n} stopped";
    }

    /// <summary>A double click on a machine: every one of its kind on the view is picked.</summary>
    string OverheadKind(double gx, double gy, bool more)
    {
        Orders.Unit? best = null; var bd = OverheadReach(gx, gy);
        var all = OverheadMine();
        foreach (var u in all)
            if (OverheadPixel(u) is { } p && p.DistanceTo(new Vector2((float)gx, (float)gy)) is var d && d < bd) (best, bd) = (u, d);
        if (best is not { } unit) return OverheadPick(gx, gy, more);
        if (!more) overPicks.Clear();
        var view = new Rect2(0, 0, 320, Play.PanelTop);
        foreach (var u in all)
            if (u.Type == unit.Type && OverheadPixel(u) is { } p && view.HasPoint(p)) OverheadAdd(u, false);
        return overSaid = OverheadCount();
    }

    void OverheadAdd(Orders.Unit u, bool toggle)
    {
        var had = overPicks.FirstOrDefault(p => u.Order is { } o ? p.Order == o : p.Order is null && p.At.Type == u.Type && OverOff(p.At.X, p.At.Z, u.X, u.Z) <= Orders.Near);
        if (had is not null) { if (toggle) overPicks.Remove(had); return; }
        overPicks.Add(new OverPick { Order = u.Order, At = (u.Type, u.X, u.Z) });
    }

    string OverheadCount() => overPicks.Count switch
    {
        0 => "nothing picked",
        1 => $"{ExtraKinds.Name(overPicks[0].Order?.Type ?? overPicks[0].At.Type) ?? "machine"} picked",
        var n => $"{n} machines picked",
    };

    /// <summary>A click on the view at game pixel (gx, gy): the machine nearest it on the picture is picked - alone, or with
    /// more (shift) one more or one fewer. None near: nothing is picked (with more: as it was).</summary>
    string OverheadPick(double gx, double gy, bool more = false)
    {
        OverheadPicked();
        if (!more) overPicks.Clear();
        Orders.Unit? best = null; var bd = OverheadReach(gx, gy);
        foreach (var u in OverheadMine())
            if (OverheadPixel(u) is { } p && p.DistanceTo(new Vector2((float)gx, (float)gy)) is var d && d < bd) (best, bd) = (u, d);
        if (best is { } unit) OverheadAdd(unit, more);
        else if (play.State.Commander) { if (!more) overBuilding = OverheadBuildingAt(gx, gy); if (overBuilding is { } b) return overSaid = b.Info.Name; }
        else if (OverheadShopAt(gx, gy)) return OverheadShop();              // nothing to pick there, but the refinery: its shelf
        return overSaid = OverheadCount();
    }

    /// <summary>The player's refinery is under the view's pixel.</summary>
    bool OverheadShopAt(double gx, double gy)
    {
        var (rx, rz) = Refinery.Spot(play.State, 0);
        return OverheadPixel(rx, rz) is { } p && p.DistanceTo(new Vector2((float)gx, (float)gy)) < 18;
    }

    /// <summary>The refinery's shelf opened from above (B, or a click on the refinery): the stores' own screen, as walking in its door.</summary>
    string OverheadShop()
    {
        if (!play.State.Commander) return overSaid = play.OpenShelf() ? "the shelf" : "the refinery is not there";
        overBuilding = Structures.Of(play.State, 0).FirstOrDefault(b => b.Kind == Structures.Kind.Yard);   // the command game: B is the construction yard's bar
        overPicks.Clear();
        return overSaid = overBuilding is null ? "no construction yard" : "Construction Yard";
    }

    /// <summary>The player's building under the view's pixel: the one on that square, else the nearest.</summary>
    Structures.Built? OverheadBuildingAt(double gx, double gy)
    {
        if (Overhead.Pick(overView, play.State.Ground, gx, gy) is var (x, z) && Structures.Of(play.State, 0).FirstOrDefault(b => b.Covers(x >> 9, z >> 9)) is { } on) return on;
        Structures.Built? best = null; var bd = 22f;
        foreach (var b in Structures.Of(play.State, 0))
            if (OverheadPixel(b.X, b.Z) is { } p && p.DistanceTo(new Vector2((float)gx, (float)gy)) is var d && d < bd) (best, bd) = (b, d);
        return best;
    }

    /// <summary>What the picked building can be asked for: the yard its buildings, a factory its units - each with its price
    /// and whether it can be started now.</summary>
    /// <summary>The panel's buttons for the picked building: its list, twelve to a page. A longer list shows eleven and a
    /// last button that turns the page ("More", then "Back"; no price: cost -1).</summary>
    const int PageButtons = 12;
    int overPage;
    List<(string Name, int Cost, bool Can)> OverheadPage()
    {
        var list = OverheadList();
        if (list.Count <= PageButtons) { overPage = 0; return list; }
        var page = list.Skip(overPage * (PageButtons - 1)).Take(PageButtons - 1).ToList();
        while (page.Count < PageButtons - 1) page.Add(("", -1, false));        // the turn button keeps its place
        page.Add((overPage == 0 ? "More" : "Back", -1, true));
        return page;
    }

    List<(string Name, int Cost, bool Can)> OverheadList()
    {
        var s = play.State;
        var list = new List<(string, int, bool)>();
        if (overBuilding is not { } b) return list;
        if (b.Kind == Structures.Kind.Palace) { if (b.Charge == 0) list.Add((Palace.Name(Palace.Of(s, b).Weapon), -1, true)); }   // its weapon, once it is ready
        else if (b.Kind == Structures.Kind.Yard)
            foreach (var k in Structures.Offered(s, 0)) list.Add((Structures.Table[k].Name, Structures.Table[k].Cost, Structures.Needs(s, 0, k)));
        else
            foreach (var t in Structures.Offered(s, b)) list.Add((ExtraKinds.Name(t) ?? "machine", Structures.Unit(t).Cost, true));
        return list;
    }

    /// <summary>A number key on the bar: the picked building starts that thing.</summary>
    string OverheadBuild(int index)
    {
        var s = play.State;
        if (overBuilding is not { } b) return overSaid = "pick a building first (B: the construction yard)";
        if (!s.Structures.Contains(b)) { overBuilding = null; return overSaid = "it is gone"; }
        if (b.Kind == Structures.Kind.Palace) return overSaid = index != 0 ? "nothing on that key" : Palace.Use(s, b) ?? $"{Palace.Name(Palace.Of(s, b).Weapon)} on the way";
        var (kinds, units) = (Structures.Offered(s, 0), Structures.Offered(s, b));
        if (b.Kind == Structures.Kind.Yard)
            return overSaid = index < kinds.Length ? Structures.Start(s, b, kinds[index]) ?? $"building: {Structures.Table[kinds[index]].Name}" : "nothing on that key";
        return overSaid = index < units.Length ? Structures.Start(s, b, units[index]) ?? $"building: {ExtraKinds.Name(units[index])}" : "nothing on that key";
    }

    /// <summary>The yard's finished building set down at these squares.</summary>
    string OverheadPlace(int cx, int cz)
    {
        var s = play.State;
        if (Structures.Of(s, 0).FirstOrDefault(b => b.Kind == Structures.Kind.Yard && b.Ready) is not { } yard) return overSaid = "nothing is ready to place";
        return overSaid = Structures.Place(s, yard, cx, cz) ?? $"{Structures.Table[yard.Next].Name} placed";
    }

    /// <summary>The squares the yard's finished building would take with its middle under the view's pixel, and whether it may stand there.</summary>
    (int Cx, int Cz, int Valid)? OverheadSquares(double gx, double gy)
    {
        var s = play.State;
        if (Structures.Of(s, 0).FirstOrDefault(b => b.Kind == Structures.Kind.Yard && b.Ready) is not { } yard) return null;
        if (Overhead.Pick(overView, s.Ground, gx, gy) is not var (x, z)) return null;
        var info = Structures.Table[yard.Next];
        int cx = (x - (info.W - 1) * Structures.Square / 2) >> 9, cz = (z - (info.H - 1) * Structures.Square / 2) >> 9;
        return (cx, cz, Structures.Valid(s, 0, yard.Next, cx, cz));
    }

    /// <summary>A drag on the view: every machine in the box is picked (with more: added to those picked).</summary>
    string OverheadBox(Rect2 box, bool more = false)
    {
        OverheadPicked();
        if (!more) overPicks.Clear();
        foreach (var u in OverheadMine())
            if (OverheadPixel(u) is { } p && box.HasPoint(p)) OverheadAdd(u, false);
        return overSaid = OverheadCount();
    }

    /// <summary>The foe under the view's pixel, if any: what the picked machines may fire at. The command game: a building of
    /// theirs by any of its squares.</summary>
    Orders.Foe? OverheadFoe(double gx, double gy)
    {
        var s = play.State;
        Orders.Foe? best = null; var bd = OverheadReach(gx, gy);
        var foes = Orders.Foes(s, 0);
        foreach (var f in foes)
            if (OverheadPixel(f.X, f.Z) is { } p && p.DistanceTo(new Vector2((float)gx, (float)gy)) is var d && d < bd) (best, bd) = (f, d);
        if (best is null && s.Commander && Overhead.Pick(overView, s.Ground, gx, gy) is var (x, z) && s.Structures.FirstOrDefault(b => b.Side != 0 && b.Covers(x >> 9, z >> 9)) is { } theirs)
            foreach (var f in foes)
                if (f.Building && theirs.Covers(f.X >> 9, f.Z >> 9)) best = f;
        return best;
    }

    /// <summary>A right click on the view: the picked machines are sent. On a foe: the armed ones attack it. Else to the
    /// ground there - a vehicle into the repair bay there (Mending); a harvester to work the specimens there, home when it is
    /// by its refinery; an armed one to guard there;
    /// anything else just to go there; each but the harvesters to its own place round the point - in the command game a
    /// square each (Squares.Places).</summary>
    string OverheadOrder(double gx, double gy)
    {
        var s = play.State;
        var picked = OverheadPicked();
        if (picked.Count == 0) return overSaid = "pick a machine first";
        var foe = OverheadFoe(gx, gy);
        if (foe is null && Overhead.Pick(overView, s.Ground, gx, gy) is null) return overSaid = "no ground there";
        var (x, z) = foe is { } target ? (target.X, target.Z) : Overhead.Pick(overView, s.Ground, gx, gy)!.Value;
        var (rx, rz) = Refinery.Spot(s, 0);
        var said = new List<string>();
        var place = 0;
        var home = s.Commander   // the command game: any refinery of his that stands
            ? Structures.Of(s, 0).Any(b => b.Kind == Structures.Kind.Refinery && OverOff(x, z, b.X, b.Z) <= Refinery.Radius)
            : OverOff(x, z, rx, rz) <= Refinery.Radius;
        var field = !home && Orders.SpecimenNear(s, x, z, 1500);
        bool Bay(int type) => s.Commander && foe is null && Mending.At(s, 0, type, x >> 9, z >> 9) is not null;   // sent into the repair bay
        bool There(int type) => foe is null && !Bay(type) && !(type == ExtraKinds.Harvester && (home || field));   // sent to the ground itself
        var squares = s.Commander ? Squares.Places(s, x, z, [.. picked.Where(sel => There(sel.Type)).Select(sel => (sel.X, sel.Z))]) : null;
        foreach (var sel in picked)
        {
            Orders.Kind kind; var (tx, tz) = (x, z);
            if (foe is not null)
            {
                if (!Orders.Armed(sel.Type)) continue;                       // the others stay as they are
                kind = Orders.Kind.Attack;
            }
            else if (Bay(sel.Type)) kind = Orders.Kind.Move;
            else if (!There(sel.Type)) kind = home ? Orders.Kind.Home : Orders.Kind.Harvest;
            else
            {
                kind = Orders.Armed(sel.Type) ? Orders.Kind.Guard : Orders.Kind.Move;
                if (squares is not null) (tx, tz) = squares[place++];
                else
                {
                    var off = OverSpread[place++ % OverSpread.Length];
                    (tx, tz) = (Math.Clamp(x + off.X, 0, 65535), Math.Clamp(z + off.Z, 0, 65535));
                }
            }
            if (Orders.Give(s, sel.Type, sel.X, sel.Z, 0, kind, tx, tz, foe) is { } why) { said.Add(why); continue; }
            said.Add(Bay(sel.Type) ? "to the repair bay" : kind switch { Orders.Kind.Harvest => "harvest there", Orders.Kind.Home => "home", Orders.Kind.Guard => "guard there", Orders.Kind.Attack => "attack", _ => "go there" });
        }
        return overSaid = said.Count == 0 ? "none of them has a gun" : string.Join(", ", said.Distinct());
    }

    static readonly Key[] OverDigits = [Key.Key1, Key.Key2, Key.Key3, Key.Key4, Key.Key5, Key.Key6, Key.Key7, Key.Key8, Key.Key9, Key.Key0, Key.Minus, Key.Equal];

    /// <summary>The mouse and keys on the overhead view. A left click picks, a double click picks all of that kind on the
    /// view, a left drag picks a box, shift adds; right sends; the wheel (and + / -) zooms about the pointer; the middle
    /// button drags the ground. Home: back over the soldier. Tab: the next machine. Space: over the picked ones. S: they
    /// stop. Page Up / Page Down zoom too (OverheadStep), so they are kept from the message log. True when it was the view's.</summary>
    bool OverheadInput(InputEvent e)
    {
        if (!overBriefed && e is InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true })   // a mission's briefing: the first key or press puts it away
        {
            var first = !overBriefed && play.State.Sortie is { Brief.Length: > 0 };
            overBriefed = true;
            if (first) return true;
        }
        if (e is InputEventKey { Pressed: true } k)
        {
            switch (k.PhysicalKeycode)
            {
                case Key.Pageup or Key.Pagedown: return true;
                case Key.Equal or Key.Minus when play.State.Commander: break;   // (the command game: the bar's eleventh and twelfth keys)
                case Key.Equal or Key.KpAdd: OverheadZoom(1 / 1.15, Overhead.MidX, Overhead.MidRow); return true;
                case Key.Minus or Key.KpSubtract: OverheadZoom(1.15, Overhead.MidX, Overhead.MidRow); return true;
            }
            if (k.Echo) return false;
            if (play.State.Commander && System.Array.IndexOf(OverDigits, k.PhysicalKeycode) is var digit and >= 0) { OverheadBuild(digit); return true; }
            switch (k.PhysicalKeycode)
            {
                case Key.Home: { var me = play.State.Entities.All[0]; OverheadGo(me.UW(0x4A), me.UW(0x4E)); return true; }
                case Key.B: OverheadShop(); return true;
                case Key.C when play.State.Commander && overBuilding is { } building: Structures.Cancel(play.State, building); overSaid = "cancelled"; return true;
                case Key.R when play.State.Commander && overBuilding is { Side: 0 } mend:   // the picked building's repair on or off
                    overSaid = Structures.Repair(play.State, mend) ?? (mend.Repairing ? "repairing" : "repair stopped");
                    return true;
                case Key.H when play.State.Commander: overKeys = !overKeys; return true;
                case Key.Tab: OverheadNext(); return true;
                case Key.S: OverheadStop(); return true;
                case Key.Space:
                    if (OverheadPicked() is { Count: > 0 } sel) OverheadGo((int)sel.Average(q => q.X), (int)sel.Average(q => q.Z));
                    return true;
            }
            return false;
        }
        if (e is InputEventMouseMotion && overGrab is { } grab)              // the ground follows the pointer
        {
            var at = ToGame(GetViewport().GetMousePosition());
            var ground = play.State.Ground;
            if (Overhead.Pick(overView, ground, grab.X, grab.Y) is var (fx, fz) && Overhead.Pick(overView, ground, at.X, at.Y) is var (tx2, tz2))
                OverheadGo(Math.Clamp((int)overX + fx - tx2, 0, 65535), Math.Clamp((int)overZ + fz - tz2, 0, 65535));
            overGrab = at;
            return true;
        }
        if (e is not InputEventMouseButton m) return false;
        if (m.ButtonIndex == MouseButton.Middle && !m.Pressed && overGrab is not null) { overGrab = null; return true; }
        var g = ToGame(m.Position);
        var onView = g.Y >= 0 && g.Y < Play.PanelTop && g.X >= 0 && g.X < 320;
        if (m.ButtonIndex == MouseButton.Left && !m.Pressed && overDrag is { } from)   // let go, wherever: the click or the box
        {
            overDrag = null;
            var to = new Vector2(Math.Clamp(g.X, 0, 319), Math.Clamp(g.Y, 0, Play.PanelTop - 1));
            if (from.DistanceTo(to) < 5) OverheadPick(from.X, from.Y, m.ShiftPressed);
            else OverheadBox(new Rect2(from, to - from).Abs(), m.ShiftPressed);
            return true;
        }
        if (!m.Pressed || !onView) return false;
        switch (m.ButtonIndex)
        {
            case MouseButton.Left when overBuilding is { Kind: Structures.Kind.Yard, Ready: true } && OverheadSquares(g.X, g.Y) is var (pcx, pcz, _):
                OverheadPlace(pcx, pcz); return true;                    // the yard's building is ready: the click sets it down
            case MouseButton.Right when overBuilding is not null: overBuilding = null; overSaid = ""; return true;   // away from the bar
            case MouseButton.Left when m.DoubleClick: overDrag = null; OverheadKind(g.X, g.Y, m.ShiftPressed); return true;
            case MouseButton.Left: overDrag = g; return true;
            case MouseButton.Right: OverheadOrder(g.X, g.Y); return true;
            case MouseButton.Middle: overGrab = g; return true;
            case MouseButton.WheelUp: OverheadZoom(1 / 1.15, g.X, g.Y); return true;
            case MouseButton.WheelDown: OverheadZoom(1.15, g.X, g.Y); return true;
            default: return false;
        }
    }

    /// <summary>BIGGER UNITS: how many times its size the overhead view draws each unit. The command game: as big on the map as
    /// Dune II draws its own (UnitSize), from any height. The other sand games: by the eye's height, so that none shrinks to
    /// a few pixels - a machine as it is up to the start height and growing above it, a man ManMore times as much. Only the
    /// picture: the rules' sizes are untouched.</summary>
    const double MachineMost = 2.5, ManMore = 1.3;
    readonly (int Type, float Times)[] overSizes = [.. UnitSize.All];
    (int Type, float Times)[]? OverheadBig()
    {
        if (!overheadOn) return null;
        if (play.State.Commander) return UnitSize.All;
        for (var i = 0; i < overSizes.Length; i++)
            overSizes[i].Times = (float)(ExtraKinds.IsOnFoot(overSizes[i].Type) ? Math.Clamp(overHigh / Overhead.Start * ManMore, 1, MachineMost * ManMore) : Math.Clamp(overHigh / Overhead.Start, 1, MachineMost));
        return overSizes;
    }

    /// <summary>What the overlay draws this frame: each machine that takes orders, the picked ones and where each is going,
    /// the foes, the drag's box, the pointer, and the text.</summary>
    void OverheadMarks()
    {
        if (overOverlay is not { } o) return;
        var s = play.State;
        o.Marks.Clear(); o.Ways.Clear(); o.Foes.Clear(); o.Frames.Clear();
        var picked = OverheadPicked();
        // the command game: what is picked, and what it goes for, is framed by its square, a building by all of its own
        void Frame(int x0, int z0, int x1, int z1, int? y, bool foe)
        {
            var corners = new[] { (X: x0, Z: z0), (X: x1, Z: z0), (X: x1, Z: z1), (X: x0, Z: z1) }
                .Select(c => y is { } up ? OverheadPixel(c.X, up, c.Z) : OverheadPixel(Math.Clamp(c.X, 0, 65535), Math.Clamp(c.Z, 0, 65535))).ToArray();
            if (corners.All(c => c is not null)) o.Frames.Add(([.. corners.Select(c => c!.Value)], foe));
        }
        const int half = Squares.Sq / 2;
        void Built(Structures.Built b, bool foe) => Frame(b.Cx * Squares.Sq, b.Cz * Squares.Sq, (b.Cx + b.Info.W) * Squares.Sq, (b.Cz + b.Info.H) * Squares.Sq, null, foe);
        foreach (var u in Orders.Units(s, 0))
        {
            var isPicked = picked.Any(k => k.Type == u.Type && OverOff(k.X, k.Z, u.X, u.Z) <= Orders.Near);
            if (s.Commander) { if (isPicked) Frame(u.X - half, u.Z - half, u.X + half, u.Z + half, u.Order is { Carried: true } ? u.Y : null, false); }
            else if (OverheadPixel(u) is { } p) o.Marks.Add((p, isPicked));
        }
        foreach (var sel in picked)
        {
            if (sel.Order is not { } ord || OverheadPixel(sel.X, sel.Z) is not { } from) continue;
            (int X, int Z)? to = ord.Kind switch
            {
                Orders.Kind.Harvest or Orders.Kind.Home => ord.Lift ?? (ord.Doing != Orders.Doing.Going ? ord.Park : ord.Flower),
                Orders.Kind.Attack => ord.Foe is { } f ? (f.X, f.Z) : null,
                Orders.Kind.Guard when ord.Foe is { } g => (g.X, g.Z),
                _ => (ord.X, ord.Z),
            };
            if (to is { } t && OverheadPixel(t.X, t.Z) is { } end) o.Ways.Add((from, end, ord.Kind == Orders.Kind.Attack || ord.Foe is not null));
        }
        foreach (var f in picked.Select(sel => sel.Order?.Foe).OfType<Orders.Foe>().Distinct())   // a red square only on what a picked unit is going for
            if (!s.Commander) { if (OverheadPixel(f.X, f.Z) is { } p) o.Foes.Add(p); }
            else if (f.Building && s.Structures.FirstOrDefault(b => b.Side != 0 && b.Covers(f.X >> 9, f.Z >> 9)) is { } theirs) Built(theirs, true);
            else Frame(f.X - half, f.Z - half, f.X + half, f.Z + half, null, true);
        var (shopX, shopZ) = Refinery.Spot(s, 0);
        o.Shop = s.Commander ? null : OverheadPixel(shopX, shopZ);
        o.Bar.Clear(); o.Footprint = null; o.Console = s.Commander; var making = "";
        if (s.Commander)
        {
            if (overBuilding is { } gone && !s.Structures.Contains(gone)) overBuilding = null;
            if (overBuilding is { } shown)
            {
                Built(shown, false);
                var list = OverheadList();
                string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "="];
                if (!s.Commander) o.Bar.Add((shown.Info.Name.ToUpperInvariant(), true));
                for (var i = 0; i < list.Count && i < keys.Length; i++) o.Bar.Add(($"{keys[i]} {list[i].Name} {list[i].Cost}", list[i].Can));
                if (shown is { Kind: Structures.Kind.Repair, Inside: { } inside })
                    making = $"Repairing the {ExtraKinds.Name(inside.Order.Type)}: {100 - 100 * inside.CountDown / inside.Whole}%";
                if (shown.Kind == Structures.Kind.Palace)
                    making = $"{Palace.Name(Palace.Of(s, shown).Weapon)}: {(shown.Charge == 0 ? "READY" : $"{shown.Charge / 60}:{shown.Charge % 60:00}")}";
                if (shown.Building)
                {
                    var (name, time) = shown.Structure ? (Structures.Table[shown.Next].Name, Structures.Table[shown.Next].Time) : (ExtraKinds.Name(shown.Item) ?? "machine", Structures.Unit(shown.Item).Time);
                    making = shown.Ready ? $"{name}: READY - click where it goes"
                        : !shown.Structure && shown.CountDown <= 0 ? $"{name}: exit blocked"   // every square by the factory is taken (Structures.Out)
                        : $"{name}: {100 - 100 * shown.CountDown / (time << 8)}%   C: cancel";
                    if (!s.Commander) o.Bar.Add((making, true));
                }
            }
            overPlace = overBuilding is { Kind: Structures.Kind.Yard, Ready: true } && mouseY < Play.PanelTop ? OverheadSquares(mouseX, mouseY) : null;
            if (overPlace is var (cx, cz, valid) && Structures.Of(s, 0).FirstOrDefault(b => b.Kind == Structures.Kind.Yard && b.Ready) is { } ready)
            {
                var info = Structures.Table[ready.Next];
                var corners = new[] { (cx, cz), (cx + info.W, cz), (cx + info.W, cz + info.H), (cx, cz + info.H) }
                    .Select(c => OverheadPixel(c.Item1 * Structures.Square, c.Item2 * Structures.Square)).ToArray();
                if (corners.All(c => c is not null)) o.Footprint = (corners.Select(c => c!.Value).ToArray(), valid != 0);
            }
        }
        o.Pointer = mouseY < Play.PanelTop ? new Vector2(mouseX, mouseY) : null;
        o.Box = overDrag is { } d && o.Pointer is { } at && d.DistanceTo(at) >= 5 ? new Rect2(d, at - d).Abs() : null;
        string Doing(Orders.Order? ord) => ord is null ? "no orders" : ord.Still >= 0 ? "lying still" : ord.Kind switch
        {
            Orders.Kind.Harvest when ord.Carried => "carried by the carryall",
            Orders.Kind.Harvest when ord.Lift is not null => "waiting for the carryall",
            Orders.Kind.Harvest or Orders.Kind.Home when s.Commander && ord.Doing == Orders.Doing.Home && ord.Dock is null => "waiting for a refinery",
            Orders.Kind.Harvest => ord.Doing switch { Orders.Doing.Home => "going home", Orders.Doing.Waiting => "unloading", _ => "harvesting" },
            Orders.Kind.Home => "going home",
            Orders.Kind.Guard => ord.Firing ? "firing" : ord.Foe is not null ? "closing" : "on guard",
            Orders.Kind.Attack => ord.Firing ? "firing" : "closing",
            _ => "on its way",
        };
        o.Line = (picked.Count switch
        {
            _ when s.Commander && making != "" => making,                // the command game: what the picked building is making, in the line's place
            0 => overSaid,
            1 => $"{ExtraKinds.Name(picked[0].Type) ?? "machine"}{(picked[0].Type == ExtraKinds.Harvester ? $" load {picked[0].Load}" : "")}, {Doing(picked[0].Order)}",
            var n => $"{n} machines: {string.Join(", ", picked.GroupBy(k => Doing(k.Order)).Select(g => $"{g.Count()} {g.Key}"))}",
        }) + (s.Commander ? Structures.Power(s, 0) is var (made, used) ? $"   credits {s.SpiceBank} of {Structures.Storage(s, 0)}   power {made}/{used}" : "" : $"   credits {s.SpiceBank}");
        // the keys, a few at a time: the line changes every four seconds
        string[] help = ["click or drag: pick   shift: more   double click: all of a kind", "right click: send - ground, a field, the refinery, a foe",
            "wheel, + -, PgUp PgDn: zoom   stick or screen edge: slide", "middle drag: move the ground   Home: the base   Tab: next machine", s.Commander ? "B: the yard's bar   click a building: its bar   1 2 3 ...: build   C: cancel" : "Space: over the picked   S: stop them   B or a click on the refinery: buy",
            s.Commander ? "only rock is safe from the worm" : "O: back to the soldier"];
        // the command game: the keys are a page of their own (H, OverKeys), not a line of the readout. The line under the
        // first says what one picked unit has left
        o.Help = !s.Commander ? "OVERHEAD  " + help[Audio.Frame / 200 % help.Length]
            : picked.Count == 1 && Orders.Units(s, 0).Where(u => u.Type == picked[0].Type && u.X == picked[0].X && u.Z == picked[0].Z).Select(u => (Orders.Unit?)u).FirstOrDefault() is { } one
                ? $"Hit points {Orders.HitPointsOf(s, one)} of {Structures.Unit(one.Type).HitPoints}" : " ";
        if (s.Commander)                                                     // the command game: all of it on its own panel (rules CommandPanel)
        {
            var (made2, used2) = Structures.Power(s, 0);
            var status = making != "" ? making : picked.Count switch
            {
                0 => overSaid,
                1 => $"{ExtraKinds.Name(picked[0].Type) ?? "machine"}{(picked[0].Type == ExtraKinds.Harvester ? $" load {picked[0].Load}" : "")}, {Doing(picked[0].Order)}",
                var n => $"{n} picked: {string.Join(", ", picked.GroupBy(k => Doing(k.Order)).Select(g => $"{g.Count()} {g.Key}"))}",
            };
            if (status.Length > 0) status = char.ToUpperInvariant(status[0]) + status[1..];
            var goal = (s.Sortie?.Goal ?? "") + "    H: keys";
            s.CommandShown = new CommandPanel.Shown(status, $"Credits {s.SpiceBank}/{Structures.Storage(s, 0)}  Power {made2}/{used2}", o.Help,
                overBuilding is null ? [] : [.. OverheadPage().Select(e => (e.Name.Length == 0 ? "" : char.ToUpperInvariant(e.Name[0]) + e.Name[1..], e.Cost, e.Can))],
                overKeys ? OverKeys : overBriefed || s.Sortie is not { Brief.Length: > 0 } ? null : s.Sortie.Brief, goal);
            if (s.CommandClick is var press and >= 0)
            {
                s.CommandClick = -1;
                if (press == CommandPanel.Base) { var me = s.Entities.All[0]; OverheadGo(me.UW(0x4A), me.UW(0x4E)); }
                else if (press == CommandPanel.Stop) OverheadStop();
                else if (OverheadList().Count > PageButtons && press == PageButtons - 1) overPage ^= 1;   // More / Back
                else OverheadBuild((OverheadList().Count > PageButtons ? overPage * (PageButtons - 1) : 0) + press);
            }
        }
        o.QueueRedraw();
    }

    /// <summary>HUNTER_LIVE's "rts": the overhead view driven as the mouse drives it.</summary>
    string OverheadLive(string[] a)
    {
        var s = play.State;
        double D(int i) => double.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture);
        switch (a.Length > 1 ? a[1] : "")
        {
            case "on": OverheadSet(true); return overheadOn ? "on" : "not here";
            case "off": OverheadSet(false); return "off";
            case "cam":
                (overX, overZ, overHigh) = (D(2), D(3), a.Length > 4 ? D(4) : overHigh);
                overView = Overhead.Over(s.Ground, overX, overZ, overHigh);
                return $"eye {overView.Eye.X:F0},{overView.Eye.Y:F0},{overView.Eye.Z:F0}";
            case "pick": return Overhead.Pick(overView, s.Ground, D(2), D(3)) is var (x, z) ? $"{x},{z}" : "none";
            case "project": return OverheadPixel((int)D(2), (int)D(3)) is { } p ? $"{p.X:F1},{p.Y:F1}" : "behind";
            case "select": return OverheadPick(D(2), D(3), a.Length > 4 && a[4] == "more");
            case "box": return OverheadBox(new Rect2((float)D(2), (float)D(3), (float)(D(4) - D(2)), (float)(D(5) - D(3))).Abs(), a.Length > 6 && a[6] == "more");
            case "order": return OverheadOrder(D(2), D(3));
            case "units":
                return string.Join("\n", Orders.Units(s).Select(u => $"{(s.Commander ? u.Side == 0 ? "mine " : "theirs " : "")}{ExtraKinds.Name(u.Type)} {u.X},{u.Z} load {u.Load}{(u.Order is { } o ? $" {o.Kind} {o.Doing} to {o.X},{o.Z}{(o.Firing ? " firing" : "")}" : "")} pixel {(OverheadPixel(u.X, u.Z) is { } q ? $"{q.X:F0},{q.Y:F0}" : "-")}")
                    .Concat(s.Wings.Concat(s.Visitors).Select(w => $"{(w.Owner == 0 ? "mine " : "theirs ")}carryall {(int)w.X},{(int)w.Z} {(w.Trip is { } t ? $"{t.Step} with {t.Load.Count}" : w.Doing)}"))
                    .Concat(s.Flappers.Select(f => $"{(f.Owner == 0 ? "mine " : "theirs ")}flapper {(int)f.X},{(int)f.Z} {f.Doing} hit points {f.Hp}")));
            case "picked": return string.Join("\n", OverheadPicked().Select(k => $"{ExtraKinds.Name(k.Type)} {k.X},{k.Z}{(k.Order is { } o ? $" {o.Kind}" : "")}"));
            case "foes": return string.Join("\n", Orders.Foes(s, 0).Select(f => $"{(f.Worm ? "worm" : $"type {f.Type:X2}")} {f.X},{f.Z} pixel {(OverheadPixel(f.X, f.Z) is { } q ? $"{q.X:F0},{q.Y:F0}" : "-")}"));
            case "zoom": OverheadZoom(D(2), a.Length > 4 ? D(3) : Overhead.MidX, a.Length > 4 ? D(4) : Overhead.MidRow); return $"height {overHigh:F0} over {overX:F0},{overZ:F0}";
            case "brief": overBriefed = true; return "briefing put away";
            case "keys": overKeys = !overKeys; return overKeys ? "the keys' page is up" : "the keys' page is away";
            case "shadows": overUnitShadows = a.Length > 2 && a[2] == "on"; return overUnitShadows ? "units throw shadows" : "units throw none";   // a check's switch
            case "next": return OverheadNext() + $" at {overX:F0},{overZ:F0}";
            case "stop": return OverheadStop();
            case "kind": return OverheadKind(D(2), D(3), false);
            case "shop": return OverheadShop();
            case "build": return OverheadBuild((int)D(2));
            case "cancel": if (overBuilding is { } cb) Structures.Cancel(s, cb); return "cancelled";
            case "repair": return overBuilding is { Side: 0 } rb ? Structures.Repair(s, rb) ?? (rb.Repairing ? "repairing" : "repair stopped") : "no building of yours picked";
            case "place": return OverheadPlace((int)D(2), (int)D(3));
            case "placenear":                                                    // a check's aid: the yard's finished building set down by the yard where it fits, and picked
            {
                if (Structures.Of(s, 0).FirstOrDefault(b => b.Kind == Structures.Kind.Yard && b.Ready) is not { } ready) return "nothing is ready to place";
                if (Structures.PlaceNear(s, ready) is { } no) return no;
                overBuilding = Structures.Of(s, 0).Last(); overPicks.Clear();
                return $"{overBuilding.Info.Name} placed at squares {overBuilding.Cx},{overBuilding.Cz}, hit points {Structures.HitPoints(s, overBuilding)}";
            }
            case "fly":                                                          // a check's aid: an aircraft of a side put in the air - rts fly ornithopter|carryall SIDE X Z
            {
                int side = (int)D(3), fx = (int)D(4), fz = (int)D(5), high = s.Ground.Height((ushort)fx, (ushort)fz);
                if (a[2] == "ornithopter") s.Flappers.Add(new Raid.Flapper { Owner = side, X = fx, Z = fz, Y = high + Raid.High, Home = (fx, fz) });
                else if (a[2] == "carryall") s.Wings.Add(new Ferry.Wing { Owner = side, X = fx, Z = fz, Y = high + Ferry.High });
                else return "ornithopter or carryall";
                return $"{a[2]} of side {side} at {fx},{fz}; ornithopters {string.Join(" ", s.Flappers.Select(f => $"[side {f.Owner} {f.Doing} hp {f.Hp} at {(int)f.X},{(int)f.Z}]"))}";
            }
            case "bring":                                                        // a check's aid: a carryall of his put twelve squares east of a place, bringing one unit there - rts bring NAME X Z [SIDE] (a name's spaces as _)
            {
                var kind = Enumerable.Range(0, 256).Where(t => ExtraKinds.Name(t) == a[2].Replace('_', ' ')).DefaultIfEmpty(-1).First();
                if (kind < 0) return "no such unit";
                int bx = (int)D(3), bz = (int)D(4), from = Math.Min(bx + 12 * 512, 65535);
                var whose = a.Length > 5 ? (int)D(5) : 0;
                var carrier = new Ferry.Wing { Owner = whose, X = from, Z = bz, Y = s.Ground.Height((ushort)from, (ushort)bz) + Ferry.High };
                var trip = new Airlift.Trip { Step = Airlift.Step.Carry, To = (bx, bz) };
                trip.Load.Add(new Unloading.Cargo { Order = new Orders.Order { Owner = whose, Type = kind }, HitPoints = Structures.Unit(kind).HitPoints, Fuel = 0x40, Rounds = 99 });
                carrier.Trip = trip; s.Visitors.Add(carrier);
                return $"a carryall at {from},{bz} brings a {ExtraKinds.Name(kind)} to {bx},{bz}";
            }
            case "fill":                                                         // a check's aid: every harvester of his on the ground gets a full load, or only the one nearest a place (no order is given) - rts fill [X Z]
            {
                var full = s.Entities.All.Where(e => e.Alive && e.W(4) == ExtraKinds.Harvester && e.Side == 0 && !s.FerryHeld.Contains(e)).ToList();
                if (a.Length > 3) full = [.. full.OrderBy(e => Math.Max(Math.Abs(e.UW(0x4A) - (int)D(2)), Math.Abs(e.UW(0x4E) - (int)D(3)))).Take(1)];
                foreach (var e in full) e.Load = Refinery.CapacityOf(s);
                return full.Count == 0 ? "he has no harvester on the ground" : $"full: {string.Join(" | ", full.Select(e => $"{e.UW(0x4A)},{e.UW(0x4E)} load {e.Load}"))}";
            }
            case "harvest": case "home":                                         // a check's aid: his harvester nearest a place is told to harvest where it stands, or sent home by hand to his first refinery - rts harvest|home X Z
            {
                int hx = (int)D(2), hz = (int)D(3);
                var near = Orders.Units(s, 0).Where(u => u.Type == ExtraKinds.Harvester).OrderBy(u => Math.Max(Math.Abs(u.X - hx), Math.Abs(u.Z - hz))).Cast<Orders.Unit?>().FirstOrDefault();
                if (near is not { } hu) return "he has no harvester on the ground";
                if (a[1] == "harvest") return $"harvester at {hu.X},{hu.Z}: {Orders.Give(s, hu.Type, hu.X, hu.Z, 0, Orders.Kind.Harvest, hu.X, hu.Z) ?? "told to harvest there"}";
                if (Structures.Of(s, 0).FirstOrDefault(b => b.Kind == Structures.Kind.Refinery) is not { } to) return "he has no refinery";
                return $"harvester at {hu.X},{hu.Z}: {Orders.Give(s, hu.Type, hu.X, hu.Z, 0, Orders.Kind.Home, to.X, to.Z) ?? $"sent home to {to.X},{to.Z}"}";
            }
            case "hurt":                                                         // a check's aid: the unit nearest a place takes this much off its hit points - rts hurt X Z AMOUNT
            {
                int tx = (int)D(2), tz = (int)D(3);
                var hit = Orders.Units(s).OrderBy(u => Math.Max(Math.Abs(u.X - tx), Math.Abs(u.Z - tz))).Cast<Orders.Unit?>().FirstOrDefault();
                if (hit is not { } hu) return "no unit";
                var had = Orders.HitPointsOf(s, hu);
                Orders.Hurt(s, hu, (int)D(4));
                return $"{(hu.Side == 0 ? "his" : "their")} {ExtraKinds.Name(hu.Type)} at {hu.X},{hu.Z} load {hu.Load}: {had} hit points, {(int)D(4)} taken";
            }
            case "spice":                                                        // the levels of spice on the squares four round a place, north up; and all of the map's - rts spice X Z
            {
                int cx = (int)D(2) >> 9, cz = (int)D(3) >> 9;
                var levels = Enumerable.Range(-4, 9).Select(dz => string.Concat(Enumerable.Range(-4, 9).Select(dx => Spice.On(s, cx + dx, cz - dz) switch { 0 => ".", 1 => "o", _ => "O" })));
                return $"round square {cx},{cz}: {string.Join(" / ", levels)}; on it {Spice.On(s, cx, cz)}; all levels {s.SpiceOn.Sum(b => (int)b)}";
            }
            case "air":                                                          // every aircraft: whose, what it does, its hit points, where
                return string.Join("\n", s.Flappers.Select(f => $"ornithopter side {f.Owner} {f.Doing} hp {f.Hp} at {(int)f.X},{(int)f.Z}")
                    .Concat(s.Wings.Concat(s.Visitors).Select(w => $"carryall side {w.Owner} {w.Doing} hp {w.Hp} at {(int)w.X},{(int)w.Z}{(w.Trip is { } job ? $" {job.Step} with {job.Load.Count}{(job.Seek ? " SEEKING" : "")}" : "")}{(w.Sought ? " SEEKING" : "")}")).DefaultIfEmpty("none"));
            case "put":                                                          // a check's aid: a building of his set down whole by his yard, and picked
                if (!System.Enum.TryParse<Structures.Kind>(a[2], true, out var putKind)) return "no such building";
                overBuilding = Structures.Grant(s, 0, putKind); overPicks.Clear();
                return overBuilding is { } put ? $"{put.Info.Name} at squares {put.Cx},{put.Cz}" : "no room by the yard";
            case "faults": return Squares.Faults(s) is { Count: > 0 } faults ? string.Join("\n", faults) : "each on a square of its own";   // a check
            case "squares": return OverheadSquares(D(2), D(3)) is var (qx, qz, qv) ? $"{qx},{qz} valid {qv}" : "none";
            case "building": overBuilding = OverheadBuildingAt(D(2), D(3)); return overBuilding?.Info.Name ?? "none";
            case "base":
                return string.Join("\n", s.Structures.Select(b => $"side {b.Side} {b.Info.Name} squares {b.Cx},{b.Cz} hit points {Structures.HitPoints(s, b)}{(b.Building ? b.Ready ? $" READY {Structures.Table[b.Next].Name}" : $" building {(b.Structure ? Structures.Table[b.Next].Name : ExtraKinds.Name(b.Item))} {b.CountDown >> 8} left" : "")} pixel {(OverheadPixel(b.X, b.Z) is { } q ? $"{q.X:F0},{q.Y:F0}" : "-")}"))
                    + $"\npower {Structures.Power(s, 0)} storage {Structures.Storage(s, 0)} bank {s.SpiceBank} / theirs {s.PlayerAt(1).SpiceBank}; picked {overBuilding?.Info.Name ?? "none"}; bar {string.Join(" | ", OverheadList().Select(i => $"{i.Name} {i.Cost}{(i.Can ? "" : " (no)")}"))}";
            case "cover":
                var (turn, rows) = Overhead.Cover(overView, s.Ground);
                return $"wedge from {turn.EyeX:F0},{turn.EyeZ:F0} rows {rows}";
            default: return "rts on | off | cam X Z [HEIGHT] | pick SX SY | project X Z | select SX SY [more] | kind SX SY | box X0 Y0 X1 Y1 [more] | order SX SY | zoom FACTOR [SX SY] | next | stop | units | picked | foes | cover";
        }
    }
}

/// <summary>The overhead view's marks over the picture, in game pixels (a child of the game picture, as QuickPick): a box on
/// each machine that takes orders (gold on the picked ones; the command game: its square), a line from each to where it is
/// going (red to a foe), a red box on each foe, the drag's box, the pointer, and two lines of text.</summary>
public partial class OverheadOverlay : Node2D
{
    public readonly List<(Vector2 At, bool Picked)> Marks = [];
    public readonly List<(Vector2 From, Vector2 To, bool Foe)> Ways = [];
    public readonly List<Vector2> Foes = [];
    public Rect2? Box;
    public Vector2? Shop;
    /// <summary>The command game: the squares of what is picked (gold) and of what it goes for (red), as they lie on the ground.</summary>
    public readonly List<(Vector2[] Corners, bool Foe)> Frames = [];
    public readonly List<(string Text, bool Can)> Bar = [];
    public (Vector2[] Corners, bool Valid)? Footprint;
    public Vector2? Pointer;
    public string Line = "";
    public string Help = "";
    /// <summary>The command game: no text or list over the picture - they are on its own panel (rules CommandPanel).</summary>
    public bool Console;
    readonly Font font = ThemeDB.FallbackFont;

    public OverheadOverlay() => ZIndex = 19;

    /// <summary>The part of a line inside the view, or null when none of it is: the marks stay off the panel.</summary>
    static (Vector2 A, Vector2 B)? Inside(Rect2 r, Vector2 a, Vector2 b)
    {
        float t0 = 0, t1 = 1;
        var d = b - a;
        foreach (var (p, q) in new[] { (-d.X, a.X - r.Position.X), (d.X, r.End.X - a.X), (-d.Y, a.Y - r.Position.Y), (d.Y, r.End.Y - a.Y) })
        {
            if (p == 0) { if (q < 0) return null; continue; }
            var t = q / p;
            if (p < 0) t0 = Math.Max(t0, t); else t1 = Math.Min(t1, t);
        }
        return t0 > t1 ? null : (a + d * t0, a + d * t1);
    }

    public override void _Draw()
    {
        var view = new Rect2(0, 0, 320, 139);
        var gold = new Color(1f, 0.9f, 0.3f);
        var red = new Color(1f, 0.3f, 0.25f);
        foreach (var (from, to, foe) in Ways)
            if (Inside(view, from, to) is var (a, b)) DrawDashedLine(a, b, new Color(foe ? red : gold, 0.8f), 1, 3);
        foreach (var at in Foes)
            if (view.HasPoint(at)) DrawRect(new Rect2(at.X - 6, at.Y - 6, 12, 12), red, false, 1);
        foreach (var (at, picked) in Marks)
        {
            if (!picked || !view.HasPoint(at)) continue;                     // a square means picked: none on the rest
            DrawRect(new Rect2(at.X - 7, at.Y - 7, 14, 14), gold, false, 1);
        }
        if (Shop is { } shop && view.HasPoint(shop)) DrawRect(new Rect2(shop.X - 9, shop.Y - 7, 18, 14), new Color(0.4f, 0.9f, 1f, 0.9f), false, 1);
        void Outline(Vector2[] corners, Color colour)
        {
            for (var i = 0; i < corners.Length; i++)
                if (Inside(view, corners[i], corners[(i + 1) % corners.Length]) is var (a, b)) DrawLine(a, b, colour, 1);
        }
        foreach (var (corners, foe) in Frames) Outline(corners, foe ? red : gold);
        if (Footprint is var (place, ok)) Outline(place, ok ? new Color(0.3f, 1f, 0.4f) : red);
        if (!Console && Bar.Count > 0)
        {
            DrawRect(new Rect2(0, 19, 112, 4 + 8 * Bar.Count), new Color(0, 0, 0, 0.5f));
            for (var i = 0; i < Bar.Count; i++)
                DrawString(font, new Vector2(3, 27 + 8 * i), Bar[i].Text, HorizontalAlignment.Left, 240, 6, i == 0 ? gold : Bar[i].Can ? Colors.White : new Color(0.6f, 0.6f, 0.6f));
        }
        if (Box is { } box) DrawRect(box.Intersection(view), new Color(1, 1, 1, 0.9f), false, 1);
        if (Pointer is { } p)
        {
            DrawLine(p - new Vector2(4, 0), p + new Vector2(4, 0), Colors.White, 1);
            DrawLine(p - new Vector2(0, 4), p + new Vector2(0, 4), Colors.White, 1);
        }
        if (Console) return;
        DrawRect(new Rect2(0, 0, 320, 18), new Color(0, 0, 0, 0.45f));
        DrawString(font, new Vector2(3, 7), Help, HorizontalAlignment.Left, 314, 6, Colors.White);
        DrawString(font, new Vector2(3, 15), Line, HorizontalAlignment.Left, 314, 6, gold);
    }
}
