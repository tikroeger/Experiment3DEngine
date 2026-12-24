using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>Allies that keep off each other on stairs, in corridors and at doors, and never block each other for good.</summary>
public class AllySpacingTests
{
    /// <summary>Steps until everybody has arrived. Returns the ticks taken and how many of them two that were walking shared a cell.</summary>
    private static (int Ticks, int Shared) Walk(Simulation sim, int max = 6000)
    {
        int ticks = 0, shared = 0;
        while (sim.Agents.Any(a => a.Moving))
        {
            Assert.True(ticks < max, "somebody is stuck");
            sim.Step();
            ticks++;
            if (sim.Agents.Where(a => a.Path != null).GroupBy(a => a.Cell).Any(g => g.Count() > 1)) shared++;
        }
        return (ticks, shared);
    }

    /// <summary>A staircase one cell wide between walls, half a metre a step, from (4, 1, 5) up to a platform three metres high from x = 10 on.</summary>
    private static World Staircase()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        for (int half = 1; half <= 5; half++)
        {
            int x = 4 + half;
            for (int y = 1; y <= half / 2; y++) w.SetSolid(new(x, y, 5), stone);
            if (half % 2 == 1) w.SetSolid(new(x, 1 + half / 2, 5), stone, CellShape.Slab);
            for (int y = 1; y <= 6; y++)
            {
                w.SetSolid(new(x, y, 4), stone);
                w.SetSolid(new(x, y, 6), stone);
            }
        }
        w.SetSolidBox(new(10, 1, 2), new(18, 3, 8), stone);
        return w;
    }

    /// <summary>A corridor one cell wide along x at z = 5, from x = 5 to 17, between two rooms.</summary>
    private static World Corridor()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        for (int x = 5; x <= 17; x++)
        for (int z = 0; z < Size; z++)
        for (int y = 1; y <= 3; y++)
            if (z != 5) w.SetSolid(new(x, y, z), stone);
        return w;
    }

    [Fact]
    public void ThreeGoUpAStaircaseInFile()
    {
        var (ticks, shared) = Run(true);
        Assert.Equal(0, shared); // (one that has arrived on the platform is walked past after a short wait)
        var (alone, _) = Run(false);
        Assert.InRange(ticks, alone, alone + 120); // in file, but not much slower

        static (int, int) Run(bool spacing)
        {
            var sim = NewSim(Staircase());
            sim.AllySpacing = spacing;
            var party = new[] { sim.Spawn("a", new(2, 1, 5)), sim.Spawn("b", new(2, 1, 4)), sim.Spawn("c", new(2, 1, 6)) };
            Assert.Equal(3, sim.OrderGroupMove(party, new(14, 4, 5)));
            var result = Walk(sim);
            Assert.All(party, a => Assert.Equal(4, a.Cell.Y));
            return result;
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(4, 2)]
    public void TwoGroupsMeetingInACorridorGetPast(int left, int right)
    {
        var sim = NewSim(Corridor());
        var goals = new Dictionary<Agent, Int3>();
        for (int i = 0; i < left; i++) goals[sim.Spawn($"l{i}", new(3 - i % 2, 1, 4 + i))] = new(20, 1, 3 + i);
        for (int i = 0; i < right; i++) goals[sim.Spawn($"r{i}", new(19 + i % 2, 1, 4 + i))] = new(2, 1, 3 + i);
        foreach (var (agent, goal) in goals) Assert.True(sim.OrderMove(agent, goal));
        var (ticks, _) = Walk(sim);
        Assert.All(goals, g => Assert.Equal(g.Value, g.Key.Cell));
        Assert.True(ticks < 1500, $"{ticks} ticks");
    }

    [Fact]
    public void TwoMeetingInADoorwayGetPast()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        Agent a = sim.Spawn("a", new(WallX - 4, 1, DoorZ)), b = sim.Spawn("b", new(WallX + 3, 1, DoorZ));
        sim.OrderMove(a, b.Cell);
        sim.OrderMove(b, a.Cell);
        var (ticks, _) = Walk(sim);
        Assert.Equal((new Int3(WallX + 3, 1, DoorZ), new Int3(WallX - 4, 1, DoorZ)), (a.Cell, b.Cell));
        Assert.True(ticks < 300, $"{ticks} ticks");
    }

    [Fact]
    public void OnePassesAnAllyAtWorkInTheWayAfterAShortWait()
    {
        var sim = NewSim(Corridor());
        var stands = sim.Spawn("stands", new(10, 1, 5));
        var a = sim.Spawn("a", new(7, 1, 5));
        sim.OrderMove(a, new(14, 1, 5));
        int waited = 0;
        while (a.Moving)
        {
            sim.Step();
            if (!a.Waiting) continue;
            waited++;
            Assert.Equal((new Int3(9, 1, 5), 9.5), (a.Cell, a.X));
        }
        Assert.Equal(Simulation.ShortWait, waited);
        Assert.Equal(new Int3(14, 1, 5), a.Cell);
        Assert.Equal(new Int3(10, 1, 5), stands.Cell);
    }

    [Fact]
    public void ARingOfAgentsEachWantingTheNextOnesCellComesLoose()
    {
        // Four in a square of which each wants to go round by one.
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        for (int x = 4; x <= 7; x++)
        for (int z = 4; z <= 7; z++)
            if (x is 4 or 7 || z is 4 or 7)
                for (int y = 1; y <= 2; y++) w.SetSolid(new(x, y, z), stone);
        var sim = NewSim(w);
        var ring = new Int3[] { new(5, 1, 5), new(6, 1, 5), new(6, 1, 6), new(5, 1, 6) };
        var agents = ring.Select((c, i) => sim.Spawn($"a{i}", c)).ToArray();
        for (int i = 0; i < 4; i++) Assert.True(sim.OrderMove(agents[i], ring[(i + 1) % 4]));
        var (ticks, _) = Walk(sim);
        Assert.InRange(ticks, 1, Simulation.LongWait + 120);
        for (int i = 0; i < 4; i++) Assert.Equal(ring[(i + 1) % 4], agents[i].Cell);
    }

    [Fact]
    public void OnlyAlliesKeepOff()
    {
        int Ticks(bool sameTeam)
        {
            var sim = NewSim(Corridor());
            sim.Spawn("stands", new(10, 1, 5)).Team = sameTeam ? 0 : sim.Factions.Define("others");
            var a = sim.Spawn("a", new(7, 1, 5));
            sim.OrderMove(a, new(14, 1, 5));
            return Walk(sim).Ticks;
        }
        Assert.InRange(Ticks(true) - Ticks(false), Simulation.ShortWait - 1, Simulation.ShortWait + 1); // to the fraction of a tick left over
    }

    [Fact]
    public void OneThatWaitsTakesOrdersFromWhereItStands()
    {
        Simulation Start(out Agent a)
        {
            var sim = NewSim(Corridor());
            sim.Spawn("stands", new(10, 1, 5));
            a = sim.Spawn("a", new(7, 1, 5));
            sim.OrderMove(a, new(14, 1, 5));
            for (int i = 0; i < 500 && !a.Waiting; i++) sim.Step();
            Assert.True(a.Waiting && a.Moving);
            return sim;
        }
        var here = new Int3(9, 1, 5);
        var sim = Start(out var a);
        sim.Stop(a);
        Assert.False(a.Moving || a.Waiting);
        sim.Step();
        Assert.Equal((here, 9.5), (a.Cell, a.X));

        sim = Start(out a);
        sim.OrderMove(a, new(6, 1, 5));
        for (int i = 0; i < 300 && a.Moving; i++) { sim.Step(); Assert.True(a.X <= 9.5); }
        Assert.Equal(new Int3(6, 1, 5), a.Cell);

        sim = Start(out a);
        sim.EnterTurnMode();
        Settle(sim);
        Assert.Equal((here, 9.5), (a.Cell, a.X));

        // An order given again at every tick does not make it wait for ever.
        sim = Start(out a);
        for (int i = 0; i < 300; i++) { sim.OrderMove(a, new(14, 1, 5)); sim.Step(); }
        Assert.Equal(new Int3(14, 1, 5), a.Cell);
        Assert.False(a.Waiting);
    }

    [Fact]
    public void WaitingIsSavedExactly()
    {
        Simulation Start()
        {
            var sim = NewSim(Corridor());
            for (int i = 0; i < 3; i++)
            {
                sim.OrderMove(sim.Spawn($"l{i}", new(3 - i, 1, 5)), new(20 + i, 1, 5));
                sim.OrderMove(sim.Spawn($"r{i}", new(19 + i, 1, 5)), new(3 - i, 1, 5));
            }
            for (int i = 0; i < 1000 && sim.Agents.Count(a => a.Waiting) < 3; i++) sim.Step();
            Assert.True(sim.Agents.Count(a => a.Waiting) >= 3);
            return sim;
        }
        var straight = Start();
        byte[] save = Saved(straight.World);
        var resumed = Load(save);
        Assert.Equal(save, Saved(resumed.World));
        for (int i = 0; i < 900; i++) { straight.Step(); resumed.Step(); }
        Assert.All(resumed.Agents, a => Assert.False(a.Moving));
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void ManyInATangleAllArrive()
    {
        var sim = NewSim(Corridor());
        var random = new Random(5);
        for (int i = 0; i < 16; i++) sim.Spawn($"a{i}", new(random.Next(0, 24), 1, 5));
        for (int round = 0; round < 6; round++)
        {
            var goals = sim.Agents.ToDictionary(a => a, _ => new Int3(random.Next(0, 24), 1, 5));
            foreach (var (agent, goal) in goals) Assert.True(sim.OrderMove(agent, goal));
            Walk(sim, 8000);
            Assert.All(goals, g => Assert.Equal(g.Value, g.Key.Cell));
        }
    }
}
