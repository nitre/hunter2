namespace Hunter.Rules;

/// <summary>STUNTIN': the original's opponent, ported from the original program - a car on the track's rail kept in the
/// player's car's memory: its piece, how far along it, its lane, its speed and its three wheels' heights.
/// processOpponentLogic ($63996) with calculateOpponentWheelForces ($63EE2), updateOpponentWheelSuspension ($64232),
/// processOpponentAI ($5BD1E), setAITargetSpeed ($63C04), applyOpponentCollisionAvoidance ($63C3C) and
/// updateOpponentAcceleration ($63B08); handleOpponentPositioning ($636C0) whole.</summary>
public sealed partial class ScrCar
{
    public const int
        opponentID = 0x1CA29, opponentBehaviorTraits = 0x1ED8A, aiMovementOverride = 0x1BBBD, aiActionTimer = 0x1BBC0,
        aiPatternOffset = 0x1BBC2, aiMovementPatterns = 0x5BE34, segmentVisibilityData = 0x1C952,
        aiPatternControlFlags = 0x1BB9D, opponentSegmentOffset1 = 0x1BBBE, aiTargetSpeed = 0x1BBF0,
        opponentSpeedFractional = 0x1BB3C, boundaryCollisionDirectionFlag = 0x1BB45, collisionDistanceTemp = 0x1BB4A,
        aiSpeedLow = 0x1BBEF, boundsMinX = 0x1BD86, boundsMaxX = 0x1BD88, boundsMinY = 0x1BD8A,
        minBoundaryDistance = 0x63EDE, opponentWheelVelocities = 0x1BD76, opponentWheelHeightPrev = 0x1BD6E,
        opponentWheelAcceleration = 0x1BD5E, opponentWheelForce = 0x1BD7E, opponentSuspensionDampingTable = 0x642EA,
        inputCoordX1 = 0x1BF64, inputCoordY1 = 0x1BF66, inputCoordX2 = 0x1BF68, inputCoordY2 = 0x1BF6A,
        aiLookAheadDistance = 0x63CE0, aiCorneringSkill = 0x63CE1, aiBaseSpeedHigh = 0x1BAFC, aiBaseSpeedLow = 0x1BAFD;

    /// <summary>processOpponentLogic ($63996): once the race has started and the player is not being put back, the opponent's
    /// wheels on its road, its slips, target speed, braking for the pieces ahead and its speed; then it moves along its
    /// piece by that speed (the piece's length scale), on to the next piece past its end.</summary>
    public void OpponentLogic()
    {
        if (B(raceStartComplete) == 0 || B(crashRecoveryTimer) != 0) return;
        SW(ref d1, B(opponentSegmentIndex));
        LoadSegment();
        OpponentWheelForces();
        OpponentAI();
        // setAITargetSpeed ($63C04): the league's base speed, $19 less during a slip; none with its wheels off the road
        int hi = B(aiBaseSpeedHigh), lo = B(aiBaseSpeedLow);
        if (B(aiActionTimer) != 0) hi -= 0x19;
        if (B(aiEnabled) == 0) hi = lo = 0;
        B(aiTargetSpeed + 1, hi); B(aiTargetSpeed, lo);
        OpponentBraking();
        OpponentAcceleration();
        B(tempByte3, B(segmentOrientationAlternate));
        var move = Scale(Frac(W(aiCurrentSpeed), B(tempByte3))) << 3;
        var whole = move >> 8;
        var frac = B(opponentSpeedFractional) + (move & 0xFF);
        B(opponentSpeedFractional, frac);
        if (frac > 0xFF) whole++;
        W(opponentSubSegmentProgress, W(opponentSubSegmentProgress) + whole);
        if (B(opponentSubSegmentProgress) < B(trackModeParameter)) return;
        B(opponentSubSegmentProgress, B(opponentSubSegmentProgress) - B(trackModeParameter));
        var seg = (byte)(B(opponentSegmentIndex) + 1);
        B(opponentSegmentIndex, seg >= B(numTrackSegments) ? 0 : seg);
    }

