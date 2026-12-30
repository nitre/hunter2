using System;
using System.Linq;
using Godot;
using Hunter.Rules;
using Sky = Hunter.Rules.Sky;                               // not Godot.Sky

namespace Hunter;

/// <summary>The 3D view of a started game (rules/Play.cs), shown on the 320 x 200 screen at 50 Hz.
/// Smooth play: every blank is a whole pass of the original's main loop in its own order
/// (blank work, update, draw; see Play.Update), with animations at the A500's rhythm
/// (Play.AnimEveryBlanks = 7). Input: the keyboard (PlayInput: Godot key -> Amiga raw code),
/// the mouse (the pointer follows it every frame, Play.Mouse; a left click presses,
/// Play.Click), the joystick (JoystickInput), or a script when capturing headless. The screens
/// the rules open over the view (map, log book, item table) are drawn by Play.Screen already,
/// in their own colours; the in-game options screen (Esc) and Quit Game's confirm are drawn
/// here, in the menus' palette bank 5.</summary>
public partial class GameView : Node2D
{
    /// <summary>The A500 took about 7 blanks per pass while walking (oracle traces: mostly 7-8).</summary>
    const int A500PassBlanks = 7;

    /// <summary>The item table ($A576): its mouse limits are screen rows 92-200 and OpenItems
    /// moves the pointer's $E0 += $30 (game.md 4), so a screen y there is 92 rows further down.</summary>
    const int ItemTableRoutine = 0xA576, ItemTableTop = 92;

    Play play = null!;
    GameData data = null!;
    Ui ui = null!;
    Image image = null!;
    readonly QuickPick quickPick = new();
    ImageTexture texture = null!;
    /// <summary>The frame's own picture and, with players = 2, the right half's - both reused
    /// every frame (a new 192 KB array each frame added up); every branch fills the whole
    /// buffer, so nothing stale survives.</summary>
    readonly byte[] frame = new byte[320 * 200 * 3];
    byte[]? frame2;
    byte[] pointer = null!;
    ushort pointerColour;
    bool scripted;
    Joystick scriptJoy;
    bool scriptZoomOut, scriptZoomIn;
    /// <summary>The pointer in game pixels (0-319, 0-199), for the drawn sprite.</summary>
    int mouseX = 160, mouseY = 100;
    readonly System.Collections.Generic.HashSet<string> unported = new();
    /// <summary>HUNTER_LOG=1: a line when the player's type changes (in / out of a vehicle) and
    /// every 50 frames.</summary>
    static readonly bool Log = System.Environment.GetEnvironmentVariable("HUNTER_LOG") == "1";
    int frames, lastType = -1;

    // the in-game options screen ($2164, Esc) and Quit Game's confirm ($21F2); not null while shown
    OptionsScreen? options;

    /// <summary>ENHANCEMENT (options design B): the in-game options as one menu over the paused game
    /// (OptionsOverlay over rules/OptionsPanel.cs); pausedShot is the window's picture as Esc stopped play. Scripted
    /// runs keep the original's options screen (their clicks are at its buttons).</summary>
    OptionsOverlay? optionsB;
    Image? pausedShot;
    ConfirmScreen? confirm;
    Fade? screenFade;
    /// <summary>Re-brief's screens ($23BE PreMissionSoldier $86F2): the soldier panel and the
    /// mission briefing, bank 6; not null while the briefing waits for its click ($AC84).</summary>
    IndexedScreen? brief;
    Fade? briefFade;
    /// <summary>The soldier's own screen (ViewSoldier $875A), shown when a ended run's record is
    /// no longer usable (CheckSoldierRecord $867E said no): the soldier panel, bank 6, one click
    /// ($AC84), a fade to black - and then $23CE's bmi takes $2404, the title.</summary>
    IndexedScreen? soldierScreen;
    Fade? soldierFade;
    bool soldierClick;
    /// <summary>The quit has had its PlayGameEnd ($24D6) once; the options screen is up (or the
    /// shell was told the debrief / disk menu is not wired yet).</summary>
    bool quitHandled;
    bool quitting;                         // a quit's StopPlay blanks are running (Play.Ending)
    /// <summary>The options menu's MANUAL button (a shell extra, drawn below the last one).</summary>
    Menus.Button? manualOption;
    /// <summary>The options menu's SETUP button (a shell extra, always shown): opens the settings screen over the menu.</summary>
    Menus.Button? settingsOption;
    /// <summary>The settings screen (settings_screen.md Job B): its own 320 x 200 page over the
    /// options screen (whose pixels stay underneath untouched) and the page's buttons. Null
    /// while closed. The game is not running either way - the options screen's own freeze.</summary>
    IndexedScreen? settingsScreen;
    System.Collections.Generic.List<Menus.Button>? settingsButtons;
    /// <summary>The ended game's screens (Games.Debrief's GameEnd) being shown, one click each,
    /// with the song each EndScreen plays; endPhase 0 = showing (faded in), 1 = fading out.</summary>
    GameEnd? ending;
    int endAt, endPhase;
    Fade? endFade;
    bool endClick;
    /// <summary>F1: the key list (HelpOverlay), a CanvasLayer over the window - the game picture
    /// itself is exactly as without F1, and the game runs on as normal while it shows.</summary>
    bool help;
    HelpOverlay? helpOverlay;
    int gpuScale = 1;                                        // gpu_scale: the 3D view's SubViewport at s, its sprite back at 1/s (game pixels on screen)
    float gpuScaleX = 1;                                     // ... and its viewport pixels a game column: wider in the TV looks (WantedScale)
    Sky? gpuSky;
    Image? gpuSkyImage;                                      // sky_steps: 1 x 140 row colours, uploaded each frame
    ImageTexture? gpuSkyTex;

    /// <summary>F1 (or the headless script's help verb): show / hide the key list.</summary>
    public void ToggleHelp()
    {
        help = !help;
        if (help && helpOverlay is null)
        {
            helpOverlay = new HelpOverlay();
            AddChild(helpOverlay);                       // a CanvasLayer: its own layer, unscaled
        }
        if (helpOverlay is not null) helpOverlay.Visible = help;
    }

    /// <summary>The game is done (Quit Game's Yes, or the end screens have all been clicked
    /// through): the shell goes back where GameSequence goes - $2404's title after a mission
    /// failed on time, the menu loop $1F6C otherwise ($975C a won game, $9064 Quit Game). Main
    /// listens and starts the start sequence again, keeping the soldier record.</summary>
    public event System.Action<AfterGame>? QuitToTitle;

    /// <summary>A click on the in-play options menu's MANUAL button (a shell extra):
    /// Main opens the manual over the menu - the options screen, its fade
    /// and the quit state stay exactly as they are, and closing carries on here.</summary>
    public event System.Action? ManualRequested;

    /// <summary>The soldier record the run keeps ($85E2): the state's own record, which the
    /// debrief (Games.Debrief's GameToSoldier $87E4) has written the ended game back into. Main
    /// keeps it across the return to the menus and hands it to the next game (PreMissionSoldier
    /// $86F2 reads the same record).</summary>
    public Soldier Career => play.State.Soldier;

    /// <summary>This game is the demo (RunDemo $22D6): its soldier record is not the run's.</summary>
    public bool Demo => play.State.DemoMode;
    /// <summary>The Stunt Car Racer track whose island this game is on (-1: the game's own world).</summary>
    public int ScrTrack { get; private set; } = -1;
    /// <summary>SHAI HULUD: this game is the sand island (rules/ShaiHulud.cs) - the worm's models are baked for it.</summary>
    public bool SandIsland { get; private set; }
    /// <summary>The sand island is played as the command game: one player, the 3D view.</summary>
    public static bool CommandGame => Settings.Players == 1 && Settings.Renderer == "3d";
    int mission;                                                            // the mission this game was started as
    /// <summary>A command game left: true, and with a mission won or lost the level screen's line and next step set.</summary>
    public bool LeftCommand()
    {
        if (!play.State.Commander) return false;
        if (play.State.Sortie is not null && play.State.Winner is var winner and >= 0)
        {
            StartSequence.News = LevelScreen.News(mission, winner == 0, play.State.Data);
            Settings.MissionStep = LevelScreen.NextStep(mission, winner == 0, play.State.Data);
        }
        return true;
    }

    /// <summary>A loaded game's briefing is on (main menu or in-game Load): its click starts play as the
    /// loaded state stands. Play.Rebrief is only for the options screen's Re-brief - run on a loaded game it
    /// respawns the player over the live one and the view is wrong (the rules' load test, which matches the
    /// original's passes, runs the loaded game with no Rebrief at all).</summary>
    bool afterLoad;

