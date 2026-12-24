using Sim;
using Xunit;

namespace Sim.Tests;

public class StepOrderTests
{
    private static Simulation NewSim() => new(DemoWorld.Create());

    private static Simulation Flat()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        return new Simulation(w) { WeatherArea = (0, 0, 11, 11, 6) };
    }

    [Fact]
    public void SystemsRunByPhaseThenOrderThenTheOrderTheyWereAdded()
    {
        var sim = NewSim();
        var log = new List<string>();
        sim.AddSystem("late", StepPhase.AfterAgents, 10, _ => log.Add("late"));
        sim.AddSystem("world", StepPhase.AfterWorld, 0, _ => log.Add("world"));
        sim.AddSystem("first", StepPhase.BeforeAgents, 0, _ => log.Add("first"));
        sim.AddSystem("early-b", StepPhase.AfterAgents, 0, _ => log.Add("early-b"));
        sim.AddSystem("early-c", StepPhase.AfterAgents, 0, _ => log.Add("early-c"));
        sim.AddSystem("earliest", StepPhase.AfterAgents, -5, _ => log.Add("earliest"));

        sim.Step();
        Assert.Equal(new[] { "first", "earliest", "early-b", "early-c", "late" }, log);
        Assert.Equal(new[] { "earliest", "early-b", "early-c", "late" }, sim.SystemsIn(StepPhase.AfterAgents));

        log.Clear();
        for (int i = 1; i < Simulation.MaterialInterval; i++) sim.Step();
        Assert.Equal(1, log.Count(n => n == "world"));
        Assert.Equal("world", log[^1]);
    }

    [Fact]
    public void ASystemSeesTheTickAndRunsBeforeOrAfterAgentsMove()
    {
        var sim = Flat();
        var agent = sim.Spawn("a", new(1, 1, 1));
        Assert.True(sim.OrderMove(agent, new(6, 1, 1)));
        var before = new List<(long, double)>();
        var after = new List<(long, double)>();
        sim.AddSystem("before", StepPhase.BeforeAgents, 0, info => before.Add((info.Tick, agent.X)));
        sim.AddSystem("after", StepPhase.AfterAgents, 0, info => after.Add((info.Tick, agent.X)));
        sim.Step();
        sim.Step();
        Assert.Equal(1, before[0].Item1);
        Assert.Equal(2, before[1].Item1);
        Assert.NotEqual(before[0].Item2, after[0].Item2); // the agent moved between the two phases
        Assert.Equal(after[0].Item2, before[1].Item2);    // and not between the ticks
    }

    [Fact]
    public void InTurnModeTimeAdvancesOnlyWhileSomebodyActs()
    {
        var sim = Flat();
        var agent = sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        int idle = 0, advancing = 0, world = 0;
        sim.AddSystem("count", StepPhase.AfterAgents, 0, info =>
        {
            Assert.True(info.TurnBased);
            if (info.TimeAdvances) advancing++; else idle++;
        });
        sim.AddSystem("world", StepPhase.AfterWorld, 0, info => { Assert.True(info.TimeAdvances); world++; });

        for (int i = 0; i < 50; i++) sim.Step();
        Assert.Equal(50, idle);
        Assert.Equal(0, advancing);
        Assert.Equal(0, world);

        Assert.Same(agent, sim.ActiveAgent);
        Assert.True(sim.OrderMove(agent, new(3, 1, 1)));
        for (int i = 0; i < 600 && sim.ActionInProgress; i++) sim.Step();
        Assert.True(advancing > 0);
        Assert.Equal(sim.ActionTicks, advancing);
        Assert.Equal(sim.ActionTicks / Simulation.MaterialInterval, world);
    }

    [Fact]
    public void AddingOrRemovingASystemFromInsideOneTakesEffectFromTheNextPhase()
    {
        var sim = NewSim();
        var log = new List<string>();
        sim.AddSystem("a", StepPhase.AfterAgents, 0, _ =>
        {
            log.Add("a");
            if (sim.RemoveSystem("b")) sim.AddSystem("c", StepPhase.AfterAgents, 1, _ => log.Add("c"));
        });
        sim.AddSystem("b", StepPhase.AfterAgents, 1, _ => log.Add("b"));
        sim.Step();
        Assert.Equal(new[] { "a", "b" }, log); // b was already on this tick's list
        log.Clear();
        sim.Step();
        Assert.Equal(new[] { "a", "c" }, log);
    }

    /// <summary>Adds a system to every phase that sums up what it is told has elapsed.</summary>
    private static long[] Clocks(Simulation sim)
    {
        var sums = new long[3];
        foreach (var phase in Enum.GetValues<StepPhase>())
            sim.AddSystem("clock" + phase, phase, 0, info => sums[(int)phase] += info.Elapsed);
        return sums;
    }

    [Fact]
    public void AllPhasesAndTheSimulationAgreeOnTheTimeInBothModes()
    {
        var sim = Flat();
        var a = sim.Spawn("a", new(1, 1, 1));
        var clocks = Clocks(sim);
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(60, sim.Time);
        Assert.Equal(new long[] { 60, 60, 60 }, clocks);

        sim.EnterTurnMode();
        for (int i = 0; i < 100; i++) sim.Step(); // a player thinks
        Assert.Equal(60, sim.Time);

        Assert.True(sim.OrderMove(a, new(3, 1, 1)));
        while (sim.ActionInProgress) sim.Step();
        long acted = sim.ActionTicks;
        Assert.True(acted > 0);
        Assert.Equal(60 + acted, sim.Time);

        sim.EndTurn(); // the only one of the round: the world settles for a second
        Assert.Equal(2, sim.Round);
        Assert.Equal(60 + acted + 60, sim.Time);
        Assert.Equal(sim.Time, clocks[0]);
        Assert.Equal(sim.Time, clocks[1]);
        Assert.Equal(60 + acted / Simulation.MaterialInterval * Simulation.MaterialInterval + 60, clocks[2]);

        var other = Flat();
        WorldSerializer.LoadInto(other.World, new MemoryStream(Save(sim.World)));
        Assert.Equal(sim.Time, other.Time);
        WorldSerializer.LoadInto(other.World, new MemoryStream(OldFormats.Write(other.World, 5)));
        Assert.Equal(0, other.Time);
    }

    [Fact]
    public void ATurnEndedByASystemEndsAfterItsPhase()
    {
        var sim = Flat();
        sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        var log = new List<string>();
        bool inside = false;
        sim.AddSystem("ender", StepPhase.AfterAgents, 0, info =>
        {
            Assert.False(inside); // never run inside itself, although ending the round runs all systems
            inside = true;
            log.Add($"ender {info.Elapsed}");
            if (log.Count == 1 || info.Elapsed == 6) sim.EndTurn(); // while settling it does nothing
            Assert.Equal(1, sim.Round);
            inside = false;
        });
        sim.AddSystem("next", StepPhase.AfterAgents, 1, info => log.Add($"next {info.Elapsed}"));
        sim.Step();
        Assert.Equal(2, sim.Round);
        Assert.Equal(new[] { "ender 0", "next 0", "ender 6", "next 6" }, log.Take(4));
        Assert.Equal(2 + 2 * sim.RoundSettleSteps, log.Count);
    }

    [Fact]
    public void ASystemMayLeaveTurnModeWhileTheWorldSettles()
    {
        var sim = Flat();
        sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        int rounds = 0, worldSteps = 0;
        sim.RoundStarted += _ => rounds++;
        sim.AddSystem("out", StepPhase.AfterWorld, 0, _ => { if (++worldSteps == 3) sim.LeaveTurnMode(); });
        sim.EndTurn();
        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.Equal((0, 3), (rounds, worldSteps));
        for (int i = 0; i < 12; i++) sim.Step();
        Assert.Equal(5, worldSteps);
    }

    [Fact]
    public void ASystemMayNotStepTheSimulationAndOneThatThrowsLeavesItUsable()
    {
        var sim = NewSim();
        int after = 0;
        sim.AddSystem("nested", StepPhase.AfterAgents, 0, _ => sim.Step());
        sim.AddSystem("after", StepPhase.AfterAgents, 1, _ => after++);
        Assert.Throws<InvalidOperationException>(sim.Step);
        Assert.Equal(1, sim.Tick); // the inner step was refused before it changed anything
        Assert.True(sim.RemoveSystem("nested"));
        sim.Step();
        Assert.Equal(1, after);
    }

    [Fact]
    public void NamesAreUniqueAcrossPhases()
    {
        var sim = NewSim();
        sim.AddSystem("x", StepPhase.BeforeAgents, 0, _ => { });
        Assert.Throws<ArgumentException>(() => sim.AddSystem("x", StepPhase.AfterWorld, 0, _ => { }));
        Assert.True(sim.RemoveSystem("x"));
        Assert.False(sim.RemoveSystem("x"));
        sim.AddSystem("x", StepPhase.AfterWorld, 0, _ => { });
    }

    [Fact]
    public void SystemsThatDoNothingDoNotChangeARun()
    {
        var plain = NewSim();
        var hooked = NewSim();
        foreach (var phase in new[] { StepPhase.BeforeAgents, StepPhase.AfterAgents, StepPhase.AfterWorld })
            hooked.AddSystem("noop" + phase, phase, 0, _ => { });
        plain.Snowfall = hooked.Snowfall = 40;
        for (int i = 0; i < 600; i++) { plain.Step(); hooked.Step(); }
        Assert.Equal(Save(plain.World), Save(hooked.World));
    }

    private static byte[] Save(World world)
    {
        using var stream = new MemoryStream();
        WorldSerializer.Save(world, stream);
        return stream.ToArray();
    }
}