    /// <summary>calculateOpponentWheelForces ($63EE2): each of its three wheels against its road (boundsMinX / MaxX / MinY,
    /// from the geometry step) - a spring ($28 of rest, $7C on a corner piece) pushing up while the wheel is in the road,
    /// damped by the wheel's own move; aiEnabled = any wheel pushed; the forces shared between the wheels, the wheels moved,
    /// kept within the car's size of one another, and the car's corners' heights for drawing (inputCoord*).</summary>
    void OpponentWheelForces()
    {
        W(minBoundaryDistance, unchecked((short)0x8000));
        var rest = Neg(B(segmentSteeringFlags)) ? 0x7C : 0x28;
        W(tempWord2, rest);
        var any = 0;
        for (var k = 0; k < 3; k++)
        {
            var into = (short)(W(boundsMinX + 2 * k) - W(opponentWheelPositions + 2 * k));
            if (into >= W(minBoundaryDistance)) W(minBoundaryDistance, into);
            var d0 = (short)(into + rest);
            if (d0 < 0 && (ushort)d0 < 0xFFA0) d0 = unchecked((short)0xFFA0);
            var d6 = d0;
            // applyMomentumAmplification: the change since the last pass x $114 / 256, on top of the depth
            var push = (short)((((short)(d0 - W(opponentWheelHeightPrev + 2 * k)) * 0x114) >> 8) + d6);
            if (push < 0) push = 0;
            if (push >= 0x400) push = 0x3FF;
            any |= push;
            W(opponentWheelAcceleration + 2 * k, push - rest);
            W(opponentWheelHeightPrev + 2 * k, d6);
        }
        B(aiEnabled, (any >> 8) | any);
        var d4 = (short)(W(opponentWheelAcceleration) + W(opponentWheelAcceleration + 2) + W(opponentWheelAcceleration + 4));
        for (var k = 0; k < 3; k++)
        {
            var a = W(opponentWheelAcceleration + 2 * k);
            W(opponentWheelForce + 2 * k, (short)(d4 + a + (short)(a << 2)) >> 3);
        }
        // a hopping driver (trait $04): its front wheel kicked up now and then while it rests
        if ((B(opponentBehaviorTraits + B(opponentID)) & 0x04) != 0
            && ((W(opponentWheelVelocities + 4) | W(opponentWheelForce + 4)) & 0xFFFC) == 0 && (Random() & 0x0F) == 0)
            W(opponentWheelVelocities + 4, 0xA0);
        for (var k = 0; k < 3; k++)
        {
            var v = (short)(Scale(W(opponentWheelForce + 2 * k)) + W(opponentWheelVelocities + 2 * k));
            W(opponentWheelVelocities + 2 * k, v);
            W(opponentWheelPositions + 2 * k, W(opponentWheelPositions + 2 * k) + (Scale(v) >> 1));
        }
        W(tempWord1, 0x128);
        var apart = OpponentWheelSuspension(0, 2);
        W(tempWord1, 0x170);
        OpponentWheelSuspension(apart < 0 ? 2 : 0, 4);
        // convertOpponentWheelsToCarFootprint
        W(inputCoordX1, W(opponentWheelPositions) + 0x50);
        W(inputCoordX2, W(opponentWheelPositions + 2) + 0x50);
        W(inputCoordY1, W(opponentWheelPositions + 4) + 0x50);
        var half = (short)(W(inputCoordX2) - W(inputCoordX1)) >> 1;
        W(inputCoordY2, W(inputCoordY1) + half);
        W(inputCoordY1, W(inputCoordY1) - half);
    }

