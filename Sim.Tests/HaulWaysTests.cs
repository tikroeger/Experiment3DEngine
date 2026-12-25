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

    private static int PlayTurns(Simulation sim, Agent hand, int turns, bool always = false)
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
        if (sim.Mode != TimeMode.TurnBased) sim.EnterTurnMode();
        for (int turn = 0; turn < turns && (always || sim.Crew.HasWork(hand)); turn++)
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

    // ---- waiting ----

    /// <summary>Planks walled in one by one in a block from x 5, wanted from anywhere by the first haul, and coal of its own in a cell (3, 1, 6) that is still open.</summary>
    internal static Simulation Walled(int planks)
    {
        var w = new World(MaterialTable.CreateDefault(), HeightEdgeTests.Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(70, 0, 60), stone);
        w.SetSolidBox(new(5, 1, 4), new(66, 3, 56), stone);
        var sim = new Simulation(w);
        for (int i = 0; i < planks; i++)
        {
            Int3 at = new(6 + i % 30 * 2, 1, 5 + i / 30 * 2);
            w.SetSolidBox(at, at + new Int3(0, 2, 0), 0);
            w.Entities.PlaceInCells(sim.Entities.Create("plank"), at);
        }
        sim.Crew.Add(w.EntityDefs["plank"], 1, default, new Int3(1, 1, 2));
        sim.Crew.Enlist(sim.Spawn("w", new(2, 1, 20)));
        return sim;
    }

    /// <summary>
    /// Something urgent for which there is a single stone, in a cell or in a box, that is shut in for a second. Ticks until it is brought, from when it is wanted: by a haul from that place or from anywhere, or for a building.
    /// </summary>
    internal static int UrgentCoal(Simulation sim, Int3 at, string wanted = "from there")
    {
        var w = sim.World;
        ushort stone = w.Materials.Id("stone");
        void Wall(ushort what)
        {
            foreach (var d in new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1), new(1, 0, 1), new(1, 0, -1), new(-1, 0, 1), new(-1, 0, -1) })
                w.SetSolidBox(at + d, at + d + new Int3(0, 2, 0), what);
        }
        if (wanted == "from any box")
        {
            w.EntityDefs.Add(new EntityDef("box") { BlocksMovement = true });
            sim.Machines.Add(new MachineDef("box") { Slots = 1 });
            Assert.Equal(1, sim.Machines.Put(sim.Entities.Spawn("box", at)!, w.EntityDefs["stone"], 1));
        }
        else w.Entities.PlaceInCells(sim.Entities.Create("stone"), at);
        Wall(stone);
        Func<bool> done;
        if (wanted == "for a building")
        {
            sim.Building.Add(new BuildDef("post", BuildForm.Stands, "drum") { Cost = [new("stone", 1)] });
            Assert.True(sim.Building.Build(new BuildOrder(new BuildItem("post", new(1, 1, 30))) { AsPlan = true, Priority = 9 }).Ok);
            done = () => sim.Building.Sites.Count == 0;
        }
        else
        {
            int id = sim.Crew.Add(w.EntityDefs["stone"], 1, wanted == "from there" ? at : default(HaulPlace), new Int3(1, 1, 30), priority: 9).Id;
            done = () => sim.Crew.HaulById(id) == null;
        }
        int ticks = 0;
        for (; ticks < 20_000 && !done(); ticks++)
        {
            if (ticks == 60) Wall(0);
            sim.Step();
        }
        return ticks;
    }

    /// <summary>However much a worker leaves alone, what is wanted from one place, and only shut in for a moment, is fetched as soon as with nothing else about.</summary>
    [Theory]
    [InlineData("from there")]
    [InlineData("from anywhere")]
    [InlineData("from any box")]
    [InlineData("for a building")]
    public void ManyPlacesLeftAloneDoNotMakeWhatIsUrgentWait(string wanted)
    {
        int Ticks(int planks)
        {
            var sim = Walled(planks);
            for (int i = 0; i < 9000; i++) sim.Step();
            return UrgentCoal(sim, new(2, 1, 40), wanted);
        }
        int few = Ticks(1);
        Assert.InRange(Ticks(300), 0, few + 2 * 50 * Simulation.MaterialInterval);
    }

    /// <summary>
    /// Several goods of which there are only heaps nobody gets to, few of each or many: they do not take all the time between them, and what comes after them has its turn. (It has not if each good waits only for
    /// its own places.)
    /// </summary>
    [Theory]
    [InlineData(2, 30)]
    [InlineData(20, 5)]
    [InlineData(6, 15)]
    public void SeveralGoodsNobodyGetsToLeaveTimeForTheRest(int goods, int heaps)
    {
        var sim = Walled(0);
        var w = sim.World;
        sim.Crew.Cancel(sim.Crew.Hauls[0]);
        for (int i = 0; i < goods * heaps; i++)
        {
            if (i < goods)
            {
                w.EntityDefs.Add(new EntityDef("good " + i) { Carriable = true, Weight = 1 });
                sim.Crew.Add(w.EntityDefs["good " + i], 1, default, new Int3(1, 1, 2 + i), priority: 1);
            }
            Int3 at = new(6 + i % 30 * 2, 1, 5 + i / 30 * 2);
            w.SetSolidBox(at, at + new Int3(0, 2, 0), 0);
            w.Entities.PlaceInCells(sim.Entities.Create("good " + i % goods), at);
        }
        w.Entities.PlaceInCells(sim.Entities.Create("stone"), new(2, 1, 50));
        sim.Crew.Add(w.EntityDefs["stone"], 1, default, new Int3(1, 1, 30));
        for (int i = 0; i < 15_000 && sim.Crew.Hauls.Count > goods; i++) sim.Step();
        Assert.Equal(goods, sim.Crew.Hauls.Count);
    }

    /// <summary>Nor if it is wanted from a place that has been left alone for long because of a haul from anywhere.</summary>
    [Fact]
    public void AHaulThatNamesItsPlaceDoesNotWaitForThoseFromAnywhere()
    {
        var sim = Walled(300);
        for (int i = 0; i < 9000; i++) sim.Step();
        var hand = sim.Crew.Workers[0];
        var place = hand.Avoid.Where(a => a.Kind == CrewTask.None).MaxBy(a => a.Steps);
        Assert.True(place.Steps > 100);
        var cell = place.Source.Cell!.Value;
        sim.World.SetSolidBox(new(3, 1, cell.Z), new(cell.X, 3, cell.Z), 0);
        sim.Crew.Add(sim.World.EntityDefs["plank"], 1, cell, new Int3(1, 1, cell.Z), priority: 9);
        for (int i = 0; i < 20 * Simulation.MaterialInterval; i++) sim.Step();
        Assert.Equal((CrewTask.Haul, 2), (hand.Task, hand.TaskId));
    }

    /// <summary>Block version 1 has the same form. What is avoided for longer than it knew is damage there.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(300, false)]
    public void AnOlderBlockLoads(int planks, bool good)
    {
        var sim = Walled(planks);
        for (int i = 0; i < 3000; i++) sim.Step();
        var block = sim.World.CollectState().Single(b => b.Key == "crew");
        Assert.Equal(2, block.Version);
        void Read(int version)
        {
            using var r = new BinaryReader(new MemoryStream(block.Bytes));
            Crew.Check(sim.World, r, version);
        }
        Read(2);
        if (good) Read(1);
        else Assert.Throws<InvalidDataException>(() => Read(1));
    }

    // ---- rides with a price, with no ladder about ----

    /// <summary>What a ride nobody can pay would be needed for stays where it is, in the box or in its cell, and is brought when the ride has become cheap.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingIsTakenOutForARideNobodyCanPay(bool box)
    {
        var sim = PlantWorld.New();
        var w = sim.World;
        for (int z = 1; z < 8; z++)
            for (int x = 11; x < 15; x++) w.SetFace(new(x, 4, z), Axis.Y, w.Materials.Id("stone"));
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(1, 1, w.Materials.Id("wood")), [new(new(10, 1, 3), "low"), new(new(10, 4, 3), "high")]));
        int price = 1000;
        sim.Movers.InTurns.RidePoints = (_, _) => price;
        var ore = sim.Good("ore");
        Int3 at = new(5, 1, 5);
        HaulPlace from = at;
        Entity? chest = null;
        if (box)
        {
            from = chest = sim.Entities.Spawn("box", at)!;
            Assert.Equal(20, sim.Machines.Put(chest, ore, 20));
        }
        else sim.Entities.LayDown(ore, 20, at);
        int There() => chest != null ? sim.Machines.CountOf(chest, ore) : w.Entities.At(at).Where(e => e.Def == ore).Sum(w.Entities.CountOf);
        var hand = sim.Spawn("w", new(6, 1, 7));
        hand.TakesTurns = true;
        sim.Crew.Enlist(hand);
        sim.Crew.Add(ore, 2, from, new Int3(12, 4, 3));
        PlayTurns(sim, hand, 20, always: true);
        Assert.Equal(20, There());
        Assert.Empty(sim.Entities.HeldBy(hand));
        price = 2;
        PlayTurns(sim, hand, 30, always: true);
        Assert.Empty(sim.Crew.Hauls);
        Assert.Equal(18, There());
    }

    // ---- many for which a search gives up ----

    /// <summary>So many hauls to behind the wall, too far for a search, and a last one that can be done.</summary>
    internal static Simulation ManyFar(int hauls, int hands)
    {
        var sim = Plain(110, 10, lift: false);
        for (int i = 1; i < hauls; i++) sim.Crew.Add(sim.World.EntityDefs["plank"], 1, default, new Int3(150 + i / 30 * 3, 1, 139 - i % 30));
        sim.Crew.Add(sim.World.EntityDefs["plank"], 1, default, new Int3(122, 1, 140), priority: -1);
        for (int i = 1; i < hands; i++) sim.Crew.Enlist(sim.Spawn("w" + i, new(126, 1, 140 + i)));
        return sim;
    }

    [Theory]
    [InlineData(25, 1)]
    [InlineData(80, 1)]
    [InlineData(40, 12)]
    public void HoweverManyAreTooFarTheOneThatCanBeDoneIsDone(int hauls, int hands)
    {
        var sim = ManyFar(hauls, hands);
        for (int i = 0; i < 5000 && sim.Crew.Hauls.Count > hauls; i++) sim.Step();
        Assert.Equal(hauls, sim.Crew.Hauls.Count);
    }
}