public class ZoneTests
{
    [Fact]
    public void AZoneHoldsTheCellsOfItsBoxesAndNoOthers()
    {
        var zone = new Zone("garden", new[]
        {
            Box3.Of(new Int3(5, 0, 5), new Int3(2, 0, 2)),
            new Box3(new Int3(10, 0, 2), new Int3(10, 1, 2)),
        }, tags: new[] { "outdoor", "job" }, data: new Dictionary<string, string> { ["pay"] = "12" });

        Assert.True(zone.Contains(new Int3(2, 0, 2)));
        Assert.True(zone.Contains(new Int3(5, 0, 5)));
        Assert.True(zone.Contains(new Int3(10, 1, 2)));
        Assert.False(zone.Contains(new Int3(7, 0, 3)));  // inside the bounds, in neither box
        Assert.False(zone.Contains(new Int3(3, 1, 3)));
        Assert.Equal(new Box3(new Int3(2, 0, 2), new Int3(10, 1, 5)), zone.Bounds);
        Assert.True(zone.HasTag("job"));
        Assert.Equal(new[] { "job", "outdoor" }, zone.Tags);
        Assert.Equal("12", zone.Data["pay"]);
        Assert.Equal(16, zone.Boxes[0].CellCount);
    }

    [Fact]
    public void AZoneNeedsANameAndProperBoxes()
    {
        Assert.Throws<ArgumentException>(() => new Zone("", new[] { new Box3(Int3.Zero, Int3.Zero) }));
        Assert.Throws<ArgumentException>(() => new Zone("empty", Array.Empty<Box3>()));
        Assert.Throws<ArgumentException>(() => new Zone("backwards", new[] { new Box3(new Int3(3, 0, 0), new Int3(1, 0, 0)) }));
    }

