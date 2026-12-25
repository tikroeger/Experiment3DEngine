using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>
/// As <see cref="DoorTermsInterfereTests"/>, with a lift on the way and doors at both of its stops: whatever the game
/// does to an agent when it is asked about a door holds, in looking for the way, boarding and going on at the top.
/// </summary>
public class MoverDoorTermsTests
{
    private static readonly Int3 Home = new(2, 1, 9), Start = new(4, 1, 5), Goal = new(12, 6, 5);

    /// <summary>The lift of <see cref="Lift"/> in a shaft that one gets into below only from x = 5 and above only from x = 8, through doors.</summary>
    private static Simulation Shaft(Action<Simulation>? prepare = null)
    {
        var (sim, _) = Lift();
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        // No more floor than is needed: every question is followed by another search for the way.
        w.SetSolidBox(new(9, 0, 0), new(23, 0, 23), MaterialTable.Air);
        w.SetSolidBox(new(0, 0, 17), new(8, 0, 23), MaterialTable.Air);
        w.SetSolidBox(new(13, 5, 0), new(20, 5, 20), MaterialTable.Air);
        w.SetSolidBox(new(8, 5, 8), new(12, 5, 20), MaterialTable.Air);
        foreach (int floor in new[] { 1, 6 })
            for (int y = floor; y <= floor + 1; y++)
            {
                for (int x = 6; x <= 7; x++)
                {
                    w.SetFace(new(x, y, 5), Axis.Z, brick);
                    w.SetFace(new(x, y, 7), Axis.Z, brick);
                }
                foreach (int x in new[] { 6, 8 })
                for (int z = 5; z <= 6; z++)
                    if (z != 5 || x != (floor == 1 ? 6 : 8)) w.SetFace(new(x, y, z), Axis.X, brick);
            }
        Assert.NotNull(w.Entities.SpawnOnFace("door", new(6, 1, 5), Axis.X));
        Assert.NotNull(w.Entities.SpawnOnFace("door", new(8, 6, 5), Axis.X));
        w.Entities.Spawn("stove", new(2, 1, 5));
        w.Entities.Spawn("stove", new(12, 6, 7)); // for those who go up to work
        prepare?.Invoke(sim);
        return sim;
    }

    private static Simulation Again(Simulation sim, Action<Simulation>? prepare = null)
    {
        var loaded = Load(Save(sim));
        prepare?.Invoke(loaded);
        return loaded;
    }

    private static OrderResult UpToWork(Simulation sim, Agent a) => sim.OrderInteract(a, sim.Entities.All.Last(e => e.Def.Name == "stove"), VerbNames.Toggle);

