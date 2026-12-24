using Sim;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>Scenario rules about agents when others have left, so that ids are no positions any more.</summary>
public class ScenarioLeavingTests
{
    private static Simulation Set(bool populate)
    {
        var sim = ScenarioKit.Flat(populate);
        var sc = sim.Scenario;
        sc.State.DefineCounter("in");
        sc.State.DefineCounter("out");
        sc.State.DefineFlag("empty");
        sim.Zone("hall", new(4, 1, 4), new(8, 1, 8));
        sim.Zone("yard", new(10, 1, 4), new(20, 1, 8));
        sc.Triggers.Add(new Trigger("in", TriggerSource.Enter("hall"), TriggerAction.Add("in"), TriggerAction.Tag("seen")));
        sc.Triggers.Add(new Trigger("out", TriggerSource.Leave("hall"), TriggerAction.Add("out"), TriggerAction.Tag("been out")));
        return sim;
    }

    private static Simulation Load(byte[] file)
    {
        var sim = Set(populate: false);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    [Fact]
    public void ZonesNoticeTheRightAgentWhenSomebodyOfALowerIdHasLeft()
    {
        var sim = Set(populate: true);
        var gone = sim.Spawn("gone", new(1, 1, 1));
        var walker = sim.Spawn("walker", new(6, 1, 6));
        var idle = sim.Spawn("idle", new(15, 1, 6));
        sim.Step();
        sim.Despawn(gone);
        sim.Step();
        var copy = Load(ScenarioKit.Saved(sim.World));
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(copy.World));

        foreach (var s in new[] { sim, copy })
        {
            var log = new List<string>();
            var told = new List<string>();
            s.Scenario.EventRaised += e => { if (e.Kind is ScenarioEventKind.RegionEnter or ScenarioEventKind.RegionLeave) log.Add($"{e.Kind} {e.Name} {s.Scenario.EventAgent?.Name}"); };
            s.Scenario.Zones.Entered += (zone, agent) => told.Add($"in {zone.Name} {agent.Name}");
            s.Scenario.Zones.Left += (zone, agent) => told.Add($"out {zone.Name} {agent.Name}");
            s.Step();
            Assert.Empty(log); // nobody has moved
            var w = s.AgentById(walker.Id)!;
            Assert.True(s.OrderMove(w, new(12, 1, 6)));
            for (int i = 0; i < 600 && w.Moving; i++) s.Step();
            s.Step();
            Assert.Equal(["RegionLeave hall walker", "RegionEnter yard walker"], log);
            Assert.Equal(["out hall walker", "in yard walker"], told);
            Assert.Equal(2, s.Scenario.Zones.Count("yard"));
            Assert.True(s.Scenario.HasTag(w, "been out"));
            Assert.False(s.Scenario.HasTag(s.AgentById(idle.Id)!, "been out"));
            // A new one is noticed as new, not taken for one that was there.
            s.Spawn("new", new(6, 1, 6));
            s.Step();
            Assert.Equal("RegionEnter hall new", log[^1]);
            Assert.Equal(3, log.Count);
        }
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(copy.World));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhoeverLeavesTheSimulationLeavesItsZones(bool zoneGoesToo)
    {
        var sim = Set(populate: true);
        var sc = sim.Scenario;
        sc.Triggers.Add(new Trigger("empty", TriggerSource.Leave("hall"), TriggerAction.SetFlag("empty")) { If = sc.Condition("count(hall) == 0") });
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(6, 1, 6));
        sim.Step();
        Assert.True(sc.HasTag(a, "seen"));
        sim.TakeOut(b);
        sim.Step();
        Assert.Equal(0, sc.State.Counter("out")); // still lying there
        sim.Despawn(a);
        Assert.False(sc.HasTag(a, "seen"));
        Assert.False(sc.State.Tag(a, "late"));
        if (zoneGoesToo) sim.Zone("hall", new(4, 1, 4), new(9, 1, 9));

        var copy = Load(ScenarioKit.Saved(sim.World));
        var copied = copy.Scenario;
        copied.Triggers.Add(new Trigger("empty", TriggerSource.Leave("hall"), TriggerAction.SetFlag("empty")) { If = copied.Condition("count(hall) == 0") });
        foreach (var s in new[] { sim, copy })
        {
            s.Step();
            Assert.Equal((1, false), (s.Scenario.State.Counter("out"), s.Scenario.State.Flag("empty")));
            s.Despawn(s.AgentById(b.Id)!);
            s.Step();
            Assert.Equal((2, true), (s.Scenario.State.Counter("out"), s.Scenario.State.Flag("empty")));
            s.Step();
            Assert.Equal((2, 2), (s.Scenario.State.Counter("in"), s.Scenario.State.Counter("out")));
        }
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(copy.World));
    }

    /// <summary>
    /// The block of a simulation that has just stepped, as version 1 or 2 laid it out. For one
    /// in which nobody has left and no event waits.
    /// </summary>
    internal static byte[] Older(Simulation sim, byte[] now, int version)
    {
        byte[] Seen(bool byId)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(sim.Agents.Count);
            foreach (var a in sim.Agents)
            {
                if (byId) w.Write(a.Id); else w.Write(true);
                w.Write(a.Cell.X); w.Write(a.Cell.Y); w.Write(a.Cell.Z);
            }
            return ms.ToArray();
        }
        byte[] seen = Seen(byId: true);
        int at = now.AsSpan().IndexOf(seen);
        Assert.True(at > 0);
        byte[] old = [.. now[..at], .. Seen(byId: false), .. now[(at + seen.Length)..]];
        // Version 4 ends with what the stages follow when next looked at (-1: no event); the older ones do not have it.
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, old[^4..]);
        old = old[..^4];
        // Before that, three counts of 0: zones that are gone (not in version 1), waiting events, allowances.
        Assert.Equal(new byte[12], old[^12..]);
        return version == 1 ? old[..^4] : old;
    }

    /// <summary>Versions 1 and 2 of the block had an entry for every id, with a mark for those not seen yet.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASaveFromBeforeAgentsCouldLeaveStillLoads(int version)
    {
        var sim = Set(populate: true);
        var cells = new Int3[] { new(6, 1, 6), new(15, 1, 6), new(1, 1, 1) };
        foreach (var cell in cells) sim.Spawn("x", cell);
        sim.Step();
        byte[] want = ScenarioKit.Saved(sim.World);

        var blocks = sim.World.CollectState();
        int at = blocks.FindIndex(b => b.Key == Scenario.StateKey);
        byte[] now = blocks[at].Bytes;
        blocks[at] = (Scenario.StateKey, version, Older(sim, now, version));

        var again = Load(want);
        for (int i = 0; i < 5; i++) again.Step();
        var prepared = again.World.PrepareState(blocks);
        var errors = new List<Exception>();
        again.World.BeginCommitState(blocks, prepared);
        again.World.RaiseReloaded(errors);
        again.World.FinishCommitState(errors);
        Assert.Empty(errors);
        Assert.Equal(now, again.World.CollectState().Find(b => b.Key == Scenario.StateKey).Bytes);
    }
}
