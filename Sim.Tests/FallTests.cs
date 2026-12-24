using Sim;
using Xunit;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

public class FallTests
{
    /// <summary>A stone floor at y = 0 and one more over all of it, to stand on at y = <paramref name="top"/>.</summary>
    private static Simulation TwoFloors(int top = 6)
    {
        var w = Floor();
        w.SetSolidBox(new(0, top - 1, 0), new(23, top - 1, 23), w.Materials.Id("stone"));
        return new Simulation(w) { Falls = { Enabled = true } };
    }

    [Fact]
    public void AFloorThatBreaksDropsWhoStoodOnItOverTime()
    {
        var sim = TwoFloors();
        var a = sim.Spawn("a", new(5, 6, 5));
        var falls = new List<Fall>();
        sim.Falls.Started += _ => Assert.True(sim.Falls.IsFalling(a));
        sim.Falls.Landed += falls.Add;
        sim.World.SetSolid(new(5, 5, 5), MaterialTable.Air);
        double last = a.Y;
        int ticks = Until(sim, () =>
        {
            Assert.True(a.Y <= last);
            last = a.Y;
            return falls.Count > 0;
        });
        Assert.InRange(ticks, 58, 63); // 5 m under 9.81 m/s² take 1.01 s
        Assert.Equal(new Fall(a, null, new(5, 6, 5), new(5, 1, 5), 5000), falls[0]);
        Assert.Equal(1.0, a.Y);
        Assert.True(sim.OrderMove(a, new(8, 1, 8)));
    }

    [Fact]
    public void WithoutFallingSwitchedOnNobodyFalls()
    {
        var sim = TwoFloors();
        sim.Falls.Enabled = false;
        var a = sim.Spawn("a", new(5, 6, 5));
        sim.World.SetSolid(new(5, 5, 5), MaterialTable.Air);
        Run(sim, 100);
        Assert.Equal(new Int3(5, 6, 5), a.Cell);
    }

    [Fact]
    public void DeepSnowIsReportedWithTheFall()
    {
        var sim = TwoFloors();
        var w = sim.World;
        var a = sim.Spawn("a", new(5, 6, 5));
        for (int x = 3; x <= 7; x++)
        for (int z = 3; z <= 7; z++)
        {
            w.SetFill(new(x, 1, z), w.Materials.Id("snow"), 255);
            w.SetFill(new(x, 2, z), w.Materials.Id("snow"), 100);
        }
        Fall? landed = null;
        sim.Falls.Landed += f => landed = f;
        w.SetSolid(new(5, 5, 5), MaterialTable.Air);
        Until(sim, () => landed != null);
        Assert.Equal("snow", landed!.Value.Into);
        Assert.InRange(landed.Value.Depth, 300, 400);
        Assert.Equal(new Int3(5, 2, 5), a.Cell);
        Assert.Equal(4000, landed.Value.Millimetres);
    }

    [Fact]
    public void AStackOfCratesComesDownWhenTheFloorGoes()
    {
        var sim = TwoFloors();
        var w = sim.World;
        sim.Falls.Enabled = false;
        var hung = w.Entities.Spawn("crate", new(10, 9, 10))!; // the level hangs it there
        sim.Falls.Enabled = true;
        var coin = w.Entities.Spawn("coin", new(12, 9, 10))!; // dropped in mid-air
        var low = w.Entities.Spawn("crate", new(5, 6, 5))!;
        var high = w.Entities.Spawn("crate", new(5, 7, 5))!;
        var landed = new List<Entity>();
        sim.Falls.Landed += f => landed.Add(f.Entity!);
        w.SetSolid(new(5, 5, 5), MaterialTable.Air);
        double before = 6;
        Until(sim, () =>
        {
            double y = low.Cell.Y + sim.Falls.HeightAbove(low);
            Assert.True(y <= before + 1e-9);
            before = y;
            return landed.Count == 3;
        });
        Run(sim, 60);
        Assert.Equal(new Int3(5, 1, 5), low.Cell);
        Assert.Equal(new Int3(5, 2, 5), high.Cell);
        Assert.Equal(new Int3(10, 9, 10), hung.Cell);
        Assert.Equal(new Int3(12, 6, 10), coin.Cell);
    }

