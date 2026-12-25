using System.Diagnostics;
using Sim;

namespace Sim.Tests;

/// <summary>
/// Who hauls asks first how far they get with the load (<see cref="LoadWays"/>). What that says and what the order comes to afterwards have to be the same, or things are
/// picked up and laid down again for ever, or lie where they are though they could be brought.
/// </summary>
public class HaulWaysTests
{
    /// <summary>
    /// A wide plain with a wall across at x 140 that has a single gap, so many cells to the side of where the way would go straight on. The plank lies ten cells before it at z 20. A
    /// ladder somewhere has loads make a difference; and with a lift there is one to ride on, far from everything.
    /// </summary>
    private static Simulation Plain(int gap, int goal, bool lift)
    {
        var w = new World(MaterialTable.CreateDefault(), HeightEdgeTests.Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(280, 0, 280), stone);
        w.SetSolidBox(new(140, 1, 0), new(140, 3, 280), stone);
        w.SetSolidBox(new(140, 1, 140 + gap), new(140, 3, 140 + gap), 0);
        w.Entities.Spawn("free ladder", new(5, 1, 3));
        var sim = new Simulation(w);
        if (lift) sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(1, 1, w.Materials.Id("wood")), [new(new(2, 1, 275), "low"), new(new(2, 4, 275), "high")]));
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(130, 1, 140));
        sim.Crew.Add(w.EntityDefs["plank"], 1, default, new Int3(140 + goal, 1, 140));
        sim.Crew.Enlist(sim.Spawn("w", new(126, 1, 140)));
        return sim;
    }

    /// <summary>However far it is round the wall: it is brought at once or not picked up at all.</summary>
    [Theory]
    [InlineData(110, 10, false)]
    [InlineData(110, 10, true)]
    [InlineData(90, 60, true)]
    [InlineData(90, 60, false)]
    [InlineData(105, 10, false)]
    [InlineData(70, 10, false)]
    [InlineData(40, 10, false)]
    [InlineData(40, 10, true)]
    public void NobodyPicksUpWhatTheOrderFindsNoWayFor(int gap, int goal, bool lift)
    {
        var sim = Plain(gap, goal, lift);
        var hand = sim.Agents[0];
        int taken = 0;
        bool held = false;
        for (int i = 0; i < 6000 && sim.Crew.Hauls.Count > 0; i++)
        {
            sim.Step();
            bool now = sim.Entities.HeldBy(hand).Any();
            if (now && !held) taken++;
            held = now;
        }
        Assert.InRange(taken, 0, 1);
        Assert.Equal(taken == 1, sim.Crew.Hauls.Count == 0);
        if (gap <= 70) Assert.Equal(1, taken); // within what a search looks at
    }

    /// <summary>From the nearest pile the search does not find the way, from another it does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherPileFromWhichTheWayIsFoundIsFetched(bool lift)
    {
        var sim = Plain(110, 10, lift);
        sim.World.Entities.PlaceInCells(sim.Entities.Create("plank"), new(138, 1, 245));
        for (int i = 0; i < 9000 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
        Assert.Contains(sim.World.Entities.At(new Int3(130, 1, 140)), e => e.Def.Name == "plank");
    }

    /// <summary>Behind several for which the search finds nothing there is one that can be done: it has its turn, in the same look or a later one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatCanBeDoneIsFoundBehindMuchThatCannot(bool turns)
    {
        var sim = Plain(110, 10, lift: false);
        var hand = sim.Agents[0];
        for (int i = 0; i < 6; i++) sim.Crew.Add(sim.World.EntityDefs["plank"], 1, default, new Int3(150, 1, 136 - 4 * i));
        int near = sim.Crew.Add(sim.World.EntityDefs["plank"], 1, default, new Int3(122, 1, 140), priority: -1).Id;
        if (turns)
        {
            hand.TakesTurns = true;
            PlayTurns(sim, hand, 10);
        }
        else for (int i = 0; i < 1500 && sim.Crew.Hauls.Count > 7; i++) sim.Step();
        Assert.Equal(7, sim.Crew.Hauls.Count);
        Assert.DoesNotContain(sim.Crew.Hauls, h => h.Id == near);
    }

    /// <summary>A floor (y 4) with a ladder at x 5 and a lift at x 10 that costs so many points; planks are to go down, and one along the ground.</summary>
    private static Simulation Dear(int price, bool ladder, out Agent hand)
    {
        var w = new World(MaterialTable.CreateDefault(), HeightEdgeTests.Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(30, 0, 6), stone);
        for (int z = 0; z <= 6; z++)
            for (int x = 6; x <= 9; x++) w.SetFace(new(x, 4, z), Axis.Y, stone);
        if (ladder) for (int y = 1; y < 4; y++) w.Entities.Spawn("free ladder", new(5, y, 3));
        var sim = new Simulation(w);
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(1, 1, w.Materials.Id("wood")), [new(new(10, 1, 3), "low"), new(new(10, 4, 3), "high")]));
        sim.Movers.InTurns.RidePoints = (_, _) => price;
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(13, 1, 3));
        w.Entities.PlaceInCells(sim.Entities.Create("stone"), new(15, 1, 3));
        sim.Crew.Add(w.EntityDefs["plank"], 1, new Int3(13, 1, 3), new Int3(7, 4, 3), priority: 1);
        sim.Crew.Add(w.EntityDefs["stone"], 1, new Int3(15, 1, 3), new Int3(20, 1, 3));
        hand = sim.Spawn("w", new(12, 1, 5));
        hand.TakesTurns = true;
        sim.Crew.Enlist(hand);
        return sim;
    }

    private static int PlayTurns(Simulation sim, Agent hand, int turns)
    {
        int taken = 0;
        var held = false;
        void Step()
        {
            sim.Step();
            bool now = sim.Entities.HeldBy(hand).Any(e => e.Def.Name == "plank");
            if (now && !held) taken++;
            held = now;
        }
        sim.EnterTurnMode();
        for (int turn = 0; turn < turns && sim.Crew.HasWork(hand); turn++)
        {
            for (int i = 0; i < 20 && sim.ActiveAgent == hand && sim.Crew.Work(hand); i++)
                for (int k = 0; k < 400 && (hand.Work != null || hand.Moving) && sim.ActiveAgent == hand; k++) Step();
            sim.EndTurn();
            for (int k = 0; k < 200 && sim.ActiveAgent != hand; k++) Step();
        }
        return taken;
    }

    /// <summary>A ride that costs more than somebody ever has: they leave what would need it, and do what else there is. Where a ladder has them ask first, they do not even pick it up.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARideNobodyCanEverPayKeepsNobodyFromTheRest(bool ladder)
    {
        var sim = Dear(1000, ladder, out var hand);
        int taken = PlayTurns(sim, hand, 60);
        Assert.Equal("plank", sim.Crew.Hauls.Single().Good);
        Assert.Contains(sim.World.Entities.At(new Int3(20, 1, 3)), e => e.Def.Name == "stone");
        Assert.False(sim.Crew.HasWork(hand));
        if (ladder) Assert.Equal(0, taken);
        else Assert.InRange(taken, 0, 4);
    }

    /// <summary>One that takes all they have is paid all the same, if need be in the next turn.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARideThatTakesAllPointsIsPaid(bool ladder)
    {
        var sim = Dear(12, ladder, out var hand);
        Assert.Equal(12, hand.MaxActionPoints);
        PlayTurns(sim, hand, 60);
        Assert.Empty(sim.Crew.Hauls);
    }

    /// <summary>Planks each walled in on its own, all nearer than the one that is free; with a ladder the worker asks for the way with the load, without one it does not.</summary>
    [Theory]
    [InlineData(60, false)]
    [InlineData(60, true)]
    [InlineData(300, false)]
    public void HoweverManyCannotBeGotToTheOneThatCanIsFetched(int walledIn, bool ladder)
    {
        var w = new World(MaterialTable.CreateDefault(), HeightEdgeTests.Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(90, 0, 40), stone);
        w.SetSolidBox(new(5, 1, 5), new(64, 3, 34), stone);
        if (ladder) w.Entities.Spawn("free ladder", new(1, 1, 1));
        var sim = new Simulation(w);
        for (int i = 0; i < walledIn; i++)
        {
            Int3 at = new(6 + i % 20 * 3, 1, 5 + i / 20 * 2);
            w.SetSolidBox(at, at + new Int3(0, 2, 0), 0);
            w.SetSolidBox(at + new Int3(1, 0, 0), at + new Int3(1, 2, 0), 0);
            w.SetSolidBox(at with { Z = at.Z - 1 }, at + new Int3(1, 2, -1), stone);
            w.Entities.PlaceInCells(sim.Entities.Create("plank"), at);
        }
        w.SetSolidBox(new(5, 1, 4), new(64, 3, 4), stone);
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(88, 1, 38));
        sim.Crew.Add(w.EntityDefs["plank"], 1, default, new Int3(2, 1, 20));
        sim.Crew.Enlist(sim.Spawn("w", new(3, 1, 20)));
        for (int i = 0; i < 8000 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
    }

    /// <summary>What is left alone for long is in the file too.</summary>
    [Fact]
    public void AFileKeepsWhatIsLeftAloneForLong()
    {
        var w = new World(MaterialTable.CreateDefault(), HeightEdgeTests.Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(70, 0, 5), stone);
        var sim = new Simulation(w);
        for (int i = 0; i < 60; i++)
        {
            w.SetSolidBox(new(5 + i, 1, 1), new(5 + i, 3, 3), stone);
            w.SetSolidBox(new(5 + i, 1, 2), new(5 + i, 3, 2), 0);
            w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(5 + i, 1, 2));
        }
        w.SetSolidBox(new(4, 1, 1), new(4, 3, 3), stone);
        w.SetSolidBox(new(65, 1, 1), new(65, 3, 3), stone);
        sim.Crew.Add(w.EntityDefs["plank"], 1, default, new Int3(2, 1, 4));
        sim.Crew.Enlist(sim.Spawn("w", new(1, 1, 4)));
        for (int i = 0; i < 60 * Simulation.MaterialInterval; i++) sim.Step();
        Assert.Contains(sim.Crew.Workers[0].Avoid, a => a.Steps > 50);
        var loaded = HeightEdgeTests.LoadedAs(sim);
        for (int i = 0; i < 600; i++)
        {
            sim.Step();
            loaded.Step();
        }
        Assert.Equal(HeightEdgeTests.Save(sim), HeightEdgeTests.Save(loaded));
    }
}
