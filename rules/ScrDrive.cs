namespace Hunter.Rules;

/// <summary>STUNTIN': the player's car on the road's face driven by Stunt Car Racer's own physics (ScrCar - the original's
/// passes, number for number). The car's record is moved by it instead of the game's own movement while he drives a car
/// (type $01) on a ground with a road (Ground.Road); anywhere else, and on foot, nothing here runs.
/// Pace: the original ran about 8 passes a second, Hunter's rules 50: one ScrCar pass every 50/8 of ours (Rate), the
/// record placed between the last two passes so the car glides (the passes themselves the original's, unchanged).
/// Units (ScrCar's report): x, z = cameraWorldX/Z, ground units x 4096; ground unit = ScrRoad.Scale world units, the grid
/// at ScrRoad.Offset. Height: cameraWorldY >> 8 = wheel units (ground units x 32); the body rests RestOffset wheel units
/// below the road it stands on. Angles: words, a turn $10000, yaw 0 toward +z and $4000 toward +x (as Hunter's heading);
/// pitch positive nose up (Hunter's +$7C is nose down). Contact points: wheelCorner X across (+ right), Y along, 16 to a
/// ground unit, in the ROAD's frame - turned by segmentTargetAngle (calculateTransformMatrices uses yaw - target), not the
/// car's yaw.</summary>
public sealed class ScrDrive
{
    /// <summary>Original passes a second against Hunter's 50.</summary>
    public const double Rate = 8.0 / 50;
    /// <summary>Wheel units the body rests below the road (measured: on a road of 5120 it rests at 4801).</summary>
    public const int RestOffset = 319;
    /// <summary>How far above the car a road still counts as the road under a contact point (world units): in the original
    /// there is always road under the wheels and a car meeting a ramp's face gets the spring's push; ours has roads over
    /// land and over each other, so a road this much above the body is still its road (Little Ramp's gap faces rise 480),
    /// and one higher overhead is an overpass to drive under.</summary>
    public const int Reach = 960;
    /// <summary>The boost's fuel before the car is put on a track (the track's own amount then: Race).</summary>
    public const int BoostFuel = 60;
    /// <summary>The league the race is in (0 the Standard League, 1 the Super League): the original's playerContextConfiguration
    /// rows - the engine's push ($0F0 / $140), the boost's burn rate (one unit every rate + 1 boosting passes: $10 / $C)
    /// and the damage allowance (trackWidthMultiplier 0 / 1) - and which of the track's two boost and damage values it takes.</summary>
    public static int League { get; set; }
    static readonly int[] Push = [0x00F0, 0x0140], BurnRate = [0x10, 0x0C], DamageAllowance = [0, 1];
    /// <summary>The boost fuel this car started the race with (its track's, for its player): the panel's full gauge.</summary>
    public int MaxBoost { get; private set; } = BoostFuel;

    // THE RACE (the original's checkLapCompletion / checkRaceCompletion 7110-7228, updateLapTimer 7270)
    /// <summary>The lap counter: 0 before the lap line, 1 on the first lap ... ScrRoad.Laps + 1 when the race is done.</summary>
    public int Lap { get; private set; }
    /// <summary>The lap line was crossed and the finish piece not reached since (lapCrossingDetectionFlag's bit 7): the
    /// line does not count again until it is - no laps from rocking over it.</summary>
    bool _lapCrossed;
    /// <summary>This lap's time on the original's clock (hundredths of its seconds); the last lap's and the best (-1 = none yet).</summary>
    public int LapPasses { get; private set; }
    public int LastLap { get; private set; } = -1;
    public int BestLap { get; private set; } = -1;
    /// <summary>Original passes the lap just done stays on the timer (lapTimeDisplayDuration, $1B).</summary>
    public int ShowLast { get; private set; }
    public const int ShowLastFor = 0x1B;
    /// <summary>The pass the car finished the race on (s.BlankCount), -1 while racing.</summary>
    public long FinishedAt { get; private set; } = -1;
    /// <summary>A lap was counted this pass (the new lap number), 0 otherwise: the messages.</summary>
    public int LapJustDone { get; private set; }
    ScrRoad? _raced;
    /// <summary>This car is set up for a race on this road (its first Pass there has run: the race's values, the crane).</summary>
    public bool Racing(ScrRoad road) => _raced == road;
    /// <summary>The damage bar's pictures (game_data/scr/damage_bar.bin, ScrCar.LoadBar).</summary>
    byte[]? _bar;

    /// <summary>The car put in the race on this road: the league's values (League) - the track's boost fuel and damage frame
    /// limit for the league (the original's 6788 / 12559 take the track's second values in the Super League), the engine's
    /// push, the boost's burn rate, the damage allowance - the laps and times cleared. Every car the same: the original's
    /// opponent rode the track with neither.</summary>
    void Race(ScrRoad road)
    {
        _raced = road;
        if (road.Tables is { } tables) { Car.LoadTrack(tables); Car.RoadFrame(); }
        if (_bar is { } bar) Car.LoadBar(bar);                              // the damage bar with the car's holes (setupDamageBar)
        var l = Math.Clamp(League, 0, 1);
        MaxBoost = road.Boost[l];
        Car.B(ScrCar.boostFuelLevel, MaxBoost);
        Car.B(ScrCar.damageFrameLimit, road.Damage[l]);
        Car.B(ScrCar.gasInputAccumulatorValue, Push[l] >> 8); Car.B(ScrCar.gasInputIntensityValue, Push[l] & 0xFF);
        Car.B(ScrCar.fuelConsumptionRate, BurnRate[l]);
        Car.B(ScrCar.trackWidthMultiplier, DamageAllowance[l]);
        Lap = 0; _lapCrossed = false; LapPasses = 0; LastLap = BestLap = -1; ShowLast = 0; FinishedAt = -1;
    }

    /// <summary>How far the car is into the race (world units: ScrRoad.Progress), NaN before its first pass.</summary>
    public double Progress(ScrRoad road) =>
        Entity is { } e && _lastStrip >= 0 ? road.Progress(Lap, _lastStrip, e.UW(0x4A), e.UW(0x4E)) : double.NaN;
    /// <summary>Its place across the road (0 the left edge .. 1 the right), NaN before its first pass.</summary>
    public double Across(ScrRoad road) => Entity is { } e && _lastStrip >= 0 ? road.Across(_lastStrip, e.UW(0x4A), e.UW(0x4E)) : double.NaN;
    /// <summary>Original passes run so far (the drivers' once-a-pass steps).</summary>
    public long Passes { get; private set; }
    /// <summary>Passes spent in another car's slipstream (a probe's count).</summary>
    public int DraftPasses { get; private set; }

    /// <summary>THE OTHER CAR, after the frame (the original's calculatePlayerDistance and handleOpponentPositioning's
    /// slipstream and touch, ScrCarCollide): the nearest other racing car as the original's opponent; none: no slipstream,
    /// no touch.</summary>
    ScrDrive? Other(WorldState s) => ScrRace.Drives(s).Where(o => o != this && !o.Wrecked && !o.Hanging).FirstOrDefault();
    /// <summary>The car's place round the lap at its last two passes (ScrCar.LapPlace).</summary>
    int _lapWas, _lapNow;
    /// <summary>The piece this car, and the rail opponent, were last traced on.</summary>
    int _pieceWas = -1, _oppPieceWas = -1;

    /// <summary>The bodies met on the last pass beat (ScrRace.Touch), for this car's next original touch (Opponent).</summary>
    public bool Contact;

    void Opponent(WorldState s)
    {
        var c = Car;
        var other = Other(s);
        if (other is null) { c.B(ScrCar.draftingTimer, 0); c.B(ScrCar.opponentCollisionActive, 0); return; }
        c.SetOpponent(other.Car);
        // the other car where it is now: its last pass's place and its way since (its share of a pass gone by - one more
        // blank's when it has yet to take its turn this blank)
        var gone = Math.Min(other._acc + (other._lastBlank == s.BlankCount ? 0 : Rate), 1);
        var step = other._lapNow - other._lapWas;
        c.PlayerDistance(Math.Abs(step) < 0x100 ? (int)Math.Round(step * gone) : 0);
        c.OpponentTouch(Contact);                                           // the original's touch only when the bodies met
        Contact = false;
        if (c.B(ScrCar.draftingTimer) != 0) DraftPasses++;
    }

    /// <summary>The player's lap on the message line (the original's displayGameMessage): the next lap, the last one, and at
    /// the end the race won - first over the line after the last lap - or lost.</summary>
    void Announce(WorldState s)
    {
        string text;
        if (LapJustDone > ScrRoad.Laps)
        {
            var beaten = s.ScrAi.Values.Any(a => a.Drive.FinishedAt >= 0 && a.Drive.FinishedAt < FinishedAt);
            text = beaten ? "Race lost" : "Race won";
        }
        else text = LapJustDone == ScrRoad.Laps ? "Final lap" : $"Lap {LapJustDone} of {ScrRoad.Laps}";
        s.Panel.Text.Print(System.Text.Encoding.ASCII.GetBytes("]" + text));
    }

    /// <summary>checkLapCompletion (7110) once an original pass, from the piece the original's lookup has the car on
    /// (playerSegmentIndex; none while off the grid): past the finish piece the line is armed again; on the lap line, armed,
    /// a lap is counted - the first starts the race, each after it ends a lap (its time kept, the best), the last ends the
    /// race. Then updateLapTimer: the lap's clock runs from the line and stops at the race's end.</summary>
    void CountLap(WorldState s, ScrRoad road) =>
        CountLap(s, (Car.B(ScrCar.offTrackStateFlags) & 0x40) == 0 ? Car.B(ScrCar.playerSegmentIndex) : -1, Car.B(0x1CA1D), Car.B(0x1CA32),
                 (ushort)Car.W(ScrCar.trackProgressionByte));

    /// <summary>The laps from the piece the car is on (-1 off the track), the finish piece and the lap line's, and how far
    /// along its piece it is (trackProgressionByte; the rail opponent's opponentSubSegmentProgress).</summary>
    void CountLap(WorldState s, int piece, int finish, int line, int along)
    {
        if (ShowLast > 0) ShowLast--;
        if (piece >= 0)
        {
            if (_lapCrossed) { if (piece == finish) _lapCrossed = false; }       // finishLineSegmentIndex
            else if (piece == line && Lap <= ScrRoad.Laps)                       // lapLineSegment
            {
                _lapCrossed = true;
                Lap++;
                LapJustDone = Lap;
                if (Lap > 1)
                {
                    // updateOpponentLapTime ($6181E, either car): still in the line piece's first strip, the lap gains
                    // (255 - its way along) x $0D / 256 hundredths - less the more of the pass it has already driven past the line
                    if (along >> 8 == 0)
                    {
                        var add = ((along & 0xFF) ^ 0xFF) * 0x0D >> 8;
                        LapTick(add >= 0x0A ? add + 6 : add);
                    }
                    LastLap = LapPasses;
                    if (BestLap < 0 || LapPasses < BestLap) BestLap = LapPasses;
                    ShowLast = ShowLastFor;
                }
                _sub = _sec = _min = 0;                                      // clearGameDataSlot
                LapPasses = 0;
                if (Lap > ScrRoad.Laps) FinishedAt = s.BlankCount;
                Log(s, $"lap {Lap}");
            }
        }
        if (Lap >= 1 && Lap <= ScrRoad.Laps) LapTick();
    }

