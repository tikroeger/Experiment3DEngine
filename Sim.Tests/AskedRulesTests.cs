using Sim;
using static Sim.Tests.AgentLeavingTests;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>A game's functions that only answer a question (World.Ask): no file is loaded while one of them is asked.</summary>
public class AskedRulesTests
{
    private static readonly string[] Ways = { "lock", "way", "terms" };

    /// <summary>Three people and a locked door, with a job each; one of the rules does something when it is asked for the n-th time.</summary>
    private static Simulation Scene(string rule, int time, Action<Simulation> act)
    {
        var w = Walled();
        Door(w).Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        for (int i = 0; i < 3; i++) sim.OrderInteract(sim.Spawn("p" + i, new(8 - i, 1, 3 + i)), w.Entities.Spawn("altar", new(4 + i, 1, 15))!, "pray");
        int n = 0;
        void Asked(string which) { if (which == rule && n++ == time) act(sim); }
        w.Entities.UnlockRule = (_, _) => { Asked("lock"); return true; };
        sim.WayCost = (_, _) => { Asked("way"); return 0; };
        sim.Verbs.SetTerms(VerbNames.Unlock, new VerbTerms { Refusal = (_, _) => { Asked("terms"); return Reason.None; } });
        return sim;
    }

    [Fact]
    public void A_group_is_ordered_or_the_load_is_refused_but_no_game_is_left_half_changed()
    {
        byte[] file = Saved(NewSim(Floor()).World);
        foreach (string rule in Ways)
        {
            int tried = 0;
            for (int time = 0; time < 400; time += rule == "way" ? 37 : 1)
            {
                bool tries = false;
                var sim = Scene(rule, time, s => { tries = true; WorldSerializer.LoadInto(s.World, new MemoryStream(file)); });
                int loads = sim.World.LoadCount;
                var given = sim.Agents.Select(a => a.Work).ToList();
                var told = new List<string>();
                sim.WorkFailed += (a, _, why) => told.Add(a.Name + why.Name);
                Exception? error = Record.Exception(() => sim.OrderGroupMove(sim.Agents.ToList(), new(14, 1, 5)));
                Assert.Equal(loads, sim.World.LoadCount);
                Assert.Equal(3, sim.Agents.Count);
                if (!tries) { Assert.Null(error); break; }
                tried++;
                Assert.IsType<InvalidOperationException>(error);
                // Those before the one it was asked for go, and everybody hears of the jobs they have left; the others go on with theirs.
                for (int i = 0; i < 3; i++)
                {
                    var a = sim.Agents[i];
                    bool goes = a.Work == null;
                    Assert.True(goes || a.Work == given[i]);
                    Assert.Equal(goes ? 1 : 0, told.Count(t => t == a.Name + Reason.Replaced.Name));
                }
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file)); // and it is not stuck like that
                Assert.Equal(file, Saved(sim.World));
            }
            Assert.True(tried > 2, $"{rule}: {tried}");
        }
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("way")]
    public void Whoever_walks_when_it_is_refused_stops_and_the_others_go_on(string rule)
    {
        byte[] file = Saved(NewSim(Floor()).World);
        var w = Walled();
        Door(w).Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        Agent a = sim.Spawn("a", new(4, 1, 5)), b = sim.Spawn("b", new(4, 1, 12));
        bool loads = false;
        void Asked(Agent who, string which) { if (loads && who == a && which == rule) WorldSerializer.LoadInto(w, new MemoryStream(file)); }
        w.Entities.UnlockRule = (who, _) => { Asked(who, "lock"); return true; };
        sim.WayCost = (who, _) => { Asked(who, "way"); return 0; };
        Assert.True(sim.OrderMove(a, new(12, 1, 5)));
        Assert.True(sim.OrderMove(b, new(4, 1, 20)));
        for (int i = 0; i < 5; i++) sim.Step();
        loads = true;
        int failures = 0;
        for (int i = 0; i < 400; i++)
        {
            try { sim.Step(); }
            catch (InvalidOperationException) { failures++; }
        }
        Assert.Equal(1, failures);
        Assert.Equal(new Int3(4, 1, 20), b.Cell);
        Assert.False(a.Moving);
        Assert.True(a.Cell.X < WallX);
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("push")]
    [InlineData("step over")]
    [InlineData("weigh")]
    public void The_rules_that_are_not_about_ways_only_answer_too(string which)
    {
        var sim = new Simulation(TrapTests.Room());
        var a = sim.Spawn("a", new(3, 1, 3));
        var plate = sim.Entities.Spawn("plate", new(6, 1, 3))!;
        var barrel = sim.Entities.Spawn("barrel", new(3, 1, 4), 1)!;
        var coin = sim.Entities.Create("coin");
        Assert.True(sim.Entities.GiveTo(a, coin));
        byte[] file = Saved(sim.World);
        int loads = sim.World.LoadCount;
        bool fails = true;
        T Loads<T>(string who, T answer)
        {
            if (who == which && fails) WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            return answer;
        }
        sim.Flights.ThrowSpeed = (_, _) => Loads("throw", 9000);
        sim.PushSpeed = (_, _) => Loads("push", 1000);
        sim.Traps.StepsOver = (_, _) => Loads("step over", false);
        sim.Traps.BodyWeight = _ => Loads("weigh", 70);
        void Use()
        {
            if (which == "throw") Assert.True(sim.OrderThrow(a, coin, new Int3(8, 1, 3)));
            else if (which == "push") Assert.True(sim.OrderInteract(a, barrel, VerbNames.Push));
            else Assert.True(sim.OrderMove(a, plate.Cell));
            for (int i = 0; i < 200; i++) sim.Step();
        }
        Assert.Throws<InvalidOperationException>(Use);
        Assert.Equal(loads, sim.World.LoadCount);
        Assert.True(plate.Alive && barrel.Alive && a.Present);
        fails = false;
        Use(); // and nothing is stuck
    }

    [Theory]
    [InlineData("unlocked")]
    [InlineData("rule")]
    [InlineData("cost")]
    [InlineData("funds")]
    public void What_building_asks_only_answers_too(string which)
    {
        var sim = PlantWorld.New();
        var b = sim.Building;
        byte[] file = Saved(sim.World);
        bool fails = true;
        T Loads<T>(string who, T answer)
        {
            if (who == which && fails) WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            return answer;
        }
        b.Unlocked = (_, _) => Loads("unlocked", true);
        b.Rule = (_, _) => Loads("rule", Reason.None);
        b.CostOf = (_, _) => Loads("cost", new GoodsAmount[] { new("plate", 1) });
        b.Funds = new Purse(() => Loads("funds", 9L));
        int loads = sim.World.LoadCount;
        var order = new BuildOrder(new BuildItem("sofa", new(9, 1, 9)));
        Assert.Throws<InvalidOperationException>(() => b.Check(order));
        Assert.Throws<InvalidOperationException>(() => b.Build(order));
        Assert.Equal((loads, 0), (sim.World.LoadCount, sim.Entities.Count));
        fails = false;
        Assert.True(b.Build(order).Ok);
        fails = true;
        if (which == "cost") Assert.Throws<InvalidOperationException>(() => b.TakeDown(b.At(new(9, 1, 9))));
        Assert.Equal((loads, 1), (sim.World.LoadCount, sim.Entities.Count));
    }

    private sealed class Purse(Func<long> has) : IBuildFunds
    {
        public long Has(int player, string good) => has();
        public void Take(int player, string good, int count) { }
        public int Give(int player, string good, int count) => count;
    }

    [Fact]
    public void What_a_ride_costs_is_only_answered_too()
    {
        var (sim, _) = MoverTestWorld.Lift();
        var a = sim.Spawn("a", new(4, 1, 5));
        sim.EnterTurnMode();
        byte[] file = Saved(sim.World);
        int loads = sim.World.LoadCount;
        bool fails = true;
        sim.Movers.InTurns.RidePoints = (_, _) =>
        {
            if (fails) WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            return 1;
        };
        Assert.Throws<InvalidOperationException>(() => sim.OrderMove(a, new(12, 6, 5)));
        Assert.Equal((loads, false), (sim.World.LoadCount, a.Moving));
        fails = false;
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        fails = true; // it is asked again when the lift is called
        int failures = 0;
        for (int i = 0; i < 600; i++)
        {
            try { sim.Step(); }
            catch (InvalidOperationException) { failures++; fails = false; }
        }
        Assert.Equal((1, loads), (failures, sim.World.LoadCount));
    }

    [Fact]
    public void A_rule_that_has_itself_asked_again_without_end_is_told_so()
    {
        var w = Walled();
        Door(w).Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(4, 1, 5));
        w.Entities.UnlockRule = (who, _) => sim.PathCost(who, new(14, 1, 5)) != null;
        Assert.Throws<InvalidOperationException>(() => sim.OrderMove(a, new(12, 1, 5)));
        w.Entities.UnlockRule = null;
        sim.WayCost = (who, _) => Nav.FindPath(w, who.Cell, new(8, 1, 8), mover: who)?.Count ?? 0;
        Assert.Throws<InvalidOperationException>(() => sim.OrderMove(a, new(8, 1, 5)));
        sim.WayCost = null;
        Assert.True(sim.OrderMove(a, new(8, 1, 5)));
    }
}