    [Fact]
    public void TheSetFindsZonesByNameAndByCellInNameOrder()
    {
        var world = DemoWorld.Create();
        var changes = new List<string>();
        world.Zones.Changed += changes.Add;
        world.Zones.Set(new Zone("yard", new[] { new Box3(new Int3(0, 0, 0), new Int3(9, 3, 9)) }));
        world.Zones.Set(new Zone("bed", new[] { new Box3(new Int3(4, 0, 4), new Int3(4, 0, 4)) }));
        world.Zones.Set(new Zone("street", new[] { new Box3(new Int3(20, 0, 0), new Int3(25, 0, 9)) }));

        Assert.Equal(new[] { "bed", "street", "yard" }, world.Zones.All.Select(z => z.Name));
        var found = new List<Zone>();
        world.Zones.At(new Int3(4, 0, 4), found);
        Assert.Equal(new[] { "bed", "yard" }, found.Select(z => z.Name));
        Assert.True(world.Zones.Contains("street", new Int3(22, 0, 3)));
        Assert.False(world.Zones.Contains("nowhere", new Int3(22, 0, 3)));
        Assert.Throws<KeyNotFoundException>(() => world.Zones["nowhere"]);

        world.Zones.Set(new Zone("bed", new[] { new Box3(new Int3(6, 0, 6), new Int3(6, 0, 6)) })); // replaced
        Assert.False(world.Zones.Contains("bed", new Int3(4, 0, 4)));
        Assert.True(world.Zones.Remove("yard"));
        Assert.False(world.Zones.Remove("yard"));
        Assert.Equal(2, world.Zones.Count);
        Assert.Equal(new[] { "yard", "bed", "street", "bed", "yard" }, changes);
    }
}