    /// <summary>The lap clock in the original's BCD: subseconds, seconds, minutes (lapTimeSubseconds / lapTimeSeconds /
    /// playerStatsArray).</summary>
    int _sub, _sec, _min;

    /// <summary>updateLapTimer / incrementLapTimeBCD (7270): $13 hundredths a pass (or the BCD given); 60 seconds a minute,
    /// at most 9.</summary>
    void LapTick(int bcd = 0x13)
    {
        static int Bcd(int a, int b, ref int carry) { var lo = (a & 15) + (b & 15) + carry; var c = lo > 9 ? 1 : 0; if (c != 0) lo -= 10; var hi = (a >> 4) + (b >> 4) + c; carry = hi > 9 ? 1 : 0; if (carry != 0) hi -= 10; return (hi << 4 | lo) & 0xFF; }
        var x = 0;
        _sub = Bcd(_sub, bcd, ref x);
        if (x != 0)
        {
            _sec = Bcd(_sec, 0, ref x);
            if (_sec >= 0x60)
            {
                _sec = 0;
                var y = 0;
                var m = Bcd(_min, 1, ref y);
                if (m < 0x0A) _min = m;
            }
        }
        static int Dec(int b) => (b >> 4) * 10 + (b & 15);
        LapPasses = _min * 6000 + Dec(_sec) * 100 + Dec(_sub);
    }

    /// <summary>THE TRACE: laps, restarts and wrecks always; each pass's state when HUNTER_TRACE is from:to:who (frames,
    /// who P the player, A the AI, B both).</summary>
    void Log(WorldState s, string what)
    {
        Console.WriteLine($"SCRTRACE {s.BlankCount} {Who(s)} {what}");
        if (what.StartsWith("hit ") || what.StartsWith("restart ") || what.StartsWith("wreck")) Events.Add($"{Who(s)} {what}");
    }
    /// <summary>The race's hits, restarts and wrecks so far, both cars ("P ..." the player's, "A ..." the other's): the
    /// league log's (cleared after each round, and at each new game).</summary>
    public static readonly List<string> Events = [];
    string Who(WorldState s) => this == s.ScrDrive ? "P" : "A";
    static readonly string[]? TraceSpan = Environment.GetEnvironmentVariable("HUNTER_TRACE")?.Split(':');
    /// <summary>Checks: HUNTER_SCR_DUMP=tick|file writes the player's car memory (ScrCar.Ram) before its first pass at or
    /// after that tick; HUNTER_SCR_DUMP=from-to|folder before every pass in that span, as folder/pass_BLANK.bin (with the
    /// pass's stick in pass_BLANK.txt); HUNTER_SCR_DUMP=from-to/every|folder only the first pass at or after each step.</summary>
    static readonly string[]? Dump = Environment.GetEnvironmentVariable("HUNTER_SCR_DUMP")?.Split('|');
    /// <summary>Checks: HUNTER_SCR_NORAIL leaves ScrRail off (which tracks the autopilot makes without it).</summary>
    static readonly bool NoRail = Environment.GetEnvironmentVariable("HUNTER_SCR_NORAIL") is not null;
    bool _dumped;
    int _nextDump;
    bool Tracing(WorldState s) => TraceSpan is [var a, var b, var w] && int.TryParse(a, out var from) && int.TryParse(b, out var to)
        && s.BlankCount >= from && s.BlankCount <= to && (w == "B" || w == Who(s));

    public readonly ScrCar Car = new();
    /// <summary>The road's height under the three contact points at the last original pass (wheel units: front left,
    /// front right, rear) - what the physics was given.</summary>
    public (int FL, int FR, int Rear) LastHeights { get; private set; }    public Entity? Entity { get; private set; }
    double _acc;
    double _steerWas, _steerNow, _steerDrawn;                                    // the drawn steering: SteerPasses' mean at the last two passes, and as drawn (SteerFine ths of full lock)
    /// <summary>The drawn steering byte's scale: this many steps to full lock (place.gdshaderinc steer_per on the racers).</summary>
    public const int SteerFine = 64;
    /// <summary>The drawn wheel's share of the way to the passes' mean it moves each Hunter pass: eases it in and out.</summary>
    const double SteerEase = 0.35;
    /// <summary>The drawn steering wheel's span: the stick's on / off of the last passes averaged (a feathered stick holds a
    /// share of SteerPasses), so the wheel stands where the share is instead of flicking lock to lock each pass.</summary>
    const int SteerPasses = 8;
    readonly sbyte[] _steerRing = new sbyte[SteerPasses];
    int _steerAt;
    int _lastStrip = -1;
    /// <summary>The wreck's collapse before the car is out of the race (Hunter passes).</summary>
    public const int RestartAfter = 100;
    /// <summary>A computer-driven car on the road that gets no further round the lap for StuckAfter Hunter passes (5 seconds)
    /// is stuck (the original's opponent rode rails and never was).</summary>
    const int StuckAfter = 250;
    int _still, _furthest = -1;
    /// <summary>The run-up a car needs before a jump (strips; no slip in it): a slip runs about 16 strips $19 under the car's
    /// speed and, boosting, it takes about 35 more to get that back (Big Ramp's climb: a slip 46 strips before the jump left the
    /// car $7 short at the lip).</summary>
    public const int RunUp = 56;
    /// <summary>Restarts so far (a probe's count).</summary>
    public int Restarts { get; private set; }
    /// <summary>The rail over big gaps (computer-driven cars only: the AI cars and the autopilot's; ScrRail).</summary>
    readonly ScrRail _rail = new();
    /// <summary>The shown damage that wrecks (the original's updateDamageBarHUD: $F0).</summary>
    public const int WreckAt = 0xF0;
    /// <summary>The shown damage (the original's accumulatedCarDamage).</summary>
    public int Damage { get; private set; }
    /// <summary>The road section the car was last on (its place round the lap; -1 before the first pass).</summary>
    public int Section => _lastStrip;
    /// <summary>Wrecks so far (a probe's count).</summary>
    public int Wrecks { get; private set; }
    /// <summary>Hunter passes since the wreck (0 = not wrecked).</summary>
    int _wreck;
    /// <summary>Hunter passes since the wreck broke up (0 = in one piece): hidden, its pieces drawn.</summary>
    int _broken;
    /// <summary>The car is wrecked (falling or rolling to rest, then in pieces): it touches nothing and nobody races it.</summary>
    public bool Wrecked => _wreck > 0;
    /// <summary>Where the record is kept while the car is in pieces (out of sight under the world).</summary>
    const int HiddenY = -4000;

    /// <summary>THE SOUND, every car's (the original had only the player's - its opponent was silent): an effect started
    /// for this car (the original's sample number 0-6, its volume 0-64, its period - the table's, or the one the original
    /// wrote into the table for it - and the original's channel, the table's +$C).</summary>
    public static event Action<Entity, int, int, int, int>? Sound;
    /// <summary>A car's engine every one of Hunter's passes (the original's vertical blank): which of its eight versions
    /// (generateEngineSamples), its volume and its period (updateEngineAudioPitch / the blank's own step).</summary>
    public static event Action<Entity, int, int, int>? Engine;
    /// <summary>Where a car is heard from, every pass: its level 0-1 by Hunter's own distance law (SoundVolume $2DA6,
    /// as every one of the game's sounds) and its pan -1..1 by where it is on the screen (sound_position's: the Persp
    /// screen x of its camera-relative place, centre when behind the camera).</summary>
    public static event Action<Entity, float, float>? Heard;
    /// <summary>Where the cars are heard from when the view is not the game's own camera (the chase camera, GameView): its
    /// spot (world units) and facing (radians, the facing (-sin, cos)); null = the game's camera (+$56 / +$5A).</summary>
    public static (double X, double Z, double Yaw)? Listener;
    readonly Random _noise = new(1);                                    // the ground grind's pitch wobble (sound only)

    /// <summary>THE RESTART, the original's (ScrCar.RestartAt: initializePlayerAtSegment on lastValidSegmentIndex - stepped
    /// back over joins, corners and the track's feature pieces, at its cell's middle, pointing along it, moved to the side
    /// it went off - then the crane's countdown in the physics): the record put where the car is.</summary>
    void Restart(WorldState s, Entity e)
    {
        Car.RestartAt(Car.B(ScrCar.lastValidSegmentIndex));
        _now = _was = Place();
        (_prevX, _prevY, _prevZ) = (_now.X, _now.Y, _now.Z);
        (_hangWas, _hangNow, _onRoadWas, _onRoadNow) = (0, 0, false, false);
        _nowEye = _wasEye = (Car.L(ScrCar.cameraWorldY) >> 8) * ScrRoad.Rise / 32;
        e.SetW(0x4A, (int)Math.Round(_now.X)); e.SetW(0x4C, (int)Math.Round(_now.Y)); e.SetW(0x4E, (int)Math.Round(_now.Z));
        e.SetW(0x7E, _now.Yaw); e.HeadingFine = e.UW(0x7E);
        if (s.Planet is { } planet && e == s.Entities.All[0]) planet.Anchor();   // put there by hand: not a walk past an edge (a
                                                                                // jump of over half a face read as one, turned back)
        _lastStrip = -1; _still = 0; _furthest = -1;
        Damage = Car.B(ScrCar.accumulatedCarDamage);                        // the restart keeps the car's damage
        Restarts++;
        _rail.Reset();
        _chainWas = _chainNow = -1;
        _hungAt = (_now.X, _now.Y, _now.Z, _now.Yaw);
        _acc = 0;
    }

    // THE CRANE's chains (drawn): the original's (ScrCar.ChainStep, a pass): they hold the car while its countdown runs
    // (raceStartTimer, in the physics), then are pulled up 8, 16, 24... screen rows a pass and gone at row $60.
    /// <summary>The chains' row at the last two passes (the original's chainVerticalPosition; -1 = none drawn).</summary>
    int _chainWas = -1, _chainNow = -1;
    /// <summary>The row the chains hang at while the crane holds the car (the original's chainVerticalPosition at the start).</summary>
    public const int ChainHeld = 0xB0;
    (double X, double Y, double Z, int Yaw) _hungAt;
    /// <summary>The car is on the crane (the original's raceStartTimer running).</summary>
    public bool Hanging => Car.B(ScrCar.raceStartTimer) != 0;
    /// <summary>The crane's chains: the place the car hangs or hung (its record's place and heading) and how far they have
    /// been pulled up (the original's screen rows up from ChainHeld, slid across the pass; 0 while holding it); null = none.</summary>
    public (double X, double Y, double Z, int Yaw, double Rise)? Chains
    {
        get
        {
            if (_chainNow < 0) return null;
            var was = _chainWas < 0 ? _chainNow : _chainWas;
            var row = was + (_chainNow - was) * Math.Clamp(_acc, 0, 1);
            return (_hungAt.X, _hungAt.Y, _hungAt.Z, _hungAt.Yaw, ChainHeld - row);
        }
    }

