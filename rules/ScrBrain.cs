namespace Hunter.Rules;

/// <summary>STUNTIN's AI driver: the original opponent's rules (StuntCarRacer.s processOpponentLogic, docs/scr-physics.md
/// "The opponent") as a brain that drives a REAL car - an original-physics ScrCar (ScrDrive) - with a stick, as a player
/// would. The original's opponent rides the track; here the same rules decide what a driver wants and the stick gets it:
/// - SPEED: each piece's limit worked out backwards round the lap from the corners (a corner = the cornering skill, each
///   piece before it the next one's + $0A, at most $7F = none) - the original's segmentVisibilityData; the throttle up
///   below it, the brake above it (the original's throttle latches, so up and down are both needed).
/// - LANE (0 the left edge .. 255 the right, the original's opponentLateralPosition): $40, or $6E when aggressive, from
///   its own side (mirrored for an odd driver number); the middle ($80) when a corner is within the next 2 pieces; near
///   another car its traits decide - aggressive ($08) keeps to that car's side (blocks), follow ($02) takes its lane,
///   overtake ($20) pulls out to the other side when behind it.
/// - STICK: steered toward the road's way a strip ahead plus a share of the lane error, feathered (on for a share of the
///   passes in proportion to the want) - the original's corners need it: centred they turn too little, held too much.
/// - REAL-CAR SENSE the original's fake needed none of: corners two speed steps slower; lined up in the middle before a crest,
///   straight at a jump and over a crest (but back in off an edge, and never on a corner); a run of jumps at the run's
///   highest speed, the boost there (wheels down, pointing down the road) while under it; off the throttle running wide in
///   a corner; a lane change turns it at most LaneTurn off the road's way, gentler the faster (off a corner's approach).
/// Better than the original where it was a fake: it drives the real physics, so it can fly, land short, slide and fall.</summary>
public sealed class ScrBrain
{
    /// <summary>The original's traits bits.</summary>
    public const int Follow = 0x02, Aggressive = 0x08, Overtake = 0x20;

    public int Traits { get; }
    public int Driver { get; }
    /// <summary>The corner speed limit, the original's aiCorneringSkill scale (speed byte = carLocalVelocityZ >> 8).</summary>
    public int CorneringSkill { get; }
    public string Name { get; }

    int[]? _limits;
    readonly Dictionary<int, int> _shape = [];
    readonly HashSet<int> _inRun = [];                                       // pieces of a run of jumps (and the 3 before)
    int _pass;
    /// <summary>Near a jump, a heading off the road's way by more than this (a turn is $10000: about 3.3 degrees) is steered.</summary>
    const int JumpDeadZone = 600;
    /// <summary>Near a jump, a car closer to an edge than this lane (0-255; the car is about 54 wide) steers back in.</summary>
    const int SafeLane = 0x30;
    /// <summary>The lanes a car aims for (0-255): no target nearer an edge than EdgeLane - a car (about 54 wide) aimed at
    /// $20 had 5 lanes left, and slid the rest off in a corner.</summary>
    const int EdgeLane = 0x40;
    /// <summary>A straight piece whose road falls more than this from one edge to the other (world units; a corner's full bank
    /// is ~910 across 576) is a banked straight: steering down it, a car slides off its low edge.</summary>
    const int BankedStraight = 800;
    /// <summary>Outside EdgeLane the pull back may turn the car up to EdgeTurn off the road's way. Its pull eases with speed
    /// as a lane change's does: at full pull a car off Ski Jump's jump 39 at $43, near the left edge, turned 5 degrees in, then
    /// at EdgeLane the pull fell to the eased one, the stick went the other way and the car slid off the right edge.</summary>
    const int EdgeTurn = 3 * LaneTurn;
    /// <summary>Running wide brakes only above this speed: braking still is reverse (a car held on the brake at the edge
    /// stopped, then backed off the road).</summary>
    const int BrakeAbove = 0x10;
    /// <summary>The most a lane change turns the car off the road's way (a turn is $10000: about 6.6 degrees).</summary>
    const int LaneTurn = 1200;
    /// <summary>The lane's pull on the heading (a turn per lane off it), full below speed LanePullBelow, less above.</summary>
    const int LanePull = 24, LanePullBelow = 30;
    /// <summary>The corners' speed one of the original's steps ($0A) under the cornering skill: there a real car laps in the
    /// original opponent's time (at the skill itself it laps quicker).</summary>
    const int CornerDrop = 0x0A;
    /// <summary>A car this near ahead (world units along the road; two cars touch at about 142) and within FollowLanes
    /// of my lane (a car is about 63 lanes wide) is followed at its speed.</summary>
    const int FollowGap = 280, FollowLanes = 0x48, FollowSlower = 256;
    bool _following;
    int _limitPiece = -1;
    /// <summary>A crest: within CrestAhead strips the road's climb a strip falls by more than CrestDrop (world units) - a car
    /// carried by the climb leaves the ground there, so it is driven as a jump.</summary>
    const int CrestAhead = 6, CrestDrop = 80;
    /// <summary>A car this close over the road (world units, the record's height) has its wheels on it.</summary>
    const int GroundedBy = 24;
    /// <summary>Strips before a crest from which a car makes for the middle of the road.</summary>
    const int LineUp = 20;
    /// <summary>The boost only with the heading this close to the road's way (a turn is $10000: about 2.2 degrees).</summary>
    const int BoostAligned = 400;
    /// <summary>The boost in the last BoostBefore strips before a jump too, under its speed: without it a real car reaches the
    /// takeoff well under the original's jump speeds and lands on the far lip.</summary>
    const int BoostBefore = 12, RunCost = 10;
    /// <summary>The spare fuel is burnt only this far under the straight's limit (speed units), and with no corner and no jump
    /// on this piece or the next StraightClear.</summary>
    const int StraightUnder = 4, StraightClear = 3;
    static bool ClearAhead(ScrRoad road, int[] lim, int piece)
    {
        for (var k = 0; k <= StraightClear; k++)
        {
            var p = (piece + k) % lim.Length;
            if ((road.Steer[p].Flags & 0x80) != 0 || (lim[p] & 0x80) != 0) return false;
        }
        return true;
    }
    /// <summary>A corner that leads straight into a jump (one starting within IntoJumpStrips of the corner's end, no corner
    /// between; all of a corner's pieces in a row) is entered JumpCornerLift faster and driven through flat out, boosting with
    /// its wheels down (JumpCorners): from the usual corner speed a real car reaches such a jump's takeoff well under its speed
    /// (Hump Back's: ~13500 against ~16000 needed; High Jump's spike wants the corner's whole run-up) and lands on the far lip.</summary>
    const int JumpCornerLift = 0x0B, IntoJumpStrips = 25;
    readonly HashSet<int> _jumpCorners = [];
    bool IntoJump(ScrRoad road, int piece) => JumpAfter(road, piece) >= 0;
    /// <summary>Corners into a jump over a spike: no running wide there - the jump needs all the speed the corner gives
    /// (SpikeJumps; High Jump's car stays on the road through its corner flat out).</summary>
    readonly HashSet<int> _spikeCorners = [];
    /// <summary>The jump a corner leads straight into (IntoJump) - a listed one, or a gap's lip (one a car must fly
    /// too: Draw Bridge's at piece 12, right after a corner, wants ~$4C at its lip and the corner speed gave $46) - its
    /// piece, or -1.</summary>
    int JumpAfter(ScrRoad road, int piece)
    {
        var gaps = Gaps(road);
        int n = road.Sections.Count, pieces = road.Steer.Count, last = piece;
        while ((road.Steer[(last + 1) % pieces].Flags & 0x80) != 0 && (last + 1) % pieces != piece) last = (last + 1) % pieces;
        var end = road.Piece.ToList().LastIndexOf(last);                    // the end of the whole corner (its pieces in a row)
        for (var k = 1; k <= IntoJumpStrips; k++)
        {
            int s0 = (end + k) % n, p = road.Piece[s0];
            if (p == last) continue;
            if (road.Obstacles.Any(o => o.Piece == p) || gaps[s0]) return p;
            if ((road.Steer[p].Flags & 0x80) != 0) return -1;
        }
        return -1;
    }
    bool JumpAhead(ScrRoad road, int strip)
    {
        var n = road.Sections.Count;
        var gaps = Gaps(road);
        for (var k = 1; k <= BoostBefore; k++)
        {
            int s0 = (strip + k) % n, p = road.Piece[s0], q = road.Piece[(s0 - 1 + n) % n];
            if (p != q && road.Obstacles.Any(o => o.Piece == p) || gaps[s0]) return true;
        }
        return false;
    }
    bool[]? _gaps;

