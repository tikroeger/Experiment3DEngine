using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>Timed work a game defines itself, its events and saves, and orders that say why they are refused.</summary>
public class JobTests
{
    /// <summary>Picking a lock with a tool: quicker and cheaper for those with more initiative, which stands in for a skill here.</summary>
    private static void Register(Simulation sim)
    {
        sim.Jobs.Register(new JobDef("pick")
        {
            Seconds = (_, agent, _) => 2.0 / (1 + agent.Initiative),
            ActionPoints = (_, agent, _) => 6 - agent.Initiative,
            Check = (_, _, job, phase) => job.With == null ? Reason.MissingItem
                : phase != JobPhase.Order && !job.Target.Entity!.IsLocked ? Reason.AlreadyDone : Reason.None,
            Complete = (_, _, job) =>
            {
                job.Target.Entity!.Set(StateKeys.Locked, false);
                return JobResult.Finished;
            },
        });
        // Several units on a face, each noted on the wall's own terms.
        sim.Jobs.Register(new JobDef("drill")
        {
            Seconds = (_, _, _) => 0.5,
            ActionPoints = (_, _, _) => 2,
            Complete = (s, _, job) =>
            {
                if (job.UnitsDone < (int)job.Data.AsNumber - 1) return JobResult.Continue;
                s.World.SetFace(job.Target.Face.Cell, job.Target.Face.Axis, 0);
                return JobResult.Finished;
            },
        });
        sim.Jobs.Register(new JobDef("whistle") { Stance = JobStance.Anywhere, Seconds = (_, _, _) => 0.2, Complete = (_, _, _) => JobResult.Finished });
        sim.Jobs.Register(new JobDef("search") { Stance = JobStance.On, Complete = (_, _, _) => JobResult.Failed(new Reason("nothing found")) });
    }

    private static List<string> Log(Simulation sim)
    {
        var log = new List<string>();
        sim.WorkStarted += (a, j) => log.Add($"{a.Name} starts {j.Name}");
        sim.WorkCompleted += (a, j) => { Assert.Null(a.Job); log.Add($"{a.Name} completes {j.Name} x{j.UnitsDone}"); };
        sim.WorkFailed += (a, j, why) => { Assert.NotSame(j, a.Job); log.Add($"{a.Name} fails {j.Name} x{j.UnitsDone}: {why}"); };
        return log;
    }

    private static int RunJob(Simulation sim, Agent agent, int max = 2000)
    {
        int ticks = 0;
        for (; agent.Job != null && ticks < max; ticks++) sim.Step();
        Assert.Null(agent.Job);
        return ticks;
    }

    private static Entity LockedChest(Simulation sim, Int3 cell)
    {
        var chest = sim.Entities.Spawn("chest", cell)!;
        chest.Set(StateKeys.Locked, true);
        return chest;
    }

    [Fact]
    public void DurationAndPriceDependOnWhoDoesIt()
    {
        var sim = NewSim(Floor());
        Register(sim);
        var log = Log(sim);
        var chest = LockedChest(sim, new(5, 1, 5));
        var ticks = new List<int>();
        foreach (int skill in new[] { 0, 3 })
        {
            var a = sim.Spawn($"s{skill}", new(5, 1, 4));
            a.Initiative = skill;
            var tool = sim.Entities.Create("coin");
            sim.Entities.GiveTo(a, tool);
            chest.Set(StateKeys.Locked, true);
            Assert.True(sim.OrderWork(a, "pick", chest, tool));
            Assert.Equal(0, sim.WorkProgress(a));
            ticks.Add(RunJob(sim, a));
            Assert.False(chest.IsLocked);
            Assert.Equal(0, a.Facing, 6);

            sim.EnterTurnMode(new[] { a });
            chest.Set(StateKeys.Locked, true);
            Assert.True(sim.OrderWork(a, "pick", chest, tool));
            RunJob(sim, a);
            Assert.Equal(a.MaxActionPoints - (6 - skill), a.ActionPoints);
            sim.LeaveTurnMode();
            sim.Despawn(a, CarriedThings.Remove);
        }
        Assert.InRange(ticks[0], 119, 123);
        Assert.InRange(ticks[1], 29, 33);
        Assert.Equal(8, log.Count);
    }

