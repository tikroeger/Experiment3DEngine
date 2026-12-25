using Sim;

namespace Tide;

/// <summary>
/// The sea, and how it gets into the house. The open sea round the house is the mouth of a liquid source of the engine
/// (<see cref="LiquidSource"/>): whatever water in the house hangs together with it, through open doors and stairwells,
/// rises and sinks with it. Here is only how high it stands when, and what that does to doors. Shut ones hold it back until
/// too much of it stands against them.
/// </summary>
public sealed partial class TideGame
{
    /// <summary>One metre, in the units of the world's fill.</summary>
    public const int Metre = 255;
    /// <summary>How high the sea stands when, by itself: seconds, and metres above the zero of the level. The cellar's floor is at 1, the ground floor at 4, upstairs at 7, the roof at 10.</summary>
    public static readonly IReadOnlyList<(int Second, double Level)> Tide = [(0, 0.8), (45, 1.05), (210, 2.0), (315, 4.0), (800, 7.0), (1210, 10.0), (1300, 10.8)];

    /// <summary>What a wrong name costs, and how fast it comes and the tide goes, in units a world step (a tenth of a second).</summary>
    private const int Leap = Metre * 11 / 10, LeapSpeed = 2, EbbSpeed = 4;
    /// <summary>The sea is drawn and calculated in steps of a centimetre and a half: finer ones cost much and show nothing.</summary>
    private const int Ripple = 4;
    /// <summary>The same while the sea leaps or runs out, which is many times as fast.</summary>
    private const int FastRipple = 12;
    /// <summary>How fast a room fills that the sea has just got into: a hand's breadth in a second.</summary>
    private const int Welling = 2;
    private const string SeaName = "sea";

    /// <summary>The corners of the house, and of what stands on its roof.</summary>
    private Int3 _low, _high;
    /// <summary>The bed of the open sea: for every column its lowest cell above ground.</summary>
    private readonly List<Int3> _sea = new();

    // Saved, see TideGame.Save.cs.
    private long _tideTicks;
    private int _level, _leapLeft, _leapt, _ebbed;
    private bool _ebbing;
    private readonly SortedDictionary<int, int> _strained = new();

    /// <summary>How high the sea stands, in metres above the zero of the level.</summary>
    public double SeaLevel => _level / (double)Metre;
    /// <summary>The tide has turned: the right name was said.</summary>
    public bool Ebbing => _ebbing;

    private void SetUpWater()
    {
        var house = World.Zones["house"].Boxes[0];
        (_low, _high) = (house.Min, house.Max with { Y = house.Max.Y + 2 });
        _level = Units(Tide[0].Level);
        AddSea();
        // The source comes with the first step of the world, and the first page is shown before that.
        ushort water = World.Materials.Id("water");
        foreach (var box in Sim.Liquids[SeaName].Mouth)
            for (int z = box.Min.Z; z <= box.Max.Z; z++)
            for (int x = box.Min.X; x <= box.Max.X; x++)
            {
                int y = box.Max.Y;
                while (y > box.Min.Y && World.GetSolid(new Int3(x, y - 1, z)) == MaterialTable.Air) y--;
                _sea.Add(new Int3(x, y, z));
                for (; y * Metre < _level; y++) World.SetFill(new Int3(x, y, z), water, (byte)Math.Min(_level - y * Metre, Metre));
            }
        // The Drowned draw one of these by its number: the order is part of what a seed means.
        _sea.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Z.CompareTo(b.Z));
        // A save from before the sea was a source has none.
        World.Loaded += () => { if (Sim.Liquids.Find(SeaName) == null) AddSea(); };
        Sim.AddSystem("tide.water", StepPhase.AfterWorld, 10, StepWater);
    }

    private void AddSea() => Sim.Liquids.Add(SeaName, "water", OpenSea(), SeaLevel);

    /// <summary>All of the world round the house, from the sea bed up to over the roof.</summary>
    private Box3[] OpenSea()
    {
        const int West = 0, East = 41, North = -6, South = 34, Bed = -2, Top = 11;
        return
        [
            new(new(West, Bed, North), new(East, Top, _low.Z - 1)), new(new(West, Bed, _high.Z + 1), new(East, Top, South)),
            new(new(West, Bed, _low.Z), new(_low.X - 1, Top, _high.Z)), new(new(_high.X + 1, Bed, _low.Z), new(East, Top, _high.Z)),
        ];
    }

    private static int Units(double metres) => (int)Math.Round(metres * Metre);

    /// <summary>Where the sea stands after so many seconds if nobody does anything about it.</summary>
    public static double LevelAfter(double seconds) => LevelAt((long)(seconds * 60)) / (double)Metre;

    private static int LevelAt(long ticks)
    {
        for (int i = 1; i < Tide.Count; i++)
        {
            long from = Tide[i - 1].Second * 60L, to = Tide[i].Second * 60L;
            if (ticks >= to) continue;
            int low = Units(Tide[i - 1].Level), high = Units(Tide[i].Level);
            return low + (int)((high - low) * (ticks - from) / (to - from));
        }
        return Units(Tide[^1].Level);
    }

    /// <summary>The next step in the sea's climb: a wrong name has been said.</summary>
    private void LeapUp()
    {
        _leapLeft += Leap;
    }

    private void StepWater(StepInfo step)
    {
        if (_ebbing) _ebbed += EbbSpeed;
        else _tideTicks += step.Elapsed;
        int leap = Math.Min(_leapLeft, LeapSpeed);
        _leapLeft -= leap;
        _leapt += leap;
        int level = Math.Max(LevelAt(_tideTicks) + _leapt - _ebbed, Units(Tide[0].Level));
        if (Math.Abs(level - _level) >= (_ebbing || leap > 0 ? FastRipple : Ripple))
        {
            _level = level;
            var sea = Sim.Liquids[SeaName];
            sea.SetLevel(SeaLevel);
            sea.Speed = _ebbing ? EbbSpeed : Welling;
        }
        if (Sim.Tick % 30 < Simulation.MaterialInterval) StrainDoors();
    }

    private static readonly (int Dx, int Dz)[] Sides = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    /// <summary>How high water stands above the bottom of a cell, in units: up to the ceiling, not what is over that.</summary>
    private int Standing(Int3 c)
    {
        int height = 0;
        for (int i = 0; i < 4; i++, c += Int3.Up)
        {
            int amount = World.GetFill(c).Amt;
            height += amount;
            if (amount < Metre || World.HasFloorIn(c + Int3.Up)) break;
        }
        return height;
    }

    /// <summary>How deep somebody or something at a cell stands in water, in metres.</summary>
    public double DepthAt(Int3 cell) => Math.Max(0, Standing(cell) / (double)Metre - (Nav.FeetHeight(World, cell) - cell.Y));
}
