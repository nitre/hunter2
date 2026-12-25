using System.Linq;
using Godot;
using Hunter.Rules;

namespace Hunter;

/// <summary>STUNTIN's league between the league screen and the race: the league itself (kept in user://scr_league.json, or
/// HUNTER_SCR_LEAGUE's file), the race being run and its result. A race ends ShowFor frames after the player crosses the
/// line; a race left before that (Quit Game) is a loss with the other point to the opponent, as the original's.</summary>
public static class ScrLeagueRun
{
    /// <summary>Frames the finish is held before the league screen comes back.</summary>
    const int ShowFor = 150;
    static ScrLeague? _league;
    static int _after;
    static ScrLeague.Result? _result;

    /// <summary>The race on now (null: none, or practice).</summary>
    public static ScrRace.Opponent? Race { get; set; }
    /// <summary>A practice drive from the league screen is on (no opponent, nothing counted).</summary>
    public static bool Practice { get; set; }
    /// <summary>The line the league screen shows after a round.</summary>
    public static string? News { get; set; }
    /// <summary>A round just played, its results screen still to show (the player's race, null when he sat it out), and its number.</summary>
    public static (ScrLeagueScreen.RaceReport? Race, int Round)? Played { get; set; }
    static ScrLeagueScreen.RaceReport? _report;

    /// <summary>Checks: HUNTER_SCR_LEAGUE_AUTO runs the league without a player at the screens - the car picked, each round's
    /// race started (or sat out), no pictures or results screens (the race itself is the autopilot's: HUNTER_SCR_AUTO).</summary>
    public static readonly bool Auto = System.Environment.GetEnvironmentVariable("HUNTER_SCR_LEAGUE_AUTO") is { Length: > 0 };
    /// <summary>Checks: HUNTER_SCR_LEAGUE_LOG names a file each round is appended to as one JSON line (the round's races, the
    /// table and points, the player's race and its hits / restarts / wrecks, the season's moves).</summary>
    static readonly string? LogPath = System.Environment.GetEnvironmentVariable("HUNTER_SCR_LEAGUE_LOG") is { Length: > 0 } lp ? lp : null;

    static void LogRound(ScrLeague l, int season, int round, bool super, ScrLeagueScreen.RaceReport? race, int fromDivision)
    {
        if (LogPath is null) return;
        var names = Names();
        object Driver(int id) => new { id, name = names[id], points = l.Points(id), wins = l.Wins[id], races = l.Races[id], player = id == ScrLeague.Player };
        var line = new
        {
            time = System.DateTime.Now.ToString("HH:mm:ss"), season, round = round + 1, super, division = ScrLeague.DivisionNames[fromDivision],
            playerDivisionNow = ScrLeague.DivisionNames[l.PlayerDivision], news = News, champion = l.Champion,
            seasonEnded = l.Round == 0 && l.Season > season, endedFrom = l.EndedFrom >= 0 ? ScrLeague.DivisionNames[l.EndedFrom] : null,
            endedTo = l.EndedTo >= 0 ? ScrLeague.DivisionNames[l.EndedTo] : null,
            race = race is { } r ? new
            {
                track = ScrIsland.Tracks[r.Track], opponent = names[r.Opponent],
                me = new { finishedAt = r.Me.FinishedAt, bestLap = r.Me.BestLap, restarts = r.Me.Restarts, wrecked = r.Me.Wrecked, damage = r.Me.Damage },
                them = new { finishedAt = r.Them.FinishedAt, bestLap = r.Them.BestLap, restarts = r.Them.Restarts, wrecked = r.Them.Wrecked, damage = r.Them.Damage },
                events = ScrDrive.Events.ToArray(),
            } : null,
            results = l.Last.Select(x => new { division = ScrLeague.DivisionNames[x[0]], track = ScrIsland.Tracks[ScrLeague.DivisionTracks[x[0]][round & 1]], winner = names[x[1]], loser = names[x[2]], point = names[x[3]] }).ToArray(),
            divisions = Enumerable.Range(0, ScrLeague.Divisions).Reverse().Select(d => new
            {
                name = ScrLeague.DivisionNames[d],
                drivers = Enumerable.Range(0, 3).Select(i => Driver((l.Round == 0 ? l.Table : l.Standing)[ScrLeague.DivisionBase[d] + i])).ToArray(),
            }).ToArray(),
        };
        try { System.IO.File.AppendAllText(LogPath, System.Text.Json.JsonSerializer.Serialize(line) + "\n"); }
        catch (System.IO.IOException e) { GD.PrintErr($"HUNTER: the league log could not be written: {e.Message}"); }
        ScrDrive.Events.Clear();
    }

    static string FilePath =>ProjectSettings.GlobalizePath(System.Environment.GetEnvironmentVariable("HUNTER_SCR_LEAGUE") is { Length: > 0 } p ? p : "user://scr_league.json");

    /// <summary>The league: the saved one, else a new one with fresh dice.</summary>
    public static ScrLeague League
    {
        get
        {
            if (_league is not null) return _league;
            try { if (System.IO.File.Exists(FilePath)) _league = ScrLeague.Load(System.IO.File.ReadAllText(FilePath)); }
            catch (System.IO.IOException) { }
            if (_league is { Racing: true } left)                            // the last game ended in its race with no result: lost
            {
                var before = left.PlayerDivision;
                Played = (null, left.Round);
                left.Play(null);
                left.Racing = false;
                News = ScrLeagueScreen.News(left, Names(), before);
                Save();
            }
            return _league ??= New();
        }
    }