    [Fact]
    public void WorkOnAFaceFromEitherSideInSeveralUnits()
    {
        var w = Walled();
        var sim = NewSim(w);
        Register(sim);
        var log = Log(sim);
        var a = sim.Spawn("a", new(WallX + 3, 1, 12));
        var face = new FaceRef(new(WallX, 1, 12), Axis.X);
        Assert.True(sim.OrderWork(a, "drill", face, data: 3));
        double last = 0;
        int units = 0;
        while (a.Job is { } job)
        {
            sim.Step();
            double now = sim.WorkProgress(a);
            Assert.InRange(now, 0, 1);
            if (job.UnitsDone == units && a.Job != null) Assert.True(now >= last);
            (last, units) = (now, job.UnitsDone);
        }
        Assert.Equal(new Int3(WallX, 1, 12), a.Cell);
        Assert.Equal(0, w.GetFace(face.Cell, face.Axis));
        Assert.Equal(new[] { "a starts drill", "a completes drill x3" }, log);
    }

    [Fact]
    public void ConditionsAreLookedAtOnArrivalAndAtTheEnd()
    {
        var sim = NewSim(Floor());
        Register(sim);
        var log = Log(sim);
        var chest = LockedChest(sim, new(5, 1, 5));
        var a = sim.Spawn("a", new(5, 1, 10));
        var tool = sim.Entities.Create("coin");
        Assert.Equal(Reason.MissingItem, sim.OrderWork(a, "pick", chest).Why);
        Assert.Equal(Reason.MissingItem, sim.OrderWork(a, "pick", chest, tool).Why); // not in hand
        sim.Entities.GiveTo(a, tool);

        Assert.True(sim.OrderWork(a, "pick", chest, tool));
        chest.Set(StateKeys.Locked, false); // while it walks
        RunJob(sim, a);
        chest.Set(StateKeys.Locked, true);
        Assert.True(sim.OrderWork(a, "pick", chest, tool));
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.True(sim.WorkProgress(a) > 0);
        chest.Set(StateKeys.Locked, false); // while it works
        RunJob(sim, a);
        Assert.True(sim.OrderWork(a, "search", new Int3(5, 1, 8)));
        RunJob(sim, a);
        Assert.Equal(new Int3(5, 1, 8), a.Cell);
        Assert.Equal(new[]
        {
            "a fails pick x0: already done", "a starts pick", "a fails pick x0: already done",
            "a starts search", "a fails search x0: nothing found",
        }, log);
    }

    [Fact]
    public void WhateverEndsAJobIsToldWithItsReason()
    {
        var sim = NewSim(Floor());
        Register(sim);
        var log = Log(sim);
        var a = sim.Spawn("a", new(5, 1, 10));
        var chest = LockedChest(sim, new(5, 1, 5));
        void Order() => Assert.True(sim.OrderWork(a, "drill", new Int3(9, 1, 9), data: 50));
        void Works() { for (int i = 0; i < 200; i++) sim.Step(); Assert.True(a.Working); }
        Order();
        sim.Stop(a);
        Order();
        sim.OrderMove(a, new(5, 1, 10));
        Order();
        sim.OrderWork(a, "whistle", a.Cell);
        RunJob(sim, a);
        Order();
        sim.Teleport(a, new(5, 1, 10));
        Order();
        Works();
        a.CanWork = false;
        sim.Step();
        a.CanWork = true;
        sim.OrderInteract(a, chest, VerbNames.Open);
        sim.Entities.Remove(chest);
        Order();
        sim.EnterTurnMode();
        Assert.True(sim.OrderWork(a, "whistle", a.Cell));
        sim.EndTurn();
        sim.LeaveTurnMode();
        Order();
        sim.TakeOut(a);
        sim.BringBack(a);
        for (int i = 0; i < 60; i++) sim.Step();
        Order();
        sim.Despawn(a);
        Assert.Equal(new[] { "cancelled", "replaced", "replaced", "cancelled", "cannot work", "target gone", "cancelled", "turn over", "agent away", "agent away" },
            log.Where(l => l.Contains("fails")).Select(l => l[(l.IndexOf(": ") + 2)..]));
    }

