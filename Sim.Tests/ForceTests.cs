using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class ForceTests
{
    private static World Room()
    {
        var defs = Defs();
        defs.Add(new EntityDef("chair") { BlocksMovement = true, Weight = 6 });
        defs.Add(new EntityDef("range") { BlocksMovement = true, Weight = 90 });
        defs.Add(new EntityDef("piano") { BlocksMovement = true, Weight = 200, Size = new(2, 1, 1) });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        for (int z = 0; z < Size; z++)
        for (int y = 1; y <= 4; y++)
            if (z != DoorZ || y >= 3) w.SetFace(new(WallX, y, z), Axis.X, w.Materials.Id("brick"));
        return w;
    }

    private static Simulation Make(World? w = null)
    {
        var sim = NewSim(w ?? Room());
        sim.Falls.Enabled = true;
        sim.Forces.Register(new Force("unrest") { Lifts = 20, Reach = 6 });
        return sim;
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    [Fact]
    public void ItLiftsCarriesAndDrops_WithinItsStrengthAndReach()
    {
        var sim = Make();
        var w = sim.World;
        Int3 here = new(5, 1, 5);
        var chair = w.Entities.Spawn("chair", new(4, 1, 8))!;
        var log = new List<ForceNewsKind>();
        sim.Forces.Happened += n => log.Add(n.Kind);
        Assert.Equal(Reason.TooHeavy, sim.Forces.Lift("unrest", here, w.Entities.Spawn("range", new(7, 1, 7))!));
        Assert.Equal(Reason.OutOfReach, sim.Forces.Lift("unrest", here, w.Entities.Spawn("chair", new(5, 1, 20))!));
        Assert.Equal(Reason.None, sim.Forces.Lift("unrest", here, chair, 2));
        Steps(sim, 30);
        Assert.True(sim.Forces.Of(chair)!.Offset.Y > 0);
        Steps(sim, 120);
        Assert.Equal(new Int3(4, 3, 8), chair.Cell); // it hangs, and does not fall
        Assert.Equal(Reason.None, sim.Forces.Carry("unrest", here, chair, new(8, 2, 4)));
        Steps(sim, 600);
        Assert.Equal(new Int3(8, 2, 4), chair.Cell);
        Assert.True(sim.Forces.Drop(chair));
        Steps(sim, 120);
        Assert.Equal(1, chair.Cell.Y);
        Assert.Equal(EntityPlacement.Cells, chair.Placement);
        Assert.Empty(sim.Forces.All);
        Assert.Equal([ForceNewsKind.Lifted, ForceNewsKind.Arrived, ForceNewsKind.Arrived, ForceNewsKind.Dropped], log);
    }

    [Fact]
    public void ThingsGoThroughTheDoorway_NotThroughWallsOrPeople()
    {
        var sim = Make();
        sim.Forces.Register(new Force("far") { Reach = 40 });
        var chair = sim.World.Entities.Spawn("chair", new(8, 1, 12))!;
        Assert.Equal(Reason.None, sim.Forces.Carry("far", new Int3(9, 1, 9), chair, new(12, 1, 12)));
        bool doorway = false;
        for (int i = 0; i < 1500 && sim.Forces.Of(chair)!.Goal != null; i++) { sim.Step(); doorway |= chair.Cell is { X: WallX, Z: DoorZ } || chair.Cell.Y > 4; }
        Assert.Equal(new Int3(12, 1, 12), chair.Cell);
        Assert.True(doorway);
        // Somebody steps into its way.
        var news = new List<ForceNewsKind>();
        sim.Forces.Happened += n => news.Add(n.Kind);
        for (int z = 0; z < Size; z++) for (int y = 1; y < 8; y++) if (z != 12 || y > 2) sim.World.SetSolid(new(15, y, z), sim.World.Materials.Id("stone"));
        Assert.Equal(Reason.None, sim.Forces.Carry("far", new Int3(9, 1, 9), chair, new(18, 1, 12)));
        sim.Spawn("Ann", new(15, 1, 12));
        Steps(sim, 300);
        Assert.Contains(ForceNewsKind.Stuck, news);
        Assert.Equal(14, chair.Cell.X);
    }

    [Fact]
    public void ItThrowsAtPeople_AndWhoTakesTheThingHasIt()
    {
        var sim = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 9));
        var chair = sim.World.Entities.Spawn("chair", new(5, 1, 4))!;
        var hits = new List<FlightNews>();
        sim.Flights.Happened += n => { if (n.Kind == FlightNewsKind.HitAgent) hits.Add(n); };
        Assert.Equal(Reason.None, sim.Forces.Lift("unrest", new Int3(5, 1, 5), chair));
        Steps(sim, 60);
        Assert.Equal(Reason.None, sim.Forces.Throw("unrest", new Int3(5, 1, 5), chair, ann));
        Steps(sim, 180);
        Assert.Same(ann, Assert.Single(hits).Agent);
        Assert.Equal("unrest", hits[0].Cause);

        var coin = sim.World.Entities.Spawn("coin", new(5, 1, 6))!;
        ForceNewsKind? last = null;
        sim.Forces.Happened += n => last = n.Kind;
        sim.Forces.Lift("unrest", new Int3(5, 1, 5), coin);
        Steps(sim, 5);
        Assert.True(sim.World.Entities.GiveTo(ann, coin));
        Steps(sim, 2);
        Assert.Equal(ForceNewsKind.Lost, last);
        Assert.Null(sim.Forces.Of(coin));
    }

    [Fact]
    public void ItComesFromAGhost_AndGoesWithIt()
    {
        var sim = Make();
        var g = sim.Spawn("g", new(5, 1, 5));
        var chair = sim.World.Entities.Spawn("chair", new(5, 1, 7))!;
        sim.Forces.Lift("unrest", g, chair, 2);
        Steps(sim, 120);
        Assert.Equal(3, chair.Cell.Y);
        sim.Teleport(g, new(20, 1, 20));
        Steps(sim, 120);
        Assert.Equal(1, chair.Cell.Y);
        Assert.Null(sim.Forces.Of(chair));
        // And from a thing, that is burnt.
        var urn = sim.World.Entities.Spawn("coin", new(5, 1, 6))!;
        sim.Forces.Lift("unrest", urn, chair, 2);
        Steps(sim, 120);
        Assert.Equal(3, chair.Cell.Y);
        sim.World.Entities.Remove(urn);
        sim.Despawn(g);
        Steps(sim, 120);
        Assert.Equal(1, chair.Cell.Y);
    }

    [Fact]
    public void ItSlamsDoorsAndPlaysWhatItWasTaught()
    {
        var sim = Make();
        var door = Door(sim.World);
        Int3 near = new(9, 1, 5);
        var noises = new List<Noise>();
        sim.NoiseEmitted += noises.Add;
        Assert.Equal(Reason.None, sim.Forces.Use("unrest", near, door, VerbNames.Open));
        Assert.True(door.IsOpen);
        Assert.Empty(noises);
        Assert.Equal(Reason.None, sim.Forces.Use("unrest", near, door, VerbNames.Close, hard: true));
        Assert.False(door.IsOpen);
        Assert.Single(noises);
        door.Set(StateKeys.Locked, true);
        Assert.Equal(Reason.Locked, sim.Forces.Use("unrest", near, door, VerbNames.Open));
        var piano = sim.World.Entities.Spawn("piano", new(7, 1, 8))!;
        Assert.Equal(Reason.UnknownVerb, sim.Forces.Use("unrest", near, piano, "play"));
        sim.Forces.Teach("play", (_, e) => { e.Set("playing", true); return true; });
        string? verb = null;
        sim.Forces.Happened += n => verb = n.Verb;
        Assert.Equal(Reason.None, sim.Forces.Use("unrest", near, piano, "play"));
        Assert.Equal("play", verb);
        Assert.True(piano.Get("playing").AsBool);
        noises.Clear();
        Assert.Equal(Reason.None, sim.Forces.Shake("unrest", near, piano, 90));
        Steps(sim, 45);
        Assert.InRange(sim.Forces.Of(piano)!.Shakes, 40, 50);
        Steps(sim, 60);
        Assert.Null(sim.Forces.Of(piano));
        Assert.Equal(3, noises.Count);
    }

    [Fact]
    public void WhileThePlayerThinksItHangsStill()
    {
        var sim = Make();
        sim.Spawn("Ann", new(3, 1, 3));
        var chair = sim.World.Entities.Spawn("chair", new(5, 1, 7))!;
        sim.EnterTurnMode();
        sim.Forces.Lift("unrest", new Int3(5, 1, 5), chair, 2);
        Steps(sim, 200);
        Assert.Equal(1, chair.Cell.Y);
        Assert.Equal(default, sim.Forces.Of(chair)!.Offset);
        sim.LeaveTurnMode();
        Steps(sim, 120);
        Assert.Equal(3, chair.Cell.Y);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomPlayWithSavesGoesOnAlike(int seed)
    {
        var random = new Random(seed);
        var sim = Make();
        var defs = sim.World.Entities.Defs;
        for (int i = 0; i < 5; i++) sim.World.Entities.Spawn(i % 2 == 0 ? "chair" : "coin", new(3 + 3 * i, 1, 6 + i));
        sim.Spawn("Ann", new(5, 1, 9));
        sim.Spawn("Bo", new(13, 1, 9));
        sim.Forces.Register(new Force("far") { Reach = 30, Speed = 2600 });
        var copy = sim;
        for (int turn = 0; turn < 60; turn++)
        {
            int kind = random.Next(8), which = random.Next(5), who = random.Next(2), x = random.Next(Size), y = random.Next(1, 5), z = random.Next(Size), ticks = random.Next(1, 40);
            foreach (var s in ReferenceEquals(copy, sim) ? new[] { sim } : [sim, copy])
            {
                var things = s.World.Entities.All.ToList();
                if (things.Count > 0)
                {
                    var e = things[which % things.Count];
                    var a = s.Agents[who];
                    switch (kind)
                    {
                        case 0: case 1: s.Forces.Carry("far", a, e, new(x, y, z)); break;
                        case 2: s.Forces.Lift("far", new Int3(x, y, z), e, y); break;
                        case 3: s.Forces.Throw("far", a, e, s.Agents[1 - who]); break;
                        case 4: s.Forces.Drop(e); break;
                        case 5: s.Forces.Shake("far", a, e, ticks * 5); break;
                        case 6: s.OrderMove(a, new(x, 1, z)); break;
                        case 7: s.World.Entities.GiveTo(a, e); break;
                    }
                }
                Steps(s, ticks);
            }
            if (!ReferenceEquals(copy, sim)) Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(copy.World));
            if (turn % 6 != 5) continue;
            copy = NewSim(new World(MaterialTable.CreateDefault(), defs));
            WorldSerializer.LoadInto(copy.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
            copy.Forces.Register(sim.Forces.Find("far")!);
            copy.Forces.Register(sim.Forces.Find("unrest")!);
        }
    }

    [Fact]
    public void DamagedOnesAreRefused_AndWithoutForcesThereIsNoBlock()
    {
        var sim = Make();
        var chair = sim.World.Entities.Spawn("chair", new(5, 1, 7))!;
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "forces");
        sim.Forces.Carry("unrest", new Int3(5, 1, 5), chair, new(8, 3, 5));
        Steps(sim, 20);
        Assert.InRange(BlockDamage.Try(sim.World, "forces"), 20, 10000);
        Assert.Throws<ArgumentException>(() => sim.Forces.Register(new Force("")));
        Assert.Throws<ArgumentException>(() => sim.Forces.Register(new Force("x") { Speed = 0 }));
        Assert.Throws<ArgumentException>(() => sim.Forces.Lift("unknown", new Int3(5, 1, 5), chair));
    }

    [Fact]
    public void WhatRollsCanBeTaken_AndDoesNotRollWhileItHangs()
    {
        var w = Room();
        w.Entities.Defs.Add(new EntityDef("ball") { Weight = 5, Rolls = new RollRules() });
        var sim = Make(w);
        sim.Forces.Register(new Force("far") { Lifts = 50, Reach = 40 });
        var ball = w.Entities.Spawn("ball", new(3, 1, 5))!;
        sim.Step();
        var log = new List<ForceNewsKind>();
        sim.Forces.Happened += n => log.Add(n.Kind);
        Assert.True(sim.Rolling.Push(ball, new(1, 0, 0), 3000));
        Steps(sim, 15);
        Assert.NotNull(sim.Rolling.Of(ball));
        Assert.Equal(Reason.None, sim.Forces.Lift("far", new Int3(5, 1, 8), ball, 3));
        Assert.Null(sim.Rolling.Of(ball));
        Int3 up = ball.Cell + new Int3(0, 3, 0);
        Steps(sim, 60);
        w.SetSolid(ball.Cell + new Int3(1, -1, 0), w.Materials.Id("wood")); // something changes beside it
        Assert.False(sim.Rolling.Push(ball, new(1, 0, 0), 3000));
        Steps(sim, 240);
        Assert.Equal((up, 0), (ball.Cell, sim.Rolling.Count));
        Assert.Equal([ForceNewsKind.Lifted, ForceNewsKind.Arrived], log);
        Assert.True(sim.Forces.Drop(ball));
        Steps(sim, 240);
        Assert.Equal(1, ball.Cell.Y);
        Assert.True(sim.Rolling.Push(ball, new(0, 0, 1), 3000));
    }

    /// <summary>What flies was only brought into being in the step in which a force let go, and then began a tick later than in a game where somebody listened to it.</summary>
    [Fact]
    public void WhatAForceLosesInAStepFallsOnTheSameTicks_WhoeverHasAskedForFlights()
    {
        var sim = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        var chair = sim.World.Entities.Spawn("chair", new(4, 1, 8))!;
        Assert.Equal(Reason.None, sim.Forces.Lift("unrest", ann, chair, 3));
        Steps(sim, 200);
        var into = Make(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        WorldSerializer.LoadInto(into.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        into.Flights.Happened += _ => { };
        foreach (var s in new[] { sim, into }) s.TakeOut(s.Agents[0]); // the force is gone with it
        for (int i = 0; i < 120; i++)
        {
            Steps(sim, 1); Steps(into, 1);
            Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(into.World));
        }
        Assert.Equal((EntityPlacement.Cells, 1), (chair.Placement, chair.Cell.Y));
    }
}