    /// <summary>updateOpponentWheelSuspension ($64232): two wheels (offsets a, b into the three) further apart in height than
    /// tempWord1 - the higher one's side brought back in, their speeds shared (all three for the rear pair); and with every
    /// wheel off the road the rear pair's check adds the falling table to the speeds when the wheel is not rising faster
    /// than the rear right by $10.</summary>
    short OpponentWheelSuspension(int a, int b)
    {
        void Share(int x, int y)
        {
            var m = (short)(W(opponentWheelVelocities + x) + W(opponentWheelVelocities + y)) >> 1;
            W(opponentWheelVelocities + x, m); W(opponentWheelVelocities + y, m);
        }
        B(wheelDataOffset, a);
        var d4 = (short)(W(opponentWheelPositions + a) - W(opponentWheelPositions + b));
        var over = (short)(W(tempWord1) - (d4 < 0 ? (short)-d4 : d4));
        var d1 = a;
        if (over < 0)
        {
            if (d4 < 0) d1 = b;
            W(opponentWheelPositions + d1, W(opponentWheelPositions + d1) + over);
            if (b != 4) { Share(0, b); return d4; }
            Share(0, 2); Share(4, 2); Share(0, 2);
            d1 = B(wheelDataOffset);
        }
        if (b != 4 || B(aiEnabled) != 0) return d4;
        var rise = (short)(W(opponentWheelVelocities + d1) - W(opponentWheelVelocities + 4));
        if (rise >= 0 && rise >= 0x10) return d4;
        for (var k = 4; k >= 0; k -= 2)
            W(opponentWheelVelocities + k, W(opponentWheelVelocities + k) + W(opponentSuspensionDampingTable + k));
        return d4;
    }

    /// <summary>processOpponentAI ($5BD1E): the slip - while its timer runs, the pattern table gives a nudge to the place it
    /// is drawn at and its lane's push; else, on the first straight pass after a corner (not behind the player, not on the
    /// pieces marked before a listed jump), a new slip by the driver's number against a random 0-31 (a higher number slips
    /// more).</summary>
    void OpponentAI()
    {
        if (B(aiEnabled) == 0) return;
        B(opponentSegmentOffset1, 0); B(opponentSegmentOffset1 + 1, 0); B(aiMovementOverride, 0);
        int t = B(aiActionTimer);
        if (t != 0)
        {
            if (!Neg(B(frameThrottleFlag))) B(aiActionTimer, t - 1);
            var k = (t + B(aiPatternOffset)) & 0x0F;
            int p = B(aiMovementPatterns + k), which = 0;
            if (Neg(p)) { p = (byte)-p; which = 1; }
            B(opponentSegmentOffset1 + which, p);
            B(aiMovementOverride, B(aiMovementPatterns + ((k + 5) & 0x0F)));
        }
        else if (!Neg(B(segmentVisibilityData + B(opponentSegmentIndex))) && !Neg(B(opponentAheadFlag)) && !Neg(B(segmentSteeringFlags))
                 && Neg(B(aiPatternControlFlags)))
        {
            B(aiPatternOffset, (B(aiPatternControlFlags) & 0x40) != 0 ? 0x10 : 0x08);
            B(tempByte4, Random() & 0x1F);
            if ((sbyte)B(opponentID) >= (sbyte)B(tempByte4)) B(aiActionTimer, 0x10);
        }
        B(aiPatternControlFlags, (B(reverseDirectionFlag) >> 1) ^ B(segmentSteeringFlags));
    }

    /// <summary>applyOpponentCollisionAvoidance ($63C3C): its speed against its piece's limit (segmentVisibilityData, at most
    /// its look-ahead cap): over it the target speed is turned to braking (negated; hard when $0E or more over), under it
    /// doubled - but coming off the brake it waits until 2 under.</summary>
    void OpponentBraking()
    {
        if (B(aiEnabled) == 0) return;
        int seg = B(opponentSegmentIndex), limit = B(segmentVisibilityData + seg);
        if (!Neg(limit) && limit >= B(aiLookAheadDistance)) limit = B(aiLookAheadDistance);
        limit &= 0x7F;
        B(collisionDistanceTemp, limit);
        var over = B(aiCurrentSpeed) - limit;
        if (over == 0) { B(boundaryCollisionDirectionFlag, 0x80); return; }
        if (over > 0)
        {
            B(boundaryCollisionDirectionFlag, 0x80);
            W(aiTargetSpeed, -W(aiTargetSpeed));
            if (over < 0x0E) return;
        }
        var d0 = (byte)over;
        if (!Neg(B(segmentVisibilityData + seg)) && Neg(d0) && B(boundaryCollisionDirectionFlag) != 0)
        {
            if (d0 >= 0xFE) return;
            B(boundaryCollisionDirectionFlag, B(boundaryCollisionDirectionFlag) & 0x7F);
        }
        W(aiTargetSpeed, W(aiTargetSpeed) << 1);
    }