    [Fact]
    public void ACrateStrikesWhoStandsBelowAndNeverEndsUpInThem()
    {
        var sim = TwoFloors();
        var w = sim.World;
        var a = sim.Spawn("a", new(5, 1, 5));
        var crate = w.Entities.Spawn("crate", new(5, 6, 5))!;
        var struck = new List<(Fall, Agent)>();
        sim.Falls.Struck += (f, x) => struck.Add((f, x));
        w.SetSolid(new(5, 5, 5), MaterialTable.Air);
        Until(sim, () => crate.Cell.Y == 1 && !sim.Falls.IsFalling(crate));
        Assert.Single(struck);
        Assert.Same(a, struck[0].Item2);
        Assert.InRange(struck[0].Item1.Millimetres, 2900, 3200);
        Assert.NotEqual(new Int3(5, 1, 5), a.Cell);
    }

    [Fact]
    public void WhatFallsOutOfTheWorldIsLost()
    {
        var sim = TwoFloors();
        var w = sim.World;
        w.SetSolid(new(5, 0, 5), MaterialTable.Air);
        w.SetSolid(new(8, 0, 8), MaterialTable.Air);
        var a = sim.Spawn("a", new(5, 6, 5));
        var crate = w.Entities.Spawn("crate", new(8, 6, 8))!;
        var lost = new List<Fall>();
        sim.Falls.Lost += lost.Add;
        w.SetSolid(new(5, 5, 5), MaterialTable.Air);
        w.SetSolid(new(8, 5, 8), MaterialTable.Air);
        Until(sim, () => lost.Count == 2);
        Run(sim, 100);
        Assert.Equal(2, lost.Count);
        Assert.False(crate.Alive);
        Assert.False(sim.OrderMove(a, new(1, 1, 1)));
        sim.Teleport(a, new(1, 1, 1));
        Assert.False(sim.Falls.IsFalling(a));
        Assert.True(sim.OrderMove(a, new(3, 1, 1)));
    }

    [Fact]
    public void InTurnModeAFallRunsToItsEndAndThenTimeStops()
    {
        var sim = TwoFloors();
        var a = sim.Spawn("a", new(5, 6, 5));
        sim.EnterTurnMode();
        Run(sim, 30);
        Assert.Equal(0, sim.Time);
        sim.World.SetSolid(new(5, 5, 5), MaterialTable.Air);
        Run(sim, 200);
        Assert.Equal(new Int3(5, 1, 5), a.Cell);
        Assert.False(sim.ActionInProgress);
        Assert.InRange(sim.Time, 55, 70);
    }