    [Fact]
    public void RefusedOrdersSayWhy()
    {
        var w = Walled();
        var sim = NewSim(w);
        Register(sim);
        var a = sim.Spawn("a", new(3, 1, 5));
        var b = sim.Spawn("b", new(3, 1, 8));
        var door = Door(w);
        door.Set(StateKeys.Locked, true);
        var chest = LockedChest(sim, new(15, 1, 15));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, chest.Cell + new Int3(2, 0, 0)).Why);
        Assert.Equal(Reason.Unreachable, sim.OrderInteract(a, chest, VerbNames.Open).Why);
        Assert.Equal(Reason.UnknownVerb, sim.OrderInteract(a, chest, "eat").Why);
        Assert.Equal(Reason.UnknownJob, sim.OrderWork(a, "juggle", a.Cell).Why);
        Assert.Equal(Reason.NothingToDo, sim.OrderShovel(a, new(4, 1, 5)).Why);
        a.CanWork = false;
        Assert.Equal(Reason.CannotWork, sim.OrderShovel(a, new(4, 1, 5)).Why);
        a.CanWork = true;
        sim.EnterTurnMode();
        Assert.Equal(Reason.NotYourTurn, sim.OrderMove(b, new(3, 1, 9)).Why);
        Assert.Equal(Reason.NotYourTurn, sim.OrderInteract(b, door, VerbNames.Open).Why);
        Assert.Equal(Reason.Occupied, sim.OrderMove(a, b.Cell).Why);
        a.ActionPoints = 0;
        Assert.Equal(Reason.NotEnoughPoints, sim.OrderMove(a, new(5, 1, 5)).Why);
        Assert.Equal(Reason.NotEnoughPoints, sim.OrderWork(a, "whistle", a.Cell).Why);
        sim.LeaveTurnMode();
        sim.TakeOut(a);
        Assert.Equal(Reason.AgentAway, sim.OrderMove(a, new(5, 1, 5)).Why);
        Assert.False(sim.OrderMove(a, new(5, 1, 5)));
        Assert.Equal("refused: agent away", sim.OrderMove(a, new(5, 1, 5)).ToString());
        sim.Entities.Remove(chest);
        Assert.Equal(Reason.TargetGone, sim.OrderInteract(b, chest, VerbNames.Open).Why);
    }

    [Fact]
    public void VerbsSayWhyNothingHappened()
    {
        var w = Floor();
        w.EntityDefs.Add(new EntityDef("shrine") { Verbs = new VerbDef[] { new("wake", 0, 0), new("pray", 0, 0) } });
        var sim = NewSim(w);
        var store = w.Entities;
        var a = sim.Spawn("a", new(5, 1, 5));
        var chest = LockedChest(sim, new(5, 1, 6));
        Reason Try(Entity t, string verb, Entity? with = null)
        {
            Assert.Equal(InteractResult.Refused, sim.Interact(a, t, verb, with, out var why));
            return why;
        }
        Assert.Equal(Reason.Locked, Try(chest, VerbNames.Open));
        Assert.Equal(Reason.NoKey, Try(chest, VerbNames.Unlock));
        var coin = store.Create("coin");
        Assert.Equal(Reason.MissingItem, Try(chest, VerbNames.Put));
        store.GiveTo(a, coin);
        Assert.Equal(Reason.Locked, Try(chest, VerbNames.Put, coin));
        chest.Set(StateKeys.Locked, false);
        Assert.Equal(Reason.Shut, Try(chest, VerbNames.Put, coin));
        Assert.Equal(Reason.AlreadyDone, Try(chest, VerbNames.Close));
        Assert.Equal(InteractResult.Done, sim.Interact(a, chest, VerbNames.Open, null, out var none));
        Assert.True(none.IsNone);
        Assert.Equal(Reason.StandsOpen, Try(chest, VerbNames.Lock));
        var anvil = store.Spawn("anvil", new(4, 1, 5))!;
        a.CarryCapacity = 10;
        Assert.Equal(Reason.TooHeavy, Try(anvil, VerbNames.Take));
        a.CarrySlots = 1;
        Assert.Equal(Reason.HandsFull, Try(store.Spawn("coin", new(5, 1, 4))!, VerbNames.Take));

        // A game's own verb with its own reason, and one that just says no; as an order the reason comes with the event.
        sim.Verbs.Register("wake", (s, _, _, _) => s.Refuse(new Reason("asleep")));
        sim.Verbs.Register("pray", (_, _, _, _) => false);
        var shrine = store.Spawn("shrine", new(6, 1, 5))!;
        Assert.Equal(new Reason("asleep"), Try(shrine, "wake"));
        Assert.Equal(Reason.Refused, Try(shrine, "pray"));
        var log = Log(sim);
        Assert.True(sim.OrderInteract(a, shrine, "wake"));
        RunJob(sim, a);
        Assert.Equal("a fails interact x0: asleep", log[^1]);
        // Of the reasons that need no handler:
        Assert.Equal(InteractResult.OutOfReach, sim.Interact(a, store.Spawn("coin", new(15, 1, 15))!, VerbNames.Take, null, out var far));
        Assert.Equal(Reason.OutOfReach, far);
    }

    [Fact]
    public void AHandlerThatDoesSomethingElseWithTheAgentLeavesThingsInOrder()
    {
        var sim = NewSim(Floor());
        Register(sim);
        var a = sim.Spawn("a", new(5, 1, 5));
        // The effect gives the next order: the job is done, and the new one stands.
        sim.Jobs.Register(new JobDef("chain")
        {
            Stance = JobStance.Anywhere, Seconds = (_, _, _) => 0,
            Complete = (s, agent, _) => { s.OrderWork(agent, "whistle", agent.Cell); return JobResult.Finished; },
        });
        // The effect has the agent leave, though there would be more to do.
        sim.Jobs.Register(new JobDef("vanish")
        {
            Stance = JobStance.Anywhere, Seconds = (_, _, _) => 0,
            Complete = (s, agent, _) => { s.Despawn(agent); return JobResult.Continue; },
        });
        var log = new List<string>();
        sim.WorkCompleted += (_, j) => log.Add($"done {j.Name}");
        sim.WorkFailed += (_, j, why) => log.Add($"failed {j.Name}: {why}");
        sim.OrderWork(a, "chain", a.Cell);
        sim.Step();
        Assert.Equal("whistle", a.Job!.Name);
        RunJob(sim, a);
        sim.OrderWork(a, "vanish", a.Cell);
        sim.Step();
        Assert.Empty(sim.Agents);
        Assert.Equal(new[] { "done chain", "done whistle", "failed vanish: agent away" }, log);
    }

    [Theory]
    [InlineData(40)] // on the way
    [InlineData(150)] // at work
    public void AJobIsSavedAndContinuesExactly(int ticks)
    {
        Simulation Start(int skill)
        {
            var sim = NewSim(Walled());
            Register(sim);
            var a = sim.Spawn("a", new(2, 1, 3));
            var b = sim.Spawn("b", new(2, 1, 16));
            var tool = sim.Entities.Create("coin");
            sim.Entities.GiveTo(a, tool);
            a.Initiative = skill;
            Assert.True(sim.OrderWork(a, "pick", LockedChest(sim, new(6, 1, 3)), tool));
            Assert.True(sim.OrderWork(b, "drill", new FaceRef(new(WallX, 1, 16), Axis.X), data: 4));
            for (int i = 0; i < ticks; i++) sim.Step();
            return sim;
        }
        var straight = Start(0);
        byte[] save = Saved(straight.World);
        var resumed = Load(save, Register);
        Assert.Equal(save, Saved(resumed.World));
        var log = Log(resumed);
        for (int i = 0; i < 500; i++) { straight.Step(); resumed.Step(); }
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.Contains("a completes pick x1", log);
        Assert.Contains("b completes drill x4", log);

        // A game that forgot to register its jobs is told, and nothing else breaks.
        var forgetful = Load(save);
        log = Log(forgetful);
        for (int i = 0; i < 500; i++) forgetful.Step();
        Assert.Equal(2, log.Count);
        Assert.All(log, l => Assert.EndsWith("unknown job", l));
    }

    [Theory]
    [InlineData(20)] // on the way
    [InlineData(75)] // at work
    public void TheTwoKindsOfWorkInOldSavesBecomeJobs(int ticks)
    {
        var w = Floor();
        var sim = NewSim(w);
        w.SetFill(new(8, 1, 3), w.Materials.Id("snow"), 200);
        w.EntityDefs.Add(new EntityDef("lever") { Verbs = new VerbDef[] { new(VerbNames.Use, 3, 1) } });
        Agent a = sim.Spawn("a", new(4, 1, 3)), b = sim.Spawn("b", new(4, 1, 9));
        var coin = w.Entities.Create("coin");
        w.Entities.GiveTo(b, coin);
        Assert.True(sim.OrderShovel(a, new(8, 1, 3)));
        Assert.True(sim.OrderInteract(b, w.Entities.Spawn("lever", new(8, 1, 9))!, VerbNames.Use, coin));
        for (int i = 0; i < ticks; i++) sim.Step();
        var blocks = w.CollectState().Select(x => x.Key == Simulation.AgentStateKey ? (x.Key, 1, sim.AgentBlockInLayout(1)) : x).ToArray();
        byte[] old = OldFormats.Write(w, 5, blocks);

        var into = new World(MaterialTable.CreateDefault(), Defs());
        into.EntityDefs.Add(new EntityDef("lever") { Verbs = new VerbDef[] { new(VerbNames.Use, 3, 1) } });
        var resumed = NewSim(into);
        WorldSerializer.LoadInto(into, new MemoryStream(old));
        Assert.Equal(new Int3(8, 1, 3), resumed.Agents[0].ShovelTarget);
        Assert.Equal(VerbNames.Use, resumed.Agents[1].InteractVerb);
        Assert.Equal(coin.Id, resumed.Agents[1].Job!.With!.Id);
        for (int i = 0; i < 600; i++) { sim.Step(); resumed.Step(); }
        Assert.Equal(Saved(w), Saved(into));
    }

    [Theory]
    [InlineData("thing gone", false)]
    [InlineData("thing gone", true)]
    [InlineData("group sent", false)]
    [InlineData("group sent", true)]
    [InlineData("bystanders", false)]
    [InlineData("bystanders", true)]
    public void JobsThatEndTogetherAreAllToldAlsoIfAHandlerThrows(string how, bool allThrow)
    {
        var w = Floor();
        var sim = NewSim(w);
        sim.Jobs.Register(new JobDef("listen") { Stance = JobStance.Anywhere, Seconds = (_, _, _) => 100, Complete = (_, _, _) => JobResult.Finished });
        var people = new[] { sim.Spawn("a", new(4, 1, 3)), sim.Spawn("b", new(4, 1, 9)), sim.Spawn("c", new(8, 1, 9)) };
        var coin = w.Entities.Spawn("coin", new(6, 1, 6))!;
        if (how == "bystanders")
        {
            sim.Bystanders = BystanderRule.CarryOn;
            var player = sim.Spawn("player", new(1, 1, 1));
            sim.EnterTurnMode(a => a == player);
        }
        foreach (var x in people) Assert.True(sim.OrderWork(x, "listen", coin));
        var told = new List<string>();
        sim.WorkFailed += (a, _, _) =>
        {
            told.Add(a.Name);
            if (allThrow || told.Count == 1) throw new NotSupportedException(a.Name);
        };
        void Do()
        {
            if (how == "thing gone") w.Entities.Remove(coin);
            else if (how == "group sent") sim.OrderGroupMove(people, new(10, 1, 10));
            else sim.Bystanders = BystanderRule.StandStill;
        }
        if (allThrow) Assert.Equal(new[] { "a", "b", "c" }, Assert.Throws<AggregateException>(Do).InnerExceptions.Select(e => e.Message).Order());
        else Assert.Throws<NotSupportedException>(Do);
        Assert.Equal(new[] { "a", "b", "c" }, told.Order());
        Assert.All(people, x => Assert.Null(x.Job));
    }

    [Fact]
    public void OfJobsThatEndTogetherNoneIsToldOnceAHandlerHasLoadedAFile()
    {
        var w = Floor();
        var sim = NewSim(w);
        sim.Jobs.Register(new JobDef("listen") { Stance = JobStance.Anywhere, Seconds = (_, _, _) => 100, Complete = (_, _, _) => JobResult.Finished });
        var coin = w.Entities.Spawn("coin", new(6, 1, 6))!;
        foreach (var (name, z) in new[] { ("a", 3), ("b", 9) }) Assert.True(sim.OrderWork(sim.Spawn(name, new(4, 1, z)), "listen", coin));
        byte[] file = Saved(w);
        int told = 0;
        sim.WorkFailed += (_, _, _) =>
        {
            told++;
            WorldSerializer.LoadInto(w, new MemoryStream(file));
            throw new NotSupportedException();
        };
        Assert.Throws<NotSupportedException>(() => w.Entities.Remove(coin));
        Assert.Equal(1, told);
        Assert.Equal(file, Saved(w));
    }

    /// <summary>Not every spot is searched for, but the way is the one that searching for each would have given: the shortest with what the game adds, then the first in the list.</summary>
    [Fact]
    public void TheWayToAJobIsTheShortestToAnyOfItsSpots()
    {
        var random = new Random(41);
        int found = 0, none = 0;
        for (int round = 0; round < 150; round++)
        {
            var w = Floor();
            ushort stone = w.Materials.Id("stone");
            for (int i = random.Next(120); i > 0; i--)
            {
                var c = new Int3(random.Next(Size), 1, random.Next(Size));
                w.SetSolidBox(c, c + new Int3(0, random.Next(2), 0), stone);
            }
            var sim = NewSim(w);
            var start = new Int3(random.Next(Size), 1, random.Next(Size));
            w.SetSolidBox(start, start + new Int3(0, 2, 0), MaterialTable.Air);
            var agent = sim.Spawn("a", start);
            // Around a target as well as scattered; the same one may be named twice.
            var target = new Int3(random.Next(Size), 1, random.Next(Size));
            var spots = new List<Int3>();
            for (int i = random.Next(1, 10); i > 0; i--)
                spots.Add(random.Next(4) == 0 ? new(random.Next(Size), 1, random.Next(Size)) : target + new Int3(random.Next(-1, 2), random.Next(2), random.Next(-1, 2)));
            sim.Jobs.Register(new JobDef("there") { Seconds = (_, _, _) => 1, Spots = (_, _, _, into) => into.AddRange(spots), Complete = (_, _, _) => JobResult.Finished });

            // Every other time the game says what cells cost.
            var dear = new int[Size * Size];
            for (int i = 0; i < dear.Length; i++) dear[i] = random.Next(4) == 0 ? random.Next(1, 6) : 0;
            if (round % 2 == 1) sim.WayCost = (_, c) => dear[c.Z * Size + c.X];

            List<Int3>? best = null;
            float Length(List<Int3> way) => way.Count + (sim.WayCost == null ? 0 : way.Skip(1).Sum(c => dear[c.Z * Size + c.X]));
            foreach (var spot in spots)
                if (Nav.FindPath(w, start, spot, mover: agent) is { } way && (best == null || Length(way) < Length(best))) best = way;

            var why = sim.OrderWork(agent, "there", target);
            Assert.Equal(best != null, why.Accepted);
            if (best == null) { none++; continue; }
            found++;
            if (best.Count > 1) Assert.Equal(best, agent.Path);
            else Assert.False(agent.Moving);
        }
        Assert.True(found > 50 && none > 5, $"{found} ways, {none} without");
    }
}
