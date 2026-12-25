using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>A game's own costs for ways (<see cref="Simulation.WayCost"/>): in real time, in turns, in previews, for groups and jobs, on the way to a lift.</summary>
public class WayCostTests
{
    private const float Never = float.PositiveInfinity;

    private static Simulation Field(int size = 14)
    {
        var w = NewWorld();
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return new Simulation(w);
    }

    private static World NewWorld() => new(MaterialTable.CreateDefault(), Defs());

    /// <summary>A strip across the field at x 5..6, open for z above <paramref name="end"/>.</summary>
    private static bool Strip(Int3 c, int end = 9) => c.X is 5 or 6 && c.Z <= end;

    private static List<Int3> Walk(Simulation sim, Agent a, int most = 2000)
    {
        var way = new List<Int3> { a.Cell };
        for (int i = 0; i < most && a.Moving; i++)
        {
            sim.Step();
            if (way[^1] != a.Cell) way.Add(a.Cell);
        }
        return way;
    }

    [Theory]
    [InlineData(0.5f, true)]
    [InlineData(20f, false)]
    [InlineData(Never, false)]
    [InlineData(float.NaN, true)]
    [InlineData(-5f, true)]
    [InlineData(float.MaxValue, false)]
    public void AWayRoundIsTakenIfItIsWorthIt(float cost, bool through)
    {
        foreach (bool turns in new[] { false, true })
        {
            var sim = Field();
            var a = sim.Spawn("a", new(2, 1, 4));
            a.MaxActionPoints = 200;
            sim.WayCost = (_, c) => Strip(c) ? cost : 0;
            if (turns) sim.EnterTurnMode();
            Assert.True(sim.PreviewMove(a, new(10, 1, 4), out var route).Accepted);
            Assert.Equal(through, route!.Cells.Any(c => Strip(c)));
            Assert.True(sim.OrderMove(a, new(10, 1, 4)).Accepted);
            var way = Walk(sim, a);
            Assert.Equal(new Int3(10, 1, 4), a.Cell);
            Assert.Equal(route.Cells, way);
        }
    }

    [Fact]
    public void ItIsAskedForEachAgent()
    {
        var sim = Field();
        var (a, b) = (sim.Spawn("a", new(2, 1, 4)), sim.Spawn("b", new(2, 1, 4)));
        sim.WayCost = (who, c) => who == a && Strip(c) ? Never : 0;
        Assert.True(sim.PreviewMove(a, new(10, 1, 4), out var round).Accepted);
        Assert.True(sim.PreviewMove(b, new(10, 1, 4), out var straight).Accepted);
        Assert.True(round!.Cells.Count > straight!.Cells.Count);
    }

    [Fact]
    public void WhereTheyNeverGoTheyGoIfSentAndGetOutByTheShortestWay()
    {
        foreach (bool turns in new[] { false, true })
        {
            var sim = Field();
            var a = sim.Spawn("a", new(2, 1, 4));
            a.MaxActionPoints = 200;
            // A burning room, x 5..12, with everybody shut out of it and a second one behind.
            bool Burns(Int3 c) => c.X is >= 5 and <= 9 && c.Z is >= 2 and <= 9 || c.Z >= 12;
            sim.WayCost = (_, c) => Burns(c) ? Never : 0;
            if (turns) sim.EnterTurnMode();
            Assert.True(sim.OrderMove(a, new(5, 1, 4)).Accepted);
            Walk(sim, a);
            Assert.Equal(new Int3(5, 1, 4), a.Cell);
            // Out again to the far side: back by the near one and round, not through.
            if (turns) { sim.EndTurn(); }
            Assert.True(sim.OrderMove(a, new(11, 1, 4)).Accepted);
            var way = Walk(sim, a);
            Assert.Equal(new Int3(11, 1, 4), a.Cell);
            Assert.All(way.Skip(1), c => Assert.False(Burns(c)));
            // In the middle it takes the nearest side.
            sim.Teleport(a, new(8, 1, 5));
            if (turns) { sim.EndTurn(); }
            Assert.True(sim.OrderMove(a, new(2, 1, 5)).Accepted);
            way = Walk(sim, a);
            Assert.Equal(new Int3(2, 1, 5), a.Cell);
            Assert.Equal(1, way.Skip(1).Count(Burns));
        }
    }