    public void Init(GameData d, GameMode mode, bool scriptedInput = false, WorldState? loaded = null, bool paused = false,
        Soldier? soldier = null, bool demo = false, int scrTrack = -1, bool sandIsland = false)
    {
        data = d;
        ScrTrack = scrTrack;
        SandIsland = sandIsland;
        ui = Ui.Load(d.Directory);
        // ENHANCEMENT (DEMO WORLD: WILD, or a recording's HUNTER_WILD / run_game --wild): the demo plays the
        // fullest world, groups beside its own route and the way kept clear (Wild, DemoRoute) - its route holds to pass 13782
        // of 16054 (DemoRouteTests), then the last part plays out its own way
        var fuller = demo ? (Settings.WildDemo || System.Environment.GetEnvironmentVariable("HUNTER_WILD") is not null ? 4 : 0) : Settings.FullerWorld;
        if (loaded is { Overflow.Count: > 0 }) fuller = Math.Max(fuller, 1);    // a loaded fuller grid needs the room, as the in-play load gives it (GameViewDisk)
        // ENHANCEMENT (GROUND SEED): a new game with finer ground grows its detail from the world's own seed
        // (WORLD), a fresh one (RANDOM: drawn here, remembered for LAST, printed so it can be typed back) or the last one
        // (LAST; none yet: the world's). Never the demo (its own ground is the original's). The relief (2X / HILLS / CLIFFS)
        // rides with it; a loaded game's save carries both.
        // STUNTIN': the league's car or jeep parked at the start (HUNTER_SCR_CAR=jeep for checks)
        ScrIsland.Body = scrTrack >= 0 && (System.Environment.GetEnvironmentVariable("HUNTER_SCR_CAR") == "jeep"
            || (ScrLeagueRun.Race is not null || ScrLeagueRun.Practice) && ScrLeagueRun.League.Car == ScrRace.Jeep) ? ScrRace.Jeep : ScrRace.Car;
        // STUNTIN': what the message box says as the race starts (rules ScrRace.StartText, in place of "boarded a car")
        ScrRace.StartText = scrTrack < 0 || loaded is not null || demo ? null
            : ScrLeagueRun.Race is { } coming ? $"You've started {ScrIsland.Tracks[scrTrack]} vs {coming.Name} in Division {ScrLeague.DivisionNames[ScrLeagueRun.League.PlayerDivision]}, round {ScrLeagueRun.League.Round + 1} of {ScrLeague.Rounds}"
            : ScrLeagueRun.Practice ? $"You've started practice on {ScrIsland.Tracks[scrTrack]}" : null;
        startTextDue = ScrRace.StartText;
        ushort? groundSeed = null;
        if (loaded is null && !demo && Settings.FinerGround > 0)
        {
            if (Settings.GroundSeed == "random") { var drawn = (ushort)Random.Shared.Next(65536); groundSeed = drawn; Settings.LastGroundSeed = drawn; }
            else if (Settings.GroundSeed == "last" && Settings.LastGroundSeed >= 0) groundSeed = (ushort)Settings.LastGroundSeed;
            GD.Print($"HUNTER: ground seed {groundSeed?.ToString() ?? "the world's"}, relief {FineGround.Reliefs[Math.Clamp(Settings.GroundRelief, 0, FineGround.Reliefs.Count - 1)].Name}");
        }
        mission = Settings.Mission;
        play = loaded is null ? new Play(d, mode, soldier: soldier, fullerWorld: fuller, players: Settings.Players, maths32: Settings.Maths32, finerGround: demo ? 0 : Settings.FinerGround, fixSpikes: Settings.FixSpikes, groundSeed: groundSeed, relief: Settings.GroundRelief, planet: !demo && Settings.Planet && Settings.Renderer == "3d", scrTrack: scrTrack, sandIsland: sandIsland, commander: sandIsland && !demo && CommandGame, mission: mission) { AnimEveryBlanks = A500PassBlanks }   // ENHANCEMENT: the fuller world, the player's new games only - a demo is a new game too and plays its authored world; a loaded game's grid is the saved one; players = 2 spawns the second soldier (mp_two_soldiers)
                              : new Play(d, loaded) { AnimEveryBlanks = A500PassBlanks };
        if (demo) Rules.Demo.Start(play.State);                                        // RunDemo $22D6
        ScrDrive.League = scrTrack >= 0 && ScrLeagueRun.Race is not null && ScrLeagueRun.League.Super ? 1 : 0;   // STUNTIN: the league's car values
        if (System.Environment.GetEnvironmentVariable("HUNTER_SCR_DICE") is { } dice) ScrBrain.DiceParts = dice;   // checks: which dice are rolled
        if (scrTrack >= 0 && System.Environment.GetEnvironmentVariable("HUNTER_SCR_DEMO") is not null && System.Environment.GetEnvironmentVariable("HUNTER_SCR_VS") is { } vs
            && ScrLeague.Drivers(d.Directory) is { } named && ScrRace.League(play.State, ScrLeagueRun.Race = new ScrRace.Opponent(int.Parse(vs), named[int.Parse(vs)].Name,
                named[int.Parse(vs)].Traits, System.Environment.GetEnvironmentVariable("HUNTER_SCR_CORNER") is { } corner ? System.Convert.ToInt32(corner, 16) : new ScrLeague(1).Cornering(scrTrack), System.Environment.GetEnvironmentVariable("HUNTER_SCR_SEED") is { } seed ? int.Parse(seed) : 1), autopilot: true))
            GD.Print($"HUNTER: Stuntin' demo v {named[int.Parse(vs)].Name}");                // checks: the demo against one of the league's drivers
        else if (scrTrack >= 0 && System.Environment.GetEnvironmentVariable("HUNTER_SCR_DEMO") is not null && ScrRace.Demo(play.State))
            GD.Print("HUNTER: Stuntin' demo - two AI drivers");                        // STUNTIN': his car on one driver, an AI car on another
        else if (scrTrack >= 0 && ScrLeagueRun.Race is { } opponent && ScrRace.League(play.State, opponent, autopilot: System.Environment.GetEnvironmentVariable("HUNTER_SCR_AUTO") is not null))
            GD.Print($"HUNTER: Stuntin' league race v {opponent.Name} (id {opponent.Id}, traits {opponent.Traits:X2}, cornering {opponent.Cornering:X2}, seed {opponent.Seed})");
        // STUNTIN': the demo race's start line too: the track and its opponent, no division or round
        if (scrTrack >= 0 && loaded is null && System.Environment.GetEnvironmentVariable("HUNTER_SCR_DEMO") is not null)
            startTextDue = ScrRace.StartText = ScrLeagueRun.Race is { } against ? $"You've started {ScrIsland.Tracks[scrTrack]} vs {against.Name}"
                : $"You've started {ScrIsland.Tracks[scrTrack]}";
        if (scrTrack >= 0) GD.Print($"HUNTER: Stuntin' view {(inCar ? "in-car" : "chase")}");   // STUNTIN VIEW (or HUNTER_SCR_VIEW) at the start
        // ENHANCEMENT: the demo follows the plain demo's route (rules/DemoFollow.cs)
        // - the recording's own input while he is exactly where it had him (nothing changed: the original, blank for blank), the
        // bot's body back onto the route and the key moments waited for once an extra moves him
        if (demo) play.Follow = new DemoFollow.Follower(DemoFollow.Plain(d));
        // ENHANCEMENT (recordings, HUNTER_HOUR / run_game --hour): a new game or the demo
        // starts at this hour, not the world file's 09:00; Panel.Hour sets the hour's light as an hour tick does. In play the
        // clock feeds only the mission deadline and the brightness, so the demo keeps its route (docs/promo.md)
        // ENHANCEMENT (DEMO AFTERNOON): the attract
        // demo starts at 13:00, not 09:00; its ~4 h 40 of game time ends near 17:40, still in the table's full or near-full light
        // ($C4A4: hours 10-15 at 15, 16 at 14, 17 at 13). The clock runs at the original's pace.
        if (demo && loaded is null && Settings.DemoAfternoon)
        {
            (play.State.Hour, play.State.Minute) = (13, 0);
            play.State.Panel.Hour(play.State);
        }
        if (loaded is null && System.Environment.GetEnvironmentVariable("HUNTER_HOUR") is { Length: 5 } hhmm)
        {
            (play.State.Hour, play.State.Minute) = (short.Parse(hhmm[..2]), short.Parse(hhmm[3..]));
            play.State.Panel.Hour(play.State);
        }
        if (demo && System.Environment.GetEnvironmentVariable("HUNTER_ORIGINAL_PACE") is null)   // recordings only: the original's own pace
        {
            play.Smooth = true;                                                  // ENHANCEMENT: in-between pictures (Play.Smooth.cs); always on now - smooth_demo's row is gone
        }
        ApplySettings(play, demo, fuller);
        // Verification only (headless runs, never in a settings file): HUNTER_START=x:z carries
        // the player to a world position before its first pass - the tests' start-state move
        // (FarViewTests / MoreObjectsTests At: entity 0, words $4A / $4E).
        // Recording only: HUNTER_MISSION=N (run_game --mission) plays Missions game mission N from its start, as the bot's
        // MissionProbe sets it up - the cinema films a bot run of any mission, not only the first
        if (loaded is null && play.State.Mode == GameMode.Missions && System.Environment.GetEnvironmentVariable("HUNTER_MISSION") is { } mn && int.TryParse(mn, out var mi) && mi is >= 1 and <= 11)
        {
            play.State.Mission = 0x10 * mi;
            play.State.Log.NoteObjectives(play.State, 0x9072 + play.State.Mission); play.State.Flags0A4 = 0;
            GD.Print($"HUNTER: mission {mi}");
        }
        // Verification only: HUNTER_CREDITS=n starts a sand island game with n credits at the refinery (rules Refinery)
        if (loaded is null && int.TryParse(System.Environment.GetEnvironmentVariable("HUNTER_CREDITS"), out var credits))
            play.State.SpiceBank = credits;
        if (loaded is null && System.Environment.GetEnvironmentVariable("HUNTER_START") is { } start)
        {
            var f = start.Split(':');
            if (FuzzStart(f[0], f.Length > 1 ? ParseNum(f[1]) : 0) is { } spot)   // kind:n (the fuzzer)
            {
                f = [spot.X.ToString(), spot.Z.ToString()];
                GD.Print($"HUNTER: start {start} at {spot.X}:{spot.Z}");
            }
            var p = play.State.Entities.All[0];
            p.SetW(0x4A, (short)ParseNum(f[0]));
            p.SetW(0x4E, (short)ParseNum(f[1]));
            p.SetW(0x4C, play.State.Ground.Height((ushort)ParseNum(f[0]), (ushort)ParseNum(f[1])));   // the height too, as the tests' At does (without it the player kept the base's height)
            for (var o = 0; o < 6; o += 2) p.SetW(0x50 + o, p.W(0x4A + o));      // the old place too: a put-back ($2B14, $4310) sent him home on the first pass, and an animal took his slot
            var s = play.State;                                                  // the camera too, as SpawnPlayer's ($87B6): the first pass wakes things
            s.Camera = s.Ground.Place(p.UW(0x4A), p.W(0x4C), p.UW(0x4E), s.Distance, s.Lift);   // round it before it moves ($2580 before $374C)
        }
        // Recording only: HUNTER_PLACE=rec:x:z[:turn],... moves world grid records before play (PlaceRecord)
        if (loaded is null && System.Environment.GetEnvironmentVariable("HUNTER_PLACE") is { } place)
            foreach (var item in place.Split(','))
            {
                var f = item.Split(':');
                GD.Print("HUNTER_PLACE: " + PlaceRecord(ParseNum(f[0]), ParseNum(f[1]), ParseNum(f[2]), f.Length > 3 ? ParseNum(f[3]) : null));
            }
        // Recording only: HUNTER_CONVOY=model,model,... (0x15 a tank, 0x22 a jeep ...) - land vehicles follow his way (rules/Convoy.cs)
        if (System.Environment.GetEnvironmentVariable("HUNTER_CONVOY") is { Length: > 0 } convoy)
        {
            // HUNTER_CONVOY_AIR=model@k,... - flying escorts over follower k (0 the first behind him), e.g. 0x17@0,0x19@2
            var air = (System.Environment.GetEnvironmentVariable("HUNTER_CONVOY_AIR") ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Split('@')).Select(a => (ParseNum(a[0]), int.Parse(a[1])));
            play.Convoy = new Hunter.Rules.Convoy(convoy.Split(',').Select(ParseNum), air);
            GD.Print("HUNTER_CONVOY: " + string.Join(", ", convoy.Split(',').Select(m => $"model {m} = type {Hunter.Rules.Convoy.TypeOf(d, ParseNum(m))}")));
        }
        SetupView(d, scriptedInput);
        if (loaded is null) play.StartPlay();                                    // PlayGame's PlayStart ($24FA): the fade in runs once play's frames do
        if (paused) play.State.PauseKey = !play.State.PauseKey;                  // 'p' on the new game's briefing
        if (loaded is not null) { afterLoad = true; StartBriefing(); }           // $23BE
    }

    /// <summary>The menu's settings onto a Play - the one list, for a new game, the demo, a game loaded from the
    /// main menu and one loaded in play (GameViewDisk.LoadBlock; it once built its own list and left 10 out, 11-11).
    /// fuller: the fuller world's level (0 none; a loaded game's grid with stored records needs the room too).</summary>
    static void ApplySettings(Play play, bool demo, int fuller)
    {
        play.OwnShadows = Settings.OwnShadows;                                   // ENHANCEMENT: EHB shadows, every play (game and demo)
        play.SmoothLight = Settings.SmoothLight;                                 // ENHANCEMENT: the minute drift of the daylight, every play (game and demo)
        play.SmoothAnimation = Settings.SmoothAnimation;                         // ENHANCEMENT (ANIMATION: SMOOTH): every play, game and demo (the picture only)
        Channels.SpareVoices = Settings.SoundVoices;                             // ENHANCEMENT (SOUND VOICES: MORE): the speakers only
        play.SkySteps = Settings.SkySteps;                                       // ENHANCEMENT: the stepped sky gradient, every play (game and demo)
        play.WeightyHandling = !demo && Settings.WeightyHandling;               // ENHANCEMENT: momentum and a reverse gear for the player's land vehicle; never the attract demo
        ScrRace.RailOpponent = System.Environment.GetEnvironmentVariable("HUNTER_SCR_RAIL") is { } railSwitch ? railSwitch != "0" : Settings.ScrRailOpponent;   // (the switch for checks: 0 the real car, else the original's)
        ScrDrive.SmoothRoad = System.Environment.GetEnvironmentVariable("HUNTER_SMOOTHROAD") != "0";   // the smooth road (checks only: 0 the original's stepped lookup)
        play.AnalogSteering = !demo && Settings.AnalogSteering;                 // ENHANCEMENT: a stick's lean turns a vehicle by as much; never the attract demo
        // The attract demo is the recording exactly: the four extras that change
        // play (bullet box, fine tilt, A500 pace, straight moves) are never in it - each loses the recording its way and the
        // follower then steers a different world (the wiggle, the shed's items missed, the tank lost). Picture extras stay on.
        play.BulletBox = !demo && Settings.BulletBox;                          // ENHANCEMENT (HIT BOXES): a small bullet box; never the attract demo
        play.TurnedBoxes = !demo && Settings.TurnedBoxes;                      // ENHANCEMENT (HIT BOXES: TURNED): boxes turned with their things; never the attract demo
        play.FineTilt = !demo && Settings.FineAngles;                          // ENHANCEMENT (FINE ANGLES): the ground tilt from the exact heading; never the attract demo (its picture's fine angles stay, Gpu.FineAngles)
        play.A500Pace = !demo && Settings.A500Pace;                            // ENHANCEMENT (A500 PACE): once-a-pass rules at the A500's pace; never the attract demo
        play.FarView = !demo && Settings.FarView && Settings.Renderer != "3d";   // ENHANCEMENT: the farther ground and object view - never in the demo (it keeps far things live: the recording lost its way at pass 2432, DemoTests); the flat picture's row only - with the 3D world its row is hidden (SettingsMenu.Shown), so a saved FAR no longer changes the game unseen (it widens the in-view box, Objects $4216, and so what is written back)
        play.Maths32 = Settings.Maths32; play.StraightMoves = !demo && Settings.StraightMoves; play.LeaveBehind = !demo && Settings.LeaveBehind; play.EarlyHqBack = Settings.EarlyHqBack; play.BoatsAlongShore = !demo && Settings.BoatsAlongShore;                             // ENHANCEMENT: the upgrade's 32-bit maths, every play (game and demo)
        play.RoomyMemory = Settings.RoomyMemory || Settings.MoreObjects || (fuller > 0) || play.State.Commander;   // more objects needs it too: without it a full cell's records are freed unstored at a save or quit (WriteBackAllIfOnFoot)   // ENHANCEMENT: the lifted memory squeezes, every play (game and demo); a fuller world needs them - its full cells would keep far things live for ever
        play.MoreObjects = Settings.MoreObjects || fuller > 0 || play.State.Commander;   // (the command game: a base, its machines, their targets and shells need the room)   // ENHANCEMENT: more live things and a bigger live area; a fuller world needs the room (its busiest 2x2 holds up to 32 records, the original has 29 free slots). The demo too since far-held things wake afresh (DemoTests keeps it on course)
        play.LivingWorld = demo ? fuller >= 4 : Settings.LivingWorld;           // ENHANCEMENT: LIVING WORLD - the player's games (new or loaded); the demo only in the wild cut (its recorded steering would lose the way)
        play.DroneLog = !demo && Settings.DroneLog;                              // ENHANCEMENT (DRONE AUTO-ADD): never the attract demo
        play.State.DroneMapRows = DroneMapRows();                                // ENHANCEMENT (3D VIEW DISTANCE): the drone's map follows it; a picture, so the demo's too
        play.MessageLog = Settings.MessageLog;                                   // ENHANCEMENT: the scroll-back message window, every play (game and demo)
        play.Graves = Settings.Graves;                                           // ENHANCEMENT: graves on paid deaths, every play (game and demo)
        play.VultureGraves = Settings.VultureGraves;                             // ENHANCEMENT: a new grave draws its vulture pair, every play (game and demo)
    }

    /// <summary>HUNTER_REPLAY (Replay.cs): a game started exactly like the rules tests start one -
    /// the recording's patched world file and energy, AnimEveryBlanks at its default (0), because
    /// the rules tests run their passes with it there too. Replay drives the passes.</summary>
    public void InitReplay(GameData d, Play replayed)
    {
        data = d;
        ui = Ui.Load(d.Directory);
        play = replayed;
        SetupView(d, scriptedInput: true);
    }

    void SetupView(GameData d, bool scriptedInput)
    {
        scripted = scriptedInput;
        pointer = Pointer.Sprite(d.Main);
        pointerColour = d.PaletteBanks[1][17];          // $610C loads all 32 registers from bank 1 ($64E0)
        image = Image.CreateEmpty(320, 200, false, Image.Format.Rgb8);
        texture = ImageTexture.CreateFromImage(image);
        AddChild(new Sprite2D { Texture = texture, Centered = false, TextureFilter = TextureFilterEnum.Nearest });
        AddChild(quickPick);
        // the drawn pointer is the only pointer in play, as on the Amiga (StartSequence does the
        // same for the menus): the OS arrow would sit on top of it
        if (!scripted) Input.MouseMode = Input.MouseModeEnum.Hidden;
        SetupSplit();                                            // players = 2: the screen split (GameViewSplit)
        if (Settings.Renderer == "3d") Setup3D();                // ENHANCEMENT: the real 3D view (godot/real3d)
    }

    Real3DView? real3d;
    /// <summary>Recording only (HUNTER_SPIN, radians a frame): the 3D view turns by itself for a demo clip.</summary>
    /// <summary>Recording only (HUNTER_SWAY "turn:seconds", e.g. "0.6:40"): the 3D view swings slowly up to turn radians
    /// to each side of the game's camera and back, once every seconds of game time. The view only: the demo's input and the game's camera are untouched.</summary>
    readonly (float Turn, float Seconds) sway3d = System.Environment.GetEnvironmentVariable("HUNTER_SWAY") is { } sw
        && sw.Split(':') is [var a, var b]
        && float.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var turn)
        && float.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var secs) && secs > 0
        ? (turn, secs) : (0f, 1f);
    DemoCamera? demoCamera;                                         // DEMO CAMERA: MOVING (rules/DemoCamera.cs), made at the demo's first frame
    static readonly bool traceDemo = System.Environment.GetEnvironmentVariable("HUNTER_TRACE_DEMO") is not null;
    // test only (HUNTER_DAY_SPEED=n, run_game --day-speed): the clock n minutes on a frame - the whole day goes by while
    // the player stands still, to watch the sun and the shadows go round
    static readonly int DaySpeed = int.TryParse(System.Environment.GetEnvironmentVariable("HUNTER_DAY_SPEED"), out var ds) ? ds : 0;
    static readonly bool noPaint = System.Environment.GetEnvironmentVariable("HUNTER_NO_PAINT") is not null;   // verification: the 3D view's pass (no flat painting) on a headless run
    readonly float spin3d = float.TryParse(System.Environment.GetEnvironmentVariable("HUNTER_SPIN"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 0;
    Sprite2D? real3dSprite;
    int fadeWas = 15, heldAt = 15; bool hold3d;   // the 3D view's own fade: the last level, the picture held on the way down and the level it was drawn at
    PanelGpu? panelGpu;
    MapMarksGpu? mapMarks;

    /// <summary>The real 3D view (renderer 3d): its SubViewport at gpu_scale, shown over the view's rows 0-139; the
    /// software picture underneath shows every full screen, and the panel when the card's own (PanelGpu) is not up.</summary>
    void Setup3D()
    {
        (gpuScaleX, gpuScale) = WantedScale();
        var fine = play.State.Ground.Fine;
        (cardFine, cardMap) = (fine, play.State.Terrain.Map);            // what the card's ground was built from (live "eye")
        if (System.Environment.GetEnvironmentVariable("HUNTER_LIVE") is not null)   // live "wire": Godot keeps each mesh's edges only when asked
            RenderingServer.SetDebugGenerateWireframes(true);                       // before the meshes are made
        var pictureOnly = fine is null && Demo && Settings.FinerGround > 0;   // FINER GROUND in the demo: the picture's alone (GpuWorld.PictureLift)
        if (pictureOnly)                                                   // the world's own seed at the relief setting (a look)
        {
            var seed = data.Worlds[play.State.Mode].Seed;
            var lvl = FineGround.Reliefs[Math.Clamp(Settings.GroundRelief, 0, FineGround.Reliefs.Count - 1)];
            fine = FineGround.Grow(play.State.Terrain, seed, Settings.FinerGround, lvl.Num, lvl.Den, seed, lvl.Dim, lvl.Hold);
        }
        AddChild(real3d = new Real3DView(play.State.Terrain.Map, gpuScaleX, gpuScale, new GpuWorld(data.Objfile, data.Sinfile, play.State.Terrain.Map, data.Main, fine, seaBodies: Settings.SeaBodies, worm: Settings.Planet || SandIsland || ScrTrack >= 0, viewPalette: data.PaletteBanks[2])));   // FINER GROUND: the card reads the game's store; SHARKS AND SUBS baked here
        var card = real3d.Gpu;
        card.HouseOf = e => Hunter.Rules.Houses.Look(play.State, e);
        if (pictureOnly) card.PictureLift = (x, z) => fine!.Height(x, z) - play.State.Ground.Height(x, z);
        Objects.Exploded = (record, from, by) =>                                            // EXPLOSIONS: PIECES - the card throws them itself
        {
            if (Swallowed(record))                                                       // PLANET: the worm took him whole - the game's own end
            {                                                                            // goes on (Planet.WormPass), but no wreck flies out of the sand
                GD.Print($"HUNTER: swallowed at frame {Audio.Frame}, type {record[4] << 8 | record[5]:X2}, no blast");
                return;
            }
            card.AddBlast(record, GameClock(), from, StarModel(by));                                     // this pass's blanks are already counted: the frame it blew up on
            GD.Print($"HUNTER: explosion at frame {Audio.Frame}, type {record[4] << 8 | record[5]:X2}, {(record[0x1C] != 0 ? "in view" : "out of view")}{(from is { } f ? $", by a blast at {f.X} {f.Z}, its size {Math.Max((short)(record[0x6E] << 8 | record[0x6F]), (short)(record[0x72] << 8 | record[0x73]))}" : "")}");   // a recording finds its explosions here
        };
        Objects.Wrecked = (record, carry) =>                                             // STUNTIN: a wreck comes apart going the way it went
        {
            // the break-up starts where the car was drawn: its body's lift and its springs' sink (WheelCheck), which the
            // pieces' rows don't carry (racer_parts is the live rows')
            var model = record[0x25] == CarInside.Jeep ? card.JeepRacerModel : card.RacerModel;
            for (var r = 0; r < Math.Min(play.State.Entities.Count, racerLift.Length); r++)
            {
                var e = play.State.Entities.All[r];
                if (!card.RacerRows.Contains(r) || e.UW(0x4A) != (record[0x4A] << 8 | record[0x4B]) || e.UW(0x4E) != (record[0x4E] << 8 | record[0x4F])) continue;
                var drawn = (int)Math.Round(racerLift[r] - racerBodyDrawn[r] * SizeOf(model));
                foreach (var at in new[] { 0x4C, 0x74 })
                {
                    var v = (short)(record[at] << 8 | record[at + 1]) + drawn;
                    record[at] = (byte)(v >> 8); record[at + 1] = (byte)v;
                }
                GD.Print($"HUNTER: wreck drawn {drawn:+0;-0} (lift {racerLift[r]}, springs {racerBodyDrawn[r]})");
                break;
            }
            card.AddBlast(record, GameClock(), carry: carry);
            GD.Print($"HUNTER: wreck at frame {Audio.Frame}, type {record[4] << 8 | record[5]:X2}, carrying {carry.X:F1},{carry.Y:F1},{carry.Z:F1}");
            if (System.Environment.GetEnvironmentVariable("HUNTER_SCR_WRECKREAD") is not null) ReadWreck(card, card.LastBlastRow, record[0x25] == CarInside.Jeep ? card.JeepRacerModel : card.RacerModel);
        };
        real3dSprite = new Sprite2D
        {
            Texture = real3d.Viewport.GetTexture(),
            Centered = false,
            TextureFilter = TextureFilterEnum.Nearest,
            Scale = new Vector2(1f / gpuScaleX, 1f / gpuScale),
            Visible = false,
        };
        AddChild(real3dSprite);
        AddChild(panelGpu = new PanelGpu(data, play.State.Panel, pointer, card.EntTex));   // the panel drawn by the card too (godot/real3d/PanelGpu.cs)
        AddChild(mapMarks = new MapMarksGpu(play.State.Log));                           // and the overlay map (godot/real3d/MapMarksGpu.cs)
    }

    int shownFace;
    const int SpiceEvery = 10;
    int spiceIn;                                                  // pictures till the stained squares are looked at again
    /// <summary>A sand zone's kinds all sand (SandZone.Sand): STUNTIN's face drawn as desert.</summary>
    static readonly byte[] AllSand = [.. Enumerable.Repeat(SandZone.Sand, Terrain.Size * Terrain.Size)];
    /// <summary>STUNTIN's land's height (game units: ScrIsland.LandHeight as the map's byte, halved, x 16).</summary>
    const int ScrLand = ScrIsland.LandHeight / 2 * 16;
    /// <summary>A Wormie mission's sand's height, worked out the same way (rules Desert.SandLevel).</summary>
    const int DesertLand = Hunter.Rules.Desert.SandLevel / 2 * 16;
    MeshInstance3D? scrMountains;                                                       // STUNTIN': the mountain horizon (MountainMesh)
    MeshInstance3D? scrRoad;                                                             // STUNTIN': the road on its face (RoadMesh)
    MeshInstance3D? scrBridge;                                                           // Draw Bridge's moving strips (rebuilt as they move)
    int scrBridgeVersion = -1;
    ShaderMaterial? scrRoadMaterial;
    /// <summary>STUNTIN's chase camera: the share of the gap to the car's heading it turns each frame.</summary>
    const float FollowEase = 0.12f;
    /// <summary>STUNTIN's chase camera (ChaseStep): how far behind the car (world units - the car is about 180 long), how
    /// high above it (height units, drawn half size), and the point it looks at: this far ahead, this much above the car.</summary>
    const double ChaseBack = 300 * RacingKit.Size, ChaseLift = 240 * RacingKit.Size, ChaseAhead = 600 * RacingKit.Size, ChaseAim = 40 * RacingKit.Size;
    /// <summary>Recording (HUNTER_SCR_VIEW=corner): the chase camera closer, lower and out over the car's right rear corner -
    /// back, lift, to the right, and the point ahead it looks at (world units).</summary>
    static readonly bool cornerCam = System.Environment.GetEnvironmentVariable("HUNTER_SCR_VIEW") is "corner" or "behind";
    static readonly bool behindCam = System.Environment.GetEnvironmentVariable("HUNTER_SCR_VIEW") == "behind";   // checks: straight behind, low
    const double CornerBack = 150 * RacingKit.Size, CornerLift = 170 * RacingKit.Size, CornerSide = 90 * RacingKit.Size, CornerAhead = 120 * RacingKit.Size;
    /// <summary>Another car this near the chase camera (world units) is not drawn: the camera would be inside it.</summary>
    const double ChaseClear = 200 * RacingKit.Size;
    bool chasing, scrCameraDue;
    bool scrDriven;                                               // STUNTIN': he has been in his race car this game (Real3DFrame's shadows)
    string? startTextDue;                                         // STUNTIN': the race's first message, until the log has said it was shown
    float chaseTurn;
    /// <summary>STUNTIN's in-car view (V switches, and is kept as STUNTIN VIEW): the original's only view. The start:
    /// HUNTER_SCR_VIEW=car in the car, chase / corner / behind (checks and films) the chase camera, unset the setting.</summary>
    bool inCar = System.Environment.GetEnvironmentVariable("HUNTER_SCR_VIEW") switch
    {
        "car" => true,
        "chase" or "corner" or "behind" => false,
        _ => !Settings.ScrChase,
    }, viewKey;

    /// <summary>Checks only (HUNTER_SCR_WRECKREAD): a wreck's pieces read back off the card at moments after it broke up, per
    /// part (RacingKit.WreckParts): triangles drawn, the middle (world units), how far its shape has changed since the break
    /// (the most any triangle's first corner moved against the part's first, a loose panel against its own face's), and its
    /// lowest corner over the game's ground. Logged as WRECKREAD lines.</summary>
    async void ReadWreck(Hunter.GpuWorld card, int row, int model)
    {
        if (row < 0 || model < 0) return;
        var slots = card.SlotsOf(model);
        var sp = card.SlotParts(model);
        var part = sp.Select(x => x.Part).ToArray(); var face = sp.Select(x => x.Face).ToArray();
        (double X, double Y, double Z)[]?[]? first = null;
        foreach (var t in new[] { 0f, 4f, 8f, 16f, 32f, 64f, 128f, 249f, 260f })
        {
            var at = await card.ReadBlast(row, t, slots);
            first ??= at;
            for (var p = 0; p <= RacingKit.PartPanel; p++)
            {
                var mine = Enumerable.Range(0, slots).Where(s => part[s] == p && at[s] is not null && first[s] is not null).ToList();
                if (mine.Count == 0) { GD.Print($"WRECKREAD t {t} part {p} none"); continue; }
                double cx = 0, cy = 0, cz = 0, low = double.MaxValue, shape = 0;
                foreach (var s in mine) foreach (var c in at[s]!) { cx += c.X; cy += c.Y; cz += c.Z; low = Math.Min(low, c.Y - play.State.Ground.Height((ushort)((int)c.X & 0xFFFF), (ushort)((int)c.Z & 0xFFFF))); }
                var n = mine.Count * 3.0;
                foreach (var grp in mine.GroupBy(s => p == RacingKit.PartPanel ? face[s] : -1))
                {
                    var a0 = grp.First();
                    foreach (var s in grp)
                    {
                        double D((double X, double Y, double Z) u, (double X, double Y, double Z) v) => Math.Sqrt(4 * (u.X - v.X) * (u.X - v.X) + (u.Y - v.Y) * (u.Y - v.Y) + 4 * (u.Z - v.Z) * (u.Z - v.Z));   // the picture's units: x and z doubled, alike every way
                        shape = Math.Max(shape, Math.Abs(D(at[s]![0], at[a0]![0]) - D(first[s]![0], first[a0]![0])));
                    }
                }
                var gm = play.State.Ground.Height((ushort)((int)(cx / n) & 0xFFFF), (ushort)((int)(cz / n) & 0xFFFF));
                var lowMid = mine.SelectMany(s => at[s]!).Min(c => c.Y) - gm;
                GD.Print($"WRECKREAD t {t} part {p} ground {gm} tris {mine.Count} middle {cx / n:0},{cy / n:0},{cz / n:0} shape {shape:0.0} low {low:0.0} lowmid {lowMid:0.0}");
            }
        }
    }

    /// <summary>STUNTIN's in-car view, as the original's: the eye at the car's body (the physics' own camera height), looking
    /// along its heading, pitched and rolled with it (the lens rolled: Real3DView.Roll); his own car not drawn, nor another
    /// right on top of the eye. The cars are heard from here.</summary>
    void InCarStep(Entity me, ScrDrive drive)
    {
        chasing = true;
        var (x, y, z) = real3d!.Gpu.ExactPlaceOf(0);                 // as the card was just given it (Real3DFrame, after the upload), unrounded
        y += racerLift[0];                               // lifted with the drawn car (WheelCheck)
        var turn = -me.UW(0x7E) / 65536f * Mathf.Tau;
        // the camera turned exactly as the card turns his car's model (+$7C pitch, nose down positive - the free camera's tilt is
        // down too; +$80 roll; with FINE ANGLES the fine words ScrDrive writes, else the bytes), so the inside stays put round the eye
        var fine = real3d!.Gpu.FineAngles;
        double pitchA = fine ? (short)me.PitchFine / 256.0 : (sbyte)me.B[0x7C];   // 256ths of a turn
        double rollA = fine ? (short)me.RollFine / 256.0 : (sbyte)me.B[0x80];
        var tilt = (float)(pitchA / 256 * Math.Tau);
        // in HUNTER'S OWN CAR: the eye where the seated driver's head is (CarInside's figure: the driver's seat, x DriverSide)
        // turned as the card turns the car's corners (corner.gdshaderinc corner_fine: roll +$80, pitch +$7C, then the heading),
        // a model's x and z in doubled world units, y whole (place.gdshaderinc entity_vertex2), lifted as its lowest corner sits
        // (the jeep racer: its own driver's head, the jeep drawn at its size - SizeOf)
        var jeepModel = me.W(4) == ScrRace.Jeep ? real3d.Gpu.JeepRacerModel : -1;
        var sz = jeepModel >= 0 ? SizeOf(jeepModel) : RacingKit.Size;
        var (hx, hy, hz) = jeepModel >= 0 ? (JeepHeadX, JeepHeadY, JeepHeadZ) : (HeadX, HeadY, HeadZ);
        // the eye rides with the body as the shader draws it down by the squashes' mean (_racer_spring) - as the original's camera
        // rides its car's body. Down in the car's own frame, BEFORE the roll and pitch, as the card moves the body's corners:
        // taken off the world height after the turn it left the cockpit off the eye by the drop x the tilt's sine
        var drop = real3d.Gpu.RacerModel >= 0 ? racerBodyDrawn[0] * sz : 0;   // the body as the shader draws it this frame (WheelCheck)
        // THE DRIVER'S HEAD on a soft spring in the seat (ours): the eye a little down on hard spring compression (up with the
        // springs stretched), a little to the outside of a hard turn, settling with one small overshoot - the cockpit moves
        // against the view on a hard landing or a hard corner, and not at all on easy road (the dead zones)
        HeadStep(me, racerBodyDrawn[0]);
        double px = hx * sz + headAt.X, py = hy * sz - drop + headAt.Y, pz = hz * sz, c, sn, t;
        c = Math.Cos(rollA * Math.Tau / 256); sn = Math.Sin(rollA * Math.Tau / 256); t = c * px + sn * py; py = c * py - sn * px; px = t;
        c = Math.Cos(pitchA * Math.Tau / 256); sn = Math.Sin(pitchA * Math.Tau / 256); t = c * pz + sn * py; py = c * py - sn * pz; pz = t;
        var h = me.UW(0x7E) / 65536.0 * Math.Tau;
        c = Math.Cos(h); sn = Math.Sin(h); t = c * px + sn * pz; pz = c * pz - sn * px; px = t;
        double ex = x + px / 2, ez = z + pz / 2;
        // lifted as the card lifts the model it draws (lift_to_ground): the racer by its lowest corner at rest, Hunter's own car
        // by its lowest corner after the same roll and pitch; the eye fixed in the drawn body, no bounce of its own (one the
        // drawing did not share slid the cockpit against the eye)
        carCorners ??= CarCorners();
        double lowest = double.MaxValue;
        double cr = Math.Cos(rollA * Math.Tau / 256), sr = Math.Sin(rollA * Math.Tau / 256);
        double cp = Math.Cos(pitchA * Math.Tau / 256), sp = Math.Sin(pitchA * Math.Tau / 256);
        if (jeepModel >= 0)                                          // the jeep racer: the same, its own corners
            foreach (var q in real3d.Gpu.Store.Models[jeepModel].Corners) lowest = Math.Min(lowest, Math.Round(q.Y / (double)RacingKit.Fine * sz));
        else if (real3d.Gpu.RacerModel >= 0)                         // the racer: its lowest corner at rest, as the card lifts it
            foreach (var (_, qy0, _) in carCorners) lowest = Math.Min(lowest, Math.Round(qy0));   // (model.gdshaderinc model_min_y)
        else
            foreach (var (qx, qy0, qz) in carCorners)
            {
                var ry = cr * qy0 - sr * qx;
                lowest = Math.Min(lowest, cp * ry - sp * qz);
            }
        real3d.Free = new FreeCamera((ex, y - lowest + py, ez), turn, tilt, InCarZoom);
        // for the screen's frames between two game frames (_Process): the racer's eye again from the slid place, lift and turn
        inCarEye = jeepModel >= 0 || real3d.Gpu.RacerModel >= 0 ? (jeepModel >= 0, drop, lowest, headAt) : null;
        if (wheelCheck && inCarEye is { } ie)                        // (the check: EyeIn from this frame's own values is this eye)
        {
            var (again, _) = EyeIn(ie, real3d.Gpu.ExactPlaceOf(0), racerLift[0], rollA, pitchA, me.UW(0x7E) / 256.0);
            var off = Math.Abs(again.Eye.X - ex) + Math.Abs(again.Eye.Y - (y - lowest + py)) + Math.Abs(again.Eye.Z - ez) + Math.Abs(again.Yaw - turn) + Math.Abs(again.Pitch - tilt);
            if (off > 1e-3) Check($"EYEINCHECK {play.State.BlankCount} off {off:0.0000}");
        }
        if (wheelCheck) Check($"EYECHECK {play.State.BlankCount} {y - lowest + py:0.00} old {y - lowest + py + drop - BodyDrop(0):0.00} at {ex:0.00} {ez:0.00} lift {racerLift[0]} body {racerBodyDrawn[0]} card lift {real3d.Gpu.SentLift[0]} body {((((int)MathF.Round(real3d.Gpu.SentParts[1]) & 511) - 256 + (int)MathF.Round(real3d.Gpu.SentParts[2])) * 2 + (int)MathF.Round(real3d.Gpu.SentParts[3]) * 4 + 4) / 8 / (double)RacingKit.Fine}");   // the card's lift and body (its springs' mean, quarters: _racer_spring) must be the eye's
        real3d.Roll = -(float)(rollA / 256 * Math.Tau);
        real3d.NearScale = 0.25f;                                    // the steering wheel and the hands on it, 15 world units and less from the eye
        real3d.Gpu.NearCamera = (ex, ez, 120);
        real3d.Gpu.HideSelf = false;                                 // his car drawn round him: its dash, wheel, windscreen frame and bonnet
        real3d.Gpu.HideDriver = true;                                // but not the driver figure the eye is in
        real3d.Gpu.HideOwnGlass = real3d.Gpu.RacerModel < 0;          // the racer's own panes (windscreen, side windows) seen from inside
        ScrDrive.Listener = (ex, ez, turn);
    }

    /// <summary>The racer's in-car eye as InCarStep left it: which racer, the body's drop on its springs, its lowest corner at
    /// rest and the head's way off the seat - what EyeIn needs besides the car's place, lift and turn. Null: no racer's eye.</summary>
    (bool Jeep, double Drop, double Lowest, (double X, double Y) Head)? inCarEye;

    /// <summary>The racer's in-car eye and the lens's roll from the car's place (unrounded), its lift and its roll, pitch and
    /// heading in 256ths of a turn - InCarStep's sums, for a place and turn slid between two game frames (_Process).</summary>
    static (FreeCamera Cam, float Roll) EyeIn((bool Jeep, double Drop, double Lowest, (double X, double Y) Head) eye, (double X, double Y, double Z) place, double lift, double roll, double pitch, double heading)
    {
        static double Signed(double a) { a = (a + 128) % 256; if (a < 0) a += 256; return a - 128; }
        double rollA = Signed(roll), pitchA = Signed(pitch);
        var sz = eye.Jeep ? RacingKit.Size * JeepKit.Size : RacingKit.Size;
        var (hx, hy, hz) = eye.Jeep ? (JeepHeadX, JeepHeadY, JeepHeadZ) : (HeadX, HeadY, HeadZ);
        double px = hx * sz + eye.Head.X, py = hy * sz - eye.Drop + eye.Head.Y, pz = hz * sz, c, sn, t;
        c = Math.Cos(rollA * Math.Tau / 256); sn = Math.Sin(rollA * Math.Tau / 256); t = c * px + sn * py; py = c * py - sn * px; px = t;
        c = Math.Cos(pitchA * Math.Tau / 256); sn = Math.Sin(pitchA * Math.Tau / 256); t = c * pz + sn * py; py = c * py - sn * pz; pz = t;
        var h = heading / 256 * Math.Tau;
        c = Math.Cos(h); sn = Math.Sin(h); t = c * px + sn * pz; pz = c * pz - sn * px; px = t;
        return (new FreeCamera((place.X + px / 2, place.Y + lift - eye.Lowest + py, place.Z + pz / 2), -(float)(heading / 256 * Mathf.Tau), (float)(pitchA / 256 * Math.Tau), InCarZoom), -(float)(rollA / 256 * Math.Tau));
    }

    /// <summary>The camera at the last game frame and the one before (Real3DFrame), for the screen's frames in between;
    /// tweenBy: 0 none (not racing), 1 the racer's in-car eye (EyeIn), 2 the chase camera (slid).</summary>
    (FreeCamera Cam, float Roll) camWas, camNow;
    int tweenBy;
    bool scrCameraPlaced;
    static readonly bool noTween = System.Environment.GetEnvironmentVariable("HUNTER_NOTWEEN") is not null;   // checks: the game frame's picture held, as before
    long screenFrame;

    /// <summary>EVERY SCREEN FRAME (ours): the game steps 50 times a second (_PhysicsProcess), a screen may draw more often -
    /// each screen frame between two game frames shows the racers and the camera part of the way from the one before to the
    /// last (GpuWorld.Tween, a game frame behind), so they move on every frame the screen draws. A stepped run draws one
    /// picture a game frame and does none of this.</summary>
    public override void _Process(double delta)
    {
        if (tweenBy == 0 || scripted || real3d is null || !InPlay) return;
        var f = (float)Engine.GetPhysicsInterpolationFraction();
        var (cam, roll) = camNow;
        if (!noTween)
        {
            var gpu = real3d.Gpu;
            gpu.Tween(f);
            if (tweenBy == 1 && inCarEye is { } eye && gpu.TweenPlace[0].W > 0.5f)
                (cam, roll) = EyeIn(eye, (gpu.TweenPlace[0].X, gpu.TweenPlace[0].Y, gpu.TweenPlace[0].Z), gpu.TweenLift[0], gpu.TweenTurn[0].X, gpu.TweenTurn[0].Y, gpu.TweenTurn[0].Z);
            else
            {
                var (a, b) = (camWas.Cam, camNow.Cam);
                double dx = b.Eye.X - a.Eye.X, dy = b.Eye.Y - a.Eye.Y, dz = b.Eye.Z - a.Eye.Z;
                if (Math.Abs(dx) < 512 && Math.Abs(dy) < 512 && Math.Abs(dz) < 512)       // (further: put there, not slid)
                {
                    static float Turned(float from, float to, float f) => from + Mathf.Wrap(to - from, -Mathf.Pi, Mathf.Pi) * f;
                    cam = new FreeCamera((a.Eye.X + dx * f, a.Eye.Y + dy * f, a.Eye.Z + dz * f), Turned(a.Yaw, b.Yaw, f), a.Pitch + (b.Pitch - a.Pitch) * f, b.Zoom);
                    roll = Turned(camWas.Roll, camNow.Roll, f);
                }
            }
            real3d.TweenCamera(cam, roll);
            if (flaming.Count > 0 && !flamesStepped) FlameStep(between: true);   // the boost flames with the cars
            if (!flamesStepped) ChainsBetween();                                  // the crane's chains with them
            if (wheelCheck && chainsOnCars.Count > 0 && chainRows is not null)
            {
                var (_, row, _, _, _, first, _) = chainsOnCars[0];
                var hook = chainRows.GetInstanceCustomData(first);
                var car = gpu.TweenPlace[row];
                Check($"CHAINTWEEN {screenFrame} f {f:0.000} hook from its car's place {Math.Sqrt((hook.R - car.X) * (hook.R - car.X) + (hook.B - car.Z) * (hook.B - car.Z)):0.000} at {hook.R:0.0} {hook.B:0.0}");
            }
            if (wheelCheck && flaming.Count > 0 && flameFoot is { } foot && foot.Row < 16)
            {
                var car = gpu.TweenPlace[foot.Row];
                Check($"FLAMECHECK {screenFrame} f {f:0.000} foot from its car's place {Math.Sqrt((foot.At.X - car.X) * (foot.At.X - car.X) + (-foot.At.Z - car.Z) * (-foot.At.Z - car.Z)):0.000}");
            }
        }
        if (wheelCheck) Check($"TWEENCHECK {screenFrame++} blank {play.State.BlankCount} f {f:0.000} eye {cam.Eye.X:0.000} {cam.Eye.Y:0.000} {cam.Eye.Z:0.000} yaw {cam.Yaw:0.00000}");
    }

    /// <summary>The driver's head against the seat (InCarStep): its way off across (+ right) and up, in the picture's units
    /// (a height unit; half a world unit across), and its speed. HeadMost: the most it moves either way. Its spring: HeadHz
    /// swings a second, HeadDamp of critical damping (under 1: one small overshoot). Up-down from the body's springs' mean
    /// squash (units) past HeadSpringFrom, full at HeadSpringFull; across from speed x turn rate (the record's speed x radians
    /// a second) past HeadTurnFrom, full at HeadTurnFull.</summary>
    (double X, double Y) headAt, headSpeed;
    (int Heading, int Blank)? headWas;
    const double HeadMost = 0.4, HeadHz = 2.5, HeadDamp = 0.6, HeadSpringFrom = 8, HeadSpringFull = 12, HeadTurnFrom = 10, HeadTurnFull = 60;

    void HeadStep(Entity me, double squash)
    {
        var blank = play.State.BlankCount;
        var heading = (int)me.UW(0x7E);
        // the time since it last moved: the game's own blanks, 50 a second (the picture is worked out once a blank)
        var dt = Math.Clamp(headWas is { } w ? (blank - w.Blank) * 0.02 : 0, 0, 0.05);
        double turn = headWas is { } was && blank > was.Blank ? (short)(heading - was.Heading) / 65536.0 * Math.Tau / ((blank - was.Blank) * 0.02) : headTurn;
        if (headWas is null || blank > headWas.Value.Blank) headWas = (heading, blank);
        headTurn = turn;
        static double Past(double v, double from, double full) => Math.Sign(v) * Math.Clamp((Math.Abs(v) - from) / (full - from), 0, 1);
        double wantX = -Past(me.W(0x3E) * turn, HeadTurnFrom, HeadTurnFull) * HeadMost;   // a right turn: the head to the left
        double wantY = -Past(squash, HeadSpringFrom, HeadSpringFull) * HeadMost;
        double k = Math.Tau * HeadHz;
        headSpeed = (headSpeed.X + (k * k * (wantX - headAt.X) - 2 * HeadDamp * k * headSpeed.X) * dt, headSpeed.Y + (k * k * (wantY - headAt.Y) - 2 * HeadDamp * k * headSpeed.Y) * dt);
        headAt = (headAt.X + headSpeed.X * dt, headAt.Y + headSpeed.Y * dt);
        if (wheelCheck) Check($"HEADCHECK {blank} across {headAt.X:0.000} up {headAt.Y:0.000} wants {wantX:0.00} {wantY:0.00} turn {me.W(0x3E) * turn:0.0} squash {squash:0.00}");
    }
    double headTurn;

    /// <summary>STUNTIN's racers: each one's right hand on its way to the boost button (0-255), per live row.</summary>
    readonly float[] racerHand = new float[16];
    /// <summary>STUNTIN's racers: each one's boost flame frame showing (1-3, 0 none), per live row.</summary>
    readonly int[] racerFlame = new int[16];
    /// <summary>The share of the way left the hand moves each frame (about a fifth of a second there).</summary>
    const float RacerHandEase = 0.3f;
    /// <summary>THE WHEELS ON THE ROAD, always logged (SCRTRACE): each drawn wheel's lowest tyre point, placed as the shader
    /// places the racer (gpumodels: x + rot.x / 2, y + lift + rot.y; lift = the lowest corner at rest onto +$74; _racer_spring;
    /// corner_fine's roll, pitch, yaw), less the road under it (height units). A line when a wheel leaves the road (over
    /// WheelOff) or sinks into it (under -WheelOff) while two others are on it, and when it is back; a line when the car
    /// bottoms out (the springs' mean squash past BodyClear: a scrape) and when it stops. HUNTER_WHEELCHECK: every frame's gaps.</summary>
    static readonly bool wheelCheck = System.Environment.GetEnvironmentVariable("HUNTER_WHEELCHECK") is not null;
    /// <summary>Checks only (HUNTER_NOREFIT): the drawn wheels on the physics' springs alone - no per-frame move onto the road,
    /// no ride-up - to measure what that fitting adds.</summary>
    static readonly bool noRefit = System.Environment.GetEnvironmentVariable("HUNTER_NOREFIT") is not null;
    const double WheelOff = 6, WheelOn = 3;
    const int WheelBlip = 5;
    /// <summary>Each racer model's wheels (WheelCheck): its tyres' lowest points (drawn: model units x its size), its lowest
    /// corner, its wheels' radius (model units), its size (model units to drawn: RacingKit.Size, the jeep's x JeepKit.Size).</summary>
    readonly System.Collections.Generic.Dictionary<int, ((double X, double Y, double Z)[] Tyres, double MinY, double Radius, double Size)> wheelModels = [];
    /// <summary>Each car's log (its row): wheels off or in the road since when and how far, its scrape, its smoothness (ScrMetrics) -
    /// the player's P, a computer car's A (as ScrDrive's lines).</summary>
    sealed class CarLog(string who, double jump)
    {
        public readonly string Who = who;
        public readonly int[] Since = [-1, -1, -1, -1];
        public readonly double[] Most = new double[4];
        public int ScrapeSince = -1;
        public float ScrapeMost;
        public readonly ScrMetrics Metrics = new(who, jump);
    }
    readonly System.Collections.Generic.Dictionary<int, CarLog> carLogs = [];
    /// <returns>The lift (model height units, -64 to 63) that puts the lowest wheel WheelClear over the road (the physics places the car
    /// 8 times a second and the drawn one slides in a line between, while the road under it curves; a resting tyre's flat foot in
    /// the road's own plane flickered) - none in the air.</returns>
    double WheelCheck(Entity e, int racer, int r, float[] parts)
    {
        if (!wheelModels.TryGetValue(racer, out var wm))
        {
            // the tyres: each corner's lowest point out past the body (the car racer: x beyond 33, by its axles at z +-96; the
            // jeep: beyond JeepKit.WheelSide)
            var jeep = racer == real3d!.Gpu.JeepRacerModel;
            var cs = real3d!.Gpu.Store.Models[racer].Corners.Select(q => (X: q.X / (double)RacingKit.Fine, Y: q.Y / (double)RacingKit.Fine, Z: q.Z / (double)RacingKit.Fine)).ToArray();
            var drawn = jeep ? RacingKit.Size * JeepKit.Size : RacingKit.Size;   // model units to drawn (the jeep smaller: JeepKit.Size)
            (double X, double Y, double Z) Up((double X, double Y, double Z) q) => (q.X * drawn, q.Y * drawn, q.Z * drawn);
            bool Tyre((double X, double Y, double Z) q) => jeep ? Math.Abs(q.X) > JeepKit.WheelSide : Math.Abs(q.X) > 33 && Math.Abs(Math.Abs(q.Z) - 96) < 24;
            var tyres = new[] { (-1, 1), (1, 1), (-1, -1), (1, -1) }.Select(w => cs.Where(q => Tyre(q) && Math.Sign(q.X) == w.Item1 && Math.Sign(q.Z) == w.Item2).OrderBy(q => q.Y).First()).ToArray();
            wheelModels[racer] = wm = ([.. tyres.Select(Up)], cs.Min(q => q.Y) * drawn, jeep ? JeepKit.WheelR : RacingKit.WheelR, drawn);
        }
        var (tyreAt, minY, wheelR, size) = wm;
        if (!carLogs.TryGetValue(r, out var log)) carLogs[r] = log = new CarLog(r == 0 ? "P" : "A", ScrMetrics.Jump * RacingKit.Size / size);   // the jump as far on screen as the car racer's
        // the springs in QUARTER units from here on (Q to a unit: the racer's model is stored in quarters, RacingKit.Fine, so the
        // card moves a wheel a quarter at a time; in whole units a wheel flicked a unit to and fro under the smooth body)
        const int Q = RacingKit.Fine;
        int Sq(int w) => Math.Clamp((int)Math.Round(racerSquash[r, w] * Q), -63 * Q, 63 * Q);
        int fl = Sq(0), fr = Sq(1), rr = Sq(2), tilt = Sq(3);
        static int BodyOf(int fl, int fr, int rr) => ((fl + fr) * 2 + rr * 4 + 4) / 8;   // as _racer_spring (quarters in, quarters out)
        var body = BodyOf(fl, fr, rr);
        double Ang(int word) => (ushort)word / 65536.0 * Math.Tau;
        double ra = Ang(e.RollFine), pa = Ang(e.PitchFine), ya = Ang(e.HeadingFine);
        string[] names = ["FL", "FR", "RL", "RR"];
        // each tyre's lowest point over the road, the car drawn with these springs and this lift
        // (the car's place unrounded, as the card draws it: RacerPlace)
        var (ex0, ey0, ez0) = DrawnPlace(r);
        double[] Gaps(int fl, int fr, int rr, int tilt, double lift)
        {
            var g = new double[4];
            var body = BodyOf(fl, fr, rr);
            for (var w = 0; w < 4; w++)
            {
                var tyre = tyreAt[w];
                var own = w == 0 ? fl : w == 1 ? fr : w == 2 ? rr - tilt : rr + tilt;
                double x = tyre.X, y = tyre.Y + (own - body) * size / Q, z = tyre.Z, c, s, t;
                c = Math.Cos(ra); s = Math.Sin(ra); t = c * x + s * y; y = c * y - s * x; x = t;
                c = Math.Cos(pa); s = Math.Sin(pa); t = c * z + s * y; y = c * y - s * z; z = t;
                c = Math.Cos(ya); s = Math.Sin(ya); t = c * x + s * z; z = c * z - s * x; x = t;
                double wx = ex0 + x / 2, wz = ez0 + z / 2, wy = ey0 - minY + y + lift;
                g[w] = wy - play.State.Ground.SurfaceOnFace((ushort)Math.Clamp((int)Math.Round(wx), 0, 65535), (ushort)Math.Clamp((int)Math.Round(wz), 0, 65535), (int)wy, ScrDrive.Reach);
                if (w == 1) lastFR = (wx, wz, wy - g[w]);
            }
            return g;
        }
        // THE BODY'S HEIGHT FROM THE UNROUNDED SPRINGS: the eased squashes' mean as it is, not in whole spring units (a unit is
        // Size height units: the whole car - and the in-car eye with it - hopped that far each time the mean ticked over)
        double C63(float v) => Math.Clamp(v, -63f, 63f);
        var bodyExact = ((C63(racerSquash[r, 0]) + C63(racerSquash[r, 1])) / 2 + C63(racerSquash[r, 2])) / 2;
        var gap = Gaps(fl, fr, rr, tilt, (body / (double)Q - bodyExact) * size);
        var gap0 = gap;
        // THE LIFT from the car's own tilt (smooth as the tilt): the card turns the racer about its axles' height (WheelR over the
        // road), so a tilt swings the tyres' contact down (R cos) and sideways onto the road's slope (R sin tan, across and along)
        // - lifted by that, the contact stays on the road. (Measured from the road under the wheels each frame instead, the lift
        // jumped with every strip and pass: the car twitched)
        double pr = (short)e.PitchFine / 65536.0 * Math.Tau, rr2 = (short)e.RollFine / 65536.0 * Math.Tau, R = wheelR * size;
        double cp = Math.Max(Math.Cos(pr), 0.2), cr = Math.Max(Math.Cos(rr2), 0.2);
        var geo = R * cr * cp + R * Math.Sin(rr2) * Math.Sin(rr2) / cr + R * cr * Math.Sin(pr) * Math.Sin(pr) / cp - R;
        // THE WHEELS ON THE ROAD, THE BODY SMOOTH: each wheel moved on its spring to the road under it (within its car's Suspension.Bump up,
        // Droop down: off the road it hangs), the body kept where the tilt's lift puts it - the shader moves the body by the
        // springs' mean, so the lift takes that change back
        var baseLift = geo + WheelClear;
        double k = Math.Max(cr * cp, 0.3);                                   // a wheel's move on its spring, upright in the world
        var d = new int[4];
        var sus = SuspensionOf(racer);
        // (a spring unit moves the drawn wheel Size height units; the wheel's whole travel - the physics' squash and this
        // move together - kept to the spring's own Droop and Bump: a car hung in the air had each clamped alone, twice the droop)
        int[] has = [fl, fr, rr - tilt, rr + tilt];
        // (held: a wheel keeps the quarter it was drawn at until the road wants it WheelHold of a quarter off - where the
        // smooth body sits on the line between two quarters, plain rounding stepped the wheel to and fro every frame)
        for (var w = 0; w < 4 && !noRefit; w++)
        {
            var want = Math.Clamp(has[w] - (gap[w] + geo) * Q / (k * size), -sus.Droop * Q, sus.Bump * Q);
            var was = racerWheelWas[r, w];
            var now = racerWheelSet[r] && Math.Abs(want - was) < WheelHold ? was : (int)Math.Round(want);
            racerWheelWas[r, w] = now;
            d[w] = now - has[w];
        }
        racerWheelSet[r] = !noRefit;
        int fl2 = fl + d[0], fr2 = fr + d[1], rl = rr - tilt + d[2], rrw = rr + tilt + d[3];
        if (wheelCheck && r == 0) Check($"WHEELPARTS {play.State.BlankCount} fr_spring {fr / (double)Q} fr_fix {d[1] / (double)Q} gapFR {gap[1]:0.0} y74 {e.W(0x74)} x {e.UW(0x4A)} z {e.UW(0x4E)} roadFR {lastFR.Road:0} at {lastFR.X:0},{lastFR.Z:0} geo {geo:0.0} body {body / (double)Q} lift0 {baseLift:0.0}");
        var rear2 = (int)Math.Round((rl + rrw) / 2.0);
        var tilt2 = rrw - rear2;
        // THE SPRINGS BOTTOMED: a wheel the road wants higher than its spring takes it (past its Bump - a hard landing, a deep
        // compression) lifts the car by the rest, so it sits on the road on bottomed springs (scraping, the sparks) instead of its
        // tyres sinking in; up quickly, down gently (the physics steps 8 times a second), at most RideUpMost (a car against a
        // ramp's face wants hundreds)
        double up = 0;
        for (var w = 0; w < 4; w++) up = Math.Max(up, (-(gap[w] + geo) / (k * size) - sus.Bump) * k * size);
        up = noRefit ? 0 : Math.Min(up, RideUpMost);
        racerRideUp[r] += (up - racerRideUp[r]) * (up > racerRideUp[r] ? RideUpRise : RideUpFall);
        var liftWanted = baseLift + (BodyOf(fl2, fr2, rear2) / (double)Q - bodyExact) * size + racerRideUp[r];
        var lift = Math.Clamp(liftWanted, -64, 63);                         // unrounded, to the card as it is (GpuWorld.RacerLift)
        racerLift[r] = lift;
        racerBodyDrawn[r] = BodyOf(fl2, fr2, rear2) / (double)Q;
        // the wheels' spin: the distance rolled along the heading this frame over the wheel's round (radius WheelR, drawn at Size),
        // in 256ths of a turn (Hunter's animation table turned them at its own pace, whatever the speed)
        int x = e.UW(0x4A), z = e.UW(0x4E);
        if (racerSpinWas[r] is var (sx, sz) && (sx != 0 || sz != 0))
        {
            var hd = (ushort)e.HeadingFine / 65536.0 * Math.Tau;
            var rolled = (short)(x - sx) * Math.Sin(hd) + (short)(z - sz) * Math.Cos(hd);
            racerSpin[r] = (racerSpin[r] + rolled / (Math.Tau * wheelR * size / 2) * 256) % 256;
            if (racerSpin[r] < 0) racerSpin[r] += 256;
        }
        if (wheelCheck && r == 0) Check($"SPINCHECK {play.State.BlankCount} spin {racerSpin[r]:0.0} speed {e.W(0x3E)}");
        racerSpinWas[r] = (x, z);
        parts[r * 4 + 1] = fl2 + 256 + 512 * ((int)racerSpin[r] & 255); parts[r * 4 + 2] = fr2; parts[r * 4 + 3] = rear2;   // quarters; the spin over the front left spring's + 256
        parts[r * 4] = racerHand[r] + 256 * racerFlame[r] + 1024 * (Math.Clamp(tilt2, -63 * Q, 63 * Q) + 256);
        real3d!.Gpu.RacerLift[r] = (float)lift;
        gap = Gaps(fl2, fr2, rear2, tilt2, lift);                           // the log: every car's
        (fl, fr, rr, tilt, body) = (fl2, fr2, rear2, tilt2, BodyOf(fl2, fr2, rear2));
        var blank = play.State.BlankCount;
        log.Metrics.Car(blank, ey0 + lift - body * size / Q, [(fl - body) / Q, (fr - body) / Q, (rr - tilt - body) / Q, (rr + tilt - body) / Q], gap, (int)Math.Round(lift));
        if (wheelCheck && r == 0) Check($"WHEELCHECK {blank} y {e.W(0x4C) + lift - body * size / Q:0} p {(short)e.PitchFine} r {(short)e.RollFine} lift {lift} wants {liftWanted:0} move {string.Join('/', Enumerable.Range(0, 4).Select(w => (-(gap0[w] + geo) / (k * size)).ToString("0")))} sq {fl / (double)Q}/{fr / (double)Q}/{rr / (double)Q}/{tilt / (double)Q} body {body / (double)Q} | FL {gap[0]:0} FR {gap[1]:0} RL {gap[2]:0} RR {gap[3]:0} | h {e.UW(0x7E)} steer {(sbyte)e.B[0x18]} ride {racerRideUp[r]:0.0}");
        for (var w = 0; w < 4; w++)
        {
            var othersOn = Enumerable.Range(0, 4).Count(k => k != w && Math.Abs(gap[k]) <= WheelOn);
            var wrong = Math.Abs(gap[w]) > WheelOff && othersOn >= 2;
            if (wrong && log.Since[w] < 0) { log.Since[w] = blank; log.Most[w] = gap[w]; }
            else if (wrong && Math.Abs(gap[w]) > Math.Abs(log.Most[w])) log.Most[w] = gap[w];
            else if (!wrong && log.Since[w] >= 0)                               // (a blip under WheelBlip blanks: the physics' 8 passes a second against the in-between place)
            {
                if (blank - log.Since[w] >= WheelBlip) GD.Print($"SCRTRACE {log.Since[w]} {log.Who} wheel {names[w]} {(log.Most[w] > 0 ? "off the road" : "in the road")} for {blank - log.Since[w]} blanks, most {log.Most[w]:+0;-0}");
                log.Since[w] = -1;
            }
        }
        var scrape = racerScrape[r];
        if (scrape > 0.5f && log.ScrapeSince < 0) { log.ScrapeSince = blank; log.ScrapeMost = scrape; GD.Print($"SCRTRACE {blank} {log.Who} scrape {scrape:0}"); }
        else if (scrape > 0.5f && scrape > log.ScrapeMost) log.ScrapeMost = scrape;
        else if (scrape <= 0.5f && log.ScrapeSince >= 0) { GD.Print($"SCRTRACE {blank} {log.Who} scrape ends after {blank - log.ScrapeSince} blanks, deepest {log.ScrapeMost:0}"); log.ScrapeSince = -1; }
        return lift;
    }
    /// <summary>A racer's place as the card was given it this frame (its live row): unrounded (GpuWorld.RacerPlace), or the
    /// uploaded words where that does not hold.</summary>
    (double X, double Y, double Z) DrawnPlace(int row) => real3d!.Gpu.ExactPlaceOf(row);
    /// <summary>The lowest drawn wheel's clearance over the road (model height units).</summary>
    const double WheelClear = 1;
    /// <summary>Each racer's drawn lift this frame (WheelCheck).</summary>
    readonly double[] racerLift = new double[16];
    /// <summary>Each racer's ride-up on bottomed springs (height units, eased; WheelCheck), its most, and the share of the way it
    /// moves a frame rising and falling.</summary>
    readonly double[] racerRideUp = new double[16];
    const double RideUpMost = 40, RideUpRise = 0.6, RideUpFall = 0.2;
    /// <summary>Each racer's wheels' rolled spin (256ths of a turn) and where it was last frame (WheelCheck).</summary>
    readonly double[] racerSpin = new double[16];
    readonly (int X, int Z)[] racerSpinWas = new (int, int)[16];
    (double X, double Z, double Road) lastFR;   // checks
    /// <summary>Each racer's body drop as the shader draws it this frame (the springs' mean, _racer_spring; WheelCheck).</summary>
    readonly double[] racerBodyDrawn = new double[16];
    /// <summary>Each racer's four wheels as last drawn (quarter spring units; WheelCheck's hold), set once drawn, and how far
    /// off (quarters) the road must want a wheel before it moves.</summary>
    readonly int[,] racerWheelWas = new int[16, 4];
    readonly bool[] racerWheelSet = new bool[16];
    const double WheelHold = 0.75;
    /// <summary>STUNTIN's racers: each wheel's drawn squash against the body (front left, front right, rear) and the rear axle's tilt, eased, per live row.</summary>
    readonly float[,] racerSquash = new float[16, 4];
    /// <summary>The share of the way left a drawn squash moves each frame: the physics' 8 passes a second smoothed over a few frames.</summary>
    const float SquashEase = 0.35f;
    /// <summary>How far the shader draws a racer's body down (row's squashes' mean, model height units; ((fl + fr) / 2 + rr) / 2).</summary>
    float BodyDrop(int r) => ((racerSquash[r, 0] + racerSquash[r, 1]) / 2 + racerSquash[r, 2]) / 2;
    /// <summary>STUNTIN's racers' springs: the physics' squash words at rest on the flat (front, rear - read back over the demo
    /// race), and the most a wheel is drawn riding up into the body or hanging below it (model units; a banked corner squashes
    /// the physics' springs by up to 60).</summary>
    const int SpringRestFront = 296, SpringRestRear = 343;
    /// <summary>Each racer's suspension as drawn (model units): how far its body can sink onto its wheels before it bottoms out
    /// (a deeper squash scrapes: racerScrape), and how far a wheel rides up into it or hangs below it. The car racer: its floor
    /// (RacingKit FloorY -18, jacked up RacingKit.Lift) over its tyres' bottoms (-20 - what they grew, RacingKit.WheelR - 20); the jeep: its body's
    /// bottom (-2, jacked up JeepKit.Lift) over its monster tyres' (JeepKit.WheelR under the axles), its travel grown with its
    /// wheels (x 1.75).</summary>
    readonly record struct Suspension(float BodyClear, float Bump, float Droop);
    static readonly Suspension CarSuspension = new(2 + RacingKit.Lift + (RacingKit.WheelR - 20), 12, 8),
        JeepSuspension = new(-2 + JeepKit.Lift + (float)JeepKit.WheelR, 21, 14);
    Suspension SuspensionOf(int model) => model == real3d?.Gpu.JeepRacerModel ? JeepSuspension : CarSuspension;
    /// <summary>Each racer's squash past BodyClear this frame (model units; 0 clear of the road).</summary>
    readonly float[] racerScrape = new float[16];
    /// <summary>A spring's squash as the drawn wheel's rise against the body, model units: the physics' clamped spring word over
    /// its rest; a wheel unit is ScrRoad.Rise / 32 height units, and the drawn racer is half the physics' car (its wheels 46 model
    /// units out to the contact points' 96), so its travel is half: Scale / 32.</summary>
    static float Squash(int word, int rest) => ((short)word - rest) * (float)ScrRoad.Scale / 32;
    /// <summary>The eye in the racer, model units: the seated driver's head (CarInside's figure moved to the middle seat,
    /// RacingKit.Centre; z forward), raised with the racer's seat (RacingKit.SeatRaise) - at 52 the bonnet pointed at the eye and
    /// showed as a line.</summary>
    /// <summary>The in-car lens: Stunt Car Racer's 45 degrees across (its projection: an angle / 32 a pixel, 256 pixels wide -
    /// calculateDivision, projectVertexToScreen) where the view's own is 2 x atan(160 / 256), 64.</summary>
    static readonly float InCarZoom = (float)(160 / 256.0 / Math.Tan(22.5 * Math.PI / 180));
    const double HeadX = -30 + RacingKit.Centre, HeadY = 52 + RacingKit.SeatRaise + RacingKit.Lift, HeadZ = -16;
    /// <summary>The eye in the jeep racer, its units (JeepKit.EyeX..: the racing wheel is placed from it as the racer's from HeadX..).</summary>
    const double JeepHeadX = JeepKit.EyeX, JeepHeadY = JeepKit.EyeY, JeepHeadZ = JeepKit.EyeZ;
    (double X, double Y, double Z)[]? carCorners;

    /// <summary>STUNTIN's crane (ScrDrive.Chains): four chains from the corners of the cage's top straight up ChainUp, pulled up
    /// after the drop by the original's screen rows as the driver sees them; ChainRings links one every ChainPitch rows (rows of
    /// ChainPixel, twice that in height units), every other one turned a quarter, then a plain bar. Colour words
    /// as the road's (road.gdshader), world units (x, height, -z) as RoadMesh's.</summary>
    MultiMeshInstance3D? scrChains;
    MultiMesh? chainRows;
    (double X, double Y, double Z)[]? racerCorners, jeepCorners;
    readonly System.Collections.Generic.Dictionary<ScrDrive, ((double X, double Y, double Z, double Far)[] Ends, int Yaw)> chainEnds = [];
    const int ChainDark = 0x000, ChainLight = 0x777;                  // the original's link colours (its palette 0 and $F)
    const double ChainUp = 1500;
    /// <summary>The links (CraneStep): the original's picture pixel in world units - its 10 pixel link as wide from the driver's
    /// eye as in its windscreen (a pixel is 32 of its angle units; the car's front hooks are 82 world units ahead of the eye) -,
    /// the rows from one link to the next, and how many links are drawn as rings.</summary>
    const double ChainPixel = 0.25;
    const int ChainPitch = 8, ChainRings = 48, ChainMost = 64;   // (and the most chains drawn: 16 cars' four)
    /// <summary>A chain let go (CraneStep): a hanging chain free at its foot - ChainNodes points ChainNodeGap world units apart
    /// up from the foot, each its way off the straight line across the ground (world units) and its speed; held still at the
    /// top of that stretch. The pull on each stretch is the weight under it (the foot's end slack, the top taut) under
    /// ChainGravity (world units a second squared: gravity and the haul up together); ChainDamp the speed's loss rate (a
    /// second: e^-0.8, about 55% of it lost).
    /// Small swings only: the links stay at their heights.</summary>
    const int ChainNodes = 32;
    const double ChainNodeGap = 6, ChainGravity = 360, ChainDamp = 0.8;
    sealed class ChainSwing
    {
        public readonly double[] Ux = new double[ChainNodes], Uz = new double[ChainNodes];
        readonly double[] vx = new double[ChainNodes], vz = new double[ChainNodes];
        int blank;
        public ChainSwing(double speedX, double speedZ, int blank)
        {
            this.blank = blank;
            for (var i = 0; i < ChainNodes; i++) { vx[i] = speedX * (1 - i / (double)ChainNodes); vz[i] = speedZ * (1 - i / (double)ChainNodes); }
        }
        /// <summary>On to this blank (50 a second), two steps a blank; at most a few blanks' worth after a pause.</summary>
        public void Step(int now)
        {
            const double Dt = 0.01;
            for (var n = Math.Min((now - blank) * 2, 10); n > 0; n--)
            {
                for (var i = 0; i < ChainNodes; i++)
                {
                    double up = ChainGravity * (i + 0.5) * ChainNodeGap, down = i == 0 ? 0 : ChainGravity * (i - 0.5) * ChainNodeGap;
                    double nx = i + 1 < ChainNodes ? Ux[i + 1] : 0, nz = i + 1 < ChainNodes ? Uz[i + 1] : 0;
                    double px = i > 0 ? Ux[i - 1] : 0, pz = i > 0 ? Uz[i - 1] : 0;
                    vx[i] += ((up * (nx - Ux[i]) - down * (Ux[i] - px)) / (ChainNodeGap * ChainNodeGap) - ChainDamp * vx[i]) * Dt;
                    vz[i] += ((up * (nz - Uz[i]) - down * (Uz[i] - pz)) / (ChainNodeGap * ChainNodeGap) - ChainDamp * vz[i]) * Dt;
                }
                for (var i = 0; i < ChainNodes; i++) { Ux[i] += vx[i] * Dt; Uz[i] += vz[i] * Dt; }
            }
            blank = now;
        }
    }
    readonly System.Collections.Generic.Dictionary<ScrDrive, ChainSwing[]> chainSwings = [];
    readonly System.Collections.Generic.Dictionary<ScrDrive, ((double X, double Z)[] Was, int Blank, (double X, double Z)[] Speed)> chainFeet = [];
    readonly float[] chainSway = new float[ChainNodes * ChainMost * 2];
    ImageTexture? chainSwayTex;

    /// <summary>STUNTIN's SPARKS: while a racer scrapes (racerScrape), sparks thrown from under its floor - anywhere along its
    /// underside (SparkAlong of its half length, SparkAcross of its half width), more the deeper the scrape - at a share of the
    /// car's own speed (they drag behind it), scattered and kicked up; falling (SparkGravity), bouncing once off the road
    /// (SparkBounce of their fall), white-hot cooling to yellow, orange and red over their life; each a thin streak along its
    /// flight, longer the faster it flies. Drawn as the road is (road.gdshader colour words, world units x, height, -z).
    /// The picture only.</summary>
    MeshInstance3D? scrSparks;
    readonly System.Collections.Generic.List<(double X, double Y, double Z, double Vx, double Vy, double Vz, int Life, int Full, bool Bounced)> sparks = [];
    readonly (int X, int Z)[] sparkWas = new (int, int)[16];
    readonly Random sparkDice = new(7);
    const int SparkLife = 18, SparksMost = 10, SparksAlive = 600;
    const double SparkGravity = 0.9, SparkBounce = 0.35, SparkWide = 4, SparkStreak = 0.8, SparkShortest = 6, SparkLongest = 36,
        SparkAlong = 0.8, SparkAcross = 0.6, SparkDrag = 0.55;
    /// <summary>The sparks' colours from white-hot to dying red (road.gdshader words), by the share of life left.</summary>
    static readonly int[] SparkWords = [0xC21, 0xE52, 0xF92, 0xFD5, 0xFFB, 0xFFF];

    /// <summary>A racer's sparks this frame, from what the original throws its particles on (ScrDrive.Grinding): the edge grind
    /// from the tyres over the road's edge, flying out past them - more the faster (its level); the ground grind from under the
    /// car; and from under the floor when the drawn car bottoms out (racerScrape), more the deeper.</summary>
    void SparkEmit(Entity e, int r, ScrDrive drive)
    {
        int x = e.UW(0x4A), z = e.UW(0x4E);
        var (px, pz) = sparkWas[r];
        sparkWas[r] = (x, z);
        if (px == 0 && pz == 0 || shownFace != ScrIsland.Face) return;
        double vx = (short)(x - px), vz = (short)(z - pz);                   // the car's way a frame
        var h = (ushort)e.HeadingFine / 65536.0 * Math.Tau;
        double fx = Math.Sin(h), fz = Math.Cos(h);                         // ahead (Hunter's heading: 0 toward +z, a quarter toward +x); the model's +x across: (fz, -fx)
        double Spread(double s) => (sparkDice.NextDouble() - 0.5) * s;
        int Life() => SparkLife / 2 + sparkDice.Next(SparkLife / 2 + 1);
        var ground = play.State.Ground;
        double RoadAt(double wx, double wz) => ground.SurfaceOnFace((ushort)Math.Clamp((int)wx, 0, 65535), (ushort)Math.Clamp((int)wz, 0, 65535), e.W(0x74) + 40, ScrDrive.Reach);
        void Add(double along, double across, double y, double outX, double outZ, double up)
        {
            if (sparks.Count >= SparksAlive) return;
            if (carLogs.TryGetValue(r, out var sparkLog)) sparkLog.Metrics.Sparks++;
            var life = Life();
            sparks.Add((x + fx * along + fz * across, y, z + fz * along - fx * across,
                vx * SparkDrag + outX + Spread(8), up, vz * SparkDrag + outZ + Spread(8), life, life, false));
        }
        // world units: the drawn model at half (GpuWorld: (2x + turn) / 2) - the axles at +-WheelZ, the tyres' middle across
        double axle = RacingKit.WheelZ * RacingKit.Size / 2, tyre = (RacingKit.TyreIn + RacingKit.WheelOut) / 2.0 * RacingKit.Size / 2,
            half = axle, wide = 30 * RacingKit.Size / 2;
        if (drive.Grinding == 1)
        {
            // the edge grind runs with the car's middle at or past the road's edge (checkRoadBoundaries: 192 from the middle):
            // the car rides the lip on its road side - the sparks from that half of its underside, front and back, at the road's
            // height under the car (beyond the lip there is none), thrown out over the drop
            var off = (short)drive.Car.W(ScrCar.offsetFromRoadCenter);       // < 0: left of the middle (the original's way round)
            int toRoad = off < 0 ? 1 : -1, over = -toRoad;
            var each = 2 + drive.GrindLevel / 4;                             // per axle: 2 at a crawl, 8 at top speed
            foreach (var end in new[] { -1, 1 })
                for (var k = 0; k < each; k++)
                {
                    double along = end * axle + Spread(axle * 0.5), across = toRoad * sparkDice.NextDouble() * tyre;
                    double kick = 2 + sparkDice.NextDouble() * 5;
                    Add(along, across, e.W(0x74) + 1, fz * over * kick, -fx * over * kick, 2 + sparkDice.NextDouble() * 5);
                }
        }
        var under = drive.Grinding == 2 ? 3 + drive.GrindLevel / 4 : 0;      // the ground grind: under the car
        if (racerScrape[r] > 0.5f) under = Math.Max(under, Math.Clamp((int)Math.Round(racerScrape[r] / 3), 4, SparksMost));   // bottomed out
        for (var k = 0; k < under; k++)
        {
            double along = (sparkDice.NextDouble() * 2 - 1) * half * SparkAlong, across = (sparkDice.NextDouble() * 2 - 1) * wide * SparkAcross;
            Add(along, across, RoadAt(x + fx * along + fz * across, z + fz * along - fx * across) + 1, 0, 0, 1.5 + sparkDice.NextDouble() * 3);
        }
    }

    void SparkStep()
    {
        var ground = play.State.Ground;
        for (var i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            if (--s.Life <= 0) { sparks.RemoveAt(i); continue; }
            s = s with { X = s.X + s.Vx, Y = s.Y + s.Vy, Z = s.Z + s.Vz, Vy = s.Vy - SparkGravity };
            var road = ground.SurfaceOnFace((ushort)Math.Clamp((int)s.X, 0, 65535), (ushort)Math.Clamp((int)s.Z, 0, 65535), (int)s.Y + 40, ScrDrive.Reach);
            if (s.Y < road)                                                  // the road: one bounce, then it skids along it
                s = s with { Y = road, Vy = s.Bounced ? 0 : -s.Vy * SparkBounce, Vx = s.Vx * 0.8, Vz = s.Vz * 0.8, Bounced = true };
            sparks[i] = s;
        }
        if (sparks.Count == 0) { if (scrSparks is not null) scrSparks.Visible = false; return; }
        if (scrSparks is null)
        {
            scrSparks = new MeshInstance3D { MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://real3d/road.gdshader") }, CustomAabb = GpuWorld.Huge };
            real3d!.AddWorldMesh(scrSparks);
        }
        var v = new System.Collections.Generic.List<Vector3>();
        var uv = new System.Collections.Generic.List<Vector2>();
        var late = tweenBy != 0 && !scripted && !noTween;           // the cars are drawn a game frame behind (_Process)
        foreach (var s in sparks)
        {
            if (late && s.Life >= s.Full - 1) continue;               // ...so a spark thrown this frame shows from the next: under its car, not ahead of it
            // a thin streak back along its flight from where it is, its length its speed's (a frame's travel), two crossed
            // triangles so it shows from any side
            double speed = Math.Sqrt(s.Vx * s.Vx + s.Vz * s.Vz + s.Vy * s.Vy / 4);
            double ux = speed > 1e-6 ? s.Vx / speed : 1, uy = speed > 1e-6 ? s.Vy / 2 / speed : 0, uz = speed > 1e-6 ? s.Vz / speed : 0;
            var len = Math.Clamp(speed * SparkStreak, SparkShortest, SparkLongest);
            Vector3 P(double px, double py, double pz) => new((float)px, (float)py, (float)-pz);
            var head = P(s.X, s.Y, s.Z);
            var tail = (X: s.X - ux * len, Y: s.Y - uy * len * 2, Z: s.Z - uz * len);
            v.Add(head); v.Add(P(tail.X - uz * SparkWide / 2, tail.Y, tail.Z + ux * SparkWide / 2)); v.Add(P(tail.X + uz * SparkWide / 2, tail.Y, tail.Z - ux * SparkWide / 2));
            v.Add(head); v.Add(P(tail.X, tail.Y + SparkWide, tail.Z)); v.Add(P(tail.X, tail.Y - SparkWide, tail.Z));
            var word = SparkWords[Math.Clamp(s.Life * SparkWords.Length / Math.Max(1, s.Full), 0, SparkWords.Length - 1)];
            for (var k = 0; k < 6; k++) uv.Add(new Vector2(word, 1f));
        }
        if (v.Count == 0) { scrSparks.Visible = false; return; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        scrSparks.Mesh = mesh;
        scrSparks.Visible = shownFace == ScrIsland.Face;
    }

    /// <summary>STUNTIN's BOOST FLAMES: while a racer boosts, a flame out of each stack's open top (RacingKit.Stacks, JeepKit.Stacks),
    /// blown back along the stack - a cone of FlameSides, banded from white-hot at the stack through yellow and orange to a red
    /// tip (FlameBands), its length (FlameLength x FlameFlicker) and lean new each frame; on the body as drawn (WheelCheck's
    /// lift and body drop, the record's turn). Drawn as the road is (road.gdshader colour words, full light).</summary>
    MeshInstance3D? scrFlames;
    readonly System.Collections.Generic.List<(Entity E, int R)> flaming = [];
    readonly int[] boostSince = [.. Enumerable.Repeat(-1, 16)];
    /// <summary>The race log: another car left undrawn while it stands in front of the camera (within 40 degrees of where
    /// it looks) - the blank it began, why (GpuWorld.HiddenBy: the view's box or round the chase camera), how far and at
    /// what angle then; one line when it is drawn again or leaves the camera's front.</summary>
    readonly (int Since, int Why, int Far, int Angle)[] undrawn = [.. Enumerable.Repeat((-1, 0, 0, 0), 16)];
    readonly (int In, int Undrawn)[] front = new (int, int)[16];
    readonly int[] frontBlank = new int[16], frontPart = new int[16];

    void UndrawnTrace(int r)
    {
        if (real3d!.Free is not { } cam || r >= undrawn.Length) return;
        var (x, _, z) = real3d.Gpu.PlaceOf(r);
        double dx = x - cam.Eye.X, dz = z - cam.Eye.Z;
        double along = -Math.Sin(cam.Yaw) * dx + Math.Cos(cam.Yaw) * dz, across = Math.Cos(cam.Yaw) * dx + Math.Sin(cam.Yaw) * dz;
        var angle = (int)Math.Round(Math.Atan2(Math.Abs(across), along) * 180 / Math.PI);
        var why = real3d.Gpu.HiddenBy[r];
        var blank = play.State.BlankCount;
        if (angle <= 40 && blank != frontBlank[r])                   // the tally: blanks in front of the camera, and undrawn of them
        {
            frontBlank[r] = blank;
            front[r].In++;
            if (why != 0) front[r].Undrawn++;
        }
        if (blank / 500 != frontPart[r])
        {
            if (front[r].In > 0) GD.Print($"SCRTRACE {blank} A in front of the camera {front[r].In} blanks of the last 500, not drawn {front[r].Undrawn}");
            frontPart[r] = blank / 500;
            front[r] = (0, 0);
        }
        if (why != 0 && angle <= 40)
        {
            if (undrawn[r].Since < 0) undrawn[r] = (blank, why, (int)Math.Sqrt(dx * dx + dz * dz), angle);
        }
        else if (undrawn[r].Since >= 0)
        {
            var u = undrawn[r];
            GD.Print($"SCRTRACE {u.Since} A not drawn in front of the camera for {blank - u.Since} blanks ({(u.Why == 1 ? "the view's box" : "round the chase camera")}), {u.Far} away at {u.Angle} degrees");
            undrawn[r].Since = -1;
        }
    }
    readonly Random flameDice = new(11);
    readonly System.Collections.Generic.Dictionary<int, double> modelLow = [];
    const int FlameSides = 6;
    const double FlameLength = 30, FlameFlicker = 0.35, FlameLean = 2.5, FlameRadius = 3.4;
    /// <summary>The flame's rings along it (share of its length, share of its base radius) and each band's colour word after them.</summary>
    static readonly (double At, double R)[] FlameRings = [(0, 1), (0.18, 1.15), (0.45, 0.9), (0.72, 0.55), (1, 0)];
    static readonly int[] FlameBands = [0xFFE, 0xFD4, 0xF82, 0xD31];

    /// <summary>A racer model's units to drawn ones (RacingKit.Size; the jeep smaller, JeepKit.Size).</summary>
    double SizeOf(int model) => model == real3d?.Gpu.JeepRacerModel ? RacingKit.Size * JeepKit.Size : RacingKit.Size;

    /// <summary>between: a screen frame between two game frames (_Process) - the same flames (the game frame's own flicker,
    /// flameShapes) on each car where the card draws it now (GpuWorld.Tween's place, lift and turn).</summary>
    readonly System.Collections.Generic.List<(double Len, double Lx, double Ly, double Twist)> flameShapes = [];
    (int Row, Vector3 At)? flameFoot;
    /// <summary>Every flame's foot as the last FlameStep placed it: the car's row, its stack (RacingKit/JeepKit.Stacks) - live "flames".</summary>
    readonly System.Collections.Generic.List<(int Row, int Stack, Vector3 At)> flameFeet = [];
    static readonly bool flamesStepped = System.Environment.GetEnvironmentVariable("HUNTER_FLAMES_STEPPED") is not null;   // checks: the flames left at the game frame's place
    void FlameStep(bool between = false)
    {
        if (flaming.Count == 0 || shownFace != ScrIsland.Face || real3d is null) { if (scrFlames is not null) scrFlames.Visible = false; return; }
        var store = real3d.Gpu.Store;
        double Low(int model) => modelLow.TryGetValue(model, out var l) ? l
            : modelLow[model] = store.Models[model].Corners.Min(q => q.Y) / (double)RacingKit.Fine * SizeOf(model);
        var v = new System.Collections.Generic.List<Vector3>();
        var uv = new System.Collections.Generic.List<Vector2>();
        var shape = 0;
        if (!between) flameShapes.Clear();
        var gpu = real3d.Gpu;
        flameFeet.Clear();
        foreach (var (e, r) in flaming)
        {
            var jeep = e.W(4) == ScrRace.Jeep;
            var model = jeep ? real3d.Gpu.JeepRacerModel : real3d.Gpu.RacerModel;
            if (model < 0) continue;
            var stacks = jeep ? JeepKit.Stacks : RacingKit.Stacks;
            var k = jeep ? 1.2 : 1.0;                                         // the jeep's stacks are wider
            var sz = SizeOf(model);
            double Ang(int word) => (ushort)word / 65536.0 * Math.Tau;
            double ra = Ang(e.RollFine), pa = Ang(e.PitchFine), ya = Ang(e.HeadingFine);
            var slid = between && r < 16 && gpu.TweenPlace[r].W > 0.5f;
            if (slid) (ra, pa, ya) = (gpu.TweenTurn[r].X / 256 * Math.Tau, gpu.TweenTurn[r].Y / 256 * Math.Tau, gpu.TweenTurn[r].Z / 256 * Math.Tau);
            (double X, double Y, double Z) Turn((double X, double Y, double Z) p)   // a model vector (units) turned as the card turns the car, x Size
            {
                double x = p.X * sz, y = p.Y * sz, z = p.Z * sz, c, s, t;
                c = Math.Cos(ra); s = Math.Sin(ra); t = c * x + s * y; y = c * y - s * x; x = t;
                c = Math.Cos(pa); s = Math.Sin(pa); t = c * z + s * y; y = c * y - s * z; z = t;
                c = Math.Cos(ya); s = Math.Sin(ya); t = c * x + s * z; z = c * z - s * x; x = t;
                return (x, y, z);
            }
            var here = slid ? (gpu.TweenPlace[r].X, gpu.TweenPlace[r].Y, gpu.TweenPlace[r].Z) : DrawnPlace(r);
            double baseY = here.Y - Low(model) + (slid ? gpu.TweenLift[r] : racerLift[r]);   // (the body's drop on its springs: off the point before the turn, as the card's)
            Vector3 World((double X, double Y, double Z) p) { var q = Turn((p.X, p.Y - racerBodyDrawn[r], p.Z)); return new((float)(here.X + q.X / 2), (float)(baseY + q.Y), (float)-(here.Z + q.Z / 2)); }
            foreach (var (tip, axis) in stacks)
            {
                // out of the top, blown back (-z); across it u, and v = d x u
                var al = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z);
                double dx = axis.X, dy = axis.Y, dz = axis.Z - 0.6 * al, dl = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                dx /= dl; dy /= dl; dz /= dl;
                double ux = dy, uy = -dx, ul = Math.Sqrt(ux * ux + uy * uy);
                if (ul < 1e-6) { ux = 1; uy = 0; ul = 1; }
                ux /= ul; uy /= ul;
                double vx = -dz * uy, vy = dz * ux, vz = dx * uy - dy * ux;
                if (!between || shape >= flameShapes.Count)
                    flameShapes.Add((FlameLength * k * (1 - FlameFlicker / 2 + flameDice.NextDouble() * FlameFlicker),
                        (flameDice.NextDouble() * 2 - 1) * FlameLean * k, (flameDice.NextDouble() * 2 - 1) * FlameLean * k, flameDice.NextDouble() * Math.Tau));
                var (len, lx, ly, twist) = flameShapes[shape++];
                if (shape == 1) flameFoot = (r, World(tip));          // the check's: the first flame's foot
                flameFeet.Add((r, Array.IndexOf(stacks, (tip, axis)), World(tip)));
                var rings = new Vector3[FlameRings.Length][];
                for (var i = 0; i < FlameRings.Length; i++)
                {
                    var (at, rr) = FlameRings[i];
                    double r0 = FlameRadius * (jeep ? k : RacingKit.StackR / 4) * rr, bend = at * at;   // as wide as its pipe (the flame was sized to a pipe of 4); the lean grows toward the tip
                    double cx0 = tip.X + dx * len * at + (ux * lx + vx * ly) * bend, cy0 = tip.Y + dy * len * at + (uy * lx + vy * ly) * bend, cz0 = tip.Z + dz * len * at + vz * ly * bend;
                    rings[i] = new Vector3[FlameSides];
                    for (var j = 0; j < FlameSides; j++)
                    {
                        var a = twist + j * Math.Tau / FlameSides;
                        double ca = Math.Cos(a) * r0, sa = Math.Sin(a) * r0;
                        rings[i][j] = World((cx0 + ux * ca + vx * sa, cy0 + uy * ca + vy * sa, cz0 + vz * sa));
                    }
                }
                for (var i = 0; i + 1 < FlameRings.Length; i++)
                    for (var j = 0; j < FlameSides; j++)
                    {
                        Vector3 a = rings[i][j], b = rings[i][(j + 1) % FlameSides], c = rings[i + 1][(j + 1) % FlameSides], d = rings[i + 1][j];
                        foreach (var p in new[] { a, b, c, a, c, d, a, c, b, a, d, c }) { v.Add(p); uv.Add(new Vector2(FlameBands[i], 1f)); }   // both ways round: seen from any side
                    }
            }
        }
        if (scrFlames is null)
        {
            scrFlames = new MeshInstance3D { MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://real3d/road.gdshader") }, CustomAabb = GpuWorld.Huge };
            real3d.AddWorldMesh(scrFlames);
        }
        if (v.Count == 0) { scrFlames.Visible = false; return; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        scrFlames.Mesh = mesh;
        scrFlames.Visible = true;
    }

    /// <summary>STUNTIN's FINISH FLAGS: from the player's last lap on, a pole just outside each edge of the road at the finish
    /// line (ScrRoad.StartLineSection) rises out of the ground (FlagRise frames) and a chequered flag at its top waves out away
    /// from the road, rippling more toward its free end. Drawn as the road is (road.gdshader colour words). The picture only.</summary>
    MeshInstance3D? scrFlags;
    int flagsSince = -1;
    const int FlagRise = 50, FlagCols = 6, FlagRows = 4;
    const double FlagPole = 260, FlagCell = 26, FlagOut = 20, FlagThick = 3;

    void FinishFlags()
    {
        var drive = play.State.ScrDrive;
        var road = play.State.Ground.Road?.Road;
        var up = drive is not null && road is not null && shownFace == ScrIsland.Face && !drive.Out
            && (drive.Lap >= ScrRoad.Laps || System.Environment.GetEnvironmentVariable("HUNTER_SCR_FLAGS") == "1");   // (HUNTER_SCR_FLAGS=1: up from the start, checks)
        if (!up) { flagsSince = -1; if (scrFlags is not null) scrFlags.Visible = false; return; }
        if (flagsSince < 0) flagsSince = play.State.BlankCount;
        var t = Math.Clamp((play.State.BlankCount - flagsSince) / (double)FlagRise, 0, 1);
        var rise = 1 - (1 - t) * (1 - t);                                      // fast, then easing in
        var s = road!.Sections; var i = road.StartLineSection;
        var a = s[i]; var b = s[(i + 1) % s.Count];
        double ax = a.RX - a.LX, az = a.RZ - a.LZ, al = Math.Sqrt(ax * ax + az * az); ax /= al; az /= al;   // across, left to right
        double fx = (b.LX + b.RX - a.LX - a.RX) / 2, fz = (b.LZ + b.RZ - a.LZ - a.RZ) / 2, fl = Math.Sqrt(fx * fx + fz * fz); fx /= fl; fz /= fl;   // along
        var v = new System.Collections.Generic.List<Vector3>();
        var uv = new System.Collections.Generic.List<Vector2>();
        static Vector3 P(double x, double y, double z) => new((float)x, (float)y, (float)-z);
        void Quad(Vector3 p, Vector3 q, Vector3 r, Vector3 w, int word)
        {
            foreach (var c in new[] { p, q, r, p, r, w, p, r, q, p, w, r }) { v.Add(c); uv.Add(new Vector2(word, 1f)); }   // both ways round
        }
        var n = play.State.BlankCount;
        foreach (var side in new[] { -1, 1 })
        {
            double bx = side < 0 ? a.LX - ax * FlagOut : a.RX + ax * FlagOut, bz = side < 0 ? a.LZ - az * FlagOut : a.RZ + az * FlagOut;
            var by = side < 0 ? a.LY : a.RY;
            var top = by + FlagPole * rise;
            // the pole: four sides
            (double X, double Z)[] ring = [(bx - FlagThick, bz - FlagThick), (bx + FlagThick, bz - FlagThick), (bx + FlagThick, bz + FlagThick), (bx - FlagThick, bz + FlagThick)];
            for (var k = 0; k < 4; k++)
            {
                var (x0, z0) = ring[k]; var (x1, z1) = ring[(k + 1) % 4];
                Quad(P(x0, by, z0), P(x1, by, z1), P(x1, top, z1), P(x0, top, z0), 0xAAA);
            }
            if (rise < 0.6) continue;                                          // the flag once the pole is most of the way up
            // the flag: out from the pole away from the road, rippling along the road
            (double X, double Y, double Z) At(int col, int row)
            {
                var ripple = Math.Sin(col * 0.9 - n * 0.2 + side) * col * 2.2;
                return (bx + side * ax * col * FlagCell + fx * ripple, top - row * FlagCell, bz + side * az * col * FlagCell + fz * ripple);
            }
            for (var c = 0; c < FlagCols; c++)
                for (var r = 0; r < FlagRows; r++)
                {
                    var p0 = At(c, r); var p1 = At(c + 1, r); var p2 = At(c + 1, r + 1); var p3 = At(c, r + 1);
                    Quad(P(p0.X, p0.Y, p0.Z), P(p1.X, p1.Y, p1.Z), P(p2.X, p2.Y, p2.Z), P(p3.X, p3.Y, p3.Z), (c + r & 1) == 0 ? 0xEEE : 0x111);
                }
        }
        if (scrFlags is null)
        {
            scrFlags = new MeshInstance3D { MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://real3d/road.gdshader") }, CustomAabb = GpuWorld.Huge };
            real3d!.AddWorldMesh(scrFlags);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        scrFlags.Mesh = mesh;
        scrFlags.Visible = true;
    }

    /// <summary>The chains still on their cars (CraneStep): the car, its first chain in chainRows and how many - placed again
    /// on the screen's frames between game steps (ChainsBetween), where the card draws the car then.</summary>
    readonly System.Collections.Generic.List<(Entity E, int Row, int Model, bool Jeep, double Rise, int First, int Count)> chainsOnCars = [];

    // the racers' drawn corners - those of their faces (a kit leaves the corners of the faces it takes off, unused: the jeep's
    // canvas top's stood over its cage), model units
    static (double X, double Y, double Z)[] Drawn(CardModels.Model m) =>
        [.. m.Faces.SelectMany(f => f.Edges).SelectMany(g => new[] { m.Edges[g].A, m.Edges[g].B }).Distinct()
            .Select(k => (m.Corners[k].X / (double)RacingKit.Fine, m.Corners[k].Y / (double)RacingKit.Fine, m.Corners[k].Z / (double)RacingKit.Fine))];

    /// <summary>The chains' four ends on the car as the card draws it (turned by its roll, pitch and heading, at its size,
    /// lifted as WheelCheck lifts it; between game steps at GpuWorld.Tween's place, lift and turn), each with its way off from
    /// the driver's eye: on the four corners of the cage's top (the front pair on the racer's front hooks - RacingKit.CraneFront,
    /// JeepKit.CraneFront: from the driver's eye about where the original's two chains are in its windscreen - the cage's top
    /// is out of the in-car view). hung: at that place and heading instead (ScrDrive.Chains, the car let go while out of view:
    /// its roll, pitch, lift and body drop still the car's own now).</summary>
    (double X, double Y, double Z, double Far)[] ChainEnds(Entity e, int row, int model, bool jeep, bool between, (double X, double Y, double Z, int Yaw)? hung = null)
    {
        var gpu = real3d!.Gpu;
        var k = jeep ? jeepCorners ??= Drawn(gpu.Store.Models[model]) : racerCorners ??= Drawn(gpu.Store.Models[model]);
        double maxY = k.Max(q => q.Y), minY = gpu.Store.Models[model].Corners.Min(q => q.Y) / (double)RacingKit.Fine;
        var roof = k.Where(q => q.Y >= maxY - 4).ToArray();
        double side = roof.Max(q => Math.Abs(q.X)), back = roof.Min(q => q.Z), front = roof.Max(q => q.Z);
        var sz = SizeOf(model);
        double Ang(int word) => (ushort)word / 65536.0 * Math.Tau;
        double ra = Ang(e.RollFine), pa = Ang(e.PitchFine), ya = Ang(e.HeadingFine);
        var slid = between && row < 16 && gpu.TweenPlace[row].W > 0.5f && hung is null;
        if (slid) (ra, pa, ya) = (gpu.TweenTurn[row].X / 256 * Math.Tau, gpu.TweenTurn[row].Y / 256 * Math.Tau, gpu.TweenTurn[row].Z / 256 * Math.Tau);
        if (hung is { } h) ya = Ang(h.Yaw);
        var at = hung is { } p0 ? (p0.X, p0.Y, p0.Z) : slid ? (gpu.TweenPlace[row].X, gpu.TweenPlace[row].Y, gpu.TweenPlace[row].Z) : DrawnPlace(row);
        double baseY = at.Y - minY * sz + (slid ? gpu.TweenLift[row] : racerLift[row]);   // (the body's drop on its springs: off each point before the turn, as the card's)
        double ex = jeep ? JeepHeadX : HeadX, ez = jeep ? JeepHeadZ : HeadZ;
        var on = new[] { (-side, maxY, front), (side, maxY, front), (-side, maxY, back), (side, maxY, back) };
        var hook = jeep ? JeepKit.CraneFront : RacingKit.CraneFront;
        on[0] = (-hook.X, hook.Y, hook.Z); on[1] = (hook.X, hook.Y, hook.Z);
        return [.. on.Select(p =>
        {
            double x = p.Item1 * sz, y = (p.Item2 - racerBodyDrawn[row]) * sz, z = p.Item3 * sz, c, s, t;
            c = Math.Cos(ra); s = Math.Sin(ra); t = c * x + s * y; y = c * y - s * x; x = t;
            c = Math.Cos(pa); s = Math.Sin(pa); t = c * z + s * y; y = c * y - s * z; z = t;
            c = Math.Cos(ya); s = Math.Sin(ya); t = c * x + s * z; z = c * z - s * x; x = t;
            var far = Math.Sqrt((p.Item1 - ex) * (p.Item1 - ex) + (p.Item3 - ez) * (p.Item3 - ez)) * sz / 2;
            return (at.X + x / 2, baseY + y, at.Z + z / 2, far);   // model x, z are doubled world units
        })];
    }

    /// <summary>The chains still on their cars, on a screen frame between game steps: each moved to where the card draws its
    /// car now and turned with it (its heading from GpuWorld.Tween). The let-go chains and their swing stay as the game step left them.</summary>
    void ChainsBetween()
    {
        if (chainsOnCars.Count == 0 || chainRows is null || scrChains is not { Visible: true }) return;
        foreach (var (e, row, model, jeep, rise, first, count) in chainsOnCars)
        {
            var ends = ChainEnds(e, row, model, jeep, between: true);
            var yaw = real3d!.Gpu.TweenPlace[row].W > 0.5f ? real3d.Gpu.TweenTurn[row].Z / 256 * Math.Tau : (ushort)e.HeadingFine / 65536.0 * Math.Tau;
            for (var k = 0; k < count; k++)
            {
                var (ax, top, az, far) = ends[k];
                var lift = 2 * far * Math.Tan(rise * 32 / 65536.0 * Math.Tau);
                chainRows.SetInstanceCustomData(first + k, new Color((float)ax, (float)(top + lift), (float)az, (float)yaw));
            }
        }
    }

    void CraneStep()
    {
        var st = play.State;
        var hung = new System.Collections.Generic.List<(ScrDrive Car, (double X, double Y, double Z, double Far)[] Ends, int Yaw, double Rise, (Entity E, int Row, int Model, bool Jeep) On)>();
        var gpu = real3d!.Gpu;
        chainsOnCars.Clear();
        (double X, double Y, double Z, double Far)[] Ends(Entity e, int row, int model, bool jeep) => ChainEnds(e, row, model, jeep, between: false);
        // a car's chains drawn only while the card draws the car (its in-view mark, +$1C): far off, out of the game's view, the
        // car is not drawn and the chains alone hung in the sky. On the car while it hangs; after the drop where it hung
        void Take(ScrDrive d)
        {
            if (d.Chains is not { } c || d.Entity is not { } e) { chainEnds.Remove(d); chainFeet.Remove(d); chainSwings.Remove(d); return; }
            var row = st.Entities.All.ToList().IndexOf(e);
            if (row < 0 || row >= racerLift.Length || gpu.RecordByte(row, 0x1C) == 0) return;
            var jeep = e.W(4) == ScrRace.Jeep;
            var model = jeep ? gpu.JeepRacerModel : gpu.RacerModel;
            if (model < 0) return;
            var blank = st.BlankCount;
            if (d.Hanging || !chainEnds.ContainsKey(d))
            {
                // held: on the car, taut - and each hook's speed across the ground (world units a second: 50 blanks), for the let-go;
                // let go while out of view (none taken yet): where the car hung
                var now = d.Hanging ? Ends(e, row, model, jeep) : ChainEnds(e, row, model, jeep, between: false, hung: (c.X, c.Y, c.Z, c.Yaw));
                var speed = new (double X, double Z)[now.Length];
                if (chainFeet.TryGetValue(d, out var f) && blank > f.Blank)
                    for (var i = 0; i < now.Length; i++) speed[i] = ((now[i].X - f.Was[i].X) * 50 / (blank - f.Blank), (now[i].Z - f.Was[i].Z) * 50 / (blank - f.Blank));
                else if (chainFeet.TryGetValue(d, out f)) speed = f.Speed;
                chainFeet[d] = ([.. now.Select(q => (q.X, q.Z))], blank, speed);
                chainEnds[d] = (now, d.Hanging ? e.HeadingFine : c.Yaw);
                chainSwings.Remove(d);
            }
            else if (!chainSwings.ContainsKey(d) && chainFeet.TryGetValue(d, out var feet))
                // let go: each chain free at its foot, moving as its hook was - all of it, less toward the top (it was taut)
                chainSwings[d] = [.. feet.Speed.Select(s => new ChainSwing(s.X, s.Z, blank))];
            hung.Add((d, chainEnds[d].Ends, chainEnds[d].Yaw, c.Rise, (e, row, model, jeep)));
            if (wheelCheck && d == st.ScrDrive && real3d!.Free is { } cam)   // the front pair from the eye: degrees to the side, degrees up
            {
                var h = (ushort)e.HeadingFine / 65536.0 * Math.Tau;
                Check($"CHAINCHECK {st.BlankCount} hanging {d.Hanging} rise {c.Rise:0.0} front pair " + string.Join(' ', chainEnds[d].Ends.Take(2).Select(q =>
                {
                    double dx = q.X - cam.Eye.X, dz = q.Z - cam.Eye.Z, across = dx * Math.Cos(h) - dz * Math.Sin(h), ahead = dx * Math.Sin(h) + dz * Math.Cos(h);
                    var away = Math.Sqrt(across * across + ahead * ahead);
                    return $"[side {Math.Atan2(across, ahead) * 360 / Math.Tau:0.0} up {Math.Atan2((q.Y - cam.Eye.Y) / 2, ahead) * 360 / Math.Tau:0.0} ahead {ahead:0.0} link {2 * Math.Atan2(5 * ChainPixel, away) * 360 / Math.Tau:0.00} wide {2 * Math.Atan2(6 * ChainPixel, away) * 360 / Math.Tau:0.00} tall]";
                })));
            }
        }
        if (st.ScrDrive is { } me) Take(me);
        foreach (var ai in st.ScrAi.Values) Take(ai.Drive);
        if (hung.Count == 0) { if (scrChains is not null) scrChains.Visible = false; return; }
        if (scrChains is null)
        {
            chainRows = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = ChainMesh(), InstanceCount = ChainMost };
            for (var i = 0; i < ChainMost; i++) chainRows.SetInstanceTransform(i, Transform3D.Identity);
            scrChains = new MultiMeshInstance3D { Multimesh = chainRows, MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://real3d/chain.gdshader") }, CustomAabb = GpuWorld.Huge };
            real3d!.AddWorldMesh(scrChains);
        }
        // each chain: its foot's place (the lift: the original's rows - 32 of its angle units a row - seen from the driver's eye
        // at this chain's way off; height units, two to a world unit across in the picture) and the car's heading
        var shown = 0;
        Array.Clear(chainSway);
        foreach (var (d, ends, yaw, rise, on) in hung)
        {
            chainSwings.TryGetValue(d, out var swings);
            if (d.Hanging && on.Row < 16) chainsOnCars.Add((on.E, on.Row, on.Model, on.Jeep, rise, shown, Math.Min(ends.Length, ChainMost - shown)));
            for (var k = 0; k < ends.Length && shown < ChainMost; k++)
            {
                var (ax, top, az, far) = ends[k];
                var lift = 2 * far * Math.Tan(rise * 32 / 65536.0 * Math.Tau);
                if (swings is not null)                              // let go: swinging - its nodes' way off the straight line, to the card
                {
                    swings[k].Step(st.BlankCount);
                    for (var i = 0; i < ChainNodes; i++) { chainSway[(shown * ChainNodes + i) * 2] = (float)swings[k].Ux[i]; chainSway[(shown * ChainNodes + i) * 2 + 1] = (float)swings[k].Uz[i]; }
                }
                chainRows!.SetInstanceCustomData(shown++, new Color((float)ax, (float)(top + lift), (float)az, (float)((ushort)yaw / 65536.0 * Math.Tau)));
            }
            if (wheelCheck && d == st.ScrDrive && swings is not null)
                Check($"CHAINSWING {st.BlankCount} front left's foot {swings[0].Ux[0]:0.00} {swings[0].Uz[0]:0.00} a third up {swings[0].Ux[ChainNodes / 3]:0.00} {swings[0].Uz[ChainNodes / 3]:0.00} | front right's foot {swings[1].Ux[0]:0.00} {swings[1].Uz[0]:0.00}");
        }
        var swayBytes = new byte[chainSway.Length * 4];
        Buffer.BlockCopy(chainSway, 0, swayBytes, 0, swayBytes.Length);
        var swayImage = Image.CreateFromData(ChainNodes, ChainMost, false, Image.Format.Rgf, swayBytes);
        if (chainSwayTex is null) { chainSwayTex = ImageTexture.CreateFromImage(swayImage); ((ShaderMaterial)scrChains.MaterialOverride).SetShaderParameter("sway_tex", chainSwayTex); }
        else chainSwayTex.Update(swayImage);
        chainRows!.VisibleInstanceCount = shown;
        scrChains.Visible = shown > 0;
    }

    /// <summary>One crane chain standing at the origin, heading 0 (chain.gdshader turns and places it): world units x, height,
    /// -z as the road's mesh, UV = the colour word and the light. The links are the original's ring - 10 of its pixels wide
    /// and 12 rows tall, its rim 2 (rows of 6 and 8 pixels, the two sides, 8 and 6) - one every ChainPitch rows, flat across
    /// the car and along it in turn; past ChainRings of them a plain bar up to ChainUp, in pieces a swing node tall as far
    /// as the swing reaches.</summary>
    static ArrayMesh ChainMesh()
    {
        var v = new System.Collections.Generic.List<Vector3>();
        var uv = new System.Collections.Generic.List<Vector2>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int word)
        {
            v.Add(a); v.Add(b); v.Add(c); v.Add(a); v.Add(c); v.Add(d);
            for (var i = 0; i < 6; i++) uv.Add(new Vector2(word, 1f));
        }
        // a bar of a link, in the original's pixels (ChainPixel world units across, twice that in height units): w0..w1 across
        // the link's wide way (ux, uz), rows y0..y1 up from b, a pixel either side of its plane; the right pixel of each
        // face light, as each bar of the original's picture
        void Bar(double b, double ux, double uz, double w0, double w1, double y0, double y1)
        {
            double tx = -uz, tz = ux;
            Vector3 V(double w, double t, double y) => new((float)((ux * w + tx * t) * ChainPixel), (float)(b + y * 2 * ChainPixel), (float)-((uz * w + tz * t) * ChainPixel));
            var wm = Math.Max(w0, w1 - 1);
            foreach (var t in new[] { -1.0, 1.0 })                           // its two faces
            {
                if (wm > w0) Quad(V(w0, t, y0), V(wm, t, y0), V(wm, t, y1), V(w0, t, y1), ChainDark);
                Quad(V(wm, t, y0), V(w1, t, y0), V(w1, t, y1), V(wm, t, y1), ChainLight);
            }
            foreach (var w in new[] { w0, w1 })                              // its two edges (all of an edge-on link that shows)
            {
                Quad(V(w, -1, y0), V(w, 0, y0), V(w, 0, y1), V(w, -1, y1), ChainDark);
                Quad(V(w, 0, y0), V(w, 1, y0), V(w, 1, y1), V(w, 0, y1), ChainLight);
            }
            Quad(V(w0, -1, y1), V(w1, -1, y1), V(w1, 1, y1), V(w0, 1, y1), ChainLight);
            Quad(V(w0, -1, y0), V(w1, -1, y0), V(w1, 1, y0), V(w0, 1, y0), ChainDark);
        }
        double at = 0;
        for (var n = 0; n < ChainRings; n++, at += ChainPitch * 2 * ChainPixel)
        {
            double ux = n % 2 == 0 ? 1 : 0, uz = n % 2 == 0 ? 0 : -1;       // the link's wide way: across the car, along it
            Bar(at, ux, uz, -3, 3, 0, 1); Bar(at, ux, uz, -4, 4, 1, 2);
            Bar(at, ux, uz, -5, -3, 2, 10); Bar(at, ux, uz, 3, 5, 2, 10);
            Bar(at, ux, uz, -4, 4, 10, 11); Bar(at, ux, uz, -3, 3, 11, 12);
        }
        // the bar: a piece a swing node (chain.gdshader sways each vertex by the nodes round its height: ChainNodeGap world
        // units, twice that in height units) up to the still top of the swing, then one piece on up to ChainUp
        const double NodeRise = 2 * ChainNodeGap, SwingTop = ChainNodes * NodeRise;
        for (var b = at; b < ChainUp; )
        {
            var t = b < SwingTop ? Math.Min((Math.Floor(b / NodeRise) + 1) * NodeRise, SwingTop) : ChainUp;
            Bar(b, 1, 0, -1, 1, 0, (t - b) / (2 * ChainPixel));
            b = t;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>The corners of the model the card draws for his car, full units: the Stuntin' racer's (stored RacingKit.Fine
    /// times its size), else Hunter's car ($13) from the objfile (the scale shift applied).</summary>
    (double X, double Y, double Z)[] CarCorners()
    {
        if (real3d?.Gpu.RacerModel is int racer && racer >= 0)
            return [.. real3d.Gpu.Store.Models[racer].Corners.Select(q => (q.X / (double)RacingKit.Fine * RacingKit.Size, q.Y / (double)RacingKit.Fine * RacingKit.Size, q.Z / (double)RacingKit.Fine * RacingKit.Size))];
        var m = data.Models;
        var o = m.Offsets[CarInside.Car];
        var shift = m.Buf[o + 0x11];
        var n = m.U(o + 0x12);
        var c = new (double, double, double)[n];
        for (var i = 0; i < n; i++)
            c[i] = ((sbyte)m.Buf[o + 0x15 + 4 * i] * (1 << shift), (sbyte)m.Buf[o + 0x16 + 4 * i] * (1 << shift), (sbyte)m.Buf[o + 0x17 + 4 * i] * (1 << shift));
        return c;
    }

    /// <summary>STUNTIN': the card's free camera a few car lengths behind his car and above it, turned with the car's heading
    /// (eased round, the short way), looking along the road at a point ahead; never under the road or the land where it
    /// stands. The car's place as the card draws it (the in-between upload), so the camera and the car move together.</summary>
    void ChaseStep(Entity me)
    {
        var want = -me.UW(0x7E) / 65536f * Mathf.Tau;               // the facing is (-sin, cos), as Shots / the missile ride
        if (!chasing) chaseTurn = want;
        chasing = true;
        chaseTurn = Mathf.Wrap(chaseTurn + Mathf.Wrap(want - chaseTurn, -Mathf.Pi, Mathf.Pi) * FollowEase, -Mathf.Pi, Mathf.Pi);
        var (x, y, z) = real3d!.Gpu.ExactPlaceOf(0);                 // as the card was just given it (Real3DFrame, after the upload), unrounded
        var (back, lift, side) = behindCam ? (260.0, 30.0, 0.0) : cornerCam ? (CornerBack, CornerLift, CornerSide) : (ChaseBack, ChaseLift, 0.0);
        double ex = x + Math.Sin(chaseTurn) * back + Math.Cos(chaseTurn) * side, ez = z - Math.Cos(chaseTurn) * back + Math.Sin(chaseTurn) * side;
        var under = play.State.Ground.Surface((ushort)Math.Clamp((int)ex, 0, 65535), (ushort)Math.Clamp((int)ez, 0, 65535), short.MaxValue);
        var ey = Math.Max(y + lift, under + 60);
        var ahead = cornerCam ? CornerAhead : ChaseAhead;
        double ax = x - Math.Sin(chaseTurn) * ahead, az = z + Math.Cos(chaseTurn) * ahead, ay = y + ChaseAim;
        double dx = ax - ex, dz = az - ez;
        real3d.Free = new FreeCamera((ex, ey, ez), (float)Math.Atan2(-dx, dz), (float)Math.Atan((ey - ay) / 2 / Math.Max(Math.Sqrt(dx * dx + dz * dz), 1)));
        real3d.Gpu.NearCamera = (ex, ez, ChaseClear);
        real3d.Gpu.HideSelf = false;
        real3d.Gpu.HideDriver = false;
        real3d.Gpu.HideOwnGlass = false;
        real3d.Roll = 0;
        real3d.NearScale = 1;
        ScrDrive.Listener = (ex, ez, Math.Atan2(-dx, dz));                 // the cars heard from here
    }
    public int WormRow = -1;
    /// <summary>PLANET's worm in the picture (WithWorm): the body is drawn while its head is shallower than DrawDepth; its sign
    /// shows while its head is shallower than SignDepth, a swell every SignEvery points of its path, each older one SignFade
    /// lower; how deep its victim sinks by the time the mouth reaches the surface (world height units).</summary>
    const int DrawDepth = 600, SignDepth = 650, SignEvery = 8, SignFade = 4, VictimSink = 140;
    /// <summary>After the swallow: how much further the victim goes down each pass, into the mouth as it backs down, and how
    /// many passes the picture keeps him gone (the player's record stays until the game's own end - Planet.WormPass).</summary>
    const int SwallowSink = 8, SwallowPasses = 200;
    (int Row, float Depth) sinking = (-1, 0);
    /// <summary>The worm's victim as it was when the mouth reached him (row, place); row -1: none.</summary>
    (int Row, int X, int Z) swallowed = (-1, 0, 0);

    /// <summary>The worm has just swallowed this record (still where the mouth took him): the picture keeps him under the sand.</summary>
    bool Swallowed(byte[] rec) =>
        swallowed.Row >= 0 && play.State.Planet is { } pl && (pl.Worm ?? pl.Departing) is { SinceMeal: < SwallowPasses }
        && Math.Abs((rec[0x4A] << 8 | rec[0x4B]) - swallowed.X) <= Sandworm.Reach && Math.Abs((rec[0x4E] << 8 | rec[0x4F]) - swallowed.Z) <= Sandworm.Reach;

    /// <summary>PLANET: the sand zone's worm, drawn where the rules' worm really is - its head at its place and depth (Sandworm.X, Z, Depth), its body a chain of segments laid
    /// along the path its head really took (Sandworm.Trail), each segment's own record; nothing here keeps time of its own:
    ///   its SIGN while it is near the surface and not rising - swells of sand along its path, the newest over its head with
    ///     dust flying while it moves, the older ones lower;
    ///   while it RISES under its prey, and while it goes back down after - the sand giving way over its head (the funnel,
    ///     open as far as the head has come up), and its target sinking into it (GpuWorld.SinkInto) as the head nears the sand;
    ///   its BODY whenever any of it could be in sight - mostly only the mouth and teeth break the surface, and the back where
    ///     its path crests.
    /// Each record has its ground word far below, so the card adds no lift and it stands exactly at its height word.</summary>
    System.Collections.Generic.List<byte[]> storedNow = [];      // the map's stored things as Play.StoredLooks last gave them
    System.Collections.Generic.List<byte[]>? WithWorm(System.Collections.Generic.List<byte[]>? stored)
    {
        WormRow = -1;
        var planet = play.State.Planet;
        if (planet is null || real3d is not { Gpu.WormModel: >= 0 } r3) return stored;
        if (stored is not null) storedNow = stored;                  // (null: none changed since the last picture - the same ones again)
        var list = new System.Collections.Generic.List<byte[]>(storedNow);
        byte[] Rec(int model, int x, int z, int depth, byte heading, int pitch = 0, bool moving = false)
        {
            var b = new byte[0xA0];
            void W(int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
            var g = play.State.Ground.Height((ushort)x, (ushort)z);
            b[0] = 1;
            W(4, 0x30);                                                 // a kind of $30 and up: it stands level
            b[0x25] = (byte)model;
            W(0x4A, x); W(0x4C, g - depth); W(0x4E, z);
            W(0x74, g - depth - 4000);                                  // the ground far below: no lift, it stands at +$4C
            W(0x72, 1024);                                              // its reach: seen while any of it is in view
            W(0x3E, moving ? 1 : 0);                                    // dust flies while it moves
            b[0x7E] = heading;
            b[0x7C] = (byte)pitch;                                      // nose down is positive
            return b;
        }
        foreach (var (kx, kz) in planet.Knockers)                       // Refinery: the knockers planted in the sand, each bobbing as it thumps
            list.Add(Rec(r3.Gpu.OwnModel + Hunter.Rules.ExtraKinds.KnockerIndex, kx, kz, -DuneModels.KnockerHeight / 2 + (int)(Engine.GetFramesDrawn() / 6 % 2) * 8, 0));
        sinking = (-1, 0);
        foreach (var w in new[] { planet.Worm, planet.Departing })
            if (w is not null) Draw(w);
        r3.Gpu.SinkInto(sinking.Row, sinking.Depth);
        return list;

        void Draw(Sandworm w)
        {
            // the head's path in the picture's units (x and z twice the world's, y up from the sand): the head, then back along it
            var path = new System.Collections.Generic.List<(double X, double Y, double Z)> { (2.0 * w.X, -w.Depth, 2.0 * w.Z) };
            for (var k = w.Trail.Count - 1; k >= 0; k--)
            {
                var p = (2.0 * w.Trail[k].X, -(double)w.Trail[k].Depth, 2.0 * w.Trail[k].Z);
                if (p != path[^1]) path.Add(p);
            }
            if (w.Depth < DrawDepth) Body(w, path);
            var near = w.Depth < Sandworm.ShallowDepth;                 // the sand giving way over its head
            if (near && (w.Rising || w.SinceMeal < 200))
            {
                var open = 1 - Math.Max(0, w.Depth) / (double)Sandworm.ShallowDepth;
                list.Add(Rec(r3.Gpu.WormFunnelModel, w.X, w.Z, (int)Math.Round(40 * (1 - open)), (byte)(open * 200), 0, true));
                if (w.Rising && w.Target >= 0 && w.Target < play.State.Entities.Count && play.State.Entities.All[w.Target] is { } v && v.B[0] != 0
                    && Math.Max(Math.Abs(v.UW(0x4A) - w.X), Math.Abs(v.UW(0x4E) - w.Z)) <= Sandworm.Reach)
                {
                    sinking = (w.Target, (float)(VictimSink * open));
                    swallowed = (w.Target, v.UW(0x4A), v.UW(0x4E));
                }
            }
            // swallowed: on down into the mouth as it backs away - not back up at full height until the game's end takes him
            if (!w.Rising && w.SinceMeal < SwallowPasses && swallowed.Row >= 0 && swallowed.Row < play.State.Entities.Count
                && play.State.Entities.All[swallowed.Row] is { } sv && sv.B[0] != 0 && Swallowed(sv.B))
                sinking = (swallowed.Row, VictimSink + SwallowSink * (w.SinceMeal + 1f));
            if (!w.Rising && !w.Gone && w.Depth < SignDepth && w.SinceMeal > 200) Sign(w, path);
        }

        // a point along the path, d model units back from the head; past its end, on the way its last piece goes (or straight down)
        (double X, double Y, double Z) Along(System.Collections.Generic.List<(double X, double Y, double Z)> path, double d)
        {
            for (var k = 0; k + 1 < path.Count; k++)
            {
                var (a, b) = (path[k], path[k + 1]);
                var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y) + (b.Z - a.Z) * (b.Z - a.Z));
                if (d <= len) { var t = d / len; return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t); }
                d -= len;
            }
            var end = path[^1];
            var dir = path.Count > 1 ? Unit(path[^2], end) : (0.0, -1.0, 0.0);
            return (end.X + dir.Item1 * d, end.Y + dir.Item2 * d, end.Z + dir.Item3 * d);
        }
        static (double, double, double) Unit((double X, double Y, double Z) from, (double X, double Y, double Z) to)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y, dz = to.Z - from.Z, l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return l == 0 ? (0, -1, 0) : (dx / l, dy / l, dz / l);
        }
        // a record standing at rear and pointing at front (both in the picture's units): its heading and its pitch from upright
        byte[] Piece(int model, (double X, double Y, double Z) rear, (double X, double Y, double Z) front)
        {
            double dx = front.X - rear.X, dy = front.Y - rear.Y, dz = front.Z - rear.Z, flat = Math.Sqrt(dx * dx + dz * dz);
            var heading = flat < 1e-6 ? (byte)0 : (byte)((int)Math.Round(Math.Atan2(dx, dz) * 128 / Math.PI) & 0xFF);
            var pitch = (int)Math.Round(Math.Atan2(flat, dy) * 128 / Math.PI) & 0xFF;
            return Rec(model, (int)Math.Round(rear.X / 2), (int)Math.Round(rear.Z / 2), -(int)Math.Round(rear.Y), heading, pitch);
        }
        // the head with its mouth at the head's point, then each segment a spacing further back along the path
        void Body(Sandworm w, System.Collections.Generic.List<(double X, double Y, double Z)> path)
        {
            WormRow = GpuWorld.LiveRows + list.Count;
            list.Add(Piece(r3.Gpu.WormModel, Along(path, DuneModels.WormNeck), path[0]));
            for (var k = 1; k <= DuneModels.WormSegments; k++)
            {
                double front = DuneModels.WormNeck + (k - 1) * DuneModels.WormSpacing, rear = front + DuneModels.WormSpacing;
                var r = Along(path, rear);
                if (r.Y < -2 * DuneModels.WormRadius && Along(path, front).Y < -2 * DuneModels.WormRadius) continue;   // deep under: unseen
                list.Add(Piece(r3.Gpu.WormSegmentModel, r, Along(path, front)));
            }
        }
        // its sign: swells along where its head went, the newest over the head (its dust flying while it moves), older ones lower
        void Sign(Sandworm w, System.Collections.Generic.List<(double X, double Y, double Z)> path)
        {
            var sink = (int)(30.0 * Math.Max(0, w.Depth - Sandworm.ShallowDepth) / (SignDepth - Sandworm.ShallowDepth));
            for (int k = SignEvery, n = 1; k < path.Count && n < 6; k += SignEvery, n++)
            {
                var (p, q) = (path[k], path[k - SignEvery]);
                list.Add(Rec(r3.Gpu.WormSignModel, (int)Math.Round(p.X / 2), (int)Math.Round(p.Z / 2), sink + SignFade * n,
                    (byte)((int)Math.Round(Math.Atan2(q.X - p.X, q.Z - p.Z) * 128 / Math.PI) & 0xFF)));
            }
            var ahead = path.Count > 1 ? (byte)((int)Math.Round(Math.Atan2(path[0].X - path[1].X, path[0].Z - path[1].Z) * 128 / Math.PI) & 0xFF) : (byte)0;
            list.Add(Rec(r3.Gpu.WormSignModel, w.X, w.Z, sink, ahead, 0, w.Moved));
        }
    }                                                   // PLANET: the face the card's ground is (0 the played world)

    /// <summary>Recording only (HUNTER_SHOWCASE, with renderer = 3d): the demo as a showcase that moves on a step
    /// each time the player gets in or out of something (his record's type changes): 0 the original flat
    /// picture, 1 the 3D view, 2 the 3D view held (3 s), 3 the camera
    /// circling (a step also comes after 3 s with no change, so a quiet stretch still moves on). Prints each step with its frame (HUNTER_SOUND_LOG's clock), so the clip can start at play.</summary>
    readonly bool showcase = System.Environment.GetEnvironmentVariable("HUNTER_SHOWCASE") is not null;
    int showStep = -1, showType, showAt;
    Shots? shots;                                                              // step 3's cinematic shots (Shots.cs)

    /// <summary>Recording only (HUNTER_SLOWMO "from:to:factor", capture frames): from..to the game advances factor times
    /// slower - one blank and its pass every factor-th frame, the frames between draw real in-between pictures
    /// (Play.SubBlank), so the rules run the same passes in the same order. Audio.Frame is the capture frame; the sound
    /// log gets "0 slowmo from to factor" for make_video's tape slowing.</summary>
    readonly (int From, int To, int Factor) slowmo = System.Environment.GetEnvironmentVariable("HUNTER_SLOWMO") is { } sm
        && sm.Split(':') is [var sa, var sb, var sc] && int.TryParse(sa, out var sFrom) && int.TryParse(sb, out var sTo) && int.TryParse(sc, out var sFac) && sFac > 1
        ? (sFrom, sTo, sFac) : (0, 0, 1);

    /// <summary>True on a slow-motion frame that only draws; sets the picture's share of the blank.</summary>
    bool SlowmoHold()
    {
        var n = Audio.Frame - slowmo.From;
        var sub = n >= 0 && Audio.Frame < slowmo.To ? n % slowmo.Factor : 0;
        play.SubBlank = (double)sub / slowmo.Factor;
        return sub > 0;
    }

    /// <summary>Recording only (HUNTER_MISSILE_RIDE=n, run_game --missile-ride n): the nth shot fired - bazooka shell $53,
    /// SAM $57 or ASM $58, anyone's, counted as each appears - the 3D view rides behind it, looking where it flies; when it
    /// goes off (the record becomes $61 / $62, kind record +$08) the view is the game's again. The view only.
    /// In the demo the 6th is the SAM that chases the helicopter (fired at pass 5914).</summary>
    readonly int missileRide = int.TryParse(System.Environment.GetEnvironmentVariable("HUNTER_MISSILE_RIDE"), out var mr) ? mr : 0;
    readonly System.Collections.Generic.HashSet<int> shotSlots = [];
    int shotsFired, rideSlot = -1, rideHoldUntil;
    float rideTurn;
    double rideBack;
    (ushort X, short Y, ushort Z) rideAt;

    /// <summary>Recording only (HUNTER_CINEMA "chase:300,flyby:300,...", set by run_game --cinema): the promo films
    /// its own clip - 3D from the first frame (no flat or curtain steps), the listed shots for their frames each,
    /// the panel and message line hidden so the 3D view fills the whole 320x200 picture. HUNTER_SHOWCASE untouched.</summary>
    readonly string? cinema = System.Environment.GetEnvironmentVariable("HUNTER_CINEMA");
    (Shots.Kind Kind, int Frames)[] cinemaShots = [];
    int cinemaAt = -1, cinemaIdx;

    /// <summary>HUNTER_CHECK_FEED: prove frame by frame that the card's uploaded player record is the in-between
    /// one (the card-mode stutter, fixed in 9f4bb89): on every in-between frame, place the player's uploaded
    /// record and compare with the camera the on-screen picture was drawn from; 600 frames checked with 0
    /// mismatches prints CHECKFEED PASS, any mismatch prints CHECKFEED FAIL with the first frame.</summary>
    readonly bool checkFeed = System.Environment.GetEnvironmentVariable("HUNTER_CHECK_FEED") is not null;
    int feedFrames, feedBad, feedFirstBad = -1;
    string feedFirstLine = "";

    void ShowcaseStep()
    {
        var type = PlayerType;
        if (showStep < 0) { showStep = 0; showType = type; showAt = Audio.Frame; GD.Print($"HUNTER: showcase play from frame {Audio.Frame}"); }
        else if (showStep < 3 && (type != showType || Audio.Frame - showAt > 50 * 3))   // or 3 s with no change
        {
            showType = type;
            showAt = Audio.Frame;
            showStep++;
            GD.Print($"HUNTER: showcase step {showStep} at frame {Audio.Frame}");
        }
        if (showStep >= 3 && real3d!.Gpu is { Ready: true })
        {
            // the cinematic shots replace the circling: the free camera set each frame from the player's uploaded place
            shots ??= new Shots();
            var (sx, sy, sz) = real3d.Gpu.PlayerPlace;
            real3d.Free = play.State.InsideView ? null                                  // indoors the room is drawn for the game's own camera only (the shell pushed back as a backdrop)
                : shots.Next(sx, sy, sz, play.State.Entities.All[0].B[0x7E], play.State.Ground);
        }
    }

    /// <summary>HUNTER_MISSILE_RIDE: counts the shots as they appear on the card's upload; while the chosen one flies the
    /// free camera rides behind it, from its uploaded place; otherwise (or indoors) the game's.</summary>
    void MissileRideStep()
    {
        var gpu = real3d!.Gpu;
        if (!gpu.Ready) return;
        bool Flying(int i) => gpu.RecordByte(i, 0) != 0 && gpu.RecordByte(i, 4) == 0 && gpu.RecordByte(i, 5) is 0x53 or 0x57 or 0x58;
        for (var i = 0; i < play.State.Entities.Count; i++)
            if (!Flying(i))
            {
                shotSlots.Remove(i);
                if (i != rideSlot) continue;
                rideSlot = -1;
                rideHoldUntil = Audio.Frame + 150;                              // the camera stays on the hit for 3 s
                GD.Print($"HUNTER: missile ride: shot went off at frame {Audio.Frame}");
            }
            else if (shotSlots.Add(i) && ++shotsFired == missileRide)
            {
                rideSlot = i;
                rideTurn = -gpu.RecordByte(i, 0x7E) * Mathf.Tau / 256;
                GD.Print($"HUNTER: missile ride on shot {shotsFired} (slot {i}) at frame {Audio.Frame}");
            }
        var held = rideSlot < 0 && Audio.Frame < rideHoldUntil;              // the 3 s on the hit: pulling back from where it went off
        if ((rideSlot < 0 && !held) || play.State.InsideView) { real3d.Free = null; return; }
        if (!held)
        {
            rideAt = gpu.PlaceOf(rideSlot);
            var target = -gpu.RecordByte(rideSlot, 0x7E) * Mathf.Tau / 256; // its facing, as Shots (the facing is (-sin, cos))
            rideTurn += Mathf.Wrap(target - rideTurn, -Mathf.Pi, Mathf.Pi) * 0.2f;   // eased: the heading turns in 1/256 steps
            rideBack = 160;
        }
        else rideBack += (700 - rideBack) * 0.08;                           // back far enough to see the whole blast
        var (x, y, z) = rideAt;
        var turn = rideTurn;
        var ground = play.State.Ground;
        double ex = x + Math.Sin(turn) * rideBack, ez = z - Math.Cos(turn) * rideBack;   // behind it
        var ey = Math.Max(y + 40, ground.Height((ushort)(int)ex, (ushort)(int)ez) + 30);   // a little above, never under the land
        double dx = x - Math.Sin(turn) * 800 - ex, dz = z + Math.Cos(turn) * 800 - ez;   // aimed at a point far ahead of it, level with it
        real3d.Free = new FreeCamera((ex, ey, ez), (float)Math.Atan2(-dx, dz), (float)Math.Atan((ey - y) / 2 / Math.Max(Math.Sqrt(dx * dx + dz * dz), 1)));
    }

    /// <summary>HUNTER_CINEMA's own timing: a cut at the start, then the next listed shot when its frames are up
    /// (the last one keeps playing); the free camera itself as the showcase's step 3 above.</summary>
    void CinemaStep()
    {
        if (cinemaAt < 0)
        {
            var parts = cinema!.Split(',');
            cinemaShots = new (Shots.Kind Kind, int Frames)[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                var kv = parts[i].Split(':');                                 // kind:frames
                System.Enum.TryParse(kv[0], true, out Shots.Kind kind);
                cinemaShots[i] = (kind, int.Parse(kv[1]));
            }
            real3d!.Viewport.Size = new Vector2I(Real3DView.Across(gpuScaleX), (Play.PanelTop + Rules.Panel.Rows) * gpuScale);   // the panel's 60 rows join the view: the whole picture
            shots ??= new Shots();
            shots.Cut(cinemaShots[0].Kind);
            cinemaAt = Audio.Frame;
            GD.Print($"HUNTER: cinema {cinema} from frame {Audio.Frame}");
        }
        else if (cinemaIdx < cinemaShots.Length && Audio.Frame - cinemaAt >= cinemaShots[cinemaIdx].Frames)
        {
            cinemaAt = Audio.Frame;
            cinemaIdx++;
            if (cinemaIdx < cinemaShots.Length)
            {
                shots!.Cut(cinemaShots[cinemaIdx].Kind);
                GD.Print($"HUNTER: cinema shot {cinemaIdx + 1} {cinemaShots[cinemaIdx].Kind} at frame {Audio.Frame}");
            }
        }
        if (real3d!.Gpu is { Ready: true })
        {
            shots ??= new Shots();
            var (sx, sy, sz) = real3d.Gpu.PlayerPlace;
            real3d.Free = play.State.InsideView ? null : shots.Next(sx, sy, sz, play.State.Entities.All[0].B[0x7E], play.State.Ground);
        }
        if (play.Pilot is Bot { Brain: Hunt actor })                         // the film's cut list: what the bot does, by frame (cinema.py cuts on it)
        {
            var kills = 0;
            foreach (var k in play.State.Kills) kills += k;
            var now = $"{actor.Doing} | ${PlayerType & 0xFF:X2}";
            if (now != filmDoing) { filmDoing = now; GD.Print($"HUNTER: film frame {Audio.Frame}: {now}"); }
            if (kills != filmKills) { if (filmKills >= 0) GD.Print($"HUNTER: film frame {Audio.Frame}: destroyed"); filmKills = kills; }
        }
    }
    string? filmDoing;
    bool filmScreen;
    int filmKills = -1;

    /// <summary>GPU SCALE: the chosen 1 / 2 / 4 (square, drawn at that and stretched), or AUTO - the screen's own pixels
    /// (Display's layout): Y the window's whole scale (game rows to screen rows), X the picture's width over 320 - wider in
    /// the TV looks, whose game pixels are 16/15 as wide as tall - so a drawn pixel is a screen pixel both ways and nothing
    /// is stretched after (at Y alone the view was drawn 7 wide and stretched to 7.47 at 1440 rows); 1 before the window
    /// is laid out.</summary>
    // test only (HUNTER_VIEW_SCALE=n): the 3D view drawn at n viewport pixels a game pixel whatever the window - a still
    // larger than the screen, saved by the live tool's shot3d
    static readonly int ViewScaleForced = int.TryParse(System.Environment.GetEnvironmentVariable("HUNTER_VIEW_SCALE"), out var vsf) ? vsf : 0;

    static (float X, int Y) WantedScale()
    {
        if (ViewScaleForced > 0) return (ViewScaleForced, ViewScaleForced);
        if (Settings.GpuScale > 0) return (Settings.GpuScale, Settings.GpuScale);
        var (w, h) = (Display.I.Picture.W, Display.I.Picture.H);
        if (h <= 0 || w <= 0) return (1, 1);
        var y = System.Math.Max(1, h / Display.FrameRows(Display.I.Look));
        return (w / 320f, y);
    }

    /// <summary>The 3D view follows GPU SCALE as it changes (the menu, the window's size, F10's look); not while a
    /// cinema run holds its own size.</summary>
    void FollowScale()
    {
        var aa = Settings.AntiAlias switch { 2 => Viewport.Msaa.Msaa2X, 4 => Viewport.Msaa.Msaa4X, 8 => Viewport.Msaa.Msaa8X, _ => Viewport.Msaa.Disabled };
        if (real3d!.Viewport.Msaa3D != aa) { real3d.Viewport.Msaa3D = aa; GD.Print($"3D VIEW: anti-aliasing {aa}"); }   // ANTI-ALIASING, at once
        var want = WantedScale();
        if (want == (gpuScaleX, gpuScale) || cinema is not null) return;
        (gpuScaleX, gpuScale) = want;
        real3d!.Rescale(want.X, want.Y);
        real3dSprite!.Scale = new Vector2(1f / want.X, 1f / want.Y);
    }

    /// <summary>The game's own frames for the card's moving effects (the living sea, the explosion pieces): one for each
    /// blank the game counts ($1A4 BlankCount, $C6FE) - none while paused or a screen is up. A new game's reset of the
    /// count carries on from here, never a jump back.</summary>
    /// <summary>The star model a shell, missile or blast of this type shows (its own, or what it ends as: kind +$08, then the model
    /// byte +5) - 0 when it is none of the blasts' (Fireball.First .. Last). For the small stars where a wreck's panels break.</summary>
    int StarModel(int by)
    {
        if (by <= 0) return 0;
        var blast = by is >= 0x61 and <= 0x67 ? by : play.State.Data.KindWord(by, 0x08) & 0x7FFF;
        if (blast is < 0x61 or > 0x67) return 0;
        var model = play.State.Data.KindByte(blast, 5);
        return model is >= Fireball.First and <= Fireball.Last ? model : 0;
    }

    float GameClock()
    {
        var now = play.State.BlankCount;
        var step = (short)(now - clockSeen);
        if (step is > 0 and <= 50) gameClock += step;
        clockSeen = now;
        return gameClock + (float)play.SubBlank;                   // HUNTER_SLOWMO's pictures between two blanks
    }
    float gameClock;
    int clockSeen;
    bool cardReadyBefore;                                  // the card held a real upload last frame (Real3DFrame: its picture shows only then)

    /// <summary>After a pass: the 3D camera follows the game's (the picture's) camera, with the game's own palette
    /// words; the card-built world draws outdoors and, inside a building, the room.</summary>
    /// <summary>The camera distance and lift the on-screen picture uses: the game's own.</summary>
    (int Distance, short Lift) ViewDistanceNow() => (play.State.Distance, play.State.Lift);

    /// <summary>The rows the drone's map is scaled for: the 3D VIEW DISTANCE, the original's 7 without the 3D world.</summary>
    static int DroneMapRows() => Settings.Renderer == "3d" ? Settings.ViewDistance : 7;

    void Real3DFrame()
    {
        (Hunter.Rules.ViewDistance.Turn Turn, int Rows)? overSees = null;    // Wormie's overhead view: its camera, and the ground and things it sees
        if (overheadOn)
        {
            real3d!.Free = new FreeCamera(overView.Eye, (float)overView.Yaw, (float)overView.Pitch);
            if (play.State.Commander)                                // the command game: the player's own record is not drawn
            {
                var hidden = play.State.Entities.All[0];
                (real3d.Gpu.NearCamera, real3d.Gpu.HideSelf) = ((hidden.UW(0x4A), hidden.UW(0x4E), 24), true);
            }
            overSees = Overhead.Cover(overView, play.State.Ground);
        }
        if (liveCam is { } held) real3d!.Free = held;               // HUNTER_LIVE's cam: over the game's and cinema's cameras
        // Q / E: the card's view window and in-view marks follow the turned eye (Real3DView.Frame's own View3D.Eye)
        Hunter.Rules.ViewDistance.Turn? TurnedView(Camera c) => real3d!.Yaw == 0 ? null
            : Hunter.Rules.View3D.Eye(c, ViewDistanceNow().Distance, real3d.Yaw) is var (ex, _, ez) ? new(ex, ez, real3d.Yaw) : null;
        FollowScale();
        gpuSky ??= new Sky(data.Main, data.PaletteBanks);
        gpuSky.Steps = play.SkySteps;
        rawView ??= System.Array.ConvertAll(data.PaletteBanks[2], c => (int)c);       // made once: the bank and the sky's colours never change
        rawSky ??= System.Array.ConvertAll(gpuSky.Colours, c => (int)c);
        // ENHANCEMENT: the 3D view's own fade - the game's fade level dims the
        // whole picture; on the way down the last picture is held (nothing new drawn), on the way up the new scene shows
        var fade = play.ScreenFade;
        if (fade < fadeWas) { if (!hold3d) heldAt = fadeWas; hold3d = true; }   // held only while it falls: a single step down that stays (the
        else hold3d = false;                                                    // evening's level, 14 -> 13) froze the view for good (the film 11-08)
        fadeWas = fade;
        real3d!.Viewport.RenderTargetUpdateMode = hold3d ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.Always;
        // the fade is the shaders' own (fade_level, below), so a drawn picture is not dimmed again (11-08: fade / 15 on top
        // dimmed it twice); a HELD picture is not drawn, so it is dimmed by how far the fade fell since it was (11-08: without
        // this the way into a building showed the outside frozen at full light, not the fade to black - the attract)
        var dim = hold3d ? fade / (float)heldAt : 1f;
        real3dSprite!.Modulate = new Color(dim, dim, dim);
        var onScreen = play.Mode == PlayMode.Screen && play.Screens.Routine != ItemTableRoutine;
        if (cinema is not null && onScreen != filmScreen) { filmScreen = onScreen; GD.Print($"HUNTER: film frame {Audio.Frame}: {(onScreen ? "screen" : "view")}"); }   // the film's editor cuts round screens
        if (onScreen)                                                    // map, log book, store: none of it shows - no upload, no draw
        {
            real3dSprite.Visible = false;
            real3d.Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            return;
        }
        if (DaySpeed > 0)                                                // the day test: the clock runs fast, the hour logged with its frame
        {
            var hour = play.State.Hour;
            Hunter.Rules.Blank.FastClock(play.State, DaySpeed);
            if (play.State.Hour != hour) GD.Print($"DAYTEST: {play.State.Hour:D2}:{play.State.Minute:D2} at frame {Audio.Frame}");
        }
        var raw = new RawPalette(rawView, rawSky,
            fade, play.SkyLevel, play.DeathStep, play.State.DaylightLevel, play.SmoothDrawLevel, play.PanelLevel);   // the game's own words and levels: the shaders fade them (the screen's fade too, as the original's Faded)
        var clock = GameClock();
        real3d!.Gpu.BandGain(rawView!);
        var t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        var inside = play.DrawnInside;                                                   // what the game's last pass drew (the flag goes up before the fade)
        var shell = inside ? play.State.BuildingSlot : -1;
        if (play.State.Planet is { } planet && planet.Current != shownFace)   // PLANET step 4: the card draws the face he is on
        {
            var f = planet.Faces[shownFace = planet.Current];
            // STUNTIN's face is desert as the original's ground (sand, its renderHorizon's colour 13): drawn as all sand, in
            // dusty colours varied over the flat land (ground_bands dust_word) - the picture only; the rules' face has no sand zone, so no worm, spice or harvester
            var sandLook = f.Sand?.Kind ?? (shownFace == ScrIsland.Face ? AllSand : null);
            real3d!.Gpu.SetGround(f.Terrain.Map, f.Ground.Fine, sandLook, dust: shownFace == ScrIsland.Face);
            real3d.SetShore(f.Terrain.Map);
            real3d.SandFace = sandLook is not null;
            // STUNTIN': no sea - the plane under the world is the land carried on past the map's edge, at the land's height
            // WORMIE: no sea either - a mission's ground is a desert walled round with no sea cell in it (rules Desert), the
            // island game's is drained (rules SandZone.Drain); the plane is the sand carried on, at the sand's height
            var desert = SandIsland && f.Sand is not null;
            var landOn = shownFace == ScrIsland.Face || desert;
            real3d.HazeLand = desert;
            real3d.Sea.SetShaderParameter("land_plane", landOn);
            real3d.Sky.SetShaderParameter("land_plane", landOn);
            real3d.Sea.SetShaderParameter("sea_off", new Vector3(32768, desert ? (f.Sand!.Dry ? Hunter.Rules.SandZone.FlatHeight * 8 : DesertLand) - 1 : landOn ? ScrLand - 1 : -1, -32768));
            if (shownFace == ScrIsland.Face && scrRoad is null && (f.Ground.Road?.Road ?? ScrRoad.Load(data.Directory, Math.Max(ScrTrack, 0))) is { } road)
            {                                                                            // STUNTIN': the track's road, made the first time the face shows
                scrRoadMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://real3d/road.gdshader") };
                var bridge = f.Ground.Road?.Bridge;                                      // Draw Bridge's leaves: a mesh of their own (below)
                scrRoad = RoadMesh.Make(road, (x, z) => f.Ground.LandOnFace((ushort)Math.Clamp((int)x, 0, 65535), (ushort)Math.Clamp((int)z, 0, 65535)), scrRoadMaterial, bridge is null ? null : i => !bridge.Moves(i));
                real3d.AddWorldMesh(scrRoad);
                var mountains = new ShaderMaterial { Shader = GD.Load<Shader>("res://real3d/mountains.gdshader") };
                mountains.SetShaderParameter("mount_ground", (float)ScrLand);
                scrMountains = MountainMesh.Make(data.Directory, mountains);
                if (scrMountains is not null) real3d.AddWorldMesh(scrMountains);   // and the original's mountain horizon round it
            }
            if (scrRoad is not null) scrRoad.Visible = shownFace == ScrIsland.Face;
            if (scrBridge is not null) scrBridge.Visible = shownFace == ScrIsland.Face;
            if (scrMountains is not null) scrMountains.Visible = shownFace == ScrIsland.Face;
            (cardFine, cardMap) = (f.Ground.Fine, f.Terrain.Map);
            GD.Print($"HUNTER: planet face {shownFace} at frame {Audio.Frame}");
            spiceIn = 0;
        }
        if (play.State.Commander && --spiceIn < 0)                           // the command game: the sand stained where spice lies, looked at again every SpiceEvery pictures
        {
            spiceIn = SpiceEvery;
            real3d.Gpu.SetSpice(play.State.SpiceOn);
        }
        if (scrRoad is not null && shownFace == ScrIsland.Face && play.State.Planet?.Faces[ScrIsland.Face].Ground.Road is { Bridge: { } moving } surface
            && surface.Road.Version != scrBridgeVersion)
        {                                                                                // DRAW BRIDGE: its strips rebuilt as the leaves move
            var land = play.State.Planet!.Faces[ScrIsland.Face].Ground;
            var made = RoadMesh.Make(surface.Road, (x, z) => land.LandOnFace((ushort)Math.Clamp((int)x, 0, 65535), (ushort)Math.Clamp((int)z, 0, 65535)), scrRoadMaterial!, moving.Moves);
            if (scrBridge is null) real3d!.AddWorldMesh(scrBridge = made);
            else { scrBridge.Mesh = made.Mesh; made.Free(); }                        // the same instance, the new shape
            scrBridgeVersion = surface.Road.Version;
        }
        real3d!.Gpu.PiecesStay = Settings.CardPieces && Settings.PiecesStay;            // EXPLOSIONS: LASTING
        real3d.Gpu.Big = OverheadBig();                                                 // BIGGER UNITS in the overhead view
        real3d.Gpu.BigNoShadow = overheadOn && !overUnitShadows;                                           // ... and no shadow under them there
        real3d.Gpu.FireTicks = play.Smooth ? play.LastTicks * (1f - play.AnimFraction) : 0f;   // the star's age runs every frame between passes
        real3d.Gpu.FineAngles = Settings.FineAngles;                                   // FINE ANGLES: the records' fine angles drawn
        // SHADOWS: MORE or REAL - in the 3D view both are the sun's real shadows (MORE's flat
        // pressed-down copy stood apart from the Allied HQ's wall like a foundation the building had slid off; a settings file
        // from before REAL had it). MORE's pressed shadows stay the flat picture's. A play without own shadows (a replay): never.
        // Not in STUNTIN's in-car view (little of them shows from the seat; the sun's pictures are then never made or drawn -
        // the flat shadow pass takes their place, as with shadows not REAL)
        // (from a track game's first frame, before the race has put him in his car: else the pictures were made, then dropped)
        if (startTextDue is not null && ScrRace.StartText is null) { GD.Print($"HUNTER: race start message shown at blank {play.State.BlankCount}: {startTextDue}"); startTextDue = null; }
        var inHisCar = ScrDrive.Takes(play.State, play.State.Entities.All[0], 0);
        scrDriven |= inHisCar;
        real3d.Gpu.RealShadows = play.OwnShadows && !(inCar && !Demo && ScrTrack >= 0 && (inHisCar || !scrDriven));
        play.WithInBetweenPoses(() => WithPose(() =>                                    // the card reads the records itself: at their in-between places, as the camera
            real3d!.Gpu.Update(play.State.Entities, play.State.Anim, inside, shell, play.State.Models.Buf, play.State.DebrisPos, real3d.Gpu is { Ready: true } ? WithWorm(play.StoredLooks()) : null,
                play.State, Settings.SunShading, play.OwnShadows, overSees?.Rows ?? Settings.ViewDistance, play.PictureCamera ?? play.State.Camera,
                real3d.Viewport.Size.X / (double)Real3DView.Across(gpuScaleX), Settings.CardPieces, Settings.GroundCuts, overSees?.Turn ?? TurnedView(play.PictureCamera ?? play.State.Camera), clock,
                play.AnimFraction, Settings.OwnColours, Settings.SeeThroughGlass)));                 // SMOOTH PARTS: the step's fraction, the card slides the moving parts across it
        if (real3d is not null)                                      // STUNTIN's racers: the rows the original's physics drives (their next upload)
        {
            real3d.Gpu.RacerRows.Clear();
            flaming.Clear();
            var parts = real3d.Gpu.RacerParts;
            Array.Clear(parts);
            Array.Clear(real3d.Gpu.RacerLift);
            for (var r = 0; r < play.State.Entities.Count; r++)
            {
                var e = play.State.Entities.All[r];
                if (!ScrDrive.Takes(play.State, e, r)) continue;
                real3d.Gpu.RacerRows.Add(r);
                var drive = r == 0 && play.State.ScrDrive?.Entity == e ? play.State.ScrDrive
                    : play.State.ScrAi.TryGetValue(e, out var ai) ? ai.Drive : null;
                if (drive is null || r >= 16) continue;
                // the right hand to the boost button while boosting and back, eased (RacingKit's hand part)
                racerHand[r] += ((drive.Boosting ? 255f : 0f) - racerHand[r]) * RacerHandEase;
                // the boost flames' frame over it, 256 a frame (KitBuilder.Flames): 1-3 in turn each drawn frame while boosting,
                // as the original steps flameAnimationFrame each frame it draws them; 0 none
                racerFlame[r] = drive.Boosting ? racerFlame[r] % 3 + 1 : 0;
                // each wheel's squash against the BODY (the shader draws the racer down by their mean - ((front pair) / 2 + rear)
                // / 2, as ScrDrive stands the car on the wheels' mean road height - so each wheel meets its road and the body
                // rises between them in the air, comes down on a landing), eased each drawn frame toward the physics' pass
                // (8 a second: stepped, the body hopped); each wheel then put on its own road (WheelCheck)
                // the body sinks onto its wheels by the springs' mean squash, never past its clearance (BodyClear): beyond, the car
                // has bottomed out - all four lowered together by the excess, which is the scrape (racerScrape, logged)
                var unit = e.W(4) == ScrRace.Jeep ? (float)(1 / JeepKit.Size) : 1f;   // the jeep drawn smaller: its springs in its own units
                float sfl = Squash(drive.Car.W(ScrCar.clampedSuspensionFrontLeft), SpringRestFront) * unit, sfr = Squash(drive.Car.W(ScrCar.clampedSuspensionFrontRight), SpringRestFront) * unit,
                      srr = Squash(drive.Car.W(ScrCar.clampedSuspensionRear), SpringRestRear) * unit;
                var sus = SuspensionOf(e.W(4) == ScrRace.Jeep ? real3d.Gpu.JeepRacerModel : real3d.Gpu.RacerModel);
                var over = Math.Max(0f, ((sfl + sfr) / 2 + srr) / 2 - sus.BodyClear);
                racerScrape[r] = over;
                float[] target =
                [
                    Math.Clamp(sfl - over, -sus.Droop, sus.Bump),
                    Math.Clamp(sfr - over, -sus.Droop, sus.Bump),
                    Math.Clamp(srr - over, -sus.Droop, sus.Bump),
                    0,
                ];
                for (var w = 0; w < 4; w++) racerSquash[r, w] += (target[w] - racerSquash[r, w]) * SquashEase;
                // (to the card in quarter units, RacingKit.Fine to a unit: the front left's + 256 under the wheels' spin, the
                // rear axle's tilt + 256 over the hand and the flames - WheelCheck then puts each wheel on its road)
                for (var w = 0; w < 3; w++) parts[r * 4 + 1 + w] = MathF.Round(Math.Clamp(racerSquash[r, w], -63f, 63f) * RacingKit.Fine) + (w == 0 ? 256 : 0);
                if (wheelCheck) Check($"SPRINGCHECK {play.State.BlankCount} row {r} {(drive == play.State.ScrDrive ? "P" : "A")} words {drive.Car.W(ScrCar.clampedSuspensionFrontLeft)}/{drive.Car.W(ScrCar.clampedSuspensionFrontRight)}/{drive.Car.W(ScrCar.clampedSuspensionRear)} springs {sfl:0.00}/{sfr:0.00}/{srr:0.00} eased {racerSquash[r, 0]:0.00}/{racerSquash[r, 1]:0.00}/{racerSquash[r, 2]:0.00}");
                // the hand's way (0-255), the flames' frame (256s) and the rear axle's tilt + 256 (1024s) in one
                parts[r * 4] = racerHand[r] + 256 * racerFlame[r] + 1024 * (Math.Clamp((int)Math.Round(racerSquash[r, 3] * RacingKit.Fine), -63 * RacingKit.Fine, 63 * RacingKit.Fine) + 256);
                var model = e.W(4) == ScrRace.Jeep ? real3d.Gpu.JeepRacerModel : real3d.Gpu.RacerModel;   // each car its own model's wheels
                if (model >= 0) WheelCheck(e, model, r, parts);                 // the wheels onto the road, the body's lift
                SparkEmit(e, r, drive);
                if (drive.Boosting) flaming.Add((e, r));
                if (drive.Boosting != (boostSince[r] >= 0))                     // the log: each boost's start and length, either car
                {
                    var who = drive == play.State.ScrDrive ? "P" : "A";
                    var blank = play.State.BlankCount;
                    if (drive.Boosting) { boostSince[r] = blank; GD.Print($"SCRTRACE {blank} {who} boost lap {drive.Lap} fuel {drive.Car.B(ScrCar.boostFuelLevel)}"); }
                    else { GD.Print($"SCRTRACE {blank} {who} boost ends after {blank - boostSince[r]} blanks, fuel {drive.Car.B(ScrCar.boostFuelLevel)}"); boostSince[r] = -1; }
                }
                if (r != 0) UndrawnTrace(r);
            }
            real3d.Gpu.SendRacerParts();                                        // this frame's springs, lift, hand and spin, with this frame's place
            CraneStep();
            SparkStep();
            FlameStep();
            FinishFlags();
        }
        if (scrCameraDue)                                            // STUNTIN's camera: from the place the card was just given (the
        {                                                            // in-between picture moves him after the game's pass - read earlier,
            scrCameraDue = false;                                    // the camera was a frame behind his drawn car: 39-55 units at speed)
            var me0 = play.State.Entities.All[0];
            scrCameraPlaced = true;
            var inHis = inCar && play.State.ScrDrive is not null;
            if (inCar && play.State.ScrDrive is { } drive) InCarStep(me0, drive); else ChaseStep(me0);
            if (liveCam is { } livePick) real3d!.Free = livePick;    // HUNTER_LIVE's cam stays over it (placed after, it lost)
            // for the screen's frames in between (_Process): this camera and the one before
            if (real3d!.Free is { } placed && liveCam is null)
            {
                var first = tweenBy == 0;
                camWas = first ? (placed, real3d.Roll) : camNow;
                camNow = (placed, real3d.Roll);
                tweenBy = inHis && inCarEye is not null ? 1 : 2;
            }
            else tweenBy = 0;
            if (real3d!.Free is { } cam && carLogs.TryGetValue(0, out var mine)) mine.Metrics.Camera(cam.Eye.Y);
        }
        if (!scrCameraPlaced) tweenBy = 0;                           // not in a race car this frame: nothing slid between frames
        scrCameraPlaced = false;
        real3d!.Frame(play.PictureCamera ?? play.State.Camera, ViewDistanceNow().Distance, ViewDistanceNow().Lift, inside ? shell : 0, inside, play.State.Horizon1518, raw,
            play.SkySteps,                                                                  // SKY: SMOOTH - the stepped full-colour bands
            shownFace == ScrIsland.Face ? 0 : Settings.Haze, shownFace == ScrIsland.Face ? 1e6f : Hunter.Rules.ViewDistance.FarEdge(Hunter.Rules.ViewDistance.TurnedRows(play.State.Ground, overSees?.Rows ?? Settings.ViewDistance)), Settings.LivingSea, clock / 50f, Settings.GroundPattern, Settings.Clouds && !overheadOn, Settings.SeaCycling, Settings.SkyTime);   // SKY's time of day   // HAZE (none on Stuntin's face, nor a far edge: its whole island is drawn under its whole track), to the drawn ground's far edge (FAR VIEW's deeper patch at ORIGINAL); SEA
        if (checkFeed && real3d!.Gpu is { Ready: true } && play.SmoothWillDraw && play.PictureCamera is { } picCam)   // Ready: the card only holds a real upload once its first Update ran
        {                                                                          // after SmoothPicture: the picture's camera and the card's upload are both this frame's
            var (x, y, z) = real3d.Gpu!.PlayerPlace;
            var got = play.State.Ground.Place(x, y, z, ViewDistanceNow().Distance, ViewDistanceNow().Lift).G1548;
            feedFrames++;
            if (got != picCam.G1548)
            {
                if (feedBad < 3)
                {
                    var p = play.State.Entities.All[0];
                    GD.Print($"CHECKFEED mismatch {feedBad + 1} at frame {Audio.Frame}: uploaded {x},{y},{z} record now {p.UW(0x4A)},{p.W(0x4C)},{p.UW(0x4E)} card G1548 {got}, picture G1548 {picCam.G1548}");
                }
                if (feedFirstBad < 0) { feedFirstBad = Audio.Frame; feedFirstLine = $"card G1548 {got}, picture G1548 {picCam.G1548}"; }
                feedBad++;
            }
            if (feedFrames == 600)
                GD.Print($"CHECKFEED {(feedBad == 0 ? "PASS" : "FAIL")} {feedFrames} frames, {feedBad} mismatches" +
                         (feedFirstBad < 0 ? "" : $", first at frame {feedFirstBad}: {feedFirstLine}"));
        }
        Frame3DTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t3;
        Frames3D++;
        var screen = play.Mode == PlayMode.Screen;                                          // map, log book, store: the whole view is the screen's
        var items = screen && play.Screens.Routine == ItemTableRoutine;                     // item table: the frozen view above its row 92 split
        real3dSprite!.Visible = (cinema is not null || !showcase || showStep >= 1) && (!screen || items);   // indoors too (the card draws the room); cinema: 3D from the first frame, the showcase opens on the original picture
        if (!real3dSprite.Visible) real3d!.Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;   // map, log book, store: nothing of it shows, so it is not drawn
        // until the card has held the world for a whole frame its picture is not the world's (the demo's first frame showed a
        // big grey slab: drawn before the first upload): black till then - the fade-in starts from black anyway
        var readyNow = real3d!.Gpu is { Ready: true };
        if (!readyNow || !cardReadyBefore) real3dSprite.Modulate = new Color(0, 0, 0);
        cardReadyBefore = readyNow;
        real3dSprite!.RegionEnabled = true;                                               // the texture's own width: the wide view too
        var viewRows = items ? ItemTableTop : cinema is not null ? Play.PanelTop + Rules.Panel.Rows : Rules.View.Height - 1;   // row 139 is the mode 3 copper's black planes-off line (rules/Play.cs), not view; cinema: the whole picture,
                                                                                    // the panel's rows too (its viewport is that tall - with 140 the old panel picture showed under it)
        real3dSprite!.RegionRect = new Rect2(0, 0, real3dSprite.Texture.GetSize().X, viewRows * gpuScale);
        if (panelGpu is not null)                                                         // the card draws the panel while it is the plain panel: play, no history window, one player
        {
            var plain = cinema is null && real3dSprite.Visible && play.Mode == PlayMode.Play && play.MessageLogBack == 0 && play.State.Panel2 is null;   // cinema hides the panel: the 3D view is the whole picture
            if (plain) panelGpu.Frame(play, raw, mouseX, PointerRowDrawn(), pointerColour, PointerShown());
            panelGpu.Visible = plain;
        }
        if (mapMarks is not null)                                                         // the overlay map over the card's picture: the processor paints no view (4c285a0)
        {
            var marksOn = real3dSprite.Visible && !inside && play.Mode == PlayMode.Play && play.State.MapMarks;
            if (marksOn) mapMarks.Frame(play, raw, (play.PictureCamera ?? play.State.Camera).Height0E, play.SkySteps ? SkyRowsTexture(play.DeathStep) : null);   // the A500 gradient's sky rows
            mapMarks.Visible = marksOn;
        }
    }

    /// <summary>HUNTER_STATS: the processor's work feeding the card each frame (GpuWorld.Update, Real3DView.Frame),
    /// summed since the start.</summary>
    public long Frame3DTicks, Frames3D;
    /// <summary>HUNTER_STATS: this frame ran a pass of play (not a menu, the briefing or a screen).</summary>
    public bool InPlay;
    /// <summary>HUNTER_STATS: the player record's type (+$04) - it changes as he gets in or out of a vehicle.</summary>
    public int PlayerType => play.State.Entities.All[0].W(4);
    /// <summary>The fuzzer's death report: the frame his record turns into an end ($35 and up, PlayerSetUpOrDie $2EC4), what
    /// he was and became, where (sea or land, height against the ground), the drowned flag ($216 bit 2), the energy
    /// left, and every live thing within 2000 (type, distance) - the shells, blasts and enemies that could have done it.</summary>
    public string? DeathWatch()
    {
        var s = play.State;
        var p = s.Entities.All[0];
        var was = watchedType;
        watchedType = p.W(4);
        if (watchedType < 0x35 || was >= 0x35 || was < 0) return null;
        int x = p.UW(0x4A), z = p.UW(0x4E);
        var near = Enumerable.Range(1, s.Entities.Count - 1).Select(r => s.Entities.All[r])
            .Where(e => e.Alive && Math.Max(Math.Abs(e.UW(0x4A) - x), Math.Abs(e.UW(0x4E) - z)) < 2000)
            .Select(e => $"{e.W(4):X2}@{Math.Max(Math.Abs(e.UW(0x4A) - x), Math.Abs(e.UW(0x4E) - z))}");
        return $"was {was:X2} became {watchedType:X2} at {x},{z} {(GroundMesh.Water(s.Terrain.Map, (ushort)x, (ushort)z) ? "sea" : "land")} " +
               $"height {p.W(0x4C)} ground {s.Ground.Height((ushort)x, (ushort)z)} drowned {((s.Status216 & 4) != 0 ? 1 : 0)} energy {s.Energy} " +
               $"near {string.Join(" ", near)}";
    }
    int watchedType = -1;

    /// <summary>The fuzzer's rule check, each frame: the player's slot holds the soldier ($1E), a vehicle ($00-$11,
    /// truck .. bicycle, the maps' lists - the boat, ship and helicopters seen ridden), $30 or above (his bail-out
    /// kinds, $30 seen in the original's own demo 2026-11-02, and his end, $35 and up, PlayerSetUpOrDie $2EC4) -
    /// anything else, an animal or a person (the rabbit of 2026-11-02), is reported once, with its frame. (The
    /// first try took flag bit 28 for "a vehicle": that bit is the soldier's, every ridden boat was a false break.)</summary>
    public string? RuleWatch()
    {
        CoverWatch();
        var p = play.State.Entities.All[0];
        var t = p.W(4);
        var ok = !p.Alive || t == 0x1E || t <= 0x11 || t >= 0x30;
        if (ok || ruleSeen == t) return null;
        ruleSeen = t;
        return $"the player's slot holds type {t:X2} (flags {p.Flags:X8}) {Whereabouts}";
    }
    int ruleSeen = -1;

    /// <summary>The fuzzer's coverage, each frame (with RuleWatch): the first time a game reaches a thing, one line
    /// "HUNTER: new at frame F: what" - his kind (+4), a vehicle under way (speed +$3E > 0), the play mode, indoors,
    /// the weapon in hand ($200), a 2048 map cell, his height above the ground in 512 bands, a kind live in any slot
    /// ("as XX": his kind at that frame).
    /// The fuzzer keeps the games that reach new things and branches from there.</summary>
    void CoverWatch()
    {
        var s = play.State;
        var p = s.Entities.All[0];
        if (!p.Alive) return;
        int x = p.UW(0x4A), z = p.UW(0x4E), t = p.W(4);
        void Note(string what) { if (covered.Add(what)) GD.Print($"HUNTER: new at frame {Audio.Frame + 1} as {t:X2}: {what}"); }   // as: his kind then (the moves to branch with)
        Note($"type {t:X2}");
        if (t < 0x1E && p.W(0x3E) != 0) Note($"going {t:X2}");
        Note($"mode {play.Mode}");
        if (s.InsideView) Note("inside");
        Note($"weapon {s.Weapon}");
        Note($"cell {x >> 11},{z >> 11}");
        Note($"up {Math.Max(0, p.W(0x4C) - s.Ground.Height((ushort)x, (ushort)z)) >> 9}");
        for (var n = 1; n < s.Entities.Count; n++)
            if (s.Entities.All[n].Alive) Note($"live {s.Entities.All[n].W(4):X2}");
    }
    readonly System.Collections.Generic.HashSet<string> covered = [];

    /// <summary>HUNTER_START=kind:n (the fuzzer): the n-th (mod the count) spot of a kind, from the map itself -
    /// vehicle (300 beside a grid record of type $00-$11, truck .. bicycle), building (150 south of a building's
    /// record, $95-$AF but the stump: its door faces south, PlaceAtDoor $432A, so the stick's up walks in), high
    /// and low (the land squares in the top and bottom tenth of height), land (any land square), shore (land beside
    /// sea), sea (open sea).
    /// Null for a plain x:z.</summary>
    (int X, int Z)? FuzzStart(string kind, int n)
    {
        var s = play.State;
        int Type(int r) => s.Grid[r] + ExtraKinds.TypeBase(data.Main, s.Grid[r + 1]);
        (int, int) Rec(int r, int dx, int dz) => ((s.Grid[r + 6] << 8 | s.Grid[r + 7]) + dx, (s.Grid[r + 10] << 8 | s.Grid[r + 11]) + dz);
        var recs = Enumerable.Range(0, s.Grid.Length / 16).Select(i => i * 16).Where(r => (s.Grid[r] | s.Grid[r + 1]) != 0).ToList();
        var squares = Enumerable.Range(0, 128 * 128).Select(i => (C: i % 128, R: i / 128)).Where(q => q.C > 2 && q.R > 2 && q.C < 125 && q.R < 125).ToList();
        bool Sea(int c, int r) => s.Terrain.Type(c, r) == 0;
        int H((int C, int R) q) => s.Ground.Height((ushort)(q.C * 512 + 256), (ushort)(q.R * 512 + 256));
        (int, int) Mid((int C, int R) q) => (q.C * 512 + 256, q.R * 512 + 256);
        var land = squares.Where(q => !Sea(q.C, q.R)).OrderBy(H).ToList();
        System.Collections.Generic.List<(int, int)> spots = kind switch
        {
            "vehicle" => recs.Where(r => Type(r) <= 0x11).Select(r => Rec(r, Clear, 0)).ToList(),
            "building" => recs.Where(r => Type(r) is >= 0x95 and <= 0xAF and not 0xA8).Select(r => Rec(r, 0, -150)).ToList(),
            "high" => land.Skip(land.Count * 9 / 10).Select(Mid).ToList(),
            "low" => land.Take(land.Count / 10).Select(Mid).ToList(),
            "land" => land.Select(Mid).ToList(),
            "shore" => land.Where(q => Sea(q.C + 1, q.R) || Sea(q.C - 1, q.R) || Sea(q.C, q.R + 1) || Sea(q.C, q.R - 1)).Select(Mid).ToList(),
            "sea" => squares.Where(q => Sea(q.C, q.R) && Sea(q.C + 1, q.R) && Sea(q.C - 1, q.R) && Sea(q.C, q.R + 1) && Sea(q.C, q.R - 1)).Select(Mid).ToList(),
            _ => null!,
        };
        if (spots is null) return null;
        if (kind != "building")                                                  // not inside a thing's box: every move put back ($4518), he never left
        {
            var at = recs.Select(r => Rec(r, 0, 0)).ToList();
            spots = spots.Where(p => !at.Any(q => Math.Abs(q.Item1 - p.Item1) < Clear && Math.Abs(q.Item2 - p.Item2) < Clear)).ToList();
        }
        return spots.Count == 0 ? (0, 0) : spots[n % spots.Count];
    }
    const int Clear = 300;                                                       // the biggest model box, 280 a side ($334A), + his 12

    /// <summary>HUNTER_STATS: where he is and what is up (the fuzzer counts the ground a game covers).</summary>
    public string Whereabouts => $"at {play.State.Entities.All[0].UW(0x4A)},{play.State.Entities.All[0].UW(0x4E)} {play.Mode}{(play.State.InsideView ? " inside" : "")} heading {play.State.Entities.All[0].B[0x7E]:X2} y {play.State.Entities.All[0].W(0x4C)}";

    int[]? rawView, rawSky;
    readonly byte[] skyRowsBuf = new byte[View.Height * 3], screenLut = new byte[16 * 3];   // made once, filled each frame

    // A sky colour at the sky's fade, or at SMOOTH daylight's level (Play.ScreenOf's SkyLit)
    ushort SkyLit(ushort c) => play.SmoothDrawLevel is >= 0 and var s ? Play.Faded60(c, s) : Play.Faded(c, play.SkyLevel);

    /// <summary>The 140 sky row colours (Sky.Rows with Steps, through the sky fade and the death fade) as a
    /// 1 x 140 texture - the 3D view's sky gradient.</summary>
    ImageTexture SkyRowsTexture(int death)
    {
        var rows = gpuSky!.Rows((play.PictureCamera ?? play.State.Camera).Height0E);
        var buf = skyRowsBuf;
        for (var y = 0; y < View.Height; y++)
        {
            var c = death > 0 ? Play.DeathFaded(rows[y], death) : SkyLit(rows[y]);   // from the raw row colour, as Play.ScreenOf (DeathFadeTests)
            buf[3 * y] = (byte)((c >> 8 & 15) * 17);
            buf[3 * y + 1] = (byte)((c >> 4 & 15) * 17);
            buf[3 * y + 2] = (byte)((c & 15) * 17);
        }
        var img = gpuSkyImage ??= Image.CreateEmpty(1, View.Height, false, Image.Format.Rgb8);
        img.SetData(1, View.Height, false, Image.Format.Rgb8, buf);
        (gpuSkyTex ??= ImageTexture.CreateFromImage(img)).Update(img);
        return gpuSkyTex;
    }

    /// <summary>A check line (HUNTER_WHEELCHECK: WHEELCHECK, EYECHECK ...): kept, and printed CheckBlock lines in one go - a
    /// print a line stopped the picture for whole seconds at a time.</summary>
    static readonly System.Text.StringBuilder checkLines = new();
    static int checkCount;
    const int CheckBlock = 400;
    static void Check(string line)
    {
        checkLines.Append(line).Append('\n');
        if (++checkCount >= CheckBlock) FlushChecks();
    }
    static void FlushChecks()
    {
        if (checkLines.Length > 0) GD.Print(checkLines.ToString(0, checkLines.Length - 1));
        checkLines.Clear();
        checkCount = 0;
    }

    public override void _ExitTree()
    {
        FlushChecks();
        ExitSplit();
        if (real3d != null) { Objects.Exploded = null; Objects.Wrecked = null; }   // the next view hooks its own card
        ScrDrive.Listener = null;                                                  // STUNTIN: the chase camera goes with this view
    }

    /// <summary>Scripted input (headless runs): held until changed.</summary>
    public void Script(Joystick j) => scriptJoy = j;

    // Recording only: HUNTER_AUTOPILOT="x:z,x:z:f,..." steers the soldier through waypoints with the
    // ordinary joystick, one frame at a time - every game rule applies, nothing is moved by hand. Each
    // frame it holds the stick direction whose heading (the game's own table at $2632) is closest to the
    // next waypoint; ":f" also holds fire on the way; a waypoint counts as reached within 40 units (a shed's
    // door: 30 right of its centre, walked into northwards - the original's enter_building_hunter recording).
    // After the last one the stick is let go (HUNTER_INPUT items still apply between waypoints).
    System.Collections.Generic.List<(int X, int Z, bool Fire)>? waypoints;
    int waypointAt;
    byte[]? headTable;
    // a "door" waypoint (written "door"): stick up until inside; stuck 20 frames -> 12 frames to the right
    bool doorPush;
    int autoFrames, doorInside;
    bool lastInside;
    int doorLastZ = -1, doorStill, doorSide;
    public int WaypointAt => waypointAt;
    static readonly bool AutopilotLog = System.Environment.GetEnvironmentVariable("HUNTER_AUTOPILOT_LOG") is not null;

    Joystick? Autopilot()
    {
        waypoints ??= (System.Environment.GetEnvironmentVariable("HUNTER_AUTOPILOT") ?? "")
            .Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(w => w.Split(':'))
            .Select(p => p[0] == "door" ? (-1, -1, false) : (int.Parse(p[0]), int.Parse(p[1]), p.Length > 2 && p[2] == "f")).ToList();
        var insideNow = play.State.InsideView;
        var logIt = insideNow != lastInside || (autoFrames >= 790 && autoFrames <= 960);   // every change, and the entry
        lastInside = insideNow;
        if (AutopilotLog && (autoFrames++ % 50 == 0 || logIt))
        {
            var q = play.State.Entities.All[0];
            GD.Print($"AUTOPILOT f={autoFrames} wp={waypointAt} x={q.UW(0x4A)} z={q.UW(0x4E)} head={q.B[0x7E]} speed={q.W(0x3E)} inside={play.State.InsideView} +20={q.B[0x20]} mode={play.Mode}");
        }
        if (waypointAt >= waypoints.Count) return null;
        var main = play.State.Data.Main;
        headTable ??= Enumerable.Range(0, 16).Select(i => main[0x2632 - 0x800 + i]).ToArray();
        var p = play.State.Entities.All[0];
        var (tx, tz, fire) = waypoints[waypointAt];
        // through the door: keep walking in for a second - a player still on the door line the frame after entering
        // is put straight back outside ($42E6 -> PlaceAtDoor $432A, buildings.md 3); the original's own
        // enter_building_hunter recording holds the stick forward and stays in
        if (play.State.InsideView && doorPush)
        {
            if (++doorInside < 50) return new Joystick(true, false, false, false, false);
            doorPush = false; doorInside = 0; waypointAt++; return Autopilot();
        }
        if (tx == -1)                                                        // "door": walk north into it, as a player does
        {
            doorPush = true;
            var z = p.UW(0x4E);
            if (z != doorLastZ) { doorLastZ = z; doorStill = 0; }
            else if (++doorStill > 20) { doorSide = 12; doorStill = 0; }      // stopped against the wall: sidestep right
            if (doorSide > 0) { doorSide--; return new Joystick(false, false, false, true, false); }
            return new Joystick(true, false, false, false, false);
        }
        int dx = tx - p.UW(0x4A), dz = tz - p.UW(0x4E);
        if (dx * dx + dz * dz < 40 * 40) { waypointAt++; return Autopilot(); }   // tight: a door is only a little wider
        // heading byte as the guided bot computed it (0 = +z, 64 = +x), wrapped into 0..255
        var want = (byte)(((int)System.Math.Round(System.Math.Atan2(dx, dz) * 256 / (2 * System.Math.PI)) % 256 + 256) % 256);
        int best = 2, bestErr = int.MaxValue;
        for (var dir = 1; dir < 16; dir++)
        {
            if ((dir & 3) == 3 || (dir & 12) == 12) continue;                    // up+down / left+right: not a direction
            var raw = (headTable[dir] - want) & 0xFF;                           // wrapped angle difference
            var err = raw > 128 ? 256 - raw : raw;                              // Math.Abs((sbyte)-128) would overflow
            if (err < bestErr) { bestErr = err; best = dir; }
        }
        return new Joystick((best & 2) != 0, (best & 1) != 0, (best & 8) != 0, (best & 4) != 0, fire);
    }
    /// <summary>Headless: open the quick pick, light item i, let go.</summary>
    public void ScriptQuick(int i) { quickPick.Show(); quickPick.Pick(i); if (quickPick.Hide() is { } raw) play.KeyDown(raw); }
    /// <summary>Headless: open the quick pick with item i lit and leave it up (-1: nothing lit yet).</summary>
    public void ScriptQuickHold(int i) { quickPick.Show(); quickPick.Pick(i); }
    /// <summary>The headless script's lean verb: the stick's sideways lean in 16ths (-16..16, + right) from now on.</summary>
    public void ScriptLean(int n) => scriptLean = Math.Clamp(n, -16, 16);
    int scriptLean;
    public void ScriptZoom(bool zoomOut, bool zoomIn) => (scriptZoomOut, scriptZoomIn) = (zoomOut, zoomIn);

    // Headless only (HUNTER_INPUT): a synthetic wheel / Page Up / Page Down event, delivered
    // through the same _Input a real one takes - the verbs build exactly the event Godot
    // delivers for a wheel tick / key press and Inject lifts the scripted guard for that one
    // event. The wheel sits at the message window's middle (game 160, 190), carried in the
    // event's own Position - the field a real wheel event is filled with.
    bool injecting;
    void Inject(InputEvent e) { injecting = true; _Input(e); injecting = false; }
    public void ScriptWheel(bool up)
    {
        var (px, py, pw, ph) = Display.I.Picture;
        var frameH = Display.FrameRows(Display.I.Look);
        var pos = new Vector2(px + 160f * pw / 320, py + 190f * ph / frameH);
        Inject(new InputEventMouseButton { Pressed = true, ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Position = pos });
    }
    public void ScriptPage(bool up) =>
        Inject(new InputEventKey { Pressed = true, PhysicalKeycode = up ? Key.Pageup : Key.Pagedown });
    static int ParseNum(string s) => s.StartsWith("0x") ? System.Convert.ToInt32(s[2..], 16) : int.Parse(s);

    /// <summary>Headless (HUNTER_STATS): the live things (slots 1.., the player is slot 0),
    /// for the frame-cost runs' count.</summary>
    public int LiveCount
    {
        get { var t = play.State.Entities; var k = 0; for (var n = 1; n < t.Count; n++) if (t.All[n].Alive) k++; return k; }
    }

    public override void _Input(InputEvent e)
    {
        if ((GetParent() as Main)?.ManualUp == true) return;    // the manual is up: the game does not run, it takes the input
        JoystickInput.Note(e);
        if (optionsB?.Up == true) return;                        // options design B takes the input (OptionsOverlay)
        if (relativeMouse && e is InputEventMouseMotion mm) relMove += mm.Relative;   // TrackMouse turns it into game pixels
        if (scripted && !injecting) return;   // scripted runs take the HUNTER_INPUT verbs; Inject's synthetic events come through here too
        // the demo: every key, down or up, is QuitKey ($B1E6 bmi -> $B20C); the mouse and the
        // joystick are not read at all ($C74C)
        if (play.State.DemoMode && e is InputEventKey { Echo: false }) { play.KeyDown(0); return; }
        if (play.State.DemoMode) return;
        if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A } && MenuUp) { Click(mouseX, mouseY); return; }
        // ButtonsDown $AC74 reads $D4(A5) and keeps $12: bit 4 the left button, bit 1 the right one -
        // a click on the menus, the briefing, the soldier screen or an end screen is either button
        // (WaitClick $AC84). In play only the left one acts (Play.Click's fire).
        // $D4 & $12 held: WaitItemClick takes a press instead of hovering, and the map shows a filter
        // until both buttons are up again ($3D3C WaitButtonsUp, Play.ButtonUp)
        if (overheadOn && !MenuUp && play.Mode == PlayMode.Play && OverheadInput(e)) return;   // Wormie's overhead view: its picks and orders
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } held)
        {
            if (held.Pressed) play.ButtonDown = true;
            else if (!Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right)) play.ButtonUp();
        }
        if (e is InputEventMouseButton { Pressed: true } m &&
            (m.ButtonIndex == MouseButton.Left || MenuUp && m.ButtonIndex == MouseButton.Right))
        {
            // the mouse in play and on the screens: the window position as game pixels, both looks
            // (players = 2: of the half the mouse is over, GameViewSplit)
            var g = ToGame(GetViewport().GetMousePosition());
            Click((int)g.X, (int)g.Y);
            return;
        }
        // ENHANCEMENT (DRONE AUTO-ADD): the log book's pages - the wheel, Page Up / Page Down
        if (play.Mode == PlayMode.Screen && play.Screens.Routine == 0xD2EC && !MenuUp)
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } lw) { play.TurnLogPage(lw.ButtonIndex == MouseButton.WheelUp ? -1 : 1); return; }
            if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Pageup or Key.Pagedown } lk) { play.TurnLogPage(lk.PhysicalKeycode == Key.Pageup ? -1 : 1); return; }
        }
        // ENHANCEMENT (message_log): the wheel over the message window (game x 8-311, rows 181-198
        // - the panel's rows 41-58, the same mapping a click uses) and Page Up / Page Down in play
        // scroll the message log back and forward; drawing only (ScreenIndices' copy), the game's
        // bytes never move. Up / Page Up go back, a page is the window's 2 lines.
        if (Settings.MessageLog && play.Mode == PlayMode.Play)
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } w)
            {
                var wg = Display.I.ToGame(w.Position);   // the event's own position, the same field a real wheel event carries
                if (wg.X >= 8 && wg.X <= 311 && wg.Y >= 181 && wg.Y <= 198)
                {
                    play.ScrollMessageBack(w.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
                    return;
                }
            }
            if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Pageup }) { play.ScrollMessageBack(2); return; }
            if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Pagedown }) { play.ScrollMessageBack(-2); return; }
        }
        // the keyboard interrupt hands each key down to KeyDown ($B214) on the menus too (the ports interrupt stays
        // on, $607A/$ABD0): play has stopped there (EndPlay, $24F2), so only 'p' acts - it toggles the pause bit,
        // which the save keeps and a resume or a load obeys. Only the name box ($98 bit 7) holds keys back.
        if (e is InputEventKey { Pressed: true, Echo: false } nk && diskStage == DiskStage.Name) { DiskKey(nk); return; }
        if (e is InputEventKey { Pressed: true, Echo: false } dk && settingsDebug) { DebugKey(dk); return; }   // the DEBUG page: the keys type the note (Esc alone is BACK), nothing else sees them
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F1 }) { ToggleHelp(); return; }  // F1 does nothing in the original's play
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.O } && !MenuUp && play.Mode == PlayMode.Play && !play.State.Commander && (overheadOn || OverheadCan))
        { OverheadSet(!overheadOn); return; }                    // Wormie: O, the overhead view and back
        // easy_saves: F5 quick saves to file 22, F4 loads it back (F9 is taken: pause on focus loss)
        // (not in a Stuntin' race)
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F5 } && Settings.EasySaves && ScrTrack < 0) { QuickSave(); return; }
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F4 } && Settings.EasySaves && ScrTrack < 0) { QuickLoad(); return; }
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape } && settingsScreen is not null) { SettingsBack(); return; }   // settings: Esc = BACK
        if (QuickPickKey(e)) return;
        if ((brief is not null || ending is not null) && Bindings.Pressed(e) is { } early)
        {
            play.KeyDownBeforePlay((byte)early.Raw, (e as InputEventKey)?.ShiftPressed ?? false);   // only 'p' acts
            return;
        }
        if (play.State.Players > 1 && Bindings.Pressed2(e) is { } raw2) { if (raw2 >= 0) play.KeyDown((byte)raw2, n: 1); return; }   // player 2's own keys
        if (Bindings.Pressed(e) is { } action)
        {
            // the physical key, so shift does not change the key code: input.md's table is the
            // unshifted codes and shift is passed on to Keys.Down (the +$70 table)
            var k = e as InputEventKey;
            play.KeyDown((byte)action.Raw, k?.ShiftPressed ?? false, k?.CtrlPressed ?? false);
        }
    }

    /// <summary>Hold the left stick click (or Tab) in play: the quick pick strip; let go to use the lit item.
    /// Only while the game is in play, not on a screen or a menu, and not in a Stuntin' race.</summary>
    bool QuickPickKey(InputEvent e)
    {
        var down = e is InputEventJoypadButton { ButtonIndex: JoyButton.LeftStick } or InputEventKey { PhysicalKeycode: Key.Tab, Echo: false };
        if (!down) return false;
        var pressed = e is InputEventJoypadButton jb ? jb.Pressed : ((InputEventKey)e).Pressed;
        if (pressed && !quickPick.Open && options is null && confirm is null && !DiskUp && brief is null && ending is null && play.Mode == PlayMode.Play && ScrTrack < 0)
            quickPick.Show();
        else if (!pressed && quickPick.Open && quickPick.Hide() is { } raw)
            play.KeyDown(raw);
        return true;
    }

    /// <summary>A key going down (raw Amiga code), as the keyboard interrupt delivers it.</summary>
    public void KeyDown(byte raw)
    {
        if (diskStage == DiskStage.Name) { if (Pregame.Key(typedName, raw, 0)) NameDone(); return; }   // the name box's keys
        play.KeyDown(raw);
    }

    /// <summary>A left click at game-picture (x, y): the mouse (Display.ToGame, both looks) and the
    /// headless script both come here. Clicks outside the 320 x 200 picture are ignored.</summary>
    public void Click(int x, int y)
    {
        if (optionsB?.Up == true) return;                         // options design B: its own clicks (OptionsOverlay)
        if (relativeMouse) (x, y) = (mouseX, mouseY);              // in play the press is where the game's pointer is
        mouseX = Math.Clamp(x, 0, 319);
        mouseY = Math.Clamp(y, 0, 199);
        if (x < 0 || x >= 320 || y < 0 || y >= 200) return;
        if (ending is not null) { endClick = true; return; }      // the end screens: one click each
        if (soldierScreen is not null) { soldierClick = true; return; }   // $875A's WaitClick $AC84
        if (brief is not null)                                    // the briefing's click ($AC84): the mission again
        {
            RebriefNow();
            return;
        }
        if (afterFadeOut is not null) return;                     // the menu is fading out ($1F98): no clicks
        if (DiskClick(x, y)) return;                              // the disk menu, slot menu, name box
        if (confirm is not null)                                  // "Are you sure": Yes / No ($21FA)
        {
            if (Menus.Hit([confirm.Yes, confirm.No], x, y) is { } b) FadeOutThen(() => ConfirmChosen(b.Handler));
            return;
        }
        if (settingsScreen is not null)                           // SETTINGS over the menu: the page's buttons
        {
            if (Menus.Hit(settingsButtons!, x, y) is { } b)
            {
                if (b.Handler == Menus.CancelHandler)
                    SettingsBack();                               // BACK: a page goes to the front page, the front page closes
                else if (settingsDebug)                           // the DEBUG page's own rows (KIND, SAVE NOTE)
                    DebugClick(b.Handler);
                else if (settingsGroup is null && b.Handler == settingsDebugRow)   // the front page's DEBUG row: its own page, not a group
                {
                    settingsDebug = true;
                    DrawDebugPage();
                }
                else if (settingsGroup is { } g)                  // a group page's row: cycle the value and save it
                {
                    var menu = new SettingsMenu(ui);
                    var key = menu.Page(g).Rows[b.Handler - 1].Key;
                    if (key != SettingsMenu.KeysKey && SettingsValue(key) != ThreeDOnlyWord)   // the KEYS row only points at F2; a 3D ONLY row waits for the 3D world
                        SettingsApply(key, SettingsMenu.Next(key, SettingsValue(key)));   // the setter saves the cfg
                    DrawSettingsPage();                           // the row shows its new value at once
                }
                else if (b.Handler >= 1)                          // the front page: the group's own page
                {
                    settingsGroup = new SettingsMenu(ui).Groups[b.Handler - 1];
                    DrawSettingsPage();
                }
            }
            return;                                               // the options screen stands under it, whole
        }
        if (options is not null)                                  // IN GAME OPTIONS: the four buttons
        {
            if (manualOption is { } mb && Menus.Hit([mb], x, y) is not null)
            {
                ManualRequested?.Invoke();                        // MANUAL over the menu: nothing moves, nothing fades
                return;
            }
            if (settingsOption is { } sb && Menus.Hit([sb], x, y) is not null)
            {
                OpenSettings();                                   // SETUP: the page over the menu, nothing fades either
                return;
            }
            if (Menus.Hit(options.Buttons.Select(b => b.Button), x, y) is { } b)
            {
                var result = options.Buttons.First(o => o.Button == b).Result;
                FadeOutThen(() => OptionsChosen(result));
            }
            return;
        }
        // in play the pointer's y is the row within the panel ($E0), on the item table 92 rows
        // further down, on the map, log book and store the screen row (ClickY)
        play.Click(x, ClickY(y));
    }

    /// <summary>Headless verification (HUNTER_ITEMS): put count of an item in the pack, as picking
    /// it up would ($A2A4), so a script can reach a key or a screen a fresh game has no item for.</summary>
    /// <summary>ENHANCEMENT (the BOT, docs/bot-plan.md; HUNTER_BOT / run_game --bot): player 1's stick, keys and clicks from the
    /// Hunt brain, to watch it play in a window. This game only - a new game is the player's again.</summary>
    public void HandToBot()
    {
        var brain = new Hunt();
        if (System.Environment.GetEnvironmentVariable("HUNTER_ORDERS") is { Length: > 0 } script) { brain.Direct(script); GD.Print($"HUNTER: orders {script}"); }   // recording: the film's scene
        play.Pilot = new Bot(brain);
    }

    public void Give(int item, int count)
    {
        var s = play.State;
        var o = 0x28 + item * 32;
        s.Items[o] = (byte)(count >> 8); s.Items[o + 1] = (byte)count;
        Items.Carried(s);
        Vehicles.LoadWeapon(s, s.Entities.All[0]);
    }

    public override void _PhysicsProcess(double delta)
    {
        Frame();
        // a pass that opened a screen (the log book, the drone's view, the map) frees the captured mouse now, not at the
        // next frame's start: a click in between was read at the play pointer and missed (the agent playtest's first clicks)
        if (!scripted && !IsQueuedForDeletion()) PlayMouse();          // (not a view that just handed over to the title: it would capture the mouse under the title)
    }

    /// <summary>Checks: HUNTER_SAVE_STATE=blank|file saves the whole game state (SaveState) on the first frame in play at or
    /// after that blank; HUNTER_LOAD_STATE=file loads one on the first frame in play - the run carries on from there.</summary>
    void StateSaveLoad()
    {
        if (play.Mode != PlayMode.Play) return;
        System.Type[] Statics() => [.. typeof(Play).Assembly.GetTypes(), typeof(ScrLeagueRun)];
        if (!stateLoaded && System.Environment.GetEnvironmentVariable("HUNTER_LOAD_STATE") is { Length: > 0 } load)
        {
            stateLoaded = true;
            SaveState.Load(load, play, Statics());
            GD.Print($"HUNTER: state loaded from {load} at blank {play.State.BlankCount}");
        }
        if (!stateSaved && System.Environment.GetEnvironmentVariable("HUNTER_SAVE_STATE")?.Split('|') is [var at, var file]
            && int.TryParse(at, out var blank) && play.State.BlankCount >= blank)
        {
            stateSaved = true;
            SaveState.Save(file, play, Statics());
            GD.Print($"HUNTER: state saved to {file} at blank {play.State.BlankCount}");
        }
    }
    bool stateLoaded, stateSaved;

    /// <summary>One frame: the blank, then a pass of the main loop (or the screen that is up).</summary>
    public void Frame()
    {
        live?.Pump(LiveRun);                               // development only: HUNTER_LIVE's commands (GameView.Live.cs)
        LiveWatch();
        if (LiveFrozen())
        {
            if (DaySpeed > 0 && real3d is not null && InPlay) { play.DayTestLight(); Real3DFrame(); }   // the day test: the world stands, the clock, its light and the picture go on
            return;
        }
        StateSaveLoad();
        if (ScrTrack >= 0 && ScrLeagueRun.Over(play.State)) { QuitToTitle?.Invoke(AfterGame.Menus); return; }   // STUNTIN': the race done, back to the league
        if (Refinery.Over(play.State)) { QuitToTitle?.Invoke(AfterGame.Menus); return; }   // Wormie won or lost: back to its level screen, with two players to the menus
        if (!scripted) { TrackMouse(); Hover(); }   // $C77C: the pointer moves every blank
        play.HasSecondView = false;                            // mp_views: true again only if his pass draws this frame
        var rgb = frame;
        var rgb2 = frame2;                                     // the right half's picture (players = 2)
        bool inPlay = false, covered = false;
        InPlay = false;
        if (real3dSprite is not null) real3dSprite.Visible = false;   // only play shows the 3D view
        if (real3d is not null) real3d.Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;   // nor draws it unseen (Real3DFrame turns it back on)
        if (panelGpu is not null) panelGpu.Visible = false;           // (and the card's panel)
        if (mapMarks is not null) mapMarks.Visible = false;           // (and its overlay map)
        if (overOverlay is not null) overOverlay.Visible = false;     // (and the overhead view's marks)
        if (real3d is not null && !scripted)                         // NEW, not the original: Q / E turn the 3D view
        {                                                            // round the player (1.8 degrees a frame), Z back to north
            if (Input.IsKeyPressed(Key.Q)) real3d.Yaw += Mathf.Pi / 100;
            if (Input.IsKeyPressed(Key.E)) real3d.Yaw -= Mathf.Pi / 100;
            if (Input.IsKeyPressed(Key.Z)) real3d.Yaw = 0;
        }
        if (real3d is not null && !Demo && play.State.Entities.All[0] is var me0 && ScrDrive.Takes(play.State, me0, 0) && real3d.Gpu.Ready)
        {
            var v = Input.IsKeyPressed(Key.V);                       // V: the in-car view / the chase camera
            if (v && !viewKey) { inCar = !inCar; if (!scripted) Settings.ScrChase = !inCar; }   // the player's choice kept; a check's own is not
            viewKey = v;
            scrCameraDue = true;                                     // the camera is placed after the card's upload (Real3DFrame)
        }
        else if (chasing && real3d is not null)                      // out of the car: the game's own camera again
        {
            chasing = false; real3d.Free = null; real3d.Roll = 0;
            real3d.Gpu.NearCamera = null; real3d.Gpu.HideSelf = false; real3d.Gpu.HideDriver = false; real3d.Gpu.HideOwnGlass = false; real3d.NearScale = 1; ScrDrive.Listener = null;
        }
        if (real3d is not null && Demo && Settings.DemoCamera)       // DEMO CAMERA: MOVING - the attract's camera turns by itself
        {
            var was = (demoCamera ??= new DemoCamera()).Playing;
            real3d.Yaw = (float)demoCamera.Yaw(play.State);
            if (demoCamera.Playing != was) GD.Print($"HUNTER: demo camera {demoCamera.Playing} at frame {Audio.Frame}");   // a run's log shows each shot
            real3d.CloseUp = play.State.InsideView ? 1 : (float)demoCamera.Scale;   // the car's close-up (indoors: the game's own camera)
        }
        else if (real3d is not null) real3d.CloseUp = 1;
        if (real3d is not null && spin3d != 0) real3d.Yaw += spin3d;  // recording only: HUNTER_SPIN turns the 3D view by itself
        if (real3d is not null && sway3d.Turn != 0)                   // recording only: HUNTER_SWAY, a slow swing to each side and back
            real3d.Yaw = sway3d.Turn * Mathf.Sin(Mathf.Tau * play.State.BlankCount / (50f * sway3d.Seconds));
        if (real3d is not null && play.Pilot is Bot bot)             // the bot turns the view itself (Hunt.TurnView): the 3D view follows it,
        {                                                            // by its unrounded angle when that is the game's (the byte steps 1, 2, 1, 1, 2: a stutter)
            var fine = bot.Brain is Hunt hunt && (byte)((int)Math.Round(hunt.View) & 0xFF) == play.State.ViewAngle1 ? hunt.View : play.State.ViewAngle1;
            real3d.Yaw = (float)(-fine / 256 * Mathf.Tau);
        }
        else play.State.ViewAngle1 = real3d is not null && !scripted && !Demo && play.Mode == PlayMode.Play   // his stick follows the turned view (live play only:
            ? (byte)Math.Round(-real3d.Yaw / (2 * Mathf.Pi) * 256) : (byte)0;                    // the demo's recorded input and the showcase's spin stay as they are)
        if (ending is not null) EndFrame(rgb);
        else if (soldierScreen is not null) SoldierFrame(rgb);
        else if (brief is not null) BriefFrame(rgb);
        else if (options is not null || confirm is not null || DiskUp)
        {
            ScreenFrame(rgb);
        }
        else
        {
            var j = LiveJoy() ?? (scripted ? (Autopilot() ?? scriptJoy) : JoystickInput.Read());
            var j2 = scripted ? default : JoystickInput.Read2();          // mp_two_soldiers: player 2's own keys (the script drives player 1 only)
            var (zoomOut, zoomIn) = scripted ? (scriptZoomOut, scriptZoomIn) : JoystickInput.Zoom();
            var lean = scripted ? scriptLean : JoystickInput.Lean();   // STICK STEERING: the pad stick's sideways lean in 16ths (the rules ignore it unless the setting is on; a script's lean verb)
            if (quickPick.Open) { j = default; lean = 0; (zoomOut, zoomIn) = (false, false); }   // choosing: the soldier stands still
            if (play.State.Commander && !overheadOn && play.Mode == PlayMode.Play) OverheadSet(true);   // the command game: the overhead view from the first frame
            if (overheadOn) { if (play.Mode == PlayMode.Play) OverheadStep(j, zoomOut, zoomIn); j = default; lean = 0; (zoomOut, zoomIn) = (false, false); }   // overhead: the stick slides the view
            try
            {
                var held = SlowmoHold();                                 // HUNTER_SLOWMO: a picture between two blanks, no blank, no pass
                play.State.Briefing = !scripted && play.State.Commander && !overBriefed && play.State.Sortie is { Brief.Length: > 0 };   // a mission's briefing is up: the world waits (Play.UpdateEntities), the passes that draw go on
                if (!held) play.VerticalBlank(j, zoomOut, zoomIn, j2, lean);
                // a screen (map, log book, item table: rules/Screens.cs) waits for its click
                // (Play.Click); no pass runs meanwhile
                if (!held && play.Mode == PlayMode.Play && !play.Waiting && !play.Paused && !play.Quit)   // Waiting: a visit's fade to black ($4758); Paused: PauseLoop $34E2 runs no pass; Quit: MainLoop has left ($2586) - a pass after StopPlay's fade spawned the grid round the camera into the freed player slot
                {
                    play.Update();
                    if (traceDemo && play.State.BlankCount % 100 < 7)             // HUNTER_TRACE_DEMO: the man's state about every 100 blanks
                    {
                        var p = play.State.Entities.All[0];
                        GD.Print($"HUNTER: trace blanks {play.State.BlankCount}: at {p.UW(0x4A)},{p.UW(0x4E)} type {p.W(4):X2} inside {play.State.InsideView} energy {play.State.Energy} paint {play.PaintView}");
                    }
                    // split-draw (rules/Play.cs PaintView, docs/split-draw.md): the card draws this
                    // pass's view, so the flat painting is skipped and the pass walks its game work
                    // alone - indoors too (the card draws the room) - not while the showcase opens on
                    // the flat picture.
                    play.PaintView = !(real3d is not null && (cinema is not null || !showcase)) && !noPaint;   // cinema too: the card draws every pass, never the flat picture
                    play.Draw();
                    play.SecondView = split;                              // lead: the game never switched it on (the tests did)
                    play.State.ViewAngle2 = split ? (byte)0x80 : (byte)0;   // mp_view_finish: the seams at $80 are fixed - player 2's own camera faces south - his half of a split screen is his view, not a clone of player 1's
                    play.DrawSecondView();                                // ENHANCEMENT (mp_views): player 2's own picture (players = 2 only)
                    if (Hunter.Settings.SoundPosition && Audio.Instance is { } audio)
                        for (var ch = 0; ch < 4; ch++)
                        {
                            // sound_position: the owner's Persp screen x (Objects.cs $613) over the
                            // 320-wide screen; player (owner 0) and behind-camera owners centre.
                            var owner = play.State.Channels.Owner(ch);
                            float pan = 0;
                            if (owner != 0 && play.State.Entities.All[owner / EntityTable.Size] is { Alive: true } e)
                            {
                                var zz = (short)(e.W(0x5A) + 0x100);
                                if (zz > 0)
                                {
                                    // as Objects.Persp: x << 8 kept 32-bit, divs.w's quotient is the LOW word
                                    var sx = (short)M68.Divs(e.W(0x56) << 8, zz) + play.State.Camera.CentreX;
                                    pan = Math.Clamp((sx - play.State.Camera.CentreX) / (float)play.State.Camera.CentreX, -1f, 1f);
                                }
                            }
                            audio.SetPan(ch, pan);
                        }
                }
                play.SmoothPicture();                                    // with the card: only the in-between camera (it reads the records itself)
                if (real3d is not null) Real3DFrame();                   // once a frame (a second call here doubled the pieces' clock): the camera moves smoothly
            }
            catch (System.NotSupportedException e)
            {
                // A path of the original not ported yet (later milestones): say so once, keep running.
                if (unported.Add(e.Message)) GD.PushWarning("HUNTER: not ported yet: " + e.Message);
            }
            frames++;
            if (play.Convoy is { Log.Count: > 0 } convoyLog) { foreach (var line in convoyLog.Log) GD.Print("HUNTER_CONVOY: " + line); convoyLog.Log.Clear(); }
            if (Log)
            {
                var p = play.State.Entities.All[0];
                if (p.W(4) != lastType || frames % 50 == 0)
                    GD.Print($"HUNTER frame {frames}: player type {p.W(4):X2} at {p.UW(0x4A):X4},{p.W(0x4C)},{p.UW(0x4E):X4} speed {p.W(0x3E)} fuel {p.W(0x34)}");
                lastType = p.W(4);
            }
            if (play.Quit && !quitHandled) { quitHandled = true; quitting = true; PlaytestNode()?.Hold(); if (!scripted) pausedShot = GetViewport().GetTexture().GetImage(); play.BeginEndPlay(); }   // Esc or the panel's QUIT ($2586): the fade-out's blanks run as frames; Hold keeps this moment for the DEBUG note - the picture is still play, the save works (no menu up yet)
            else if (quitting && !play.Ending) { quitting = false; Quit(); }
            // the card's view and panel cover the whole screen, one player: the processor's picture would only sit under them
            covered = real3dSprite is { Visible: true } && (cinema is not null || panelGpu is { Visible: true }) && rgb2 is null;   // cinema: the 3D view alone covers the whole screen (no panel)
            if (!covered) PlayFrame(rgb);
            inPlay = true;
            InPlay = true;
            if (showcase && real3d is not null) ShowcaseStep();
            else if (cinema is not null && real3d is not null) CinemaStep();   // HUNTER_CINEMA: the same place in the frame, its own timing
            else if (missileRide > 0 && real3d is not null) MissileRideStep();     // HUNTER_MISSILE_RIDE
        }
        // mp_views: the right half - player 2's own picture when his pass drew this frame,
        // otherwise the same screen as the left. A screen that belongs to no player (the
        // briefing, the soldier screen, the options, the ending - the original showed them
        // whole) is a plain copy, so neither half goes stale or black.
        if (rgb2 is { } r2)
        {
            if (inPlay) FillSecondFrame(r2, rgb);
            else Array.Copy(rgb, r2, rgb.Length);
        }
        if (covered) return;
        image.SetData(320, 200, false, Image.Format.Rgb8, rgb);
        texture.Update(image);
        if (rgb2 is { } second && secondImage is { } si && secondTexture is { } st)
        {
            si.SetData(320, 200, false, Image.Format.Rgb8, second);
            st.Update(si);
        }
    }

    /// <summary>The right half's picture (mp_views): player 2's own screen when his pass drew
    /// this frame, a copy of player 1's picture otherwise (a screen is up, a visit's wait) - no
    /// stale half. The pointer stays out of it: clicking into a half is a later piece.</summary>
    void FillSecondFrame(byte[] rgb2, byte[] rgb)
    {
        if (!play.HasSecondView) { Array.Copy(rgb, rgb2, rgb.Length); return; }
        var screen = play.Screen2;
        for (var p = 0; p < screen.Length; p++)
        {
            var c = screen[p];
            rgb2[3 * p] = (byte)((c >> 8 & 15) * 17);
            rgb2[3 * p + 1] = (byte)((c >> 4 & 15) * 17);
            rgb2[3 * p + 2] = (byte)((c & 15) * 17);
        }
    }

    /// <summary>The game's picture (Play.Screen: the view, the panel, or the screen that is up),
    /// with the mouse pointer over it - the original moves pointer sprite 0 every blank, in play too.</summary>
    void PlayFrame(byte[] rgb)
    {
        var screen = play.Screen();
        for (var p = 0; p < screen.Length; p++)
        {
            var c = screen[p];
            rgb[3 * p] = (byte)((c >> 8 & 15) * 17);
            rgb[3 * p + 1] = (byte)((c >> 4 & 15) * 17);
            rgb[3 * p + 2] = (byte)((c & 15) * 17);
        }
        // in play the pointer moves over the panel only ($E0 = the row within the panel, $60CE), so
        // its screen row is 140 + the panel row (a mouse above the border sits at the panel's top,
        // which is also what opens the item table). On a screen showing it follows the mouse.
        var py = PointerRowDrawn();
        if (PointerShown()) Pointer.Draw(rgb, pointer, pointerColour, mouseX, py);    // hidden while the quick pick is up
    }

    /// <summary>The in-game options screen / the confirm: the menu picture in the menus' palette
    /// bank 5, faded in ($2164 ShowMenuWaitFadeRun), with the pointer over it.</summary>
    void ScreenFrame(byte[] rgb)
    {
        screenFade?.Tick();
        if (afterFadeOut is not null && screenFade?.Busy != true)       // the fade-out is over: the handler runs
        {
            var run = afterFadeOut;
            afterFadeOut = null;
            run();
            if (diskScreen is null && confirm is null && options is null) return;   // back in play
        }
        OptionsB();
        if (diskStage == DiskStage.Name) NameBoxFrame();
        if (settingsDebug) DebugPageFrame();                      // the DEBUG page: the note's cursor blinks, as the name box's
        var screen = settingsScreen ?? diskScreen ?? confirm?.Screen ?? options!.Screen;
        DrawScreen(rgb, screen, i => screenFade?.Colour(i) ?? data.PaletteBanks[5][i]);
        Pointer.Draw(rgb, pointer, pointerColour, mouseX, mouseY);
    }

    /// <summary>Options design B: up whenever the options screen itself is the one showing (after the quit, or back from
    /// Quit Game's "No" or the disk menu), not while a choice's fade-out runs.</summary>
    void OptionsB()
    {
        var want = !scripted && options is not null && confirm is null && !DiskUp && settingsScreen is null && brief is null && afterFadeOut is null;
        if (!want || optionsB?.Up == true) return;
        if (optionsB is null)
        {
            optionsB = new OptionsOverlay { Blocked = () => (GetParent() as Main)?.ManualUp == true };
            AddChild(optionsB);
            optionsB.Chosen += OptionsBChosen;
        }
        optionsB.Open(pausedShot, new OptionsPanel(new SettingsMenu(ui), SettingsValue, Settings.Renderer == "3d"),
            options!.Screen, data.PaletteBanks[5], ui, pointer, pointerColour);
    }

    /// <summary>What design B's menu chose: a setting (applied and saved at once, as the settings pages do), the key
    /// page, or one of the original's four choices - run by the original's own handlers after its fade-out
    /// ($1F98), the menu covering that fade and closing as the handler runs.</summary>
    void OptionsBChosen(object answer)
    {
        if (answer is not OptionsPanel.Result r) return;
        if (afterFadeOut is not null) return;                    // a choice is already fading out
        switch (r.Kind)
        {
            case OptionsPanel.Outcome.Changed:
                SettingsApply(r.Key!, r.Value!);
                break;
            case OptionsPanel.Outcome.OpenKeys:
                (GetParent() as Main)?.ToggleRebind();
                break;
            case OptionsPanel.Outcome.Preset:                          // every setting at once (OptionsPanel.AsItWasPage / NewPage)
                if (r.Value == OptionsPanel.AsItWasPage) ApplyAsItWas(play); else ApplyNew(play);
                break;
            default:
                var result = r.Kind switch
                {
                    OptionsPanel.Outcome.Resume => AfterQuit.Resume,
                    OptionsPanel.Outcome.Rebrief => AfterQuit.Rebrief,
                    OptionsPanel.Outcome.DiskOperation => AfterQuit.DiskOperation,
                    _ => AfterQuit.QuitGame,
                };
                FadeOutThen(() => { optionsB?.Close(); OptionsChosen(result); });
                break;
        }
    }

    /// <summary>A 320 x 200 indexed screen through 16 colours (a fade's or a bank's).</summary>
    void DrawScreen(byte[] rgb, IndexedScreen screen, System.Func<int, ushort> colour)
    {
        var lut = screenLut;
        for (var i = 0; i < 16; i++)
        {
            var c = colour(i);
            lut[3 * i] = (byte)((c >> 8 & 15) * 17);
            lut[3 * i + 1] = (byte)((c >> 4 & 15) * 17);
            lut[3 * i + 2] = (byte)((c & 15) * 17);
        }
        for (var p = 0; p < screen.Pixels.Length; p++)
        {
            var c = 3 * (screen.Pixels[p] & 15);
            rgb[3 * p] = lut[c]; rgb[3 * p + 1] = lut[c + 1]; rgb[3 * p + 2] = lut[c + 2];
        }
    }

    /// <summary>A menu-like screen is up: the options screen, the confirm, the disk menus, a briefing or
    /// the end screens. There the pad's sticks move the pointer and A clicks.</summary>
    bool padPointer;
    Vector2 lastOs;
    bool MenuUp => options is not null || confirm is not null || DiskUp || brief is not null || ending is not null || soldierScreen is not null;

    // the play pointer moves by the mouse's MOVEMENT, as the original's does (port gap, playtest note 5)
    bool relativeMouse;
    Vector2 relMove;

    /// <summary>In play the original's pointer is relative: each blank adds the mouse counters' change to $DE/$E0 and
    /// clamps to the panel ($C794-$C7D8, mode 3's limits); entering play it keeps the menus' row, clamped, + 2
    /// ($250C, Play.cs). An absolute Windows cursor over the 3D view read as the panel's top row and opened the item
    /// table at once ($34C0). So while play runs the window holds the cursor (captured) and the pointer moves by the
    /// movement, in game pixels; leaving play puts the Windows cursor where the game's pointer is.</summary>
    /// <summary>The screen row the pointer is drawn at: in play the panel's (140 + its row), on a screen the mouse's.
    /// ENHANCEMENT: in the attract demo it is drawn at the screen's bottom edge, out of the way - the
    /// picture only, the game's own pointer is untouched.</summary>
    /// <summary>The panel's pointer is drawn: not while the quick pick is up, and not while the overhead view's own crosshair
    /// is in the view - parked on the bottom row it showed there as a second pointer.</summary>
    bool PointerShown() => !quickPick.Open && !(overheadOn && !Demo && play.Mode == PlayMode.Play && mouseY < Play.PanelTop);
    int PointerRowDrawn() => play.Mode != PlayMode.Play ? mouseY : Demo || overheadOn && mouseY < Play.PanelTop ? 199 : Math.Max(mouseY, Play.PanelTop);

    bool PlayMouse()
    {
        var want = play.Mode == PlayMode.Play && !MenuUp && !scripted && !split && !overheadOn && GetWindow().HasFocus();
        if (want != relativeMouse)
        {
            relativeMouse = want;
            relMove = Vector2.Zero;
            if (want)
            {
                Input.MouseMode = Input.MouseModeEnum.Captured;
                mouseX = play.State.PointerX;
                mouseY = Play.PanelTop + play.State.PointerY;
            }
            else
            {
                Input.MouseMode = Input.MouseModeEnum.Hidden;
                var o = Display.I.ToGame(Vector2.Zero);
                var s = Display.I.ToGame(Vector2.One) - o;                      // game pixels per window pixel
                Input.WarpMouse(new Vector2((mouseX - o.X) / s.X, (mouseY - o.Y) / s.Y));
            }
        }
        if (!relativeMouse) return false;
        var g = Display.I.ToGame(Vector2.One) - Display.I.ToGame(Vector2.Zero);
        var d = new Vector2(relMove.X * g.X, relMove.Y * g.Y);
        var dx = (int)d.X; var dy = (int)d.Y;                                   // whole game pixels; the rest carries over
        relMove -= new Vector2(dx / g.X, dy / g.Y);
        mouseX = Math.Clamp(mouseX + dx, 0, 319);
        mouseY = Math.Clamp(mouseY + dy, Play.PanelTop, 199);
        return true;
    }

    void TrackMouse()
    {
        if (PlayMouse()) return;
        if (!scripted && !GetWindow().HasFocus()) return;                 // another window has the mouse: the pointer stays where it was
        if (MenuUp && Input.GetConnectedJoypads().Count > 0)
        {
            float ax = Input.GetJoyAxis(0, JoyAxis.LeftX) + Input.GetJoyAxis(0, JoyAxis.RightX),
                  ay = Input.GetJoyAxis(0, JoyAxis.LeftY) + Input.GetJoyAxis(0, JoyAxis.RightY);
            if (Mathf.Abs(ax) > 0.3f || Mathf.Abs(ay) > 0.3f)
            {
                mouseX = Math.Clamp(mouseX + (int)Math.Round(ax * 4), 0, 319);
                mouseY = Math.Clamp(mouseY + (int)Math.Round(ay * 4), 0, 199);
                padPointer = true;
                lastOs = GetViewport().GetMousePosition();
                return;
            }
        }
        var os = GetViewport().GetMousePosition();
        if (padPointer && os == lastOs) return;           // the pad moved the pointer; the real mouse has not
        padPointer = false;
        var p = ToGame(os);                                               // split: the half under the mouse
        mouseX = Math.Clamp((int)p.X, 0, 319);
        mouseY = Math.Clamp((int)p.Y, 0, 199);
    }

    /// <summary>The move without the press ($C77C): the game's pointer ($DE/$E0) follows the real
    /// mouse every frame, so hovering alone opens the item table at the panel's top, highlights
    /// the item under the pointer on the table and closes it below. The same y conversion as a
    /// click; the rules clamp to each screen's limits. While the options screen or the confirm
    /// shows the pointer is the shell's: their clicks hit the buttons by position, no $DE/$E0.</summary>
    void Hover()
    {
        if (options is not null || confirm is not null || DiskUp) return;
        if (overheadOn && play.Mode == PlayMode.Play) { play.Mouse(mouseX, Math.Max(1, ClickY(mouseY))); return; }   // overhead: the free pointer crossing the panel's top row opens no item table
        play.Mouse(mouseX, ClickY(mouseY));
    }

    /// <summary>The y a click or a hover passes to the rules: in play the row within the panel
    /// ($E0 = screen row - 140, clamped to the panel's top - which is what opens the item
    /// table), on the item table 92 rows further down, elsewhere the screen row.</summary>
    int ClickY(int y) => play.Mode == PlayMode.Screen
        ? (play.Screens.Routine == ItemTableRoutine ? Math.Max(0, y - ItemTableTop) : y)
        : Math.Max(0, y - Play.PanelTop);

    /// <summary>The quit's PlayGameEnd ($24D6: GameToSoldier, ResetChannels, StopPlay's 29-blank
    /// fade out - Play.BeginEndPlay, its blanks run as frames) is over: whatever $23D6-$23F0 picks: the debrief, the disk
    /// menu, or - the usual - the in-game options screen ($2164).</summary>
    void Quit()
    {
        if (play.State.DemoMode)   // $23D6 bmi $2402: rts to RunDemo
        {
            GD.Print($"HUNTER: demo over at frame {Audio.Frame}");   // a recording's end frame
            QuitToTitle?.Invoke(AfterGame.DemoOver);
            return;
        }
        options = play.InOptions();
        if (options is not null)
        {
            FadeIn();
            var added = options.Buttons.Select(o => o.Button).ToList();
            var menus = new Menus(ui, data.Directory);
            settingsOption = menus.SetupButton(options.Screen, added);   // the shell's SETUP button, always (the only way to the
            added.Add(settingsOption);                            // settings), drawn with the menus' own DrawMenuItem below the last
                                                                  // real one - and MANUAL, when wanted, below it
            manualOption = menus.ManualButton(options.Screen, added);
        }
        else if (play.EndGame() is { } end) StartEnd(end);       // the debrief's screens (Games.Debrief)
        else if (play.SaveRequested) OpenDisk();                 // SAVE+QUIT: straight to the disk menu
    }

    /// <summary>The end screens: each EndScreen $97E2 plays its song (d7), shows its message and
    /// the soldier panel, waits for a click and fades out ($9808 bra $6948); the last one's
    /// destination decides what comes after.</summary>
    void StartEnd(GameEnd end)
    {
        ending = end;
        endAt = 0;
        endPhase = 0;
        endFade = new Fade();
        EndBank();
        endFade.FadeTo(15);
        PlayEndSong();
    }

    /// <summary>The bank the shown end screen fades in through: the briefing screens' bank 6 ($8818's), or the
    /// epic picture's own colours (bank 4, $9750).</summary>
    void EndBank() =>
        endFade!.SetBank(ending!.Screens[Math.Min(endAt, ending.Screens.Count - 1)].Bank ?? data.PaletteBanks[6]);

    void PlayEndSong()
    {
        var song = ending!.Songs[Math.Min(endAt, ending.Songs.Count - 1)];
        if (song >= 0) Audio.Instance?.Music(song);              // -1: the epic picture keeps the song
    }

    void EndFrame(byte[] rgb)
    {
        endFade!.Tick();
        if (endPhase == 0 && endClick) { endClick = false; endPhase = 1; endFade.FadeTo(0); }
        else if (endPhase == 1 && !endFade.Busy)
        {
            endPhase = 0;
            if (++endAt >= ending!.Screens.Count) { FinishEnd(); return; }
            PlayEndSong();
            EndBank();
            endFade.FadeTo(15);
        }
        DrawScreen(rgb, ending!.Screens[Math.Min(endAt, ending.Screens.Count - 1)], endFade.Colour);
    }

    /// <summary>The screens are over, GameSequence's tail ($23AA -> $23BE StartAfterLoad):
    /// StopMusicAndCheck ($B00A) stops the end screens' song, then $23CA PreMissionSoldier $86F2
    /// - a usable record ($867E) goes straight to the next briefing, the shell's StartBriefing;
    /// a rejected one takes $23CE's bmi: first the soldier's own screen $875A, then $2404's
    /// title. Title ($2404) and Menus ($975C, or Quit Game's $9064) go back to the shell.</summary>
    void FinishEnd()
    {
        var after = ending!.After;
        ending = null;
        endFade = null;
        Audio.Instance?.Music(-1);                               // $23BE: bsr StopMusicAndCheck $B00A
        if (after == AfterGame.Briefing && play.State.Soldier.Valid) StartBriefing();   // $86F2: panel + briefing
        else if (after == AfterGame.Briefing) StartSoldierScreen();                     // $23CE bmi -> $875A first
        else QuitToTitle?.Invoke(after);                                                // $2404 / $975C / $9064
    }

    /// <summary>ViewSoldier $875A: SoldierScreenSetUp $8776 (the soldier panel, top row 0),
    /// FadeIn $8750, then one click ($AC84 WaitClick) and the fade to black $876C. After it
    /// $23CE's bmi goes to $2404 - the title, which Main shows.</summary>
    void StartSoldierScreen()
    {
        soldierScreen = new IndexedScreen();
        Pregame.SoldierScreen(soldierScreen, ui, data.Main, play.State.Soldier);        // $8776 + $8812
        soldierFade = new Fade();
        soldierFade.SetBank(data.PaletteBanks[6]);                                       // $8776/$8780
        soldierFade.FadeTo(15);                                                          // $8750 FadeIn
    }

    /// <summary>The soldier's own screen, faded in through bank 6, pointer over.</summary>
    void SoldierFrame(byte[] rgb)
    {
        soldierFade!.Tick();
        if (soldierClick) { soldierClick = false; soldierFade.FadeTo(0); }               // $AC84, then $876C
        else if (!soldierFade.Busy && soldierFade.Level == 0)
        {
            soldierScreen = null; soldierFade = null;
            QuitToTitle?.Invoke(AfterGame.Title);                                        // $23CE bmi -> $2404
            return;
        }
        DrawScreen(rgb, soldierScreen!, i => soldierFade.Colour(i));
        Pointer.Draw(rgb, pointer, pointerColour, mouseX, mouseY);
    }

    /// <summary>ShowMenuWaitFadeRun ($1F94): the menu picture, faded in from black over palette
    /// bank 5, waiting for a click.</summary>
    void FadeIn()
    {
        screenFade = new Fade();
        screenFade.SetBank(data.PaletteBanks[5]);
        screenFade.FadeTo(15);
    }

    /// <summary>A menu click ($1F98-$1F9C, every ShowMenuWaitFadeRun menu): the handler is pushed, the
    /// screen fades out to 0, then the handler runs.</summary>
    void FadeOutThen(Action run)
    {
        if (screenFade is null) { run(); return; }
        screenFade.FadeTo(0);
        afterFadeOut = run;
    }

    Action? afterFadeOut;

    /// <summary>SETUP: the settings screen's front page (the groups) over the options screen. The
    /// page draws onto its own screen (ScreenFrame picks it first), so the options screen's own
    /// pixels stay whole for the close. Nothing fades: the game is not running either way (the
    /// options screen's own freeze).</summary>
    void OpenSettings()
    {
        settingsGroup = null;
        DrawSettingsFront();
    }

    /// <summary>The group we are on; null = the front page.</summary>
    string? settingsGroup;

    /// <summary>The DEBUG page (the play-test note) is up: its own page over the options screen.</summary>
    bool settingsDebug;

    /// <summary>The front page's DEBUG row: its handler, one past the groups (so not a group
    /// itself); -1 = the row is not shown (no Playtest: not a play-test session).</summary>
    int settingsDebugRow = -1;

    /// <summary>The DEBUG page's kinds, in click order.</summary>
    static readonly string[] DebugKinds = ["BUG (GAMEPLAY)", "BUG (LOOKS)", "SOUND", "IDEA", "NOTE"];

    /// <summary>The words' length (keystrokes) and how many letters the page shows: the last part when long, all kept.</summary>
    const int WordsMax = 200, WordsShown = 24;

    string debugKind = DebugKinds[0];
    readonly Pregame.TypedLine debugWords = new() { Left = WordsMax };   // the name box's own line, empty
    string debugSaved = "";                                       // "SAVED AS MARK N", on the page after a save
    int debugFrames;                                              // the cursor's blink, as the name box's nameFrames

    void DrawSettingsFront()
    {
        settingsScreen = new IndexedScreen();
        var menu = new SettingsMenu(ui);
        var debug = PlaytestNode() is not null && options is not null;   // the DEBUG row: recording, and over the in-game options (Esc just held the moment)
        settingsDebugRow = debug ? menu.Groups.Count + 1 : -1;
        settingsButtons = menu.DrawFront(settingsScreen, debug ? "DEBUG" : null);
    }

    void DrawSettingsPage()
    {
        settingsScreen = new IndexedScreen();
        settingsButtons = new SettingsMenu(ui).Draw(settingsScreen, settingsGroup!, SettingsValue, inGame: true, threeD: Settings.Renderer == "3d");
    }

    /// <summary>The session's play-test recorder (Main.cs adds one on a real play: a window, or
    /// HUNTER_PLAYTEST) - the DEBUG row and its page show exactly when it is there.</summary>
    Playtest? PlaytestNode() => (GetParent() as Main)?.GetChildren().OfType<Playtest>().FirstOrDefault();

    /// <summary>The DEBUG page (the play-test note): KIND (a click cycles the five), NOTE with the
    /// name box's blinking cursor, SAVE NOTE, BACK - the settings pages' own layout (SettingsMenu.Place),
    /// so it reads like the other pages. SAVED AS MARK N sits under BACK once a note is saved.</summary>
    void DrawDebugPage()
    {
        settingsScreen = new IndexedScreen();
        DebugPageFrame();
    }

    /// <summary>The page once a frame while it is up, as the name box (NameBoxFrame): the words
    /// show their last part (all are kept), the cursor blinks every 4 frames.</summary>
    void DebugPageFrame()
    {
        debugFrames++;
        var words = System.Text.Encoding.ASCII.GetString(debugWords.ToArray());
        words = words.Length <= WordsShown ? words : words[^WordsShown..];
        var items = new System.Collections.Generic.List<(Ui.MenuItem Item, int Handler)>
        {
            (new Ui.MenuItem(0, 0, "DEBUG"), 0),
            (new Ui.MenuItem(0, 0, $"KIND: {debugKind}"), 1),
            (new Ui.MenuItem(0, 0, $"NOTE: {words}{(debugFrames / 4 % 2 == 0 ? "/" : " ")}"), 2),
            (new Ui.MenuItem(0, 0, "SAVE NOTE"), 3),
            (new Ui.MenuItem(0, 0, "BACK"), Menus.CancelHandler),
        };
        if (debugSaved.Length > 0) items.Add((new Ui.MenuItem(0, 0, debugSaved), 0));
        settingsButtons = new SettingsMenu(ui).Place(settingsScreen!, items);
    }

    /// <summary>The DEBUG page's keys: the name box's own typing ($B41A, Pregame.Key) - the words
    /// take every key down and nothing else sees it (the quick keys, the bindings, F1/F5/F4); Esc
    /// alone is BACK, as on the settings pages. Enter types nothing: SAVE NOTE is the button.</summary>
    void DebugKey(InputEventKey k)
    {
        if (k.PhysicalKeycode == Key.Escape) { SettingsBack(); return; }
        var key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
        var raw = key == Key.Backspace ? 0x41 : 0;                // $B41A's Backspace; Enter ($44) would end the name box's input
        var ascii = k.Unicode is > 0 and < 128 ? (int)k.Unicode : 0;
        Pregame.Key(debugWords, raw, ascii);                      // the return (the line full) only ends the name box's input
    }

    /// <summary>The DEBUG page's buttons: KIND cycles the five kinds; SAVE NOTE writes the held
    /// moment out (Playtest.SaveNote), the page says which mark and the words clear - a second
    /// note is a second mark of the same moment; NOTE itself is only the typed words.</summary>
    void DebugClick(int handler)
    {
        if (handler == 1)
        {
            debugKind = DebugKinds[(Array.IndexOf(DebugKinds, debugKind) + 1) % DebugKinds.Length];
            DrawDebugPage();
        }
        else if (handler == 3)
        {
            debugSaved = $"SAVED AS MARK {PlaytestNode()!.SaveNote(debugKind, System.Text.Encoding.ASCII.GetString(debugWords.ToArray()))}";
            debugWords.Clear(); debugWords.Left = WordsMax;       // the words clear, the moment stays held
            DrawDebugPage();
        }
    }

    /// <summary>BACK (the button, or Esc): a page (a group's, the DEBUG page) returns to the front
    /// page, the front page closes - and then the options screen is exactly as it was - nothing of
    /// it was redrawn while the pages were up.</summary>
    void SettingsBack()
    {
        if (settingsGroup is null && !settingsDebug)
            CloseSettings();
        else
        {
            settingsGroup = null;
            settingsDebug = false;
            DrawSettingsFront();
        }
    }

    /// <summary>A click's chosen display word, applied onto the shell's own Settings - whose
    /// setters save the cfg file as they set (godot/Settings.cs). The words are the rules table's
    /// (SettingsMenu.Values, which the click wrapped to); fullscreen applies at once.</summary>
    void SettingsApply(string key, string label)
    {
        ApplySetting(key, label, play);
        if (key == "scr_chase") inCar = label != "CHASE";
        if (key == "brightness") (GetParent() as Main)?.ApplyBrightness();   // the row says NOW: on screen at once, as F7 (it only saved, 11-11)
    }

    /// <summary>Recordings (HUNTER_RECORDED): every extra SettingsMenu.Recorded lists, set before anything starts - Main
    /// calls it ahead of the sound, whose extras (music in play, stereo, tails) are built once at launch.</summary>
    public static void ApplyRecorded()
    {
        // HUNTER_KEEP (run_game: the keys given with --set): those keep the settings file's value - a film can then compare one
        // extra on and off, or run without one (--set demo_camera=false: the original's fixed camera)
        var keep = (System.Environment.GetEnvironmentVariable("HUNTER_KEEP") ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        foreach (var (key, word) in SettingsMenu.Recorded) if (!keep.Contains(key)) ApplySetting(key, word, null);
        // HUNTER_SHADOWS=ORIGINAL|MORE|REAL: a recording's SHADOWS row instead of Recorded's (a check of one choice; a debug aid)
        if (System.Environment.GetEnvironmentVariable("HUNTER_SHADOWS") is { Length: > 0 } shadows) ApplySetting("own_shadows", shadows.ToUpperInvariant(), null);
        GD.Print("RECORDED SETTINGS " + string.Join(", ", SettingsMenu.Recorded.Select(r => $"{r.Key}={SettingsValue(r.Key)}")));
    }

    /// <summary>The first start's AS IT COULD BE (StartSequence): every extra SettingsMenu.AsItCouldBe lists, before
    /// the sound is built - as ApplyRecorded.</summary>
    /// <summary>The first start's tune screen (StartChoicePanel): a row's word, and setting it (no game runs yet).</summary>
    public static string SettingsValueOf(string key) => SettingsValue(key);
    public static void ApplyStartSetting(string key, string word) => ApplySetting(key, word, null);

    public static void ApplyAsItCouldBe()
    {
        foreach (var (key, word) in SettingsMenu.AsItCouldBe) ApplySetting(key, word, null);
    }

    /// <summary>The Windows test release's first start (export feature "modern_default"): no question - AS IT COULD BE (3D sharpness following the window, safest on another machine's card),
    /// with the sharks and subs whole too (left out of it only for the first start's box).</summary>
    public static void ApplyModernDefault()
    {
        ApplyAsItCouldBe();
        ApplySetting("sea_bodies", "WHOLE", null);
        GD.Print("MODERN DEFAULT " + string.Join(", ", SettingsMenu.AsItCouldBe.Keys.Append("sea_bodies").Select(k => $"{k}={SettingsValue(k)}")));
    }

    /// <summary>The settings' AS IT (MOSTLY) WAS: every row NEW changes back to the original's value, the first of its
    /// list (the 3D world off: the flat picture, after a restart). The window's own rows (3D sharpness, TV look,
    /// brightness) stay as the player has them: they have no original.</summary>
    static void ApplyAsItWas(Play? play)
    {
        foreach (var key in SettingsMenu.AsItCouldBe.Keys.Append("sea_bodies"))
        {
            if (key == "gpu_scale") continue;
            ApplySetting(key, SettingsMenu.Values.TryGetValue(key, out var v) ? v[0] : "OFF", play);
        }
    }

    /// <summary>The settings' NEW: every extra on, as ApplyModernDefault sets them at a release's first start - here with
    /// the running play, so what it reads at once changes at once.</summary>
    static void ApplyNew(Play? play)
    {
        foreach (var (key, word) in SettingsMenu.AsItCouldBe) ApplySetting(key, word, play);
        ApplySetting("sea_bodies", "WHOLE", play);
    }

    /// <summary>A row the 3D world draws, while it is off (SettingsMenu.ThreeDOnly).</summary>
    const string ThreeDOnlyWord = "3D ONLY";

    static void ApplySetting(string key, string label, Play? play)
    {
        if (SettingsMenu.Merged.ContainsKey(key))                    // a merged row (SettingsMenu.Merged): its step's parts, each as its own row was
        {
            foreach (var (part, word) in SettingsMenu.MergedParts(key, label)) ApplySetting(part, word, play);
            return;
        }
        switch (key)
        {
            case "look": Settings.Look = label.ToLowerInvariant(); break;
            case "brightness": Settings.Brightness = float.Parse(label, System.Globalization.CultureInfo.InvariantCulture); break;
            case "ground_look":                                                                              // read every frame (Real3DFrame)
                Settings.SunShading = label != "ORIGINAL";                                                  // a saved RELIEF / FULL (retired 11-01) reads as LIT
                break;
            case "ground_pattern": Settings.GroundPattern = label == "SPECKS"; break;                       // read every frame
            case "ground_colours": Settings.GroundColours = label == "BANDS"; break;                       // read every frame
            case "clouds": Settings.Clouds = label == "CLOUDS"; break;                                       // read every frame
            case "sky_look":
                Settings.SkySteps = Settings.SmoothLight = Settings.SkyTime = label == "SMOOTH";
                if (play is not null) { play.SkySteps = Settings.SkySteps; play.SmoothLight = Settings.SmoothLight; }   // handed to the RUNNING play (none yet: Recorded)
                break;
            case "sound_extras":
                Settings.SoundPosition = Settings.SoundTails = Settings.MusicInPlay = label == "ENHANCED";
                if (play is not null) Audio.Instance?.EnterPlay();                                           // the music in play now; the rest at the next start
                break;
            case "sound_voices": Settings.SoundVoices = Channels.SpareVoices = label == "MORE"; break;      // the next sound left out
            case "demo_camera": Settings.DemoCamera = label == "MOVING"; break;                              // read every frame of the demo
            case "demo_world": Settings.WildDemo = label == "WILD"; break;                                    // read as the next demo starts
            case "card_pieces": Settings.CardPieces = label != "ORIGINAL"; Settings.PiecesStay = label == "LASTING"; break;                            // read every frame
            case "own_colours": Settings.OwnColours = label == "AGA"; break;                                // read every frame
            case "glass": Settings.SeeThroughGlass = label == "SEE-THROUGH"; break;                         // read every frame
            case "sea_bodies": Settings.SeaBodies = label == "WHOLE"; break;
            case "planet": Settings.Planet = label == "ON"; break;                                           // at a new game (Play's planet)                                 // the models are baked at launch: the next start
            case "smooth_animation":                                                                         // the next pass (no game yet: a recording's settings)
                Settings.SmoothAnimation = label == "SMOOTH";
                if (play is not null) play.SmoothAnimation = Settings.SmoothAnimation;
                break;
            case "ground_cuts": Settings.GroundCuts = label == "2X" ? 2 : label == "4X" ? 4 : label == "8X" ? 8 : label == "16X" ? 16 : label == "32X" ? 32 : 1; break;   // read every frame
            case "haze": Settings.Haze = label == "BANDS" ? 1 : label == "FINE" ? 2 : 0; break;             // read every frame
            case "living_sea": Settings.LivingSea = label != "ORIGINAL"; Settings.SeaCycling = label == "CYCLING"; break;                               // read every frame
            case "view_distance": Settings.ViewDistance = label == "ORIGINAL" ? 7 : label == "ALL" ? 0 : int.Parse(label); if (play is not null) play.State.DroneMapRows = DroneMapRows(); break;   // read every frame; the drone's map from the next look on
            case "own_shadows": Settings.OwnShadows = label is "MORE" or "REAL"; Settings.RealShadows = label == "REAL"; if (play is not null) play.OwnShadows = Settings.OwnShadows; break;   // handed to the RUNNING play (Objects.cs:341; needs the sun - none at night/indoors)
            case "renderer": Settings.Renderer = label == "ON" ? "3d" : "software"; break;   // the next start builds the 3D view with it (Restart)
            case "gpu_scale": Settings.GpuScale = label switch { "1X" => 1, "2X" => 2, "4X" => 4, _ => 0 }; break;   // FollowScale applies it
            case "anti_alias": Settings.AntiAlias = label switch { "2X" => 2, "4X" => 4, "8X" => 8, _ => 0 }; break;   // FollowScale applies it
            case "fuller_world": Settings.FullerWorld = label == "SOME" ? 1 : label == "MORE" ? 2 : label == "LOTS" ? 3 : 0; break;
            case "more_objects": Settings.MoreObjects = label == "MORE"; break;
            case "finer_ground":                                                                          // read at a new game
                Settings.FinerGround = label == "ORIGINAL" ? 0 : 2;                                       // 2 points a cell at every word
                Settings.GroundRelief = label switch { "HILLS" => 1, "CLIFFS" => 2, "FINER" => 3, _ => 0 };   // RELIEF (FineGround.Reliefs): 2X 0, FINER 3 (the original's height)
                break;
            case "ground_seed": Settings.GroundSeed = label == "RANDOM" ? "random" : label == "LAST" ? "last" : "world"; break;   // read at a new game
            case "living_world": Settings.LivingWorld = label == "ON"; break;            // read at the next game
            case "leave_behind": Settings.LeaveBehind = label == "BEHIND"; if (play is not null && !play.State.DemoMode) play.LeaveBehind = Settings.LeaveBehind; break;   // read at each exit; never into the attract demo
            case "handling": Settings.WeightyHandling = label == "WEIGHTY"; if (play is not null && !play.State.DemoMode) play.WeightyHandling = Settings.WeightyHandling; break;   // how land vehicles drive; never the attract demo
            case "scr_opponent": Settings.ScrRailOpponent = label == "ORIGINAL"; break;   // read at the next race
            case "scr_drivers": Settings.ScrHunterDrivers = label == "HUNTER"; ScrLeagueRun.CastChanged(); break;   // the league's names and faces at once
            case "scr_chase": Settings.ScrChase = label == "CHASE"; break;       // a race's view switches at once (SettingsApply)
            case "analog_steering": Settings.AnalogSteering = label == "ANALOG"; if (play is not null && !play.State.DemoMode) play.AnalogSteering = Settings.AnalogSteering; break;   // input, not a look; never the attract demo
            case "hit_boxes": Settings.HitBoxes = label switch { "TURNED" => "turned", "SMALL BULLETS" => "small_bullets", _ => "original" }; if (play is not null && !play.State.DemoMode) { play.BulletBox = Settings.BulletBox; play.TurnedBoxes = Settings.TurnedBoxes; } break;   // new bullets, every bump from the next pass; never the attract demo
            case "far_view": Settings.FarView = label == "FAR"; if (play is not null) play.FarView = Settings.FarView; break;               // handed to the RUNNING play: draw bounds only, nothing is sized by it
            case "graves": Settings.Graves = label != "NONE"; Settings.VultureGraves = label == "WITH VULTURES"; if (play is not null) { play.Graves = Settings.Graves; play.VultureGraves = Settings.VultureGraves; } break;   // read at the next paid death / new grave
            case "a500_filter": Settings.A500Filter = label == "A500"; Audio.ApplyFilter(Settings.A500Filter); break;  // the filter itself, at once - F6's own call (Main.cs:127)
            case "drone_log": Settings.DroneLog = label == "ON"; if (play is not null && !play.State.DemoMode) play.DroneLog = Settings.DroneLog; break;   // the next look on
            case "message_log": Settings.MessageLog = label == "ON"; if (play is not null) play.MessageLog = Settings.MessageLog; break;   // handed to the RUNNING play: lines from now on are kept
            case "pause_on_focus_loss": Settings.PauseOnFocusLoss = label == "ON"; break;
            case "fullscreen":                                        // applies at once
                Settings.Fullscreen = label == "ON";
                DisplayServer.WindowSetMode(label == "ON" ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
                break;
            case "text_size": Settings.TextSizeIndex = label == "LARGE" ? 1 : label == "EXTRA LARGE" ? 2 : 0; break;
            case "players": Settings.Players = label == "2" ? 2 : 1; break;
            case "split_layout": Settings.SplitLayout = label == "STACKED" ? "stacked" : "side"; break;
        }
    }

    /// <summary>BACK (the button, or Esc): the page goes and the options screen is exactly as it
    /// was - nothing of it was redrawn while the page was up.</summary>
    void CloseSettings()
    {
        settingsScreen = null;
        settingsButtons = null;
        settingsGroup = null;
        settingsDebug = false;
    }

    /// <summary>A row's key -> its display text, from the shell's own Settings (the rules carry
    /// only the keys). A click wraps the text to its next word (SettingsMenu.Next) and
    /// SettingsApply sets it back; the keys row ignores both.</summary>
    static string SettingsValue(string key) =>
        SettingsMenu.ThreeDOnly.Contains(key) && Settings.Renderer != "3d" ? ThreeDOnlyWord
        : SettingsMenu.Merged.ContainsKey(key) ? SettingsMenu.MergedWord(key, PartValue)   // the step its parts all match, or CUSTOM
        : PartValue(key);

    /// <summary>A setting's own word, the 3D ONLY mark aside (a merged row reads its parts with it).</summary>
    static string PartValue(string key) => key switch
    {
        "look" => Settings.Look.ToUpper(),
        "renderer" => Settings.Renderer == "3d" ? "ON" : "OFF",
        "gpu_scale" => Settings.GpuScale == 0 ? "AUTO" : $"{Settings.GpuScale}X",
        "anti_alias" => Settings.AntiAlias == 0 ? "OFF" : $"{Settings.AntiAlias}X",
        "brightness" => Settings.Brightness.ToString("0.0"),
        "ground_look" => !Settings.SunShading ? "ORIGINAL" : "LIT",
        "ground_pattern" => Settings.GroundPattern ? "SPECKS" : "ORIGINAL",
        "ground_colours" => Settings.GroundColours ? "BANDS" : "ORIGINAL",
        "clouds" => Settings.Clouds ? "CLOUDS" : "ORIGINAL",
        "sky_look" => Settings.SkySteps || Settings.SmoothLight || Settings.SkyTime ? "SMOOTH" : "ORIGINAL",   // any part on shows on (11-11: half on showed ORIGINAL); a click from it sets all off
        "sound_extras" => Settings.SoundPosition || Settings.SoundTails || Settings.MusicInPlay ? "ENHANCED" : "ORIGINAL",
        "sound_voices" => Settings.SoundVoices ? "MORE" : "ORIGINAL",
        "demo_camera" => Settings.DemoCamera ? "MOVING" : "ORIGINAL",
        "demo_world" => Settings.WildDemo ? "WILD" : "ORIGINAL",
        "card_pieces" => Settings.CardPieces ? (Settings.PiecesStay ? "LASTING" : "PIECES") : "ORIGINAL",
        "own_colours" => Settings.OwnColours ? "AGA" : "ORIGINAL",
        "glass" => Settings.SeeThroughGlass ? "SEE-THROUGH" : "ORIGINAL",
        "sea_bodies" => Settings.SeaBodies ? "WHOLE" : "ORIGINAL",
        "planet" => Settings.Planet ? "ON" : "OFF",
        "smooth_animation" => Settings.SmoothAnimation ? "SMOOTH" : "ORIGINAL",
        "ground_cuts" => Settings.GroundCuts switch { 2 => "2X", 4 => "4X", 8 => "8X", 16 => "16X", 32 => "32X", _ => "ORIGINAL" },
        "haze" => Settings.Haze switch { 1 => "BANDS", 2 => "FINE", _ => "OFF" },
        "living_sea" => Settings.LivingSea ? (Settings.SeaCycling ? "CYCLING" : "LIVING") : "ORIGINAL",
        "view_distance" => Settings.ViewDistance switch { 7 => "ORIGINAL", 0 => "ALL", var n => n.ToString() },
        "own_shadows" => Settings.OwnShadows ? (Settings.RealShadows ? "REAL" : "MORE") : "ORIGINAL",
        "fuller_world" => Settings.FullerWorld switch { 1 => "SOME", 2 => "MORE", 3 => "LOTS", _ => "ORIGINAL" },
        "more_objects" => Settings.MoreObjects ? "MORE" : "ORIGINAL",
        "finer_ground" => Settings.FinerGround == 0 ? "ORIGINAL" : Settings.GroundRelief switch { 1 => "HILLS", 2 => "CLIFFS", 3 => "FINER", _ => "2X" },
        "ground_seed" => Settings.GroundSeed switch { "random" => "RANDOM", "last" => "LAST", _ => "WORLD" },
        "living_world" => Settings.LivingWorld ? "ON" : "ORIGINAL",
        "leave_behind" => Settings.LeaveBehind ? "BEHIND" : "ORIGINAL",
        "handling" => Settings.WeightyHandling ? "WEIGHTY" : "ORIGINAL",
        "scr_opponent" => Settings.ScrRailOpponent ? "ORIGINAL" : "REAL CAR",
        "scr_drivers" => Settings.ScrHunterDrivers ? "HUNTER" : "ORIGINAL",
        "scr_chase" => Settings.ScrChase ? "CHASE" : "IN-CAR",
        "analog_steering" => Settings.AnalogSteering ? "ANALOG" : "ORIGINAL",
        "hit_boxes" => Settings.HitBoxes switch { "turned" => "TURNED", "small_bullets" => "SMALL BULLETS", _ => "ORIGINAL" },
        "far_view" => Settings.FarView ? "FAR" : "ORIGINAL",
        "graves" => !Settings.Graves ? "NONE" : Settings.VultureGraves ? "WITH VULTURES" : "SHOWN",
        "a500_filter" => Settings.A500Filter ? "A500" : "A1200",
        "message_log" => Settings.MessageLog.OnOff(),
        "drone_log" => Settings.DroneLog.OnOff(),
        "pause_on_focus_loss" => Settings.PauseOnFocusLoss.OnOff(),
        "fullscreen" => Settings.Fullscreen.OnOff(),
        "text_size" => Settings.TextSizeIndex switch { 1 => "LARGE", 2 => "EXTRA LARGE", _ => "NORMAL" },
        "players" => Settings.Players.ToString(),
        "split_layout" => Settings.SplitLayout.ToUpper(),
        _ => "?",
    };

    /// <summary>A click on one of the options screen's buttons ($2186: each entry's handler).</summary>
    void OptionsChosen(AfterQuit result)
    {
        switch (result)
        {
            case AfterQuit.Resume:                               // $23D2 ResumeAfterSave: PlayGame again
                // no ResetGameState, no briefing: the world, the clock and the soldier are exactly
                // where the quit left them (Play.Resume: PlayStart + SpawnPlayer's item move)
                play.Resume();
                options = null; confirm = null; screenFade = null; quitHandled = false;
                manualOption = null;
                CloseSettings(); settingsOption = null;
                break;
            case AfterQuit.Rebrief:                              // $23BE StartAfterLoad
                StartBriefing();                                 // $86F2: the soldier panel + briefing first
                break;
            case AfterQuit.QuitGame:                             // $23F6 RetireButton -> ConfirmMenu $21F2
                confirm = new Menus(ui, data.Directory).Confirm();
                FadeIn();
                break;
            default:                                             // Disk Operation ($1013E)
                OpenDisk();
                break;
        }
    }

    /// <summary>$23BE's PreMissionSoldier $86F2 for the soldier the game ended with: the soldier
    /// panel ($8818) and the briefing ($9488) StartSequence.Briefing shows a new game, bank 6,
    /// drawn whole here (the original types the objective a character a frame) and waiting for
    /// one click ($AC84). The click runs Play.Rebrief: the $23C6 add, ResetGameState, PlayGame.</summary>
    void StartBriefing()
    {
        var s = play.State;
        brief = new IndexedScreen();
        var name = Pregame.RecordName(s.Soldier);
        Pregame.SoldierPanel(brief, ui, data.Main, s.Soldier, name);                     // $8818
        Pregame.Briefing(brief, ui, data.Main, s.Soldier, name, (int)s.Mode, s.Items, null, s.Mission, s);   // $9068: the mission on; the kills so far ($9288)
        briefFade = new Fade();
        briefFade.SetBank(data.PaletteBanks[6]);                                         // $8776/$8780
        briefFade.FadeTo(15);                                                            // $8750 FadeIn
    }

    /// <summary>The briefing's screens, faded in through bank 6, pointer over.</summary>
    void BriefFrame(byte[] rgb)
    {
        briefFade!.Tick();
        DrawScreen(rgb, brief!, i => briefFade.Colour(i));
        Pointer.Draw(rgb, pointer, pointerColour, mouseX, mouseY);
    }

    /// <summary>The briefing's click ($AC84 -> $876C FadeToBlack): StopMusicAndCheck ($B00A),
    /// then Play.Rebrief - the $23C6 add, ResetGameState ($2414) and PlayGame ($24B4).</summary>
    void RebriefNow()
    {
        var wasPlaying = Audio.Instance?.MusicPlaying == true;
        Audio.Instance?.Music(-1);                           // $B00A: music off, d0 = 2 / -1
        brief = null; briefFade = null;
        if (!afterLoad) play.Rebrief(wasPlaying);
        afterLoad = false;
        options = null; confirm = null; screenFade = null; quitHandled = false;
        manualOption = null;
        CloseSettings(); settingsOption = null;
    }

    /// <summary>Quit Game's confirm: Yes ($9064, 0) ends the career; No ($9060, -1) back to the
    /// options screen ($23FA bmi -> $23E6).</summary>
    void ConfirmChosen(int handler)
    {
        confirm = null;
        if (handler != ConfirmScreen.YesHandler)
        {
            FadeIn();                                            // the options screen again
            return;
        }
        Games.Retire(play.State);                                 // $23F6/$8642: the soldier's status 5 (AWOL)
        options = null; screenFade = null;
        manualOption = null;
        CloseSettings(); settingsOption = null;
        QuitToTitle?.Invoke(AfterGame.Menus);                     // $9064's rts returns to TitleLoop $1F6C
    }

    public void Save(string path) => image.SavePng(path);

    /// <summary>HUNTER_REPLAY_CARRY (Replay.cs): the headless capture cannot click its way to a
    /// mission end, so it says when the passes are done and this runs the quit's tail (Quit's
    /// debrief branch) - the end screens, then FinishEnd's carry-over flow.</summary>
    public void ReplayEnd()
    {
        quitHandled = true;
        if (play.EndGame() is { } end) StartEnd(end);
    }

    /// <summary>HUNTER_REPLAY (Replay.cs): the play this replay drives, and the raw rendering of
    /// one pass - play.Screen() with the pointer over it, exactly what Frame shows in real play.</summary>
    public Play ReplayPlay => play;

    public void ReplayRender(byte[] rgb)
    {
        PlayFrame(rgb);
        image.SetData(320, 200, false, Image.Format.Rgb8, rgb);
        texture.Update(image);
    }
}

/// <summary>The settings rows' value words ("ON" / "OFF").</summary>
static class SettingsText
{
    public static string OnOff(this bool b) => b ? "ON" : "OFF";
}
