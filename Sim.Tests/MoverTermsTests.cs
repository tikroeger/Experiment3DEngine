using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Movers and falls with the game's terms for verbs, and in the news of who did what.</summary>
public class MoverTermsTests
{
    private const string Call = MoverSim.CallVerb;

    /// <summary>The lift with a room upstairs, at x from 12 on, behind a wall with a door at z = 5; and a lever downstairs that calls the lift up.</summary>
    private static (Simulation Sim, Mover Lift, Entity Door, Entity Lever) House()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        for (int z = 0; z <= 20; z++)
        for (int y = 6; y <= 7; y++)
            if (z != 5) w.SetFace(new(12, y, z), Axis.X, brick);
        var door = w.Entities.SpawnOnFace("door", new(12, 6, 5), Axis.X)!;
        w.SetFace(new(3, 1, 5), Axis.X, brick);
        w.SetFace(new(3, 2, 5), Axis.X, brick);
        var lever = w.Entities.SpawnOnFace("lever", new(3, 2, 5), Axis.X)!;
        lever.Set("mover", "lift");
        lever.Set("stop", "up");
        return (sim, lift, door, lever);
    }

    private static readonly Int3 Room = new(15, 6, 5);

    // ---- who did it ----

    [Fact]
    public void WhatACalledLiftCarriesIsMovedByNobody()
    {
        var (sim, lift, _, lever) = House();
        var w = sim.World;
        var crate = w.Entities.Spawn("crate", new(6, 1, 5))!;
        var a = sim.Spawn("a", new(3, 1, 5));
        var moved = new List<EntityChange>();
        w.Entities.Changed += change => moved.Add(change);
        sim.Movers.Arrived += (_, _) => crate.Set("seen", true);
        Assert.Equal(InteractResult.Done, sim.Interact(a, lever, Call));
        Until(sim, () => lift.CurrentStop == "up");
        sim.Step();
        Assert.Equal(6, crate.Cell.Y);
        Assert.Contains(moved, c => c.Entity == crate && c.Kind == EntityChangeKind.Moved);
        Assert.Contains(moved, c => c.Entity == crate && c.Key == "seen");
        Assert.All(moved, c => Assert.Null(c.By));
    }

    [Fact]
    public void WhatFallsBecauseOfSomebodyIsMovedByNobodyButWhatTheyDidIsTheirs()
    {
        var w = Floor();
        w.Entities.Defs.Add(new EntityDef("trap") { Verbs = new VerbDef[] { new("spring", 0, 0) } });
        w.SetSolid(new(8, 5, 5), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        sim.Falls.Enabled = true;
        var crate = w.Entities.Spawn("crate", new(8, 6, 5))!;
        var trap = w.Entities.Spawn("trap", new(3, 1, 5))!;
        sim.Verbs.Register("spring", (s, _, t, _) =>
        {
            s.World.SetSolid(new(8, 5, 5), MaterialTable.Air);
            t.Set("sprung", true);
            return true;
        });
        var a = sim.Spawn("a", new(2, 1, 5));
        var news = new List<EntityChange>();
        w.Entities.Changed += news.Add;
        Assert.Equal(InteractResult.Done, sim.Interact(a, trap, "spring"));
        Until(sim, () => crate.Cell.Y == 1 && !sim.Falls.IsFalling(crate));
        Assert.Same(a, Assert.Single(news, c => c.Entity == trap).By);
        var fallen = news.Where(c => c.Entity == crate).ToList();
        Assert.NotEmpty(fallen);
        Assert.All(fallen, c => Assert.Null(c.By));
    }

    // ---- the button ----

    [Fact]
    public void AMenuKnowsWhetherTheLiftRuns()
    {
        var (sim, lift, _, lever) = House();
        var a = sim.Spawn("a", new(3, 1, 5));
        Assert.True(sim.ActionOn(a, lever, Call).Possible);
        sim.Movers.Stop(lift);
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, lever, Call).Refusal);
        Assert.NotEqual(InteractResult.Done, sim.Interact(a, lever, Call));
        sim.Movers.Start(lift);
        lever.Set("stop", "attic");
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, lever, Call).Refusal);
        lever.Set("stop", "");
        Assert.Equal(InteractResult.Done, sim.Interact(a, lever, Call)); // to the next stop, whichever that is
        lever.Set("mover", "none");
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, lever, Call).Refusal);
        lever.Set("mover", "lift");
        Until(sim, () => lift.CurrentStop == "up");
    }

    [Fact]
    public void TheGamesTermsHoldForTheButton()
    {
        var (sim, lift, _, lever) = House();
        var a = sim.Spawn("a", new(3, 1, 5));
        var b = sim.Spawn("b", new(3, 1, 4));
        sim.Verbs.SetTerms("lever", Call, new VerbTerms
        {
            Label = (s, use) => "Call the lift to " + use.Target.Get("stop").AsText,
            Refusal = (s, use) => use.Agent == b ? Reason.Locked.Saying("staff only") : Reason.None,
            Cost = (s, use, usual) => usual with { ActionPoints = 3 },
        });
        var action = sim.ActionOn(a, lever, Call);
        Assert.Equal("Call the lift to up", action.Label);
        Assert.Equal(3, action.Cost.ActionPoints);
        Assert.Equal("staff only", sim.ActionOn(b, lever, Call).Refusal.Text);
        Assert.Equal(Reason.Locked, sim.OrderInteract(b, lever, Call).Why);
        Assert.NotEqual(InteractResult.Done, sim.Interact(b, lever, Call));
        Run(sim, 60);
        Assert.Equal("down", lift.CurrentStop);

        sim.EnterTurnMode();
        while (sim.ActiveAgent != a) sim.EndTurn();
        int points = a.ActionPoints;
        Assert.True(sim.OrderInteract(a, lever, Call));
        Until(sim, () => a.Work == null);
        Assert.Equal(points - 3, a.ActionPoints);
        sim.LeaveTurnMode();
        Until(sim, () => lift.CurrentStop == "up");
    }

    // ---- the way ----

    [Fact]
    public void WhoMayNotOpenADoorBeyondTheLiftIsToldSoBeforehand()
    {
        var (sim, lift, door, _) = House();
        var a = sim.Spawn("a", new(4, 1, 8));
        var b = sim.Spawn("b", new(4, 1, 9));
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (_, use) => use.Agent == b ? Reason.Refused.Saying("not she") : Reason.None });
        Assert.Equal(Reason.Unreachable, sim.PreviewMove(b, Room, out _).Why);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(b, Room).Why);
        Assert.True(sim.PreviewMove(b, new(10, 6, 5), out var near));
        Assert.Same(lift, near!.Ride!.Mover);
        Assert.True(sim.PreviewMove(a, Room, out var route));
        Assert.Equal(Room, route!.Ride!.Then!.Cells[^1]);
        Assert.True(sim.OrderMove(a, Room));
        Until(sim, () => a.Cell == Room && !a.Moving);
        Assert.True(door.IsOpen);
    }

    [Fact]
    public void ADoorRefusedDuringTheRideEndsTheTripAtTheTop()
    {
        var (sim, lift, _, _) = House();
        var a = sim.Spawn("a", new(4, 1, 8));
        bool shut = false;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (_, _) => shut ? Reason.Refused : Reason.None });
        var failed = new List<Reason>();
        sim.Movers.TripFailed += (_, _, why) => failed.Add(why);
        Assert.True(sim.OrderMove(a, Room));
        Until(sim, () => !lift.InGrid);
        shut = true;
        Until(sim, () => sim.Movers.TripOf(a) == null);
        sim.Step();
        Assert.Equal(new[] { Reason.Unreachable }, failed);
        Assert.Equal(6, a.Cell.Y);
    }

    [Fact]
    public void TermsThatFailEndThatTripOnlyAndAreHeardOfOnce()
    {
        var (sim, lift, _, _) = House();
        var w = sim.World;
        // A second lift that somebody else rides meanwhile, and a slow block that never rests.
        var slow = sim.Movers.Add(new MoverSpec("slow", MoverBody.Block(new(1, 1, 1), w.Materials.Id("wood")),
            new MoverPoint[] { new(new(1, 1, 22), "west"), new(new(22, 1, 22), "east") }) { Schedule = MoverSchedule.BackAndForth, Speed = 100 })!;
        Until(sim, () => !slow.InGrid);
        var other = sim.Movers.Add(new MoverSpec("other", MoverBody.Platform(2, 2, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(6, 1, 15), "down"), new(new(6, 6, 15), "up") }))!;
        var a = sim.Spawn("a", new(4, 1, 5));
        var b = sim.Spawn("b", new(4, 1, 15));
        bool broken = false;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (_, use) => broken && use.Agent == a ? throw new InvalidOperationException("terms") : Reason.None });
        broken = true;
        Assert.Throws<InvalidOperationException>(() => sim.PreviewMove(a, Room, out _));
        Assert.Throws<InvalidOperationException>(() => sim.OrderMove(a, Room));
        Assert.Null(sim.UnderWayTo(a));
        broken = false;
        Assert.True(sim.OrderMove(a, Room));
        Assert.True(sim.OrderMove(b, new(9, 6, 15)));
        Until(sim, () => !lift.InGrid);
        broken = true;
        int heard = 0, ticks = 0;
        for (; ticks < 3000 && (b.Cell != new Int3(9, 6, 15) || b.Moving); ticks++)
        {
            var before = slow.Position;
            try { sim.Step(); }
            catch (InvalidOperationException e) when (e.Message == "terms") { heard++; }
            Assert.NotEqual(before, slow.Position); // nobody's tick is lost
        }
        Assert.Equal(1, heard);
        Assert.Null(sim.Movers.TripOf(a));
        Assert.Equal(6, a.Cell.Y);
        Assert.Equal(new Int3(9, 6, 15), b.Cell);
        broken = false;
        Assert.True(sim.OrderMove(a, Room));
        Until(sim, () => a.Cell == Room && !a.Moving);
    }

    [Fact]
    public void AnOrderGivenFromTheTermsForADoorDoesNotUpsetTheSearch()
    {
        var (sim, lift, _, _) = House();
        var a = sim.Spawn("a", new(4, 1, 8));
        var b = sim.Spawn("b", new(4, 1, 9));
        // A pen nobody gets into: the search for a way there ends with everything else written off.
        ushort brick = sim.World.Materials.Id("brick");
        for (int y = 1; y <= 2; y++)
        foreach (var (at, axis) in new[] { (new Int3(20, y, 22), Axis.X), (new(21, y, 22), Axis.X), (new(20, y, 22), Axis.Z), (new(20, y, 23), Axis.Z) })
            sim.World.SetFace(at, axis, brick);
        Assert.True(sim.PreviewMove(a, Room, out var expected));
        int orders = 0;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms
        {
            Refusal = (s, use) =>
            {
                if (use.Agent != a) return Reason.None;
                orders++;
                Assert.True(s.OrderMove(b, new(10, 6, 9)));
                Assert.Equal(Reason.Unreachable, s.OrderMove(b, new(20, 1, 22)).Why);
                return Reason.None;
            },
        });
        Assert.True(sim.PreviewMove(a, Room, out var route));
        Assert.True(orders > 0);
        Assert.Equal(expected!.Cells, route!.Cells);
        Assert.Equal(expected.Ride!.Then!.Cells, route.Ride!.Then!.Cells);
        Assert.True(sim.OrderMove(a, Room));
        Until(sim, () => a.Cell == Room && !a.Moving);
    }

    // ---- falls ----

    [Fact]
    public void NobodyIsPushedThroughAShutDoorByWhatFallsOnThem()
    {
        var w = Floor();
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 2; y++)
        {
            w.SetFace(new(6, y, 5), Axis.X, brick);
            w.SetFace(new(5, y, 5), Axis.Z, brick);
            w.SetFace(new(5, y, 6), Axis.Z, brick);
        }
        var door = w.Entities.SpawnOnFace("door", new(5, 1, 5), Axis.X)!;
        w.SetSolid(new(5, 5, 5), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        sim.Falls.Enabled = true;
        int asked = 0;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (_, _) => { asked++; return Reason.None; } });
        var a = sim.Spawn("a", new(5, 1, 5));
        var crate = w.Entities.Spawn("crate", new(5, 6, 5))!;
        w.SetSolid(new(5, 5, 5), MaterialTable.Air);
        Run(sim, 200);
        Assert.Equal(new Int3(5, 1, 5), a.Cell);
        Assert.False(door.IsOpen);
        Assert.Equal(0, asked);
        Assert.Equal(3, crate.Cell.Y); // on their head
        Assert.True(sim.OrderMove(a, new(2, 1, 5)));
        Until(sim, () => crate.Cell.Y == 1);
        Assert.True(door.IsOpen);
    }
}