    [Fact]
    public void WhatBecomesForbiddenOnTheWayIsNotEntered()
    {
        foreach (bool turns in new[] { false, true })
        {
            var sim = Field();
            var a = sim.Spawn("a", new(2, 1, 4));
            a.MaxActionPoints = 200;
            bool burns = false;
            sim.WayCost = (_, c) => burns && Strip(c) ? Never : 0;
            if (turns) sim.EnterTurnMode();
            Assert.True(sim.OrderMove(a, new(10, 1, 4)).Accepted);
            for (int i = 0; i < 20; i++) sim.Step();
            burns = true; // and nobody says so
            var way = Walk(sim, a);
            Assert.Equal(new Int3(10, 1, 4), a.Cell);
            Assert.DoesNotContain(way, c => Strip(c));
        }
        // With no way left they stop before it.
        var closed = Field();
        var b = closed.Spawn("b", new(2, 1, 4));
        bool shut = false;
        closed.WayCost = (_, c) => shut && Strip(c, 99) ? Never : 0;
        closed.OrderMove(b, new(10, 1, 4));
        for (int i = 0; i < 20; i++) closed.Step();
        shut = true;
        Walk(closed, b);
        Assert.Equal(4, b.Cell.X);
        Assert.Equal(Reason.Unreachable, closed.OrderMove(b, new(10, 1, 4)).Why);
    }