    /// <summary>THE RACE'S START on the crane. original (the opponent the original's, on its rail: only this car hangs): the
    /// original's own start whole - initializePlayerAtSegment on the spawn piece and its first frames (ScrCar.RestartAt with
    /// the race not yet begun). Else, two real cars side by side: each raised from where it stands (ScrCar.CraneAt).</summary>
    void CraneStart(bool original)
    {
        if (original) { Car.B(ScrCar.raceStartComplete, 0); Car.RestartAt(Car.B(ScrCar.playerSpawnSegment)); }
        else Car.CraneAt();
        _now = _was = Place();
        (_prevX, _prevY, _prevZ) = (_now.X, _now.Y, _now.Z);
        (_hangWas, _hangNow, _onRoadWas, _onRoadNow) = (0, 0, false, false);
        _nowEye = _wasEye = (Car.L(ScrCar.cameraWorldY) >> 8) * ScrRoad.Rise / 32;
        _hungAt = (_now.X, _now.Y, _now.Z, _now.Yaw);
        _chainWas = _chainNow = -1;
        _acc = 0;
    }

    /// <summary>The chains after a physics pass: the original's step, following the car while it hangs.</summary>
    void CranePass()
    {
        (_chainWas, _chainNow) = (_chainNow, Car.ChainStep());
        if (Hanging) _hungAt = (_now.X, _now.Y, _now.Z, _now.Yaw);
    }
    long _lastBlank = long.MinValue / 2;
    (double X, double Y, double Z, int Yaw, int Pitch, int Roll) _was, _now;
    /// <summary>The drawn place at the pass before _was (the curve's slope there: _was - _prev).</summary>
    double _prevX, _prevY, _prevZ;
    /// <summary>ONE ROAD: the body's height over the road at the last two passes (0 on its wheels) and whether the car stood on
    /// the road then (not in the air, off the edge, on the crane or wrecked).</summary>
    double _hangWas, _hangNow;
    /// <summary>Checks only (HUNTER_ONEROAD=0): the drawn height slid between the passes as before, to measure what standing on the road adds.</summary>
    static bool OneRoadDrawn => Environment.GetEnvironmentVariable("HUNTER_ONEROAD") != "0";
    bool _onRoadWas, _onRoadNow;

    /// <summary>The original's starting physics memory (game_data/scr/car_start.bin, from the original disk - the state the
    /// emulator proof began from); null when the file is not there.</summary>
    public static ScrDrive? Load(string dataDir)
    {
        var path = Path.Combine(dataDir, "scr", "car_start.bin");
        if (!File.Exists(path)) return null;
        var f = File.ReadAllBytes(path);
        var d = new ScrDrive();
        int lo = f[0] << 24 | f[1] << 16 | f[2] << 8 | f[3], n = f[4] << 8 | f[5];
        Array.Copy(f, 6, d.Car.Ram, lo, n);
        for (var k = 6 + n; k + 5 <= f.Length; k += 5) d.Car.Ram[f[k] << 24 | f[k + 1] << 16 | f[k + 2] << 8 | f[k + 3]] = f[k + 4];
        d.Car.B(ScrCar.boostFuelLevel, BoostFuel);
        d.Car.B(ScrCar.fuelConsumptionRate, BurnRate[0]);
        d.Car.FuelTick += () => d.Car.B(ScrCar.boostFuelLevel, Math.Max(0, d.Car.B(ScrCar.boostFuelLevel) - 1));
        d.Car.B(ScrCar.holeRenderingPosition, 0x0A);                       // a new car's ten holes left (as a new season, 4221)
        var bar = Path.Combine(dataDir, "scr", "damage_bar.bin");
        if (File.Exists(bar)) d._bar = File.ReadAllBytes(bar);
        d.Car.Sample += d.Play;
        return d;
    }

    /// <summary>Whether this record is driven here: the player's own car or jeep on a ground with a road.</summary>
    public static bool Takes(WorldState s, Entity e, int slot) =>
        s.Ground.Road is not null && (slot == 0 && s.Players == 1 && s.ScrDrive is not null && e.W(4) is ScrRace.Car or ScrRace.Jeep || s.ScrAi.ContainsKey(e));

    /// <summary>One of Hunter's passes for a car this drives: the player's (his stick, or the autopilot's) or an AI car's
    /// (its driver's).</summary>
    public static void Drive(WorldState s, Entity e, int slot)
    {
        if (ScrRace.RailOpponent && s.ScrDrive is { } lead && s.ScrAi.TryGetValue(e, out var railed))
        {
            railed.Drive.RailPass(s, e, lead);
            return;
        }
        ScrRace.Collide(s);                                                  // once a pass, before the first car moves
        if (s.ScrAi.TryGetValue(e, out var ai))
        {
            var (d6, fire) = ai.Brain.Decide(s, e, ai.Drive, ScrRace.Others(s, e), opponent: true);
            ai.Drive.Pass(s, e, d6, fire);
            return;
        }
        var me = s.ScrDrive!;
        if (s.ScrAutopilot is { } pilot)
        {
            var (d6, fire) = ScrNet.Driver is { } net && !me.Hanging && me.NetDecide(s, net) is { } byNet ? byNet
                           : pilot.Decide(s, e, me, ScrRace.Others(s, e));   // on the crane (or off any strip) the rule driver
            me.Pass(s, e, d6, fire);
        }
        else me.Pass(s, e, s.StickD6, (s.StickD4 & 1) != 0, s.AnalogLean);   // STICK STEERING: the pad's lean (0 off)
    }

    /// <summary>The trained driver's stick for this car (ScrNet): its input flags turned into the stick's ($D6: down 1, up 2,
    /// right 4, left 8 - the pass turns them back: up = accelerate, down = brake, left = steer 4, right = steer 8). Null when
    /// no strip is under the car.</summary>
    (byte D6, bool Fire)? NetDecide(WorldState s, ScrNet net)
    {
        var road = s.Ground.Road!;
        _netStrip = ScrNet.StripOf(Car, road, _netStrip);
        if (_netStrip < 0) return null;
        var f = net.Act(Car, road, _netStrip, Passes);
        var d6 = ((f & 1) != 0 ? 2 : (f & 2) != 0 ? 1 : 0) | ((f & 4) != 0 ? 8 : (f & 8) != 0 ? 4 : 0);
        return ((byte)d6, (f & 0x10) != 0);
    }
    int _netStrip = -1;

    static double ToGround(double world) => (world - ScrRoad.Offset) / ScrRoad.Scale;
    static double ToWorld(double ground) => ScrRoad.Offset + ground * ScrRoad.Scale;
    static int Wheel(int worldHeight) => (int)Math.Round(worldHeight / ScrRoad.Rise * 32);

    /// <summary>The car put at the record's place and heading, standing on the surface there, still (a new boarding).</summary>
    void Bind(WorldState s, Entity e)
    {
        Entity = e;
        var c = Car;
        c.L(ScrCar.cameraWorldX, (int)Math.Round(ToGround(e.UW(0x4A)) * 4096));
        c.L(ScrCar.cameraWorldZ, (int)Math.Round(ToGround(e.UW(0x4E)) * 4096));
        var h = s.Ground.SurfaceOnFace(e.UW(0x4A), e.UW(0x4E), e.W(0x4C));
        c.L(ScrCar.cameraWorldY, (Wheel(h) - RestOffset) << 8);
        c.W(ScrCar.cameraAngleY, e.UW(0x7E)); c.W(ScrCar.cameraAngleX, 0); c.W(ScrCar.cameraAngleZ, 0);
        foreach (var a in new[] { ScrCar.worldXSpeed, ScrCar.worldYSpeed, ScrCar.worldZSpeed, ScrCar.rotationSpeedX, ScrCar.rotationSpeedY, ScrCar.rotationSpeedZ })
            c.W(a, 0);
        _now = _was = Place();
        (_prevX, _prevY, _prevZ) = (_now.X, _now.Y, _now.Z);
        (_hangWas, _hangNow, _onRoadWas, _onRoadNow) = (0, 0, false, false);
        _acc = 0;
        Car.RoadFrame();                                                     // the piece under it, for the first pass
    }

    /// <summary>Where the record goes: the car drawn standing on its WHEELS, at wheelHeight (wheel units: the road under
    /// the contact points plus any hang - Pass). The original's height is the body's (its camera) and its springs move
    /// the body over wheels that stay on the road; Hunter's car is one rigid model, so it goes where the wheels are.
    /// Each wheel's travel is road - (body + its tilt) - trackOffsetAdjustment (updateWheels), the tilts cancelling in
    /// the average ((front pair) / 2 + rear) / 2. Null (a boarding, a restart - before any pass): the body's measured
    /// rest above the road.</summary>
    (double X, double Y, double Z, int Yaw, int Pitch, int Roll) Place(double? wheelHeight = null)
    {
        var c = Car;
        var h = wheelHeight ?? (c.L(ScrCar.cameraWorldY) >> 8) + RestOffset;
        return (ToWorld(c.L(ScrCar.cameraWorldX) / 4096.0), h * ScrRoad.Rise / 32,
                ToWorld(c.L(ScrCar.cameraWorldZ) / 4096.0), (ushort)c.W(ScrCar.cameraAngleY), c.W(ScrCar.cameraAngleX), c.W(ScrCar.cameraAngleZ));
    }

    static double Mean((int FL, int FR, int Rear) h) => ((h.FL + h.FR) / 2.0 + h.Rear) / 2;

    /// <summary>The physics on the smooth road (Smooth), or the original's stepped lookup - for checks only, set by the shell
    /// from HUNTER_SMOOTHROAD=0 (the drawn road stays the smooth one).</summary>
    public static bool SmoothRoad { get; set; } = true;

