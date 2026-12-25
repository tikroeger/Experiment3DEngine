using Sim;
using Xunit;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>What movers do about the things in their way and on them, case by case.</summary>
public class MoverRuleTests
{
    private static Mover Slider(Simulation sim, MoverRule onEntity, MoverRule onAgent = MoverRule.Stop, int to = 15) =>
        sim.Movers.Add(new MoverSpec("slider", MoverBody.Block(new(1, 2, 2), sim.World.Materials.Id("stone")),
            new MoverPoint[] { new(new(2, 1, 5), "a", 0), new(new(to, 1, 5), "b", 0) }) { OnEntity = onEntity, OnAgent = onAgent, Speed = 3000 })!;

    [Fact]
    public void ARowOfCratesIsPushedAlongUntilTheWall()
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        w.SetSolidBox(new(14, 1, 5), new(14, 2, 6), w.Materials.Id("stone"));
        var one = w.Entities.Spawn("crate", new(5, 1, 5))!;
        var two = w.Entities.Spawn("crate", new(6, 1, 5))!;
        var beside = w.Entities.Spawn("crate", new(6, 1, 7))!;
        var slider = Slider(sim, MoverRule.Push);
        sim.Movers.GoTo(slider, "b");
        Run(sim, 600);
        Assert.Equal(new Int3(13, 1, 5), two.Cell);
        Assert.Equal(new Int3(12, 1, 5), one.Cell);
        Assert.Equal(new Int3(6, 1, 7), beside.Cell);
        Assert.Equal(11 * Mover.UnitsPerCell, slider.Position.X);
        Assert.Equal(MoverObstacle.Entity, slider.BlockedBy!.Value.Kind);
        Assert.Empty(slider.CarriedEntities);
    }

    [Fact]
    public void ACratePushedAgainstSomebodyPushesThemToo()
    {
        var sim = new Simulation(Floor());
        var crate = sim.World.Entities.Spawn("crate", new(5, 1, 5))!;
        var a = sim.Spawn("a", new(8, 1, 5));
        var slider = Slider(sim, MoverRule.Push, MoverRule.Push);
        sim.Movers.GoTo(slider, "b");
        Until(sim, () => slider.CurrentStop == "b");
        Assert.Equal(new Int3(16, 1, 5), crate.Cell);
        Assert.Equal(new Int3(17, 1, 5), a.Cell);
        Assert.Equal((17.5, 5.5), (a.X, a.Z));
    }

    [Fact]
    public void WhoWalksInFrontOfAPushingBlockIsPushedAndCanWalkOnAfterwards()
    {
        var sim = new Simulation(Floor());
        var a = sim.Spawn("a", new(9, 1, 1));
        var slider = Slider(sim, MoverRule.Stop, MoverRule.Push);
        sim.Movers.GoTo(slider, "b");
        for (int i = 0; i < 400; i++)
        {
            if (a.Path == null) sim.OrderMove(a, new(9, 1, a.Cell.Z > 5 ? 1 : 10));
            sim.Step();
            Assert.False(sim.World.IsFullSolid(a.Cell));
            if (!slider.InGrid && a.Cell.Z is 5 or 6) Assert.True(Math.Abs(a.X - 0.5 - slider.X) > 0.8 || a.Z < 4.9 || a.Z > 7.1, $"{a.X} {a.Z} at {slider.X}");
        }
        Assert.Equal("b", slider.CurrentStop);
        Assert.True(sim.OrderMove(a, new(1, 1, 1)));
    }

    [Fact]
    public void APlatformComingDownStopsAboveAHeadOrPressesOnIt()
    {
        foreach (var rule in new[] { MoverRule.Stop, MoverRule.Crush, MoverRule.Push })
        {
            var (sim, lift) = Lift(with: s => s with { OnAgent = rule, Start = 1 });
            var a = sim.Spawn("a", new(6, 1, 5));
            int crushed = 0;
            sim.Movers.Crushed += (_, _) => crushed++;
            sim.Movers.GoTo(lift, "down");
            Run(sim, 700);
            if (rule == MoverRule.Push)
            {
                Assert.Equal("down", lift.CurrentStop); // it stepped aside
                Assert.False(a.Cell.X is 6 or 7 && a.Cell.Z is 5 or 6);
                continue;
            }
            Assert.Equal(new Int3(6, 1, 5), a.Cell);
            Assert.Equal(3 * Mover.UnitsPerCell, lift.Position.Y);
            Assert.Equal(rule == MoverRule.Crush, crushed > 3);
        }
    }

    [Fact]
    public void ItWaitsForWhoIsWalkingOnAndCarriesOffWhoTakesTooLong()
    {
        // Somebody walks across the platform without end: after the hold time it goes all the same.
        var (sim, lift) = Lift(with: s => s with { MaxHoldTicks = 100, Rideable = false });
        var a = sim.Spawn("a", new(5, 1, 5));
        a.Speed = 0.2f;
        Assert.True(sim.OrderMove(a, new(5, 1, 9)));
        Assert.True(sim.OrderMove(a, new(8, 1, 5)));
        Until(sim, () => sim.Movers.MoverUnder(a) == lift);
        sim.Movers.GoTo(lift, "up");
        int held = Until(sim, () => !lift.InGrid);
        Assert.InRange(held, 100, 500);
        Assert.Equal(new[] { a.Id }, lift.Riders);
        Until(sim, () => lift.CurrentStop == "up");
        Assert.Equal(6, a.Cell.Y);
    }

    [Fact]
    public void ACabinWithADoorIsEnteredThroughTheOpeningOnly()
    {
        var w = Floor();
        ushort wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(9, 5, 0), new(20, 5, 20), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        // 2 x 2 inside, open to the west and to the east side at z = 0.
        var openings = new[] { new FaceRef(new(0, 0, 0), Axis.X), new FaceRef(new(0, 1, 0), Axis.X), new FaceRef(new(2, 0, 0), Axis.X), new FaceRef(new(2, 1, 0), Axis.X) };
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Cabin(new(2, 3, 2), wood, brick, openings),
            new MoverPoint[] { new(new(7, 1, 5), "down"), new(new(7, 6, 5), "up") }))!;
        Assert.True(w.WallBetween(new(6, 1, 6), new(7, 1, 6)));
        Assert.False(w.WallBetween(new(6, 1, 5), new(7, 1, 5)));
        var a = sim.Spawn("a", new(1, 1, 9));
        Assert.True(sim.OrderMove(a, new(14, 6, 9)));
        bool rode = false;
        Until(sim, () =>
        {
            if (!lift.InGrid && lift.Riders.Contains(a.Id))
            {
                rode = true;
                // The walls of the cabin on the way stop the eye.
                Assert.True(w.Entities.BlocksFaceSight(lift.Origin + new Int3(0, 0, 1), Axis.X));
            }
            return a.Cell == new Int3(14, 6, 9);
        });
        Assert.True(rode);
    }

    [Fact]
    public void ADoorFixedToTheCabinRidesWithIt()
    {
        var w = Floor();
        ushort wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick");
        var sim = new Simulation(w);
        var openings = new[] { new FaceRef(new(0, 0, 0), Axis.X), new FaceRef(new(0, 1, 0), Axis.X) };
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Cabin(new(2, 3, 2), wood, brick, openings),
            new MoverPoint[] { new(new(7, 1, 5), "down"), new(new(7, 6, 5), "up") }))!;
        var door = w.Entities.SpawnOnFace("door", new(7, 1, 5), Axis.X)!;
        Assert.True(sim.Movers.Attach(lift, door));
        Assert.False(sim.Movers.Attach(lift, door));
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.CurrentStop == "up");
        Assert.Equal(new Int3(7, 6, 5), door.Cell);
        Assert.Contains(door, w.Entities.OnFace(new(7, 7, 5), Axis.X));
        Assert.Empty(w.Entities.OnFace(new(7, 1, 5), Axis.X));
    }

    [Fact]
    public void ANotchedBodyKeepsWhatIsBrokenOutOfItBroken()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        w.SetFace(new(7, 1, 6), Axis.Y, MaterialTable.Air);
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.CurrentStop == "up");
        Assert.Equal(MaterialTable.Air, w.GetFace(new(7, 6, 6), Axis.Y));
        Assert.NotEqual(MaterialTable.Air, w.GetFace(new(6, 6, 6), Axis.Y));
        Assert.Equal(1, Enumerable.Range(0, 4).Count(lift.FaceBroken));
        // All of it gone: it is nothing any more and goes nowhere.
        foreach (var k in new Int3[] { new(6, 6, 5), new(7, 6, 5), new(6, 6, 6) }) w.SetFace(k, Axis.Y, MaterialTable.Air);
        sim.Movers.GoTo(lift, "down");
        Run(sim, 300);
        Assert.Equal("up", lift.CurrentStop);
    }

    [Fact]
    public void TwoMoversDoNotGoThroughEachOther()
    {
        var sim = new Simulation(Floor());
        ushort stone = sim.World.Materials.Id("stone");
        Mover Block(string name, int from, int to) => sim.Movers.Add(new MoverSpec(name, MoverBody.Block(new(2, 1, 1), stone),
            new MoverPoint[] { new(new(from, 1, 5), "a", 0), new(new(to, 1, 5), "b", 0) }))!;
        var left = Block("left", 1, 12);
        var right = Block("right", 15, 3);
        sim.Movers.GoTo(left, "b");
        sim.Movers.GoTo(right, "b");
        for (int i = 0; i < 900; i++)
        {
            sim.Step();
            Assert.True(right.X - left.X >= 2 - 1e-9);
        }
        Assert.Equal(MoverObstacle.Mover, left.BlockedBy!.Value.Kind);
        sim.Movers.Reverse(right);
        Until(sim, () => right.CurrentStop == "a" && left.CurrentStop == "b");
    }

    [Fact]
    public void AStoppedMoverHoldsItsRidersInTheAirAndRemovingItDropsThem()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(6, 1, 5));
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.Y > 4.2);
        Assert.True(sim.Movers.Stop(lift));
        double y = a.Y;
        Run(sim, 200);
        Assert.Equal(y, a.Y);
        Assert.True(sim.OrderMove(a, new(1, 1, 1))); // goes there once it has got off
        Assert.Equal(TripStage.Riding, sim.Movers.TripOf(a)!.Value.Stage);
        var off = new List<Agent>();
        sim.Movers.RiderOff += (_, x) => off.Add(x);
        Fall? landed = null;
        sim.Falls.Landed += f => landed = f;
        Assert.True(sim.Movers.Remove(lift));
        Assert.False(sim.Movers.Remove(lift));
        Assert.Equal(new[] { a }, off);
        Until(sim, () => landed != null);
        Assert.Equal((int)Math.Round((y - 1) * 1000), landed!.Value.Millimetres);
        Assert.Equal(new Int3(6, 1, 5), a.Cell);
    }

    [Fact]
    public void TheEmptyPlatformCanBeOrderedFromTheUpperFloorWhileItIsBelow()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(10, 6, 5));
        Assert.True(sim.OrderMove(a, new(1, 1, 5)));
        var info = sim.Movers.TripOf(a)!.Value;
        Assert.Equal(("up", "down"), (info.From, info.To));
        Until(sim, () => a.Cell == new Int3(1, 1, 5) && a.Path == null);
    }

    [Fact]
    public void TwoLiftsInARowAreOneOrder()
    {
        var w = Floor(30);
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(8, 5, 0), new(14, 5, 20), stone);
        w.SetSolidBox(new(17, 10, 0), new(24, 10, 20), stone);
        var sim = new Simulation(w);
        sim.Movers.Add(new MoverSpec("one", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(6, 1, 5), "a"), new(new(6, 6, 5), "b") }));
        sim.Movers.Add(new MoverSpec("two", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(15, 6, 9), "a"), new(new(15, 11, 9), "b") }));
        var a = sim.Spawn("a", new(1, 1, 5));
        Assert.True(sim.OrderMove(a, new(22, 11, 3)));
        Until(sim, () => a.Cell == new Int3(22, 11, 3) && a.Path == null);
        Assert.Null(sim.Movers.TripOf(a));
        // Out of reach stays out of reach, and says so.
        w.SetSolidBox(new(27, 14, 5), new(28, 14, 6), stone);
        Assert.False(sim.OrderMove(a, new(27, 15, 5)));
    }

    [Fact]
    public void ATripEndsWithAnotherOrderAndWithStop()
    {
        var (sim, _) = Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        sim.OrderMove(a, new(12, 6, 5));
        sim.Stop(a);
        Assert.Null(sim.Movers.TripOf(a));
        sim.OrderMove(a, new(12, 6, 5));
        Assert.True(sim.OrderMove(a, new(2, 1, 9)));
        Assert.Null(sim.Movers.TripOf(a));
        Until(sim, () => a.Cell == new Int3(2, 1, 9) && a.Path == null);
        Run(sim, 300);
        Assert.Equal(new Int3(2, 1, 9), a.Cell);
    }

    [Fact]
    public void ManyPeopleShareASmallLift()
    {
        var (sim, _) = Lift();
        var all = Enumerable.Range(0, 7).Select(i => sim.Spawn("p" + i, new(1 + i % 3, 1, 3 + i))).ToList();
        for (int i = 0; i < all.Count; i++) Assert.True(sim.OrderMove(all[i], new(12 + i, 6, 5)));
        Until(sim, () => all.TrueForAll(a => a.Cell.Y == 6 && a.Path == null && sim.Movers.TripOf(a) == null), 12000);
        for (int i = 0; i < all.Count; i++) Assert.Equal(new Int3(12 + i, 6, 5), all[i].Cell);
    }

    [Fact]
    public void ABadSpecIsRefusedAndAFullPlaceGivesNull()
    {
        var sim = new Simulation(Floor());
        ushort wood = sim.World.Materials.Id("wood"), snow = sim.World.Materials.Id("snow");
        var ok = new MoverSpec("m", MoverBody.Platform(1, 1, wood), new MoverPoint[] { new(new(1, 1, 1), "a"), new(new(5, 1, 1), "b") });
        foreach (var bad in new Func<MoverSpec, MoverSpec>[]
        {
            s => s with { Speed = 0 }, s => s with { Speed = 20001 }, s => s with { Acceleration = -1 }, s => s with { Start = 2 },
            s => s with { FillLimit = 256 }, s => s with { ShoveReach = 0 }, s => s with { MaxHoldTicks = -1 }, s => s with { Name = "" },
            s => s with { OnAgent = (MoverRule)9 }, s => s with { Schedule = (MoverSchedule)3 }, s => s with { Body = MoverBody.Platform(1, 1, snow) },
            s => s with { Points = new MoverPoint[] { new(new(1, 1, 1), "a") } },
            s => s with { Points = new MoverPoint[] { new(new(1, 1, 1), "a"), new(new(2, 2, 1), "b") } },
            s => s with { Points = new MoverPoint[] { new(new(1, 1, 1), "a"), new(new(2, 1, 1), "a") } },
            s => s with { Points = new MoverPoint[] { new(new(1, 1, 1), "a"), new(new(2, 1, 1)) } },
        })
            Assert.ThrowsAny<ArgumentException>(() => sim.Movers.Add(bad(ok)));
        Assert.Equal(0, sim.Movers.Count);
        sim.World.SetSolid(new(3, 1, 3), wood);
        Assert.Null(sim.Movers.Add(ok with { Body = MoverBody.Block(new(3, 1, 3), wood) }));
        Assert.NotNull(sim.Movers.Add(ok));
        Assert.Throws<ArgumentException>(() => sim.Movers.Add(ok));
    }

    [Fact]
    public void ReversingTwiceInTheMiddleOfACellPutsNobodyInsideWhatPushesThem()
    {
        var sim = new Simulation(Floor());
        ushort stone = sim.World.Materials.Id("stone");
        var block = sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(1, 2, 2), stone),
            new MoverPoint[] { new(new(2, 1, 5), "a", 0), new(new(15, 1, 5), "b", 0) }) { OnAgent = MoverRule.Push, OnEntity = MoverRule.Push, Speed = 1000, Acceleration = 0 })!;
        var a = sim.Spawn("a", new(5, 1, 5));
        var crate = sim.World.Entities.Spawn("crate", new(5, 1, 6))!;
        sim.Movers.GoTo(block, "b");
        foreach (double at in new[] { 5.2, 6.7 }) // before and after the middle, where what is pushed changes cells
        {
            Until(sim, () => block.X > at);
            sim.Movers.Reverse(block);
            Run(sim, 3);
            sim.Movers.Reverse(block);
            for (int i = 0; i < 90; i++)
            {
                sim.Step();
                Assert.True(a.X - 0.2 >= block.X + 1, $"the agent at {a.X} is in the block at {block.X}");
                Assert.True(crate.Cell.X + sim.Movers.EntityOffset(crate).X >= block.X + 1 - 1e-9, $"the crate at {crate.Cell.X} is in the block at {block.X}");
            }
            sim.Movers.GoTo(block, "b");
        }
        Until(sim, () => block.CurrentStop == "b");
        Assert.Equal(new Int3(16, 1, 5), a.Cell);
        Assert.Equal(new Int3(16, 1, 6), crate.Cell);
    }

    [Fact]
    public void ReversingExactlyHalfWayBetweenTwoCellsKeepsWhatRides()
    {
        var (sim, lift) = Lift(with: s => s with { Speed = 3000, Acceleration = 0 });
        var a = sim.Spawn("a", new(6, 1, 5));
        var chest = sim.World.Entities.Spawn("crate", new(7, 1, 6))!;
        int off = 0;
        sim.Movers.RiderOff += (_, _) => off++;
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => !lift.InGrid && lift.Position.Y % Mover.UnitsPerCell == Mover.UnitsPerCell / 2);
        for (int i = 0; i < 2; i++)
        {
            Assert.True(sim.Movers.Reverse(lift));
            Assert.Equal(new[] { a.Id }, lift.Riders);
            Assert.Equal(lift.Origin.Y, a.Cell.Y);
            Assert.Equal(lift.Origin.Y, chest.Cell.Y);
        }
        sim.Movers.Reverse(lift);
        Until(sim, () => lift.CurrentStop == "down");
        Assert.Equal(new Int3(6, 1, 5), a.Cell);
        Assert.Equal(new Int3(7, 1, 6), chest.Cell);
        Assert.Equal(0, off);
        Assert.False(sim.Falls.IsFalling(a));
    }

    /// <summary>A lift that snow or sand holds up is not taken out of the grid at every try: hits on it add up as at rest, and nobody hears of the tries.</summary>
    [Theory]
    [InlineData("sand", 40)] // more than it may push
    [InlineData("snow", 40)]
    [InlineData("sand", 255)] // it may, but there is no room for it
    public void ALiftHeldUpByFillKeepsItsDamageAndIsQuiet(string fill, int limit)
    {
        (Simulation, Mover) Cabin(bool buried)
        {
            var sim = new Simulation(Floor());
            var w = sim.World;
            var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Cabin(new(2, 2, 2), w.Materials.Id("wood"), w.Materials.Id("stone")),
                new MoverPoint[] { new(new(4, 1, 4), "a"), new(new(10, 1, 4), "b") }) { FillLimit = limit })!;
            for (int y = 1; buried && y < 6; y++)
                Basin(w, y, c => { if (y > 2 || c.X is < 4 or > 5 || c.Z is < 4 or > 5) w.SetFill(c, w.Materials.Id(fill), 255); });
            Run(sim, 200);
            return (sim, m);
        }
        int HitsToBreak(Simulation sim)
        {
            var wall = Piece.Face(new(4, 1, 4), Axis.X);
            for (int hits = 1; hits < 200; hits++)
            {
                sim.Structure.Damage(wall, 5, DamageKind.Blunt);
                if (sim.World.GetFace(wall.Cell, Axis.X) == MaterialTable.Air) return hits;
                Run(sim, 40);
            }
            return -1;
        }

        int need = HitsToBreak(Cabin(false).Item1);
        Assert.InRange(need, 2, 100);

        var (held, lift) = Cabin(true);
        held.Movers.GoTo(lift, "b");
        Run(held, 60);
        Assert.Equal(MoverObstacle.Fill, lift.BlockedBy?.Kind);
        int told = 0;
        held.World.Changed += _ => told++;
        held.World.Entities.BlockingChanged += _ => told++;
        Run(held, 600);
        Assert.True(lift.InGrid);
        Assert.Equal(0, told);
        Assert.Equal(need, HitsToBreak(held));
    }

    /// <summary>A stone wall around x 1..16, z 1..9, so that nothing runs out over the edge of the world.</summary>
    private static void Basin(World w, int y, Action<Int3> inside)
    {
        for (int x = 0; x <= 17; x++)
        for (int z = 0; z <= 10; z++)
            if (x is 0 or 17 || z is 0 or 10) w.SetSolid(new(x, y, z), w.Materials.Id("stone"));
            else inside(new(x, y, z));
    }

    /// <summary>The same for one that is held up between two stops.</summary>
    [Fact]
    public void ABodyHeldUpByFillOnItsWayIsQuietToo()
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Block(new(1, 2, 2), w.Materials.Id("stone")),
            new MoverPoint[] { new(new(4, 1, 4), "a"), new(new(14, 1, 4), "b") }) { FillLimit = 40 })!;
        Basin(w, 1, _ => { });
        sim.Movers.GoTo(m, "b");
        Until(sim, () => m.X > 5.5);
        Basin(w, 1, c => { if (c.X >= 8) w.SetFill(c, w.Materials.Id("sand"), 250); });
        Until(sim, () => m.BlockedBy?.Kind == MoverObstacle.Fill);
        Run(sim, 200);
        int told = 0;
        w.Changed += _ => told++;
        w.Entities.BlockingChanged += _ => told++;
        Run(sim, 600);
        Assert.False(m.InGrid);
        Assert.Equal(0, told);
        Assert.True(w.ClaimedByMover(m.Origin));
        Assert.Equal(Save(sim), Save(Load(Save(sim))));
        Basin(w, 1, c => w.SetFill(c, MaterialTable.Air, 0));
        Until(sim, () => m.CurrentStop == "b");
    }

    [Theory]
    [InlineData("nothing", true)]
    [InlineData("an agent", false)]
    [InlineData("a crate", false)]
    public void OnlyAnEmptyPlatformSlidesUnderABlockInItsWay(string load, bool slides)
    {
        var w = Floor();
        w.SetSolid(new(8, 1, 4), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(1, 1, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(2, 1, 4), "a"), new(new(12, 1, 4), "b") }))!;
        var a = load == "an agent" ? sim.Spawn("a", new(2, 1, 4)) : null;
        var crate = load == "a crate" ? w.Entities.Spawn("crate", new(2, 1, 4)) : null;
        sim.Step();
        sim.Movers.GoTo(m, "b");
        Until(sim, () => m.CurrentStop == "b" || m.BlockedBy != null);
        Assert.Equal(slides ? 12 : 7, m.X);
        if (a != null) Assert.Equal(new Int3(7, 1, 4), a.Cell);
        if (crate != null) Assert.Equal(new Int3(7, 1, 4), crate.Cell);
        Assert.True(w.IsFullSolid(new(8, 1, 4)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMoverOfHalfBlocksLeavesNobodyWithTheirFeetInIt(bool carries)
    {
        int stepping = 0;
        for (int phase = 0; phase < 40; phase += 3)
        {
            var sim = new Simulation(Floor());
            ushort wood = sim.World.Materials.Id("wood");
            var body = new MoverBody(from z in Enumerable.Range(0, 2) from x in Enumerable.Range(0, 3) select new MoverCell(new(x, 0, z), wood, CellShape.Slab));
            var m = sim.Movers.Add(new MoverSpec("m", body, new MoverPoint[] { new(new(8, 1, 5), "a"), new(new(16, 1, 5), "b") }) { Carries = carries, OnAgent = MoverRule.Push, Speed = 1500 })!;
            var a = sim.Spawn("a", new(6, 1, 5));
            Assert.True(sim.OrderMove(a, new(9, 1, 5)));
            Until(sim, () => a.X > 7.2);
            Run(sim, phase);
            sim.Movers.GoTo(m, "b");
            for (int k = 0; k < 600 && !(m.InGrid && m.CurrentStop == "b"); k++)
            {
                bool walking = a.Path != null;
                sim.Step();
                if (walking && a.Path != null) stepping++;
                if (walking) Assert.True(m.InGrid || a.Path == null, $"left at phase {phase} while they were stepping");
            }
            Assert.Equal("b", m.CurrentStop);
        }
        Assert.True(stepping > 0);
    }

    /// <summary>People who walk to and fro over the place of a mover at (8, 1, 8) that is to go to z = 14; whoever arrives or is stopped goes back at once.</summary>
    private static (Simulation Sim, Mover Mover, Action<Simulation> Orders) Crowd(string body, int people, int seed, bool carries = true)
    {
        var random = new Random(seed);
        var sim = new Simulation(Floor()) { AllySpacing = false };
        ushort wood = sim.World.Materials.Id("wood");
        var shape = body switch
        {
            "wall" => new MoverBody(Array.Empty<MoverCell>(), new[] { new MoverFace(new(0, 0, 0), Axis.X, wood), new MoverFace(new(0, 1, 0), Axis.X, wood) }),
            "block" => MoverBody.Block(new(1, 2, 2), wood),
            _ => MoverBody.Platform(2, 2, wood),
        };
        var mover = sim.Movers.Add(new MoverSpec("m", shape, new MoverPoint[] { new(new(8, 1, 8), "a"), new(new(8, 1, 14), "b") })
            { OnAgent = MoverRule.Push, MaxHoldTicks = 0, Carries = carries })!;
        var ends = new List<(Int3 There, Int3 Here)>();
        for (int i = 0; i < people; i++)
        {
            var (left, right) = (new Int3(random.Next(2, 7), 1, 8 + random.Next(3)), new Int3(random.Next(10, 15), 1, 8 + random.Next(3)));
            ends.Add(random.Next(2) == 0 ? (left, right) : (right, left));
            sim.Spawn($"a{i}", ends[i].Here).Speed = 2 + random.Next(30) / 10f;
        }
        var back = new bool[people];
        return (sim, mover, s =>
        {
            for (int i = 0; i < people; i++)
            {
                if (s.Agents[i].Moving) continue;
                s.OrderMove(s.Agents[i], back[i] ? ends[i].Here : ends[i].There);
                back[i] = !back[i];
            }
        });
    }

    [Theory]
    [InlineData("wall")]
    [InlineData("block")]
    [InlineData("platform")]
    public void AMoverGetsAwayFromACrowdThatKeepsComing(string body)
    {
        for (int seed = 0; seed < 3; seed++)
        {
            var (sim, mover, orders) = Crowd(body, 16, seed);
            void Go(int ticks, Func<bool>? until = null)
            {
                for (int i = 0; i < ticks && until?.Invoke() != true; i++)
                {
                    orders(sim);
                    sim.Step();
                }
            }
            Go(100);
            sim.Movers.GoTo(mover, "b");
            Go(200, () => !mover.InGrid);
            Assert.False(mover.InGrid, $"{body} {seed}: still at its stop");
            Go(600, () => mover.CurrentStop == "b");
            Assert.True(mover.CurrentStop == "b", $"{body} {seed}: only at {mover.Position}");
            // Nobody has been left waiting.
            Go(5);
            Assert.DoesNotContain(sim.Agents, a => a.Waiting);
        }
    }

    [Theory]
    [InlineData("wall", MoverRule.PushOrCrush, 6)]
    [InlineData("wall", MoverRule.Push, 6)]
    [InlineData("platform's edge", MoverRule.PushOrCrush, 6)]
    [InlineData("trapdoor of half blocks", MoverRule.PushOrCrush, 10)]
    public void AMoverGetsPastPeopleWhoAreToldToWalkOnInEveryTick(string body, MoverRule rule, int seconds)
    {
        // They walk along in front of it, or on it, and whoever is stopped has a new order before the mover looks again.
        foreach (int people in new[] { 1, 6, 14 })
            foreach (bool all in new[] { false, true }) // only those who stand, or everybody
            {
                var sim = new Simulation(Floor()) { AllySpacing = false };
                ushort stone = sim.World.Materials.Id("stone");
                bool trap = body == "trapdoor of half blocks";
                var shape = body == "wall" ? MoverBody.Block(new(1, 2, 4), stone) : !trap ? MoverBody.Platform(1, 4, stone)
                    : new MoverBody(from x in Enumerable.Range(0, 3) from z in Enumerable.Range(0, 4) select new MoverCell(new(x, 0, z), stone, CellShape.Slab));
                int at = trap ? 8 : 7;
                var mover = sim.Movers.Add(new MoverSpec("m", shape, new MoverPoint[] { new(new(at, 1, 2), "a"), new(new(trap ? 14 : 11, 1, 2), "b") })
                    { Speed = 1000, MaxHoldTicks = trap ? 60 : 0, Rideable = false, OnAgent = rule, Carries = !trap })!;
                for (int i = 0; i < people; i++) sim.Spawn($"p{i}", new(8, 1, 1 + i % 6));
                var back = new bool[people];
                void Orders()
                {
                    for (int i = 0; i < people; i++)
                    {
                        var a = sim.Agents[i];
                        if (a.Moving && !all) continue;
                        var to = new Int3(8 + i % 3, 1, back[i] ? 1 : 7);
                        sim.OrderMove(a, to);
                        if (!a.Moving || a.Cell == to || !all) back[i] = !back[i];
                    }
                }
                for (int i = 0; i < 60; i++) { Orders(); sim.Step(); }
                sim.Movers.GoTo(mover, "b");
                for (int i = 0; i < seconds * 60 && mover.CurrentStop != "b"; i++) { Orders(); sim.Step(); }
                Assert.True(mover.CurrentStop == "b", $"{people} people, {(all ? "all" : "those who stand")}: only at {mover.Position}");
            }
    }

    private static MoverBody Slabs(ushort material, int x, int z) =>
        new(from i in Enumerable.Range(0, x) from k in Enumerable.Range(0, z) select new MoverCell(new(i, 0, k), material, CellShape.Slab));

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void PeopleWhoPaceOnTheDeckDoNotKeepAMoverFromLeaving(bool slabs, bool carries)
    {
        // Their steps overlap, and each has a new order as soon as it stands.
        foreach (int people in new[] { 2, 3 })
        {
            var sim = new Simulation(Floor()) { AllySpacing = false };
            ushort wood = sim.World.Materials.Id("wood");
            var mover = sim.Movers.Add(new MoverSpec("m", slabs ? Slabs(wood, 3, 3) : MoverBody.Platform(3, 3, wood), new MoverPoint[] { new(new(8, 1, 8), "a"), new(new(13, 1, 8), "b") })
                { Carries = carries, MaxHoldTicks = 0, OnAgent = MoverRule.Push })!;
            for (int i = 0; i < people; i++) sim.Spawn($"p{i}", new(8, 1, 8 + i));
            void Orders()
            {
                foreach (var a in sim.Agents)
                    if (!a.Moving && sim.Tick >= a.Id * 10) sim.OrderMove(a, a.Cell with { X = a.Cell.X == 8 ? 9 : 8 });
            }
            for (int i = 0; i < 50; i++) { Orders(); sim.Step(); }
            sim.Movers.GoTo(mover, "b");
            Assert.InRange(Until(sim, () => { Orders(); return !mover.InGrid; }, 60), 0, 59);
        }
    }

    [Fact]
    public void NobodyKeepsAMoverWaitingForLongerThanAStepWhateverTheyAreTold()
    {
        // All kinds of bodies and of people with orders in every tick. Once a mover insists, it has to get its
        // way within the time to leave and one step, a diagonal one at the lowest speed here. (What is before the
        // crates it pushes it only sees when its deck is clear: a second step.)
        const double slowest = 2.5;
        int step = (int)Math.Ceiling(Math.Sqrt(2) / slowest * 60) + 1, insisted = 0;
        foreach (int seed in Enumerable.Range(0, 80).Append(2125))
        {
            var random = new Random(seed);
            var sim = new Simulation(Floor()) { AllySpacing = random.Next(2) == 0 };
            ushort wood = sim.World.Materials.Id("wood");
            string kind = new[] { "platform", "slabs", "wall", "block", "cart" }[seed % 5];
            var body = kind switch
            {
                "platform" => MoverBody.Platform(3, 3, wood),
                "slabs" => Slabs(wood, 3, 3),
                "wall" => new MoverBody(Array.Empty<MoverCell>(), from z in Enumerable.Range(0, 3) from y in Enumerable.Range(0, 2) select new MoverFace(new(0, y, z), Axis.X, wood)),
                _ => MoverBody.Block(new(1, 2, 3), wood),
            };
            if (kind == "cart") // pushes a row of crates before it
                for (int z = 8; z < 11; z++) Assert.NotNull(sim.World.Entities.Spawn("crate", new Int3(9, 1, z)));
            var mover = sim.Movers.Add(new MoverSpec("m", body, new MoverPoint[] { new(new(8, 1, 8), "a"), new(new(13, 1, 8), "b") })
            {
                Carries = kind == "platform" || random.Next(2) == 0, MaxHoldTicks = random.Next(2) * 40, Rideable = false,
                Speed = 1000 + random.Next(3000), OnAgent = random.Next(2) == 0 ? MoverRule.Push : MoverRule.PushOrCrush, OnEntity = MoverRule.Push,
            })!;
            int what = random.Next(5), people = random.Next(1, 9);
            bool all = random.Next(3) == 0;
            Int3 Goal(Agent? a) => a != null && random.Next(20) == 0 ? new(random.Next(5, 17), 1, random.Next(5, 14)) : what switch
            {
                0 => new(8 + random.Next(3), 1, 8 + random.Next(3)), // on the deck, or before the wall
                1 => new(random.Next(2) == 0 ? 7 : 8 + random.Next(3), 1, 8 + random.Next(3)), // on and off
                2 => random.Next(4) is var k ? new(6 + k, 1, 9 - k) : default, // past the corner of it, at a slant
                3 => new(9 + random.Next(4), 1, 7 + random.Next(5)), // along before it
                _ => a == null ? new(random.Next(6, 13), 1, random.Next(6, 13)) : a.Cell + new Int3(random.Next(-1, 2), 0, random.Next(-1, 2)), // one step
            };
            for (int i = 0; i < people; i++)
                if (Goal(null) is var at && Nav.IsStandable(sim.World, at)) sim.Spawn($"p{i}", at).Speed = (float)(slowest + random.NextDouble() * 3);
            void Orders()
            {
                foreach (var a in sim.Agents)
                    if (!a.Moving || (all && random.Next(3) == 0)) sim.OrderMove(a, Goal(a));
            }
            for (int i = 0; i < 40; i++) { Orders(); sim.Step(); }
            sim.Movers.GoTo(mover, "b");
            int run = 0, ticks = 0;
            long cell = 0;
            for (; ticks < 2000 && mover.CurrentStop != "b"; ticks++)
            {
                Orders();
                sim.Step();
                bool on = mover.Offset != cell;
                cell = mover.Offset;
                run = mover.Insists == 0 || on ? 0 : run + 1;
                if (run > 0) insisted++;
                Assert.True(run <= MoverSim.LeaveTicks + (kind == "cart" ? 2 : 1) * step, $"{seed}: {kind}, {people} people of kind {what}, insists for {run} ticks at {mover.Position}");
            }
            Assert.True(mover.CurrentStop == "b", $"{seed}: {kind}, {people} people of kind {what}: only at {mover.Position}, held up by {mover.BlockedBy}");
        }
        Assert.True(insisted > 500);
    }

    [Fact]
    public void PeopleMaySetOutOffTheDeckForHalfASecondAndTheOthersDoSoAtTheNextStop()
    {
        // Eight in a row, and one after the other is told to get off while the one before is still in the middle of its step.
        var sim = new Simulation(Floor()) { AllySpacing = false };
        var mover = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(8, 1, sim.World.Materials.Id("wood")), new MoverPoint[] { new(new(6, 1, 8), "a"), new(new(6, 1, 12), "b") }) { MaxHoldTicks = 0 })!;
        for (int i = 0; i < 8; i++) sim.Spawn($"p{i}", new(6 + i, 1, 8));
        Run(sim, 60);
        sim.OrderMove(sim.Agents[0], new(6, 1, 7));
        Run(sim, 2);
        sim.Movers.GoTo(mover, "b");
        int next = 1, insisted = 0;
        for (int i = 0; mover.InGrid; i++)
        {
            if (i % 8 == 7 && next < 8) sim.OrderMove(sim.Agents[next], new(6 + next++, 1, 7));
            sim.Step();
            if (mover.Insists > 0) insisted++;
            Assert.True(insisted <= MoverSim.LeaveTicks + 30, $"{insisted}");
        }
        Assert.InRange(sim.Agents.Count(a => a.Cell.Z == 7), 3, 6);
        for (int i = next; i < 8; i++) Assert.Contains(sim.Agents[i].Id, mover.Riders);
        Run(sim, 1200);
        for (int i = 0; i < next; i++) Assert.Equal(new Int3(6 + i, 1, 7), sim.Agents[i].Cell);
    }

    [Fact]
    public void WhoIsCarriedOffOnTheWayToAnotherPlaceOnTheDeckGoesThereAtTheNextStop()
    {
        foreach (int phase in new[] { 0, 5 }) // about to set out, or in the first of two steps
        {
            var sim = new Simulation(Floor());
            var mover = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(3, 1, sim.World.Materials.Id("wood")), new MoverPoint[] { new(new(8, 1, 8), "a"), new(new(8, 1, 12), "b") }) { MaxHoldTicks = 0 })!;
            var a = sim.Spawn("a", new(8, 1, 8));
            Run(sim, 60);
            if (phase > 0) { sim.OrderMove(a, new(10, 1, 8)); Run(sim, phase); }
            sim.Movers.GoTo(mover, "b");
            long tick = sim.Tick;
            if (phase == 0) sim.AddSystem("order", StepPhase.AfterAgents, 0, i => { if (i.Tick == tick + 1) sim.OrderMove(a, new(10, 1, 8)); });
            Until(sim, () => mover.CurrentStop == "b", 600);
            Until(sim, () => a.Cell == new Int3(10, 1, 12) && !a.Moving, 200);
        }
    }

    [Theory]
    [InlineData("wall")]
    [InlineData("platform")]
    public void WhoIsHeldBackByAMoverIsSoAfterLoading(string body)
    {
        int held = 0;
        for (int seed = 0; seed < 2; seed++)
        {
            var (sim, mover, orders) = Crowd(body, 16, seed);
            for (int i = 0; i < 100; i++) { orders(sim); sim.Step(); }
            sim.Movers.GoTo(mover, "b");
            for (int i = 0; i < 60; i++)
            {
                orders(sim);
                sim.Step();
                if (mover.Insists == 0 || held++ % 4 != 0) continue;
                var loaded = Load(Save(sim));
                var same = Load(Save(sim));
                Assert.True(loaded.Movers.Find("m")!.Insists > 0);
                for (int k = 0; k < 12; k++)
                {
                    loaded.Step();
                    same.Step();
                    if (k == 3) same = Load(Save(same));
                }
                Assert.Equal(Save(loaded), Save(same));
                Assert.Equal(Save(sim), Save(Load(Save(sim))));
            }
        }
        Assert.InRange(held, 10, 200);
    }

    [Fact]
    public void WhoIsHeldBackGoesOnWhenTheMoverIsStoppedOrIsHeldUpItselfForTooLong()
    {
        var (sim, mover, orders) = Crowd("wall", 16, 0);
        for (int i = 0; i < 100; i++) { orders(sim); sim.Step(); }
        sim.Movers.GoTo(mover, "b");
        Until(sim, () => { orders(sim); return sim.Agents.Any(a => a.Waiting); }, 60);
        sim.Movers.Stop(mover);
        Run(sim, 2);
        Assert.DoesNotContain(sim.Agents, a => a.Waiting);

        // One takes all day over its step where the wall is about to go.
        (sim, mover, _) = Crowd("wall", 0, 0);
        var slow = sim.Spawn("slow", new(7, 1, 9));
        var other = sim.Spawn("other", new(5, 1, 9));
        slow.Speed = 0.001f;
        sim.OrderMove(slow, new(8, 1, 9));
        Run(sim, 60);
        sim.Movers.GoTo(mover, "b");
        sim.OrderMove(other, new(12, 1, 9));
        Until(sim, () => other.Waiting, 100);
        Assert.InRange(Until(sim, () => !other.Waiting, 400), 200, 300);
        Until(sim, () => other.Cell == new Int3(8, 1, 9), 100); // (no farther: who walks where it pushes ends the step and stops)
        Assert.True(mover.InGrid);
    }

    [Theory]
    [InlineData(false, false, 1)] // from under whoever comes
    [InlineData(true, false, 600)]
    [InlineData(false, true, 600)] // or it would leave with their feet in it
    [InlineData(true, true, 600)]
    public void OnlyATrapdoorWithoutHalfBlocksDoesNotWaitForWhoIsWalkingOntoIt(bool carries, bool slabs, int longest)
    {
        var sim = new Simulation(Floor()) { AllySpacing = false };
        ushort wood = sim.World.Materials.Id("wood");
        var body = slabs ? new MoverBody(new[] { new MoverCell(new(0, 0, 0), wood, CellShape.Slab), new MoverCell(new(0, 0, 1), wood, CellShape.Slab) }) : MoverBody.Platform(1, 2, wood);
        var mover = sim.Movers.Add(new MoverSpec("m", body, new MoverPoint[] { new(new(8, 1, 8), "shut"), new(new(8, 1, 14), "open") }) { Carries = carries, OnAgent = MoverRule.Push })!;
        Run(sim, 60); // for as long as it stands at a stop anyway
        // One after another over it, so that somebody always is.
        for (int i = 0; i < 6; i++) sim.OrderMove(sim.Spawn($"a{i}", new(7 - i, 1, 8)), new(16, 1, 8));
        Run(sim, 12);
        Assert.Contains(sim.Agents, a => a.Moving && a.X > 7.6);
        sim.Movers.GoTo(mover, "open");
        int waited = Until(sim, () => !mover.InGrid, 700);
        if (longest == 1) Assert.Equal(1, waited);
        else Assert.InRange(waited, 20, longest);
    }
}