    /// <summary>A GAP (one the track's list of jumps leaves out): the road drops more than GapDepth below a strip and
    /// climbs back to within GapBack of it no more than GapLong strips on, no listed jump within a piece - a car must
    /// fly it. Per strip: the lip.</summary>
    bool[] Gaps(ScrRoad road)
    {
        if (_gaps is not null) return _gaps;
        var n = road.Sections.Count;
        double H(int i) { var c = road.Sections[(i % n + n) % n]; return (c.LY + c.RY) / 2; }
        var lip = new bool[n];
        for (var i = 0; i < n; i++)
        {
            if (H(i + 1) > H(i) - GapDepth) continue;
            var p = road.Piece[i];                                           // a listed jump's own gap is not one
            if (road.Obstacles.Any(o => Math.Abs((o.Piece - p + road.Steer.Count + road.Steer.Count / 2) % road.Steer.Count - road.Steer.Count / 2) <= 1)) continue;
            for (var m = 2; m <= GapLong; m++)
                if (H(i + m) >= H(i) - GapBack) { lip[i] = true; break; }
        }
        return _gaps = lip;
    }
    const int GapDepth = 400, GapBack = 200, GapLong = 12;

    /// <summary>THE RUN-IN TO A GAP: from GapRunFrom to BoostBefore strips before its lip the car keeps under
    /// GapSpeed - a car must be on the road at the lip; one flying in off a jump before it (Stepping Stones' ramp onto the
    /// plateau, boosted to 17700) came down on the lip nose first. Before the run-in the limit falls to it a step a strip over
    /// GapEaseIn strips, so the car is at GapSpeed when the run-in starts (braking only inside it, one arriving at
    /// $51 was still at $42 off that ramp and came down on the gap's kicker); not over a listed jump before the run-in
    /// (that jump keeps its own speed). Only with a crest between the car and the lip's boost (a car that cannot fly in
    /// needs no run-in: out of Draw Bridge's corner at piece 10 it only cost the speed the gap wants). Null: none.</summary>
    int? GapLimit(ScrRoad road, int strip)
    {
        var n = road.Sections.Count;
        var gaps = Gaps(road);
        var firstJump = int.MaxValue;                                        // strips to the next listed jump's first strip
        for (var k = 1; k <= GapRunFrom + GapEaseIn && firstJump == int.MaxValue; k++)
        {
            int s0 = (strip + k) % n, p = road.Piece[s0], q = road.Piece[(s0 - 1 + n) % n];
            if (p != q && road.Obstacles.Any(o => o.Piece == p)) firstJump = k;
        }
        var crests = Crests(road);
        for (var k = BoostBefore + 1; k <= GapRunFrom + GapEaseIn; k++)
        {
            if (!gaps[(strip + k) % n]) continue;
            var flyIn = false;                                               // a crest before the boost to the lip: the car may
            for (var j = 1; j <= k - BoostBefore && !flyIn; j++) flyIn = crests[(strip + j) % n];   // fly in
            if (!flyIn) return null;
            return k <= GapRunFrom ? GapSpeed
                 : firstJump > k - GapRunFrom ? GapSpeed + k - GapRunFrom : null;
        }
        return null;
    }
    const int GapRunFrom = 25, GapSpeed = 0x37, GapEaseIn = 40;

    /// <summary>A CLIMB'S TOP BEFORE A CORNER: a long steep climb (TopClimbLong strips each climbing TopClimb or more, ending
    /// within 6 strips of the top) that levels off (TopFlat or less a strip) with a corner starting within TopCorner strips
    /// past the top. A car carried up such a climb leaves the road at the top and flies on into the corner with no grip to
    /// turn (Ski Jump's ramp after its jump: over the top at 14000, down 16 strips on inside the banked corner, straight off
    /// its outer edge). From TopRunIn strips before the top the car keeps under TopSpeed, braking as soon as it is on its
    /// wheels. The run-in stops short of a listed jump's piece: the jump keeps the original's speed (Ski Jump's kicker on
    /// the climb, $42 - the car flies most of the way up, lands near the top at about $36, brakes and goes over at $27-$31;
    /// held at TopSpeed from before the kicker it crawled up at $1C, about 230 passes a lap lost). Per strip: in such a
    /// run-in.</summary>
    bool[] TopRunIns(ScrRoad road)
    {
        if (_topRunIns is not null) return _topRunIns;
        var n = road.Sections.Count;
        double H(int i) { var c = road.Sections[(i % n + n) % n]; return (c.LY + c.RY) / 2; }
        double Climb(int i) => H(i + 1) - H(i);
        bool Steep(int end) { for (var k = 0; k < TopClimbLong; k++) if (Climb(end - k) < TopClimb) return false; return true; }
        var at = new bool[n];
        for (var t = 0; t < n; t++)
        {
            if (Climb(t) > TopFlat || Climb(t - 1) <= TopFlat) continue;     // the first level strip
            var steep = false;
            for (var s = t - 6; s < t && !steep; s++) steep = Steep(s);
            if (!steep) continue;
            var corner = false;
            for (var j = 1; j <= TopCorner && !corner; j++) corner = (road.Steer[road.Piece[(t + j) % n]].Flags & 0x80) != 0;
            if (!corner) continue;
            for (var k = 0; k <= TopRunIn; k++)
            {
                var i = ((t - k) % n + n) % n;
                if (road.Obstacles.Any(o => o.Piece == road.Piece[i])) break;   // back to a listed jump: the run-in starts past it
                at[i] = true;
            }
        }
        return _topRunIns = at;
    }
    bool[]? _topRunIns;
    /// <summary>The climb's rate and the level road's (world units a strip: a ground height of 64 / 16, x ScrRoad.Rise).</summary>
    const double TopClimb = 64 * ScrRoad.Rise, TopFlat = 16 * ScrRoad.Rise;
    const int TopClimbLong = 8, TopCorner = 16, TopRunIn = 26, TopSpeed = 0x2C;

