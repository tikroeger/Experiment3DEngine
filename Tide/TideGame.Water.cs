using Sim;

namespace Tide;

/// <summary>
/// The sea, and how it gets into the house. The engine's water falls and evens out sideways but does not rise: a cellar
/// open to the sea would fill to the top of its opening and no farther. So this is THE ONE PLACE that makes water stand
/// as high inside as outside: whatever water in the house hangs together with the sea, through open doors and stairwells,
/// wells up to the level of the sea, and sinks with it. How it spreads over a dry floor and pours through a door that has
/// just opened is left to the engine. Shut doors hold it back until too much of it stands against them.
/// </summary>
public sealed partial class TideGame
{
    /// <summary>One metre, in the units of the world's fill.</summary>
    public const int Metre = 255;
    /// <summary>How high the sea stands when, by itself: seconds, and metres above the zero of the level. The cellar's floor is at 1, the ground floor at 4, upstairs at 7, the roof at 10.</summary>
    public static readonly IReadOnlyList<(int Second, double Level)> Tide = [(0, 0.8), (45, 1.05), (210, 2.0), (330, 4.0), (760, 7.0), (1170, 10.0), (1260, 10.8)];

    /// <summary>What a wrong name costs, and how fast it comes and the tide goes, in units a world step (a tenth of a second).</summary>
    private const int Leap = Metre * 3 / 4, LeapSpeed = 2, EbbSpeed = 4;
    /// <summary>The sea is drawn and calculated in steps of a centimetre and a half: finer ones cost much and show nothing.</summary>
    private const int Ripple = 4;
    /// <summary>How fast a room fills that the sea has just got into: a hand's breadth in a second.</summary>
    private const int Welling = 2;
    /// <summary>How long a door stands more water than it can hold, in world steps.</summary>
    private const int DoorHoldsOn = 80;

    private ushort _water;
    private Int3 _low, _high;
    /// <summary>The open sea: for every column its lowest cell above ground.</summary>
    private readonly List<Int3> _sea = new();
    private readonly List<(Int3 Inside, Int3 Outside)> _shore = new();

    // Saved, see TideGame.Save.cs.
    private long _tideTicks;
    private int _level, _leapLeft, _leapt, _ebbed;
    private bool _ebbing, _unsettled = true;
    private readonly SortedDictionary<int, int> _strained = new();

    /// <summary>How high the sea stands, in metres above the zero of the level.</summary>
    public double SeaLevel => _level / (double)Metre;
    /// <summary>The tide has turned: the right name was said.</summary>
    public bool Ebbing => _ebbing;

    private void SetUpWater()
    {
        _water = World.Materials.Id("water");
        var house = World.Zones["house"].Boxes[0];
        (_low, _high) = (house.Min, house.Max);
        for (int x = 0; x <= 41; x++)
        for (int z = -6; z <= 34; z++)
        {
            if (x >= _low.X && x <= _high.X && z >= _low.Z && z <= _high.Z) continue;
            int y = 11;
            while (y > -2 && World.GetSolid(new Int3(x, y - 1, z)) == MaterialTable.Air) y--;
            _sea.Add(new Int3(x, y, z));
        }
        for (int y = _low.Y; y <= _high.Y; y++)
        {
            for (int x = _low.X; x <= _high.X; x++)
            {
                _shore.Add((new(x, y, _low.Z), new(x, y, _low.Z - 1)));
                _shore.Add((new(x, y, _high.Z), new(x, y, _high.Z + 1)));
            }
            for (int z = _low.Z; z <= _high.Z; z++)
            {
                _shore.Add((new(_low.X, y, z), new(_low.X - 1, y, z)));
                _shore.Add((new(_high.X, y, z), new(_high.X + 1, y, z)));
            }
        }
        World.Entities.BlockingChanged += _ => _unsettled = true;
        SetSea(-2 * Metre, _level = Units(Tide[0].Level));
        Sim.AddSystem("tide.water", StepPhase.AfterWorld, 10, StepWater);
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
        if (Math.Abs(level - _level) >= Ripple)
        {
            SetSea(_level, level);
            _level = level;
            _unsettled = true;
        }
        if (_unsettled) _unsettled = Well();
        if (Sim.Tick % 30 < Simulation.MaterialInterval) StrainDoors();
    }

    /// <summary>The open sea goes from one level to another, all of it at once.</summary>
    private void SetSea(int from, int to)
    {
        int low = Floor(Math.Min(from, to)), high = Floor(Math.Max(from, to));
        foreach (var bed in _sea)
            for (int y = Math.Max(low, bed.Y); y <= high; y++) SetWater(new Int3(bed.X, y, bed.Z), Amount(to, y));
    }

    private static int Floor(int units) => units >= 0 ? units / Metre : -((-units + Metre - 1) / Metre);
    private static int Amount(int level, int y) => Math.Clamp(level - y * Metre, 0, Metre);

    private void SetWater(Int3 c, int amount)
    {
        if (World.GetFill(c).Amt != amount) World.SetFill(c, amount == 0 ? MaterialTable.Air : _water, (byte)amount);
    }

    private readonly HashSet<Int3> _wet = new();
    private readonly Queue<Int3> _spreading = new();

