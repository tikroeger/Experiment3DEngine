using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Movers that share walls, floors and stops with others, and what is built or shut where one is going.</summary>
public class MoverPlaceTests
{
    private static ushort Wood(Simulation s) => s.World.Materials.Id("wood");
    private static ushort Stone(Simulation s) => s.World.Materials.Id("stone");
    private static MoverPoint P(int x, int y, int z, string? stop = null, int wait = 0) => new(new(x, y, z), stop, wait);

    // ---- walls and floors in one place ----

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public void TwoCabinsSideBySideEachKeepTheirWall(string leaves)
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        var cabin = MoverBody.Cabin(new(2, 2, 2), Wood(sim), Wood(sim));
        var a = sim.Movers.Add(new MoverSpec("a", cabin, new[] { P(4, 1, 4, "d"), P(4, 8, 4, "u") }))!;
        var b = sim.Movers.Add(new MoverSpec("b", cabin, new[] { P(6, 1, 4, "d"), P(6, 8, 4, "u") }))!;
        var (goes, stays) = leaves == "a" ? (a, b) : (b, a);
        var wall = new Int3(6, 1, 4);
        Assert.NotEqual(0, w.GetFace(wall, Axis.X));
        for (int round = 0; round < 2; round++)
        {
            sim.Movers.GoTo(goes, "u");
            Until(sim, () => goes.CurrentStop == "u");
            Assert.NotEqual(0, w.GetFace(wall, Axis.X));
            Assert.NotEqual(0, w.GetFace(wall with { Y = 8 }, Axis.X));
            sim.Movers.GoTo(goes, "d");
            Until(sim, () => goes.CurrentStop == "d");
        }
        // When both are gone the wall is too, and each still has all of its own.
        sim.Movers.GoTo(a, "u");
        sim.Movers.GoTo(b, "u");
        Until(sim, () => a.CurrentStop == "u" && b.CurrentStop == "u");
        Assert.Equal(0, w.GetFace(wall, Axis.X));
        foreach (var m in new[] { a, b })
            for (int i = 0; i < m.Body.Faces.Count; i++) Assert.False(m.FaceBroken(i));
        Assert.True(sim.Movers.Remove(stays));
        Assert.NotEqual(0, w.GetFace(wall with { Y = 8 }, Axis.X));
    }

    [Fact]
    public void ASharedWallThatIsKnockedOutIsGoneForBoth()
    {
        var sim = new Simulation(Floor());
        var cabin = MoverBody.Cabin(new(2, 2, 2), Wood(sim), Wood(sim));
        var a = sim.Movers.Add(new MoverSpec("a", cabin, new[] { P(4, 1, 4, "d"), P(4, 8, 4, "u") }))!;
        var b = sim.Movers.Add(new MoverSpec("b", cabin, new[] { P(6, 1, 4, "d"), P(6, 8, 4, "u") }))!;
        sim.World.SetFace(new(6, 1, 4), Axis.X, 0);
        foreach (var m in new[] { a, b }) sim.Movers.GoTo(m, "u");
        Until(sim, () => a.CurrentStop == "u" && b.CurrentStop == "u");
        Assert.Equal(0, sim.World.GetFace(new(6, 8, 4), Axis.X));
        Assert.NotEqual(0, sim.World.GetFace(new(6, 9, 4), Axis.X));
    }

    [Fact]
    public void ACabinWithASharedWallDoesNotDriveIntoItsNeighbour()
    {
        var sim = new Simulation(Floor());
        var cabin = MoverBody.Cabin(new(2, 2, 2), Wood(sim), Wood(sim));
        sim.Movers.Add(new MoverSpec("a", cabin, new[] { P(6, 1, 4, "d"), P(6, 8, 4, "u") }));
        var b = sim.Movers.Add(new MoverSpec("b", cabin, new[] { P(4, 1, 4, "l"), P(12, 1, 4, "r") }))!;
        sim.Movers.GoTo(b, "r");
        Run(sim, 300);
        Assert.Equal(4, b.X);
        Assert.NotNull(b.BlockedBy);
    }

    [Fact]
    public void ACabinOnTheRoofOfAnotherLeavesTheRoof()
    {
        var sim = new Simulation(Floor());
        var cabin = MoverBody.Cabin(new(2, 2, 2), Wood(sim), Wood(sim));
        var below = sim.Movers.Add(new MoverSpec("below", cabin, new[] { P(4, 1, 4, "d"), P(12, 1, 4, "e") }))!;
        int roof = below.Body.Faces.Where(f => f.Axis == Axis.Y).Max(f => f.Offset.Y) + 1;
        var above = sim.Movers.Add(new MoverSpec("above", cabin, new[] { P(4, roof, 4, "d"), P(4, roof + 6, 4, "u") }))!;
        Assert.NotNull(above);
        sim.Movers.GoTo(above, "u");
        Until(sim, () => above.CurrentStop == "u");
        Assert.NotEqual(0, sim.World.GetFace(new(4, roof, 4), Axis.Y));
        sim.Movers.GoTo(below, "e");
        Until(sim, () => below.CurrentStop == "e");
        Assert.Equal(0, sim.World.GetFace(new(4, roof, 4), Axis.Y));
    }

    [Fact]
    public void APlatformDoesNotDockIntoAnother()
    {
        var sim = new Simulation(Floor());
        var a = sim.Movers.Add(new MoverSpec("a", MoverBody.Platform(2, 2, Wood(sim)), new[] { P(4, 5, 4, "s"), P(4, 9, 4, "u") }))!;
        var b = sim.Movers.Add(new MoverSpec("b", MoverBody.Platform(2, 2, Wood(sim)), new[] { P(10, 5, 4, "e"), P(4, 5, 4, "s") }))!;
        var p = sim.Spawn("p", new(10, 5, 4));
        Run(sim, 5);
        sim.Movers.GoTo(b, "s");
        Run(sim, 600);
        Assert.Equal(MoverObstacle.Mover, b.BlockedBy?.Kind);
        Assert.Equal(6, b.X); // right beside it
        sim.Movers.GoTo(a, "u");
        Until(sim, () => a.CurrentStop == "u" && b.CurrentStop == "s");
        Assert.NotEqual(0, sim.World.GetFace(new(4, 5, 4), Axis.Y));
        Assert.Equal(new Int3(4, 5, 4), p.Cell);
        Assert.Same(b, sim.Movers.MoverUnder(p));
    }

    [Fact]
    public void NoMoverIsAddedWhereAPlatformIsAlready()
    {
        var sim = new Simulation(Floor());
        MoverSpec Spec(string name, int x) => new(name, MoverBody.Platform(2, 2, Wood(sim)), new[] { P(x, 5, 4, "s"), P(x, 9, 4, "u") });
        Assert.NotNull(sim.Movers.Add(Spec("a", 4)));
        byte[] before = Save(sim);
        Assert.Null(sim.Movers.Add(Spec("b", 4)));
        Assert.Null(sim.Movers.Add(Spec("b", 5)));
        Assert.Equal(before, Save(sim));
        Assert.NotNull(sim.Movers.Add(Spec("b", 6)));
    }

    // ---- one deck, two movers ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APlatformRestingOnABlockCarriesWhatIsThere(bool platformFirst)
    {
        var sim = new Simulation(Floor());
        Mover Platform() => sim.Movers.Add(new MoverSpec("plat", MoverBody.Platform(2, 2, Wood(sim)), new[] { P(4, 5, 4, "s"), P(4, 9, 4, "u") }) { Start = 1 })!;
        Mover Block() => sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(2, 1, 2), Stone(sim)), new[] { P(4, 4, 4, "s"), P(10, 4, 4, "e") }))!;
        Mover plat, block;
        if (platformFirst) (plat, block) = (Platform(), Block());
        else { block = Block(); plat = Platform(); }
        sim.Movers.GoTo(plat, "s");
        Until(sim, () => plat.CurrentStop == "s");
        var p = sim.Spawn("p", new(4, 5, 4));
        var crate = sim.World.Entities.Spawn("crate", new(5, 5, 5))!;
        Run(sim, 5);
        Assert.Same(plat, sim.Movers.MoverUnder(p));
        byte[] file = Save(sim);

        // The platform goes up with both of them, also after a load.
        var up = new[] { Load(file), Load(file) };
        foreach (var s in up) { s.Movers.Command("plat", "goto", "u"); Run(s, 200); }
        Assert.Equal(new Int3(4, 9, 4), up[0].Agents[0].Cell);
        Assert.Equal(new Int3(5, 9, 5), up[0].World.Entities.Get(crate.Id)!.Cell);
        Assert.Equal(Save(up[0]), Save(up[1]));
        sim.Movers.GoTo(plat, "u");
        Run(sim, 200);
        Assert.Equal(Save(sim), Save(up[0]));

        // The block goes away under it and leaves them.
        var away = Load(file);
        away.Movers.Command("block", "goto", "e");
        Run(away, 600);
        Assert.Equal("e", away.Movers.Find("block")!.CurrentStop);
        Assert.Equal(new Int3(4, 5, 4), away.Agents[0].Cell);
        Assert.Equal(new Int3(5, 5, 5), away.World.Entities.Get(crate.Id)!.Cell);
        Assert.Equal("plat", away.Movers.MoverUnder(away.Agents[0])!.Name);
    }

    [Fact]
    public void ADeckSharedByTwoAtTheSameStopGoesOnTheSameAfterALoad()
    {
        var sim = new Simulation(Floor());
        var block = sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(2, 1, 2), Stone(sim)), new[] { P(10, 4, 4, "e"), P(4, 4, 4, "s") }))!;
        var plat = sim.Movers.Add(new MoverSpec("plat", MoverBody.Platform(2, 2, Wood(sim)), new[] { P(4, 5, 4, "s"), P(4, 9, 4, "u") }))!;
        sim.Movers.GoTo(plat, "u");
        Until(sim, () => plat.CurrentStop == "u");
        sim.Movers.GoTo(block, "s");
        Until(sim, () => block.CurrentStop == "s");
        sim.Movers.GoTo(plat, "s");
        Until(sim, () => plat.CurrentStop == "s");
        var p = sim.Spawn("p", new(4, 5, 4));
        Run(sim, 5);
        sim.Movers.GoTo(plat, "u");
        var again = Load(Save(sim));
        Run(sim, 300);
        Run(again, 300);
        Assert.Equal(Save(sim), Save(again));
        Assert.Equal(9, p.Cell.Y);
    }

    // ---- built, put or shut where it is going ----

    [Theory]
    [InlineData("platform", true)]
    [InlineData("platform", false)]
    [InlineData("block", true)]
    [InlineData("block", false)]
    public void ABlockInAClaimedCellIsRefusedOrStopsTheMover(string body, bool built)
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        var m = sim.Movers.Add(new MoverSpec("m", body == "block" ? MoverBody.Block(new(1, 1, 1), Wood(sim)) : MoverBody.Platform(1, 1, Wood(sim)),
            new[] { P(2, 1, 4, "a"), P(12, 1, 4, "b") }))!;
        sim.Movers.GoTo(m, "b");
        Until(sim, () => m.X > 4.1);
        double x = m.X;
        if (built)
        {
            Assert.Equal(BuildResult.MoverInTheWay, sim.Structure.Place(Piece.Block(new(5, 1, 4)), Stone(sim)));
            Assert.Equal(BuildResult.MoverInTheWay, sim.Structure.Place(Piece.Face(new(5, 1, 4), Axis.X), Stone(sim)));
            Until(sim, () => m.CurrentStop == "b");
            return;
        }
        w.SetSolid(new(5, 1, 4), Stone(sim));
        Run(sim, 600);
        Assert.Equal(x, m.X);
        Assert.Equal(MoverObstacle.Solid, m.BlockedBy?.Kind);
        Assert.True(w.IsFullSolid(new(5, 1, 4)));
        var again = Load(Save(sim));
        w.SetSolid(new(5, 1, 4), 0);
        again.World.SetSolid(new(5, 1, 4), 0);
        Until(sim, () => m.CurrentStop == "b");
        while (again.Tick < sim.Tick) again.Step();
        Assert.Equal(Save(sim), Save(again));
    }

    /// <summary>A record of it was kept in memory but not in a save, so the two went on differently (random play, seed 397).</summary>
    [Fact]
    public void DamageToABodyIsForgottenWhenItLeaves()
    {
        var sim = new Simulation(Floor());
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Cabin(new(2, 2, 2), Wood(sim), Stone(sim)), new[] { P(4, 1, 4, "a"), P(4, 8, 4, "b") }))!;
        var wall = Piece.Face(new(4, 1, 4), Axis.X);
        sim.Structure.Damage(wall, 5, DamageKind.Blunt);
        Assert.True(sim.Structure.DamageAt(wall) > 0);
        sim.Movers.GoTo(m, "b");
        Until(sim, () => m.CurrentStop == "b");
        var again = Load(Save(sim));
        foreach (var s in new[] { sim, again })
        {
            s.Movers.Command("m", "goto", "a");
            Until(s, () => s.Movers.Find("m")!.CurrentStop == "a");
            Assert.Equal(0, s.Structure.DamageAt(wall));
        }
        Assert.Equal(Save(sim), Save(again));
    }

    /// <summary>All that is on a mover goes with it in one change: whoever hears of a part finds everything in its place, and a save made there loads.</summary>
    [Fact]
    public void WhoHearsOfARiderFindsItWhereTheMoverIs()
    {
        var w = Floor();
        var sim = new Simulation(w);
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(2, 2, Wood(sim)), new[] { P(4, 1, 4, "a"), P(4, 9, 4, "b") }) { Speed = 9000 })!;
        var a = sim.Spawn("a", new(4, 1, 4));
        var crates = new[] { w.Entities.Spawn("crate", new Int3(5, 1, 4))!, w.Entities.Spawn("crate", new Int3(5, 1, 5))! };
        int heard = 0;
        void Look()
        {
            heard++;
            Assert.Equal(new Int3(4, 0, 4) + new Int3(0, m.Origin.Y, 0), a.Cell);
            foreach (var c in crates)
            {
                Assert.Equal(m.Origin.Y, c.Cell.Y);
                Assert.Contains(c, w.Entities.At(c.Cell));
            }
            if (heard % 7 == 0) Load(Save(sim));
        }
        w.Entities.Moved += _ => Look();
        w.Entities.BlockingChanged += _ => Look();
        w.Changed += _ => Look();
        sim.Movers.GoTo(m, "b");
        Until(sim, () => m.CurrentStop == "b");
        Assert.True(heard > 16);
    }

    /// <summary>
    /// Whoever falls onto a cabin on its way lands on the roof, and without one on the floor
    /// between the walls. They fell through the roof, and the save of it was refused (random play, seed 551).
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void FallingOntoACabinOnItsWay(bool roof, bool up)
    {
        var w = Floor();
        w.SetSolid(new(4, 19, 4), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        const int height = 4;
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Cabin(new(1, height, 1), Wood(sim), Stone(sim), roof: roof), new[] { P(4, 1, 4, "a"), P(4, 12, 4, "b") }) { Start = up ? 0 : 1 })!;
        sim.Movers.GoTo(m, up ? "b" : "a");
        var a = sim.Spawn("a", new(4, 20, 4));
        Run(sim, 60);
        w.SetSolid(new(4, 19, 4), 0);
        Fall? landed = null;
        sim.Falls.Landed += f => landed ??= f;
        Until(sim, () =>
        {
            Assert.InRange(a.Y, a.Cell.Y - 1.0, a.Cell.Y + 2.0);
            Load(Save(sim));
            return landed != null;
        });
        Assert.Equal(m, landed!.Value.Mover);
        Run(sim, 30);
        Assert.False(m.InGrid);
        Assert.Equal(m.Y + (roof ? height : 0), a.Y, 6);
    }

    [Fact]
    public void AFinishedBlueprintWaitsUntilTheMoverHasPassed()
    {
        var sim = new Simulation(Floor());
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Block(new(1, 1, 1), Wood(sim)), new[] { P(2, 1, 4, "a"), P(12, 1, 4, "b") }))!;
        var at = new Int3(5, 1, 4);
        Assert.Equal(BuildResult.Ok, sim.Structure.Plan(Piece.Block(at), Stone(sim), out var plan));
        sim.Movers.GoTo(m, "b");
        Until(sim, () => m.X > 4.1);
        sim.Structure.Contribute(plan!.Id, plan.Missing);
        Assert.Equal(BuildResult.MoverInTheWay, plan.Blocked);
        var again = Load(Save(sim));
        Assert.Equal(Save(sim), Save(again));
        foreach (var s in new[] { sim, again }) Until(s, () => s.Movers.Find("m")!.CurrentStop == "b");
        Assert.True(sim.World.IsFullSolid(at));
        Assert.Equal(Save(sim), Save(again));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void NothingIsBuiltIntoARiderAndABlockPutThereStopsIt(bool turns, bool built)
    {
        int tried = 0;
        for (int wait = 60; wait < 160; wait++)
        {
            var sim = new Simulation(Floor());
            var w = sim.World;
            var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(1, 1, Wood(sim)), new[] { P(2, 1, 4, "a"), P(20, 1, 4, "b") }))!;
            var p = sim.Spawn("p", new(2, 1, 4));
            var q = sim.Spawn("q", new(2, 1, 20));
            Run(sim, 2);
            sim.Movers.GoTo(m, "b");
            Run(sim, wait);
            if (turns)
            {
                sim.EnterTurnMode();
                while (sim.ActiveAgent != q) sim.EndTurn();
            }
            var ahead = m.Origin + new Int3(1, 0, 0);
            if (!w.ClaimedByMover(ahead)) continue;
            tried++;
            // At the feet, which the platform claims, and at the head, which only the rider needs.
            var at = wait % 2 == 0 ? ahead : ahead + Int3.Up;
            if (built) Assert.Equal(BuildResult.MoverInTheWay, sim.Structure.Place(Piece.Block(at), Stone(sim), flags: BuildFlags.IgnoreAgents));
            else w.SetSolid(at, Stone(sim));
            for (int t = 0; t < 90; t++)
            {
                if (turns && q.Path == null)
                {
                    if (q.ActionPoints < 4) sim.EndTurn();
                    sim.OrderMove(q, new(q.Cell.X == 2 ? 4 : 2, 1, 20));
                }
                sim.Step();
                Assert.False(w.IsFullSolid(p.Cell) || w.IsFullSolid(p.Cell + Int3.Up), $"wait {wait}: rider at {p.X} in the block at {at}");
            }
            if (!built) Assert.NotNull(m.BlockedBy);
        }
        Assert.True(tried > 20);
    }

    [Fact]
    public void ADoorShutOnAPassingRiderStopsTheMover()
    {
        int shutOn = 0;
        for (int wait = 100; wait < 400; wait += 2)
        {
            var w = EntityTestWorld.Walled();
            var door = EntityTestWorld.Door(w);
            door.Set(StateKeys.Open, true);
            var sim = new Simulation(w);
            var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(1, 1, Wood(sim)), new[] { P(6, 1, 5, "a"), P(16, 1, 5, "b") }))!;
            sim.Spawn("p", new(6, 1, 5));
            Run(sim, 2);
            sim.Movers.GoTo(m, "b");
            Run(sim, wait);
            door.Set(StateKeys.Open, false);
            double x = m.X;
            Run(sim, 60);
            if (x is > 9.001 and < 9.999)
            {
                shutOn++;
                Assert.Equal(x, m.X);
                Assert.Equal(door.Id, m.BlockedBy?.EntityId);
                door.Set(StateKeys.Open, true);
                Until(sim, () => m.CurrentStop == "b");
            }
            else if (x <= 9) Assert.True(m.X <= 9.001, $"went through a shut door from {x} to {m.X}");
        }
        Assert.True(shutOn > 5);
    }

    [Fact]
    public void WhatIsFixedToAMoverHasToBeOnOrBesideIt()
    {
        var sim = new Simulation(Floor());
        var store = sim.World.Entities;
        var lift = AddLift(sim, 6);
        Assert.True(sim.Movers.Attach(lift, store.Spawn("crate", new(7, 1, 6))!));
        Assert.True(sim.Movers.Attach(lift, store.Spawn("crate", new(5, 1, 5))!));
        var far = store.Spawn("crate", new(4, 1, 5))!;
        var coin = store.Spawn("coin", new(20, 1, 20))!;
        Assert.False(sim.Movers.Attach(lift, far));
        Assert.False(sim.Movers.Attach(lift, coin));
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => !lift.InGrid);
        Assert.Equal(2, lift.CarriedEntities.Count());
    }

    [Fact]
    public void WhatIsFixedToAMoverNeedsRoom()
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        var lift = AddLift(sim, 6);
        var chest = w.Entities.Spawn("crate", new(5, 1, 5))!;
        Assert.True(sim.Movers.Attach(lift, chest));
        w.SetSolid(new(5, 4, 5), Stone(sim));
        var a = sim.Spawn("a", new(5, 2, 5)); // on the chest
        sim.Falls.Enabled = false;
        sim.Movers.GoTo(lift, "up");
        Run(sim, 60);
        Assert.Equal(1, lift.Y); // there is somebody on it
        sim.Teleport(a, new(1, 1, 1));
        Run(sim, 400);
        Assert.Equal(3, lift.Y);
        Assert.Equal(new Int3(5, 3, 5), chest.Cell);
        Assert.Equal(new MoverBlock(MoverObstacle.Solid, new(5, 4, 5), EntityId: chest.Id, Rider: true), lift.BlockedBy);
        w.SetSolid(new(5, 4, 5), 0);
        Until(sim, () => lift.CurrentStop == "up");
        Assert.Equal(new Int3(5, 6, 5), chest.Cell);
    }

    // ---- falling past ----

    [Fact]
    public void NobodyFallingIsInsideAMover()
    {
        foreach (bool slab in new[] { false, true })
        for (int k = 0; k < 60; k++)
        {
            var sim = new Simulation(Floor());
            var body = slab ? new MoverBody(new[] { new MoverCell(new(0, 0, 0), Stone(sim), CellShape.Slab) }) : MoverBody.Block(new(1, 1, 1), Stone(sim));
            var m = sim.Movers.Add(new MoverSpec("m", body, new[] { P(4, 7, 5, "a"), P(12, 7, 5, "b") }) { Speed = 2000 + k * 150 })!;
            var p = sim.Spawn("p", new(1, 1, 1));
            Run(sim, 1);
            sim.Movers.GoTo(m, "b");
            sim.Teleport(p, new(8, 8 + k % 8, 5));
            double high = slab ? 0.5 : 1;
            for (int t = 0; t < 200; t++)
            {
                sim.Step();
                if (m.InGrid) continue;
                const double e = 1e-6;
                bool inside = p.X + .2 > m.X + e && p.X - .2 < m.X + 1 - e && p.Y + 1.8 > m.Y + e && p.Y < m.Y + high - e;
                Assert.False(inside, $"slab {slab}, {m.Speed} mm/s, tick {sim.Tick}: agent {p.X:0.00} {p.Y:0.00}, mover {m.X:0.00}");
            }
        }
    }

    /// <summary>A block glides over the deck of a platform, which then leaves; each keeps the cells it is in when the other is gone from them.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void TwoInOneCellHoldItUntilBothAreGone(bool platformFirst, bool blockStays)
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        ushort wood = w.Materials.Id("wood"), water = w.Materials.Id("water");
        Mover? platform = null, block = null;
        void Platform() => platform = sim.Movers.Add(new MoverSpec("platform", MoverBody.Platform(1, 3, wood),
            new MoverPoint[] { new(new(6, 1, 4), "a"), new(blockStays ? new(1, 1, 4) : new(6, 1, 1), "b") }) { Speed = 600 });
        if (platformFirst) Platform();
        block = sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(1, 1, 1), wood),
            new MoverPoint[] { new(new(10, 1, 6), "a"), new(new(1, 1, 6), "b") }) { Speed = blockStays ? 600 : 900 });
        if (!platformFirst) Platform();
        sim.Movers.GoTo(block!, "b");
        Until(sim, () => block!.X <= 6.3);
        sim.Movers.GoTo(platform!, "b");
        Until(sim, () => !platform!.InGrid, 60);
        var cell = new Int3(6, 1, 6);
        if (blockStays)
        {
            sim.Movers.Stop(block!);
            Until(sim, () => platform!.CurrentStop == "b" || platform.X < 4);
        }
        else
        {
            Run(sim, 10);
            sim.Movers.Stop(platform!);
            Until(sim, () => block!.CurrentStop == "b");
        }
        var again = Load(Save(sim));
        foreach (var s in new[] { sim, again })
        {
            Assert.True(s.World.ClaimedByMover(cell));
            Assert.Null(s.World.Entities.Spawn("crate", cell));
            s.World.SetFill(cell + new Int3(0, 1, 0), water, 255);
            s.World.SetFill(cell + new Int3(0, 0, 1), water, 255);
            Run(s, 100);
            Assert.Equal(0, s.World.GetFill(cell).Amt);
        }
        Assert.Equal(Save(sim), Save(again));
    }
}
