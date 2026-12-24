using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>
/// The game is asked about doors in the middle of looking for a way and of walking, and may do then
/// what handlers may. Whatever it does to the agent holds: no order goes on for one that has left, stands
/// elsewhere or was told something else, and what is saved can be loaded.
/// </summary>
public class DoorTermsInterfereTests
{
    private static readonly Int3 Elsewhere = new(2, 1, 9), Beyond = new(14, 1, 7);

    public static IEnumerable<object[]> Cases()
    {
        foreach (string what in new[] { "despawn", "take out", "teleport", "stop", "order", "order work", "end turn", "change mode", "cannot work", "spend", "remove door", "wall up", "remove target" })
            foreach (string during in new[] { "move", "work", "group", "way", "way to work" })
                foreach (bool turns in new[] { false, true })
                    yield return new object[] { what, during, turns };
    }

    private static void Do(Simulation sim, Agent a, string what)
    {
        switch (what)
        {
            case "despawn": sim.Despawn(a); break;
            case "take out": sim.TakeOut(a); break;
            case "teleport": sim.Teleport(a, new(2, 1, 2)); break;
            case "stop": sim.Stop(a); break;
            case "order": sim.OrderMove(a, Elsewhere); break;
            case "order work": sim.OrderInteract(a, sim.Entities.All.First(e => e.Def.Name == "stove"), VerbNames.Toggle); break;
            case "end turn": sim.EndTurn(); break;
            case "change mode": if (sim.Mode == TimeMode.TurnBased) sim.LeaveTurnMode(); else sim.EnterTurnMode(); break;
            case "cannot work": a.CanWork = false; break;
            case "spend": sim.SpendActionPoints(a, 45); break;
            case "remove door": sim.Entities.Remove(sim.Entities.All.First(e => e.Def.Name == "door")); break;
            case "wall up": sim.World.SetSolid(new(WallX - 1, 1, DoorZ), sim.World.Materials.Id("stone")); break;
            case "remove target": sim.Entities.Remove(sim.Entities.All.First(e => e.Def.Name == "altar")); break;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WhatTheTermsForADoorDoToTheAgentHolds(string what, string during, bool turns)
    {
        // Asked for the n-th time: in the first search, in pricing the route, on the way, in opening the door.
        for (int time = 0; ; time++)
        {
            var w = Walled();
            var door = Door(w);
            door.Set(StateKeys.Key, "k");
            door.Set(StateKeys.Locked, true);
            var sim = NewSim(w);
            var a = sim.Spawn("a", new(7, 1, 5));
            sim.Spawn("b", new(3, 1, 12));
            foreach (var agent in sim.Agents) agent.MaxActionPoints = 60;
            var altar = w.Entities.Spawn("altar", new(14, 1, 5))!;
            w.Entities.Spawn("stove", new(5, 1, 9));
            var key = w.Entities.Create("key");
            key.Set(StateKeys.Key, "k");
            w.Entities.GiveTo(a, key);
            int asked = 0;
            bool armed = false, done = false;
            Reason Ask(Simulation s, VerbUse use)
            {
                if (!armed || done || use.Agent != a || asked++ < time) return Reason.None;
                done = true;
                Do(s, a, what);
                return Reason.None;
            }
            foreach (string verb in new[] { VerbNames.Open, VerbNames.Unlock }) sim.Verbs.SetTerms(verb, new VerbTerms { Refusal = Ask });
            sim.Entities.Changed += c => Assert.True(c.By is not { Present: false } || c.Entity == key, $"{c} by one who has left");
            if (turns) sim.EnterTurnMode();

            bool onTheWay = during.StartsWith("way");
            WorkOrder? before = null;
            if (!onTheWay && time % 2 == 1)
            {
                Assert.True(sim.OrderInteract(a, altar, "inspect")); // it had something to do already
                before = a.Job;
            }
            armed = !onTheWay;
            OrderResult result = during switch
            {
                "move" or "way" => sim.OrderMove(a, Beyond),
                "group" => sim.OrderGroupMove(new[] { a }, Beyond) == 1 ? OrderResult.Ok : Reason.Refused,
                _ => sim.OrderInteract(a, altar, "pray"),
            };
            if (onTheWay) Assert.True(result);
            else if (done)
            {
                if (what is "despawn" or "take out") Assert.Equal(during == "group" ? Reason.Refused : Reason.AgentAway, result.Why);
                if (what is "teleport" or "order" or "order work" && during != "group") Assert.Equal(Reason.Cancelled, result.Why);
                if (what == "remove target" && during == "work") Assert.Equal(Reason.TargetGone, result.Why);
                if (what == "cannot work" && during == "work")
                {
                    Assert.Equal(Reason.CannotWork, result.Why);
                    Assert.Same(before, a.Job); // refused: nothing has changed
                }
            }
            armed = true;

            for (int i = 0; i < 500; i++)
            {
                if (done && what is "despawn" or "take out" && !a.Present) Assert.True(a.Path == null && a.Work == null, $"time {time}, step {i}");
                if (i < 4 || i % 40 == 0)
                {
                    byte[] save = Saved(w);
                    Assert.Equal(save, Saved(Load(save).World));
                }
                if (what == "teleport" && done && i == 0 && !onTheWay) Assert.Equal(new Int3(2, 1, 2), a.Cell);
                if (i > 60 && !a.Moving && a.Work == null) break;
                sim.Step();
            }
            if (!done)
            {
                Assert.True(time > 0, "never asked");
                return;
            }
            Assert.False(a.Moving);
            Assert.True(a.ActionPoints >= 0);
            if (what == "teleport") Assert.Equal(new Int3(2, 1, 2), a.Cell);
            if (what == "order" && (during != "group" || !turns)) Assert.Equal(Elsewhere, a.Cell);
            if (what == "order work") Assert.True(sim.Entities.All.First(e => e.Def.Name == "stove").IsOn);
            time += time > 12 ? 5 : 0;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APreviewShowsNoWayForAnAgentThatHasGoneElsewhereMeanwhile(bool turns)
    {
        foreach (string what in new[] { "despawn", "take out", "teleport", "order", "change mode" })
        {
            var w = Walled();
            Door(w);
            var sim = NewSim(w);
            var a = sim.Spawn("a", new(7, 1, 5));
            sim.Spawn("b", new(3, 1, 12));
            bool armed = false;
            sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, _) =>
            {
                if (!armed) return Reason.None;
                armed = false;
                Do(s, a, what);
                return Reason.None;
            } });
            if (turns) sim.EnterTurnMode();
            armed = true;
            var answer = sim.PreviewMove(a, Beyond, out var route);
            Assert.Equal(what is "despawn" or "take out" ? Reason.AgentAway : Reason.Cancelled, answer.Why);
            Assert.Null(route);
        }
    }

    /// <summary>Agents that share a cell walk apart when turns begin, also through doors.</summary>
    [Fact]
    public void AgentsMakingRoomMayBeTakenAwayOrTheTurnsEndedAgain()
    {
        foreach (string what in new[] { "despawn", "take out", "teleport", "change mode" })
            for (int time = 0; time < 6; time++)
            {
                // A closet: whoever has to make room goes through its door.
                var w = Floor();
                ushort brick = w.Materials.Id("brick");
                for (int y = 1; y <= 3; y++)
                {
                    w.SetFace(new(5, y, 5), Axis.X, brick);
                    w.SetFace(new(5, y, 5), Axis.Z, brick);
                    w.SetFace(new(5, y, 6), Axis.Z, brick);
                    if (y == 3) w.SetFace(new(6, y, 5), Axis.X, brick);
                }
                Assert.NotNull(w.Entities.SpawnOnFace("door", new(6, 1, 5), Axis.X));
                var sim = NewSim(w);
                var agents = new[] { "a", "b", "c" }.Select(n => sim.Spawn(n, new(5, 1, 5))).ToArray();
                int asked = 0;
                sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, use) =>
                {
                    if (asked++ == time) Do(s, use.Agent, what);
                    return Reason.None;
                } });
                sim.EnterTurnMode();
                for (int i = 0; i < 100; i++)
                {
                    byte[] save = Saved(w);
                    Assert.Equal(save, Saved(Load(save).World));
                    sim.Step();
                }
                Assert.True(asked > time, "never asked");
                foreach (var agent in agents) Assert.True(agent.Present || (agent.Path == null && agent.Work == null));
                if (what == "change mode") Assert.Equal(TimeMode.RealTime, sim.Mode);
            }
    }

    private sealed class GoThere : Behaviour
    {
        public GoThere() { Priority = 10; }
        public override double Score(NpcBrain brain) => Priority;
        public override void Update(NpcBrain brain, double dt) => brain.MoveTo(Beyond + new Int3(0, 0, brain.Agent.Id * 2)); // each to a cell of its own
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnNpcMayBeTakenAwayWhileItLooksForItsWay(bool turns)
    {
        foreach (string what in new[] { "despawn", "take out", "teleport", "stop", "end turn", "change mode" })
            for (int time = 0; time < 8; time++)
            {
                var w = Walled();
                Door(w);
                var sim = NewSim(w);
                var npcs = sim.EnableNpcs(3);
                npcs.Register(new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new GoThere() } });
                var a = sim.Spawn("a", new(7, 1, 5));
                var other = sim.Spawn("other", new(6, 1, 9));
                foreach (var npc in new[] { a, other })
                {
                    npc.Team = sim.Factions.Define("guards");
                    npcs.Add(npc, npcs.ArchetypeNamed("guard")!);
                }
                int asked = 0;
                sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Refusal = (s, use) =>
                {
                    if (use.Agent == a && asked++ == time) Do(s, a, what);
                    return Reason.None;
                } });
                if (turns) sim.EnterTurnMode();
                for (int i = 0; i < 900; i++) sim.Step();
                if (time == 0) Assert.True(asked > 0, "never asked");
                Assert.True(a.Present || (a.Path == null && a.Work == null));
                // Nobody else is held up.
                Assert.True(other.Cell.X > WallX, $"{what} {time}: {other.Cell}");
            }
    }
}