    /// <summary>updateOpponentAcceleration ($63B08): its speed changed by the target (less its own speed, twice and $23 more
    /// on a corner piece), less the drag (speed squared; less in the player's slipstream behind him), plus the road's
    /// slope under it (the rear pair's mean against the front wheel).</summary>
    void OpponentAcceleration()
    {
        W(tempByte1, 0);
        int speed = B(aiCurrentSpeed);
        if (!Neg(speed))
        {
            var d = (byte)((speed << 1) | (B(aiSpeedLow) >> 7));
            if (Neg(B(draftingTimer)) && Neg(B(opponentAheadFlag))) d = (byte)(d < 0x14 ? 0 : d - 0x14);
            B(tempByte3, d);
            var p = (speed & 0xFF) * B(tempByte3);
            B(tempByte4, p);
            W(tempByte1, (short)p >> 6);
            if (B(aiEnabled) != 0 && W(aiTargetSpeed) >= 0)
            {
                var t = (short)(W(aiTargetSpeed) - speed);
                if (Neg(B(segmentSteeringFlags))) t = (short)(t - speed - 0x23);
                W(aiTargetSpeed, t);
            }
        }
        var d0 = (short)(W(aiTargetSpeed) - W(tempByte1));
        if (B(aiEnabled) != 0)
        {
            var d3 = (short)((ushort)(W(boundsMinX) + W(boundsMaxX)) >> 1);
            d3 = (short)(d3 - W(boundsMinY));
            var d4 = (ushort)(d3 < 0 ? -d3 : d3);
            if (d4 >= 0x200) d4 = 0x1FE;
            d4 >>= 1;
            var d5 = (short)(((short)d4 >> 2) + d4);
            d0 = (short)(d0 + (d3 < 0 ? -d5 : d5));
        }
        var now = (short)(W(aiCurrentSpeed) + Scale(d0));
        W(aiCurrentSpeed, now < 0 ? 0 : now);
    }

    public const int
        trackDistance = 0x1BB12, trackDirection = 0x1BB40, distanceCharacteristic = 0x1BB43, trackOffsetBase = 0x1BB91,
        behindSegment = 0x1BBA6, behindProgress = 0x1BC24, curveSmoothingFlag = 0x1BBBA, segmentHalfFlags = 0x1BBE6,
        opponentDistanceOffset = 0x1BBEC, additionalInterpolationPoints1 = 0x1BC0A, adjustedDistanceValue = 0x1BC4C,
        trackCoordinatesX = 0x1BD8E, distanceLookupTable = 0x1EF4A, interpolationBlendFactor = 0x5A54E,
        perpendicularOffsetY = 0x1BB2A;

