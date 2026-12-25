using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary><see cref="Simulation.AtSavePoint"/>: when it comes, and that a game saved there goes on exactly.</summary>
public class SavePointTests
{
    // ---- when it comes ----

    private static Simulation Small(out List<string> log)
    {
        var sim = new Simulation(MoverTestWorld.Floor());
        var said = log = new List<string>();
        sim.AddSystem("first", StepPhase.BeforeAgents, 0, _ => said.Add($"begin {sim.Tick}"));
        sim.AddSystem("last", StepPhase.AfterAgents, 0, _ => said.Add($"end {sim.Tick}"));
        return sim;
    }

    [Fact]
    public void ItComesAfterItsOwnStepInTheOrderAskedAndAtOnceWhereNothingIsUnderWay()
    {
        var sim = Small(out var log);
        sim.AtSavePoint(() => log.Add("now"));
        Assert.Equal(new[] { "now" }, log);
        log.Clear();
        sim.AddSystem("asks", StepPhase.BeforeAgents, 1, _ =>
        {
            int t = (int)sim.Tick;
            if (t == 1) foreach (string who in new[] { "a", "b" }) sim.AtSavePoint(() => { log.Add(who); if (who == "a") sim.AtSavePoint(() => log.Add("a too")); });
            if (t == 2) sim.AtSavePoint(() => log.Add("c"));
        });
        for (int i = 0; i < 3; i++) sim.Step(); // one frame at three times the speed
        Assert.Equal(new[] { "begin 1", "end 1", "a", "b", "a too", "begin 2", "end 2", "c", "begin 3", "end 3" }, log);
    }

    [Fact]
    public void WhatThrowsComesOutOfStepAndTheOthersHaveTheirTurn()
    {
        var sim = Small(out var log);
        bool ask = true, fail = false;
        sim.AddSystem("asks", StepPhase.BeforeAgents, 1, _ =>
        {
            if (!ask) return;
            ask = false;
            sim.AtSavePoint(() => throw new InvalidDataException("no room on the disk"));
            sim.AtSavePoint(() => log.Add("other"));
            if (fail) throw new InvalidOperationException("the system's own");
        });
        Assert.Throws<InvalidDataException>(sim.Step);
        Assert.Equal(new[] { "begin 1", "end 1", "other" }, log);
        sim.Step();
        Assert.Equal("end 2", log[^1]); // and that was that

        // A step that fails is over as well.
        (ask, fail) = (true, true);
        var both = Assert.Throws<AggregateException>(sim.Step);
        Assert.Equal(new[] { typeof(InvalidOperationException), typeof(InvalidDataException) }, both.InnerExceptions.Select(e => e.GetType()));
        Assert.Equal("other", log[^1]);
        Assert.Throws<InvalidDataException>(() => sim.AtSavePoint(() => throw new InvalidDataException()));
    }

    [Fact]
    public void AskingAgainAndAgainComesToAnEnd()
    {
        var sim = Small(out _);
        int times = 0;
        void Again() { times++; sim.AtSavePoint(Again); }
        bool ask = true;
        sim.AddSystem("asks", StepPhase.BeforeAgents, 1, _ => { if (ask) sim.AtSavePoint(Again); ask = false; });
        Assert.Throws<InvalidOperationException>(sim.Step);
        Assert.Equal(1 + Simulation.MaxChainedSavePoints, times);
        sim.Step();
        Assert.Equal(1 + Simulation.MaxChainedSavePoints, times);

        // However many there are of those asked for in the step itself.
        times = 0;
        sim.AddSystem("many", StepPhase.BeforeAgents, 2, _ => { for (int i = 0; i < 500; i++) sim.AtSavePoint(() => times++); });
        sim.Step();
        Assert.Equal(500, times);
    }

    [Fact]
    public void AFileMayBeLoadedThereAndWhatTheGameBeforeAskedForIsVoid()
    {
        var sim = Small(out var log);
        byte[] file = LoadFixTests.Saved(sim.World);
        for (int i = 0; i < 5; i++) sim.Step();
        bool ask = true;
        sim.AddSystem("asks", StepPhase.BeforeAgents, 1, _ =>
        {
            if (!ask) return;
            ask = false;
            sim.AtSavePoint(() =>
            {
                LoadFixTests.Load(sim.World, file);
                sim.AtSavePoint(() => log.Add($"of the new game, at {sim.Tick}"));
            });
            sim.AtSavePoint(() => log.Add("of the old game"));
        });
        sim.Step();
        Assert.Equal("of the new game, at 0", log[^1]);
        Assert.DoesNotContain("of the old game", log);
        sim.Step();
        Assert.Equal("end 1", log[^1]);

        // Asked for in the step in which a handler loads: that game is gone too.
        sim.AddSystem("loads", StepPhase.BeforeAgents, 2, _ => { if (sim.Tick == 2) { sim.AtSavePoint(() => log.Add("gone")); LoadFixTests.Load(sim.World, file); sim.AtSavePoint(() => log.Add("there")); } });
        sim.Step();
        Assert.Contains("there", log);
        Assert.DoesNotContain("gone", log);
    }