    public static ScrLeague New()
    {
        _league = new ScrLeague((uint)System.Random.Shared.Next(1, int.MaxValue));
        News = null;
        Save();
        return _league;
    }

    public static void Save()
    {
        try { System.IO.File.WriteAllText(FilePath, _league!.Save()); }
        catch (System.IO.IOException e) { GD.PrintErr($"HUNTER: the league could not be saved: {e.Message}"); }
    }

    /// <summary>The round's race set up for the player: his opponent with its traits and the track's rolled cornering skill.
    /// Null when he has no race this round or the drivers' file is missing.</summary>
    public static (ScrRace.Opponent Opponent, int Track)? Next(string dataDir)
    {
        var l = League;
        CastChanged();
        if (l.PlayerRace is not { } race || ScrLeague.Drivers(dataDir) is not { } drivers) return null;
        var o = new ScrRace.Opponent(race.Opponent, drivers[race.Opponent].Name, drivers[race.Opponent].Traits,
            l.Cornering(race.Track), l.Byte() << 8 | l.Byte());
        l.Racing = true;                                                     // from here the round has a race under way
        Save();
        return (o, race.Track);
    }

    /// <summary>Once a frame in play: true once the race is over and held - the result is kept for Done.</summary>
    public static bool Over(WorldState s)
    {
        if (Race is null && !Practice || s.ScrDrive is not { } me || me.FinishedAt < 0 && !me.Out) { _after = 0; return false; }
        if (++_after < ShowFor) return false;
        var opp = s.ScrAi.Values.Select(a => a.Drive).FirstOrDefault();
        var lost = me.Out || opp is { FinishedAt: >= 0 } && opp.FinishedAt < me.FinishedAt;   // a wreck loses the race
        var oppFastest = opp is { BestLap: >= 0 } && (me.BestLap < 0 || opp.BestLap < me.BestLap);
        _result = new ScrLeague.Result(lost, oppFastest);
        static ScrLeagueScreen.CarReport Car(ScrDrive d) => new(d.FinishedAt, d.BestLap, d.Restarts, d.Out, d.Damage);
        if (Race is { } race) _report = new ScrLeagueScreen.RaceReport(League.PlayerRace?.Track ?? 0, race.Id, Car(me), opp is null ? new(-1, -1, 0, false, 0) : Car(opp));
        GD.Print($"HUNTER: league race over - {(lost ? "lost" : "won")}, home at {me.FinishedAt} / {opp?.FinishedAt}, best laps {me.BestLap} / {opp?.BestLap}, restarts {me.Restarts} / {opp?.Restarts} (wrecks {me.Wrecks} / {opp?.Wrecks}), damage {me.Damage} / {opp?.Damage}, touches {ScrRace.Touches}, dice {s.ScrAutopilot?.CornerRoll}:{s.ScrAutopilot?.LaneRoll} / {s.ScrAi.Values.FirstOrDefault().Brain?.CornerRoll}:{s.ScrAi.Values.FirstOrDefault().Brain?.LaneRoll}");
        return true;
    }

    /// <summary>Back from a game: a league race's round is played (its result, or a loss when it was left), saved. True when
    /// the league screen is next.</summary>
    public static bool Done()
    {
        if (Practice) { Practice = false; _after = 0; News = null; return true; }
        if (Race is null) return false;
        var l = League;
        var before = l.PlayerDivision;
        int season = l.Season, round = l.Round; var super = l.Super;
        Played = (_result is null ? null : _report, l.Round);
        l.Play(_result);
        l.Racing = false;
        News = ScrLeagueScreen.News(l, Names(), before);
        LogRound(l, season, round, super, _result is null ? null : _report, before);
        Race = null; _result = null; _report = null; _after = 0;
        Save();
        return true;
    }

    /// <summary>A round the player sits out, run from the league screen.</summary>
    public static void SitOut()
    {
        var l = League;
        var before = l.PlayerDivision;
        int season = l.Season, round = l.Round; var super = l.Super;
        Played = (null, l.Round);
        l.Play(null);
        News = ScrLeagueScreen.News(l, Names(), before);
        LogRound(l, season, round, super, null, before);
        Save();
    }

    static string[]? _names;
    public static string DataDir { get; set; } = "";
    public static string[] Names()
    {
        CastChanged();
        return _names ??= ScrLeague.Drivers(DataDir)?.Select(d => d.Name).ToArray()
            ?? Enumerable.Range(0, ScrLeague.Count).Select(i => $"DRIVER {i + 1}").ToArray();
    }

    /// <summary>STUNTIN DRIVERS: the rules' cast (ScrLeague.HunterCast) as the setting says, the names read again when it changed.</summary>
    public static void CastChanged()
    {
        if (ScrLeague.HunterCast == Settings.ScrHunterDrivers) return;
        ScrLeague.HunterCast = Settings.ScrHunterDrivers;
        _names = null;
    }
}