    /// <summary>Somebody holds back behind a friend, and meanwhile the cell the friend is in becomes one better not gone into.</summary>
    [Theory]
    [InlineData("game never"), InlineData("game dear"), InlineData("trap never"), InlineData("trap dear")]
    public void WhoHasWaitedBehindAFriendAsksAgainBeforeSettingOut(string what)
    {
        var sim = Field();
        var a = sim.Spawn("a", new(2, 1, 4));
        sim.Spawn("b", new(5, 1, 4));
        bool dear = what.EndsWith("dear"), burns = false;
        if (what.StartsWith("game")) sim.WayCost = (_, c) => burns && Strip(c) ? dear ? 30 : Never : 0;
        else sim.Traps.Add(TrapText.ReadTrap($"trap t hidden=true every=1h area=5,1,0..6,1,9 avoid={(dear ? "30" : "never")}\nnoise 5,1,6 loudness=1\nend", default));
        Assert.True(sim.OrderMove(a, new(10, 1, 4)).Accepted);
        MoverTestWorld.Until(sim, () => a.Waiting);
        for (int i = 0; i < 5; i++) sim.Step();
        Assert.True(a.Waiting);
        burns = true;
        if (what == "game dear") sim.WayCostsChanged();
        if (what.StartsWith("trap")) sim.Traps.Reveal(sim.Traps.Find("t")!, a);
        var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), NewWorld);
        other.WayCost = sim.WayCost == null ? null : (_, c) => Strip(c) ? dear ? 30 : Never : 0;
        var way = Walk(sim, a);
        Assert.Equal(new Int3(10, 1, 4), a.Cell);
        Assert.DoesNotContain(way, c => Strip(c));
        Assert.Equal(way, Walk(other, other.Agents[0]));
    }

    /// <summary>A party goes in file through a door when the room behind it catches fire: whoever is not in it yet stays out, however long they have waited.</summary>
    [Fact]
    public void APartyInFileAtADoorDoesNotFollowIntoAFire()
    {
        var sim = Field();
        for (int z = 0; z < 14; z++)
        for (int y = 1; y <= 2; y++)
            if (z != 6) sim.World.SetFace(new(7, y, z), Axis.X, sim.World.Materials.Id("stone"));
        var party = Enumerable.Range(0, 7).Select(i => sim.Spawn("p" + i, new(1 + i % 3, 1, 4 + i / 3))).ToList();
        sim.Spawn("in", new(7, 1, 6)); // stands just behind the door, so that they wait in it
        bool burns = false;
        sim.WayCost = (_, c) => burns && c.X >= 7 ? Never : 0;
        foreach (var (p, i) in party.Select((p, i) => (p, i))) Assert.True(sim.OrderMove(p, new(10, 1, 3 + i)).Accepted);
        MoverTestWorld.Until(sim, () => party.Any(p => p.Waiting && p.Path![p.Next].X >= 7));
        burns = true;
        for (int i = 0; i < 900; i++)
        {
            sim.Step();
            Assert.All(party, p => Assert.True(p.Cell.X < 7, $"{p.Name} at {p.Cell} after {i} ticks"));
        }
        Assert.All(party, p => Assert.False(p.Moving));
    }

    /// <summary>Between an order and the tick after it the first cell becomes forbidden. In turns the step has been paid for by then: that comes back.</summary>
    [Theory]
    [InlineData(false), InlineData(true)]
    public void TheFirstStepIsAskedForAsWell(bool turns)
    {
        var sim = Field();
        var a = sim.Spawn("a", new(4, 1, 4));
        a.MaxActionPoints = 100;
        bool burns = false;
        sim.WayCost = (_, c) => burns && Strip(c, 99) ? Never : 0;
        if (turns) sim.EnterTurnMode();
        int points = a.ActionPoints;
        Assert.True(sim.OrderMove(a, new(10, 1, 4)).Accepted);
        burns = true;
        Walk(sim, a);
        Assert.Equal((new Int3(4, 1, 4), points, false), (a.Cell, a.ActionPoints, a.Moving));
    }

    /// <summary>It is only to answer. One that stops, moves or sends away whoever it is asked about breaks nothing, whenever it does so.</summary>
    [Theory]
    [InlineData("stop", 3), InlineData("send", 3), InlineData("put", 3), InlineData("take out", 3)]
    [InlineData("stop", 100), InlineData("send", 100), InlineData("put", 100), InlineData("take out", 100)] // more than a cell in a tick
    public void OneThatDoesSomethingToTheAgentBreaksNothing(string what, float speed)
    {
        foreach (bool turns in new[] { false, true })
            for (int time = 0; ; time++)
            {
                var sim = Field();
                var a = sim.Spawn("a", new(2, 1, 4));
                a.MaxActionPoints = 100;
                a.Speed = speed;
                int asked = 0;
                bool walks = false, did = false;
                sim.WayCost = (who, _) =>
                {
                    if (!walks || did || asked++ < time) return 0;
                    did = true;
                    if (what == "stop") sim.Stop(who);
                    else if (what == "send") sim.OrderMove(who, new(3, 1, 11));
                    else if (what == "put") sim.Teleport(who, new(11, 1, 11));
                    else sim.TakeOut(who);
                    return time % 2 == 0 ? 0 : Never;
                };
                if (turns) sim.EnterTurnMode();
                Assert.True(sim.OrderMove(a, new(6, 1, 4)).Accepted);
                walks = true;
                for (int i = 0; i < 400; i++) sim.Step();
                Assert.False(a.Moving);
                Assert.Equal((a.Cell.X + 0.5, a.Cell.Z + 0.5), (a.X, a.Z)); // in the middle of a cell
                if (!did)
                {
                    Assert.True(time > 2, $"asked {time} times");
                    break;
                }
                if (what == "put") Assert.Equal(new Int3(11, 1, 11), a.Cell);
            }
    }

    /// <summary>The place beside a lift is a cell on the way and not where they were sent: if it burns by the time they get there, they go another way or not at all.</summary>
    [Theory]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public void WhereTheyWouldGetOnIsNotTheirGoal(bool turns, bool other)
    {
        var (sim, lift) = MoverTestWorld.Lift();
        if (other) sim.Movers.Add(new MoverSpec("second", MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")), new MoverPoint[] { new(new(6, 1, 12), "down"), new(new(6, 6, 12), "up") }));
        var a = sim.Spawn("a", new(1, 1, 5));
        a.MaxActionPoints = 6; // three steps in a turn, and the lift is further
        bool burns = false;
        bool Fire(Int3 c) => c.Y == 1 && c.X is >= 5 and <= 8 && c.Z is >= 4 and <= 7;
        sim.WayCost = (_, c) => burns && Fire(c) ? Never : 0;
        if (turns) sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(12, 6, 5)).Accepted);
        MoverTestWorld.Until(sim, () => a.Cell.X == 3);
        burns = true;
        var failed = new List<Reason>();
        sim.Movers.TripFailed += (_, _, why) => failed.Add(why);
        for (int i = 0; i < 6000 && failed.Count == 0 && a.Cell != new Int3(12, 6, 5); i++)
        {
            if (turns && !sim.ActionInProgress && !sim.Movers.HasPlansInTurn(a)) sim.EndTurn();
            sim.Step();
            Assert.False(Fire(a.Cell), $"{a.Cell}");
        }
        Assert.Equal(other ? Array.Empty<Reason>() : new[] { Reason.Unreachable }, failed);
        Assert.Equal(other, a.Cell == new Int3(12, 6, 5));
    }

    /// <summary>The deck of a lift catches fire, or its known trap is armed again, while somebody waits for it.</summary>
    [Theory]
    [InlineData(false), InlineData(true)]
    public void WhoHasWaitedForALiftDoesNotGetOnIfItBurns(bool trap)
    {
        var (sim, lift) = MoverTestWorld.Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        sim.Movers.GoTo(lift, lift.Points[1].Stop!);
        MoverTestWorld.Until(sim, () => lift.InGrid && lift.At == 1);
        bool burns = false;
        var deck = lift.Deck.Select(k => lift.Points[0].Cell + k).ToHashSet();
        if (!trap) sim.WayCost = (_, c) => burns && deck.Contains(c) ? Never : 0;
        Assert.True(sim.OrderMove(a, new(12, 6, 5)).Accepted);
        MoverTestWorld.Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Waiting);
        burns = true;
        if (trap)
        {
            var (min, max) = (new Int3(deck.Min(c => c.X), 1, deck.Min(c => c.Z)), new Int3(deck.Max(c => c.X), 1, deck.Max(c => c.Z)));
            sim.Traps.Add(TrapText.ReadTrap($"trap t every=1h area={min.X},{min.Y},{min.Z}..{max.X},{max.Y},{max.Z} avoid=never\nnoise 5,1,6 loudness=1\nend", default));
        }
        var failed = new List<Reason>();
        sim.Movers.TripFailed += (_, _, why) => failed.Add(why);
        for (int i = 0; i < 3000; i++)
        {
            sim.Step();
            Assert.DoesNotContain(a.Cell, deck);
        }
        Assert.Equal(new[] { Reason.Unreachable }, failed);
        Assert.Null(sim.Movers.TripOf(a));
    }

    [Fact]
    public void WhenCostsChangeEverybodyLooksAgainOnTheNextCellAlsoAfterALoad()
    {
        float cost = 0;
        Simulation Ruled(Simulation s) { s.WayCost = (_, c) => Strip(c) ? cost : 0; return s; }
        var sim = Ruled(Field());
        var a = sim.Spawn("a", new(2, 1, 4));
        sim.OrderMove(a, new(10, 1, 4));
        for (int i = 0; i < 8; i++) sim.Step();
        cost = 30;
        byte[] unasked = MoverTestWorld.Save(sim);
        sim.WayCostsChanged();
        byte[] asked = MoverTestWorld.Save(sim);
        Assert.Contains(sim.World.CollectState(), b => b.Key == "simulation.ways");
        Assert.NotEqual(unasked.Length, asked.Length); // there is something to remember, but only now
        var other = Ruled(MoverTestWorld.Load(asked, NewWorld));
        Assert.Equal(asked, MoverTestWorld.Save(other));
        var (one, two) = (Walk(sim, a), Walk(other, other.Agents[0]));
        Assert.Equal(one, two);
        Assert.DoesNotContain(one, c => Strip(c));
        Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "simulation.ways");
        // Not asked to, they go on as they were.
        var third = Ruled(MoverTestWorld.Load(unasked, NewWorld));
        Assert.Contains(Walk(third, third.Agents[0]), c => Strip(c));
    }

    [Fact]
    public void GroupsAndJobsKeepOut()
    {
        var sim = Field();
        var group = Enumerable.Range(0, 5).Select(i => sim.Spawn("g" + i, new(1, 1, 1 + i))).ToList();
        sim.WayCost = (_, c) => c.X >= 7 ? Never : 0;
        sim.OrderGroupMove(group, new(6, 1, 4));
        for (int i = 0; i < 900; i++) sim.Step();
        Assert.All(group, g => Assert.True(g.Cell.X <= 6, $"{g.Cell}"));
        Assert.Equal(5, group.Select(g => g.Cell).Distinct().Count());
        // A thing on the border is worked on from this side of it, though the other is as near.
        foreach (bool turns in new[] { false, true })
        {
            var at = Field();
            var a = at.Spawn("a", new(6, 1, 8));
            a.MaxActionPoints = 100;
            at.WayCost = (_, c) => c.X <= 6 && c.Z <= 7 ? Never : 0;
            var altar = at.Entities.Spawn("altar", new(6, 1, 5))!;
            if (turns) at.EnterTurnMode();
            Assert.True(at.OrderInteract(a, altar, VerbNames.Use).Accepted);
            for (int i = 0; i < 600; i++) at.Step();
            Assert.True(a.Cell.X >= 7, $"{a.Cell}");
        }
    }

    [Fact]
    public void TheWayToALiftHeedsItToo()
    {
        var (sim, lift) = MoverTestWorld.Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        sim.WayCost = (_, c) => c.X == 3 && c.Z is > 0 and < 20 && c.Y == 1 ? Never : 0;
        Assert.True(sim.PreviewMove(a, new(12, 6, 5), out var route).Accepted);
        Assert.NotNull(route!.Ride);
        Assert.DoesNotContain(route.Cells, c => c.X == 3 && c.Z is > 0 and < 20);
        Assert.True(sim.OrderMove(a, new(12, 6, 5)).Accepted);
        MoverTestWorld.Until(sim, () =>
        {
            Assert.False(a.Cell.X == 3 && a.Cell.Z is > 0 and < 20 && a.Cell.Y == 1);
            return a.Cell == new Int3(12, 6, 5);
        });
        Assert.NotNull(lift);
    }

    [Fact]
    public void ItAddsUpWithKnownTraps()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(2, 1, 4));
        sim.WayCost = (_, c) => Strip(c, 5) ? 20 : 0;
        sim.Traps.Add(TrapText.ReadTrap("trap t every=1h area=5,1,6..6,1,9 avoid=never\nnoise 5,1,6 loudness=1\nend", default));
        Assert.True(sim.PreviewMove(a, new(10, 1, 4), out var route).Accepted);
        Assert.DoesNotContain(route!.Cells, c => Strip(c));
        sim.Traps.Disarm(sim.Traps.Find("t")!);
        Assert.True(sim.PreviewMove(a, new(10, 1, 4), out route).Accepted);
        Assert.Contains(route!.Cells, c => Strip(c) && c.Z >= 6);
        sim.WayCost = null;
        Assert.True(sim.PreviewMove(a, new(10, 1, 4), out route).Accepted);
        Assert.Equal(9, route!.Cells.Count);
    }

    [Fact]
    public void OnRandomFieldsBothModesAgreeAndNobodyGoesWhereTheyNeverGo()
    {
        for (int seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            var sim = Field(12);
            for (int n = random.Next(30); n > 0; n--) sim.World.SetSolid(new(random.Next(12), 1, random.Next(12)), sim.World.Materials.Id("stone"));
            var cost = new Dictionary<Int3, float>();
            for (int n = random.Next(60); n > 0; n--) cost[new(random.Next(12), 1, random.Next(12))] = random.Next(2) == 0 ? Never : random.Next(1, 9);
            sim.WayCost = (_, c) => cost.GetValueOrDefault(c);
            Int3 Free()
            {
                for (;;)
                    if (new Int3(random.Next(12), 1, random.Next(12)) is var c && Nav.IsStandable(sim.World, c)) return c;
            }
            var a = sim.Spawn("a", Free());
            var goal = Free();
            bool Forbidden(Int3 c) => float.IsPositiveInfinity(cost.GetValueOrDefault(c));
            var real = Nav.FindPath(sim.World, a.Cell, goal, mover: a);
            var turn = sim.SearchTurnRoutes(a).To(goal)?.Cells;
            Assert.Equal(real == null, turn == null);
            foreach (var way in new[] { real, turn })
            {
                if (way == null) continue;
                bool outside = false;
                for (int i = 0; i < way.Count - 1; i++)
                {
                    outside |= !Forbidden(way[i]);
                    Assert.False(outside && Forbidden(way[i]), $"seed {seed}: into {way[i]}");
                }
            }
        }
    }

    [Fact]
    public void WithoutItNothingIsPaid()
    {
        var sim = Field();
        Assert.Null(sim.World.WayCost);
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.OrderMove(a, new(12, 1, 12));
        for (int i = 0; i < 10; i++) sim.Step();
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 60; i++) sim.Step(); }));
        Assert.True(a.Moving);
        Func<Agent, Int3, float> cost = (_, c) => c.X == 3 ? 5 : 0;
        sim.WayCost = cost;
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 60; i++) sim.Step(); })); // the step itself asks for free, too
    }
}
