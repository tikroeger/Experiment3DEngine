using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>A game's own labels, notes, refusals and prices for verbs, by agent and thing (VerbTerms).</summary>
public class VerbTermsTests
{
    private static readonly Reason Unskilled = new("unskilled");

    /// <summary>Praying takes the unskilled longer and costs them more; Initiative stands in for the skill.</summary>
    private static VerbTerms BySkill => new()
    {
        Label = (_, use) => $"{use.Agent.Name} prays",
        Cost = (_, use, usual) => new(usual.Seconds * (4 - use.Agent.Initiative), usual.ActionPoints + 3 - use.Agent.Initiative),
    };

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static int Finish(Simulation sim, Agent agent, int max = 3000)
    {
        int ticks = 0;
        for (; agent.Job != null && ticks < max; ticks++) sim.Step();
        Assert.Null(agent.Job);
        return ticks;
    }

    private static List<string> Log(Simulation sim)
    {
        var log = new List<string>();
        sim.Interacted += (a, e, verb) => log.Add($"{a.Name} {verb} {e.Def.Name}");
        sim.WorkFailed += (a, _, why) => log.Add($"{a.Name} fails: {why.Text ?? why.Name}");
        return log;
    }

    [Fact]
    public void WordsAndRefusalsComeFromTheTypeFirstAndFromTheVerbNext()
    {
        var sim = NewSim(Floor());
        var store = sim.Entities;
        Agent ann = sim.Spawn("Ann", new(5, 1, 5)), bram = sim.Spawn("Bram", new(5, 1, 7));
        ann.CarryCapacity = 10;
        sim.Verbs.SetTerms(VerbNames.Take, new VerbTerms
        {
            Label = (_, use) => $"Take the {use.Target.Def.Name}",
            Note = (s, use) => $"{s.Entities.WeightOf(use.Target)} kg",
        });
        sim.Verbs.SetTerms("anvil", VerbNames.Take, new VerbTerms
        {
            Refusal = (s, use) => s.Entities.WhyNotCarry(use.Agent, use.Target) == Reason.TooHeavy ? Reason.TooHeavy.Saying($"too heavy for {use.Agent.Name}, Bram can") : Reason.None,
        });
        var anvil = store.Spawn("anvil", new(5, 1, 6))!;
        var coin = store.Spawn("coin", new(5, 1, 6))!;

        var no = sim.ActionOn(ann, anvil, VerbNames.Take);
        Assert.Equal(("Take the anvil", "25 kg", false), (no.Label, no.Note, no.Possible));
        Assert.Equal(Reason.TooHeavy, no.Refusal); // the same reason, with words
        Assert.Equal("too heavy for Ann, Bram can", no.Refusal.Text);
        Assert.Equal(new WorkCost(1, 3), no.Cost);
        Assert.True(sim.ActionOn(bram, anvil, VerbNames.Take).Possible);
        Assert.Equal("Take the coin", Assert.Single(sim.ActionsOn(ann, coin)).Label);

        // Without terms: the verb's name, and what the built-in verbs require.
        var chest = store.Spawn("chest", new(8, 1, 6))!;
        Assert.Equal(new[] { "open", "close: already done", "lock: no key", "unlock: already done", "put: missing item" },
            sim.ActionsOn(ann, chest).Select(a => a.Possible ? a.Label : $"{a.Label}: {a.Refusal}"));
        Assert.Equal(Reason.UnknownVerb, sim.ActionOn(ann, chest, "eat").Refusal);
        ann.CanWork = false;
        Assert.Equal(Reason.CannotWork, sim.ActionOn(ann, coin, VerbNames.Take).Refusal);
        store.Remove(coin);
        Assert.Equal(Reason.TargetGone, sim.ActionOn(bram, coin, VerbNames.Take).Refusal);
        Assert.Empty(sim.ActionsOn(bram, coin));

        Assert.False(Reason.None.Saying("no").IsNone);
        Assert.Equal(default, new Reason(""));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefusalPreventsTheVerbAtEveryMoment(bool turns)
    {
        var sim = NewSim(Floor());
        var log = Log(sim);
        var a = sim.Spawn("a", new(5, 1, 5));
        var altar = sim.Entities.Spawn("altar", new(5, 1, 8))!;
        bool allowed = false;
        int asked = 0;
        sim.Verbs.SetTerms("altar", "pray", new VerbTerms { Refusal = (_, _) => { asked++; return allowed ? Reason.None : Unskilled.Saying("not you"); } });
        if (turns) sim.EnterTurnMode();
        int points = a.ActionPoints;

        // Refused outright: nothing has changed.
        Assert.Equal(Unskilled, sim.OrderInteract(a, altar, "pray").Why);
        Assert.Equal("not you", sim.OrderInteract(a, altar, "pray").Why.Text);
        Assert.Null(a.Job);
        Assert.False(a.Moving);
        Assert.Equal(points, a.ActionPoints);

        // Allowed when ordered, forbidden on the way.
        allowed = true;
        Assert.True(sim.OrderInteract(a, altar, "pray"));
        Run(sim, 5);
        allowed = false;
        Finish(sim, a);
        Assert.Equal(new[] { "a fails: not you" }, log);

        // On the spot now; forbidden in the middle of the work.
        allowed = true;
        points = a.ActionPoints;
        Assert.True(sim.OrderInteract(a, altar, "pray"));
        Run(sim, 20);
        Assert.True(sim.WorkProgress(a) > 0);
        allowed = false;
        Finish(sim, a);
        Assert.Equal(new[] { "a fails: not you", "a fails: not you" }, log);
        Assert.Equal(points, a.ActionPoints); // and not paid

        Assert.Equal(InteractResult.Refused, sim.Interact(a, altar, "pray", null, out var why));
        Assert.Equal("not you", why.Text);
        Assert.Equal(points, a.ActionPoints);
        allowed = true;
        Assert.Equal(InteractResult.Done, sim.Interact(a, altar, "pray"));
        Assert.Equal(3, log.Count);
        Assert.True(asked >= 8);
    }

    [Fact]
    public void WhatIsSettledWithTheOrderIsWhatIsShownSpentAndPaid()
    {
        foreach (int skill in new[] { 0, 2 })
        foreach (bool turns in new[] { false, true })
        {
            var sim = NewSim(Floor());
            sim.Verbs.SetTerms("pray", BySkill);
            var a = sim.Spawn("a", new(5, 1, 7));
            a.Initiative = skill;
            var altar = sim.Entities.Spawn("altar", new(5, 1, 8))!;
            if (turns) sim.EnterTurnMode();
            var shown = sim.ActionOn(a, altar, "pray");
            Assert.Equal(new WorkCost(4 - skill, 6 - skill), shown.Cost);
            Assert.Equal("a prays", shown.Label);

            Assert.True(sim.OrderInteract(a, altar, "pray"));
            Assert.Equal(shown.Cost, a.Job!.Cost);
            a.Initiative = 3 - skill; // whatever becomes of it now
            Run(sim, 30);
            Assert.Equal(30 * Simulation.TickSeconds / shown.Cost.Seconds, sim.WorkProgress(a), 6);
            int ticks = 30 + Finish(sim, a);
            Assert.InRange(ticks, shown.Cost.Seconds * 60 - 1, shown.Cost.Seconds * 60 + 1);
            Assert.Equal(a.MaxActionPoints - (turns ? shown.Cost.ActionPoints : 0), a.ActionPoints);

            // At once and without walking it is the price of now.
            int points = a.ActionPoints;
            shown = sim.ActionOn(a, altar, "pray");
            bool enough = !turns || points >= shown.Cost.ActionPoints;
            Assert.Equal(enough ? InteractResult.Done : InteractResult.NotEnoughPoints, sim.Interact(a, altar, "pray"));
            Assert.Equal(points - (turns && enough ? shown.Cost.ActionPoints : 0), a.ActionPoints);
        }
    }

    [Fact]
    public void WhoCannotPayIsRefusedByHisOwnPrice()
    {
        var sim = NewSim(Floor());
        sim.Verbs.SetTerms("pray", BySkill);
        var a = sim.Spawn("a", new(5, 1, 7));
        var altar = sim.Entities.Spawn("altar", new(5, 1, 8))!;
        sim.EnterTurnMode();
        a.ActionPoints = 5;
        Assert.Equal(Reason.NotEnoughPoints, sim.OrderInteract(a, altar, "pray").Why); // 6 for him
        Assert.Equal(InteractResult.NotEnoughPoints, sim.Interact(a, altar, "pray"));
        a.Initiative = 1;
        Assert.True(sim.OrderInteract(a, altar, "pray"));
        Finish(sim, a);
        Assert.Equal(0, a.ActionPoints);
    }

    [Theory]
    [InlineData(5, false)] // on the way
    [InlineData(80, false)] // at work
    [InlineData(5, true)]
    [InlineData(80, true)]
    public void ThePriceIsSavedWithTheOrder(int ticks, bool turns)
    {
        void Prepare(Simulation s) => s.Verbs.SetTerms("pray", BySkill);
        var sim = NewSim(Floor());
        Prepare(sim);
        var a = sim.Spawn("a", new(5, 1, 4));
        var altar = sim.Entities.Spawn("altar", new(5, 1, 8))!;
        if (turns) sim.EnterTurnMode();
        Assert.True(sim.OrderInteract(a, altar, "pray"));
        a.Initiative = 3; // asked again it would be a quarter of the time
        Run(sim, ticks);
        Assert.NotNull(a.Job);
        byte[] save = Saved(sim.World);
        var resumed = Load(save, Prepare);
        Assert.Equal(new WorkCost(4, 6), resumed.Agents[0].Job!.Cost);
        Assert.Equal(save, Saved(resumed.World));
        for (int i = 0; i < 400; i++)
        {
            sim.Step();
            resumed.Step();
            if (i % 40 == 0) Assert.Equal(Saved(sim.World), Saved(resumed.World));
        }
        Assert.Null(a.Job);
        Assert.Equal(a.ActionPoints, resumed.Agents[0].ActionPoints);
    }

    [Fact]
    public void AnOrderFromBeforePricesWereSavedGetsItsPriceAtTheNextStep()
    {
        void Prepare(Simulation s) => s.Verbs.SetTerms("pray", BySkill);
        var sim = NewSim(Floor());
        Prepare(sim);
        var a = sim.Spawn("a", new(5, 1, 7));
        Assert.True(sim.OrderInteract(a, sim.Entities.Spawn("altar", new(5, 1, 8))!, "pray"));
        Run(sim, 30);
        var blocks = sim.World.CollectState().Select(b => b.Key == Simulation.AgentStateKey ? (b.Key, 2, sim.AgentBlockInLayout(2)) : b).ToArray();
        var old = Load(OldFormats.Write(sim.World, 5, blocks), Prepare);
        var b = old.Agents[0];
        Assert.Null(b.Job!.Cost);
        Assert.Equal(sim.WorkProgress(a), old.WorkProgress(b)); // looking settles nothing
        Assert.Null(b.Job.Cost);
        sim.Step();
        old.Step();
        Assert.Equal(a.Job!.Cost, b.Job.Cost);
        Assert.Equal(Saved(sim.World), Saved(old.World));
    }

    [Theory]
    [InlineData(double.NaN, -5, 0, 0)]
    [InlineData(double.NegativeInfinity, int.MinValue, 0, 0)]
    [InlineData(double.PositiveInfinity, int.MaxValue, double.PositiveInfinity, WorkCost.MostPoints)]
    [InlineData(1e300, 7, 1e300, 7)]
    public void WhateverAPriceIsItCanBeSavedAndLoaded(double seconds, int points, double keptSeconds, int keptPoints)
    {
        void Prepare(Simulation s)
        {
            s.Verbs.SetTerms("pray", new VerbTerms { Cost = (_, _, _) => new(seconds, points) });
            s.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Cost = (_, _, _) => new(seconds, points) });
        }
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        Prepare(sim);
        var a = sim.Spawn("a", new(5, 1, 5));
        var altar = sim.Entities.Spawn("altar", new(5, 1, 8))!;
        Assert.Equal(new WorkCost(keptSeconds, keptPoints), sim.ActionOn(a, altar, "pray").Cost);
        Assert.True(sim.OrderInteract(a, altar, "pray"));
        byte[] save = Saved(sim.World);
        var resumed = Load(save, Prepare);
        Assert.Equal(save, Saved(resumed.World));
        Assert.Equal(new WorkCost(keptSeconds, keptPoints), resumed.Agents[0].Job!.Cost);
        Run(resumed, 200);
        Assert.Equal(double.IsPositiveInfinity(seconds) || seconds > 1e200, resumed.Agents[0].Job != null);
        // Nor does a price beyond all bounds wrap round in the reckoning of routes.
        var far = resumed.PathCost(resumed.Agents[0], new(WallX + 2, 1, DoorZ));
        Assert.True(far >= keptPoints + 10, $"{far}");
    }

    [Fact]
    public void ADamagedPriceFailsTheLoadAndChangesNothing()
    {
        byte[] With(WorkCost cost)
        {
            var sim = NewSim(Floor());
            var a = sim.Spawn("a", new(5, 1, 4));
            sim.OrderInteract(a, sim.Entities.Spawn("altar", new(5, 1, 8))!, "pray");
            a.Job!.Cost = cost;
            return Saved(sim.World);
        }
        var into = NewSim(Floor());
        into.Spawn("kept", new(1, 1, 1));
        byte[] before = Saved(into.World);
        foreach (var bad in new WorkCost[] { new(double.NaN, 1), new(-1, 1), new(1, -1), new(1, WorkCost.MostPoints + 1) })
        {
            byte[] file = With(bad);
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(into.World, new MemoryStream(file)));
            Assert.Equal(before, Saved(into.World));
        }
        WorldSerializer.LoadInto(into.World, new MemoryStream(With(new(1, 1))));
    }

    // ---- NPCs ----

    private sealed class Pray : Behaviour
    {
        public Pray() { Priority = 10; }
        public override double Score(NpcBrain brain) => Priority;
        public override void Update(NpcBrain brain, double dt)
        {
            if (brain.World.Entities.All.FirstOrDefault(e => e.Def.Name == "altar") is { } altar) Last = brain.Interact(altar, "pray");
        }
        public WorkStatus Last;
    }

    private static (Simulation, Agent) Priest()
    {
        var sim = NewSim(Floor());
        var npcs = sim.EnableNpcs(3);
        npcs.Register(new NpcArchetype { Name = "priest", Behaviours = new Behaviour[] { new Pray() } });
        var a = sim.Spawn("priest", new(5, 1, 4));
        a.Team = sim.Factions.Define("clergy");
        npcs.Add(a, npcs.ArchetypeNamed("priest")!);
        sim.Entities.Spawn("altar", new(5, 1, 8));
        return (sim, a);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void NpcsAreBoundByThemTooAndByFailingOnes(bool turns, bool fails)
    {
        var (sim, priest) = Priest();
        var log = Log(sim);
        bool allowed = false;
        int failures = 0;
        sim.Verbs.SetTerms("pray", new VerbTerms { Refusal = (_, _) => allowed ? Reason.None : fails ? throw new NotSupportedException() : Unskilled });
        var player = sim.Spawn("player", new(15, 1, 15));
        if (turns) sim.EnterTurnMode();
        void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                try { sim.Step(); }
                catch (NotSupportedException) { failures++; }
                if (sim.ActiveAgent == player) sim.EndTurn();
            }
        }
        Play(400);
        Assert.Empty(log);
        Assert.Equal(new Int3(5, 1, 4), priest.Cell);
        Assert.Equal(fails, failures > 0);
        if (!turns) Assert.True(failures < 40, $"{failures}"); // asked again after a pause, not in every step
        if (turns) Assert.True(sim.Round > 3); // and nobody is stuck in his turn
        allowed = true;
        Play(600);
        Assert.Contains("priest pray altar", log);
    }

    // ---- doors in walking ----

    [Fact]
    public void WhoMayNotOpenADoorDoesNotWalkThroughItEither()
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        Agent a = sim.Spawn("a", new(8, 1, 5)), b = sim.Spawn("b", new(8, 1, 8));
        var barred = new HashSet<Agent> { a };
        sim.Verbs.SetTerms("door", VerbNames.Open, new VerbTerms { Refusal = (_, use) => barred.Contains(use.Agent) ? Unskilled : Reason.None });
        var beyond = new Int3(12, 1, 5);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, beyond).Why);
        Assert.True(sim.OrderMove(b, beyond));
        Run(sim, 5);
        barred.Add(b); // on the way there
        Run(sim, 300);
        Assert.False(door.IsOpen);
        Assert.True(b.Cell.X < WallX);
        Assert.False(b.Moving);
        barred.Clear();
        Assert.True(sim.OrderMove(b, beyond));
        Run(sim, 300);
        Assert.Equal(beyond, b.Cell);

        // Locked, and he has the key: what the terms for opening say of a locked door does not keep him out.
        var key = w.Entities.Create("key");
        key.Set(StateKeys.Key, "k");
        w.Entities.GiveTo(a, key);
        door.Set(StateKeys.Open, false);
        door.Set(StateKeys.Key, "k");
        door.Set(StateKeys.Locked, true);
        sim.Verbs.SetTerms("door", VerbNames.Open, new VerbTerms { Refusal = (_, use) => use.Target.IsLocked ? Reason.Locked.Saying("find the key") : Reason.None });
        bool mayUnlock = false;
        sim.Verbs.SetTerms("door", VerbNames.Unlock, new VerbTerms { Refusal = (_, _) => mayUnlock ? Reason.None : Unskilled });
        Assert.False(sim.OrderMove(a, beyond + new Int3(0, 0, 2)));
        mayUnlock = true;
        Assert.True(sim.OrderMove(a, beyond + new Int3(0, 0, 2)));
        Run(sim, 300);
        Assert.True(door.IsOpen);
    }

    [Fact]
    public void ADoorInTheWayCostsWhatOpeningItCostsThisAgent()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(8, 1, 5));
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Cost = (_, use, usual) => usual with { ActionPoints = 5 - use.Agent.Initiative } });
        var beyond = new Int3(11, 1, 5);
        sim.EnterTurnMode();
        Assert.Equal(6 + 5, sim.PathCost(a, beyond));
        a.Initiative = 3;
        Assert.Equal(6 + 2, sim.PathCost(a, beyond));
        Assert.True(sim.OrderMove(a, beyond));
        a.Initiative = 0; // the route is priced
        byte[] save = Saved(w);
        var resumed = Load(save);
        Run(sim, 200);
        Run(resumed, 200);
        Assert.Equal(beyond, a.Cell);
        Assert.Equal(a.MaxActionPoints - 8, a.ActionPoints);
        Assert.Equal(a.ActionPoints, resumed.Agents[0].ActionPoints);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePreviewOfAMoveAsksTheTermsForDoorsAsTheOrderDoes(bool turns)
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(8, 1, 5));
        bool refuses = true;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms
        {
            Refusal = (_, _) => refuses ? Unskilled : Reason.None,
            Cost = (_, use, usual) => usual with { ActionPoints = 5 - use.Agent.Initiative },
        });
        a.Initiative = 3;
        if (turns) sim.EnterTurnMode();
        var beyond = new Int3(11, 1, 5);
        Assert.Equal(Reason.Unreachable, sim.PreviewMove(a, beyond, out _).Why);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, beyond).Why);
        refuses = false;
        Assert.True(sim.PreviewMove(a, beyond, out var route));
        Assert.False(door.IsOpen);
        Assert.Equal(turns ? 6 + 2 : 0, route!.Cost);
        Assert.True(sim.OrderMove(a, beyond));
        Run(sim, 200);
        Assert.Equal(beyond, a.Cell);
        Assert.Equal(a.MaxActionPoints - route.Cost, a.ActionPoints);
    }

    [Fact]
    public void ASearchThatIsKeptGoesOnRightlyAfterTermsForADoorHaveFailed()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(8, 1, 5));
        int fail = 0;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Cost = (_, _, usual) => fail-- > 0 ? throw new NotSupportedException() : usual with { ActionPoints = 3 } });
        var routes = sim.SearchTurnRoutes(a);
        var beyond = new Int3(12, 1, 7);
        fail = 2;
        Assert.Throws<NotSupportedException>(() => routes.To(beyond));
        Assert.Throws<NotSupportedException>(() => routes.Search(beyond, 30));
        var fresh = sim.SearchTurnRoutes(a).To(beyond)!;
        Assert.Equal(fresh.Cells, routes.To(beyond)!.Cells);
        Assert.Equal(fresh.Points, routes.To(beyond)!.Points);
    }

    [Fact]
    public void FailingTermsForADoorStopWhoWalksThereAndNobodyElse()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        Agent a = sim.Spawn("a", new(4, 1, 5)), b = sim.Spawn("b", new(4, 1, 12));
        bool fails = false;
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (_, _) => fails ? throw new NotSupportedException() : Reason.None });
        Assert.True(sim.OrderMove(a, new(12, 1, 5)));
        Assert.True(sim.OrderMove(b, new(4, 1, 20)));
        Run(sim, 5);
        fails = true;
        int failures = 0;
        for (int i = 0; i < 400; i++)
        {
            try { sim.Step(); }
            catch (NotSupportedException) { failures++; }
        }
        Assert.Equal(1, failures);
        Assert.Equal(new Int3(4, 1, 20), b.Cell);
        Assert.False(a.Moving);
        Assert.True(a.Cell.X < WallX);
        Load(Saved(w));

        Assert.Throws<NotSupportedException>(() => sim.OrderMove(a, new(12, 1, 5)));
        Assert.False(a.Moving);
    }

    [Fact]
    public void NoFileIsLoadedInTheMiddleOfLookingForAWay()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(8, 1, 5));
        byte[] file = Saved(w);
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, _) => { WorldSerializer.LoadInto(s.World, new MemoryStream(file)); return Reason.None; } });
        Assert.Throws<InvalidOperationException>(() => sim.OrderMove(a, new(12, 1, 5)));
        Assert.Equal(file, Saved(w));
        WorldSerializer.LoadInto(w, new MemoryStream(file)); // and it is not stuck like that
    }

    // ---- what the game's functions may do ----

    /// <summary>Has one of the functions do something the n-th time it is asked.</summary>
    private static void Trap(Simulation sim, string which, int time, Action act)
    {
        int n = 0;
        void Asked(string who) { if (who == which && n++ == time) act(); }
        sim.Verbs.SetTerms("pray", new VerbTerms
        {
            Label = (_, _) => { Asked("label"); return "Pray"; },
            Note = (_, _) => { Asked("note"); return "aloud"; },
            Refusal = (_, _) => { Asked("refusal"); return Reason.None; },
            Cost = (_, _, usual) => { Asked("cost"); return usual; },
        });
        sim.Jobs.Register(new JobDef("hum")
        {
            Seconds = (_, _, _) => { Asked("seconds"); return 0.1; },
            ActionPoints = (_, _, _) => { Asked("points"); return 1; },
            Spots = (_, _, job, into) => { Asked("spots"); into.Add(job.Target.Cell); },
            Check = (_, _, _, _) => { Asked("check"); return Reason.None; },
            Effect = (_, _, job) => { Asked("effect"); return job.Target.Cell; },
            Complete = (_, _, job) => job.UnitsDone < 2 ? JobResult.Continue : JobResult.Finished,
        });
    }

    private static Simulation Scene(bool turns)
    {
        var sim = NewSim(Floor());
        sim.Spawn("a", new(5, 1, 5));
        sim.Spawn("b", new(9, 1, 5));
        sim.Entities.Spawn("altar", new(5, 1, 8));
        foreach (var a in sim.Agents) a.MaxActionPoints = 60;
        if (turns) sim.EnterTurnMode();
        return sim;
    }

    /// <summary>Everything that asks the functions, one call after the other.</summary>
    private static IEnumerable<Action<Simulation>> Course()
    {
        static Entity? Altar(Simulation s) => s.Entities.All.FirstOrDefault(e => e.Def.Name == "altar");
        yield return s => s.ActionsOn(s.Agents[0], Altar(s)!);
        yield return s => s.OrderInteract(s.Agents[0], Altar(s)!, "pray");
        for (int i = 0; i < 150; i++) yield return s => s.Step();
        yield return s => s.Interact(s.Agents[0], Altar(s)!, "pray");
        yield return s => s.OrderWork(s.Agents[0], "hum", new Int3(6, 1, 7));
        for (int i = 0; i < 150; i++) yield return s => s.Step();
    }

    private static readonly string[] Functions = { "label", "note", "refusal", "cost", "seconds", "points", "spots", "check", "effect" };

    public static IEnumerable<object[]> Cases => from f in Functions from turns in new[] { false, true } where f != "points" || turns select new object[] { f, turns };

    private static IEnumerable<int> Times(string which, bool turns)
    {
        int n = 0;
        var sim = Scene(turns);
        // Counted by trapping ever later times until one is not reached.
        for (; ; n = n < 4 ? n + 1 : n * 3)
        {
            bool reached = false;
            sim = Scene(turns);
            Trap(sim, which, n, () => reached = true);
            foreach (var call in Course()) call(sim);
            if (!reached) break;
            yield return n;
        }
        Assert.True(n > 0, $"{which} is never asked");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void AFileLoadedInOneOfThemIsLeftAsItIs(string which, bool turns)
    {
        var other = Scene(!turns);
        Trap(other, "", 0, () => { });
        other.OrderInteract(other.Agents[0], other.Entities.All.First(), "pray");
        Run(other, 40);
        byte[] file = Saved(other.World);
        foreach (int time in Times(which, turns))
        {
            var sim = Scene(turns);
            bool loaded = false;
            Trap(sim, which, time, () =>
            {
                loaded = true;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            });
            foreach (var call in Course())
            {
                call(sim);
                if (loaded) break;
            }
            Assert.True(loaded);
            Assert.True(file.AsSpan().SequenceEqual(Saved(sim.World)), $"{which} {time}: the loaded game was changed");
            Run(sim, 200);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void IfOneOfThemThrowsNothingIsDoneAndTheGameGoesOn(string which, bool turns)
    {
        foreach (int time in Times(which, turns))
        {
            var sim = Scene(turns);
            Trap(sim, which, time, () => throw new NotSupportedException());
            int failures = 0;
            foreach (var call in Course())
            {
                byte[]? before = sim.Tick == 0 ? Saved(sim.World) : null;
                try { call(sim); }
                catch (NotSupportedException)
                {
                    failures++;
                    if (before != null) Assert.True(before.AsSpan().SequenceEqual(Saved(sim.World)), $"{which} {time}: an order that failed changed something");
                }
            }
            Assert.Equal(1, failures);
            Assert.Null(sim.Agents[0].Job);
            byte[] save = Saved(sim.World);
            Assert.Equal(save, Saved(Load(save).World));
            Assert.True(sim.OrderInteract(sim.Agents[0], sim.Entities.All.First(), "pray"));
            Finish(sim, sim.Agents[0]);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheyMaySaveRemoveTheThingOrGiveOtherOrders(string which, bool turns)
    {
        foreach (int time in Times(which, turns))
        foreach (string what in new[] { "save", "remove", "stop", "move", "leave", "out", "endturn" })
        {
            var sim = Scene(turns);
            byte[]? save = null;
            int calls = 0, look = int.MaxValue;
            Trap(sim, which, time, () =>
            {
                look = calls + 2; // at the game right after it, and later now and then
                var a = sim.AgentById(0);
                switch (what)
                {
                    case "save": save = Saved(sim.World); break;
                    case "remove": foreach (var e in sim.Entities.All.ToArray()) sim.Entities.Remove(e); break;
                    case "stop": sim.Stop(a!); break;
                    case "move": sim.OrderMove(a!, new(5, 1, 3)); break;
                    case "leave": sim.Despawn(a!); break;
                    case "out": sim.TakeOut(a!); break;
                    case "endturn": sim.EndTurn(); break;
                }
            });
            foreach (var call in Course())
            {
                if (sim.Entities.Count == 0 || sim.AgentById(0) == null) sim.Step();
                else call(sim);
                calls++;
                if (calls != look - 1 && calls != look && calls % 50 != 0) continue;
                byte[] now = Saved(sim.World);
                Assert.True(now.AsSpan().SequenceEqual(Saved(Load(now).World)), $"{which} {time} {what}: loading changes it");
            }
            Assert.All(sim.Agents, a => Assert.Null(a.Job));
            if (save != null) Run(Load(save, s => Trap(s, "", 0, () => { })), 100);
        }
    }

    [Fact]
    public void StepsAllocateNothingForTermsNobodyNeeds()
    {
        var sim = Scene(false);
        Trap(sim, "", 0, () => { });
        sim.Entities.Changed += _ => { };
        Run(sim, 200);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(sim, 600);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void ThePreviewOfABuiltInVerbSaysWhatTryingItSays()
    {
        var random = new Random(5);
        int refused = 0, done = 0;
        for (int round = 0; round < 400; round++)
        {
            var w = Floor();
            var sim = NewSim(w);
            var store = w.Entities;
            var a = sim.Spawn("a", new(5, 1, 5));
            var other = sim.Spawn("b", new(6, 1, 5));
            a.CarrySlots = random.Next(1, 4);
            a.CarryCapacity = random.Next(1, 40);
            var things = new List<Entity> { store.Spawn("chest", new(5, 1, 6))!, store.Create("bag"), store.Create("coin"), store.Create("anvil"), store.Create("key") };
            foreach (var t in things)
            {
                if (random.Next(2) == 0) t.Set(StateKeys.Key, "k");
                if (t.Placement == EntityPlacement.Cells) continue;
                _ = random.Next(5) switch
                {
                    0 => store.GiveTo(a, t),
                    1 => store.GiveTo(other, t),
                    2 => store.PutInto(things[random.Next(2)], t),
                    _ => store.PlaceInCells(t, new(5, 1, 5)),
                };
            }
            if (random.Next(2) == 0) things[0].Set(StateKeys.Open, true);
            else if (random.Next(2) == 0) things[0].Set(StateKeys.Locked, true);
            var target = things[random.Next(things.Count)];
            var with = random.Next(2) == 0 ? things[random.Next(things.Count)] : null;
            var verb = target.Def.Verbs[random.Next(target.Def.Verbs.Count)].Name;
            if (!sim.CanReach(a, target)) continue;
            var shown = sim.ActionOn(a, target, verb, with);
            var result = sim.Interact(a, target, verb, with, out var why);
            Assert.Equal((shown.Possible, shown.Refusal), (result == InteractResult.Done, why));
            if (shown.Possible) done++; else refused++;
        }
        Assert.True(refused > 50 && done > 50, $"{refused} {done}");
    }

    // ---- verbs that are not even offered ----

    [Fact]
    public void AVerbCanBeHiddenFromAnAgentAndIsRefusedToItThen()
    {
        var sim = NewSim(Floor());
        Agent layman = sim.Spawn("layman", new(5, 1, 5)), priest = sim.Spawn("priest", new(4, 1, 6));
        priest.Initiative = 1;
        var altar = sim.Entities.Spawn("altar", new(5, 1, 6))!;
        var noPriest = new Reason("no priest");
        sim.Verbs.SetTerms("pray", new VerbTerms { Refusal = (_, use) => use.Agent.Initiative == 0 ? noPriest.Saying("only a priest may").Hiding() : Reason.None });
        sim.Verbs.SetTerms("inspect", new VerbTerms { Refusal = (_, _) => noPriest });
        string[] Offered(Agent agent) => sim.ActionsOn(agent, altar).Select(a => a.Verb).ToArray();
        Assert.Equal(new[] { "inspect", VerbNames.Use }, Offered(layman)); // refused only: shown
        Assert.Equal(new[] { "pray", "inspect", VerbNames.Use }, Offered(priest));
        layman.CanWork = false; // nor for another reason
        Assert.Equal(new[] { "inspect", VerbNames.Use }, Offered(layman));
        layman.CanWork = true;

        var about = sim.ActionOn(layman, altar, "pray");
        Assert.False(about.Possible);
        Assert.True(about.Refusal.Hidden);
        var order = sim.OrderInteract(layman, altar, "pray");
        Assert.Equal(noPriest, order.Why);
        Assert.Equal("only a priest may", order.Why.Text);
        Assert.Equal(InteractResult.Refused, sim.Interact(layman, altar, "pray", null, out var why));
        Assert.Equal(noPriest, why);

        // Also one that is hidden only when the work is under way.
        Reason told = default;
        sim.WorkFailed += (_, _, reason) => told = reason;
        Assert.True(sim.OrderInteract(priest, altar, "pray"));
        Run(sim, 5);
        priest.Initiative = 0;
        Run(sim, 100);
        Assert.Equal(noPriest, told);

        Assert.False(Reason.None.Hiding().IsNone); // hidden is always refused
    }
}
