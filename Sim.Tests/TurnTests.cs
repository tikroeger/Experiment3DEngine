using System.Text;
using Sim;

namespace Sim.Tests;

public class TurnTests
{
    private const int Size = 12;

    private static Simulation Flat()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        return new Simulation(w) { WeatherArea = (0, 0, Size - 1, Size - 1, 6) };
    }

    private static void Settle(Simulation sim, int maxTicks = 5000)
    {
        for (int i = 0; i < maxTicks && sim.ActionInProgress; i++) sim.Step();
        Assert.False(sim.ActionInProgress, "still acting");
    }

    private static void AssertAtRest(Agent a)
    {
        Assert.False(a.Moving);
        Assert.Equal(a.Cell.X + 0.5, a.X, 9);
        Assert.Equal(a.Cell.Z + 0.5, a.Z, 9);
    }

    private static long TotalFill(Simulation sim)
    {
        long sum = 0;
        for (int x = -2; x < Size + 2; x++)
        for (int z = -2; z < Size + 2; z++)
        for (int y = 1; y < 8; y++)
            sum += sim.World.GetFill(new Int3(x, y, z)).Amt;
        return sum;
    }

    private static string Signature(Simulation sim)
    {
        var sb = new StringBuilder();
        sb.Append(sim.Mode).Append(' ').Append(sim.Round).Append(' ').Append(sim.ActiveAgent?.Id).Append('\n');
        foreach (var a in sim.Agents)
            sb.Append($"{a.Id}:{a.Cell} {a.X:R} {a.Y:R} {a.Z:R} {a.Facing:R} ap{a.ActionPoints} {a.Goal}\n");
        for (int x = -2; x < Size + 2; x++)
        for (int z = -2; z < Size + 2; z++)
        for (int y = 1; y < 8; y++)
        {
            var (mat, amt) = sim.World.GetFill(new Int3(x, y, z));
            if (amt > 0) sb.Append($"{x},{y},{z}={mat}:{amt};");
        }
        return sb.ToString();
    }

    [Fact]
    public void RealTimeIsTheDefaultAndWorksAsBefore()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(1, 1, 3));
        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.Null(sim.ActiveAgent);

        // Both take orders at once, and five metres at 3.2 m/s still take 94 ticks.
        Assert.True(sim.OrderMove(a, new(6, 1, 1)));
        Assert.True(sim.OrderMove(b, new(6, 1, 3)));
        int ticks = 0;
        while (a.Moving) { sim.Step(); ticks++; }
        Assert.Equal(94, ticks);
        Assert.Equal(new Int3(6, 1, 1), a.Cell);
        Assert.Equal(new Int3(6, 1, 3), b.Cell);
        Assert.Equal(a.MaxActionPoints, a.ActionPoints); // nothing is charged in real time
        sim.EndTurn(); // no effect
        Assert.Equal(0, sim.Round);
    }

    [Fact]
    public void RealTimeRunIsIdenticalAfterAVisitToTurnMode()
    {
        string Run(bool visit)
        {
            var sim = Flat();
            ushort snow = sim.World.Materials.Id("snow");
            sim.World.SetFill(new(5, 1, 2), snow, 200);
            sim.Snowfall = 3;
            var a = sim.Spawn("a", new(1, 1, 1));
            var b = sim.Spawn("b", new(2, 1, 6));
            if (visit)
            {
                sim.EnterTurnMode();
                sim.LeaveTurnMode();
            }
            sim.OrderGroupMove(new[] { a, b }, new(9, 1, 4));
            for (int i = 0; i < 150; i++) sim.Step();
            sim.OrderShovel(a, new(5, 1, 2));
            for (int i = 0; i < 400; i++) sim.Step();
            return Signature(sim);
        }
        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void TurnsGoByInitiativeThenCreation()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(3, 1, 1));
        var c = sim.Spawn("c", new(5, 1, 1));
        c.Initiative = 5;

        var log = new List<string>();
        sim.ModeChanged += m => log.Add($"mode {m}");
        sim.RoundStarted += r => log.Add($"round {r}");
        sim.TurnStarted += x => log.Add($"start {x.Name}");
        sim.TurnEnded += x => log.Add($"end {x.Name}");

        sim.EnterTurnMode();
        Assert.Equal(TimeMode.TurnBased, sim.Mode);
        Assert.Equal(new[] { c, a, b }, sim.TurnOrder);
        Assert.Same(c, sim.ActiveAgent);
        Assert.Equal(1, sim.Round);

        sim.EndTurn();
        Assert.Same(a, sim.ActiveAgent);
        sim.EndTurn();
        Assert.Same(b, sim.ActiveAgent);
        b.Initiative = 9; // counts from the next round
        sim.EndTurn();
        Assert.Equal(2, sim.Round);
        Assert.Same(b, sim.ActiveAgent);
        sim.LeaveTurnMode();
        Assert.Null(sim.ActiveAgent);

        Assert.Equal(new[]
        {
            "mode TurnBased", "round 1", "start c", "end c", "start a", "end a", "start b", "end b",
            "round 2", "start b", "end b", "mode RealTime",
        }, log);
    }

    [Fact]
    public void OnlyTheActiveAgentTakesOrders()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(1, 1, 5));
        sim.EnterTurnMode();

        Assert.False(sim.OrderMove(b, new(3, 1, 5)));
        Assert.Equal(1, sim.OrderGroupMove(new[] { a, b }, new(3, 1, 3)));
        Assert.True(a.Moving);
        Assert.False(b.Moving);
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.Equal(new Int3(1, 1, 5), b.Cell);
        Assert.Equal(5.5, b.Z);
    }

    [Fact]
    public void StepsCostPointsOnFlatGround()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        Assert.Equal(12, a.ActionPoints);

        Assert.Equal(6, sim.PathCost(a, new(4, 1, 1)));
        Assert.True(sim.OrderMove(a, new(4, 1, 1)));
        Assert.Equal(10, a.ActionPoints); // charged as each step begins
        Settle(sim);
        Assert.Equal(new Int3(4, 1, 1), a.Cell);
        Assert.Equal(6, a.ActionPoints);

        Assert.Equal(6, sim.PathCost(a, new(6, 1, 3))); // two diagonal steps
        Assert.True(sim.OrderMove(a, new(6, 1, 3)));
        Settle(sim);
        Assert.Equal(new Int3(6, 1, 3), a.Cell);
        Assert.Equal(0, a.ActionPoints);
        Assert.False(sim.OrderMove(a, new(7, 1, 3)));

        // A new round refills.
        sim.EndTurn();
        Assert.Equal(12, a.ActionPoints);
    }

    [Fact]
    public void SnowCostsMore()
    {
        var sim = Flat();
        ushort snow = sim.World.Materials.Id("snow");
        var w = sim.World;
        for (int x = 2; x <= 3; x++)
        for (int z = 0; z < Size; z++)
            w.SetFill(new(x, 1, z), snow, 100);
        Assert.Equal(2, Nav.StepPoints(w, new(0, 1, 1), new(1, 1, 1)));
        Assert.Equal(4, Nav.StepPoints(w, new(1, 1, 1), new(2, 1, 1)));
        Assert.Equal(6, Nav.StepPoints(w, new(1, 1, 1), new(2, 1, 2)));
        w.SetFill(new(8, 1, 8), snow, 20); // a dusting rounds away
        Assert.Equal(2, Nav.StepPoints(w, new(7, 1, 8), new(8, 1, 8)));

        var a = sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        Assert.Equal(10, sim.PathCost(a, new(4, 1, 1))); // 4 + 4 + 2
        Assert.True(sim.OrderMove(a, new(4, 1, 1)));
        Settle(sim);
        Assert.Equal(new Int3(4, 1, 1), a.Cell);
        Assert.Equal(2, a.ActionPoints);
    }

    [Fact]
    public void AMoveTooFarStopsOnTheLastAffordableCell()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        a.MaxActionPoints = 7;
        sim.EnterTurnMode();

        Assert.Equal(18, sim.PathCost(a, new(10, 1, 1)));
        Assert.True(sim.OrderMove(a, new(10, 1, 1)));
        Assert.Equal(new Int3(4, 1, 1), a.Goal);
        Settle(sim);
        Assert.Equal(new Int3(4, 1, 1), a.Cell);
        AssertAtRest(a);
        Assert.Equal(1, a.ActionPoints);
        Assert.False(sim.OrderMove(a, new(10, 1, 1))); // one point buys no step
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(new Int3(4, 1, 1), a.Cell);
    }

    [Fact]
    public void ScoopsCostPoints()
    {
        var sim = Flat();
        ushort snow = sim.World.Materials.Id("snow");
        for (int x = 3; x <= 5; x++)
        for (int z = 0; z <= 2; z++)
            sim.World.SetFill(new(x, 1, z), snow, 255); // a heap, so the hole does not empty by itself
        var a = sim.Spawn("a", new(1, 1, 1));
        a.MaxActionPoints = 11;
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;
        sim.EnterTurnMode();

        // One step to stand beside it (2), then two scoops (4 each), one point over.
        Assert.True(sim.OrderShovel(a, new(3, 1, 1)));
        Settle(sim);
        Assert.Equal(new Int3(2, 1, 1), a.Cell);
        Assert.Equal(2, scoops);
        Assert.Equal(1, a.ActionPoints);
        Assert.Null(a.ShovelTarget);
        Assert.False(sim.OrderShovel(a, new(3, 1, 1)));

        sim.ShovelActionPoints = 1;
        Assert.True(sim.OrderShovel(a, new(3, 1, 1)));
        Settle(sim);
        Assert.Equal(3, scoops);
        Assert.Equal(0, a.ActionPoints);
    }

    [Fact]
    public void ReachableCellsMatchTheBudget()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(5, 1, 5));
        a.MaxActionPoints = 4;
        sim.EnterTurnMode();

        var reach = sim.ReachableCells(a);
        Assert.Equal(13, reach.Count); // itself, 4 beside, 4 diagonal, 4 two away
        Assert.Equal(0, reach[new(5, 1, 5)]);
        Assert.Equal(2, reach[new(6, 1, 5)]);
        Assert.Equal(3, reach[new(6, 1, 6)]);
        Assert.Equal(4, reach[new(5, 1, 7)]);
        Assert.False(reach.ContainsKey(new(7, 1, 6))); // 5
        foreach (var (cell, cost) in reach) Assert.Equal(cost, sim.PathCost(a, cell));

        // A wall has to be walked round; snow eats the budget.
        var w = sim.World;
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(6, 1, 4), new(6, 2, 6), stone);
        w.SetFill(new(5, 1, 6), snow, 100);
        reach = sim.ReachableCells(a);
        Assert.False(reach.ContainsKey(new(6, 1, 5)));
        Assert.False(reach.ContainsKey(new(7, 1, 5)));
        Assert.Equal(4, reach[new(5, 1, 6)]);
        Assert.False(reach.ContainsKey(new(5, 1, 7)));
        Assert.Equal(4, reach[new(3, 1, 5)]);

        // Every cell offered can really be walked to for the stated price.
        foreach (var (cell, cost) in sim.ReachableCells(a, 12))
        {
            var s2 = Flat();
            s2.World.SetSolidBox(new(6, 1, 4), new(6, 2, 6), stone);
            s2.World.SetFill(new(5, 1, 6), snow, 100);
            var b = s2.Spawn("b", new(5, 1, 5));
            s2.EnterTurnMode();
            if (cell != b.Cell) Assert.True(s2.OrderMove(b, cell), $"{cell}");
            Assert.Equal(cell, b.Goal ?? b.Cell);
            Settle(s2);
            Assert.Equal(cell, b.Cell);
            Assert.Equal(12 - cost, b.ActionPoints);
        }
    }

    [Fact]
    public void OneAgentPerCell()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(4, 1, 1));
        sim.EnterTurnMode();

        Assert.Same(b, sim.OccupantOf(new(4, 1, 1)));
        Assert.False(sim.ReachableCells(a).ContainsKey(new(4, 1, 1)));
        Assert.Null(sim.PathCost(a, new(4, 1, 1)));
        Assert.False(sim.OrderMove(a, new(4, 1, 1)));
        Assert.Equal(12, a.ActionPoints);

        // Straight through an ally to the far side.
        Assert.Equal(8, sim.ReachableCells(a)[new(5, 1, 1)]);
        Assert.True(sim.OrderMove(a, new(5, 1, 1)));
        Settle(sim);
        Assert.Equal(new Int3(5, 1, 1), a.Cell);
        Assert.Equal(4, a.ActionPoints);
        Assert.Equal(new Int3(4, 1, 1), b.Cell);
    }

    [Fact]
    public void APartialMoveDoesNotEndOnAnAlly()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(4, 1, 1));
        a.MaxActionPoints = 6; // exactly enough to reach b's cell
        sim.EnterTurnMode();

        Assert.True(sim.OrderMove(a, new(9, 1, 1)));
        Settle(sim);
        Assert.Equal(new Int3(3, 1, 1), a.Cell);
        Assert.Equal(2, a.ActionPoints);
        Assert.Equal(new Int3(4, 1, 1), b.Cell);
    }

    [Fact]
    public void EnteringTurnModeSpreadsAgentsOverDistinctCells()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(5, 1, 5));
        var c = sim.Spawn("c", new(5, 1, 5));
        var d = sim.Spawn("d", new(6, 1, 5));
        sim.EnterTurnMode();
        Settle(sim);

        Assert.Equal(new Int3(5, 1, 5), a.Cell); // first come keeps the cell
        Assert.Equal(new Int3(6, 1, 5), d.Cell); // and nobody is pushed off theirs
        Assert.Equal(4, sim.Agents.Select(x => x.Cell).Distinct().Count());
        foreach (var x in sim.Agents)
        {
            AssertAtRest(x);
            Assert.Equal(12, x.ActionPoints); // making room is free
            Assert.True(Math.Abs(x.Cell.X - 5) <= 1 && Math.Abs(x.Cell.Z - 5) <= 1);
        }
    }

    [Fact]
    public void SwitchingModesMidMoveEndsOnACell()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(1, 1, 5));
        sim.OrderMove(a, new(10, 1, 1));
        sim.OrderMove(b, new(10, 1, 5));
        for (int i = 0; i < 30; i++) sim.Step(); // 1.6 m along: between cells
        Assert.NotEqual(a.Cell.X + 0.5, a.X);

        sim.EnterTurnMode();
        Assert.True(a.Moving); // finishing the step, not jumping
        Settle(sim);
        Assert.Equal(new Int3(3, 1, 1), a.Cell);
        Assert.Equal(new Int3(3, 1, 5), b.Cell);
        AssertAtRest(a);
        AssertAtRest(b);
        Assert.Equal(12, a.ActionPoints);

        // And out again mid-move: the paid-for part of the route is finished in real time.
        a.MaxActionPoints = 8;
        sim.EndTurn();
        sim.EndTurn();
        Assert.Same(a, sim.ActiveAgent);
        Assert.True(sim.OrderMove(a, new(10, 1, 1)));
        for (int i = 0; i < 30; i++) sim.Step();
        sim.LeaveTurnMode();
        Assert.True(a.Moving);
        Assert.True(sim.OrderMove(b, new(10, 1, 5))); // everyone takes orders again
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal(new Int3(7, 1, 1), a.Cell);
        Assert.Equal(new Int3(10, 1, 5), b.Cell);
        AssertAtRest(a);
    }

    [Fact]
    public void EndingATurnMidMoveStopsOnTheNextCell()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(1, 1, 5));
        sim.EnterTurnMode();
        sim.OrderMove(a, new(6, 1, 1));
        for (int i = 0; i < 30; i++) sim.Step();
        sim.EndTurn();
        Assert.Same(b, sim.ActiveAgent);
        Settle(sim);
        Assert.Equal(new Int3(3, 1, 1), a.Cell);
        AssertAtRest(a);
        Assert.False(sim.OrderMove(a, new(6, 1, 1)));
    }

    [Fact]
    public void TheWorldOnlyAdvancesWhileSomebodyActs()
    {
        var sim = Flat();
        sim.Snowfall = 4;
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(1, 1, 5));
        sim.EnterTurnMode();

        string before = Signature(sim);
        for (int i = 0; i < 500; i++) sim.Step();
        Assert.Equal(before, Signature(sim));
        Assert.Equal(0, TotalFill(sim));

        // Acting lets it snow...
        sim.OrderMove(a, new(5, 1, 1));
        Settle(sim);
        long afterMove = TotalFill(sim);
        Assert.True(afterMove > 0);
        for (int i = 0; i < 500; i++) sim.Step();
        Assert.Equal(afterMove, TotalFill(sim));

        // ...and so does the end of a round, by a fixed amount, but not the end of a turn.
        sim.EndTurn();
        Assert.Equal(afterMove, TotalFill(sim));
        sim.EndTurn();
        Assert.Equal(2, sim.Round);
        Assert.Equal(afterMove + sim.RoundSettleSteps * sim.Snowfall * sim.SnowPerHit, TotalFill(sim));
    }

    [Fact]
    public void NoShovellingThroughAWallWhenPointsRunOut()
    {
        var sim = Flat();
        var w = sim.World;
        ushort brick = w.Materials.Id("brick"), sand = w.Materials.Id("sand"), snow = w.Materials.Id("snow");
        for (int z = 0; z <= 3; z++)
        for (int y = 1; y <= 2; y++)
            w.SetFace(new(5, y, z), Axis.X, brick);
        for (int x = 0; x <= 4; x++) w.SetFill(new(x, 1, 2), sand, 130);
        w.SetFill(new(5, 1, 1), snow, 160);
        Assert.True(w.WallBetween(new(4, 1, 1), new(5, 1, 1)));

        var a = sim.Spawn("a", new(4, 1, 0));
        a.MaxActionPoints = 6;
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;
        sim.EnterTurnMode();

        // No spot beside the snow on its own side of the wall is within reach: it sets out along the
        // way round, does not reach through the wall, and gets no scoop done this turn.
        Assert.True(sim.OrderShovel(a, new(5, 1, 1)));
        Settle(sim);
        Assert.NotEqual(new Int3(4, 1, 0), a.Cell);
        Assert.True(a.ActionPoints < 6);
        Assert.Null(a.ShovelTarget);
        Assert.Equal(0, scoops);
    }

    [Fact]
    public void RealTimeShovellingStopsIfAWallGoesUpInBetween()
    {
        var sim = Flat();
        var w = sim.World;
        w.SetFill(new(5, 1, 1), w.Materials.Id("snow"), 160);
        var a = sim.Spawn("a", new(1, 1, 1));
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;

        Assert.True(sim.OrderShovel(a, new(5, 1, 1)));
        Assert.Equal(new Int3(4, 1, 1), a.Goal);
        for (int y = 1; y <= 2; y++) w.SetFace(new(5, y, 1), Axis.X, w.Materials.Id("brick"));
        Assert.True(w.WallBetween(new(4, 1, 1), new(5, 1, 1)));
        for (int i = 0; i < 300; i++) sim.Step();

        Assert.Equal(new Int3(4, 1, 1), a.Cell); // the walk itself was not in the way
        Assert.Null(a.ShovelTarget);
        Assert.Equal(0, scoops);
    }

    [Fact]
    public void LeavingFromATurnEndedHandlerStaysLeft()
    {
        var sim = Flat();
        sim.Snowfall = 3;
        sim.Spawn("a", new(1, 1, 1));
        sim.Spawn("b", new(3, 1, 1));
        var log = new List<string>();
        sim.RoundStarted += r => log.Add($"round {r}");
        sim.TurnStarted += x => log.Add($"start {x.Name}");
        sim.ModeChanged += m => log.Add($"mode {m}");
        sim.TurnEnded += x =>
        {
            log.Add($"end {x.Name}");
            sim.LeaveTurnMode();
        };

        sim.EnterTurnMode();
        sim.EndTurn();

        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.Equal(0, sim.Round);
        Assert.Empty(sim.TurnOrder);
        Assert.Null(sim.ActiveAgent);
        Assert.Equal(0, TotalFill(sim)); // no round settle either
        Assert.Equal(new[] { "mode TurnBased", "round 1", "start a", "end a", "mode RealTime" }, log);
    }

    [Fact]
    public void LeavingFromOtherHandlersStopsTheSequence()
    {
        var sim = Flat();
        sim.Spawn("a", new(1, 1, 1));
        var log = new List<string>();
        sim.TurnStarted += x => log.Add($"start {x.Name}");
        sim.RoundStarted += r =>
        {
            log.Add($"round {r}");
            if (r == 2) sim.LeaveTurnMode();
        };
        sim.EnterTurnMode();
        sim.EndTurn();
        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.Equal(0, sim.Round);
        Assert.Equal(new[] { "round 1", "start a", "round 2" }, log);

        // And straight out again from ModeChanged on the way in: no round begins.
        var sim2 = Flat();
        sim2.Spawn("a", new(1, 1, 1));
        int rounds = 0;
        sim2.RoundStarted += _ => rounds++;
        sim2.ModeChanged += m => { if (m == TimeMode.TurnBased) sim2.LeaveTurnMode(); };
        sim2.EnterTurnMode();
        Assert.Equal(TimeMode.RealTime, sim2.Mode);
        Assert.Equal(0, sim2.Round);
        Assert.Equal(0, rounds);
    }

    [Fact]
    public void EndingTheTurnFromTurnStartedIsQueuedNotNested()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.Spawn("b", new(3, 1, 1));
        sim.Spawn("c", new(5, 1, 1));
        var log = new List<string>();
        int depth = 0, deepest = 0, passes = 0;
        sim.TurnEnded += x => log.Add($"end {x.Name}");
        sim.RoundStarted += r => log.Add($"round {r}");
        sim.TurnStarted += x =>
        {
            depth++;
            deepest = Math.Max(deepest, depth);
            log.Add($"start {x.Name}");
            // b and c always pass at once; so does a, for a thousand rounds.
            if (x != a || passes++ < 1000) sim.EndTurn();
            log.Add($"started {x.Name}");
            depth--;
        };

        sim.EnterTurnMode();

        Assert.Equal(1, deepest);
        Assert.Same(a, sim.ActiveAgent);
        Assert.Equal(1001, sim.Round);
        Assert.Equal(new[] { "round 1", "start a", "started a", "end a", "start b", "started b", "end b", "start c", "started c", "end c", "round 2" },
            log.Take(11));

        // The same from a plain EndTurn(): b and c pass, it is a's turn again.
        sim.EndTurn();
        Assert.Same(a, sim.ActiveAgent);
        Assert.Equal(1002, sim.Round);
        Assert.Equal(1, deepest);
    }

    [Fact]
    public void EnteringWithNowhereToSpreadLeavesTheOverlap()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolid(new(5, 0, 5), w.Materials.Id("stone")); // a pillar with room for one
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(5, 1, 5));

        sim.EnterTurnMode();
        Settle(sim);
        Assert.Equal(a.Cell, b.Cell);
        AssertAtRest(b);
        Assert.Same(a, sim.ActiveAgent);
        Assert.Empty(sim.ReachableCells(a)); // not even its own cell is its alone
        sim.EndTurn();
        Assert.Same(b, sim.ActiveAgent);
    }

    [Fact]
    public void AWayThatClosesMidMoveIsWalkedRoundAsFarAsPointsAllow()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(6, 1, 1))); // 10 of 12 points
        for (int i = 0; i < 10; i++) sim.Step();
        sim.World.SetSolidBox(new(4, 1, 1), new(4, 2, 1), sim.World.Materials.Id("stone"));
        Settle(sim);

        // Two steps done (4), then round the block: three orthogonal steps (6); the last
        // diagonal (3) is out of reach, so it stops one short of the goal.
        Assert.Equal((5, 1), (a.Cell.X, Math.Abs(a.Cell.Z - 1))); // either side will do
        AssertAtRest(a);
        Assert.Equal(2, a.ActionPoints);
    }

    [Fact]
    public void AWayThatClosesForGoodStopsTheMove()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(6, 1, 1)));
        for (int i = 0; i < 10; i++) sim.Step();
        sim.World.SetSolidBox(new(4, 1, 0), new(4, 2, Size - 1), sim.World.Materials.Id("stone"));
        Settle(sim);

        Assert.Equal(new Int3(3, 1, 1), a.Cell);
        AssertAtRest(a);
        Assert.Equal(8, a.ActionPoints); // only the steps taken were paid for
    }

    /// <summary>A few rounds of moving and digging in falling snow; <paramref name="idle"/> adds thinking time.</summary>
    private static string Script(int idle)
    {
        var sim = Flat();
        ushort snow = sim.World.Materials.Id("snow");
        for (int z = 3; z <= 8; z++) sim.World.SetFill(new(6, 1, z), snow, 255);
        for (int z = 0; z < Size; z++) sim.World.SetFill(new(3, 1, z), snow, 90);
        sim.Snowfall = 5;
        var a = sim.Spawn("a", new(1, 1, 5));
        var b = sim.Spawn("b", new(1, 1, 6));
        var c = sim.Spawn("c", new(1, 1, 5));
        c.Initiative = 1;
        sim.OrderGroupMove(new[] { a, b, c }, new(2, 1, 2));
        for (int i = 0; i < 25; i++) sim.Step();
        sim.EnterTurnMode();

        void Think() { for (int i = 0; i < idle; i++) sim.Step(); }
        void Act() { Think(); Settle(sim); Think(); }

        for (int round = 0; round < 4; round++)
        {
            Act();
            sim.OrderMove(c, new(9, 1, 9 - round));
            Act();
            sim.EndTurn();
            if (!sim.OrderShovel(a, new(6, 1, 5))) sim.OrderMove(a, new(8, 1, 2));
            Act();
            sim.OrderMove(a, new(5, 1, 4 + round));
            Act();
            sim.EndTurn();
            sim.OrderShovel(b, new(6, 1, 6 + round % 2));
            for (int i = 0; i < 20; i++) sim.Step();
            sim.EndTurn(); // sometimes mid-action
        }
        Act();
        sim.LeaveTurnMode();
        return Signature(sim);
    }

    [Fact]
    public void SameOrdersGiveTheSameWorld()
    {
        string first = Script(0);
        Assert.Equal(first, Script(0));
    }

    [Fact]
    public void ThinkingTimeDoesNotChangeTheOutcome()
    {
        Assert.Equal(Script(0), Script(37));
    }
}
