namespace Hunter;

/// <summary>ENHANCEMENT, NOT THE ORIGINAL - THE COMMAND GAME'S BUILDINGS (rules Structures). Ours, in Hunter's boxy style, not
/// measured from Dune II's pictures: each is made to be told from the others from above. A model's x and z are twice the
/// world's, so a building of 2 x 2 squares (1024 a side) is drawn 1840 across, a little inside its squares; 3 x 2 is 2900
/// by 1840, 3 x 3 2900 each way; the turrets, one square, 800. The rules keep the stores' box for all of them.</summary>
public static partial class DuneModels
{
    /// <summary>The buildings, in the order they follow the knocker in Own (rules ExtraKinds.OwnIndex).</summary>
    static readonly string[] BaseNames = ["yard", "windtrap", "silo", "barracks", "lightfactory", "heavyfactory", "hitech", "turret", "rocketturret", "outpost", "wall", "repair", "palace"];

    static Shape? BaseShape(string name, Colours c) => name switch
    {
        "yard" => YardShape(c), "windtrap" => WindtrapShape(c), "silo" => SiloShape(c), "barracks" => BarracksShape(c),
        "lightfactory" => LightFactoryShape(c), "heavyfactory" => HeavyFactoryShape(c), "hitech" => HiTechShape(c),
        "turret" => TurretShape(c), "rocketturret" => RocketTurretShape(c), "outpost" => OutpostShape(c), "wall" => WallShape(c), "repair" => RepairShape(c), "palace" => PalaceShape(c), _ => null,
    };

