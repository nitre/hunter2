namespace Hunter.Rules;

public sealed partial class ScrCar
{
    /// <summary>A copy of the car as it stands, to run its passes ahead of the real one (the driver's look-ahead): the memory,
    /// the 68000 registers the road code keeps between routines, the lane a crane start fixed, the damage bar, the pending
    /// touch's push. Its boost fuel burns as the car's does; no sound is played. Run on, the same inputs give the same car:
    /// the memory alone does not (the lane puts the wheels over another part of the road).</summary>
    public ScrCar Clone()
    {
        var c = new ScrCar();
        Array.Copy(Ram, c.Ram, Ram.Length);
        Array.Copy(_bar, c._bar, _bar.Length);
        c._segments = _segments;
        c.d0 = d0; c.d1 = d1; c.d2 = d2; c.d3 = d3; c.d4 = d4; c.d5 = d5; c.d7 = d7; c.a4 = a4; c.a5 = a5;
        c._ownLane = _ownLane; c._lane = _lane;
        c.OpponentPush = OpponentPush;
        c.FuelTick += () => c.B(boostFuelLevel, Math.Max(0, c.B(boostFuelLevel) - 1));
        return c;
    }
}