    [Fact]
    public void SomebodyFallsOntoAMovingPlatformAndRidesOn()
    {
        var sim = TwoFloors(8);
        var w = sim.World;
        var raft = sim.Movers.Add(new MoverSpec("raft", MoverBody.Platform(6, 3, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(0, 1, 4), "a", 0), new(new(0, 3, 4)), new(new(17, 3, 4), "b") }) { Speed = 1000 })!;
        var a = sim.Spawn("a", new(8, 8, 5));
        Fall? landed = null;
        sim.Falls.Landed += f => landed = f;
        sim.Movers.GoTo(raft, "b");
        Until(sim, () => raft.X > 5);
        w.SetSolid(new(8, 7, 5), MaterialTable.Air);
        Until(sim, () => landed != null);
        Assert.Same(raft, landed!.Value.Mover);
        Assert.Equal(5000, landed.Value.Millimetres);
        Assert.Same(raft, sim.Movers.MoverUnder(a));
        Until(sim, () => raft.CurrentStop == "b");
        Assert.Equal(3, a.Cell.Y);
        Assert.InRange(a.Cell.X, 17, 22);
    }

    /// <summary>A brick floor on one brick pillar breaks its hold when the pillar goes: whoever is on it comes down, some way later.</summary>
    [Fact]
    public void AFloorThatCollapsesTakesItsPeopleDown()
    {
        var w = Floor();
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(8, 1, 8), new(8, 4, 8), brick);
        w.SetSolidBox(new(7, 5, 7), new(9, 5, 9), brick);
        var sim = new Simulation(w) { Falls = { Enabled = true } };
        sim.Structure.Enabled = true;
        var people = new[] { sim.Spawn("a", new(7, 6, 7)), sim.Spawn("b", new(8, 6, 8)), sim.Spawn("c", new(9, 6, 8)) };
        var landed = new List<Fall>();
        sim.Falls.Landed += landed.Add;
        Run(sim, 120);
        Assert.Empty(landed);
        for (int y = 1; y <= 4; y++) sim.Structure.Break(Piece.Block(new(8, y, 8)));
        bool saved = false;
        Until(sim, () =>
        {
            foreach (var a in people) Assert.False(w.IsFullSolid(a.Cell) || w.IsFullSolid(a.Cell + Int3.Up));
            if (people.Any(sim.Falls.IsFalling) && !saved) { saved = true; Assert.Equal(Save(sim), Save(Load(Save(sim)))); }
            return landed.Count >= 3 && !people.Any(sim.Falls.IsFalling);
        });
        Assert.True(saved);
        Assert.All(people, a => Assert.InRange(a.Cell.Y, 1, 5)); // on the ground or on the rubble
        Assert.All(landed, f => Assert.InRange(f.Millimetres, 1, 5000));
        Run(sim, 300);
        Assert.All(people, a => Assert.False(sim.Falls.IsFalling(a)));
    }

    [Fact]
    public void AnExplosionUnderSomebodysFeetMakesThemFall()
    {
        var sim = TwoFloors();
        var a = sim.Spawn("a", new(5, 6, 5));
        var landed = new List<Fall>();
        sim.Falls.Landed += landed.Add;
        sim.Structure.Break(Piece.Block(new(5, 5, 5)));
        Until(sim, () => landed.Count == 1);
        Assert.Same(a, landed[0].Agent);
        Assert.InRange(a.Cell.Y, 1, 2);
    }

    /// <summary>With structural support on, a body of rigid material hangs in its rails; one of wood is held like any wood, or not.</summary>
    [Fact]
    public void AMoverOfRigidMaterialNeedsNoSupport()
    {
        foreach (string material in new[] { "stone", "wood" })
        {
            var sim = new Simulation(Floor());
            sim.Structure.Enabled = true;
            var stage = sim.Movers.Add(new MoverSpec("stage", MoverBody.Platform(2, 2, sim.World.Materials.Id(material)),
                new MoverPoint[] { new(new(5, 1, 5), "a", 0), new(new(5, 6, 5), "b") }))!;
            var a = sim.Spawn("a", new(5, 1, 5));
            sim.Movers.GoTo(stage, "b");
            Until(sim, () => stage.CurrentStop == "b");
            sim.Structure.RecheckBox(new(4, 5, 4), new(8, 7, 8)); // as after building or breaking something there
            Run(sim, 600);
            Assert.Equal(material == "stone" ? 6 : 1, a.Cell.Y);
            sim.Movers.GoTo(stage, "a");
            Run(sim, 600);
            Assert.Equal(material == "wood", stage.FaceBroken(0)); // what has come down is not part of it any more
            Assert.Equal(material == "wood" ? "b" : "a", stage.CurrentStop);
        }
    }

    [Fact]
    public void AHandlerThatThrowsBetweenTwoRoundsLeavesTheTurnsWhole()
    {
        var sim = TwoFloors();
        var a = sim.Spawn("a", new(5, 6, 5));
        sim.EnterTurnMode();
        bool thrown = false;
        sim.Falls.Started += _ => { if (!thrown) { thrown = true; throw new NotSupportedException(); } };
        sim.World.SetSolid(new(5, 5, 5), MaterialTable.Air);
        Assert.Throws<NotSupportedException>(() => sim.EndTurn());
        sim.Step(); // goes on where it was interrupted
        Load(Save(sim));
        Assert.Same(a, sim.ActiveAgent);
        Assert.Equal(2, sim.Round);
    }

    /// <summary>Between two cells when the floor goes, and down onto a chest: first over its middle, then off it. Every tick can be saved and loaded.</summary>
    [Fact]
    public void OffTheMiddleOfACellOntoAChestIsNeverFarFromIt()
    {
        for (int late = 1; late < 20; late++)
        {
            var sim = TwoFloors();
            sim.World.Entities.Spawn("chest", new Int3(6, 1, 5));
            var a = sim.Spawn("a", new(5, 6, 5));
            Assert.True(sim.OrderMove(a, new(9, 6, 5)));
            Run(sim, late);
            sim.World.SetSolidBox(new(4, 5, 4), new(8, 5, 6), MaterialTable.Air);
            for (int i = 0; i < 400 && (i == 0 || sim.Falls.IsFalling(a) || a.Path != null); i++)
            {
                sim.Step();
                Assert.True(Math.Abs(a.X - a.Cell.X - 0.5) <= 1 && Math.Abs(a.Z - a.Cell.Z - 0.5) <= 1, $"{a.X} {a.Z} in {a.Cell}");
                Load(Save(sim));
            }
            Assert.Equal(1, a.Cell.Y);
            Assert.True(Nav.IsStandable(sim.World, a.Cell));
        }
    }
}