    /// <summary>One step of the water in the house towards the level of the sea. True while it has not got there everywhere.</summary>
    private bool Well()
    {
        bool more = false;
        _wet.Clear();
        foreach (var (inside, outside) in _shore)
            if (Floor(_level) >= inside.Y && World.GetFill(outside).Amt > 0 && Passes(inside, outside)) Reach(inside);
        while (_spreading.TryDequeue(out var c))
        {
            int amount = World.GetFill(c).Amt, wanted = Amount(_level, c.Y);
            // The engine lets a thin film lie; and what hangs in the air falls first.
            if (amount != wanted && (wanted > amount ? Stands(c) : true))
            {
                int now = wanted > amount ? Math.Min(amount + Welling, wanted) : Math.Max(amount - EbbSpeed, wanted);
                SetWater(c, now);
                if (now != wanted) more = true;
                amount = now;
            }
            foreach (var (dx, dz) in Sides)
            {
                var n = new Int3(c.X + dx, c.Y, c.Z + dz);
                if (!InHouse(n) || _wet.Contains(n) || !Passes(c, n)) continue;
                if (World.GetFill(n).Amt > 0) Reach(n);
                else if (amount >= 8) more = true; // it runs in there by itself
            }
            var up = c + Int3.Up;
            if (amount == Metre && InHouse(up) && !World.IsFullSolid(up) && !World.HasFloorIn(up)) Reach(up);
            var down = c + Int3.Down;
            if (InHouse(down) && !World.HasFloorIn(c) && !World.IsFullSolid(down) && World.GetFill(down).Amt > 0) Reach(down);
        }
        return more;
    }

    private static readonly (int Dx, int Dz)[] Sides = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private void Reach(Int3 c)
    {
        if (_wet.Add(c)) _spreading.Enqueue(c);
    }

    private bool InHouse(Int3 c) => c.X >= _low.X && c.X <= _high.X && c.Z >= _low.Z && c.Z <= _high.Z && c.Y >= _low.Y && c.Y <= _high.Y;

    private bool Passes(Int3 a, Int3 b) => !World.IsFullSolid(a) && !World.IsFullSolid(b) && !World.WallBetween(a, b) && !World.Entities.FaceBlocksMovement(FaceRef.Between(a, b));

    /// <summary>Is there something under the water of a cell that it can stand on?</summary>
    private bool Stands(Int3 c) => World.HasFloorIn(c) || World.IsFullSolid(c + Int3.Down) || World.GetFill(c + Int3.Down).Amt == Metre;

    /// <summary>How high water stands above the bottom of a cell, in units.</summary>
    private int Standing(Int3 c)
    {
        int height = 0;
        for (int i = 0; i < 4; i++, c += Int3.Up)
        {
            int amount = World.GetFill(c).Amt;
            height += amount;
            if (amount < Metre) break;
        }
        return height;
    }

    /// <summary>How deep somebody or something at a cell stands in water, in metres.</summary>
    public double DepthAt(Int3 cell) => Math.Max(0, Standing(cell) / (double)Metre - (Nav.FeetHeight(World, cell) - cell.Y));

    // ---- doors ----

    /// <summary>How much higher the water stands on one side of a door than on the other, in metres; 0 for an open one.</summary>
    public double HeadAt(Entity door) =>
        door.IsOpen ? 0 : Math.Abs(Standing(door.Cell) - Standing(new FaceRef(door.Cell, door.Axis).Opposite)) / (double)Metre;

    private void StrainDoors()
    {
        foreach (var door in World.Entities.All)
        {
            if (door.Def.Name is not (TideDefs.Door or TideDefs.GlassDoor) || door.Get(TideKeys.Broken).AsBool) continue;
            double part = HeadAt(door) * 100 / door.Get(TideKeys.Holds).AsNumber;
            // The water laps: a door that has begun to groan does not stop for a ripple.
            int before = (int)door.Get(TideKeys.Strain).AsNumber, strain = part >= 1 ? 2 : part >= 0.55 ? 1 : 0;
            if (strain < before && part >= 0.45 * before) strain = before;
            if (before != strain)
            {
                if (strain == 1) Say($"The {Label(door)} groans: the water stands high against it.");
                if (strain == 2) Say($"The {Label(door)} IS GIVING WAY!");
                door.Set(TideKeys.Strain, strain);
                if (strain > 0) MakeNoise(door.Cell, 8 + 4 * strain);
            }
            if (strain < 2) _strained.Remove(door.Id);
            else _strained[door.Id] = _strained.GetValueOrDefault(door.Id) + 5;
        }
        foreach (int id in _strained.Where(s => s.Value >= DoorHoldsOn).Select(s => s.Key).ToArray())
        {
            _strained.Remove(id);
            var door = World.Entities.Get(id)!;
            door.Set(TideKeys.Broken, true);
            door.Set(TideKeys.Strain, 0);
            door.Set(StateKeys.Open, true);
            MakeNoise(door.Cell, 20);
            Story.Raise("burst", value: door.Id, text: door.Get(TideKeys.Name).AsText);
            Say($"The {Label(door)} has burst!");
        }
    }

    /// <summary>Water, wood and voices: something that is heard and worth showing.</summary>
    private void MakeNoise(Int3 at, double loudness, Agent? by = null) => Sim.EmitNoise(Vec3d.CentreOf(at), loudness, by);
}