    /// <summary>THE SMOOTH ROAD under the three contact points: the original's lookup (updateWheelHeightsFromTrack) knows a point's
    /// place across the road in whole 256ths of its width, so on a steep banking each step is up to 38 height units and a car
    /// drifting across a turn rides a staircase. The same strips' corner heights blended at the point's exact place
    /// (ScrRoadSurface, Contacts) instead - where the road carries the point; a point off it keeps the original's (the lip, the
    /// floor, the crane).</summary>
    (int FL, int FR, int Rear) Smooth(WorldState s, ScrCar car, int y)
    {
        var original = car.WheelsOnCrane();
        if (car.B(ScrCar.raceStartTimer) >= 0xE5) return original;            // hoisted at the start: the original's floor
        var off = false;
        var ours = Contacts(s, car.L(ScrCar.cameraWorldX) / 4096.0, car.L(ScrCar.cameraWorldZ) / 4096.0, y, ref off, car);
        if (off) return original;                                             // a wheel past the edge: the original's lip and floor
        return ours;
    }

    /// <summary>What a run-up came to: the damage from the flight and landing, whether the car ended off the road, the passes
    /// it flew (0: no flight), the strip it ended on (-1: none), the strip its last counted flight came down on (-1: no flight).</summary>
    public readonly record struct Rehearsal(int Damage, bool Off, int Air, int End, int Land);

    /// <summary>The car as it is now and the height Pass would hand the rail: what a look-ahead starts from (taken once, so a trial
    /// spread over passes judges every speed from the same place).</summary>
    public (ScrCar Car, double Drawn) Snapshot() => (Car.Clone(), _now.Y);

    /// <summary>THE LOOK-AHEAD: a copy of the car (ScrCar.Clone) run on by one pass's own steps - the input, the computer car's
    /// rail with the height Pass gives it, the physics, the road frame, the damage, the throttle - driven by
    /// the caller's driver (the stick and the boost for the copy's place each pass). It runs until it has flown, come down and
    /// settled. The same passes the real car would make at those controls (checked pass for pass).</summary>
    public Rehearsal Rehearse(WorldState s, Func<ScrCar, int, int, int, (byte D6, bool Fire)> driver, (ScrCar Car, double Drawn) from, int want = 1)
    {
        var g = from.Car.Clone();
        var road = s.Ground.Road!;
        var rail = new ScrRail();
        var drawn = from.Drawn;                                                 // the rail's height: the drawn car's, as in Pass
        var damage = g.B(ScrCar.accumulatedCarDamage);
        int air = 0, run = 0, landings = 0, since = 0, settle = 0, land = -1; var flew = false;
        for (var p = 0; p < RehearsePasses; p++)
        {
            double gx = g.L(ScrCar.cameraWorldX) / 4096.0, gz = g.L(ScrCar.cameraWorldZ) / 4096.0;
            var y = (int)Math.Round(drawn);
            var (d6, fire) = driver(g, (int)Math.Round(ToWorld(gx)), y, (int)Math.Round(ToWorld(gz)));   // the driver's stick and boost for the copy's place
            g.Input(((d6 & 2) != 0 ? 1 : (d6 & 1) != 0 ? 2 : 0) | ((d6 & 8) != 0 ? 4 : (d6 & 4) != 0 ? 8 : 0) | (fire ? 0x10 : 0));   // as Pass makes the input flags
            if (!NoRail) rail.Pass(road.Road, g, road.StripAt((int)ToWorld(gx), (int)ToWorld(gz), y, int.MaxValue / 2), ToWorld(gx), ToWorld(gz), drawn);
            g.Physics(car => SmoothRoad ? Smooth(s, car, y) : car.WheelsOnCrane());   // the road the real car rides
            g.RoadFrame();
            g.DamageStep(); g.FrameThrottle();
            gx = g.L(ScrCar.cameraWorldX) / 4096.0; gz = g.L(ScrCar.cameraWorldZ) / 4096.0;
            var ignore = false;
            var under = Mean(Contacts(s, gx, gz, y, ref ignore, g));
            var stretch = (g.L(ScrCar.cameraWorldY) >> 8) + g.L(ScrCar.trackOffsetAdjustment);
            drawn = Math.Max(under, stretch) * ScrRoad.Rise / 32;
            var up = g.L(ScrCar.suspensionTravelFrontLeft) < 0 && g.L(ScrCar.suspensionTravelFrontRight) < 0 && g.L(ScrCar.suspensionTravelRear) < 0;
            if (up) { air++; run++; flew |= run >= RehearseMinAir; }
            else
            {
                if (run >= RehearseMinAir) { landings++; land = road.StripAt((int)ToWorld(gx), (int)ToWorld(gz), (int)Math.Round(drawn), Reach); }
                run = 0;
            }
            if (landings > 0 && landings < want && ++since > RehearseChain) break;   // no next flight in a chain's reach: the first landing is the last
            if (landings >= want && ++settle > RehearseSettle) break;
        }
        var end = road.StripAt((int)ToWorld(g.L(ScrCar.cameraWorldX) / 4096.0), (int)ToWorld(g.L(ScrCar.cameraWorldZ) / 4096.0), (int)Math.Round(drawn), Reach);
        return new Rehearsal(g.B(ScrCar.accumulatedCarDamage) - damage, end < 0 || flew && landings == 0, air, end, land);
    }
    const int RehearsePasses = 900, RehearseSettle = 6, RehearseMinAir = 3, RehearseChain = 90;

    /// <summary>The road's height (wheel units) under the three contact points with the body at ground (gx, gz). The
    /// offsets are in the ROAD's frame: calculateTransformMatrices turns them by cameraAngleY - segmentTargetAngle, so X
    /// is across and Y along the target's direction (on a reversed piece half a turn round). edge: set when a point is
    /// off the road's strips.</summary>
    (int FL, int FR, int Rear) Contacts(WorldState s, double gx, double gz, int y, ref bool edge, ScrCar? of = null)
    {
        var c = of ?? Car;
        var road = s.Ground.Road!;
        double a = (ushort)c.W(ScrCar.segmentTargetAngle) / 65536.0 * 2 * Math.PI, sn = Math.Sin(a), cs = Math.Cos(a);
        var off = false;
        int H(int cx, int cy)
        {
            double ax = cx / 16.0, ay = cy / 16.0;                                  // across (+ right), forward
            double wx = ToWorld(gx + ax * cs + ay * sn), wz = ToWorld(gz - ax * sn + ay * cs);
            if (road.StripAt((int)Math.Round(wx), (int)Math.Round(wz), y, Reach) < 0) off = true;
            return Wheel(s.Ground.SurfaceOnFace((ushort)Math.Clamp((int)Math.Round(wx), 0, 65535), (ushort)Math.Clamp((int)Math.Round(wz), 0, 65535), y, Reach));
        }
        var h = (H(c.W(ScrCar.wheelCornerXFrontLeft), c.W(ScrCar.wheelCornerYFrontLeft)),
                 H(c.W(ScrCar.wheelCornerXFrontRight), c.W(ScrCar.wheelCornerYFrontRight)),
                 H(c.W(ScrCar.wheelCornerXRearCenter), c.W(ScrCar.wheelCornerYRearCenter)));
        edge |= off;
        return h;
    }

    /// <summary>One of Hunter's passes: the stick to the original's input flags, an original pass when one is due (the road's
    /// height under the three contact points; on the road its direction as the steering's target, else the car's own), then
    /// the record placed between the last two passes. stickD6: down 1, up 2, right 4, left 8; fire: boost.</summary>
    /// <summary>STICK STEERING (WorldState.AnalogSteering): the original's steering is on or off, so a stick's lean (-16..16,
    /// + right) holds it for that share of the physics passes, spread evenly (a running count: half a lean every other pass).</summary>
    double _leanAcc;

    /// <summary>One physics pass's stick under a lean: the left / right bits replaced by the lean's share of the passes (acc carries
    /// the running count between passes); no lean leaves the stick as it is.</summary>
    public static byte Feather(ref double acc, byte stickD6, int lean)
    {
        if (lean == 0) { acc = 0; return stickD6; }
        acc += Math.Min(16, Math.Abs(lean)) / 16.0;
        var steer = acc >= 1;
        if (steer) acc -= 1;
        return (byte)((stickD6 & ~0xC) | (steer ? (lean > 0 ? 4 : 8) : 0));
    }

    /// <summary>THE RAIL OPPONENT's place (the player's car's memory holds it: ScrCar.OpponentPlace) as a record's: the
    /// middle of its footprint, standing on its wheels' mean height, heading from its rear to its front, pitched and
    /// rolled by its wheels' heights (a height unit is a quarter of a ground unit: the player's car pitches so on the same road).
    /// With it, for standing it on the road between passes: its wheels' points (rear left, rear right, front - where the
    /// original reads the road under them; ground units from the middle), each wheel's height (world units; never under the
    /// original's road or ours there - its springs press it in), our road's height under it (NaN off the strips) and whether
    /// it is on the road: nearer it than its spring's rest (further, the original's spring no longer pushes) and on a strip.</summary>
    OppPose OpponentPlace(WorldState s)
    {
        var (k, front, rearLeft, rearRight) = Car.OpponentPlace(_oppCopy);
        double rx = (k[0].X + k[1].X) / 2, rz = (k[0].Z + k[1].Z) / 2, fx = (k[2].X + k[3].X) / 2, fz = (k[2].Z + k[3].Z) / 2;
        double length = Math.Max(1, Math.Sqrt((fx - rx) * (fx - rx) + (fz - rz) * (fz - rz)));
        double width = Math.Max(1, Math.Sqrt((k[1].X - k[0].X) * (k[1].X - k[0].X) + (k[1].Z - k[0].Z) * (k[1].Z - k[0].Z)));
        double rear = (rearLeft + rearRight) / 2.0, h = (rear + front) / 2 * 8;
        double cx = (rx + fx) / 2, cz = (rz + fz) / 2;
        (double X, double Z)[] pts = [(k[0].X - cx, k[0].Z - cz), (k[1].X - cx, k[1].Z - cz), (fx - cx, fz - cz)];
        int[] wheels = [rearLeft, rearRight, front];
        var height = new double[3]; var road = new double[3]; var touch = new bool[3]; var rail = new (double S, double U)[3];
        var rest = (_oppCopy.B(ScrCar.segmentSteeringFlags) & 0x80) != 0 ? 0x7C : 0x28;   // the springs' rest (calculateOpponentWheelForces)
        for (var w = 0; w < 3; w++)
        {
            var original = (short)_oppCopy.W(ScrCar.boundsMinX + 2 * w);
            height[w] = Math.Max(wheels[w], original) * ScrRoad.Rise / 4;
            road[w] = RoadUnder(s, cx + pts[w].X, cz + pts[w].Z, height[w]) ?? double.NaN;
            rail[w] = s.Ground.Road!.Locate(ToWorld(cx + pts[w].X), ToWorld(cz + pts[w].Z), height[w], Reach) is var (i, u, v) ? (i + v, u) : (double.NaN, 0);
            if (!double.IsNaN(road[w])) height[w] = Math.Max(height[w], road[w]);
            touch[w] = wheels[w] - original < rest && !double.IsNaN(road[w]);
        }
        return new(ToWorld(cx), h * ScrRoad.Rise / 32, ToWorld(cz), (ushort)Turn(Math.Atan2(fx - rx, fz - rz)),
                   Turn(Math.Atan2((front - rear) / 4, length)), Turn(Math.Atan2((rearLeft - rearRight) / 4.0, width)), pts, height, road, touch, rail);
    }
    /// <summary>Our road's height (world units, unrounded) at a point in ground units, for a thing at height y; null off the strips.</summary>
    static double? RoadUnder(WorldState s, double gx, double gz, double y) => s.Ground.Road!.HeightAt(ToWorld(gx), ToWorld(gz), y, Reach);
    static int Turn(double rad) => (int)Math.Round(rad / Math.Tau * 65536);
    /// <summary>The rail opponent at a pass: its place and angles, its wheels' points (ground units from the middle), the
    /// wheels' heights, our road's under them (NaN: none), which wheels are on the road, and where each is in the road's
    /// own terms (S: strip + the way along it, U: across; S NaN off the strips).</summary>
    readonly record struct OppPose(double X, double Y, double Z, int Yaw, int Pitch, int Roll, (double X, double Z)[] Pts, double[] Height, double[] Road, bool[] Touch, (double S, double U)[] Rail);
    readonly ScrCar _oppCopy = new();
    OppPose _oppPrev, _oppWas, _oppNow;

