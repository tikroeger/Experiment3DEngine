using System.Diagnostics;
using Sim;
using Sim.Scenarios;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>
/// The budget for scenario logic: with 1 000 triggers and 200 zones, a step in which nothing
/// happens allocates nothing and costs well under 0.01 ms; a step in which every one of 20
/// agents changes cell, enters and leaves zones and sets off rules stays under 0.1 ms on average.
/// </summary>
[Collection("Timing")]
public class ScenarioTimingTests(ITestOutputHelper output)
{
    private const int Zones = 200, Triggers = 1000, Agents = 20;

    private static (Simulation Sim, Scenario Sc) Big()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(127, 0, 127), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        // 200 zones of 6 x 6 cells in a grid of 20 x 10.
        for (int i = 0; i < Zones; i++)
        {
            int x = i % 20 * 6, z = i / 20 * 6;
            w.Zones.Set(new Zone($"zone{i:000}", [Box3.Of(new(x, 1, z), new(x + 5, 1, z + 5))], i % 4 == 0 ? ["dark"] : null));
        }
        var sc = sim.Scenario;
        for (int i = 0; i < 20; i++) sc.State.DefineCounter($"c{i}");
        sc.State.DefineFlag("armed", true);
        for (int i = 0; i < 10; i++) sc.Timers.Add(ScenarioTimer.After($"t{i}", 1 + i * 0.37, everySeconds: 2 + i * 0.1, start: true));
        var triggers = new List<Trigger>();
        for (int i = 0; i < Triggers; i++)
        {
            string counter = $"c{i % 20}";
            triggers.Add((i % 5) switch
            {
                0 => new Trigger($"r{i}", TriggerSource.Enter($"zone{i / 5 % Zones:000}"), TriggerAction.Add(counter)) { If = sc.Condition("armed and tagged('party')"), Cooldown = 30 },
                1 => new Trigger($"r{i}", TriggerSource.Leave($"zone{i / 5 % Zones:000}"), TriggerAction.Raise($"left{i % 50}")) { Priority = i % 3 },
                2 => new Trigger($"r{i}", TriggerSource.Event($"left{i % 50}"), TriggerAction.Add(counter)) { If = sc.Condition($"{counter} < 1000000 and seconds >= 0") },
                3 => new Trigger($"r{i}", TriggerSource.CounterRisesTo(counter, 50 + i), TriggerAction.SetFlag("armed", i % 2 == 0)),
                _ => new Trigger($"r{i}", TriggerSource.Timer($"t{i % 10}"), TriggerAction.Add(counter, 2)) { If = sc.Condition("count(zone000, 'party') >= 0") },
            });
        }
        sc.Triggers.Add(triggers.ToArray());
        for (int i = 0; i < Agents; i++)
        {
            var a = sim.Spawn($"a{i}", new(3 + i * 6, 1, 3));
            if (i % 2 == 0) sc.State.Tag(a, "party");
        }
        return (sim, sc);
    }

    [Fact]
    public void AStepInWhichNothingHappensAllocatesNothingAndIsNearlyFree()
    {
        var (sim, sc) = Big();
        foreach (var t in sc.Timers.All) sc.Timers.Stop(t.Name);
        sc.Timers.Add(ScenarioTimer.After("far", 100_000, start: true)); // a running timer that is not due
        for (int i = 0; i < 200; i++) sc.Step(true);

        const int steps = 100_000;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < steps; i++) sc.Step(true);
        double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / steps;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        output.WriteLine($"idle step, {Triggers} triggers, {Zones} zones, {Agents} agents: {ms * 1000:0.000} µs, {allocated} bytes allocated");
        Assert.Equal(0, allocated);
        Assert.True(ms < 0.01, $"{ms} ms per idle step");
        Assert.Equal(steps + 200, sc.Clock.Ticks);
        _ = sim;
    }

    [Fact]
    public void AStepInWhichEveryAgentCrossesZonesAndSetsOffRulesStaysInBudget()
    {
        var (sim, sc) = Big();
        const int steps = 20_000;
        void Move(int step)
        {
            // Every agent to the next cell along a row, every tick: all of them changed cell.
            for (int i = 0; i < Agents; i++)
                sim.Teleport(sim.Agents[i], new((3 + i * 6 + step) % 120, 1, 3 + i * 3 % 60));
        }
        for (int i = 0; i < 500; i++) { Move(i); sc.Step(true); }

        long fired = sc.Triggers.All.Sum(t => t.Fired);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        double total = 0, worst = 0;
        for (int i = 500; i < 500 + steps; i++)
        {
            Move(i);
            long start = Stopwatch.GetTimestamp();
            sc.Step(true);
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            total += ms;
            worst = Math.Max(worst, ms);
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        fired = sc.Triggers.All.Sum(t => t.Fired) - fired;

        output.WriteLine($"busy step: {total / steps * 1000:0.00} µs on average, worst {worst * 1000:0.0} µs; {fired / (double)steps:0.0} triggers fired per step; " +
            $"{allocated / (double)steps:0.0} bytes allocated per step; {sc.Overflows} events dropped");
        Assert.True(fired > steps, "the rules hardly fired");
        Assert.Equal(0, sc.Overflows);
        Assert.True(total / steps < 0.1, $"{total / steps} ms per busy step");
    }

    [Fact]
    public void LoadingAThousandRulesFromDataIsQuick()
    {
        var (_, sc) = Big();
        string json = sc.ToJson();
        var (_, again) = Big0();
        long start = Stopwatch.GetTimestamp();
        again.LoadJson(json);
        double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        output.WriteLine($"reading {json.Length / 1024} KiB of rules ({Triggers} triggers): {ms:0.0} ms");
        Assert.Equal(Triggers, again.Triggers.All.Count);
        Assert.Equal(json, again.ToJson());
        Assert.True(ms < 500, $"{ms} ms");

        static (Simulation, Scenario) Big0()
        {
            var w = new World(MaterialTable.CreateDefault());
            var sim = new Simulation(w);
            for (int i = 0; i < Zones; i++)
                w.Zones.Set(new Zone($"zone{i:000}", [Box3.Of(new(i, 1, 0), new(i, 1, 0))]));
            return (sim, sim.Scenario);
        }
    }
}