    /// <summary>setupTrackGeometryForFrame ($5A186): the opponent's place on its piece - its rear axle $40 back from where it
    /// is along - as the four corners of its footprint in the view's grid (trackCoordinatesX, +$20 the other axis: rear left
    /// and right at $0A / $0E, from the piece's edge points at its way along and its lane less / plus its width; front left
    /// and right at $10 / $14), and the road's height under its two rear wheels and its front one, half a strip on
    /// (boundsMinX / MaxX / MinY).</summary>
    public void OpponentGeometry()
    {
        void Tables() { a4 = GeometryAt(W(primaryGeometryOffset)); a5 = GeometryAt(W(alternateGeometryOffset)); }
        SW(ref d0, 0x40);
        OpponentBehind();
        W(trackDistance, (ushort)d0);
        B(trackDirection, (byte)d1);
        LoadSegment();
        SW(ref d0, (ushort)d1);
        SegmentToView();
        W(trackHeightDifference, W(cameraRotationFlags) - W(segmentSlopeFlags));
        Tables();
        SB(ref d1, B(trackDistance));
        SW(ref d1, (ushort)d1 << 1);
        for (var k = 0; k < 4; k++) { W(splineControlPoint1 + 2 * k, DataPoint()); SB(ref d1, (byte)d1 + 1); }
        if ((byte)d1 >= B(trackSegmentLimit))
        {
            Advance(); LoadSegment(); Tables();
            SW(ref d1, 2);
            for (var k = 0; k < 2; k++) { W(additionalInterpolationPoints1 + 2 * k, DataPoint()); SB(ref d1, (byte)d1 + 1); }
            Retreat(); LoadSegment(); Tables();
        }
        else
            for (var k = 0; k < 2; k++) { W(additionalInterpolationPoints1 + 2 * k, DataPoint()); SB(ref d1, (byte)d1 + 1); }
        // processTrackCharacteristics: the piece's edge points either side of its way along, in the view's grid
        SB(ref d2, B(trackDistance));
        var a3 = GeometryAt(W(geometryDatabaseOffset));
        B(trackOffsetBase, B(a3) + 7);
        if (B(reverseDirectionFlag) == 0)
        {
            SB(ref d2, ((byte)d2 << 3) + B(trackOffsetBase));
            for (SB(ref d1, 0); (byte)d1 != 8; SB(ref d1, (byte)d1 + 2)) EdgePoint();
        }
        else
        {
            SB(ref d2, ((B(trackModeParameter) - (byte)d2 - 1) << 3) + B(trackOffsetBase));
            for (SB(ref d1, 6); !Neg((byte)d1); SB(ref d1, (byte)d1 - 2)) EdgePoint();
        }
        SW(ref d2, 8); SW(ref d1, 0); Along();
        SW(ref d2, 0x0C); SW(ref d1, 2); Along();
        B(segmentHalfFlags, B(segmentHalfFlags) & 0x7F);
        var wide = (short)(W(opponentWheelPositions) - W(opponentWheelPositions + 2));
        if (wide < 0) wide = (short)-wide;
        B(distanceCharacteristic, B(distanceLookupTable + (wide >> 4)));
        B(segmentBlendParam, B(trackDistance + 1));
        W(adjustedDistanceValue, W(opponentDistanceOffset) - B(distanceCharacteristic));
        SW(ref d1, 0); Height();
        SW(ref d2, 0x0A); SW(ref d1, 8); SW(ref d0, W(adjustedDistanceValue)); Pair();
        W(adjustedDistanceValue, W(opponentDistanceOffset) + B(distanceCharacteristic));
        SW(ref d1, 2); Height();
        SW(ref d2, 0x0E); SW(ref d1, 8); SW(ref d0, W(adjustedDistanceValue)); Pair();
        void Curve() { if (Math.Abs((short)(W(splineControlPoint1) - W(splineControlPoint3))) >= 0x14) B(curveSmoothingFlag, 0x80); }
        Curve();
        // calculateRoadEdgeControlPoints: the front corners, one and a half times the rear axle's width on along the car; the
        // front wheel's height half a strip further along, at its lane
        const int X = trackCoordinatesX;
        var dx = (short)(W(X + 0x0E) - W(X + 0x0A));
        W(tempAttenuatedValue, dx + (dx >> 1));
        var dy = (short)(W(X + 0x2E) - W(X + 0x2A));
        W(perpendicularOffsetY, dy + (dy >> 1));
        W(X + 0x10, W(X + 0x0A) - W(perpendicularOffsetY));
        W(X + 0x30, W(X + 0x2A) + W(tempAttenuatedValue));
        W(X + 0x14, W(X + 0x0E) - W(perpendicularOffsetY));
        W(X + 0x34, W(X + 0x2E) + W(tempAttenuatedValue));
        var half = B(trackDistance + 1) + 0x80;
        if (half > 0xFF)
        {
            W(splineControlPoint1, W(splineControlPoint3)); W(splineControlPoint2, W(splineControlPoint4));
            W(splineControlPoint3, W(additionalInterpolationPoints1)); W(splineControlPoint4, W(additionalInterpolationPoints1 + 2));
        }
        B(segmentBlendParam, half);
        B(lateralTrackPosition, B(opponentLateralPosition));
        SW(ref d1, 4); Height();
        Curve();
        SW(ref d0, 0xFF);
        OpponentBehind();

        // interpolateOpponentTrackPositionFromData + storeTrackCoordinates: edge point d2 of the piece, turned with the view
        void EdgePoint()
        {
            var g = GeometryAt(W(geometryDatabaseOffset));
            a5 = g;
            int Next() { var i = (byte)d2; SB(ref d2, i + 2); var v = B(g + i + 1) << 8 | B(g + i); SW(ref d3, v); return v; }
            int bx = W(baseCoordinateX), by = W(baseCoordinateY), t = B(trackHeightDifference), w1, w2;
            if ((t & 0x80) == 0)
            {
                if ((t & 0x40) == 0) { w1 = bx + Next(); w2 = by + Next(); }
                else { w2 = by + Next(); w1 = bx - Next() + 0x800; }
            }
            else if ((t & 0x40) == 0) { w1 = bx - Next() + 0x800; w2 = by - Next() + 0x800; }
            else { w2 = by - Next() + 0x800; w1 = bx + Next(); }
            W(tempWord1, w1); W(tempWord2, w2);
            W(trackCoordinatesX + (byte)d1, w1); W(trackCoordinatesX + 0x20 + (byte)d1, w2);
        }
        // interpolateOpponentTrackPosition: between the edge points by the way along (a slip's nudge added)
        void Along()
        {
            var sum = B(trackDistance + 1) + B(opponentSegmentOffset1 + Ws(d1));
            SB(ref d3, (sum > 0xFF ? 0x80 : 0) | ((byte)d3 >> 1));
            B(segmentHalfFlags, (byte)d3);
            SW(ref d0, sum & 0xFF);
            Pair();
        }
        void Pair()
        {
            W(interpolationBlendFactor, (ushort)d0);
            Line();
            SB(ref d2, (byte)d2 + 0x20); SB(ref d1, (byte)d1 + 0x20);
            Line();
        }
        // linearInterpolateCoordinates: corner d2 = point d1 + (the next point - it) x the factor / 256
        void Line()
        {
            int i = Ws(d1);
            var v = ((short)(W(X + 4 + i) - W(X + i)) * W(interpolationBlendFactor)) >> 8;
            SW(ref d3, W(interpolationBlendFactor));
            if (Neg(B(segmentHalfFlags))) i += 4;
            v += W(X + i);
            d0 = (uint)v;
            W(X + Ws(d2), v);
        }
        void Height()
        {
            Bilinear();
            d0 = (uint)(L(tempByte1) >> 3);
            W(boundsMinX + Ws(d1), (ushort)d0);
        }
    }