    [Fact]
    public void WhoHearsThatAFileWasLoadedMayAskAsWell()
    {
        var sim = Small(out var log);
        byte[] file = LoadFixTests.Saved(sim.World);
        sim.World.Loaded += () => sim.AtSavePoint(() => log.Add("loaded"));
        LoadFixTests.Load(sim.World, file);
        sim.Step();
        Assert.Equal(new[] { "loaded", "begin 1", "end 1" }, log);
    }

    [Fact]
    public void ItCostsNothingUnusedAndIsInNoSave()
    {
        var sim = new Simulation(MoverTestWorld.Floor());
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 60; i++) sim.Step(); }));

        byte[] with = Array.Empty<byte>(), without = Array.Empty<byte>();
        int done = 0;
        bool ask = true;
        sim.AddSystem("asks", StepPhase.BeforeAgents, 0, _ =>
        {
            if (!ask) return;
            ask = false;
            without = LoadFixTests.Saved(sim.World);
            sim.AtSavePoint(() => done++);
            with = LoadFixTests.Saved(sim.World);
        });
        sim.Step();
        Assert.Equal(1, done);
        Assert.Equal(without, with);
    }

    [Fact]
    public void ItMayNotStep()
    {
        var sim = Small(out _);
        sim.AtSavePoint(() => Assert.Throws<InvalidOperationException>(sim.Step));
        sim.Step();
        Assert.Equal(1, sim.Tick);
    }

    [Fact]
    public void WhatTheGameDoesBetweenTwoStepsIsNotCutInHalfEither()
    {
        var sim = Small(out var log);
        // A change of the world the game makes itself: told while it is being made, so the next step begins with it.
        int left = 3;
        sim.World.Changed += c => { if (left-- > 0) sim.AtSavePoint(() => log.Add($"{c} at {sim.Tick}")); };
        sim.World.SetSolidBox(new(3, 1, 3), new(5, 1, 3), sim.World.Materials.Id("stone"));
        Assert.Empty(log);
        sim.Step();
        Assert.Equal(3, log.IndexOf("begin 1"));
        Assert.Equal($"{new Int3(3, 1, 3)} at 0", log[0]);

        // A turn it ends: when the turns have gone on.
        log.Clear();
        foreach (string name in new[] { "a", "b" }) sim.Spawn(name, new(name[0] - 'a' + 8, 1, 8));
        sim.EnterTurnMode();
        sim.TurnStarted += a => { log.Add($"turn of {a.Name}"); sim.AtSavePoint(() => log.Add($"saved in the turn of {sim.ActiveAgent!.Name}")); };
        sim.EndTurn();
        Assert.Equal(new[] { "turn of b", "saved in the turn of b" }, log);
        // One a handler ends in a step: after the step.
        log.Clear();
        bool end = true;
        sim.AddSystem("ends", StepPhase.BeforeAgents, 1, _ => { if (end) sim.EndTurn(); end = false; });
        sim.Step();
        Assert.Equal("saved in the turn of a", log[^1]);
        Assert.True(log.FindIndex(l => l.StartsWith("end")) < log.Count - 1);
    }

    // ---- that a game goes on exactly from there ----

    private const int Size = 26;

    private static NpcArchetype Guard => new()
    {
        Name = "guard", ShoutLoudness = 14, ThinkInterval = 4, Senses = new SenseConfig { ViewRange = 9, FovRadians = 3 },
        Behaviours = new Behaviour[] { new Wander(), new Investigate(), new Pursue() },
    };

    /// <summary>Guards and thieves, a lift, an upper floor that breaks, and wood that is set alight.</summary>
    private static Simulation Evening(int seed, bool full)
    {
        var w = MoverTestWorld.FloorOfFireAndIce(full ? Size : 1);
        w.AmbientTemperature = 10;
        var sim = new Simulation(w) { Falls = { Enabled = true } };
        var npcs = sim.EnableNpcs((ulong)seed + 1);
        npcs.Register(Guard);
        sim.Hazards.Define("person", new HazardLimits { HotC = 50, ColdC = -20 });
        sim.Hazards.Everyone = "person";
        _ = sim.Fire;
        if (!full) return sim;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(8, 5, 0), new(14, 5, 10), stone);
        MoverTestWorld.AddLift(sim, 6);
        sim.Factions.Define("guards");
        sim.Factions.Set(1, 0, Relation.Hostile);
        var r = new Random(seed);
        for (int i = 0; i < 6; i++)
        {
            var a = sim.Spawn("n" + i, new(r.Next(Size), 1, 12 + r.Next(Size - 12)));
            a.Team = i < 3 ? 1 : 0;
            if (i < 3) npcs.Add(a, npcs.ArchetypeNamed("guard")!);
        }
        return sim;
    }

    /// <summary>What the player and the game do before a step. Ending a turn comes last: a game may be saved there.</summary>
    private static void Act(Simulation sim, int seed, int t)
    {
        var r = new Random(seed * 100_000 + t);
        var w = sim.World;
        if (t % 150 == 20) sim.Movers.GoTo(sim.Movers.All.First(), t / 150 % 2 == 0 ? "up" : "down");
        var climber = sim.Agents[5];
        if (t % 200 == 40)
        {
            var spot = new Int3(9 + r.Next(5), 6, 1 + r.Next(8));
            w.SetSolid(spot + new Int3(0, -1, 0), w.Materials.Id("stone"));
            sim.Teleport(climber, spot);
        }
        if (t % 200 == 60 && climber.Cell.Y == 6) w.SetSolid(climber.Cell + new Int3(0, -1, 0), MaterialTable.Air);
        if (t % 250 == 90)
        {
            var log = sim.Agents[3].Cell + new Int3(1, 0, 0);
            if (log.Y == 1 && log.X < Size && w.IsEmpty(log) && !sim.Agents.Any(a => a.Cell == log)) w.SetSolid(log, w.Materials.Id("wood"));
            sim.Fire.Ignite(FireTarget.Block(log));
        }
        foreach (var a in sim.Agents.ToArray())
        {
            if (a.Team != 0 || a.Moving || a.Cell.Y != 1 || sim.Mode == TimeMode.TurnBased && (sim.ActiveAgent != a || r.Next(3) == 0)) continue;
            sim.OrderMove(a, new(r.Next(Size), 1, r.Next(Size)));
        }
        if (sim.Mode == TimeMode.TurnBased && sim.ActiveAgent is { Team: 0, Moving: false } idle && !sim.Falls.IsFalling(idle)) sim.EndTurn();
    }

    private static void Listen(Simulation sim, Action<string, string> on)
    {
        var npcs = sim.Npcs!;
        npcs.TargetSpotted += (a, b) => on("spotted", $"{a.Id} {b.Id}");
        npcs.Caught += (a, b) => on("caught", $"{a.Id} {b.Id}");
        sim.Hazards.Exposed += e => { if (e.Kind == HazardKind.Fire && e.Phase == HazardPhase.Began) on("burnt", $"{e.Agent.Id}"); };
        sim.Falls.Started += f => on("falls", $"{f.Agent?.Id}");
        sim.Falls.Landed += f => on("landed", $"{f.Agent?.Id} {f.Millimetres}");
        sim.Movers.Arrived += (_, stop) => on("arrived", stop);
        sim.TurnStarted += a => on("turn", $"{a.Id}");
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AGameThatSavesWhenSomethingHappensGoesOnExactly(bool turns)
    {
        const int Long = 900, Apart = 30;
        var seen = new SortedDictionary<string, int>();
        for (int seed = 0; seed < 5; seed++)
        {
            // The whole evening once: what is told, and the world every so often.
            var sim = Evening(seed, full: true);
            var log = new List<string>();
            var saves = new List<(string Why, byte[] File, int Next, bool Acted, int Logged)>();
            var marks = new Dictionary<int, (byte[] File, int Logged)>();
            var of = new Dictionary<string, int>();
            int t = 0;
            Listen(sim, (what, who) =>
            {
                log.Add($"{what} {who}");
                if (t < Long - 2 * Apart && (of[what] = of.GetValueOrDefault(what) + 1) % (what == "turn" ? 9 : 2) == 1 && of[what] < 60)
                    sim.AtSavePoint(() => saves.Add((what, LoadFixTests.Saved(sim.World), (int)sim.Tick, sim.Tick == t, log.Count)));
            });
            if (turns) sim.EnterTurnMode();
            for (; t < Long; t++)
            {
                if (t % Apart == 0) marks[t] = (LoadFixTests.Saved(sim.World), log.Count);
                Act(sim, seed, t);
                sim.Step();
            }

            foreach (var (why, file, next, acted, logged) in saves)
            {
                var q = Evening(seed, full: false);
                LoadFixTests.Load(q.World, file);
                var rest = new List<string>();
                Listen(q, (what, who) => rest.Add($"{what} {who}"));
                int until = (next / Apart + 2) * Apart;
                if (!marks.ContainsKey(until)) continue;
                for (int i = next; i < until; i++)
                {
                    if (i > next || !acted) Act(q, seed, i); // before a step is after acting
                    q.Step();
                }
                Assert.True(log.Skip(logged).Take(marks[until].Logged - logged).SequenceEqual(rest), $"{seed}, saved when {why} before {next}: {string.Join(", ", log.Skip(logged).Take(rest.Count + 3))} | {string.Join(", ", rest)}");
                Assert.True(marks[until].File.AsSpan().SequenceEqual(LoadFixTests.Saved(q.World)), $"{seed}, saved when {why} before {next}: another world at {until}");
                seen[why] = seen.GetValueOrDefault(why) + 1;
            }
        }
        string all = string.Join(", ", seen);
        foreach (string why in new[] { "spotted", "caught", "burnt", "falls", "landed", "arrived" }.Concat(turns ? new[] { "turn" } : Array.Empty<string>()))
            Assert.True(seen.ContainsKey(why), $"never saved when {why}: {all}");
    }
}
