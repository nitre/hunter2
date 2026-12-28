namespace Hunter.Rules;

/// <summary>THE COMMAND GAME's level screen (ScrScreenArt, the league screen's look): a row for each of the campaign's steps
/// with its missions side by side - ours (Mission.All, one a step) first, then the whole levels of that step (Level.Step).
/// Any of them may be picked. The step to play next is lit: the one after a win, the same one after a loss.</summary>
public static class LevelScreen
{
    /// <summary>A mission's button: this and its number (Mission.Number); 0 is the island's own game.</summary>
    public const int PickHandler = 0x5D00, BackHandler = 0x5CFF;
    const int Left = 8, Right = 311, Top = 25, Row = 16, NamesLeft = 26, NewsY = 172;

    /// <summary>The step a mission belongs to (1 the first).</summary>
    public static int StepOf(int number, GameData d) => Mission.Number(number, d)?.Level?.Step ?? Math.Max(1, number);

    /// <summary>The campaign's steps.</summary>
    public static int Steps(GameData d) => Math.Max(Mission.All.Length, d.Levels.Count == 0 ? 0 : d.Levels.Max(m => m.Level!.Step));

    /// <summary>The step to play after this mission: the next one when it was won, else its own again.</summary>
    public static int NextStep(int number, bool won, GameData d) => Math.Min(Steps(d), StepOf(number, d) + (won ? 1 : 0));

    /// <summary>The line the screen shows after a mission.</summary>
    public static string News(int number, bool won, GameData d) =>
        Mission.Number(number, d) is not { } m ? "" : !won ? $"{m.Name} is lost. Try again"
        : StepOf(number, d) == Steps(d) ? $"{m.Name} is won, and the desert with it" : $"{m.Name} is won. Pick the next";

    public static (List<Menus.Button> Buttons, ScrScreenArt Art) Draw(IndexedScreen s, Ui ui, (byte[] Pixels, ushort[] Palette) pan, GameData d, int step, string? news)
    {
        s.Clear();
        var a = ScrLeagueScreen.Page(ui, pan, "Wormie");
        var buttons = new List<Menus.Button>();
        var numbers = Enumerable.Range(1, Mission.All.Length + d.Levels.Count).ToLookup(n => StepOf(n, d));
        var steps = Steps(d);
        var wide = (Right - NamesLeft) / Math.Max(1, numbers.Max(g => g.Count()));
        for (var i = 1; i <= steps; i++)
        {
            var y = Top + (i - 1) * Row;
            a.Well(Left, y, Right, y + Row - 2);
            a.Centre(i.ToString(), (Left + NamesLeft) / 2, y + 4, i == step ? ScrScreenArt.Mine : ScrScreenArt.Heading);
            var x = NamesLeft;
            foreach (var n in numbers[i])
            {
                var name = Mission.Number(n, d)!.Name;
                a.Write(name, x + 3, y + 4, i == step ? ScrScreenArt.Mine : ScrScreenArt.Text);
                buttons.Add(new Menus.Button(x, x + wide, y, y + Row - 1, PickHandler + n, name));
                x += wide;
            }
        }
        if (!string.IsNullOrEmpty(news)) a.Centre(news, 160, NewsY, ScrScreenArt.Mine);
        buttons.AddRange(ScrLeagueScreen.CommandBar(a, [("The Island", PickHandler), ("Back", BackHandler)]));
        return (buttons, a);
    }
}