    /// <summary>A JUMP OVER A SPIKE: a listed jump with a lip (the road dropping SpikeDrop or more a strip) on its piece or the
    /// next, and within SpikeReach strips past it the road standing more than SpikeOver higher than the lip and falling back
    /// under the lip within SpikeWide strips - a thing to fly over, not land on (High Jump's spike, 2976 over its lip, before a
    /// landing ramp topped by a wall higher than the lip). The car needs all the speed it can make: no limit on the jump's
    /// pieces and the boost the whole run-up (BigClimbs). (Leaving the lip at the listed $4E it cleared the spike and struck
    /// the landing ramp's top edge; at $54 or more it came down on the ramp's slope.)</summary>
    HashSet<int> SpikeJumps(ScrRoad road)
    {
        if (_spikeJumps is not null) return _spikeJumps;
        var n = road.Sections.Count;
        double H(int i) { var c = road.Sections[(i % n + n) % n]; return (c.LY + c.RY) / 2; }
        var at = new HashSet<int>();
        for (var i = 0; i < n; i++)
        {
            if (H(i) - H(i + 1) < SpikeDrop) continue;
            var spike = false;
            for (var k = 1; k <= SpikeReach && !spike; k++)
                if (H(i + k) > H(i) + SpikeOver)
                    for (var m = 1; m <= SpikeWide && !spike; m++) spike = H(i + k + m) < H(i);
            if (!spike) continue;
            var lip = road.Piece[i];
            foreach (var o in road.Obstacles)
                if (o.Piece == lip || (o.Piece + 1) % road.Steer.Count == lip) at.Add(o.Piece);
        }
        return _spikeJumps = at;
    }
    HashSet<int>? _spikeJumps;
    const int SpikeDrop = 1200, SpikeReach = 24, SpikeOver = 1000, SpikeWide = 4;

    /// <summary>A BIG JUMP: a listed jump whose speed byte is BigJump or more (or a jump over a spike) - more than a car's engine gives it on the flat
    /// (Big Ramp's $56). Per strip: up the climb to its lip (a crest on its piece within ClimbStrips, no corner between) - the
    /// boost the whole way up (a car boosted only the last BoostBefore strips left the lip at 17400 and landed far short; the
    /// whole climb gives about 20500, enough for ScrRail).</summary>
    bool[] BigClimbs(ScrRoad road)
    {
        if (_bigClimbs is not null) return _bigClimbs;
        var n = road.Sections.Count;
        var crest = Crests(road);
        var big = road.Obstacles.Where(o => (o.Speed & 0x7F) >= BigJump || SpikeJumps(road).Contains(o.Piece)).Select(o => o.Piece).ToHashSet();
        var at = new bool[n];
        for (var i = 0; i < n; i++)
            for (var k = 1; k <= ClimbStrips; k++)
            {
                var j = (i + k) % n;
                if ((road.Steer[road.Piece[j]].Flags & 0x80) != 0) break;            // a corner between: not this climb
                if (crest[j] && big.Contains(road.Piece[j])) { at[i] = true; break; }
            }
        return _bigClimbs = at;
    }
    bool[]? _bigClimbs;
    /// <summary>A big jump's speed byte and how far back its climb's boost reaches; the fuel a climb costs (3 units in a run up
    /// Big Ramp, kept for each lap still to come).</summary>
    const int BigJump = 0x50, ClimbStrips = 55, ClimbCost = 4;
    bool[]? _crests;

    /// <summary>Per strip: a crest within CrestAhead strips (the road's mean height, strip to strip).</summary>
    bool[] Crests(ScrRoad road)
    {
        if (_crests is not null) return _crests;
        var n = road.Sections.Count;
        double H(int i) { var c = road.Sections[(i % n + n) % n]; return (c.LY + c.RY) / 2; }
        double Climb(int i) => H(i + 1) - H(i);
        var crest = new bool[n];
        for (var i = 0; i < n; i++)                                          // from the strip before (the lip's own strip too)
            for (var a = i - 1; a < i + CrestAhead && !crest[i]; a++)
                for (var b = a + 1; b <= i + CrestAhead && !crest[i]; b++)
                    crest[i] = Climb(a) - Climb(b) > CrestDrop;
        return _crests = crest;
    }

    /// <summary>A FLIGHT off the road's shape at a constant speed byte, from the first strip of a piece: the car follows the
    /// road (its speed along the slope; height in the original's units is half ours: Rise = 2 x Scale) until the road falls
    /// away under the path it would fly, then flies (ScrRail's steps and gravity) until it meets the road. Impact: its speed
    /// into the road there (speed units, + into it), the strip it lands on, the passes it flew; null: no flight within
    /// FlightStrips.</summary>
    public static (double Impact, int Land, int Passes, double Launch, int Off)? Flight(ScrRoad road, int piece, int speed)
    {
        var n = road.Sections.Count;
        var start = road.Piece.ToList().IndexOf(piece);
        if (start < 0) return null;
        var at = new double[FlightStrips + 1];                               // distance along, from the start strip's middle
        var h = new double[FlightStrips + 1];
        for (var k = 0; k <= FlightStrips; k++)
        {
            var c = road.Sections[(start + k) % n];
            h[k] = (c.LY + c.RY) / 2;
            if (k == 0) continue;
            var b = road.Sections[(start + k - 1) % n];
            at[k] = at[k - 1] + Math.Sqrt(Math.Pow((c.LX + c.RX - b.LX - b.RX) / 2, 2) + Math.Pow((c.LZ + c.RZ - b.LZ - b.RZ) / 2, 2));
        }
        int StripOf(double d) { var k = 0; while (k < FlightStrips - 1 && at[k + 1] <= d) k++; return k; }
        double H(double d) { var k = StripOf(d); var f = (d - at[k]) / Math.Max(1e-6, at[k + 1] - at[k]); return h[k] + (h[k + 1] - h[k]) * Math.Clamp(f, 0, 1); }
        double Slope(double d) { var k = StripOf(d); return (h[k + 1] - h[k]) / Math.Max(1e-6, at[k + 1] - at[k]) / 2; }   // the original's units
        var v = speed * 256.0;
        double d = 0, y = h[0], vh = 0, vy = 0;
        double? flew = null; double launch = 0; var off = -1;                // passes in the air; the climb and strip at takeoff
        const double f = 1.0 / FlightSub;                                    // a pass in FlightSub steps: a pass is longer than a strip
        for (var step = 0; step < 2000 * FlightSub && d < at[FlightStrips - 1]; step++)
        {
            if (flew is null)
            {
                var a = Math.Atan(Slope(d));
                (vh, vy) = (v * Math.Cos(a), v * Math.Sin(a));
                double nd = d + FlightStep * vh * f, ny = y + FlightStepY * (vy - FlightGravity * f) * f;
                if (ny > H(nd) + 0.5) { flew = 0; launch = vy / vh; off = (start + StripOf(d)) % n; }
                else { (d, y) = (nd, H(nd)); continue; }
            }
            vy -= FlightGravity * f;
            d += FlightStep * vh * f; y += FlightStepY * vy * f;
            flew += f;
            if (y > H(d)) continue;
            if (flew < MinFlight) { flew = null; y = H(d); continue; }       // a hop over a kink in the road: back on it
            var s = Slope(d);
            return ((s * vh - vy) / Math.Sqrt(1 + s * s) / 256, (start + StripOf(d)) % n, (int)Math.Round(flew.Value), launch, off);
        }
        return null;
    }
    const int FlightStrips = 120, MinFlight = 3, FlightSub = 16;

