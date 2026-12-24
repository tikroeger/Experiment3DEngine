using System.Reflection;
using Sim;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>
/// The scenario's save block: N steps, save, load, M steps is N + M steps, byte for byte,
/// in real time and in turn-based mode; a damaged block changes nothing; a save that does
/// not match the rules is reported, never thrown inside a step.
/// </summary>
public class ScenarioSaveTests
{
    private const string Rules = """
    {
      "clock": { "rate": 48, "day": 1, "time": "06:00" },
      "flags": { "hot": false },
      "counters": { "laps": 0, "hits": 0, "beats": 0, "snowed": 0, "dings": 0, "turns": 0 },
      "texts": { "last": "" },
      "probes": [ { "name": "yard_clear", "zone": "yard", "test": "fill_below", "material": "snow", "limit": 12 } ],
      "timers": [
        { "name": "beat", "after": "0.7s", "every": "0.7s", "start": true },
        { "name": "bell", "at": "06:02", "every": "00:03", "until": "06:40" },
        { "name": "fuse", "after": "4s" }
      ],
      "stages": [ { "name": "early", "advanceWhen": "laps >= 3" }, { "name": "late", "advanceWhen": "hits >= 1000" } ],
      "objectives": [
        { "name": "keep_clear", "probe": "yard_clear", "required": false },
        { "name": "walk", "counter": "laps", "target": 5, "stage": "early" },
        { "name": "more", "stage": "late", "target": 3 }
      ],
      "triggers": [
        { "name": "trap", "on": { "enter": "strip" }, "cooldown": "3s",
          "do": [ { "add": "hits" }, { "start": "fuse" }, { "tag": "stung" }, { "set": "last", "to": "trap" } ] },
        { "name": "fuse", "on": { "timer": "fuse" }, "do": [ { "set": "hot", "to": true }, { "raise": "bang" } ] },
        { "name": "cool", "on": { "leave": "strip" }, "if": "hot", "do": [ { "set": "hot", "to": false }, { "untag": "stung" } ] },
        { "name": "beat", "on": { "timer": "beat" }, "if": "count(yard) > 0", "do": [ { "add": "beats" } ] },
        { "name": "snow", "on": { "probe": "yard_clear" }, "do": [ { "add": "snowed" } ] },
        { "name": "bell", "on": { "timer": "bell" }, "max": 4, "do": [ { "add": "dings" }, { "progress": "more" } ] },
        { "name": "turn", "on": { "turn": "start" }, "do": [ { "add": "turns" } ] }
      ]
    }
    """;

    private static readonly Int3[] Route = [new(26, 1, 4), new(26, 1, 26), new(2, 1, 26), new(2, 1, 4)];

    /// <summary>What a game sets up every time: level data (zones), settings and rules. The world's content and the agents only in a new game.</summary>
    private static Simulation Build(bool populate, bool rules = true)
    {
        var sim = ScenarioKit.Flat(populate);
        sim.Materials.Bounds = (0, 0, ScenarioKit.Size - 1, ScenarioKit.Size - 1);
        sim.Snowfall = 2;
        sim.Zone("strip", new(8, 1, 0), new(10, 1, 31));
        sim.Zone("yard", new(14, 1, 2), new(22, 1, 12));
        if (rules) sim.Scenario.LoadJson(Rules);
        if (populate)
        {
            var walker = sim.Spawn("walker", new(2, 1, 4));
            sim.Spawn("other", new(4, 1, 20)).Initiative = -1;
            sim.Scenario.State.Tag(walker, "walker");
        }
        return sim;
    }

    /// <summary>Stands in for the entities save: agents are not in the world file yet.</summary>
    private static void RestoreAgents(Simulation from, Simulation to)
    {
        foreach (var a in from.Agents)
        {
            var b = to.Spawn(a.Name, a.Cell);
            b.Cell = a.Cell; b.X = a.X; b.Y = a.Y; b.Z = a.Z; b.Facing = a.Facing;
            b.Goal = a.Goal;
            b.Path = a.Path == null ? null : new List<Int3>(a.Path);
            b.Next = a.Next;
            b.Initiative = a.Initiative; b.ActionPoints = a.ActionPoints; b.FreeMove = a.FreeMove;
            b.StepCosts = a.StepCosts == null ? null : new List<int>(a.StepCosts);
        }
    }