    public const int
        playerSpawnSegment = 0x1CA1B, obstacleSegmentIndices = 0x1C8A8, obstacleTypes = 0x1C8C8, obstacleCount = 0x1CA2E,
        difficultyTable = 0x1FE2C, playerContextConfiguration = 0x1FE6C;

    /// <summary>THE OPPONENT AT A RACE'S START, as the original sets it up: the league's base speed
    /// (playerContextConfiguration's row), the driver and the league race mark; initializeTrackDifficultyParameters'
    /// dice - its top speed and cornering skill for this race, from the track's row (the Super League's $20 on); the
    /// pieces' speed limits from that skill (processTrackDataBuffer's end: backwards round the lap from $7C, a jump its
    /// listed speed - marked, with the 3 pieces before, when its top bit is set - a corner the skill and the piece before
    /// it $0A less, any other piece $0A more than the one after while under $80); runMainGame's place - the spawn piece,
    /// 4 along, lane $4C - and initializeTrackCoordinates' wheels, a random $68-$E7 over their road.</summary>
    /// <summary>The pieces' speed limits for a cornering skill (processTrackDataBuffer's end, segmentVisibilityData's bytes):
    /// backwards round the lap from $7C - a listed jump its listed speed (top bit set: it and the 3 pieces before are
    /// marked), a corner (geometryParameterTable's top bit) the skill and the piece before it the skill less $0A, any other
    /// piece $0A more than the one after while that stays under $80. A speed compares against the low 7 bits.</summary>
    public int[] SpeedLimits(int skill)
    {
        var lim = new int[B(numTrackSegments)];
        int carry = 0x7C, marked = 0;
        for (var p = lim.Length - 1; p >= 0; p--)
        {
            var jump = -1;
            for (var k = B(obstacleCount) - 1; k >= 0 && jump < 0; k--) if (B(obstacleSegmentIndices + k) == p) jump = k;
            if (jump >= 0)
            {
                int v = B(obstacleTypes + jump);
                lim[p] = v;
                if (Neg(v)) marked = 3;
                carry = v & 0x7F;
                continue;
            }
            int limit;
            if (Neg(B(geometryParameterTable + (B(trackSegmentPropertiesTable + p) & 0x0F))))
            {
                carry = (byte)(skill - 0x0A);
                limit = skill & 0xFF;
            }
            else
            {
                if (!Neg(carry + 0x0A)) carry = (byte)(carry + 0x0A);
                limit = carry;
            }
            if (marked != 0) { marked--; limit |= 0x80; }
            lim[p] = limit & 0xFF;
        }
        return lim;
    }