    private static void Do(Simulation sim, Agent a, string what)
    {
        switch (what)
        {
            case "stop": sim.Stop(a); break;
            case "home": sim.OrderMove(a, Home); break;
            case "same way": sim.OrderMove(a, Goal); break;
            case "same job": UpToWork(sim, a); break;
            case "to and fro": sim.OrderMove(a, sim.UnderWayTo(a) == Goal ? Home : Goal); break;
            case "work": sim.OrderInteract(a, sim.Entities.All.First(e => e.Def.Name == "stove"), VerbNames.Toggle); break;
            case "despawn": sim.Despawn(a); break;
            case "take out": sim.TakeOut(a); break;
            case "teleport": sim.Teleport(a, new(2, 1, 2)); break;
            case "spend": sim.SpendActionPoints(a, 1); break;
            case "wade": a.WadeBonus ^= 1; break;
            case "change mode": if (sim.Mode == TimeMode.TurnBased) sim.LeaveTurnMode(); else sim.EnterTurnMode(); break;
            case "remove lift": if (sim.Movers.Find("lift") is { } lift) sim.Movers.Remove(lift); break;
            default: throw new ArgumentException(what);
        }
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("home")]
    [InlineData("work")]
    [InlineData("despawn")]
    [InlineData("take out")]
    [InlineData("teleport")]
    [InlineData("change mode")]
    [InlineData("remove lift")]
    public void WhatTheTermsDoToAnAgentOnItsWayToALiftHolds(string what)
    {
        int most = 0;
        for (int time = 0; time < 400; time++) // at the n-th question, from the order to the door at the top
        {
            int asked = 0;
            bool done = false, above = false;
            var sim = Shaft();
            var a = sim.Spawn("a", Start);
            a.MaxActionPoints = 60;
            sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, _) =>
            {
                if (done || asked++ < time) return Reason.None;
                done = true;
                above = a.Cell.Y > 1;
                Do(s, a, what);
                return Reason.None;
            } });
            var failed = new List<Reason>();
            sim.Movers.TripFailed += (_, _, why) => failed.Add(why);
            var answer = sim.OrderMove(a, Goal);
            bool inOrder = done;
            if (inOrder && what != "remove lift" && !(what == "stop" && answer))
                Assert.Equal(what is "despawn" or "take out" ? Reason.AgentAway : Reason.Cancelled, answer.Why);
            for (int i = 0; i < 900; i++)
            {
                if (done && what is "despawn" or "take out" && !a.Present) Assert.True(a.Path == null && a.Work == null && sim.Movers.TripOf(a) == null);
                // (Until it is asked every run is the same as the first.)
                if ((i % 60 == 0 && (done || time == 0)) || (done && most < time)) Assert.Equal(Save(sim), Save(Again(sim)));
                if (done) most = time;
                if (i > 60 && sim.UnderWayTo(a) == null && a.Work == null && a.Path == null) break;
                sim.Step();
            }
            if (!done) break;
            string at = $"{what}, question {time}, {(inOrder ? "in the order" : "on the way")}: {a.Cell}";
            Assert.False(a.Moving, at);
            Assert.True(sim.Movers.TripOf(a) == null, at);
            if (what == "home") Assert.True(a.Cell == Home, at);
            // (Nobody rides to work: from above that order is refused.)
            if (what == "work" && !above) Assert.True(sim.Entities.All.First(e => e.Def.Name == "stove").IsOn, at);
            if (what == "teleport") Assert.True(a.Cell == new Int3(2, 1, 2), at);
            if (what is "home" or "work" or "teleport" or "despawn" or "take out") Assert.True(failed.Count == 0, at);
            if (what is "stop" && !inOrder) Assert.True(a.Cell != Goal, at);
        }
        Assert.InRange(most, 4, 398); // it has been asked, and no more often than was tried
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APreviewWithALiftShowsNothingToAnAgentThatHasGoneElsewhereMeanwhile(bool turns)
    {
        foreach (string what in new[] { "despawn", "take out", "teleport", "home", "change mode" })
            for (int time = 0, asked = 1; asked > time; time++)
            {
                var sim = Shaft();
                var a = sim.Spawn("a", Start);
                sim.Spawn("b", new(3, 1, 12));
                if (turns) sim.EnterTurnMode();
                asked = 0;
                sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, _) =>
                {
                    if (asked++ == time) Do(s, a, what);
                    return Reason.None;
                } });
                var answer = sim.PreviewMove(a, Goal, out var route);
                if (asked <= time)
                {
                    Assert.True(time > 0, "never asked");
                    Assert.Same(sim.Movers.Find("lift"), route!.Ride!.Mover);
                    continue;
                }
                Assert.Equal(what is "despawn" or "take out" ? Reason.AgentAway : Reason.Cancelled, answer.Why);
                Assert.Null(route);
            }
    }

    /// <summary>A step that never ends fails the test, and does not hang all of them.</summary>
    private static void WithinAMinute(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "a step does not end");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    public static IEnumerable<object[]> Always()
    {
        foreach (string what in new[] { "stop", "home", "same way", "same job", "to and fro", "work", "despawn", "take out", "teleport", "spend", "wade", "change mode", "remove lift" })
            foreach (bool refuses in new[] { false, true })
                foreach (string from in new[] { "the order", "below", "the ride" })
                    foreach (bool toWork in new[] { false, true })
                        yield return new object[] { what, refuses, from, toWork };
    }

    [Theory]
    [MemberData(nameof(Always))]
    public void AStepAtTheDoorOfALiftEndsWhateverTheTermsDoAtEveryQuestion(string what, bool refuses, string from, bool toWork) => WithinAMinute(() =>
    {
        int asked = 0;
        void Prepare(Simulation sim)
        {
            bool busy = false;
            int inStep = 0;
            long step = -1;
            sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, use) =>
            {
                if (busy || !s.Entities.All.Any(e => e.Get("armed").AsBool)) return Reason.None;
                if (step != s.Tick) (step, inStep) = (s.Tick, 0);
                asked++;
                Assert.True(++inStep < 5000, "asked without end in one step");
                busy = true;
                try { Do(s, use.Agent, what); }
                finally { busy = false; }
                return refuses ? new Reason("trap") : Reason.None;
            } });
        }

        var sim = Shaft(Prepare);
        var a = sim.Spawn("a", Start);
        var other = sim.Spawn("other", new(3, 1, 12));
        var lift = sim.Movers.Find("lift")!;
        var stove = sim.Entities.All.First(e => e.Def.Name == "stove");
        if (from == "the order") stove.Set("armed", true);
        var upstairs = sim.Entities.All.Last(e => e.Def.Name == "stove");
        if (toWork) UpToWork(sim, a);
        else sim.OrderMove(a, Goal);
        if (from == "the ride") Until(sim, () => !lift.InGrid);
        stove.Set("armed", true);
        int still = 0;
        for (int i = 0; i < 700; i++)
        {
            if (i is 0 or 1 or 2 or 5 or 20 or 60 or 120 or 200 or 300)
            {
                var original = Again(sim, Prepare);
                var resumed = Again(sim, Prepare);
                for (int k = 0; k < 40; k++)
                {
                    original.Step();
                    resumed.Step();
                    if (k == 11) resumed = Again(resumed, Prepare);
                }
                Assert.Equal(Save(original), Save(resumed));
            }
            sim.Step();
            // It has come to rest, and so has the lift: nothing is asked any more.
            still = !a.Moving && a.Work == null && sim.Movers.TripOf(a) == null && (lift.InGrid || sim.Movers.Find("lift") == null) ? still + 1 : 0;
            if (still > 60) break;
        }
        if (what == "home") Assert.Equal(Home, a.Cell);
        if (what == "teleport") Assert.Equal(new Int3(2, 1, 2), a.Cell);
        if (what is "despawn" or "take out") Assert.False(a.Present);
        if (what == "same way" || (what == "spend" && !refuses && !toWork)) Assert.True(a.Cell == Goal || (what == "spend" && from != "below") || refuses, $"{a.Cell}");
        if (what == "same job" && !refuses) Assert.True(upstairs.IsOn, $"{a.Cell}");
        if (what is not ("same job" or "spend" or "wade") && from != "the ride") Assert.False(upstairs.IsOn);
        if (what is not ("to and fro" or "wade" or "spend" or "change mode")) Assert.Null(a.Job);
        if (what is "stop" or "home" or "work" or "teleport" or "despawn" or "take out")
        {
            Assert.False(a.Moving);
            Assert.Null(sim.Movers.TripOf(a));
        }
        // Nor is it asked again and again for as long as it goes on, also of one that waits at the door it is refused.
        Assert.InRange(asked, 0, 2000);
        // Nobody else is held up.
        stove.Set("armed", false);
        if (sim.Mode == TimeMode.TurnBased) sim.LeaveTurnMode();
        Assert.True(sim.OrderMove(other, new(3, 1, 16)));
        Run(sim, 200);
        Assert.Equal(new Int3(3, 1, 16), other.Cell);
    });

    [Fact]
    public void WhoWaitsAtADoorItIsRefusedAsksOnlyNowAndThenAndGetsOnSoonAfterItIsAllowed()
    {
        bool shut = true;
        int asked = 0;
        var sim = Shaft(s => s.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (_, _) => { asked++; return shut ? new Reason("shut") : Reason.None; } }));
        var a = sim.Spawn("a", new(3, 1, 5));
        shut = false;
        Assert.True(UpToWork(sim, a));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Waiting || a.AtDoor || a.Cell.X == 5);
        shut = true;
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Waiting);
        asked = 0;
        Run(sim, 200);
        Assert.Equal(TripStage.Waiting, sim.Movers.TripOf(a)?.Stage);
        Assert.InRange(asked, 10, 21 * 12); // it was twelve in each tick
        shut = false;
        Until(sim, () => sim.Movers.TripOf(a)?.Stage != TripStage.Waiting, 12);
        Until(sim, () => a.Job == null, 3000);
        Assert.True(sim.Entities.All.Last(e => e.Def.Name == "stove").IsOn);
    }

    [Theory]
    [InlineData(3.2f)]
    [InlineData(200f)]
    [InlineData(100000f)]
    public void WhoRidesThroughDoorsAtAnySpeedIsNotTakenForOneThatGoesNowhere(float speed)
    {
        var sim = Shaft();
        var lift = sim.Movers.Find("lift")!;
        // Doors shut behind everybody, at once.
        sim.Entities.StateChanged += (e, key) => { if (key == StateKeys.Open && e.IsOpen) sim.Entities.Get(e.Id)!.Set("shut", sim.Tick + 40); };
        var agents = Enumerable.Range(0, 4).Select(i => sim.Spawn($"a{i}", new(1 + i % 2, 1, 12 + i))).ToArray();
        foreach (var a in agents) a.Speed = speed;
        var failed = new List<Reason>();
        sim.Movers.TripFailed += (_, _, why) => failed.Add(why);
        sim.WorkFailed += (_, _, why) => failed.Add(why);
        for (int round = 0; round < 3; round++)
            foreach (bool up in new[] { true, false })
            {
                var goals = agents.Select((_, i) => up ? new Int3(12, 6, 3 + i) : new Int3(2, 1, 12 + i)).ToArray();
                for (int i = 0; i < agents.Length; i++) Assert.True(sim.OrderMove(agents[i], goals[i]));
                for (int k = 0; k < 6000 && agents.Where((a, i) => a.Cell != goals[i] || a.Moving).Any(); k++)
                {
                    sim.Step();
                    foreach (var door in sim.Entities.All.Where(e => e.Def.Name == "door" && e.IsOpen && e.Get("shut").AsNumber <= sim.Tick).ToArray()) door.Set(StateKeys.Open, false);
                }
                for (int i = 0; i < agents.Length; i++) Assert.Equal(goals[i], agents[i].Cell);
            }
        Assert.Empty(failed);
    }
}
