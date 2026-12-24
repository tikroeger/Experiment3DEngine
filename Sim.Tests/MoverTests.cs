using Sim;
using Xunit;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

public class MoverTests
{
    [Fact]
    public void AtAStopTheBodyIsPartOfTheWorldAndOnTheWayItIsNot()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        ushort wood = w.Materials.Id("wood");
        Assert.True(lift.InGrid);
        Assert.Equal("down", lift.CurrentStop);
        Assert.Equal(wood, w.GetFace(new(7, 1, 6), Axis.Y));

        Assert.True(sim.Movers.GoTo(lift, "up"));
        Until(sim, () => !lift.InGrid);
        Assert.Equal(MaterialTable.Air, w.GetFace(new(7, 1, 6), Axis.Y));
        Assert.True(w.ClaimedByMover(new(6, 1, 5)));
        Until(sim, () => lift.InGrid);
        Assert.Equal("up", lift.CurrentStop);
        Assert.Equal(wood, w.GetFace(new(7, 6, 6), Axis.Y));
        Assert.Null(w.Claims);
    }

    [Fact]
    public void ItMovesExactlyAsFastAsItSays()
    {
        var (sim, lift) = Lift(with: s => s with { Speed = 1000, Points = new[] { s.Points[0] with { WaitTicks = 0 }, s.Points[1] } });
        sim.Movers.GoTo(lift, "up");
        for (int i = 1; i < 300; i++)
        {
            sim.Step();
            Assert.Equal((6 * Mover.UnitsPerCell, Mover.UnitsPerCell + i * 60_000L, 5 * Mover.UnitsPerCell), lift.Position);
        }
        sim.Step(); // five metres in five seconds
        Assert.True(lift.InGrid);
        Assert.Equal("up", lift.CurrentStop);
    }

    [Theory]
    [InlineData(1500, 1000)]
    [InlineData(20000, 300)]
    [InlineData(777, 100000)]
    [InlineData(1, 1)]
    public void ItSpeedsUpAndBrakesWithoutOvershooting(int speed, int acceleration)
    {
        var (sim, lift) = Lift(with: s => s with { Speed = speed, Acceleration = acceleration });
        sim.Movers.GoTo(lift, "up");
        long before = 0, last = lift.Position.Y;
        int budget = speed == 1 ? 2000 : 20000;
        for (int i = 0; i < budget && !(lift.InGrid && i > 100); i++)
        {
            sim.Step();
            long v = lift.Position.Y - last;
            last = lift.Position.Y;
            Assert.InRange(v, 0, speed * 60L);
            Assert.InRange(v - before, -2L * acceleration - 1, acceleration);
            before = v;
        }
        if (speed > 1) Assert.Equal("up", lift.CurrentStop);
    }

    [Fact]
    public void OneOrderLeadsUpWithTheLift()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        var log = new List<string>();
        sim.Movers.Happened += e => log.Add(e.Name);
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        Assert.NotNull(sim.Movers.TripOf(a));
        Until(sim, () => a.Cell == new Int3(12, 6, 5) && a.Path == null);
        Assert.Equal(new[] { "lift.rideron", "lift.departed", "lift.arrived", "lift.rideroff" }, log);
        Assert.Null(sim.Movers.TripOf(a));

        // And down again: the lift has to be called first if it is not there.
        sim.Movers.GoTo(lift, "down");
        Until(sim, () => lift.CurrentStop == "down");
        Assert.True(sim.OrderMove(a, new(1, 1, 5)));
        Until(sim, () => a.Cell == new Int3(1, 1, 5) && a.Path == null);
    }

    [Fact]
    public void NobodyWalksIntoAShaftWhosePlatformIsElsewhere()
    {
        // A hole in the upper floor, with the platform down below.
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 5, 0), new(20, 5, 20), stone);
        w.SetSolidBox(new(6, 5, 5), new(7, 5, 6), MaterialTable.Air);
        var sim = new Simulation(w);
        var lift = AddLift(sim, 6);
        var a = sim.Spawn("a", new(3, 6, 5));
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        int ticks = Until(sim, () => { Assert.False(sim.Falls.IsFalling(a)); return a.Cell == new Int3(12, 6, 5) && a.Path == null; });
        Assert.Equal("down", lift.CurrentStop); // walked round it
        Assert.False(sim.OrderMove(a, new(6, 6, 5)));
    }

    [Fact]
    public void AShortStairsBeatsTheLiftAndAFarOneDoesNot()
    {
        foreach (int stairs in new[] { 2, 40 })
        {
            var w = Floor(64);
            ushort stone = w.Materials.Id("stone");
            w.SetSolidBox(new(8, 5, 0), new(20, 5, 60), stone);
            // Slab and block steps up to the upper floor.
            for (int i = 0; i < 5; i++) w.SetSolidBox(new(7 - (4 - i), 1, stairs), new(7 - (4 - i), 1 + i, stairs), stone);
            var sim = new Simulation(w);
            AddLift(sim, 6);
            var a = sim.Spawn("a", new(1, 1, 5));
            bool byFoot = Nav.FindPath(w, a.Cell, new(12, 6, 5)) != null;
            Assert.True(sim.OrderMove(a, new(12, 6, 5)));
            if (stairs == 40 || !byFoot) Assert.NotNull(sim.Movers.TripOf(a));
            else Assert.Null(sim.Movers.TripOf(a));
        }
    }

    [Fact]
    public void AStageCarriesTwoAgentsAndAChestExactly()
    {
        var w = Floor();
        var sim = new Simulation(w);
        var stage = sim.Movers.Add(new MoverSpec("stage", MoverBody.Platform(4, 3, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(4, 1, 4), "a"), new(new(4, 4, 4)), new(new(12, 4, 4), "b") }) { Speed = 730 })!;
        var one = sim.Spawn("one", new(4, 1, 4));
        var two = sim.Spawn("two", new(6, 1, 5));
        var chest = w.Entities.Spawn("chest", new(5, 1, 6))!;
        sim.Movers.GoTo(stage, "b");
        Until(sim, () => !stage.InGrid);
        int seen = 0;
        while (!stage.InGrid)
        {
            Assert.Equal(new[] { one.Id, two.Id }, stage.Riders);
            Assert.Equal(new[] { chest.Id }, stage.CarriedEntities);
            Assert.Equal(stage.X + 0.5, one.X, 9);
            Assert.Equal(stage.Y, one.Y, 9);
            Assert.Equal(stage.X + 2.5, two.X, 9);
            Assert.Equal(stage.Z + 1.5, two.Z, 9);
            Assert.Equal(stage.X + 1, chest.Cell.X + sim.Movers.EntityOffset(chest).X, 9);
            Assert.Equal(stage.Y, chest.Cell.Y + sim.Movers.EntityOffset(chest).Y, 9);
            Assert.Contains(chest, w.Entities.At(chest.Cell));
            sim.Step();
            seen++;
        }
        Assert.InRange(seen, 850, 960); // 11 m at 0.73 m/s
        Assert.Equal(new Int3(12, 4, 4), one.Cell);
        Assert.Equal(new Int3(14, 4, 5), two.Cell);
        Assert.Equal(new Int3(13, 4, 6), chest.Cell);
        Assert.Equal((12.5, 4.0, 4.5), (one.X, one.Y, one.Z));
    }

    [Fact]
    public void ATrapdoorDropsWhoStandsOnIt()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 5, 0), new(20, 5, 20), stone);
        w.SetSolidBox(new(6, 5, 5), new(7, 5, 6), MaterialTable.Air);
        var sim = new Simulation(w);
        // The plate lies in the hole at the level of the feet.
        var trap = sim.Movers.Add(new MoverSpec("trap", MoverBody.Platform(2, 2, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(6, 6, 5), "shut"), new(new(8, 6, 5), "open") }) { Carries = false, Speed = 6000 })!;
        var a = sim.Spawn("a", new(6, 6, 5));
        var chest = w.Entities.Spawn("chest", new(7, 6, 6))!;
        var bystander = sim.Spawn("b", new(9, 6, 5));
        var landed = new List<Fall>();
        sim.Falls.Landed += landed.Add;
        Run(sim, 120);
        Assert.Empty(landed);
        sim.Movers.GoTo(trap, "open");
        Until(sim, () => landed.Count == 2);
        Assert.Equal("open", trap.CurrentStop);
        Assert.Equal(new Int3(6, 1, 5), a.Cell);
        Assert.Equal(new Int3(7, 1, 6), chest.Cell);
        Assert.All(landed, f => Assert.Equal(5000, f.Millimetres));
        Assert.Equal(new Int3(9, 6, 5), bystander.Cell);
        Assert.False(sim.Falls.IsFalling(a));
    }

    private static (Simulation Sim, Mover Bus) Street(int fill, Func<MoverSpec, MoverSpec> with, string material = "snow")
    {
        var w = Floor(40);
        for (int x = 14; x < 20; x++)
        for (int z = 8; z < 14; z++) w.SetFill(new(x, 1, z), w.Materials.Id(material), (byte)fill);
        var sim = new Simulation(w);
        ushort steel = w.Materials.Id("stone");
        var cells = from z in Enumerable.Range(0, 2) from x in Enumerable.Range(0, 5) select new MoverCell(new(x, 0, z), steel, CellShape.Slab);
        var front = from z in Enumerable.Range(0, 2) from y in Enumerable.Range(0, 2) from x in new[] { 0, 5 } select new MoverFace(new(x, y, z), Axis.X, steel);
        var bus = sim.Movers.Add(with(new MoverSpec("bus", new MoverBody(cells, front),
            new MoverPoint[] { new(new(1, 1, 10), "depot"), new(new(30, 1, 10), "end", 200) })
        { Schedule = MoverSchedule.BackAndForth, Speed = 5000, Acceleration = 2000 }))!;
        return (sim, bus);
    }

    [Fact]
    public void ABusWaitsAtItsStopAndPloughsThroughSnowWithoutLosingAny()
    {
        var (sim, bus) = Street(200, s => s with { FillLimit = 255, ShoveReach = 3 });
        var rider = sim.Spawn("r", new(3, 1, 10));
        int total = TotalFill(sim);
        for (int i = 0; i < 59; i++) sim.Step();
        Assert.True(bus.InGrid);
        while (bus.CurrentStop != "end")
        {
            sim.Step();
            Assert.Equal(total, TotalFill(sim));
            Assert.True(sim.Tick < 5000, $"stuck at {bus.Position}: {bus.BlockedBy}");
        }
        Assert.Equal(new Int3(32, 1, 10), rider.Cell);
        Assert.Equal(1.5, rider.Y);
        Assert.InRange(sim.World.GetFill(new(16, 1, 10)).Amt, 0, 60); // a little slides back into the track
        Until(sim, () => bus.CurrentStop == "depot");
        Assert.Equal(new Int3(3, 1, 10), rider.Cell);
        Assert.Equal(total, TotalFill(sim));
    }

    [Fact]
    public void ABusThatIsNoPloughStopsAtDeepSnowAndGoesOnWhenItIsCleared()
    {
        var (sim, bus) = Street(200, s => s with { FillLimit = 60 });
        var blocks = new List<MoverBlock>();
        sim.Movers.Blocked += (_, b) => blocks.Add(b);
        Run(sim, 900);
        Assert.Single(blocks);
        Assert.Equal(MoverObstacle.Fill, blocks[0].Kind);
        Assert.Equal(14, blocks[0].Cell.X);
        Assert.Equal(9 * Mover.UnitsPerCell, bus.Position.X);
        for (int x = 14; x < 20; x++)
        for (int z = 8; z < 14; z++) sim.World.SetFill(new(x, 1, z), MaterialTable.Air, 0);
        Until(sim, () => bus.CurrentStop == "end");
    }

    [Theory]
    [InlineData(MoverRule.Stop)]
    [InlineData(MoverRule.Push)]
    [InlineData(MoverRule.Crush)]
    [InlineData(MoverRule.PushOrCrush)]
    public void ABlockClosingACorridorOnSomebody(MoverRule rule)
    {
        // A dead end one cell wide along x, open at x = 3; the block comes in and stops one short of the end.
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(3, 1, 4), new(12, 3, 4), stone);
        w.SetSolidBox(new(3, 1, 6), new(12, 3, 6), stone);
        w.SetSolidBox(new(12, 1, 5), new(12, 3, 5), stone);
        var sim = new Simulation(w);
        var block = sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(1, 2, 1), stone),
            new MoverPoint[] { new(new(2, 1, 5), "out"), new(new(11, 1, 5), "in") }) { OnAgent = rule, Speed = 2000 })!;
        var a = sim.Spawn("a", new(7, 1, 5));
        int crushed = 0;
        var kinds = new List<MoverObstacle>();
        sim.Movers.Crushed += (_, b) => { crushed++; Assert.Equal(a.Id, b.AgentId); };
        sim.Movers.Blocked += (_, b) => kinds.Add(b.Kind);
        sim.Movers.GoTo(block, "in");
        for (int i = 0; i < 1000; i++)
        {
            sim.Step();
            Assert.False(w.IsFullSolid(a.Cell) || w.IsFullSolid(a.Cell + Int3.Up));
            if (!block.InGrid) Assert.True(Math.Abs(a.X - 0.5 - block.X) >= 1 - 1e-9, $"{a.X} in block at {block.X}");
        }
        Assert.Equal(new[] { MoverObstacle.Agent }, kinds);
        Assert.False(block.InGrid);
        int where = rule is MoverRule.Push or MoverRule.PushOrCrush ? 11 : 7;
        Assert.Equal(new Int3(where, 1, 5), a.Cell);
        if (rule is MoverRule.Crush or MoverRule.PushOrCrush) Assert.InRange(crushed, 8, 17);
        else Assert.Equal(0, crushed);
        // The game takes the victim away: the block goes on by itself.
        sim.Teleport(a, new(1, 1, 1));
        Until(sim, () => block.CurrentStop == "in");
        Assert.True(w.IsFullSolid(new(11, 2, 5)));
    }

    [Fact]
    public void AWallIsNotDrivenThrough()
    {
        var (sim, lift) = Lift();
        sim.World.SetSolid(new(7, 4, 6), sim.World.Materials.Id("stone"));
        sim.Movers.GoTo(lift, "up");
        Run(sim, 600);
        Assert.Equal(MoverObstacle.Solid, lift.BlockedBy!.Value.Kind);
        Assert.Equal(4 * Mover.UnitsPerCell, lift.Position.Y); // right under it
        Assert.True(sim.Movers.Reverse(lift));
        Until(sim, () => lift.CurrentStop == "down");
    }

    [Fact]
    public void ARiderIsNotPressedIntoTheCeiling()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(6, 1, 5));
        sim.World.SetSolidBox(new(6, 6, 5), new(7, 6, 6), sim.World.Materials.Id("stone"));
        sim.Movers.GoTo(lift, "up");
        Run(sim, 900);
        Assert.Equal(new Int3(6, 4, 5), a.Cell);
        Assert.True(lift.BlockedBy!.Value.Rider);
        Assert.Equal(a.Id, lift.BlockedBy!.Value.AgentId);
    }

    [Fact]
    public void ALeverInsideCallsTheLiftThroughItsVerb()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        w.SetFace(new(3, 1, 5), Axis.X, w.Materials.Id("brick"));
        w.SetFace(new(3, 2, 5), Axis.X, w.Materials.Id("brick"));
        var lever = w.Entities.SpawnOnFace("lever", new(3, 2, 5), Axis.X)!;
        lever.Set("mover", "lift");
        lever.Set("stop", "up");
        var a = sim.Spawn("a", new(4, 1, 8));
        Assert.True(sim.OrderInteract(a, lever, MoverSim.CallVerb));
        Until(sim, () => lift.CurrentStop == "up");
        Assert.True(sim.Movers.Command("lift", "goto", "down"));
        Until(sim, () => lift.CurrentStop == "down");
        Assert.False(sim.Movers.Command("lift", "goto", "nowhere"));
        Assert.False(sim.Movers.Command("nothing", "start"));
    }

    [Fact]
    public void InTurnModeItMovesOnlyWhileTimePasses()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        sim.Movers.GoTo(lift, "up");
        Run(sim, 600);
        Assert.Equal(0, sim.Time);
        Assert.True(lift.InGrid);
        Assert.True(sim.OrderMove(a, new(1, 1, 5)));
        long time = sim.Time;
        Run(sim, 600);
        Assert.False(sim.ActionInProgress);
        Assert.True(sim.Time > time);
        long moved = sim.Time - lift.Points[0].WaitTicks;
        Assert.Equal(Mover.UnitsPerCell + Math.Max(0, moved) * 90_000L, lift.Position.Y);
    }

    [Fact]
    public void SnowOnTheDeckRidesAlong()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        ushort snow = w.Materials.Id("snow");
        w.SetFill(new(6, 1, 5), snow, 120);
        w.SetFill(new(7, 1, 6), snow, 90);
        int total = TotalFill(sim);
        sim.Movers.GoTo(lift, "up");
        while (lift.CurrentStop != "up") { sim.Step(); Assert.Equal(total, TotalFill(sim)); }
        Assert.True(w.GetFill(new(6, 6, 5)).Amt + w.GetFill(new(7, 6, 6)).Amt + w.GetFill(new(6, 6, 6)).Amt + w.GetFill(new(7, 6, 5)).Amt > 150);
    }
}