    /// <summary>Stands in for the simulation saving its time mode, which it does not do yet: the turn order is put back by hand.</summary>
    private static void RestoreTurns(Simulation from, Simulation to)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var t = typeof(Simulation);
        t.GetProperty("Mode", flags)!.SetValue(to, from.Mode);
        t.GetProperty("Round", flags)!.SetValue(to, from.Round);
        var order = (List<Agent>)t.GetField("_order", flags)!.GetValue(to)!;
        order.Clear();
        order.AddRange(from.TurnOrder.Select(a => to.Agents[a.Id]));
        t.GetField("_turnIndex", flags)!.SetValue(to, t.GetField("_turnIndex", flags)!.GetValue(from));
    }

    /// <summary>The player, as a function of saved state only, so that a resumed game is played the same way.</summary>
    private static void Play(Simulation sim, bool turns)
    {
        var sc = sim.Scenario;
        if (!turns)
        {
            var walker = sim.Agents[0];
            if (!walker.Moving) sim.OrderMove(walker, Route[sc.State.Add("laps", 1) % Route.Length]);
            var other = sim.Agents[1];
            if (!other.Moving && sim.Tick % 240 == 0) sim.OrderMove(other, new(sim.Tick % 480 == 0 ? 20 : 4, 1, 20));
        }
        else if (sim.Tick % 3 == 0 && sim.ActiveAgent is { } active && !sim.ActionInProgress)
        {
            // Two frames in three the player only thinks.
            var goal = Route[(sc.State.Counter("laps") + active.Id) % Route.Length];
            if (active.Cell == goal || active.ActionPoints < 3 || !sim.OrderMove(active, goal) || !active.Moving)
            {
                if (active.Cell == goal) sc.State.Add("laps", 1);
                sim.EndTurn();
            }
        }
        sim.Step();
    }

    private static void Run(Simulation sim, bool turns, int ticks)
    {
        for (int i = 0; i < ticks; i++) Play(sim, turns);
    }

    private static Simulation Resume(Simulation saved, bool turns, bool rulesBeforeLoad = true)
    {
        byte[] file = ScenarioKit.Saved(saved.World);
        var resumed = Build(populate: false, rules: rulesBeforeLoad);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(file));
        if (!rulesBeforeLoad) resumed.Scenario.LoadJson(Rules);
        RestoreAgents(saved, resumed);
        if (turns) RestoreTurns(saved, resumed);
        Assert.Equal(file, ScenarioKit.Saved(resumed.World)); // loading and saving again changes nothing
        return resumed;
    }

    [Theory]
    [InlineData(false, 0, 50)]
    [InlineData(false, 1, 1)]
    [InlineData(false, 137, 600)]
    [InlineData(false, 400, 900)]
    [InlineData(false, 1500, 1500)]
    [InlineData(true, 1, 300)]
    [InlineData(true, 200, 900)]
    [InlineData(true, 777, 1200)]
    [InlineData(true, 2000, 2500)]
    public void ASaveContinuesExactly(bool turns, int before, int after)
    {
        var straight = Build(populate: true);
        if (turns) straight.EnterTurnMode();
        var log = straight.Scenario.Log();
        Run(straight, turns, before);
        int mark = log.Count;
        var first = Build(populate: true);
        if (turns) first.EnterTurnMode();
        Run(first, turns, before);

        var resumed = Resume(first, turns);
        var resumedLog = resumed.Scenario.Log();
        Run(straight, turns, after);
        Run(resumed, turns, after);

        Assert.Empty(resumed.Scenario.LoadMismatches);
        Assert.Equal(log.Skip(mark), resumedLog);
        Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(resumed.World));
        Assert.Equal(straight.Scenario.ToJson(), resumed.Scenario.ToJson());
        if (after >= 600) Assert.True(resumedLog.Count > 5, "nothing happened after the load");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedInTheMiddleOfACooldownAndOfTimersItContinuesExactly(bool turns)
    {
        var straight = Build(populate: true);
        if (turns) straight.EnterTurnMode();
        var sc = straight.Scenario;
        // Play until the trap is cooling down, its fuse is burning, the repeating beat and the scheduled bell are under way.
        int played = 0;
        bool Midway() => sc.Clock.Ticks < sc.Triggers["trap"].ReadyAt && sc.Triggers["trap"].Fired > 0
            && sc.Timers.IsRunning("fuse") && sc.Timers.Left("fuse") is > 10 and < 230 && sc.Timers["beat"].Fired > 2
            && sc.Timers["bell"].Fired > 0 && sc.Timers.IsRunning("bell") && sc.Timers.Left("beat") is > 3 and < 40;
        while (!Midway())
        {
            Play(straight, turns);
            Assert.True(++played < 60_000, "never got into the middle of everything");
        }
        var first = Build(populate: true);
        if (turns) first.EnterTurnMode();
        Run(first, turns, played);
        Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(first.World));

        var resumed = Resume(first, turns);
        var log = straight.Scenario.Log();
        var resumedLog = resumed.Scenario.Log();
        Assert.Equal(sc.Triggers["trap"].ReadyAt, resumed.Scenario.Triggers["trap"].ReadyAt);
        Assert.Equal(sc.Timers.Left("fuse"), resumed.Scenario.Timers.Left("fuse"));
        Run(straight, turns, 3000);
        Run(resumed, turns, 3000);
        Assert.Contains(log, l => l.Contains("Game bang"));
        Assert.True(sc.Triggers["trap"].Fired > 1);
        Assert.Equal(log, resumedLog);
        Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(resumed.World));
    }

    [Fact]
    public void RulesMayBeSetUpAfterTheLoadInsteadOfBefore()
    {
        var straight = Build(populate: true);
        var first = Build(populate: true);
        Run(straight, false, 900);
        Run(first, false, 900);
        var resumed = Resume(first, false, rulesBeforeLoad: false);
        Assert.True(resumed.Scenario.LoadPending);
        Run(straight, false, 900);
        Run(resumed, false, 900);
        Assert.False(resumed.Scenario.LoadPending);
        Assert.Empty(resumed.Scenario.LoadMismatches);
        Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(resumed.World));
    }

    [Fact]
    public void LoadingPutsStateInPlaceWithoutRaisingEvents()
    {
        var first = Build(populate: true);
        Run(first, false, 1200);
        var a = first.Scenario;
        Assert.True(a.State.Counter("hits") > 0 && a.Objectives.StageIndex == 1);

        var resumed = Build(populate: false);
        var b = resumed.Scenario;
        var log = b.Log();
        int loaded = 0, changes = 0;
        b.Loaded += () => loaded++;
        b.State.CounterChanged += (_, _, _) => changes++;
        b.Objectives.Changed += (_, _, _) => changes++;
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(ScenarioKit.Saved(first.World)));
        Assert.Equal((1, 0), (loaded, changes));
        Assert.Empty(log);

        // Everything a UI reads is right at once, before any step.
        Assert.Equal(a.Clock.Ticks, b.Clock.Ticks);
        Assert.Equal(a.Clock.TimeText, b.Clock.TimeText);
        Assert.Equal(a.State.Counters, b.State.Counters);
        Assert.Equal(a.State.Flags, b.State.Flags);
        Assert.Equal(a.State.Text("last"), b.State.Text("last"));
        Assert.Equal(a.Objectives.CurrentStage!.Name, b.Objectives.CurrentStage!.Name);
        foreach (var o in a.Objectives.All) Assert.Equal((o.State, o.Progress), (b.Objectives[o.Name].State, b.Objectives[o.Name].Progress));
        foreach (var t in a.Triggers.All) Assert.Equal((t.Enabled, t.Fired, t.ReadyAt), (b.Triggers[t.Name].Enabled, b.Triggers[t.Name].Fired, b.Triggers[t.Name].ReadyAt));
        foreach (var t in a.Timers.All) Assert.Equal((t.Running, t.Due, t.Fired), (b.Timers[t.Name].Running, b.Timers[t.Name].Due, b.Timers[t.Name].Fired));
        Assert.Equal(1, b.State.CountTagged("walker") + (resumed.Agents.Count == 0 ? 1 : 0));
    }

    [Fact]
    public void ASaveThatDoesNotMatchTheRulesIsReportedAndPlayGoesOn()
    {
        var first = Build(populate: true);
        Run(first, false, 1200);
        byte[] file = ScenarioKit.Saved(first.World);

        // A later version of the game: a trigger and an objective are gone, others are new, a stage was renamed.
        var resumed = Build(populate: false, rules: false);
        var sc = resumed.Scenario;
        sc.LoadJson("""
        {
          "counters": { "laps": 0, "hits": 0, "fresh": 7 },
          "texts": { "hot": "now a text" },
          "timers": [ { "name": "beat", "after": "0.7s", "every": "0.7s", "start": true }, { "name": "new_timer", "after": "9s", "start": true } ],
          "stages": [ { "name": "early", "advanceWhen": "laps >= 3" }, { "name": "later" } ],
          "objectives": [ { "name": "walk", "counter": "laps", "target": 5, "stage": "early" }, { "name": "new_goal" } ],
          "triggers": [
            { "name": "trap", "on": { "enter": "strip" }, "cooldown": "3s", "do": [ { "add": "hits" } ] },
            { "name": "new_rule", "on": { "event": "x" }, "do": [ { "add": "fresh" } ] }
          ]
        }
        """);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(file));
        RestoreAgents(first, resumed);
        Assert.True(sc.LoadPending);
        Run(resumed, false, 600); // never throws inside a step
        Assert.False(sc.LoadPending);

        string[] expected =
        [
            "state 'hot' is a text here but a flag in the save; kept at its starting value",
            "state 'fresh' is not in the save; set to its starting value",
            "timer 'new_timer' is not in the save; stopped",
            "trigger 'new_rule' is not in the save; it starts fresh",
            "objective 'new_goal' is not in the save; it starts fresh",
            "stage 'late' of the save is not defined; continuing at stage 1",
            "trigger 'beat' of the save is not defined; its state is dropped",
            "trigger 'bell' of the save is not defined; its state is dropped",
            "trigger 'cool' of the save is not defined; its state is dropped",
            "trigger 'fuse' of the save is not defined; its state is dropped",
            "trigger 'snow' of the save is not defined; its state is dropped",
            "trigger 'turn' of the save is not defined; its state is dropped",
            "objective 'keep_clear' of the save is not defined; its state is dropped",
            "objective 'more' of the save is not defined; its state is dropped",
            "probe 'yard_clear' of the save is not defined; its state is dropped",
        ];
        Assert.Equal(expected.Order(), sc.LoadMismatches.Order());
        // What does match carried over, and saved values nobody declared are kept.
        Assert.Equal(first.Scenario.Triggers["trap"].Fired, sc.Triggers["trap"].Fired - (sc.State.Counter("hits") - first.Scenario.State.Counter("hits")));
        Assert.True(sc.State.Counter("laps") >= first.Scenario.State.Counter("laps"));
        Assert.Equal(first.Scenario.State.Counter("dings"), sc.State.Counter("dings"));
        Assert.Equal("now a text", sc.State.Text("hot"));
        Assert.Equal(7, sc.State.Counter("fresh"));
        Assert.NotNull(sc.Timers.Find("bell")); // timers are saved whole
    }

    [Fact]
    public void ASaveMadeBeforeAnyStepOrWithoutAnyRulesLoads()
    {
        var empty = ScenarioKit.Flat();
        _ = empty.Scenario;
        var into = ScenarioKit.Flat(populate: false);
        _ = into.Scenario;
        WorldSerializer.LoadInto(into.World, new MemoryStream(ScenarioKit.Saved(empty.World)));
        into.Run(1);
        Assert.Empty(into.Scenario.LoadMismatches);

        var fresh = Build(populate: true);
        var resumed = Resume(fresh, false);
        Assert.Equal(-1, resumed.Scenario.Objectives.StageIndex);
        Run(fresh, false, 300);
        Run(resumed, false, 300);
        Assert.Equal(ScenarioKit.Saved(fresh.World), ScenarioKit.Saved(resumed.World));
    }

    // ---- a bad block changes nothing ----

    private static byte[] FileWithBlock(Simulation donor, int version, byte[] block)
    {
        var blocks = donor.World.CollectState().Where(b => b.Key != Scenario.StateKey).Append((Scenario.StateKey, version, block))
            .OrderBy(b => b.Item1, StringComparer.Ordinal).ToArray();
        return OldFormats.Write(donor.World, 5, blocks);
    }

    private static byte[] Block(Simulation sim) => sim.World.CollectState().Single(b => b.Key == Scenario.StateKey).Bytes;

    private static (Simulation Donor, Simulation Target, byte[] Before, List<string> Log) BadBlockScene()
    {
        var donor = Build(populate: true);
        Run(donor, false, 1300);
        var target = Build(populate: true);
        Run(target, false, 500);
        return (donor, target, ScenarioKit.Saved(target.World), target.Scenario.Log());
    }

    private static void AssertUntouched(Simulation target, byte[] before, List<string> log)
    {
        Assert.Equal(before, ScenarioKit.Saved(target.World));
        Assert.Empty(log);
        Assert.False(target.Scenario.LoadPending);
        Assert.Empty(target.Scenario.LoadMismatches);
    }

    public static IEnumerable<object[]> BadBlocks() => new[]
    {
        "empty", "cut in half", "one byte short", "three bytes too long", "newer version", "version zero",
        "clock rate over zero", "negative time", "a yes-or-no byte of 7", "outcome 9", "stage before the first with a name",
        "impossible count of values", "negative count of values", "a value of an unknown kind", "a name of no length",
    }.Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(BadBlocks))]
    public void ADamagedBlockFailsTheLoadAndLeavesEverythingAsItWas(string damage)
    {
        var (donor, target, before, log) = BadBlockScene();
        byte[] good = Block(donor);
        byte[] bad = (byte[])good.Clone();
        int version = 1;
        // Layout: ticks 0, clock ticks 8, remainder 16, rate 24 and 28, day length 32, paused 40, outcome 41,
        // reason (one length byte, empty) 42, overflows 43, stage index 51, stage name from 55.
        int stageNameLength = good[55];
        int valuesAt = 55 + 1 + stageNameLength + 1;
        switch (damage)
        {
            case "empty": bad = []; break;
            case "cut in half": bad = good[..(good.Length / 2)]; break;
            case "one byte short": bad = good[..^1]; break;
            case "three bytes too long": bad = [.. good, 1, 2, 3]; break;
            case "newer version": version = 2; break;
            case "version zero": version = 0; break;
            case "clock rate over zero": BitConverter.GetBytes(0).CopyTo(bad, 28); break;
            case "negative time": BitConverter.GetBytes(-5L).CopyTo(bad, 0); break;
            case "a yes-or-no byte of 7": bad[40] = 7; break;
            case "outcome 9": bad[41] = 9; break;
            case "stage before the first with a name": BitConverter.GetBytes(-1).CopyTo(bad, 51); break;
            case "impossible count of values": BitConverter.GetBytes(int.MaxValue / 2).CopyTo(bad, valuesAt); break;
            case "negative count of values": BitConverter.GetBytes(-1).CopyTo(bad, valuesAt); break;
            case "a value of an unknown kind": bad[valuesAt + 4 + 1 + bad[valuesAt + 4]] = 3; break;
            case "a name of no length": bad = [.. good[..(valuesAt + 4)], 0, .. good[(valuesAt + 5 + good[valuesAt + 4])..]]; break;
            default: throw new ArgumentException(damage);
        }
        Assert.True(stageNameLength > 0 && BitConverter.ToInt32(good, valuesAt) == 8, "the block is not laid out as this test assumes");

        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(target.World, new MemoryStream(FileWithBlock(donor, version, bad))));
        AssertUntouched(target, before, log);

        // The same file with the block intact loads, so it was the block that failed it.
        WorldSerializer.LoadInto(target.World, new MemoryStream(FileWithBlock(donor, 1, good)));
        Assert.Equal(donor.Scenario.Clock.Ticks, target.Scenario.Clock.Ticks);
    }

    [Fact]
    public void NoSingleDamagedByteCanDoMoreThanFailTheLoad()
    {
        var (donor, target, before, log) = BadBlockScene();
        byte[] good = Block(donor);
        int rejected = 0, accepted = 0;
        foreach (byte value in new byte[] { 0xFF, 0x00, 0x80 })
        {
            for (int at = 0; at < good.Length; at++)
            {
                if (good[at] == value) continue;
                byte[] bad = (byte[])good.Clone();
                bad[at] = value;
                try
                {
                    WorldSerializer.LoadInto(target.World, new MemoryStream(FileWithBlock(donor, 1, bad)));
                }
                catch (InvalidDataException)
                {
                    rejected++;
                    AssertUntouched(target, before, log);
                    continue;
                }
                // A different but well-formed block: it must play on without failing, and a good save must still load.
                accepted++;
                RestoreMissingAgents(donor, target);
                for (int i = 0; i < 20; i++) target.Step();
                WorldSerializer.LoadInto(target.World, new MemoryStream(before));
                log.Clear();
                target.Scenario.FinishLoading();
                Assert.Equal(before, ScenarioKit.Saved(target.World));
            }
        }
        Assert.True(rejected > 100 && accepted > 100, $"rejected {rejected}, accepted {accepted}");

        static void RestoreMissingAgents(Simulation from, Simulation to)
        {
            for (int i = to.Agents.Count; i < from.Agents.Count; i++) to.Spawn(from.Agents[i].Name, from.Agents[i].Cell);
        }
    }

    [Fact]
    public void ABlockNobodyHasClaimedYetIsKeptAndHandedOverWhenTheScenarioIsCreated()
    {
        var first = Build(populate: true);
        Run(first, false, 700);
        byte[] file = ScenarioKit.Saved(first.World);

        var later = ScenarioKit.Flat(populate: false); // no scenario yet
        WorldSerializer.LoadInto(later.World, new MemoryStream(file));
        Assert.Equal(first.Scenario.Clock.Ticks, later.Scenario.Clock.Ticks); // created now: takes its block
        Assert.Equal(first.Scenario.State.Counter("hits"), later.Scenario.State.Counter("hits"));
    }
}