    /// <summary>THE REPAIR BAY: a long apron with an open bay in its middle - two side walls and a roof beam across them - a
    /// workshop block at one end and a gantry arm over the bay.</summary>
    static Shape RepairShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-1450, 1450, 0, 40, -920, 920, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-420, -340, 40, 420, -700, 700, c.Side, c.Deep, bottom: c.Dark);
        s.Box(340, 420, 40, 420, -700, 700, c.Side, c.Deep, bottom: c.Dark);
        s.Box(-420, 420, 420, 500, -700, -420, c.Light, c.Side, bottom: c.Dark);
        s.Box(-1340, -620, 40, 340, -640, 640, c.Top, c.Side, bottom: c.Dark);
        s.Box(-1260, -700, 340, 400, -560, 560, c.Light, c.Side, bottom: c.Dark);
        s.Drum(980, 420, [(60, 40), (50, 620)], 6, c.Metal, c.Dark, bottom: c.Dark);
        s.Box(120, 1020, 580, 640, 380, 460, c.Light, c.Metal, bottom: c.Dark);
        return s;
    }

    /// <summary>THE PALACE: a high square keep stepped up to a dome, a round tower at each corner and a gate to the front.</summary>
    static Shape PalaceShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-1450, 1450, 0, 60, -1450, 1450, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-1040, 1040, 60, 480, -1040, 1040, c.Side, c.Deep, bottom: c.Dark);
        s.Box(-760, 760, 480, 760, -760, 760, H(c.Top), c.Side, bottom: c.Dark);
        s.Drum(0, 0, [(560, 760), (520, 900), (380, 1040), (160, 1120)], 8, c.Light, c.Top, bottom: c.Dark);
        foreach (var x in new[] { -1100, 1100 })
            foreach (var z in new[] { -1100, 1100 })
                s.Drum(x, z, [(260, 60), (230, 760), (280, 800), (60, 980)], 8, c.Metal, H(c.Top), bottom: c.Dark);
        s.Box(-260, 260, 60, 400, -1260, -1040, c.Light, c.Side, bottom: c.Dark);
        s.Box(-150, 150, 60, 300, -1280, -1260, c.Dark, c.Dark, bottom: c.Dark);
        return s;
    }

    /// <summary>THE WALL: a plain block filling its square, a lighter cap on it; walls side by side read as one run.</summary>
    static Shape WallShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-500, 500, 0, 260, -500, 500, c.Side, c.Deep, bottom: c.Dark);
        s.Box(-440, 440, 260, 320, -440, 440, c.Light, c.Side, bottom: c.Dark);
        return s;
    }

    /// <summary>THE CONSTRUCTION YARD: a wide apron, an office block in one corner, a tall crane mast with its jib across the yard.</summary>
    static Shape YardShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-920, 920, 0, 40, -920, 920, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-860, -260, 40, 300, 240, 860, c.Top, c.Side, bottom: c.Dark);
        s.Box(-800, -320, 300, 380, 300, 800, c.Light, c.Side, bottom: c.Dark);
        s.Box(460, 580, 40, 760, -640, -520, c.Metal, c.Dark, bottom: c.Dark);
        s.Box(-700, 640, 700, 760, -620, -540, c.Light, c.Metal, bottom: c.Dark);
        s.Box(120, 700, 40, 160, 200, 700, c.Deep, c.Dark, bottom: c.Dark);
        return s;
    }

    /// <summary>THE WINDTRAP: a square base, a fat tower, and a wide flared mouth on top.</summary>
    static Shape WindtrapShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-820, 820, 0, 120, -820, 820, c.Deep, c.Dark, bottom: c.Dark);
        s.Drum(0, 0, [(420, 120), (360, 520), (300, 640)], 8, c.Side, c.Top, bottom: c.Dark);
        s.Drum(0, 0, [(300, 640), (760, 800), (700, 860)], 8, c.Light, c.Top, bottom: c.Deep);
        return s;
    }

    /// <summary>THE SPICE SILO: four round tanks on a plinth.</summary>
    static Shape SiloShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-900, 900, 0, 60, -900, 900, c.Dark, c.Deep, bottom: c.Dark);
        foreach (var (x, z) in new[] { (-440, -440), (440, -440), (-440, 440), (440, 440) })
            s.Drum(x, z, [(380, 60), (380, 380), (200, 500)], 8, c.Side, c.Light, bottom: c.Dark);
        return s;
    }

    /// <summary>THE BARRACKS: two long huts side by side with ridged roofs, a yard between.</summary>
    static Shape BarracksShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-900, 900, 0, 40, -900, 900, c.Dark, c.Deep, bottom: c.Dark);
        foreach (var x in new[] { -520, 520 })
        {
            s.Box(x - 300, x + 300, 40, 280, -820, 820, c.Side, c.Deep, bottom: c.Dark);
            s.Box(x - 160, x + 160, 280, 360, -820, 820, H(c.Top), c.Side, bottom: c.Dark);
        }
        return s;
    }

    /// <summary>THE LIGHT FACTORY: one shed with a low annexe and a dark door across the front.</summary>
    static Shape LightFactoryShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-900, 900, 0, 40, -900, 900, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-820, 400, 40, 420, -500, 820, c.Top, c.Side, bottom: c.Dark);
        s.Box(-700, 280, 40, 300, -560, -500, c.Dark, c.Dark, bottom: c.Dark);
        s.Box(400, 820, 40, 240, -200, 820, H(c.Deep), c.Side, bottom: c.Dark);
        return s;
    }

    /// <summary>THE HEAVY FACTORY: a long high hall, a wide door, and two stacks at one end.</summary>
    static Shape HeavyFactoryShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-1450, 1450, 0, 40, -900, 900, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-1380, 900, 40, 560, -500, 840, c.Side, c.Deep, bottom: c.Dark);
        s.Box(-1380, 900, 560, 660, -300, 640, H(c.Top), c.Side, bottom: c.Dark);
        s.Box(-1100, 600, 40, 420, -560, -500, c.Dark, c.Dark, bottom: c.Dark);
        foreach (var z in new[] { -200, 400 })
            s.Drum(1180, z, [(170, 40), (150, 860), (170, 900)], 6, c.Metal, c.Dark, bottom: c.Dark);
        return s;
    }

    /// <summary>THE HI-TECH FACTORY: a low hall with a wide landing pad beside it and a dish on its roof.</summary>
    static Shape HiTechShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-1450, 1450, 0, 40, -900, 900, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-1380, -100, 40, 380, -820, 820, c.Light, c.Side, bottom: c.Dark);
        s.Drum(660, 0, [(700, 40), (700, 90)], 8, c.Metal, c.Deep, bottom: c.Dark);
        s.Drum(-740, 0, [(60, 380), (60, 560)], 6, c.Metal, c.Dark, bottom: c.Dark);
        s.Drum(-740, 0, [(40, 560), (300, 660), (320, 680)], 8, c.Top, c.Light, bottom: c.Deep);
        return s;
    }

    /// <summary>THE TURRET: a squat round base and one gun pointing north.</summary>
    static Shape TurretShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Drum(0, 0, [(400, 0), (340, 160)], 8, c.Deep, c.Dark, bottom: c.Dark);
        s.Drum(0, 0, [(240, 160), (220, 300)], 8, c.Side, H(c.Top), bottom: c.Dark);
        s.Box(-40, 40, 210, 270, 100, 620, c.Metal, c.Dark, bottom: c.Dark);
        return s;
    }

    /// <summary>THE ROCKET TURRET: the same base with a box of tubes on it.</summary>
    static Shape RocketTurretShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Drum(0, 0, [(400, 0), (340, 160)], 8, c.Deep, c.Dark, bottom: c.Dark);
        s.Box(-260, 260, 160, 420, -200, 320, c.Light, c.Side, bottom: c.Dark);
        s.Box(-200, 200, 200, 380, 320, 360, c.Dark, c.Dark, bottom: c.Dark);
        return s;
    }

    /// <summary>THE OUTPOST: a blockhouse with a tall mast and a radar bar across its top.</summary>
    static Shape OutpostShape(Colours c)
    {
        var s = new Shape(c.Under);
        s.Box(-900, 900, 0, 40, -900, 900, c.Dark, c.Deep, bottom: c.Dark);
        s.Box(-560, 560, 40, 360, -560, 560, c.Side, c.Deep, bottom: c.Dark);
        s.Box(-400, 400, 360, 440, -400, 400, H(c.Top), c.Side, bottom: c.Dark);
        s.Drum(0, 0, [(50, 440), (40, 900)], 6, c.Metal, c.Dark, bottom: c.Dark);
        s.Box(-420, 420, 860, 940, -40, 40, c.Light, c.Metal, bottom: c.Dark);
        return s;
    }
}