    public void OpponentStart(int driver, int league, int track)
    {
        B(opponentID, driver);
        B(selectedTrackInDivision, 0x80);
        var row = playerContextConfiguration + 11 * league;
        B(aiBaseSpeedHigh, B(row + 4)); B(aiBaseSpeedLow, B(row + 5));
        var t = difficultyTable + track + (league != 0 ? 0x20 : 0);
        B(aiLookAheadDistance, (Random() & B(t)) + B(t + 8));
        B(aiCorneringSkill, (Random() & B(t + 0x10)) + B(t + 0x18));
        var limits = SpeedLimits(B(aiCorneringSkill));
        for (var p = 0; p < limits.Length; p++) B(segmentVisibilityData + p, limits[p]);
        B(opponentSegmentIndex, B(playerSpawnSegment));
        B(opponentSubSegmentProgress, 4);
        B(opponentLateralPosition, 0x4C);
        W(aiCurrentSpeed, 0); B(aiActionTimer, 0); B(opponentSpeedFractional, 0); B(opponentCollisionActive, 0);
        for (var k = 0; k < 6; k += 2) { W(opponentWheelVelocities + k, 0); W(opponentWheelHeightPrev + k, 0); }
        OpponentGeometry();
        var over = (Random() & 0x7F) + 0x68;
        for (var k = 6; k >= 0; k -= 2) W(opponentWheelPositions + k, W(boundsMinX + k) + over);
    }

    /// <summary>WHERE THE OPPONENT IS, for drawing it: its footprint's corners (rear left, rear right, front left, front right;
    /// x and z in the car's own ground units, cameraWorldX / Z >> 12) from the geometry step run on a copy of the memory
    /// with the view at the grid's corner, unturned; and its three wheels' heights (the front one - the third of its three - then rear left, rear right;
    /// carHeightPosition's units).</summary>
    public ((double X, double Z)[] Corners, int Front, int RearLeft, int RearRight) OpponentPlace(ScrCar copy)
    {
        Array.Copy(Ram, copy.Ram, Ram.Length);
        copy.B(trackViewOffsetX, 0); copy.B(trackViewOffsetY, 0);
        copy.W(cameraRotationFlags, 0);
        copy.W(cameraGridOffsetXHigh, 0); copy.W(cameraGridOffsetZHigh, 0);
        copy.W(baseCoordinateX, 0); copy.W(baseCoordinateY, 0);
        copy.OpponentGeometry();
        (double, double) At(int k) => ((ushort)copy.W(trackCoordinatesX + k), (ushort)copy.W(trackCoordinatesX + 0x20 + k));
        return ([At(0x0A), At(0x0E), At(0x10), At(0x14)], W(opponentWheelPositions + 4), W(opponentWheelPositions), W(opponentWheelPositions + 2));
    }

    /// <summary>calculateTrackCoordinateBehindOpponent ($5A49C): the opponent's piece and its way along it less d0 (on the
    /// piece before when that is before its start).</summary>
    void OpponentBehind()
    {
        SB(ref d1, B(opponentSegmentIndex));
        B(currentSegmentIndex, (byte)d1);
        var at = (short)(W(opponentSubSegmentProgress) - (short)d0);
        SW(ref d3, W(opponentSubSegmentProgress));
        if (at < 0)
        {
            Retreat(); LoadSegment();
            SW(ref d3, at);
            at = (short)((B(trackModeParameter) << 8) + at);
        }
        SW(ref d0, at);
        W(behindProgress, at);
        B(behindSegment, (byte)d1);
    }