    /// <summary>A RAIL OPPONENT's record each of Hunter's passes: where the player's car's memory has it (lead), on the same
    /// curve through its passes as the player's own; its height, pitch and roll from its three wheels where it is drawn,
    /// each standing on the road while on it - a straight slide cut through crests and dips, and its springs' bounce sank
    /// its wheels into the road.</summary>
    public void RailPass(WorldState s, Entity e, ScrDrive lead)
    {
        Entity = e;
        _lastBlank = s.BlankCount;
        var f = Math.Clamp(lead._acc, 0, 1);
        var (prev, was, now) = (lead._oppPrev, lead._oppWas, lead._oppNow);
        double L(double p, double q) => p + (q - p) * f;
        int A(int p, int q) => p + (int)Math.Round((short)(q - p) * f);
        _was = (was.X, was.Y, was.Z, was.Yaw, was.Pitch, was.Roll); _now = (now.X, now.Y, now.Z, now.Yaw, now.Pitch, now.Roll);
        var f2 = f * f; var f3 = f2 * f;
        double C(double p, double a, double b) => (2 * f3 - 3 * f2 + 1) * a + (f3 - 2 * f2 + f) * (a - p) + (-2 * f3 + 3 * f2) * b + (f3 - f2) * (b - a);
        double px = C(prev.X, was.X, now.X), py = C(prev.Y, was.Y, now.Y), pz = C(prev.Z, was.Z, now.Z);
        int pitch = A(was.Pitch, now.Pitch), roll = A(was.Roll, now.Roll), yaw = A(was.Yaw, now.Yaw);
        if (SmoothRoad && OneRoadDrawn && prev.Pts is not null)                 // (none yet before the race's first pass)
        {
            // its wheels' points: with all three over the road at both passes, slid in the road's own terms - along the
            // strips and across them, as the rail it rides (slid in x and z they drifted across a banking between the passes,
            // up and down it); else on the curve with the middle
            var surface = s.Ground.Road!;
            var at = new (double X, double Z)[3]; var hy = new double[3]; var under = new double?[3];
            var rails = Enumerable.Range(0, 3).All(w => !double.IsNaN(was.Rail[w].S) && !double.IsNaN(now.Rail[w].S));
            for (var w = 0; w < 3; w++)
            {
                if (rails)
                {
                    var lap = surface.Lap;                                   // slid by distance along the road, not by strips
                    double from = surface.Along(was.Rail[w].S), d = surface.Along(now.Rail[w].S) - from;
                    d -= lap * Math.Round(d / lap);
                    var sAt = surface.FromAlong(from + d * f);
                    var i = Math.Min(surface.Strips - 1, (int)sAt);
                    var p = surface.At(i, L(was.Rail[w].U, now.Rail[w].U), sAt - i);
                    (at[w], under[w]) = ((ToGround(p.X), ToGround(p.Z)), p.Y);
                }
                else at[w] = (ToGround(px) + L(was.Pts[w].X, now.Pts[w].X), ToGround(pz) + L(was.Pts[w].Z, now.Pts[w].Z));
            }
            // each wheel's height: where the original has it, on the curve through the passes; on the road at both passes,
            // raised or lowered by how far the road under its point leaves the straight line between the road under it at the
            // two passes (nothing at the passes themselves, so landing and leaving never jump), and never under it
            for (var w = 0; w < 3; w++)
            {
                hy[w] = C(prev.Height[w], was.Height[w], now.Height[w]);
                if (!was.Touch[w] || !now.Touch[w] || (under[w] ?? RoadUnder(s, at[w].X, at[w].Z, hy[w])) is not { } road) continue;
                hy[w] = Math.Max(road, hy[w] + road - L(was.Road[w], now.Road[w]));
            }
            double rx = (at[0].X + at[1].X) / 2, rz = (at[0].Z + at[1].Z) / 2;
            if (rails) { px = ToWorld((rx + at[2].X) / 2); pz = ToWorld((rz + at[2].Z) / 2); yaw = (ushort)Turn(Math.Atan2(at[2].X - rx, at[2].Z - rz)); }
            double length = Math.Max(1, Math.Sqrt((at[2].X - rx) * (at[2].X - rx) + (at[2].Z - rz) * (at[2].Z - rz)));
            double width = Math.Max(1, Math.Sqrt((at[1].X - at[0].X) * (at[1].X - at[0].X) + (at[1].Z - at[0].Z) * (at[1].Z - at[0].Z)));
            var rear = (hy[0] + hy[1]) / 2;
            py = (rear + hy[2]) / 2;
            pitch = Turn(Math.Atan2((hy[2] - rear) / ScrRoad.Rise, length));         // world height / Rise: the original's quarter units
            roll = Turn(Math.Atan2((hy[0] - hy[1]) / ScrRoad.Rise, width));
            if (Tracing(s)) _wheelsTrace = $" wheels {hy[0]:0}/{hy[1]:0}/{hy[2]:0} on {(was.Touch[0] && now.Touch[0] ? 1 : 0)}{(was.Touch[1] && now.Touch[1] ? 1 : 0)}{(was.Touch[2] && now.Touch[2] ? 1 : 0)}{(rails ? " rails" : "")}";
        }
        e.SetW(0x50, e.W(0x4A)); e.SetW(0x52, e.W(0x4C)); e.SetW(0x54, e.W(0x4E));
        e.SetW(0x4A, (int)Math.Round(px)); e.SetW(0x4C, (int)Math.Round(py)); e.SetW(0x4E, (int)Math.Round(pz));
        (e.ExactX, e.ExactY, e.ExactZ) = (px, py, pz);
        e.SetW(0x7E, yaw); e.HeadingFine = e.UW(0x7E);
        e.B[0x18] = 0;
        var pitchWord = (ushort)-pitch;
        var rollWord = (ushort)roll;
        e.B[0x7C] = (byte)(pitchWord >> 8); e.PitchFine = pitchWord;
        e.B[0x80] = (byte)(rollWord >> 8); e.RollFine = rollWord;
        e.SetW(0x74, e.W(0x4C));
        if (Tracing(s))
        {
            var under = s.Ground.SurfaceOnFace((ushort)Math.Clamp((int)Math.Round(px), 0, 65535), (ushort)Math.Clamp((int)Math.Round(pz), 0, 65535), (int)Math.Round(py), Reach);
            Log(s, $"opp drawn {px:0.00} {py:0.00} {pz:0.00} road {under} pitch {(short)pitchWord} roll {(short)rollWord}{_wheelsTrace}");
        }
        e.SetW(0x3E, lead.Car.B(ScrCar.aiCurrentSpeed));
        // its place round the lap (the panel's gap and position) and its engine: this car's own memory given the rail car's
        // speed and whether its wheels are down, the engine's pitch from that once a pass of the player's
        _lastStrip = s.Ground.Road!.StripAt((int)Math.Round(now.X), (int)Math.Round(now.Z), (int)Math.Round(now.Y), Reach) is var strip and >= 0 ? strip : _lastStrip;
        Hear(s, e);
        EngineBlank();
        if (_railPasses != lead.Passes)
        {
            _railPasses = lead.Passes;
            Car.W(ScrCar.carLocalVelocityZ, lead.Car.W(ScrCar.aiCurrentSpeed));
            Car.B(ScrCar.wheelMovementActive, lead.Car.B(ScrCar.aiEnabled));
            EnginePitch(1);
        }
    }
    long _railPasses = -1;
    string _wheelsTrace = "";

