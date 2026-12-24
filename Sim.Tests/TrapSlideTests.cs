using Sim;
using Sim.Levels;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Traps that move parts of the building: slabs that fall, walls that close, trapdoors.</summary>
public class TrapSlideTests
{
    private const string Head = "trap t once=true\n";

    /// <summary>A room whose floor to walk on is at y = 5, with a pit under it at x 4..5, z 4..5, closed by a thin floor.</summary>
    private static Simulation Cellar()
    {
        var w = TrapTests.Room();
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 4, 0), new(11, 4, 11), stone);
        for (int x = 4; x <= 5; x++)
        for (int z = 4; z <= 5; z++)
        {
            w.SetSolid(new(x, 4, z), MaterialTable.Air);
            w.SetFace(new(x, 5, z), Axis.Y, wood);
        }
        return new Simulation(w);
    }

    private static Trap Add(Simulation sim, string lines, string head = Head) => sim.Traps.Add(TrapText.ReadTrap(head + lines + "\nend", default));

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Theory]
    [InlineData("0,-3,0"), InlineData("0,-1,0"), InlineData("-2,0,0")]
    public void A_trapdoor_opens_under_who_walks_onto_it(string by)
    {
        var sim = Cellar();
        var trap = Add(sim, $"slide hatch 4,5,4..5,5,5 by={by} side=down speed=6 drops=true");
        var a = sim.Spawn("a", new(1, 5, 4));
        var fell = new List<int>();
        sim.Falls.Landed += f => { if (f.Agent == a) fell.Add(f.Millimetres); };
        sim.OrderMove(a, new(9, 5, 4));
        // They are just stepping onto it, and do not hold it up.
        MoverTestWorld.Until(sim, () => a.Cell.X == 4);
        sim.Traps.SetOff(trap);
        int ticks = MoverTestWorld.Until(sim, () => sim.Falls.IsFalling(a), 60);
        Assert.InRange(ticks, 1, 20);
        Run(sim, 200);
        Assert.Single(fell);
        Assert.True(a.Cell.Y < 5, $"{a.Cell}");
    }

    [Fact]
    public void A_trapdoor_goes_back_and_can_be_walked_on_again()
    {
        var sim = Cellar();
        var trap = Add(sim, "slide hatch 4,5,4..5,5,5 by=-2,0,0 side=down drops=true\nwait 1s\nmove hatch home", "trap t\n");
        for (int i = 0; i < 2; i++)
        {
            sim.Traps.SetOff(trap);
            Run(sim, 50);
            Assert.False(Nav.IsStandable(sim.World, new(4, 5, 4)));
            Run(sim, 150);
            Assert.True(Nav.IsStandable(sim.World, new(4, 5, 4)));
        }
        Assert.Single(sim.Movers.All);
    }

    [Fact]
    public void A_wall_closes_pushes_who_is_in_the_way_and_presses_them_at_the_end()
    {
        var w = TrapTests.Room();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(2, 1, 3), new(2, 3, 5), stone); // the wall that moves
        w.SetSolidBox(new(3, 1, 2), new(8, 3, 2), stone);
        w.SetSolidBox(new(3, 1, 6), new(8, 3, 6), stone);
        w.SetSolidBox(new(8, 1, 3), new(8, 3, 5), stone); // where it ends
        var sim = new Simulation(w);
        var trap = Add(sim, "slide press 2,1,3..2,3,5 by=5,0,0 speed=1");
        var a = sim.Spawn("a", new(4, 1, 4));
        int crushed = 0;
        sim.Movers.Crushed += (m, block) => { if (m.Name == "press" && block.AgentId == a.Id) crushed++; };
        sim.Traps.SetOff(trap);
        Run(sim, 60 * 8);
        Assert.Equal(new Int3(7, 1, 4), a.Cell);
        Assert.InRange(crushed, 2, 5); // told again every second
        Assert.Equal(MaterialTable.Air, w.GetSolid(new(2, 2, 4)));
        sim.Teleport(a, new(1, 1, 8));
        Run(sim, 180);
        Assert.Equal(stone, w.GetSolid(new(7, 2, 4)));
    }

    [Fact]
    public void A_slab_falls_and_shuts_the_way()
    {
        var w = TrapTests.Room();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(5, 1, 0), new(5, 6, Size - 1), stone);
        w.SetSolidBox(new(5, 1, 4), new(5, 3, 4), MaterialTable.Air);
        var sim = new Simulation(w);
        var trap = Add(sim, "slide slab 5,4,4..5,6,4 by=0,-3,0 speed=8");
        var a = sim.Spawn("a", new(2, 1, 4));
        Assert.True(sim.PreviewMove(a, new(8, 1, 4), out _).Accepted);
        sim.Traps.SetOff(trap);
        Run(sim, 90);
        Assert.Equal(stone, w.GetSolid(new(5, 1, 4)));
        Assert.False(sim.PreviewMove(a, new(8, 1, 4), out _).Accepted);
    }

    [Fact]
    public void Where_there_is_nothing_left_or_no_room_nothing_happens_and_nothing_is_lost()
    {
        var w = TrapTests.Room();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new(3, 1, 3), stone, CellShape.Slab);
        var sim = new Simulation(w);
        var gone = Add(sim, "slide a 6,1,6 by=1,0,0");
        sim.Traps.SetOff(gone);
        // A game's own mover has the name, without such a stop.
        sim.Movers.Add(new MoverSpec("b", MoverBody.Block(new(1, 1, 1), stone), new MoverPoint[] { new(new(9, 1, 9), "x"), new(new(9, 1, 10), "y") }));
        sim.Traps.Add(TrapText.ReadTrap("trap u\nslide b 3,1,3 by=1,0,0\nmove nobody out\nmove b y\nend", default));
        sim.Traps.SetOff(sim.Traps.Find("u")!);
        Run(sim, 120);
        Assert.Equal((stone, CellShape.Slab), (w.GetSolid(new(3, 1, 3)), w.GetShape(new(3, 1, 3))));
        Assert.Equal("b", Assert.Single(sim.Movers.All).Name);
        Assert.Equal(stone, w.GetSolid(new(9, 1, 10)));
    }

    [Fact]
    public void Saved_and_loaded_at_any_moment_it_goes_on_the_same()
    {
        for (int at = 1; at < 160; at += 7)
        {
            var sim = Cellar();
            Add(sim, "slide hatch 4,5,4..5,5,5 by=0,-3,0 side=down drops=true\nwait 1s\nmove hatch home", "trap t every=2s\n");
            var a = sim.Spawn("a", new(1, 5, 4));
            sim.OrderMove(a, new(9, 5, 4));
            Run(sim, at);
            var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), () => TrapTests.Room(1));
            Run(sim, 200);
            Run(other, 200);
            Assert.True(MoverTestWorld.Save(sim).AsSpan().SequenceEqual(MoverTestWorld.Save(other)), $"saved at {at}");
        }
    }

    [Theory]
    [InlineData("slide h 1,1,1 speed=2", "by=")]
    [InlineData("slide h 1,1,1 by=1,1,0", "straight along one axis")]
    [InlineData("slide h 1,1,1 by=0,0,0", "straight along one axis")]
    [InlineData("slide h 1,1,1 by=-2147483648,0,0", "straight along one axis")]
    [InlineData("slide h 1,1,1 by=0,101,0", "100 cells at most")]
    [InlineData("slide h 1,1,1 by=0,1,0 speed=21", "nothing slides faster than 20")]
    [InlineData("slide h 1,1,1;900,1,1 by=0,1,0", "none further than")]
    [InlineData("slide h 1,1,1 by=0,1,0 drops=maybe", "drops")]
    [InlineData("move h", "move <mover>")]
    [InlineData("move h up,down", "expected home, out")]
    public void Mistakes_are_told(string line, string part)
    {
        var e = Assert.Throws<TrapTextException>(() => TrapText.ReadTrap(Head + line + "\nend", default));
        Assert.Contains(part, e.Message);
    }

    [Theory]
    [InlineData("slide hatch 4,5,4..5,5,5 by=0,-3,0 side=down speed=4 drops=true")]
    [InlineData("slide press 2,1,3..2,3,5 by=5,0,0 speed=0.5")]
    [InlineData("move press home")]
    public void It_is_written_as_it_was_read(string line)
    {
        var def = TrapText.ReadTrap(Head + line + "\nend", default);
        Assert.Contains(line, TrapText.Write(def));
    }

    [Fact]
    public void Two_doors_of_one_prefab_fall_each_by_itself()
    {
        var level = LevelReader.Read("""
            level 1
            size 30 6 30
            legend
              # = solid stone
            end
            box # 0,0,0..29,0,29
            prefab gate
            size 3 5 1
            box # 0,3,0..2,4,0
            object plate 1,0,0
            trap fall when=plate once=true
              slide slab 0,3,0..2,4,0 by=0,-2,0
            end
            end prefab
            stamp gate 4,1,4 as=one
            stamp gate 10,1,4 as=two rot=90
            """, new LevelReadOptions { Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, TrapTests.Defs()) });
        Assert.Empty(LevelEntities.Spawn(level));
        var sim = new Simulation(level.World);
        LevelTraps.Set(level, sim);
        foreach (var trap in sim.Traps.All.ToArray()) sim.Traps.SetOff(trap);
        Run(sim, 120);
        Assert.Equal(new[] { "one.slab", "two.slab" }, sim.Movers.All.Select(m => m.Name).Order());
        ushort stone = level.World.Materials.Id("stone");
        Assert.Equal(12, new Box3(new(0, 2, 0), new(20, 3, 20)).Cells().Count(c => level.World.GetSolid(c) == stone));
    }

    [Fact]
    public void In_a_prefab_it_turns_and_gets_a_name_of_its_own()
    {
        var def = TrapText.ReadTrap("trap t\nslide press 1,0,0 by=3,0,0 side=e\nmove press home\nmove lift up\nend", default);
        // A quarter turn: x goes to z.
        static Box3 Turn(Box3 b) => Box3.Of(new(10 - b.Min.Z, b.Min.Y, b.Min.X), new(10 - b.Max.Z, b.Max.Y, b.Max.X));
        var moved = TrapText.Moved(def, "w.t", Turn, f => f + 90, _ => Side.South, n => n, n => n, n => n == "press" ? "w.press" : n);
        Assert.Equal((new Int3(0, 0, 3), Side.South, "w.press"), (moved.Do[0].By, moved.Do[0].Side, moved.Do[0].Name));
        Assert.Equal(new[] { "w.press", "lift" }, moved.Do.Skip(1).Select(e => e.Name));
    }
}
