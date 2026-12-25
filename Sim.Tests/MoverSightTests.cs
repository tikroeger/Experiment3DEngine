using Sim;
using Sim.Ai;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>What NPCs on a mover see and who sees them, while it stands and all the way it goes.</summary>
public class MoverSightTests
{
    private static readonly NpcArchetype Watcher = new()
    {
        Name = "watcher",
        Senses = new SenseConfig { ViewRange = 30, FovRadians = 2 * Math.PI, MemorySeconds = 2 },
        Behaviours = new Behaviour[] { new Idle() },
    };

    private static NpcBrain Npc(Simulation sim, Int3 at, params Behaviour[] does)
    {
        var agent = sim.Spawn("npc" + sim.Agents.Count, at);
        agent.Team = 1; // team 0 is the player's: nobody thinks for them
        return (sim.Npcs ?? sim.EnableNpcs(1)).Add(agent, does.Length == 0 ? Watcher : Watcher with { Behaviours = does });
    }

    /// <summary>What is drawn as watched and what is detected are one answer, also for a cell somebody rides in.</summary>
    private static void AssertAgrees(NpcBrain brain, params Agent[] others)
    {
        var watched = new Dictionary<Int3, double>();
        brain.WatchedCells(watched);
        foreach (var a in others)
            Assert.Equal(brain.NoticeabilityOf(a), watched.GetValueOrDefault(a.Cell));
        foreach (var (cell, n) in watched) Assert.Equal(n, brain.NoticeabilityAt(cell));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShutCabinHidesWhoIsInItAllTheWay(bool upwards)
    {
        var w = Floor(40);
        ushort wood = w.Materials.Id("wood");
        var sim = new Simulation(w);
        var ends = upwards ? new MoverPoint[] { new(new(10, 1, 10), "a"), new(new(10, 7, 10), "b") } : new MoverPoint[] { new(new(10, 1, 10), "a"), new(new(18, 1, 10), "b") };
        var cabin = sim.Movers.Add(new MoverSpec("cabin", MoverBody.Cabin(new(2, 2, 2), wood, wood), ends) { Speed = 700, Acceleration = 300 })!;
        var inside = Npc(sim, new(10, 1, 10));
        var fellow = sim.Spawn("fellow", new(11, 1, 11));
        var outside = new[] { Npc(sim, new(6, 1, 10)), Npc(sim, new(14, 1, 16)), Npc(sim, new(25, 1, 11)) };
        var all = outside.Select(b => b.Agent).ToArray();
        sim.Movers.GoTo(cabin, "b");
        int moving = 0;
        for (int i = 0; i < 1500; i++)
        {
            sim.Step();
            if (!cabin.InGrid) moving++;
            Assert.True(inside.NoticeabilityOf(fellow) > 0, $"tick {i} at {cabin.Origin}");
            foreach (var b in outside)
            {
                Assert.True(inside.NoticeabilityOf(b.Agent) == 0, $"sees {b.Agent.Cell} from {cabin.Position} at tick {i}");
                Assert.True(b.NoticeabilityOf(inside.Agent) == 0 && b.NoticeabilityOf(fellow) == 0, $"seen from {b.Agent.Cell} in {cabin.Position} at tick {i}");
            }
            if (i % 10 != 0) continue;
            AssertAgrees(inside, all.Append(fellow).ToArray());
            foreach (var b in outside) AssertAgrees(b, inside.Agent, fellow);
        }
        Assert.Equal("b", cabin.CurrentStop);
        Assert.True(moving > 400, $"{moving}");
    }

    [Fact]
    public void WhoRidesOnAnOpenPlatformSeesAndIsSeenAllTheWay()
    {
        var w = Floor(40);
        var sim = new Simulation(w);
        var slabs = from z in Enumerable.Range(0, 2) from x in Enumerable.Range(0, 2) select new MoverCell(new(x, 0, z), w.Materials.Id("stone"), CellShape.Slab);
        var raft = sim.Movers.Add(new MoverSpec("raft", new MoverBody(slabs), new MoverPoint[] { new(new(10, 1, 10), "a"), new(new(10, 4, 10)), new(new(18, 4, 10), "b") }) { Speed = 700 })!;
        var rider = Npc(sim, new(10, 1, 10));
        var other = Npc(sim, new(14, 1, 16));
        sim.Movers.GoTo(raft, "b");
        double before = 0;
        for (int i = 0; i < 1500; i++)
        {
            sim.Step();
            double n = other.NoticeabilityOf(rider.Agent);
            Assert.True(n > 0 && rider.NoticeabilityOf(other.Agent) > 0, $"tick {i} at {raft.Origin}");
            Assert.True(i == 0 || Math.Abs(n - before) < 0.06, $"{before} to {n} at tick {i}"); // no more than a cell makes
            before = n;
            if (i % 10 != 0) continue;
            AssertAgrees(other, rider.Agent);
            AssertAgrees(rider, other.Agent);
        }
        Assert.Equal("b", raft.CurrentStop);
    }

    [Fact]
    public void WhoGoesToLookAtSomethingRemembersItWhileWaitingForALiftAndRidingIt()
    {
        var (sim, _) = Lift(with: s => s with { Speed = 300, Start = 1 });
        var brain = Npc(sim, new(1, 1, 5), new Investigate { GiveUpSeconds = 100 }, new Idle());
        Run(sim, 20);
        brain.SetInterest(new(14, 6, 5), InterestKind.Noise);
        bool waited = false, rode = false;
        for (int i = 0; i < 6000 && brain.Agent.Cell.Y != 6; i++)
        {
            sim.Step();
            var stage = sim.Movers.TripOf(brain.Agent)?.Stage;
            waited |= stage == TripStage.Waiting;
            rode |= stage == TripStage.Riding;
            Assert.NotNull(brain.Interest); // though it remembers things for two seconds only
        }
        Assert.True(waited && rode && brain.Agent.Cell.Y == 6);
    }

    /// <summary>Two cabins with a wall in common, both on the way: when one lets go of it, it is still the other's.</summary>
    [Fact]
    public void AWallTwoMoversShareStaysWhileOneOfThemIsThere()
    {
        var w = Floor(20);
        ushort wood = w.Materials.Id("wood");
        var sim = new Simulation(w);
        Mover Cabin(string name, int x, int speed) => sim.Movers.Add(new MoverSpec(name, MoverBody.Cabin(new(2, 2, 2), wood, wood),
            new MoverPoint[] { new(new(x, 1, 5), "down", 10), new(new(x, 6, 5), "up", 10) }) { Schedule = MoverSchedule.BackAndForth, Speed = speed })!;
        var both = new[] { Cabin("left", 5, 1500), Cabin("right", 7, 1100) };
        int together = 0;
        for (int i = 0; i < 3000; i++)
        {
            sim.Step();
            if (both.All(m => !m.InGrid)) together++;
            foreach (var m in both)
            {
                foreach (var (f, _) in m.ClaimedFaces) Assert.True(w.Claims!.Face(f), $"{m} has lost {f} at tick {i}");
                foreach (var c in m.ClaimedCells) Assert.NotEqual(0, w.Claims!.OwnerOf(c));
            }
            if (both.All(m => m.InGrid)) Assert.Null(w.Claims);
        }
        Assert.True(together > 500);
    }
}