    /// <summary>handleOpponentPositioning ($636C0): the slipstream, the touch (calculateOpponentCollisionForces), and the
    /// opponent's lane - near the player by its traits (aggressive $08: across his way; follow $02: his lane; overtake $20:
    /// round him), else its own lane ($40, aggressive $6E; an odd driver the other side), the middle when a corner is within
    /// two pieces; then one step toward it (a slip's push over it), kept within $20-$E0.</summary>
    public void OpponentPositioning()
    {
        int who = B(opponentID), traits = B(opponentBehaviorTraits + who);
        B(draftingTimer, 0);
        int lane = B(opponentLateralPosition);
        B(opponentTargetLateralPosition, lane);
        int diff = lane - B(playerLateralPosition), side = 0;
        if (diff < 0) { diff = -diff; side = 0xFF; }
        B(playerOpponentLateralDistance, diff);
        B(tempWord1, side);
        var scan = true;
        void Left() => B(opponentTargetLateralPosition, 0xE0);
        void Right() => B(opponentTargetLateralPosition, 0x20);
        void Aggressive() { if (diff < 0x38) { if (side != 0) Right(); else Left(); } }
        void Standard()
        {
            if (diff >= 0x38) return;
            int p = B(playerLateralPosition);
            if (side != 0) { if (p < 0x60) Left(); else Right(); }
            else if (p >= 0xA0) Right(); else Left();
        }
        void Far()
        {
            var t = (traits & 0x08) != 0 ? 0x6E : 0x40;
            B(opponentTargetLateralPosition, (who & 1) != 0 ? ~t : t);
        }
        if (B(opponentDistance) != 0) Far();
        else
        {
            int near = B(opponentDistance + 1);
            if (near < 0x40 && (Neg(B(opponentAheadFlag)) || diff < 0x32)) B(draftingTimer, B(draftingTimer) - 1);
            var touch = near < 0x10 && diff < 0x32
                        && (B(lateralRoadPosition) < 1 || B(lateralRoadPosition) == 1 && B(lateralRoadPosition + 1) < 0x80);
            if (touch) OpponentCollision();
            else { B(opponentCollisionTimer, 0); B(opponentCollisionActive, 0); }
            if (touch || near < 0x18)
            {
                if ((traits & 0x08) != 0 && !Neg(B(opponentAheadFlag)) && near >= 0x0E) Far();
                else { Aggressive(); scan = false; }
            }
            else if (Neg(B(opponentAheadFlag))) { Standard(); scan = false; }
            else if (near < 0x32)
            {
                if ((traits & 0x02) != 0) B(opponentTargetLateralPosition, B(playerLateralPosition));
                else Standard();
            }
            else if (near < 0xC8 && (traits & 0x20) != 0) Standard();
            else Far();
        }
        if (scan)
        {
            B(tempByte2, 2);
            SB(ref d1, B(opponentSegmentIndex));
            B(currentSegmentIndex, (byte)d1);
            do
            {
                var type = B(trackSegmentPropertiesTable + Ws(d1)) & 0x0F;
                SB(ref d2, type);
                if (Neg(B(geometryParameterTable + type))) B(opponentTargetLateralPosition, 0x80);
                Advance();
                B(tempByte2, B(tempByte2) - 1);
            } while (B(tempByte2) != 0);
        }
        int want = B(aiMovementOverride);
        var left = Neg(want);
        if (want == 0)
        {
            want = (byte)(B(opponentTargetLateralPosition) - B(opponentLateralPosition));
            if (want == 0) return;
            left = B(opponentTargetLateralPosition) < B(opponentLateralPosition);
        }
        if (left ? want >= 0xF0 : want < 0x10) return;                       // within $10 of it: stays
        var to = (byte)((left ? 0xF7 : 0x09) + B(opponentLateralPosition));
        if (B(aiEnabled) == 0 || to >= 0xE1 || to < 0x20) return;
        B(opponentLateralPosition, to);
    }
}