    public void Pass(WorldState s, Entity e, byte stickD6, bool fire, int lean = 0)
    {
        if (Entity != e || s.BlankCount - _lastBlank > 2) Bind(s, e);         // a new boarding (or the record's first drive)
        _lastBlank = s.BlankCount;
        if (_raced != s.Ground.Road!.Road)
        {
            var railed = ScrRace.RailOpponent && this == s.ScrDrive && s.ScrAi.Count > 0;
            Race(s.Ground.Road.Road); CraneStart(railed);
            if (railed && s.ScrAi.Values.FirstOrDefault().Brain is { } them)
            {
                Car.OpponentStart(them.Driver, Math.Clamp(League, 0, 1), Car.B(ScrCar.currentTrackID));
                _oppNow = _oppWas = _oppPrev = OpponentPlace(s);
            }
        }
        var c = Car;
        Hear(s, e);
        EngineBlank();
        if (_broken > 0)
        {                                                                        // in pieces: out of sight while the collapse plays
            e.SetW(0x4C, HiddenY); e.SetW(0x74, HiddenY); e.SetW(0x3E, 0);
            if (++_broken > RestartAfter) Out = true;                          // the collapse played out: out of the race
            return;
        }
        if (_wreck > 0) _wreck++;                                                // wrecked: it rolls or falls on until it comes to rest
        LapJustDone = 0;
        _acc += Rate;
        while (_acc >= 1)
        {
            _acc -= 1;
            stickD6 = Feather(ref _leanAcc, stickD6, lean);
            var flags = ((stickD6 & 2) != 0 ? 1 : (stickD6 & 1) != 0 ? 2 : 0) | ((stickD6 & 8) != 0 ? 4 : (stickD6 & 4) != 0 ? 8 : 0) | (fire ? 0x10 : 0);
            if (Dump is [var at, var path] && int.TryParse(at, out var dumpAt) && this == s.ScrDrive && s.BlankCount >= dumpAt && !_dumped)
            {                                                                   // checks: the car's memory before this pass
                _dumped = true;
                File.WriteAllBytes(path, c.Ram);
                Log(s, $"dump {path}");
            }
            if (Dump is [var span, var folder] && span.Split('/') is var stepped && stepped[0].Split('-') is [var f0, var t0]
                && int.TryParse(f0, out var spanFrom) && int.TryParse(t0, out var spanTo)
                && this == s.ScrDrive && s.BlankCount >= spanFrom && s.BlankCount <= spanTo
                && (stepped.Length < 2 || !int.TryParse(stepped[1], out var every) || s.BlankCount >= _nextDump && (_nextDump = Math.Max(_nextDump, spanFrom) + every) > 0))
            {                                                                   // checks: every pass's memory and stick (from-to/every: the first pass at or after each step)
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, $"pass_{s.BlankCount}.bin"), c.Ram);
                File.WriteAllText(Path.Combine(folder, $"pass_{s.BlankCount}.txt"), $"{flags}");
            }
            c.Input(flags);
            // the steering wheel drawn (the record's steering byte, as Hunter's own cars: + turns the heading up): measured on both
            // cars, the stick's 8 turns the heading up, its 4 down
            _steerRing[_steerAt] = (sbyte)((flags & 0xC) == 8 ? 1 : (flags & 0xC) == 4 ? -1 : 0);
            _steerAt = (_steerAt + 1) % SteerPasses;
            var sum = 0; foreach (var v in _steerRing) sum += v;
            (_steerWas, _steerNow) = (_steerNow, sum * (double)SteerFine / SteerPasses);   // -SteerFine..SteerFine
            var gx = c.L(ScrCar.cameraWorldX) / 4096.0; var gz = c.L(ScrCar.cameraWorldZ) / 4096.0;
            var y = (int)Math.Round(_now.Y);
            var road = s.Ground.Road!;
            var yaw = (ushort)c.W(ScrCar.cameraAngleY);
            var strip = road.StripAt((int)ToWorld(gx), (int)ToWorld(gz), y, Reach);   // our road's strip (the AI, the trace)
            Passes++;
            if ((this != s.ScrDrive || s.ScrAutopilot is not null) && !NoRail) _rail.Pass(road.Road, c, road.StripAt((int)ToWorld(gx), (int)ToWorld(gz), y, int.MaxValue / 2), ToWorld(gx), ToWorld(gz), _now.Y);   // a computer-driven car over a big gap (ScrRail)
            // the original's pass: the road's height under the wheels from the piece it is on (updateWheelHeightsFromTrack), the
            // physics, then the piece, place across and steering target where it is now (processGameFrame)
            c.Physics(car =>
            {
                LastHeights = SmoothRoad ? Smooth(s, car, y) : car.WheelsOnCrane();
                if (Tracing(s))                                                 // the trace: our surface at the same three points, the same moment
                {
                    var off = false;
                    var ours = Contacts(s, car.L(ScrCar.cameraWorldX) / 4096.0, car.L(ScrCar.cameraWorldZ) / 4096.0, y, ref off, car);
                    Log(s, $"same spot physics {LastHeights.FL}/{LastHeights.FR}/{LastHeights.Rear} ours {ours.FL}/{ours.FR}/{ours.Rear} across {car.B(ScrCar.lateralTrackPosition)} off {(off ? 1 : 0)}");
                }
                return LastHeights;
            });
            if (c.OpponentPush != 0 && !ScrRace.RailOpponent && Other(s) is { } pushed)   // the touch's kick off the other car's speed
                pushed.Car.W(ScrCar.carLocalVelocityZ, Math.Max(0, pushed.Car.W(ScrCar.carLocalVelocityZ) - c.OpponentPush));
            c.OpponentPush = 0;
            var onGrid = c.RoadFrame();
            (_lapWas, _lapNow) = (_lapNow, c.LapPlace);
            if (c.B(ScrCar.playerSegmentIndex) != _pieceWas)                    // the trace: each new piece, with the speed onto it
                Log(s, $"piece {_pieceWas = c.B(ScrCar.playerSegmentIndex)} vz {c.W(ScrCar.carLocalVelocityZ)}");
            var rail = ScrRace.RailOpponent && this == s.ScrDrive && s.ScrAi.Count > 0;
            if (rail)
            {                                                                   // the original's opponent, in its order (processGameFrame)
                c.OpponentLogic();
                if (onGrid) { c.PlayerDistance(); c.OpponentPositioning(); }
                c.OpponentGeometry();
                if (c.B(ScrCar.opponentSegmentIndex) != _oppPieceWas)
                    Console.WriteLine($"SCRTRACE {s.BlankCount} A piece {_oppPieceWas = c.B(ScrCar.opponentSegmentIndex)} speed {c.W(ScrCar.aiCurrentSpeed)}");
                (_oppPrev, _oppWas, _oppNow) = (_oppWas, _oppNow, OpponentPlace(s));
                if (Tracing(s))
                {
                    var (k, front, rl, rr) = c.OpponentPlace(_oppCopy);
                    double Ours(double gx, double gz) => s.Ground.SurfaceOnFace((ushort)Math.Clamp((int)Math.Round(ToWorld(gx)), 0, 65535), (ushort)Math.Clamp((int)Math.Round(ToWorld(gz)), 0, 65535), (int)Math.Round(_oppNow.Y), Reach) * 4.0 / ScrRoad.Rise;
                    int B(int w) => (short)_oppCopy.W(ScrCar.boundsMinX + w);
                    Console.WriteLine($"SCRTRACE {s.BlankCount} A opp pass road {B(0)}/{B(2)}/{B(4)} ours {Ours(k[0].X, k[0].Z):0}/{Ours(k[1].X, k[1].Z):0}/{Ours((k[2].X + k[3].X) / 2, (k[2].Z + k[3].Z) / 2):0} wheels {rl}/{rr}/{front} on {c.B(ScrCar.aiEnabled)}");
                }
                foreach (var a in s.ScrAi.Values) a.Drive.CountLap(s, c.B(ScrCar.opponentSegmentIndex), c.B(0x1CA1D), c.B(0x1CA32), (ushort)c.W(ScrCar.opponentSubSegmentProgress));
            }
            else Opponent(s);
            if (this == s.ScrDrive && road.Bridge is { } bridge)
            {                                                                   // DRAW BRIDGE (animateDrawBridge), on the player's car,
                var opp = s.ScrAi.Values.Select(a => a.Drive).FirstOrDefault();  // copied to the others; the drawn leaves follow it
                if (!rail) c.B(ScrCar.opponentSegmentIndex, opp?.Car.B(ScrCar.playerSegmentIndex) ?? 0);
                var heldWas = c.B(ScrCar.drawBridgeActive) != 0;
                c.AnimateDrawBridge();
                if (heldWas != (c.B(ScrCar.drawBridgeActive) != 0))
                    Log(s, $"bridge {(heldWas ? "free" : "held")} phase {c.B(ScrCar.drawBridgeAnimationPhase)} seg {c.B(ScrCar.playerSegmentIndex)} other {c.B(ScrCar.opponentSegmentIndex)}");
                foreach (var a in s.ScrAi.Values) c.CopyBridgeTo(a.Drive.Car);
                bridge.Follow(c.B(ScrCar.drawBridgeAnimationPhase), c.B(ScrCar.drawBridgeActive) != 0);
            }
            var edge = c.B(ScrCar.offRoadSideFlags) != 0;                        // over the edge: the grind
            if (Tracing(s))
                Log(s, $"pass in {flags} x {ToWorld(gx):0} z {ToWorld(gz):0} y {y} strip {strip} seg {c.B(ScrCar.playerSegmentIndex)} " +
                    $"lateral {c.W(ScrCar.lateralRoadPosition)} target {(ushort)c.W(ScrCar.segmentTargetAngle)} off {c.B(ScrCar.offTrackStateFlags):X2} " +
                    $"heights {LastHeights.FL}/{LastHeights.FR}/{LastHeights.Rear} vy {c.W(ScrCar.worldYSpeed)} vz {c.W(ScrCar.carLocalVelocityZ)} " +
                    $"vx {c.W(ScrCar.carLocalVelocityX)} slide {c.B(ScrCar.rollTransitionFlag):X2} steer {c.B(ScrCar.steeringInputDirection):X2} " +
                    $"yaw {(ushort)c.W(ScrCar.cameraAngleY)} pitch {c.W(ScrCar.cameraAngleX)} roll {c.W(ScrCar.cameraAngleZ)} dmg {Damage} fuel {c.B(ScrCar.boostFuelLevel)}");
            // the drawn car on its wheels, on the road where the car is NOW: the physics measured the road where the pass
            // began and then moved the car, so its travels are a pass behind (on a climb at speed a pass's rise under the
            // road, on a descent as much over it). The wheels reach down at most to the springs' full stretch (travel 0:
            // body + adjustment); a road further down - off a ramp's lip - leaves them hanging there, the car in the air
            var ignore = false;
            var mesh = Contacts(s, c.L(ScrCar.cameraWorldX) / 4096.0, c.L(ScrCar.cameraWorldZ) / 4096.0, y, ref ignore);
            var under = Mean(mesh);
            if (Tracing(s)) Log(s, $"road physics {c.L(ScrCar.wheelHeightFrontLeft)}/{c.L(ScrCar.wheelHeightFrontRight)}/{c.L(ScrCar.wheelHeightRear)} mesh {mesh.FL}/{mesh.FR}/{mesh.Rear} body {c.L(ScrCar.cameraWorldY) >> 8} adj {c.L(ScrCar.trackOffsetAdjustment)}");
            var stretch = (c.L(ScrCar.cameraWorldY) >> 8) + c.L(ScrCar.trackOffsetAdjustment);
            (_prevX, _prevY, _prevZ) = (_was.X, _was.Y, _was.Z);
            _was = _now;
            _now = Place(Math.Max(under, stretch));
            (_hangWas, _onRoadWas) = (_hangNow, _onRoadNow);
            _hangNow = (Math.Max(under, stretch) - under) * ScrRoad.Rise / 32;  // the body over the road (0: on its wheels)
            _onRoadNow = !edge && _wreck == 0 && c.B(ScrCar.raceStartTimer) < 0xE5 && _hangNow == 0;
            _wasEye = _nowEye;
            _nowEye = (c.L(ScrCar.cameraWorldY) >> 8) * ScrRoad.Rise / 32;   // the body: the original's own eye
            EnginePitch(flags);
            Grind((c.B(ScrCar.offTrackStateFlags) & 0x80) != 0, edge);
            GrindLog(s);
            JumpLog(s, under);
            CranePass();
            var damageWas = Damage;
            var wrecked = DamagePass();
            if (CheckWreckAt is { } wreckAt && this == s.ScrDrive && s.BlankCount >= wreckAt && _wreck == 0 && !c.Wrecked) { c.WreckNow(); wrecked = true; }
            if (Damage > damageWas)
                Log(s, $"hit +{Damage - damageWas} dmg {Damage} lap {Lap} seg {c.B(ScrCar.playerSegmentIndex)} x {_now.X:0} z {_now.Z:0} y {_now.Y:0} vy {c.W(ScrCar.worldYSpeed)} vz {c.W(ScrCar.carLocalVelocityZ)}");
            if (wrecked) Wreck(s);
            if (_wreck > 0 && _restPass < 0 && Settled(c)) _restPass = Passes;   // at rest: it breaks up once the drawn car is there too (below)
            c.FrameThrottle();                                                  // updateFrameThrottlingAndTimers: the throttle,
            if (_wreck == 0) CountLap(s, road.Road);                            // the laps and the lap clock (a wreck rolling on counts none)
            // THE RESTART (continueGameLoop): off the track with the wheels on the ground, the original's timer; out, the
            // original's restart on the last piece it was on the track - never for a wrecked car
            if (_wreck == 0 && c.RestartDue())
            {
                Log(s, $"restart off lap {Lap} seg {c.B(ScrCar.lastValidSegmentIndex)} x {_now.X:0} z {_now.Z:0} y {_now.Y:0} vz {c.W(ScrCar.carLocalVelocityZ)} dmg {Damage}");
                Restart(s, e);
                break;
            }
        }
        // STUCK (ours, computer-driven cars only - the original's opponent rode rails): on the road but no strip further round
        // the lap for StuckAfter passes (rocking in a jump's gap), the car is restarted
        var here = s.Ground.Road!.StripAt((int)Math.Round(_now.X), (int)Math.Round(_now.Z), (int)Math.Round(_now.Y), Reach);
        if (here >= 0)
        {
            _lastStrip = here;
            var n = s.Ground.Road!.Road.Sections.Count;
            var on = _furthest < 0 ? 1 : (here - _furthest + n) % n;
            if (on > 0 && on < n / 2) { _furthest = here; _still = 0; } else if (!Hanging) _still++;
        }
        if (_still >= StuckAfter && _wreck == 0 && (this != s.ScrDrive || s.ScrAutopilot is not null))
        {
            Log(s, $"restart stuck lap {Lap} seg {c.B(ScrCar.lastValidSegmentIndex)} x {_now.X:0} z {_now.Z:0} y {_now.Y:0} vz {c.W(ScrCar.carLocalVelocityZ)} dmg {Damage}");
            Restart(s, e);
        }
        if (this == s.ScrDrive && LapJustDone > 1) Announce(s);
        var f = Math.Clamp(_acc, 0, 1);                                          // the share of the way to the next pass
        double L(double p, double q) => p + (q - p) * f;
        int A(int p, int q) => p + (int)Math.Round((short)(q - p) * f);
        var px = L(_was.X, _now.X); var py = L(_was.Y, _now.Y); var pz = L(_was.Z, _now.Z);
        // THE PLACE on a smooth curve through the passes' places (cubic, each pass's slope its move from the pass before - known
        // when it is reached, the same on both sides of it): straight lines between them cut inside every turn (on a banking, onto
        // lower road - the wheels bobbed 8 times a second following it) and through each crest
        {
            var f2 = f * f; var f3 = f2 * f;
            double C(double p, double a, double b) => (2 * f3 - 3 * f2 + 1) * a + (f3 - 2 * f2 + f) * (a - p) + (-2 * f3 + 3 * f2) * b + (f3 - f2) * (b - a);
            px = C(_prevX, _was.X, _now.X); py = C(_prevY, _was.Y, _now.Y); pz = C(_prevZ, _was.Z, _now.Z);
        }
        // ONE ROAD: on its wheels at both passes, the drawn car stands on the same road the physics rides (the smooth road
        // under its three contact points where it is now) - a height slid between the passes cut through every turn's banking
        // and crest, the tyres sinking in or floating. In the air, off the edge, on the crane or wrecked: the slide as before.
        if (_onRoadWas && _onRoadNow && SmoothRoad && OneRoadDrawn)
        {
            var off = false;
            var road = Mean(Contacts(s, ToGround(px), ToGround(pz), (int)Math.Round(py), ref off));
            if (!off) py = road * ScrRoad.Rise / 32 + L(_hangWas, _hangNow);
        }
        if (Tracing(s) && this == s.ScrDrive)
            Log(s, $"drawn {px:0.00} {py:0.00} {pz:0.00} road {s.Ground.SurfaceOnFace((ushort)Math.Clamp((int)Math.Round(px), 0, 65535), (ushort)Math.Clamp((int)Math.Round(pz), 0, 65535), (int)Math.Round(py), Reach)}");   // the trace: the place before it is rounded into the record
        e.SetW(0x50, e.W(0x4A)); e.SetW(0x52, e.W(0x4C)); e.SetW(0x54, e.W(0x4E));   // where it was (the game's own old place words)
        e.SetW(0x4A, (int)Math.Round(px)); e.SetW(0x4C, (int)Math.Round(py)); e.SetW(0x4E, (int)Math.Round(pz));
        (e.ExactX, e.ExactY, e.ExactZ) = (px, py, pz);                           // the place unrounded: the 3D view and the in-car eye (whole units judder)
        e.SetW(0x7E, A(_was.Yaw, _now.Yaw)); e.HeadingFine = e.UW(0x7E);
        // the drawn steering every frame (Hunter's controls clear the player's): the passes' mean slid across the pass, then
        // eased, so the wheel and the hands on it turn on every frame instead of a step each pass
        _steerDrawn += (L(_steerWas, _steerNow) - _steerDrawn) * SteerEase;
        e.B[0x18] = (byte)(sbyte)Math.Clamp((int)Math.Round(_steerDrawn), -SteerFine, SteerFine);
        // pitch and roll as fine words (Entity.PitchFine / RollFine, drawn when FINE ANGLES is on) with the bytes their whole
        // steps, so the card turns the car - and the in-car eye with it - smoothly instead of a byte (1.4 degrees) at a time
        var pitchWord = (ushort)-A(_was.Pitch, _now.Pitch);                    // Hunter's pitch: nose down positive
        var rollWord = (ushort)A(_was.Roll, _now.Roll);
        e.B[0x7C] = (byte)(pitchWord >> 8); e.PitchFine = pitchWord;
        e.B[0x80] = (byte)(rollWord >> 8); e.RollFine = rollWord;
        ViewAngles = (A(_was.Pitch, _now.Pitch), A(_was.Roll, _now.Roll));
        EyeHeight = L(_wasEye, _nowEye);
        e.SetW(0x74, e.W(0x4C));                                                 // stands on what it rests on (the card's fit: ground_contact)
        e.SetW(0x3E, Math.Min(32767, Math.Abs((int)c.W(ScrCar.carLocalVelocityZ)) >> 8));   // a speed for the wheels' spin and the sound
        // a wreck at rest breaks up a pass after the physics got there: the drawn car glides a pass behind, so only then has it
        // reached the spot too (broken up at once, it came apart in the air above where it landed)
        if (_restPass >= 0 && Passes > _restPass) BreakUp(s, e);
    }
    long _restPass = -1;

    /// <summary>The original's damage step after each pass (ScrCar.DamageStep: the target, the bar's cracks, the holes, the
    /// sounds): true the pass the car is wrecked.</summary>
    bool DamagePass()
    {
        var was = Car.Wrecked;
        var sample = Car.DamageStep();
        if (sample >= 0) Play(sample);
        Damage = Car.B(ScrCar.accumulatedCarDamage);
        return !was && Car.Wrecked;
    }

    /// <summary>playSample: the effect at the period and volume its table entry holds now.</summary>
    void Play(int sample)
    {
        if (Entity is not { } e) return;
        var at = ScrCar.sampleParameterTable + 16 * sample;
        Sound?.Invoke(e, sample, Car.W(at + 0xA), (ushort)Car.W(at + 8), Car.W(at + 0xC));
    }

    /// <summary>The car's level and pan this pass (Heard).</summary>
    static void Hear(WorldState s, Entity e)
    {
        if (Heard is null) return;
        if (Listener is { } l)
        {                                                                   // the chase camera's spot and facing: the same law, its
            double dx = e.UW(0x4A) - l.X, dz = e.UW(0x4E) - l.Z;           // offsets in the game's doubled units (+$56 / +$5A's)
            double fx = -Math.Sin(l.Yaw), fz = Math.Cos(l.Yaw), rxv = Math.Cos(l.Yaw), rzv = Math.Sin(l.Yaw);
            double rz = 2 * (dx * fx + dz * fz), rx = 2 * (dx * rxv + dz * rzv);
            var far = (int)Math.Min(32767, Math.Max(Math.Abs(rx), Math.Abs(rz))) >> 7;
            var level = (63 - Math.Min(63, far)) / 63f;
            var p = rz + 0x100 > 0 ? (float)Math.Clamp(rx * 256 / (rz + 0x100) / s.Camera.CentreX, -1, 1) : 0f;
            Heard(e, level, p);
            return;
        }
        float pan = 0;
        var zz = (short)(e.W(0x5A) + 0x100);
        if (zz > 0)
        {                                                                   // as Objects.Persp: divs.w's quotient is the low word
            var sx = (short)M68.Divs(e.W(0x56) << 8, zz);
            pan = Math.Clamp(sx / (float)s.Camera.CentreX, -1f, 1f);
        }
        Heard(e, Channels.Volume(e) / 63f, pan);
    }

    /// <summary>updateEngineAudioPitch (4973), once an original pass: the engine's target from the forward speed (in the
    /// air: high with the throttle or brake held, else idle), and the step the accumulator takes each blank toward it -
    /// up at most $100, down $100 on the ground and $20 in the air, the last $FF away an eighth of the gap; under $C0 it
    /// climbs 2.</summary>
    void EnginePitch(int flags)
    {
        var c = Car;
        int d0;
        var ground = c.B(ScrCar.wheelMovementActive) != 0;
        if (!ground) d0 = (flags & 3) != 0 ? 0x9000 : 0;
        else
        {
            d0 = c.W(ScrCar.carLocalVelocityZ) & 0xFFF0;
            if ((short)d0 < 0) d0 = -(short)d0 & 0xFFFF;
        }
        d0 = ((d0 + 0x580) & 0xFFFF) >> 3;
        int acc = c.W(ScrCar.enginePitchAccumulator);
        var delta = acc < 0xC0 ? 2 : (short)(d0 - acc) >> 3;
        int hi = delta >> 8 & 0xFF, lo = delta & 0xFF;
        if (hi != 0)
        {
            if (hi < 0x80) { hi = 1; lo = 0; }
            else if (ground) { if (hi != 0xFF) { hi = 0xFF; lo = 0; } }
            else if (hi != 0xFF || lo < 0xE0) { hi = 0xFF; lo = 0xE0; }
        }
        c.W(ScrCar.enginePitchDelta, hi << 8 | lo);
    }

    /// <summary>The vertical blank's engine (10777): the accumulator takes its step (never below 0), the period is
    /// $493E00 / (it + $17A) kept to $7C-$3FFE, halved until under $100 while stepping from the eighth version down
    /// (the shorter versions are the same sound an octave up each).</summary>
    void EngineBlank()
    {
        if (Entity is not { } e) return;
        var c = Car;
        var acc = (short)(c.W(ScrCar.enginePitchAccumulator) + c.W(ScrCar.enginePitchDelta));
        if (acc < 0) acc = 0;
        c.W(ScrCar.enginePitchAccumulator, acc);
        var d3 = 0x493E00 / (acc + 0x17A);
        if (d3 >= 0x3FFF) d3 = 0x3FFE;
        if (d3 < 0x7C) d3 = 0x7C;
        var version = 6;
        while (d3 >= 0x100) { d3 >>= 1; if (--version < 0) version = 0; }
        Engine?.Invoke(e, version, Car.W(ScrCar.sampleParameterTable + 7 * 16 + 0xA), d3);
    }

    /// <summary>handleGroundCollision / handleEdgeCollision (9998 / 10033), once an original pass: off the road, the ground
    /// grind at a wobbling period; on it with a wheel over the edge (or wrecked), the edge grind, higher with speed -
    /// both only with the wheels on the ground. (The edge here: a contact point off the road's strips, where the original
    /// had checkLateralBoundsAndBounce's flag.)</summary>
    void Grind(bool offRoad, bool edge)
    {
        var c = Car;
        Grinding = 0;
        var ground = c.B(ScrCar.wheelMovementActive) != 0;
        if (offRoad)
        {
            if (!ground) return;
            c.W(ScrCar.sampleParameterTable + 6 * 16 + 8, 0x1C2 + (_noise.Next(256) & 0x1C));   // sampleGroundCollisionPeriod
            Play(6);
            int sp = c.B(ScrCar.carSpeedMagnitude);
            (Grinding, GrindLevel) = (2, Math.Min(sp >= 0x80 ? 0 : sp, 0x10));   // collisionImpactLevel: the speed, at most $10
            return;
        }
        if (!edge && c.B(ScrCar.postWreckStateFlag) == 0) return;
        int speed = c.B(ScrCar.carSpeedMagnitude);                               // MOVE.B: the word's high half
        if (speed >= 0x80) speed -= 0x100;                                       // CMP.B / BLT: signed
        if (speed < 1 || !ground) return;
        var level = Math.Min(speed, 0x32) >> 1;
        if (level >= 0x1F) level = 0x1F;
        c.W(ScrCar.sampleParameterTable + 1 * 16 + 8, ((level ^ 0x1F) << 2) + 0xAA);   // sampleGrindPeriod
        Play(1);
        (Grinding, GrindLevel) = (1, level);
    }

    /// <summary>The grind this pass, as the original's particles follow it (handleEdgeCollision 32 of them, handleGroundCollision
    /// 16): 0 none, 1 the edge grind (a wheel over the road's edge), 2 the ground grind (off the road on the ground); its level
    /// (the edge's: speed / 2 up to $1F; the ground's: the speed up to $10).</summary>
    public int Grinding { get; private set; }
    public int GrindLevel { get; private set; }
    int _grindKind, _grindSince, _grindQuiet, _grindMost;
    /// <summary>Passes without a grind before it is logged as ended (the edge flag comes and goes pass to pass along a kerb).</summary>
    const int GrindQuiet = 4;

    /// <summary>The log: each grind's start (where, how fast) and end (how long, its highest level).</summary>
    void GrindLog(WorldState s)
    {
        static string Name(int k) => k == 1 ? "edge" : "ground";
        if (Grinding != 0 && Grinding == _grindKind) { _grindQuiet = 0; _grindMost = Math.Max(_grindMost, GrindLevel); return; }
        if (Grinding == 0 && _grindKind != 0 && ++_grindQuiet < GrindQuiet) return;
        if (Grinding == 0 && _grindKind == 0) return;
        if (_grindKind != 0) Log(s, $"grind {Name(_grindKind)} ends after {s.BlankCount - _grindSince} blanks, level up to {_grindMost}");
        if (Grinding != 0)
            Log(s, $"grind {Name(Grinding)} level {GrindLevel} lap {Lap} seg {Car.B(ScrCar.playerSegmentIndex)} side {(short)Car.W(ScrCar.offsetFromRoadCenter)} x {_now.X:0} z {_now.Z:0} y {_now.Y:0}");
        (_grindKind, _grindSince, _grindQuiet, _grindMost) = (Grinding, s.BlankCount, 0, GrindLevel);
    }

    int _airSince = -1, _airPasses, _airFloor, _airTop;
    /// <summary>Passes in the air before a flight is logged (a wheel lifts off a bump for a pass or two).</summary>
    const int AirLeast = 6;

    /// <summary>The log: every pass the car's height (y), the road's under it (road, the drawn road's mean under the
    /// wheels), the height over it, the piece and whether all wheels are off ("h"), all in the picture's heights; and each jump - all three wheels clear of the road (the
    /// original's suspension travel below 0 on each, ScrCar.Wheel) - at its landing: the blank it left the road, passes in
    /// the air, the body's rise over the takeoff.</summary>
    void JumpLog(WorldState s, double road)
    {
        var c = Car;
        bool up = c.L(ScrCar.suspensionTravelFrontLeft) < 0 && c.L(ScrCar.suspensionTravelFrontRight) < 0 && c.L(ScrCar.suspensionTravelRear) < 0
                  && c.B(ScrCar.raceStartTimer) == 0;
        var roadY = road * ScrRoad.Rise / 32;                               // wheel units to the picture's heights, as Place
        Log(s, $"h y {_now.Y:0} road {roadY:0} over {_now.Y - roadY:0} seg {c.B(ScrCar.playerSegmentIndex)} air {(up ? 1 : 0)}");
        if (up)
        {
            if (_airSince < 0) (_airSince, _airPasses, _airFloor, _airTop) = (s.BlankCount, 0, (int)_now.Y, (int)_now.Y);
            _airPasses++;
            _airTop = Math.Max(_airTop, (int)_now.Y);
            return;
        }
        if (_airSince >= 0 && _airPasses >= AirLeast)
            Log(s, $"jump from {_airSince} for {_airPasses} passes, rise {_airTop - _airFloor} lap {Lap} seg {c.B(ScrCar.playerSegmentIndex)}");
        _airSince = -1;
    }

    /// <summary>Picture units a frame per world speed: one original pass moves worldX/ZSpeed x $EE/256 x 64/4096 ground
    /// units and worldYSpeed x $EE/256 x 128/256 wheel units, at Rate passes a frame; the picture's x, z are doubled world
    /// units, its heights whole.</summary>
    const double CarryXz = 0xEE / 256.0 * 64 / 4096 * ScrRoad.Scale * Rate * 2, CarryY = 0xEE / 256.0 * 128 / 256 * ScrRoad.Rise / 32 * Rate;

    /// <summary>THE WRECK: the car comes apart where it is, the pieces carrying its speed, and is out of the race - once the
    /// RestartAfter passes (the collapse and its debris) it is Out (a player's race lost).</summary>
    /// <summary>The wreck: logged and counted; the car goes on as the original's physics takes it (initiateCarWreck: no throttle,
    /// heavy drag) - off the edge it falls - until it comes to rest (Settled), where it breaks up (BreakUp).</summary>
    void Wreck(WorldState s)
    {
        var c = Car;
        Log(s, $"wreck lap {Lap} seg {c.B(ScrCar.playerSegmentIndex)} section {_lastStrip} dmg {Damage} x {_now.X:0} z {_now.Z:0} y {_now.Y:0} vz {c.W(ScrCar.carLocalVelocityZ)} pass {Passes}");
        Wrecks++;
        _wreck = 1;
    }

    /// <summary>Checks only: HUNTER_SCR_WRECK=blank wrecks the player's car at that blank.</summary>
    static readonly int? CheckWreckAt = int.TryParse(Environment.GetEnvironmentVariable("HUNTER_SCR_WRECK"), out var w) ? w : null;

    /// <summary>Passes a wreck goes on before it breaks up wherever it is.</summary>
    const int WreckMost = 600;
    /// <summary>A wreck's forward speed under which it is taken as stopped (the original's carLocalVelocityZ).</summary>
    const int WreckStill = 0x200;

    /// <summary>A wreck at rest: its wheels on the ground and either off the road (landed on the land) or all but stopped -
    /// or gone on WreckMost passes.</summary>
    bool Settled(ScrCar c)
    {
        if (_wreck > WreckMost) return true;
        if (c.B(ScrCar.wheelMovementActive) == 0) return false;               // still in the air
        var vz = Math.Abs((int)c.W(ScrCar.carLocalVelocityZ));
        return (c.B(ScrCar.offTrackStateFlags) & 0x80) != 0 || vz < WreckStill;
    }

    /// <summary>The wreck comes apart where it came to rest: hidden, its pieces drawn (Objects.Wrecked) from the record as it was
    /// last drawn - its place, turn and ground word together (the drawn car glides a pass behind the physics: the newest pass's
    /// height with the drawn ground word stood the pieces up to a pass's fall too high).</summary>
    void BreakUp(WorldState s, Entity e)
    {
        var c = Car;
        Log(s, $"break up after {_wreck} passes x {_now.X:0} z {_now.Z:0} y {_now.Y:0} vy {c.W(ScrCar.worldYSpeed)} vz {c.W(ScrCar.carLocalVelocityZ)} drawn y {e.W(0x4C)} ground word {e.W(0x74)}");
        Objects.Wrecked?.Invoke((byte[])e.B.Clone(), ((float)(c.W(ScrCar.worldXSpeed) * CarryXz), (float)(c.W(ScrCar.worldYSpeed) * CarryY), (float)(c.W(ScrCar.worldZSpeed) * CarryXz)));
        _broken = 1;
        e.SetW(0x4C, HiddenY); e.SetW(0x74, HiddenY); e.SetW(0x3E, 0);
    }

    /// <summary>Wrecked and its blink run out: out of the race.</summary>
    public bool Out { get; private set; }

    /// <summary>The boost is burning this pass (the original's flag: the flames).</summary>
    /// <summary>The car's pitch and roll words (pitch nose up positive, roll as the original's cameraAngleZ) glided between
    /// passes as the record is - for the in-car view, finer than the record's bytes.</summary>
    public (int Pitch, int Roll) ViewAngles { get; private set; }
    /// <summary>The body's height (world units) glided between passes: the original's camera, the in-car eye.</summary>
    public double EyeHeight { get; private set; }
    double _wasEye, _nowEye;

    public bool Boosting => (Car.B(ScrCar.boostActiveFlag) & 0x80) != 0;
}