    /// <summary>A JUMP'S SPEED from the road's shape, never above the listed speed byte (low 7 bits): the listed one while a
    /// Flight at it lands no harder than HardLanding (or lands on the draw bridge, whose leaves move); else ShapeMargin under
    /// the highest slower speed that lands softly (the median impact over speeds ShapeReach either side no more than
    /// SoftLanding: it rides over a speed whose path just grazes a tip). The original's table was set for its car on rails: a
    /// real car leaving Big Ramp's first ramp at it lands on the far side of the hump past it. Never raised, and kept off a
    /// takeoff climbing more than SteepLaunch (the original's units): off a steep ramp a real car flies higher and further
    /// than Flight's path (High Jump's spike ramp: about a quarter more climb; its first jump slowed to Flight's soft speed
    /// landed harder). Kept too when the takeoff is past the next piece (Draw Bridge's last run: the car speeds up downhill
    /// from the listed piece to a takeoff four pieces on).</summary>
    public static int ShapeSpeed(ScrRoad road, int piece, int listed, bool bridge = false)
    {
        listed &= 0x7F;
        if (Flight(road, piece, listed) is not { } at) return listed;
        if (at.Launch > SteepLaunch) return listed;
        var from = road.Piece[at.Off];                                       // a takeoff further on: the car's speed there is
        if (from != piece && from != (piece + 1) % road.Steer.Count) return listed;   // that piece's (and the slope's)
        if (bridge && road.Piece[at.Land] is >= ScrBridge.First - 1 and <= ScrBridge.Last + 1) return listed;   // onto the draw
                                                                                                                 // bridge: its leaves move
        var hard = new Dictionary<int, double?>();
        double? Hard(int v) => hard.TryGetValue(v, out var h) ? h : hard[v] = Flight(road, piece, v) is { } f ? Math.Abs(f.Impact) : null;
        bool Soft(int v)
        {
            var near = Enumerable.Range(v - ShapeReach, 2 * ShapeReach + 1).Select(Hard).Where(h => h is not null).Select(h => h!.Value).OrderBy(h => h).ToList();
            return near.Count > ShapeReach && near[near.Count / 2] <= SoftLanding;
        }
        if (Hard(listed) is not { } atListed || atListed <= HardLanding) return listed;
        for (var top = listed - 1; top >= ShapeLow; top--)
            if (Soft(top)) return Math.Max(ShapeLow, top - ShapeMargin);
        return listed;
    }
    const int ShapeReach = 3, SoftLanding = 10, HardLanding = 16, ShapeMargin = 0, ShapeLow = 0x28;
    const double SteepLaunch = 0.2;
    const double FlightStep = 0xEE / 256.0 * 128 / 256 * ScrRoad.Scale / 32, FlightStepY = 0xEE / 256.0 * 128 / 256 * ScrRoad.Rise / 32, FlightGravity = 320;

    // THE LEADER'S SLIP (the original's processOpponentAI 5470-5533, setAITargetSpeed 12649, the lateral move 12416-12434):
    // an opponent ahead of the player, on a straight just off a corner (aiPatternControlFlags: the last pass's piece's
    // corner bit, EOR its reverse bit >> 1), not near a jump, may lose it: when a draw of 0-31 is no more than its driver
    // number, for 16 passes it weaves - its lane moved 9 of 255 a pass to the sign of the original's sine table
    // (aiMovementPatterns), read from index (timer + 8, or + 16 by that bit 6) + 5 - and aims $19 slower. Computer cars only.
    static readonly int[] Patterns = [32, 80, 96, 112, 112, 96, 80, 32, -32, -80, -96, -112, -112, -96, -80, -32];
    const int SlipPasses = 0x10, SlipStep = 9, SlipSlower = 0x19;
    int _slip, _slipOffset, _patternFlags, _weave, _slipSpeed;
    long _lastPass = -1;
    Random? _draw;
    /// <summary>The slip draw's seed: a league race's own, else fixed by the driver.</summary>
    readonly int? _seed;
    /// <summary>Slips so far (a probe's count).</summary>
    public int Slips { get; private set; }

    /// <summary>Once an original pass: the slip's timer and the weave, or the chance of a new slip.</summary>
    void SlipPass(WorldState s, ScrDrive drive, ScrRoad road, int piece)
    {
        _draw ??= new Random(_seed ?? Driver * 7919 + 17);
        if (_slip > 0)
        {
            var idx = (_slip + _slipOffset) & 15;
            _slip--;
            _weave = Math.Clamp(_weave + Math.Sign(Patterns[(idx + 5) & 15]) * SlipStep, -0x80, 0x80);
        }
        else
        {
            if (_weave != 0) _weave -= Math.Sign(_weave) * Math.Min(SlipStep, Math.Abs(_weave));   // back to its own lane
            var lim = Limits(road, s.Ground.Road!.Bridge is not null);
            var leading = s.ScrDrive is { } p && !double.IsNaN(p.Progress(road)) && drive.Progress(road) > p.Progress(road);
            if ((lim[piece] & 0x80) == 0 && leading && (road.Steer[piece].Flags & 0x80) == 0 && (_patternFlags & 0x80) != 0 && !JumpWithin(road, piece))
            {
                _slipOffset = (_patternFlags & 0x40) != 0 ? 0x10 : 8;
                if (_draw.Next(32) <= Driver) { _slip = SlipPasses; Slips++; _slipSpeed = drive.Car.W(ScrCar.carLocalVelocityZ) >> 8; }
            }
        }
        _patternFlags = ((road.Steer[piece].Reverse >> 1) ^ road.Steer[piece].Flags) & 0xFF;
    }

    /// <summary>A jump within the run-up a car needs to reach its speed (ScrDrive.RunUp strips from the piece's start): no slip
    /// there - a slip leaves the car SlipSlower under its speed, too slow at the takeoff.</summary>
    static bool JumpWithin(ScrRoad road, int piece)
    {
        var n = road.Sections.Count;
        var at = road.Piece.ToList().IndexOf(piece);
        for (var k = 0; k < ScrDrive.RunUp; k++)
        {
            var p = road.Piece[(at + k) % n];
            if (road.Obstacles.Any(o => o.Piece == p)) return true;
        }
        return false;
    }

    public ScrBrain(string name, int driver, int traits, int corneringSkill, int? seed = null)
    {
        (Name, Driver, Traits, _seed) = (name, driver, traits, seed);
        if (seed is { } sd)
        {
            _dice = new Random(sd ^ 0x5BD1E995);
            CornerRoll = _dice.Next(CornerRollLow, CornerRollHigh + 1);
            LaneRoll = _dice.Next(-LaneRollReach, LaneRollReach + 1);
            if (!DiceParts.Contains("corner")) CornerRoll = 0;
            if (!DiceParts.Contains("lane")) LaneRoll = 0;
            if (DiceParts.Contains("phase")) _phase = _dice.Next(8);
        }
        CorneringSkill = corneringSkill + CornerRoll;
    }

    /// <summary>THE RACE'S DICE (a seeded driver only; unseeded, it drives as it always has): its corner speed this race, a few
    /// speed bytes either side of its skill; its home lane moved up to LaneRollReach; and where its steering's feathering beat
    /// starts - so no two races take the same line.</summary>
    readonly Random? _dice;
    public int CornerRoll { get; }
    /// <summary>Which of the dice are rolled (checks turn parts off one at a time): corner, lane, phase.</summary>
    public static string DiceParts { get; set; } = "corner,lane,phase";
    readonly int _phase;
    public int LaneRoll { get; }
    const int CornerRollLow = -6, CornerRollHigh = 3, LaneRollReach = 0x18;

