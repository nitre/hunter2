namespace Hunter.Rules;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL (Wormie's command game): THE COMMAND PANEL. The panel's instrument rows drawn new
/// for the game with no soldier, as ScrPanel does for a race: Hunter's gauges (a soldier's place, the clock, radar, life,
/// weapon, score, fuel) and its TALK, GIVE, QUIT and save buttons mean nothing there.
/// - THE READOUT, the panel's width to the side buttons, black, in the game's own message lettering (the main font). Its
///   first line, yellow: what is picked or what the picked building is making, and at its right end the credits and the
///   power.
/// - THE BUILD BUTTONS under that line, with a building picked: one raised button for each thing it can be asked for,
///   twelve places (three rows of four), its name at the left and its price at the right; one that cannot be started
///   now is flat and dim. A press on a button asks for it; the number keys do the same in the buttons' order (1 2 3 4
///   the top row, and on). A name too wide for its button takes the next shorter one (Names), Dune II's own short
///   names first. With no building picked: the keys, two lines that stand still.
/// - THE SIDE BUTTONS, where TALK, GIVE and QUIT were: BASE (the view back over the base), STOP (the picked ones stop),
///   QUIT. No save button: the command game is not saved yet.
/// The message strip under it is the panel's own (Refinery.Say prints there). What to show is the view's to say
/// (WorldState.CommandShown); a press here that is the view's to act on is left in WorldState.CommandClick.</summary>
public static class CommandPanel
{
    /// <summary>What the readout shows: the first line's left and right ends, the keys' line, and a picked building's list.</summary>
    public sealed record Shown(string Status, string Right, string Help, (string Name, int Cost, bool Can)[] List, string[]? Brief = null, string Foot = "")
    {
        public string Key => $"{Foot}|{Status}|{Right}|{Help}|{string.Join("|", List.Select(e => $"{(e.Can ? "+" : "-")}{e.Name} {e.Cost}"))}|{(Brief is null ? "" : string.Join("/", Brief))}";
    }

    /// <summary>A press's meaning for the view: BASE, STOP, or a build button's number (0-11).</summary>
    public const int Base = 100, Stop = 101;

    const int Black = 0, White = 3, Yellow = 7, Edge = 11, Grey = 12, Dim = 13, Plate = 14, Groove = 15;
    const int Rows = 40;                                                           // the instrument rows: 0-39, the message strip under them
    const int TextX0 = 3, TextX1 = 288;                                            // the readout, inside its side edges
    const int HelpY = 11, HelpPitch = 9, FootY = 31;                               // the keys' lines; the last line
    const int Across = 4, Down = 3, BuildWide = 70, BuildPitch = 72, BuildHigh = 10, BuildY0 = 9;   // the build buttons: 4 x 3 under the first line
    const int SideX0 = 293, SideX1 = 318, SideHigh = 11, SideGap = 2, SideY0 = 1;  // the side buttons
    static readonly string[] Side = ["BASE", "STOP", "QUIT"];

    /// <summary>A long name's shorter ones, the next tried when the one before is too wide for a build button.</summary>
    static readonly Dictionary<string, string[]> Names = new()
    {
        ["Concrete x 4"] = ["Concrete x4", "Slab x4"], ["Light Factory"] = ["Light Fctry", "Light F."], ["Heavy Factory"] = ["Heavy Fctry", "Heavy F."],
        ["Hi-Tech Factory"] = ["Hi-Tech"], ["Rocket Turret"] = ["R-Turret"], ["Ornithopter"] = ["'Thopter", "Thopter"], ["Devastator"] = ["Devastatr", "Devast."], ["Siege tank"] = ["Siege Tnk", "Siege"], ["Repair Bay"] = ["Repair"],
    };

    sealed class State { public bool Painted; public string Key = "\0"; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Panel, State> States = new();

    static int Wide(Panel p, string t) => t.Sum(c => p.MainFontWidth(c) + 1) - 1;

    /// <summary>A line of the main font at pixel x, y in one colour, nothing drawn past clip.</summary>
    static void Draw(Panel p, int x, int y, string t, int colour, int clip)
    {
        var px = p.Pixels.Pixels;
        foreach (var c in t)
        {
            for (var line = 0; line < 8; line++)
            {
                var bits = p.MainFontLine(c, line);
                for (var b = 0; b < 8; b++)
                    if ((bits >> (7 - b) & 1) != 0 && x + b <= clip && (uint)(y + line) < Panel.Rows) px[(y + line) * 320 + x + b] = (byte)colour;
            }
            x += p.MainFontWidth(c) + 1;
        }
    }

    static (int Y0, int Y1) SideRows(int k) => (SideY0 + k * (SideHigh + SideGap), SideY0 + k * (SideHigh + SideGap) + SideHigh - 1);
    static (int X0, int Y0) BuildAt(int i) => (TextX0 + i % Across * BuildPitch, BuildY0 + i / Across * BuildHigh);

    /// <summary>Once a pass, in place of Hunter's UpdatePanel: the panel painted once, the readout when what it shows changed.</summary>
    public static void Update(WorldState s, Panel p)
    {
        var st = States.GetOrCreateValue(p);
        p.Racing = true;                                                           // Hunter's own readouts are not drawn over it
        var px = p.Pixels.Pixels;
        void Fill(int x0, int y0, int x1, int y1, int c) { for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++) px[y * 320 + x] = (byte)c; }
        // a raised button: its face, a light top and left edge, a dark bottom and right one; flat: its face in the groove's colour, a dim rim
        void Button(int x0, int y0, int x1, int y1, bool raised)
        {
            Fill(x0, y0, x1, y1, raised ? Plate : Groove);
            Fill(x0, y0, x1, y0, raised ? Grey : Edge); Fill(x0, y0, x0, y1, raised ? Grey : Edge);
            Fill(x0, y1, x1, y1, Edge); Fill(x1, y0, x1, y1, Edge);
        }
        if (!st.Painted)
        {
            st.Painted = true;
            Fill(0, 0, 319, Rows - 1, Groove);
            Fill(0, 0, 0, Rows - 1, Grey); Fill(1, 0, 1, Rows - 1, Edge);          // the readout's side edges
            Fill(TextX1 + 2, 0, TextX1 + 2, Rows - 1, Edge); Fill(TextX1 + 3, 0, TextX1 + 3, Rows - 1, Grey);
            // the message strip under them: its box as wide as the panel, its left edge the readout's own (Hunter's panel
            // picture has it set in by a letter each side, narrower than the readout above it)
            Fill(0, Rows, 319, Panel.Rows - 1, Black);
            Fill(0, Rows, 319, Rows, Edge); Fill(0, Panel.Rows - 1, 319, Panel.Rows - 1, Edge);
            Fill(0, Rows, 0, Panel.Rows - 1, Grey); Fill(1, Rows, 1, Panel.Rows - 1, Edge);
            Fill(318, Rows, 318, Panel.Rows - 1, Edge); Fill(319, Rows, 319, Panel.Rows - 1, Grey);
            for (var k = 0; k < Side.Length; k++)
            {
                var (y0, y1) = SideRows(k);
                Button(SideX0, y0, SideX1, y1, true);
                Draw(p, SideX0 + (SideX1 - SideX0 + 1 - Wide(p, Side[k])) / 2, y0 + 2, Side[k], White, SideX1 - 1);
            }
        }
        var shown = s.CommandShown ?? new Shown("", "", "", []);
        if (shown.Key == st.Key) return;
        st.Key = shown.Key;
        Fill(2, 0, TextX1 + 1, Rows - 1, Black);
        if (shown.Brief is { Length: > 0 } brief)                                  // a mission's briefing: its name, then its lines, the whole readout
        {
            for (var i = 0; i < brief.Length && i < Rows / 8; i++) Draw(p, TextX0, i * 8, brief[i], i == 0 ? Yellow : White, TextX1);
            return;
        }
        var right = TextX1 - Wide(p, shown.Right);
        var status = shown.Status;
        if (shown.List.Length <= Across * (Down - 1)) Draw(p, TextX0, FootY, shown.Foot, Yellow, TextX1);   // the last line, free with eight buttons or fewer: a mission's goal
        else if (shown.List.Length < Across * Down && BuildAt(shown.List.Length) is var (fx, fy) && fx + 4 + Wide(p, shown.Foot) <= TextX1)
            Draw(p, fx + 4, fy + 1, shown.Foot, Yellow, TextX1);                   // ... or beside the last row's buttons, where it fits
        else if (status.Length == 0) status = shown.Foot;                          // ... or in the first line's place, while that has nothing to say
        Draw(p, TextX0, 0, status, Yellow, right - 6);
        Draw(p, right, 0, shown.Right, Yellow, TextX1);
        if (shown.List.Length == 0)                                           // the keys: a line each, standing still
        {
            var lines = shown.Help.Split('\n');
            for (var n = 0; n < lines.Length; n++) Draw(p, TextX0, HelpY + n * HelpPitch, lines[n], White, TextX1);
            return;
        }
        for (var i = 0; i < shown.List.Length && i < Across * Down; i++)
        {
            var (name, cost, can) = shown.List[i];
            if (name.Length == 0) continue;                                        // a page's empty place
            var (x0, y0) = BuildAt(i);
            Button(x0, y0, x0 + BuildWide - 1, y0 + BuildHigh - 1, can);
            var price = cost < 0 ? "" : cost.ToString();                           // (a button with no price: the page's turn)
            var room = BuildWide - 6 - Wide(p, price) - 3;                         // the name's room: the button less its edges, the price and a gap
            var label = new[] { name }.Concat(Names.GetValueOrDefault(name) ?? []).FirstOrDefault(n => Wide(p, n) <= room) ?? (Names.GetValueOrDefault(name)?[^1] ?? name);
            Draw(p, x0 + 3, y0 + 1, label, can ? White : Dim, x0 + 2 + room);
            Draw(p, x0 + BuildWide - 3 - Wide(p, price), y0 + 1, price, can ? Yellow : Dim, x0 + BuildWide - 3);
        }
    }

    /// <summary>A press on the panel at its pixel (x, y): QUIT quits; BASE, STOP and a build button are left for the view
    /// (WorldState.CommandClick). Nothing else on the panel does anything in the command game.</summary>
    public static void Click(WorldState s, int x, int y)
    {
        if (x >= SideX0 && x <= SideX1)
        {
            for (var k = 0; k < Side.Length; k++)
                if (SideRows(k) is var (y0, y1) && y >= y0 && y <= y1)
                {
                    if (k == 2) Keys.QuitKey(s); else s.CommandClick = k == 0 ? Base : Stop;
                    return;
                }
            return;
        }
        if (s.CommandShown is not { List.Length: > 0, Brief: null } shown) return;
        for (var i = 0; i < shown.List.Length && i < Across * Down; i++)
            if (BuildAt(i) is var (x0, y0) && x >= x0 && x < x0 + BuildWide && y >= y0 && y < y0 + BuildHigh) { s.CommandClick = i; return; }
    }
}
