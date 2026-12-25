using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Whoever is asked out of the way of a mover or of something that falls gets out of it, though allies stand all around.</summary>
public class MoverAsideTests
{
    private static readonly Int3 Here = new(11, 1, 9);
    private static readonly Int3[] Around =
        { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1), new(1, 0, 1), new(-1, 0, 1), new(1, 0, -1), new(-1, 0, -1) };

    /// <summary>Somebody in the way of what comes, with so many allies beside them.</summary>
    private static (Simulation Sim, Agent Under, Func<bool> There) Scene(string what, int allies)
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        ushort wood = w.Materials.Id("wood");
        if (what == "slide") w.SetSolidBox(new(12, 1, 9), new(12, 2, 9), w.Materials.Id("stone"));
        var a = sim.Spawn("under", Here);
        foreach (var d in Around.Take(allies))
            if (Nav.IsStandable(w, Here + d)) sim.Spawn("by" + d, Here + d);
        if (what == "crate")
        {
            sim.Falls.Enabled = true;
            var crate = w.Entities.Spawn("crate", Here with { Y = 6 })!;
            return (sim, a, () => crate.Cell == Here);
        }
        var points = what == "lift" ? new MoverPoint[] { new(Here with { Y = 6 }, "a"), new(Here, "b") } : new MoverPoint[] { new(Here with { X = 6 }, "a"), new(Here, "b") };
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(1, 1, wood), points) { MaxHoldTicks = 0, OnAgent = MoverRule.Push })!;
        sim.Movers.GoTo(m, "b");
        return (sim, a, () => m.CurrentStop == "b");
    }

    [Theory]
    [InlineData("lift", 1)]
    [InlineData("lift", 4)]
    [InlineData("lift", 8)]
    [InlineData("slide", 4)]
    [InlineData("slide", 8)]
    [InlineData("crate", 1)]
    [InlineData("crate", 4)]
    [InlineData("crate", 8)]
    public void WhoeverIsAskedAsideGoesThoughAlliesStandThere(string what, int allies)
    {
        var (alone, _, isThere) = Scene(what, 0);
        int best = Until(alone, isThere);
        foreach (string orders in new[] { "none", "go", "stop" })
        {
            var (sim, a, there) = Scene(what, allies);
            var kept = new List<(int Tick, byte[] File)>();
            int n = 0;
            for (; !there(); n++)
            {
                Assert.True(n < best + 60, $"{what}, {allies} allies, orders {orders}: never comes; {a.Cell} held {a.Held}, {sim.Movers.All.FirstOrDefault()?.BlockedBy}");
                if (orders == "go" && n % 7 == 0) sim.OrderMove(a, new(11, 1, 15));
                if (orders == "stop" && n % 7 == 0) sim.Stop(a);
                sim.Step();
                if (orders == "none" && n % 5 == 0) kept.Add((n + 1, Save(sim)));
            }
            Assert.NotEqual(Here, a.Cell);
            Run(sim, 60);
            foreach (var (tick, file) in kept)
            {
                var again = Load(file);
                Run(again, n - tick + 60);
                Assert.True(Save(sim).AsSpan().SequenceEqual(Save(again)), $"{what}, {allies} allies: saved at {tick}");
            }
        }
    }

    [Theory]
    [InlineData("lift")]
    [InlineData("crate")]
    public void OneGoesWhereNobodyStandsIfThereIsSuchAPlace(string what)
    {
        foreach (int left in new[] { 0, 1, 2, 3 })
        {
            var (sim, a, there) = Scene(what, 0);
            for (int i = 0; i < 4; i++) if (i != left) sim.Spawn("by" + i, Here + Around[i]);
            Until(sim, there, 400);
            Assert.Equal(Here + Around[left], a.Cell);
        }
    }

    /// <summary>Those beside want to go on themselves, through the one in the middle and each other: they would be waited for the longest.</summary>
    [Fact]
    public void AlsoWhenTheAlliesAreOnTheirWayThemselves()
    {
        foreach (string what in new[] { "lift", "slide", "crate" })
        {
            var (sim, a, there) = Scene(what, 8);
            var others = sim.Agents.Where(x => x != a).ToList();
            var r = new Random(5);
            int n = 0;
            for (; !there(); n++)
            {
                Assert.True(n < 700, $"{what}: never comes; {a.Cell} held {a.Held}");
                if (n % 11 == 0) foreach (var x in others) sim.OrderMove(x, Here + Around[r.Next(8)] + Around[r.Next(8)]);
                sim.Step();
            }
        }
    }

    [Theory]
    [InlineData("lift")]
    [InlineData("slide")]
    [InlineData("crate")]
    public void InTurnsAsWell(string what)
    {
        foreach (int allies in new[] { 1, 4, 8 })
        {
            var (sim, a, there) = Scene(what, allies);
            sim.EnterTurnMode();
            int turns = 0;
            for (; !there(); turns++)
            {
                Assert.True(turns < 400, $"{what}, {allies} allies: never comes; {a.Cell} held {a.Held}, {sim.Movers.All.FirstOrDefault()?.BlockedBy}");
                sim.EndTurn();
                Run(sim, 3);
            }
            Assert.NotEqual(Here, a.Cell);
        }
    }

    /// <summary>It stays nowhere and waits for nobody: people get on all the same, and off from the middle of its deck.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void OneThatNeverStaysCanBeRidden(int size)
    {
        var w = Floor();
        w.SetSolidBox(new(8, 5, 0), new(20, 5, 20), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        int x = 8 - size;
        sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(size, size, w.Materials.Id("wood")), new MoverPoint[] { new(new(x, 1, 5), "a", 0), new(new(x, 6, 5), "b", 0) })
            { MaxHoldTicks = 0, Schedule = MoverSchedule.BackAndForth });
        var on = sim.Spawn("on", new(x + size / 2, 1, 5 + size / 2));
        var beside = sim.Spawn("beside", new(x + size / 2, 1, 2));
        Int3 one = new(12, 6, 5), other = new(12, 6, 8);
        Assert.True(sim.OrderMove(on, one));
        Assert.True(sim.OrderMove(beside, other));
        Until(sim, () => on.Cell == one && beside.Cell == other, 4000);
    }
}
