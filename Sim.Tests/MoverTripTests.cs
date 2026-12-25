using Sim;
using Sim.Ai;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Orders that lead through lifts: what ends them, what makes them go another way, and NPCs that give them.</summary>
public class MoverTripTests
{
    private static ushort Wood(Simulation s) => s.World.Materials.Id("wood");
    private static ushort Stone(Simulation s) => s.World.Materials.Id("stone");
    private static MoverPoint P(int x, int y, int z, string? stop = null, int wait = 0) => new(new(x, y, z), stop, wait);

    /// <summary>Ten steps of half a block along +X from the ground up to a floor of blocks at y = 5.</summary>
    internal static void Stairs(World w, int x, int z)
    {
        ushort stone = w.Materials.Id("stone");
        for (int i = 0; i < 10; i++)
        {
            int full = (i + 1) / 2;
            if (full > 0) w.SetSolidBox(new(x + i, 1, z), new(x + i, full, z), stone);
            if (i % 2 == 0) w.SetSolid(new(x + i, 1 + full, z), stone, CellShape.Slab);
        }
        w.SetSolidBox(new(x + 10, 5, z), new(x + 11, 5, z), stone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATripWithoutItsMoverIsOver(bool another)
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        if (another) sim.Movers.Add(new MoverSpec("x", MoverBody.Platform(1, 1, Wood(sim)), new[] { P(1, 1, 20, "a"), P(1, 5, 20, "b") }));
        var failed = new List<(Agent, Int3, Reason)>();
        sim.Movers.TripFailed += (agent, goal, why) => failed.Add((agent, goal, why));
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        Assert.Equal(new Int3(12, 6, 5), sim.UnderWayTo(a));
        Run(sim, 60);
        sim.Movers.Remove(lift);
        Run(sim, 600);
        Assert.Null(sim.UnderWayTo(a));
        Assert.Equal((a, new Int3(12, 6, 5), Reason.Unreachable), Assert.Single(failed));

        Assert.True(sim.OrderMove(a, new(2, 1, 9)));
        Until(sim, () => a.Path == null);
        var there = a.Cell;
        AddLift(sim, 6);
        Run(sim, 1200);
        Assert.Equal(there, a.Cell);
        Assert.Single(failed);
    }

    [Fact]
    public void ALiftHeldUpForGoodIsLeftForTheStairs()
    {
        var w = Floor(64);
        w.SetSolidBox(new(8, 5, 0), new(20, 5, 30), w.Materials.Id("wood"));
        w.SetSolidBox(new(18, 5, 30), new(20, 5, 31), w.Materials.Id("stone"));
        Stairs(w, 8, 31);
        var sim = new Simulation(w);
        var lift = AddLift(sim, 6);
        var goal = new Int3(9, 6, 5);
        Assert.NotNull(Nav.FindPath(w, new(1, 1, 5), goal));
        var a = sim.Spawn("a", new(1, 1, 5));
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.CurrentStop == "up");
        w.SetSolid(new(6, 3, 5), Stone(sim));
        Assert.True(sim.OrderMove(a, goal));
        Assert.NotNull(sim.Movers.TripOf(a));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Waiting);
        var again = Load(Save(sim));
        int ticks = Until(sim, () => a.Cell == goal && a.Path == null, 60 * 60);
        Assert.True(ticks > 300);
        Until(again, () => again.Tick == sim.Tick);
        Assert.Equal(Save(sim), Save(again));
    }

    [Fact]
    public void WhereThereIsNoOtherWayAnAgentWaitsAndSaysSoWhenItGivesUp()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        var goal = new Int3(12, 6, 5);
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.CurrentStop == "up");
        sim.World.SetSolid(new(6, 3, 5), Stone(sim));
        var failed = new List<(Int3, Reason)>();
        byte[]? file = null;
        sim.Movers.Blocked += (_, _) => file = null;
        sim.Movers.TripFailed += (_, g, why) => failed.Add((g, why));
        Assert.True(sim.OrderMove(a, goal));
        Run(sim, 3000);
        Assert.Equal(TripStage.Waiting, sim.Movers.TripOf(a)?.Stage);
        file = Save(sim);

        // The way is cleared in one, and stays shut in the other.
        var free = Load(file);
        free.World.SetSolid(new(6, 3, 5), 0);
        Until(free, () => free.Agents[0].Cell == goal);
        Run(sim, MoverSim.MaxTripWait);
        Assert.Equal((goal, Reason.WaitedTooLong), Assert.Single(failed));
        Assert.Null(sim.Movers.TripOf(a));
    }

    [Fact]
    public void AShortStairsBeatsTheLiftAndAFarOneDoesNot()
    {
        foreach (int z in new[] { 9, 45 })
        {
            var w = Floor(64);
            w.SetSolidBox(new(18, 5, 0), new(24, 5, 60), w.Materials.Id("stone"));
            Stairs(w, 8, z);
            var sim = new Simulation(w);
            sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, Stone(sim)), new[] { P(16, 1, 5, "down", 60), P(16, 6, 5, "up", 60) }));
            var a = sim.Spawn("a", new(6, 1, 5));
            var goal = new Int3(20, 6, 7);
            Assert.NotNull(Nav.FindPath(w, a.Cell, goal)); // either can be walked
            Assert.True(sim.OrderMove(a, goal));
            Assert.Equal(z == 45, sim.Movers.TripOf(a) != null);
            Until(sim, () => a.Cell == goal);
        }
    }

    [Fact]
    public void EveryOrderThroughLiftsArrivesOrIsReported()
    {
        int orders = 0, arrived = 0;
        for (int seed = 0; seed < 5; seed++)
        {
            var r = new Random(seed);
            var (sim, lift) = Lift(6, s => s with { MaxHoldTicks = 120 });
            sim.Movers.Add(new MoverSpec("two", MoverBody.Platform(1, 2, Stone(sim)), new[] { P(21, 1, 8, "d", 60), P(21, 6, 8, "u", 60) })
            { Schedule = seed % 2 == 0 ? MoverSchedule.OnDemand : MoverSchedule.BackAndForth });
            var agents = Enumerable.Range(0, 6).Select(i => sim.Spawn("a" + i, new(1 + i, 1, 1))).ToArray();
            var goal = new Int3?[6];
            sim.Movers.TripFailed += (a, _, _) => goal[Array.IndexOf(agents, a)] = null;
            for (int round = 0; round < 4; round++)
            {
                for (int i = 0; i < 6; i++)
                {
                    var g = r.Next(2) == 0 ? new Int3(r.Next(9, 20), 6, r.Next(1, 20)) : new Int3(r.Next(1, 5), 1, r.Next(1, 20));
                    goal[i] = sim.OrderMove(agents[i], g) ? g : null;
                    if (goal[i] != null) orders++;
                }
                if (seed == 4 && round == 2)
                {
                    Run(sim, 200);
                    sim.Movers.Stop(lift);
                    Run(sim, 6000);
                    sim.Movers.Start(lift);
                }
                Run(sim, 6000);
                for (int i = 0; i < 6; i++)
                {
                    Assert.Null(sim.UnderWayTo(agents[i]));
                    if (goal[i] is not { } g) continue;
                    Assert.Equal(g, agents[i].Cell);
                    arrived++;
                }
            }
        }
        Assert.True(arrived > orders * 9 / 10, $"{arrived} of {orders}");
    }

    // ---- NPCs ----

    [Fact]
    public void AGuardPatrolsThroughALiftWithoutSearchingAgainAndAgain()
    {
        var (sim, _) = Lift();
        var g = sim.Spawn("g", new(2, 1, 5));
        g.Team = 1;
        var npcs = sim.EnableNpcs(3);
        npcs.Add(g, new NpcArchetype { Name = "guard", Behaviours = [new Patrol { Waypoints = new Waypoint[] { new(new(2, 1, 5)), new(new(12, 6, 5)) } }] });
        int up = 0, down = 0;
        npcs.WaypointReached += (_, i) => { if (i == 1) up++; else down++; };
        Run(sim, 60 * 120);
        Assert.True(up >= 2 && down >= 2, $"{up} up, {down} down");
        Assert.InRange(npcs.PathSearches, 1, 2 * (up + down) + 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGuardWhoIsToldToStopWhileWaitingStays(bool everything)
    {
        var (sim, lift) = Lift(12);
        var g = sim.Spawn("g", new(3, 1, 5));
        g.Team = 1;
        var told = new Told { Everything = everything };
        sim.EnableNpcs(3).Add(g, new NpcArchetype { Name = "guard", Behaviours = [new Sent { Told = told }] });
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.CurrentStop == "up");
        told.To = new(12, 12, 5);
        Until(sim, () => sim.Movers.TripOf(g)?.Stage == TripStage.Waiting);
        told.To = null;
        told.Stop = true;
        Run(sim, 60);
        Assert.Null(sim.Movers.TripOf(g));
        var at = g.Cell;
        Run(sim, 3600);
        Assert.Equal(at, g.Cell);
    }

    private sealed class Told { public Int3? To; public bool Stop, Everything; }

    /// <summary>Every NPC gets a copy of its own of a behaviour, but what it refers to is the same.</summary>
    private sealed class Sent : Behaviour
    {
        public required Told Told;
        public override double Score(NpcBrain b) => 1;
        public override void Update(NpcBrain b, double dt)
        {
            if (Told.To is { } c) b.MoveTo(c);
            if (!Told.Stop) return;
            if (Told.Everything) b.Stop(); else b.StopMoving();
        }
    }

    // ---- agents that are not there ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAgentThatIsNotThereNeitherRidesNorStandsInTheWayNorWaits(bool leaves)
    {
        var (sim, lift) = Lift();
        var rider = sim.Spawn("rider", new(6, 1, 5));
        var under = sim.Spawn("under", new(7, 6, 6 + 3));
        var waits = sim.Spawn("waits", new(1, 1, 9));
        void Away(Agent a) { if (leaves) sim.Despawn(a); else sim.TakeOut(a); }
        Run(sim, 2);
        Assert.Same(lift, sim.Movers.MoverUnder(rider));
        Assert.True(sim.OrderMove(waits, new(12, 6, 5)));
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.Y > 2.3);
        Away(rider);
        Assert.Empty(lift.Riders);
        Away(waits);
        Assert.Null(sim.UnderWayTo(waits));
        var (x, y) = (rider.X, rider.Y);
        Until(sim, () => lift.CurrentStop == "up");
        Assert.Equal((x, y), (rider.X, rider.Y));

        // One who stands right under it does not hold it up any more once it is away.
        sim.Teleport(under, new(7, 1, 6));
        sim.Movers.GoTo(lift, "down");
        Until(sim, () => lift.BlockedBy?.AgentId == under.Id);
        Away(under);
        Until(sim, () => lift.CurrentStop == "down");
        Assert.Empty(lift.Riders);
        var again = Load(Save(sim));
        Assert.Equal(Save(sim), Save(again));
        if (leaves) return;
        Assert.True(sim.BringBack(rider, new(6, 1, 5)));
        Run(sim, 2);
        Assert.Equal(new[] { rider.Id }, lift.Riders);
    }

    // ---- events ----

    [Theory]
    [InlineData("departed")]
    [InlineData("changed")]
    [InlineData("riders")]
    public void ASaveInAHandlerHoldsWhatAllMoversDidInTheStep(string what)
    {
        var sim = new Simulation(Floor());
        for (int i = 0; i < 3; i++)
            sim.Movers.Add(new MoverSpec("m" + i, MoverBody.Platform(1, 1, Wood(sim)), new[] { P(2 + 3 * i, 1, 4, "a", 20 - 5 * i), P(2 + 3 * i, 9, 4, "b", 20) }) { Schedule = MoverSchedule.BackAndForth });
        byte[]? file = null;
        if (what == "departed") sim.Movers.Departed += (m, _) => { if (m.Name == "m0") file ??= Save(sim); };
        else if (what == "changed") sim.World.Changed += c => { if (sim.Tick > 0 && c.X == 2) file ??= Save(sim); };
        else sim.Movers.RiderOn += (_, _) => file ??= Save(sim);
        sim.Spawn("a", new(5, 1, 4));
        while (file == null) sim.Step();
        var again = Load(file);
        Run(sim, 200);
        while (again.Tick < sim.Tick) again.Step();
        Assert.Equal(Save(sim), Save(again));
    }

    /// <summary>Whatever the world tells while movers write themselves into it and out of it: every unit and every part is there once.</summary>
    [Fact]
    public void ASaveInsideTheEventsOfTheMoversOwnWritingHoldsEverythingOnce()
    {
        Simulation? sim = null;
        int asked = 0, saves = 0;
        long fill = 0;
        void Check(string kind)
        {
            if (sim == null || sim.Tick % 6 == 0 || ++asked % 5 != 0) return;
            saves++;
            var v = Load(Save(sim));
            string at = $"{kind}, tick {sim.Tick}";
            Assert.True(fill == TotalFill(v), $"{at}: fill {fill} -> {TotalFill(v)}");
            foreach (var m in v.Movers.All)
            {
                var o = m.Points[m.At].Cell;
                if (!m.InGrid) continue;
                foreach (var c in m.Body.Cells) Assert.True(v.World.GetSolid(o + c.Offset) == c.Material, $"{at}: a cell of {m.Name} is missing");
                foreach (var f in m.Body.Faces) Assert.True(v.World.GetFace(o + f.Offset, f.Axis) != 0, $"{at}: a face of {m.Name} is missing");
            }
        }
        var made = MoverSaveTests.Busy(s =>
        {
            s.World.Changed += _ => Check("changed");
            s.World.Entities.BlockingChanged += _ => Check("blocking");
            s.World.Entities.Moved += _ => Check("moved");
        });
        fill = TotalFill(made);
        sim = made;
        while (sim.Tick < 900) { MoverSaveTests.Script(sim); sim.Step(); }
        Assert.True(saves > 50);
    }

    [Fact]
    public void ARideTakesTheSameTimeInBothModes()
    {
        long Ride(bool turns)
        {
            var (sim, lift) = Lift(9);
            sim.Spawn("a", new(1, 1, 1));
            if (turns) sim.EnterTurnMode();
            sim.Movers.GoTo(lift, "up");
            long arrived = -1, begun = sim.Time;
            sim.Movers.Arrived += (_, _) => arrived = sim.Time;
            for (int i = 0; i < 5000 && arrived < 0; i++)
            {
                if (turns && i % 100 == 0) sim.EndTurn();
                else if (turns && i % 100 == 50) sim.OrderMove(sim.Agents[0], new(1 + i % 3, 1, 3));
                sim.Step();
            }
            return arrived - begun;
        }
        Assert.InRange(Ride(true) - Ride(false), -6, 6);
    }

    [Fact]
    public void WhoIsStuckBetweenTwoStopsGivesUpAfterTwoMinutesAndStaysThere()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(2, 1, 5));
        var goal = new Int3(12, 6, 5);
        var failed = new List<(Int3, Reason)>();
        sim.Movers.TripFailed += (_, to, why) => failed.Add((to, why));
        Assert.True(sim.OrderMove(a, goal));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding && !lift.InGrid);
        Run(sim, 30);
        sim.Movers.Stop(lift);
        Run(sim, MoverSim.MaxTripWait - 60);
        Assert.Empty(failed);
        sim = Load(Save(sim)); // in the middle of the wait
        lift = sim.Movers.Find("lift")!;
        a = sim.Agents[0];
        sim.Movers.TripFailed += (_, to, why) => failed.Add((to, why));
        Run(sim, 120);
        Assert.Equal((goal, Reason.WaitedTooLong), Assert.Single(failed));
        Assert.Null(sim.Movers.TripOf(a));
        Assert.Contains(a.Id, lift.Riders);
        // It can be told again, and then goes on with the lift.
        Assert.True(sim.OrderMove(a, goal));
        sim.Movers.Start(lift);
        Until(sim, () => a.Cell == goal);

        // A ride of more than two minutes is no wait.
        (sim, lift) = Lift(with: s => s with { Speed = 30 });
        a = sim.Spawn("a", new(2, 1, 5));
        sim.Movers.TripFailed += (_, to, why) => failed.Add((to, why));
        Assert.True(sim.OrderMove(a, goal));
        Assert.InRange(Until(sim, () => a.Cell == goal, 20000), MoverSim.MaxTripWait + 600, 20000);
        Assert.Single(failed);
    }
}