    /// <summary>The piece speed limits as the original works them out (StuntCarRacer.s 4703-4774, segmentVisibilityData):
    /// two laps backwards from the last piece; a listed obstacle (a jump) takes its own speed byte (ShapeSpeed's), its top bit marking it
    /// and the 3 pieces before; a corner takes the cornering skill and leaves skill - $0A for the piece before; any other
    /// piece the one after's + $0A while that stays under $80. Kept as the original's bytes (top bit = an obstacle near);
    /// a speed compares against the low 7 bits.</summary>
    int[] Limits(ScrRoad road, bool bridge)
    {
        if (_limits is not null) return _limits;
        var n = road.Steer.Count;
        var lim = new int[n];
        int carry = 0x7C, repeat = 0;                                        // tempByte4, segmentRepeatCounter
        for (var lap = 0; lap < 2; lap++)
            for (var p = n - 1; p >= 0; p--)
            {
                var ob = road.Obstacles.FirstOrDefault(o => o.Piece == p, (Piece: -1, Speed: 0));
                if (ob.Piece >= 0)
                {
                    var speed = _shape.TryGetValue(p, out var sp) ? sp : _shape[p] = ShapeSpeed(road, p, ob.Speed, bridge);
                    if (SpikeJumps(road).Contains(p)) speed = 0x7F;
                    lim[p] = (ob.Speed & 0x80) | speed;
                    if ((ob.Speed & 0x80) != 0) repeat = 3;
                    carry = speed;
                    continue;
                }
                int d0;
                if ((road.Steer[p].Flags & 0x80) != 0)
                {
                    var into = IntoJump(road, p);
                    var skill = CorneringSkill - CornerDrop + (into ? JumpCornerLift : 0);
                    carry = (skill - 0x0A) & 0xFF; d0 = into ? 0x7F : skill;
                    if (into) _jumpCorners.Add(p);
                    if (into && SpikeJumps(road).Contains(JumpAfter(road, p))) _spikeCorners.Add(p);
                }
                else { if (((carry + 0x0A) & 0x80) == 0) carry += 0x0A; d0 = carry; }
                if (repeat > 0) { repeat--; d0 |= 0x80; }
                lim[p] = d0 & 0xFF;
            }
        // A RUN OF JUMPS (jumps 2 pieces apart or closer - stepping stones) takes the run's highest speed at each: the same gap
        // needs the same speed of a real car (the original's falling speeds, its car on rails, landed a real one on the next
        // stone's edge, each landing slower)
        var jumps = road.Obstacles.Select(o => o.Piece).Distinct().ToList();
        foreach (var p in jumps)
        {
            var run = new HashSet<int> { p };
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var q in jumps)
                    if (!run.Contains(q) && run.Any(r => Math.Abs(r - q) <= 2)) { run.Add(q); grew = true; }
            }
            var top = run.Max(q => lim[q] & 0x7F);
            lim[p] = (lim[p] & 0x80) | top;
            if (run.Count > 1)                                               // a run: its pieces and the 3 before boost
                for (var q = run.Min() - 3; q <= run.Max(); q++) _inRun.Add((q + lim.Length) % lim.Length);
        }
        return _limits = lim;
    }

    /// <summary>DRAW BRIDGE's timing: the bridge holds at whatever its leaves are at when a car reaches its first piece, so a
    /// car arriving with them raised runs up a steep leaf (a hard hit) and lands hard past it. From BridgeLook pieces before
    /// it, the phase the leaves will have when the car gets there at its speed (they step one a pass while free) is worked
    /// out; with them higher than BridgeLow then, the car eases off (arriving later). Held raised by the other car, it stays
    /// short of piece HoldFrom (a computer car there keeps a held bridge held). THE MOMENT IS CHOSEN ONCE (_bridgeDue, the
    /// phase the leaves will be at): the first lowest one the car reaches at the speed it has when its speed has settled - not
    /// at its piece's limit, which on the climb to the bridge it may never get (a moment counted on and missed is braked for
    /// too late) - and held to; given up only when it has passed or would need more than the limit. Null: no limit.</summary>
    int? BridgeWait(WorldState s, ScrRoad road, ScrBridge bridge, int strip, int piece, int speed, int limit)
    {
        var settled = _probe;                                                // (a trial's copy: the speed it is set to)
        if (!_probe)
        {
            settled = _bridgeSpeeds.Count == BridgeSettle && speed <= _bridgeSpeeds.Peek();   // no faster than BridgeSettle passes ago
            _bridgeSpeeds.Enqueue(speed);
            if (_bridgeSpeeds.Count > BridgeSettle) _bridgeSpeeds.Dequeue();
        }
        if (piece >= ScrBridge.First || piece < ScrBridge.First - BridgeLook) { _bridgeDue = -1; return null; }
        var n = road.Sections.Count;
        double to = 0, toHold = -1;
        for (int k = 0, i = strip; k < n && road.Piece[i] != ScrBridge.First; k++, i = (i + 1) % n)
        {
            if (toHold < 0 && road.Piece[i] >= ScrBridge.HoldFrom) toHold = to;
            var a = road.Sections[i]; var b = road.Sections[(i + 1) % n];
            to += Math.Sqrt(Math.Pow((b.LX + b.RX - a.LX - a.RX) / 2, 2) + Math.Pow((b.LZ + b.RZ - a.LZ - a.RZ) / 2, 2));
        }
        if (bridge.Held)
        {                                                                    // held: it goes on a low one; short of HoldFrom it
            if (Low(bridge.Phase) || toHold < 0 || piece >= ScrBridge.HoldFrom) return null;   // waits for a raised one to be
            return (int)Math.Min(speed, toHold / BridgeStopIn);              // freed (past it, waiting would keep it held)
        }
        // free: the leaves are lowest between phases $0F and $10 (of each $20)
        double Needed(double t) => to * WorldPerPassAt / t / 256;            // the speed byte that arrives in t passes
        const double Aim = 0.5 + BridgeEarly;                                // the middle of the lowest pair of phases, less what it gains
        if (_bridgeDue >= 0)
        {
            var left = (_bridgeDue - bridge.Phase) & 0xFF;                   // passes to the chosen moment (the phase steps one a pass)
            if (left < 4 * 0x20 && Needed(left + Aim) <= limit) return (int)Needed(left + Aim) - BrakeSlack;
            _bridgeDue = -1;                                                 // passed, or out of reach: choose again
        }
        if (!settled) return null;                                           // still gathering speed: what it will have is not known yet
        var at = bridge.Phase & 0x1F;
        for (var t = (0x0F - at + 0x20) % 0x20; t < 4 * 0x20; t += 0x20)
            if (Needed(t + Aim) <= Math.Min(limit, speed + 2))
            {
                _bridgeDue = (bridge.Phase + t) & 0xFF;
                if (!_probe) Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} bridge due phase {_bridgeDue:X2} in {t} passes, {(int)Needed(t + Aim):X2} at {speed:X2} piece {piece}");
                return (int)Needed(t + Aim) - BrakeSlack;
            }
        return null;
    }
    int _bridgeDue = -1;
    readonly Queue<int> _bridgeSpeeds = new();
    const int BridgeSettle = 4;
    /// <summary>A car held to a limit rides this much over it (the brake comes on past limit + 2: Decide's down): the bridge's
    /// timing asks for that much less. And it still gains BridgeEarly passes on the plan on the way (it follows the falling
    /// speed down a little late): the moment aimed for is that much after the wanted one. Measured on one lap against each of
    /// the 12 drivers: without the two it reached the bridge at phase 203 or 204 for a wanted 207 (the leaves' step 64 or 56
    /// where the lowest is 32); with BrakeSlack alone 204; with both 207.</summary>
    const int BrakeSlack = 2, BridgeEarly = 3;
    static bool Low(int phase) => (ScrBridge.Step(phase) / 8 - 4) <= BridgeLow;
    /// <summary>Pieces before the bridge the timing starts; the leaves' highest index (0 flat .. 15) still driven onto; a pass's
    /// way (world units) is carLocalVelocityZ / WorldPerPassAt; the world units a speed byte stops in (waiting short of
    /// HoldFrom).</summary>
    const int BridgeLook = 6, BridgeLow = 3;
    const double WorldPerPassAt = 46, BridgeStopIn = 12;

    // THE REHEARSED RUN-UP: RehearseFrom strips before a listed piece (the car on the road, no plan running) the driver runs
    // the car's copy (ScrDrive.Rehearse) through it at each speed from the listed one down in RehearseStep, the copy DRIVEN BY
    // THIS DRIVER (Probe: its lane, steering and boost, set to that speed), and takes the highest speed that lands soft (damage
    // at most SoftDamage, on the road, no shorter than the listed speed's own landing) with its neighbours soft too (a speed
    // whose neighbour is hard is a knife-edge). A speed under the listed one - or any, in a run of jumps - is then the limit
    // from there until the car has flown and come down, or is on the road past the piece it was for (a crest it drove over
    // without leaving the road), whichever is first; a restart drops the plan and any trial (the car is back on the crane).
    // The table's limit stays where it is lower, and the caps stay. None
    // soft: the piece limits drive it. Not within BridgeAway pieces of the draw bridge (the copy leaves its leaves still) nor at a
    // spike jump. A trial is run a few speeds a pass (RehearsePerPass), from the car as it was at the trigger, from the top down,
    // down to RehearseLow. A crest that is no listed jump is rehearsed from CrestFrom strips (a car leaves the road over it, and
    // a long descent costs a hard landing at any speed above a crawl); the table's limit there is the top speed tried.
    int _plan = -1, _planListed, _planPiece = -1, _planAir, _planRestarts, _planEnd = -1;
    /// <summary>Checks: HUNTER_SCR_REHEARSE=0 leaves the rehearsed run-up off (the piece limits alone).</summary>
    static readonly bool NoRehearse = Environment.GetEnvironmentVariable("HUNTER_SCR_REHEARSE") == "0";
    /// <summary>Checks: HUNTER_SCR_CRESTS=0 rehearses the listed jumps only, not the crests between them.</summary>
    static readonly int CrestFrom = Environment.GetEnvironmentVariable("HUNTER_SCR_CRESTS") == "0" ? 0 : 60;
    void PlanPass(WorldState s, ScrDrive drive, ScrRoad road, int strip, bool grounded, bool bridge)
    {
        if (NoRehearse || !drive.Racing(road)) return;                       // (a race's first pass asks the driver before the car is set up for it)
        var n = road.Sections.Count;
        if (drive.Restarts != _planRestarts)                                 // put back on the crane: what was planned is for a car no longer there
        {
            _planRestarts = drive.Restarts;
            if (_plan >= 0 || _trial is not null) Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} plan for piece {_planPiece} dropped: restart");
            (_plan, _planAir, _planPiece, _planEnd, _trial) = (-1, 0, -1, -1, null);
        }
        if (_plan >= 0)
        {
            var m = road.Steer.Count;
            var past = (road.Piece[strip] - _planPiece + m) % m;                // pieces the car is beyond the planned one
            if (_planEnd >= 0)                                               // as far as its rehearsal ran - to where the copy came down, or, never off the road, to its last strip
            {
                if (grounded && (strip - _planEnd + n) % n < n / 2)
                {
                    Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} plan for piece {_planPiece} ended: past where its rehearsal ended");
                    (_plan, _planAir, _planEnd) = (-1, 0, -1);
                }
            }
            else if (!grounded) _planAir++;
            else if (_planAir >= 2) { _plan = -1; _planAir = 0; }
            else if (past is > 0 and <= 4)
            {
                Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} plan for piece {_planPiece} ended: past it on the road");
                (_plan, _planAir) = (-1, 0);
            }
        }
        if (_trial is not null) { TrialPass(s, drive, road); return; }
        var ahead = -1; var crest = false;
        for (var k = 1; k <= RehearseFrom && ahead < 0; k++)
        {
            var p = road.Piece[(strip + k) % n];
            if (p != road.Piece[(strip + k - 1) % n] && road.Obstacles.Any(o => o.Piece == p)) ahead = p;
        }
        var crests = Crests(road);                                           // else a crest, far enough ahead to brake for (a car leaves the road
        for (var k = 1; k <= CrestFrom && ahead < 0; k++)                    // over it, and a long descent costs a hard landing at any speed)
        {
            var pc = road.Piece[(strip + k) % n];
            if (road.Obstacles.Any(o => o.Piece == pc)) break;               // up to the next listed jump only: its lip and what lies past it
            if (crests[(strip + k) % n] && !crests[(strip + k - 1) % n]) (ahead, crest) = (pc, true);   // wait for that jump's own trial (RehearseFrom)
        }
        if (ahead < 0) { if (_plan < 0) _planPiece = -1; return; }
        // the draw bridge's leaves move (the copy leaves them still): not near them
        var nearBridge = bridge && ahead >= ScrBridge.First - BridgeLook && ahead <= ScrBridge.Last + BridgeAway;   // from where the timing starts: a copy slowed for the bridge runs on to it
        if (_plan >= 0 || !grounded || ahead == _planPiece || nearBridge || drive.Hanging || SpikeJumps(road).Contains(ahead)) return;
        _planPiece = ahead;
        var listed = crest ? Math.Min(Limits(road, bridge)[ahead] & 0x7F, 0x70) : road.Obstacles.First(o => o.Piece == ahead).Speed & 0x7F;
        _trial = new Trial { Ahead = ahead, Listed = listed, Strip = strip, Lap = drive.Lap, From = drive.Snapshot(), Next = listed };
    }

    /// <summary>A trial under way: the speeds still to try, tried a few a pass from the car as it was at the trigger (a trial
    /// done at once stalls a frame: about 14 ms, up to 70).</summary>
    sealed class Trial
    {
        public int Ahead, Listed, Strip, Lap, Next;
        public (ScrCar Car, double Drawn) From;
        public readonly Dictionary<int, ScrDrive.Rehearsal> Results = [];
    }
    Trial? _trial;

    void TrialPass(WorldState s, ScrDrive drive, ScrRoad road)
    {
        var t = _trial!;
        var n = road.Sections.Count;
        var (results, listed, ahead, strip) = (t.Results, t.Listed, t.Ahead, t.Strip);
        // A speed that hops short of the gap lands softly too, so a landing must be no shorter than the listed speed's own (the
        // copy's): or, when that one goes off, the farthest soft landing of any speed so far. No flight at any speed: the piece is
        // no jump and the car only has to stay on the road softly.
        int Along(ScrDrive.Rehearsal r) => (r.End - strip + n) % n;
        bool Soft(int v)
        {
            if (v < RehearseLow || v > listed) return true;
            var flights = results.Values.Where(r => r is { Off: false, Air: > 0 }).ToList();
            var reach = flights.Count == 0 ? int.MinValue : (results[listed] is { Off: false, Air: > 0 } top ? Along(top) : flights.Max(Along)) - LandShort;
            return results[v] is { Off: false } r && (flights.Count == 0 || r.Air > 0) && r.Damage <= SoftDamage && Along(r) >= reach;
        }
        // From the top down; a speed is taken once it and the speeds either side are soft, so most trials end after two or three
        // runs (the lower ones are only tried when the higher ones are hard).
        int? chosen = null; var over = false;
        for (var i = 0; i < RehearsePerPass && t.Next >= RehearseLow && chosen is null; i++, t.Next -= RehearseStep)
        {
            var probe = Probe(t.Next, t.Listed);                             // the copy driven by this driver, set to the plan's speed
            results[t.Next] = drive.Rehearse(s, (c, x, y, z) => probe.Decide(s, x, y, z, c, false, t.Lap, [], false, null), t.From, RehearseLandings);
            var v = t.Next + RehearseStep;                                   // the speed above is now known with both neighbours
            if (v <= listed && Soft(v) && Soft(v + RehearseStep) && (v == listed || Soft(v - RehearseStep))) chosen = v;   // (the listed speed: a held car rides at its limit or just over, never under)
        }
        if (chosen is null && t.Next < RehearseLow)
        {                                                                    // the lowest speed tried: its neighbour below is out of range
            var v = t.Next + RehearseStep;
            if (Soft(v) && Soft(v + RehearseStep)) chosen = v;
            over = true;
        }
        if (chosen is null && !over) return;                                 // more speeds next pass
        _trial = null;
        if (chosen is { } pick && (pick < listed || JumpsInRun(road, ahead) >= RunBrake)) (_plan, _planListed, _planAir, _planEnd) = (pick, listed, 0, results[pick] is { Land: >= 0 } to ? to.Land : results[pick].End);   // the listed speed itself needs no plan, except in a long run of jumps: braked to early
        Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} rehearsed piece {ahead} listed {listed:X2} chose {(chosen is { } c0 ? c0.ToString("X2") : "none")}: "
                          + string.Join(' ', results.OrderByDescending(r => r.Key).Select(r => $"{r.Key:X2}:{r.Value.Damage}{(r.Value.Off ? "off" : "")}/{r.Value.Air}@{Along(r.Value)}")));
    }
    /// <summary>The listed jumps in the run the piece is in: each within 2 pieces of the one before (a run's pieces are linked the
    /// way Limits links them).</summary>
    static int JumpsInRun(ScrRoad road, int piece)
    {
        var m = road.Steer.Count;
        var run = new HashSet<int> { piece };
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var o in road.Obstacles)
                if (!run.Contains(o.Piece) && run.Any(r => Math.Abs((o.Piece - r + m + m / 2) % m - m / 2) <= 2)) { run.Add(o.Piece); grew = true; }
        }
        return run.Count;
    }
    const int RunBrake = 3, BridgeAway = 3;
    const int RehearseLow = 0x14, RehearsePerPass = 4, RehearseFrom = 26, RehearseStep = 2, SoftDamage = 8, LandShort = 8, RehearseLandings = 1;

    /// <summary>The car's place across the road at the last pass on the crane (Decide's release).</summary>
    int _craneAcross = int.MinValue / 2;

    /// <summary>What the driver does this pass: the stick ($D6 bits: down 1, up 2, right 4, left 8) and the boost.
    /// others: the other cars on the road (for the lane); opponent: a computer car (it may slip when leading).</summary>
    public (byte D6, bool Fire) Decide(WorldState s, Entity me, ScrDrive drive, IEnumerable<Entity> others, bool opponent = false)
        => Decide(s, me.UW(0x4A), me.W(0x4C), me.UW(0x4E), drive.Car, drive.Hanging, drive.Lap, others, opponent, drive);

    /// <summary>The same driver on a copy of itself that makes no trace and plans nothing, set to drive speed v (a plan's):
    /// the look-ahead's car is driven by it.</summary>
    public ScrBrain Probe(int v, int listed)
    {
        var p = (ScrBrain)MemberwiseClone();
        (p._probe, p._plan, p._planListed, p._slip, p._weave) = (true, v, listed, 0, 0);
        return p;
    }
    bool _probe;

    /// <summary>One pass of the driver for a car at (x, y, z) in world units - the place the road reads - with its memory car.</summary>
    public (byte D6, bool Fire) Decide(WorldState s, int x, int y, int z, ScrCar car, bool hanging, int lap, IEnumerable<Entity> others, bool opponent, ScrDrive? drive)
    {
        _pass++;
        var surface = s.Ground.Road!;
        var road = surface.Road;
        var n = road.Sections.Count;
        var strip = surface.StripAt(x, z, y, ScrDrive.Reach);
        var speed = car.W(ScrCar.carLocalVelocityZ) >> 8;
        // ON THE CRANE once the race has started, the original holds the car - swinging across the road - until fire is
        // pressed (raceActiveFlag): pressed in the hold when it is over the road's middle half and at a turn of its swing
        // (hardly moving across), or once the hold has run out over the road
        int held = car.B(ScrCar.raceStartTimer), hungAt = car.W(ScrCar.offsetFromRoadCenter);
        var holding = hanging && car.B(ScrCar.raceStartComplete) != 0 && held < 0xE4;
        var letDown = holding && (Math.Abs(hungAt) < 0x60 && Math.Abs(hungAt - _craneAcross) <= 1 || held == 1 && Math.Abs(hungAt) < 0xA0);
        _craneAcross = holding ? hungAt : int.MinValue / 2;
        if (strip < 0) return (2, letDown);                                   // off the road: on, straight (the restart is the game's)

        // speed: the piece's limit (and the next piece's, a look ahead the size of the original's progressive ramp)
        var lim = Limits(road, surface.Bridge is not null);
        var piece = road.Piece[strip];
        if (opponent && drive is not null && drive.Passes != _lastPass) { _lastPass = drive.Passes; SlipPass(s, drive, road, piece); }
        var limit = Math.Min(lim[piece] & 0x7F, lim[(piece + 1) % lim.Length] & 0x7F);
        var why = "piece";
        if (GapLimit(road, strip) is { } gapLimit && gapLimit < limit) (limit, why) = (gapLimit, "gap run-in");
        if (TopRunIns(road)[strip] && TopSpeed < limit) (limit, why) = (TopSpeed, "climb top");
        var grounded = y - surface.Under(x, z, y, -1000) <= GroundedBy;
        if (!_probe && drive is not null) PlanPass(s, drive, road, strip, grounded, surface.Bridge is not null);
        if (_plan >= 0 && _plan < limit) (limit, why) = (_plan, "rehearsed");   // a rehearsed jump speed under the listed one, from
                                                                                                        // the start of the run-up (never raised; the caps above stay)
        if (_slip > 0) (limit, why) = (Math.Max(0, Math.Min(limit, _slipSpeed - SlipSlower)), "slip");   // slipping: $19 under its racing speed (the
                                                                                        // original's base speed; a straight's limit is none)
        if (surface.Bridge is { } bridge && BridgeWait(s, road, bridge, strip, piece, speed, limit) is { } wait && wait < limit) (limit, why) = (wait, "bridge");
        if (piece != _limitPiece && !_probe)                                 // the trace: each new piece's limit and the rule it is from
            Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} limit piece {_limitPiece = piece} {limit:X2} {why} at {speed:X2}");
        bool up = speed < limit, down = speed > limit + 2;

        // the lane
        int LaneAt(int px, int pz, int st)
        {
            var sec = road.Sections[st];
            double ax = sec.RX - sec.LX, az = sec.RZ - sec.LZ, w = Math.Sqrt(ax * ax + az * az);
            var lat = ((px - (sec.LX + sec.RX) / 2) * ax + (pz - (sec.LZ + sec.RZ) / 2) * az) / w;   // + right
            return (int)Math.Round(128 + lat / w * 256);
        }
        int Lane(Entity e, int st) => LaneAt(e.UW(0x4A), e.UW(0x4E), st);
        var myLane = LaneAt(x, z, strip);
        var target = ((Traits & Aggressive) != 0 ? 0x6E : 0x40) + LaneRoll;
        if ((Driver & 1) != 0) target = 255 - target;
        var jumpNear = (lim[piece] & 0x80) != 0                              // a jump here or within 3 pieces (the original's mark),
                       && (road.Steer[piece].Flags & 0x80) == 0;              // not on a corner (a corner is driven as one)
        var lip = Crests(road)[strip];                                       // a crest (a jump's lip among them) within a few strips
        var cornerNear = false;
        for (var k = 0; k <= 2; k++)
            if ((road.Steer[(piece + k) % road.Steer.Count].Flags & 0x80) != 0) { cornerNear = true; break; }
        var following = false;
        foreach (var o in others)                                            // the traits' lane choices near another car
        {
            var os = surface.StripAt(o.UW(0x4A), o.UW(0x4E), o.W(0x4C), ScrDrive.Reach);
            if (os < 0) continue;
            var ahead = (os - strip + n) % n;                                // strips the other car is ahead (wrapped)
            var behind = (strip - os + n) % n;
            var otherLane = Lane(o, os);
            // THE CAR RIGHT AHEAD IN MY LANE (within FollowGap along the road, the lanes overlapping, at my height): no
            // faster than it - the lane rules alone leave two cars nose to tail where both take the middle
            var fwd = surface.Way(strip) / 65536.0 * 2 * Math.PI;
            var along = (o.UW(0x4A) - x) * Math.Sin(fwd) + (o.UW(0x4E) - z) * Math.Cos(fwd);
            if (along > 0 && along < FollowGap && Math.Abs(otherLane - myLane) < FollowLanes && Math.Abs(o.W(0x4C) - y) < FollowGap
                && ScrRace.Drives(s).FirstOrDefault(d => d.Entity == o) is { } its)
            {
                int mine = car.W(ScrCar.carLocalVelocityZ), itsSpeed = its.Car.W(ScrCar.carLocalVelocityZ);
                up &= mine < itsSpeed - FollowSlower;                        // a little slower than it: the gap opens again
                down |= mine > itsSpeed && speed > BrakeAbove;
                following = true;
            }
            if (ahead > 0 && ahead <= 6)                                  // just ahead of me
            {
                if ((Traits & Overtake) != 0) target = otherLane < 128 ? 255 - EdgeLane : EdgeLane;   // pull out past it
                else if ((Traits & Follow) != 0) target = otherLane;          // tuck in behind (not closing on it)
            }
            else if (behind > 0 && behind <= 6 && (Traits & Aggressive) != 0)
                target = otherLane;                                          // block the one behind
        }
        if (following != _following && !_probe)                                       // the trace: following starts and ends
            Console.WriteLine($"SCRTRACE {s.BlankCount} {Name} follow {((_following = following) ? "starts" : "ends")} piece {piece} lane {myLane} vz {car.W(ScrCar.carLocalVelocityZ)}");
        if (cornerNear) target = 0x80;                                       // a corner within the next 2 pieces: the middle
        else if ((road.Steer[piece].Flags & 0x80) == 0 && Math.Abs(road.Sections[strip].LY - road.Sections[strip].RY) > BankedStraight)
            target = road.Sections[strip].LY < road.Sections[strip].RY       // A BANKED STRAIGHT: the lane on its high side (no
                ? Math.Max(target, 255 - target) : Math.Min(target, 255 - target);   // turn holds the car up the slope)
        for (var k = 1; k <= LineUp; k++)                                    // LINED UP FOR A JUMP: a crest within LineUp strips: the
            if (Crests(road)[(strip + k) % n]) { target = 0x80; break; }     // middle, while it may still move (at the lip it may not)
        // RUNNING WIDE: on a corner, in the outer quarter of the road it comes off the throttle, past SafeLane it brakes (at the
        // grip's edge a car slides out a little each strip, and a long corner adds it up past the edge); not on a corner into
        // a spike jump
        if ((road.Steer[piece].Flags & 0x80) != 0 && !_spikeCorners.Contains(piece))
        {
            var turn = (short)(surface.Way((strip + 2) % n) - surface.Way(strip));
            var outer = turn > 0 ? myLane : 255 - myLane;                    // lanes from the outside edge (the way turning up: the left)
            if (outer < 0x40) { up = false; down |= outer < SafeLane && speed > BrakeAbove; }
        }
        target = Math.Clamp(target + _weave, EdgeLane, 255 - EdgeLane);                   // a slip's weave on top

        // the stick: toward the road's way a strip on, and back toward the lane, feathered. STRAIGHT AT A JUMP: on the jump's
        // pieces and before a crest no lane moves and no small corrections - only a heading clearly off the road's way is
        // steered (a turn taken at the lip lasts the whole flight); but off a crest, a car nearer an edge than SafeLane is
        // steered back in to it
        var way = surface.Way((strip + 1) % n);
        var off = (short)(way - (ushort)car.W(ScrCar.cameraAngleY));
        // a lane change: at most LaneTurn off the road's way, and gentler the faster (the same angle crosses the road quicker;
        // at 14000 one at full pull ran on past its lane and off the road before the car straightened)
        var pull = cornerNear ? LanePull                                     // into and on a corner the full pull (against the slide)
                 : Math.Min(LanePull, LanePull * LanePullBelow / Math.Max(1, Math.Abs(speed)));
        var nearEdge = myLane < EdgeLane || myLane > 255 - EdgeLane;
        int Toward(int lane) => Math.Clamp((lane - myLane) * pull, nearEdge ? -EdgeTurn : -LaneTurn, nearEdge ? EdgeTurn : LaneTurn);
        var safe = Math.Clamp(myLane, SafeLane, 255 - SafeLane);
        var gap = !(jumpNear || lip) ? off + Toward(target)
                : !lip && safe != myLane ? off + Toward(safe)
                : Math.Abs((int)off) > JumpDeadZone ? off : 0;
        var duty = Math.Clamp(gap / 3000.0, -1, 1);
        var on = Math.Abs(duty) > ((_pass + _phase) % 8) / 8.0;
        var right = on && duty > 0;
        var left = on && duty < 0;
        // THE BOOST in a run of jumps while under its speed, wheels on the road: a run of stones costs speed at each flight and
        // landing, more than the engine alone gives back between them. A race's fuel is short (about 50 units, one a 19
        // passes): none in the air, where it pushes nothing and still burns; none pointing off the road's way (out of a
        // corner crooked, boosted, a car crossed the road and off it)
        // a single jump's boost keeps a reserve for the runs of jumps still to come (RunCost a lap left)
        var lapsLeft = Math.Clamp(ScrRoad.Laps - lap + 1, 1, ScrRoad.Laps);
        // up the whole climb to a big jump (BigClimbs), while the tank holds ClimbCost a lap still to come after this one
        var climb = BigClimbs(road)[strip] && car.B(ScrCar.boostFuelLevel) > ClimbCost * (lapsLeft - 1);
        var single = (JumpAhead(road, strip) || climb) && (_inRun.Count == 0 || car.B(ScrCar.boostFuelLevel) > RunCost * lapsLeft);
        var boost = (_inRun.Contains(piece) || single) && grounded && up && speed < limit && Math.Abs((int)off) < BoostAligned
                    || _jumpCorners.Contains(piece) && grounded && up;
        // THE TANK'S SPARE, on a clear straight: what the jumps do not need, a lap's share at a time
        if (drive is not null && grounded && up && !following && _slip <= 0 && _plan < 0 && !lip && speed < limit - StraightUnder
            && Math.Abs((int)off) < BoostAligned && ClearAhead(road, lim, piece))
        {
            var need = (_inRun.Count > 0 ? RunCost : 0) + (BigClimbs(road).Contains(true) ? ClimbCost : 0);
            boost |= car.B(ScrCar.boostFuelLevel) > Math.Max(need * lapsLeft, drive.MaxBoost * (lapsLeft - 1) / ScrRoad.Laps);
        }
        return ((byte)((down ? 1 : up ? 2 : 0) | (right ? 4 : 0) | (left ? 8 : 0)), boost || letDown);
    }
}
