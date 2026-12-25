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
        Assert.Equal(1, crushed);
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

    /// <summary>The example of DESIGN.md, section 28.3.</summary>
    [Fact]
    public void The_hatch_of_the_example_drops_who_steps_on_its_plate_and_shuts_again()
    {
        var sim = Cellar();
        sim.Entities.Spawn("plate", new(4, 5, 4));
        Add(sim, "slide hatch 4,5,4..5,5,5 by=-2,0,0 side=down drops=true\nwait 2s\nmove hatch home", "trap hatch when=plate hidden=true reset=5s\n");
        var a = sim.Spawn("a", new(1, 5, 4));
        int crushed = 0;
        sim.Movers.Crushed += (_, _) => crushed++;
        sim.OrderMove(a, new(9, 5, 4));
        MoverTestWorld.Until(sim, () => a.Cell.Y == 1);
        Run(sim, 300);
        Assert.Equal((0, "home"), (crushed, sim.Movers.Find("hatch")!.CurrentStop));
        Assert.True(Nav.IsStandable(sim.World, new(4, 5, 4)));
    }

    /// <summary>A corridor at the end of which somebody stands, and a wall that closes on them.</summary>
    private static (Simulation Sim, Agent Agent) Press(string more = "")
    {
        var w = TrapTests.Room();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(2, 1, 4), new(2, 2, 4), stone);
        w.SetSolidBox(new(3, 1, 3), new(7, 2, 3), stone);
        w.SetSolidBox(new(3, 1, 5), new(7, 2, 5), stone);
        w.SetSolidBox(new(7, 1, 4), new(7, 2, 4), stone);
        var sim = new Simulation(w);
        Add(sim, "slide press 2,1,4..2,2,4 by=4,0,0 speed=2" + more, "trap t\n");
        return (sim, sim.Spawn("a", new(6, 1, 4)));
    }

    [Fact]
    public void Whom_it_presses_is_told_once_for_every_closing_also_after_a_load()
    {
        var (sim, a) = Press();
        int crushed = 0;
        sim.Movers.Crushed += (_, on) => { Assert.Equal(a.Id, on.AgentId); crushed++; };
        sim.Traps.SetOff(sim.Traps.Find("t")!);
        Run(sim, 600);
        Assert.Equal(1, crushed);
        var press = sim.Movers.Find("press")!;
        Assert.False(press.InGrid);

        var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), () => TrapTests.Room(1));
        other.Movers.Crushed += (_, _) => Assert.Fail("told again after the load");
        Run(sim, 200);
        Run(other, 200);
        Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));

        // It goes back, and closes again: that is told again.
        Assert.True(sim.Movers.Reverse(press));
        MoverTestWorld.Until(sim, () => press.InGrid);
        Assert.Equal(1, crushed);
        sim.Traps.SetOff(sim.Traps.Find("t")!);
        Run(sim, 400);
        Assert.Equal(2, crushed);
        // Turned round and sent again before it has arrived anywhere: again.
        Assert.True(sim.Movers.Reverse(press));
        Run(sim, 40);
        Assert.False(press.InGrid);
        Assert.True(sim.Movers.Reverse(press));
        Run(sim, 400);
        Assert.Equal(3, crushed);
    }

    [Fact]
    public void A_mover_no_trap_has_made_tells_it_every_second_as_before()
    {
        var (sim, _) = Press();
        ushort stone = sim.World.Materials.Id("stone");
        sim.World.SetSolidBox(new(2, 1, 4), new(2, 2, 4), MaterialTable.Air);
        var own = sim.Movers.Add(new MoverSpec("own", MoverBody.Block(new(1, 2, 1), stone), new MoverPoint[] { new(new(2, 1, 4), "a", 0), new(new(6, 1, 4), "b", 0) })
            { OnAgent = MoverRule.PushOrCrush, MaxHoldTicks = 0 })!;
        int crushed = 0;
        sim.Movers.Crushed += (_, _) => crushed++;
        sim.Movers.GoTo(own, "b");
        Run(sim, 600);
        Assert.InRange(crushed, 5, 10);
    }

    /// <summary>A wall of two blocks standing free, with pictures on its four sides: they go along, but for the one ahead, which comes down.</summary>
    [Theory]
    [InlineData("0,2,0"), InlineData("0,0,4"), InlineData("0,0,-3"), InlineData("4,0,0"), InlineData("-2,0,0")]
    public void What_hangs_on_a_wall_goes_with_it(string by)
    {
        var w = TrapTests.Room();
        w.SetSolidBox(new(5, 1, 5), new(5, 2, 5), w.Materials.Id("wood"));
        var sim = new Simulation(w);
        // At the height of the upper block, so that they hang on nothing else.
        (Int3 Cell, Axis Axis, FaceSide Side)[] places =
            [(new(6, 2, 5), Axis.X, FaceSide.Positive), (new(5, 2, 5), Axis.X, FaceSide.Negative), (new(5, 2, 6), Axis.Z, FaceSide.Positive), (new(5, 2, 5), Axis.Z, FaceSide.Negative)];
        var pictures = places.Select(p =>
        {
            var e = sim.Entities.Create("painting");
            Assert.True(sim.Entities.PlaceOnFace(e, p.Cell, p.Axis, p.Side));
            return e;
        }).ToArray();
        // One on a wall near by that stays.
        w.SetSolid(new(9, 2, 9), w.Materials.Id("wood"));
        var stays = sim.Entities.Create("painting");
        Assert.True(sim.Entities.PlaceOnFace(stays, new(9, 2, 9), Axis.X, FaceSide.Negative));

        var trap = Add(sim, $"slide wall 5,1,5..5,2,5 by={by} speed=4\nwait 3s\nmove wall home", "trap t\n");
        var way = trap.Def.Do[0].By;
        sim.Traps.SetOff(trap);
        Run(sim, 45);
        var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), () => TrapTests.Room(1));
        Run(sim, 100);
        Run(other, 100);
        Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));
        for (int i = 0; i < 4; i++) Assert.Equal((EntityPlacement.Face, places[i].Cell + way), (pictures[i].Placement, pictures[i].Cell));
        Assert.Equal((EntityPlacement.Face, new Int3(9, 2, 9)), (stays.Placement, stays.Cell));
        Run(sim, 300);
        for (int i = 0; i < 4; i++) Assert.Equal((EntityPlacement.Face, places[i].Cell), (pictures[i].Placement, pictures[i].Cell));
    }

    [Theory]
    [InlineData("1,0,0", FaceSide.Positive), InlineData("4,0,0", FaceSide.Positive), InlineData("-1,0,0", FaceSide.Negative), InlineData("-3,0,0", FaceSide.Negative)]
    public void A_picture_on_the_side_that_goes_first_does_not_keep_a_wall_from_closing(string by, FaceSide side)
    {
        var w = TrapTests.Room();
        ushort stone = w.Materials.Id("stone");
        var way = TrapText.ReadTrap(Head + $"slide wall 5,1,5..5,2,5 by={by}\nend", default).Do[0].By;
        // What it closes against, and no room beside its way.
        int end = 5 + way.X + Math.Sign(way.X);
        w.SetSolidBox(new(end, 1, 4), new(end, 3, 6), stone);
        foreach (int z in new[] { 4, 6 }) w.SetSolidBox(new(Math.Min(5, end), 1, z), new(Math.Max(5, end), 3, z), stone);
        w.SetSolidBox(new(5, 1, 5), new(5, 2, 5), w.Materials.Id("wood"));
        var sim = new Simulation(w);
        var picture = sim.Entities.Create("painting");
        var at = new Int3(side == FaceSide.Positive ? 6 : 5, 2, 5);
        Assert.True(sim.Entities.PlaceOnFace(picture, at, Axis.X, side));

        var trap = Add(sim, $"slide wall 5,1,5..5,2,5 by={by} speed=2\nwait 5s\nmove wall home", "trap t\n");
        sim.Traps.SetOff(trap);
        Run(sim, 20);
        var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), () => TrapTests.Room(1));
        Run(sim, 220);
        Run(other, 220);
        Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));
        var mover = sim.Movers.Find("wall")!;
        Assert.True(mover.InGrid && mover.BlockedBy == null, $"{mover.BlockedBy}");
        Assert.Equal(new Int3(5, 1, 5) + way, mover.Origin);
        Assert.Equal((EntityPlacement.Face, at + way), (picture.Placement, picture.Cell));
        Run(sim, 300);
        Assert.Equal(new Int3(5, 1, 5), mover.Origin);
        Assert.Equal((EntityPlacement.Face, at), (picture.Placement, picture.Cell));
    }

    [Fact]
    public void What_juts_out_ahead_of_a_wall_is_let_go()
    {
        var w = TrapTests.Room();
        w.SetSolidBox(new(5, 1, 5), new(5, 2, 5), w.Materials.Id("wood"));
        w.SetSolidBox(new(8, 1, 6), new(8, 2, 6), w.Materials.Id("stone")); // the wall gets past it, a banner twice as wide does not
        var sim = new Simulation(w);
        var banner = sim.Entities.Create("banner");
        Assert.True(sim.Entities.PlaceOnFace(banner, new(6, 2, 5), Axis.X, FaceSide.Positive));
        sim.Traps.SetOff(Add(sim, "slide wall 5,1,5..5,2,5 by=4,0,0 speed=4"));
        Run(sim, 120);
        Assert.Equal(new Int3(9, 1, 5), sim.Movers.Find("wall")!.Origin);
        Assert.Equal((EntityPlacement.Cells, 1), (banner.Placement, banner.Cell.Y));
    }

    [Fact]
    public void Two_traps_that_slide_one_name_have_to_agree()
    {
        const string A = "slide x 3,1,3..3,2,4 by=4,0,0", Same = "slide x 3,1,3..3,2,3;3,1,4..3,2,4 by=4,0,0 speed=4", Other = "slide x 6,1,6 by=4,0,0";
        TrapDef Def(string name, string line) => TrapText.ReadTrap($"trap {name}\n{line}\nend", default);
        var sim = new Simulation(TrapTests.Room());
        sim.Traps.Add(Def("one", A));
        sim.Traps.Add(Def("two", Same));
        foreach (string line in new[] { Other, A + " side=e", A + " speed=1", A + " drops=true", "slide x 3,1,3..3,2,4 by=3,0,0", "slide y 1,1,1 by=1,0,0\nslide y 1,1,2 by=1,0,0" })
        {
            var e = Assert.Throws<ArgumentException>(() => sim.Traps.Add(Def("three", line)));
            Assert.Contains("trap 'three'", e.Message);
            if (line.Contains(" x ")) Assert.Contains("trap 'one'", e.Message);
        }
        Assert.Equal(2, sim.Traps.Count);

        string text = $"level 1\nsize 12 4 12\ntrap one\n  {A}\nend\ntrap two\n  {Other}\nend\n";
        var wrong = Assert.Throws<LevelFormatException>(() => LevelReader.Read(text, new LevelReadOptions { Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, TrapTests.Defs()) }));
        Assert.Equal(6, wrong.Line);
        Assert.Contains("trap 'two' and trap 'one'", wrong.Message);

        // A scenario's, against each other and against those there are.
        var scenario = Assert.Throws<Sim.Scenarios.ScenarioDataException>(() => new Sim.Scenarios.Scenario(sim).LoadJson(
            """{ "traps": [ { "name": "three", "do": ["slide x 6,1,6 by=4,0,0"] } ] }"""));
        Assert.Contains("trap 'three' and trap 'one'", scenario.Message);
        Assert.Equal(2, sim.Traps.Count);
    }

    /// <summary>A cabin of thin walls, 2 x 2 x 2, open to the west, that goes up from 4,1,4.</summary>
    private static Mover AddCabin(World w, Simulation sim)
    {
        ushort wood = w.Materials.Id("wood");
        var body = MoverBody.Cabin(new(2, 2, 2), wood, wood, new[] { new FaceRef(new(0, 0, 0), Axis.X), new FaceRef(new(0, 1, 0), Axis.X) });
        return sim.Movers.Add(new MoverSpec("cabin", body, new MoverPoint[] { new(new(4, 1, 4), "down"), new(new(4, 6, 4), "up") }) { Speed = 5000 })!;
    }

    private const string OfCabin = "slide wall 5,1,4..5,2,5 by=3,0,0 side=e";

    [Fact]
    public void A_wall_of_a_cabin_or_a_block_of_a_lift_is_not_slid_and_the_trap_refused()
    {
        var w = TrapTests.Room();
        var sim = new Simulation(w);
        var cabin = AddCabin(w, sim);
        sim.Movers.Add(new MoverSpec("block", new MoverBody(new[] { new MoverCell(default, w.Materials.Id("stone")) }), new MoverPoint[] { new(new(9, 1, 9), "a"), new(new(9, 3, 9), "b") }));
        var logic = new Sim.Scenarios.Scenario(sim);
        foreach (var (line, name) in new[] { (OfCabin, "cabin"), ("slide x 8,1,9..9,1,9 by=0,1,0", "block") })
        {
            var e = Assert.Throws<ArgumentException>(() => Add(sim, line));
            Assert.Contains("trap 't'", e.Message);
            Assert.Contains($"the mover '{name}'", e.Message);
            var scenario = Assert.Throws<Sim.Scenarios.ScenarioDataException>(() => logic.LoadJson($$"""{ "traps": [ { "name": "t", "do": ["{{line}}"] } ] }"""));
            Assert.Contains($"the mover '{name}'", scenario.Message);
        }
        Assert.Equal(0, sim.Traps.Count);

        // The blocks beside it, and the cells of its walls without a side, are not its own.
        Add(sim, "slide x 5,1,4..5,2,5 by=3,0,0");
        // With a trap that is there already nothing is wrong, wherever the cabin stands.
        sim.Movers.GoTo(cabin, "up");
        MoverTestWorld.Until(sim, () => cabin.InGrid && cabin.Origin.Y == 6);
        var trap = Add(sim, OfCabin, "trap u\n");
        sim.Movers.GoTo(cabin, "down");
        MoverTestWorld.Until(sim, () => cabin.InGrid && cabin.Origin.Y == 1);
        Assert.Same(trap, sim.Traps.Put(trap.Def));

        // It goes off while the cabin is there: that keeps its wall, and there is not one too many.
        int faces = Faces(w);
        sim.Traps.SetOff(trap);
        Run(sim, 5);
        Assert.Null(sim.Movers.Find("wall"));
        sim.Movers.GoTo(cabin, "up");
        MoverTestWorld.Until(sim, () => cabin.InGrid && cabin.Origin.Y == 6);
        Assert.Equal(faces, Faces(w));
        Assert.DoesNotContain(Enumerable.Range(0, cabin.Body.Faces.Count), cabin.FaceBroken);
    }

    private static int Faces(World w) => new Box3(new(0, 1, 0), new(Size - 1, 9, Size - 1)).Cells().Sum(c => new[] { Axis.X, Axis.Y, Axis.Z }.Count(a => w.GetFace(c, a) != MaterialTable.Air));

    [Fact]
    public void A_wall_of_a_level_that_takes_from_a_cabin_is_told_with_its_line()
    {
        var level = LevelReader.Read($"level 1\nsize 12 12 12\ntrap one\n  {OfCabin}\nend\n",
            new LevelReadOptions { Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, TrapTests.Defs()) });
        var sim = new Simulation(level.World);
        AddCabin(level.World, sim);
        var e = Assert.Throws<InvalidOperationException>(() => LevelTraps.Set(level, sim));
        Assert.Contains("trap 'one' (line 3)", e.Message);
        Assert.Contains("the mover 'cabin'", e.Message);
        Assert.Null(sim.TrapNamed("one"));
    }

    [Fact]
    public void A_wall_of_the_building_slides_away_from_a_cabin_that_stands_against_it()
    {
        var w = TrapTests.Room();
        foreach (var c in new Box3(new(6, 1, 4), new(6, 2, 5)).Cells()) w.SetFace(c, Axis.X, w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var cabin = AddCabin(w, sim);
        sim.Traps.SetOff(Add(sim, OfCabin + " speed=4"));
        Run(sim, 90);
        Assert.Equal(new Int3(8, 1, 4), sim.Movers.Find("wall")!.Origin);
        Assert.Equal(w.Materials.Id("stone"), w.GetFace(new(9, 1, 4), Axis.X));
        Assert.DoesNotContain(Enumerable.Range(0, cabin.Body.Faces.Count), cabin.FaceBroken);
    }

    [Theory]
    [InlineData("3,1,3..3,2,4", 1), InlineData("3,1,4..3,2,5", 2)]
    public void Of_two_names_for_the_same_cells_the_first_has_them(string cells, int movers)
    {
        var w = TrapTests.Room();
        w.SetSolidBox(new(3, 1, 3), new(3, 2, 5), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var x = Add(sim, "slide x 3,1,3..3,2,4 by=4,0,0 speed=4", "trap x\n");
        var y = Add(sim, $"slide y {cells} by=2,0,0 speed=4", "trap y\n");
        int blocks = Blocks();
        sim.Traps.SetOff(x);
        sim.Traps.SetOff(y);
        Run(sim, 2);
        var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), () => TrapTests.Room(1));
        Run(sim, 120);
        Run(other, 120);
        Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));
        Assert.Equal(movers, sim.Movers.All.Count());
        Assert.All(sim.Movers.All, m => Assert.DoesNotContain(Enumerable.Range(0, m.Body.Cells.Count), m.CellBroken));
        Assert.Equal((4, blocks), (sim.Movers.Find("x")!.Body.Cells.Count, Blocks()));

        int Blocks() => new Box3(new(0, 1, 0), new(Size - 1, 6, Size - 1)).Cells().Count(c => w.GetSolid(c) != MaterialTable.Air);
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
