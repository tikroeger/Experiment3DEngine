using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>
/// Whatever a handler of any event does — load a file, save, fail — the rest of the call it
/// was raised in behaves: nothing touches a freshly loaded game, and a save made in the
/// middle holds what was still to come.
/// </summary>
public class AgentHandlerTests
{
    private static readonly string[] Events =
    {
        "WorkStarted", "WorkCompleted", "WorkFailed", "ScoopLanded", "Scooped", "Interacted", "AgentSpawned", "AgentLeft", "AgentTakenOut",
        "ModeChanged", "RoundStarted", "TurnStarted", "TurnEnded", "Moved", "Removed", "StateChanged", "Noise", "Spotted", "System", "Changed",
    };

    private static void Prepare(Simulation sim)
    {
        sim.Jobs.Register(new JobDef("dance")
        {
            Seconds = (_, _, _) => 0.1,
            Complete = (_, _, job) => job.UnitsDone < 2 ? JobResult.Continue : JobResult.Finished,
        });
        sim.EnableNpcs(3).Register(new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() } });
    }

    private static Simulation Start()
    {
        var w = Walled();
        Door(w);
        w.SetFill(new(6, 1, 12), w.Materials.Id("snow"), 90);
        w.Entities.Spawn("chest", new(8, 1, 16));
        w.Entities.Spawn("stove", new(8, 1, 20));
        var sim = NewSim(w);
        Prepare(sim);
        sim.RoundSettleSteps = 3;
        sim.Factions.Set(sim.Factions.Define("guards"), Factions.Player, Relation.Hostile);
        for (int i = 0; i < 5; i++)
        {
            var a = sim.Spawn($"p{i}", new(3, 1, 4 + 4 * i));
            for (int k = 0; k < 2; k++) w.Entities.GiveTo(a, w.Entities.Create("coin"));
        }
        var guard = sim.Spawn("guard", new(9, 1, 2));
        guard.Team = 1;
        sim.Npcs!.Add(guard, sim.Npcs.ArchetypeNamed("guard")!);
        sim.Npcs.BrainOf(guard)!.FaceCell(new(3, 1, 4));
        return sim;
    }

    private static Entity Of(Simulation sim, string type) => sim.Entities.All.First(e => e.Def.Name == type);

    /// <summary>A course of calls during which every event is raised. Steps are marked, since a save from inside one is not at a whole tick.</summary>
    private static IEnumerable<(bool Step, Action<Simulation> Call)> Course()
    {
        static Agent? A(Simulation s, int id) => s.AgentById(id);
        static (bool, Action<Simulation>) C(Action<Simulation> call) => (false, call);
        IEnumerable<(bool, Action<Simulation>)> Steps(int n) => Enumerable.Repeat<(bool, Action<Simulation>)>((true, s => s.Step()), n);

        yield return C(s => s.OrderMove(A(s, 0)!, new(14, 1, DoorZ)));
        yield return C(s => s.OrderShovel(A(s, 2)!, new(6, 1, 12)));
        yield return C(s => s.OrderInteract(A(s, 3)!, Of(s, "chest"), VerbNames.Open));
        yield return C(s => s.OrderWork(A(s, 4)!, "dance", new Int3(5, 1, 20)));
        foreach (var x in Steps(260)) yield return x;
        yield return C(s => s.Spawn("late", new(5, 1, 5)));
        foreach (int id in new[] { 1, 2, 3 })
        {
            int who = id;
            yield return C(s => s.OrderWork(A(s, who)!, "dance", new Int3(8, 1, 4 + who)));
        }
        yield return C(s => s.OrderGroupMove(s.Agents.Where(a => a.Id is 1 or 2).ToList(), new(5, 1, 8)));
        foreach (int id in new[] { 1, 2, 4 })
        {
            int who = id;
            yield return C(s => s.OrderInteract(A(s, who)!, Of(s, "stove"), VerbNames.Toggle));
        }
        yield return C(s => s.Entities.Remove(Of(s, "stove")));
        yield return C(s => s.OrderWork(A(s, 1)!, "dance", new Int3(8, 1, 4)));
        yield return C(s => s.OrderWork(A(s, 2)!, "dance", new Int3(8, 1, 8)));
        yield return C(s => s.EnterTurnMode());
        foreach (var x in Steps(40)) yield return x;
        yield return C(s => s.OrderWork(s.ActiveAgent!, "dance", s.ActiveAgent!.Cell + new Int3(3, 0, 0)));
        yield return C(s => s.EndTurn());
        yield return C(s => s.OrderWork(s.ActiveAgent!, "dance", s.ActiveAgent!.Cell + new Int3(1, 0, 0)));
        foreach (var x in Steps(60)) yield return x;
        yield return C(s => s.OrderWork(s.ActiveAgent!, "dance", s.ActiveAgent!.Cell + new Int3(3, 0, 0)));
        yield return C(s => s.LeaveTurns(s.ActiveAgent!));
        yield return C(s => s.JoinTurns(s.Agents.First(a => !a.TakesTurns)));
        yield return C(s => s.OrderWork(s.ActiveAgent!, "dance", s.ActiveAgent!.Cell + new Int3(3, 0, 0)));
        yield return C(s => s.Despawn(s.ActiveAgent!));
        yield return C(s => s.TakeOut(s.ActiveAgent!));
        for (int i = 0; i < 14; i++)
        {
            yield return C(s => { if (s.ActiveAgent is { Team: 0 }) s.EndTurn(); });
            foreach (var x in Steps(12)) yield return x;
        }
        yield return C(s => s.LeaveTurns(s.TurnOrder[^1]));
        yield return C(s => s.Bystanders = BystanderRule.CarryOn);
        yield return C(s => s.OrderWork(s.Agents.First(a => !a.TakesTurns), "dance", new Int3(5, 1, 20)));
        yield return C(s => s.Bystanders = BystanderRule.StandStill);
        yield return C(s => s.Despawn(s.Agents.First(a => a.Team == 0), CarriedThings.Remove));
        yield return C(s => s.LeaveTurnMode());
        yield return C(s => s.Despawn(s.Agents.First(a => a.Team == 0)));
        foreach (var x in Steps(10)) yield return x;
    }

    private static void Listen(Simulation sim, Action<string> told)
    {
        sim.WorkStarted += (_, _) => told("WorkStarted");
        sim.WorkCompleted += (_, _) => told("WorkCompleted");
        sim.WorkFailed += (_, _, _) => told("WorkFailed");
        sim.ScoopLanded += _ => told("ScoopLanded");
        sim.Scooped += (_, _) => told("Scooped");
        sim.Interacted += (_, _, _) => told("Interacted");
        sim.AgentSpawned += _ => told("AgentSpawned");
        sim.AgentLeft += _ => told("AgentLeft");
        sim.AgentTakenOut += (_, _) => told("AgentTakenOut");
        sim.ModeChanged += _ => told("ModeChanged");
        sim.RoundStarted += _ => told("RoundStarted");
        sim.TurnStarted += _ => told("TurnStarted");
        sim.TurnEnded += _ => told("TurnEnded");
        sim.Entities.Moved += _ => told("Moved");
        sim.Entities.Removed += _ => told("Removed");
        sim.Entities.StateChanged += (_, _) => told("StateChanged");
        sim.World.Changed += _ => told("Changed");
        sim.NoiseEmitted += _ => told("Noise");
        sim.Npcs!.TargetSpotted += (_, _) => told("Spotted");
        sim.AddSystem("probe", StepPhase.BeforeAgents, 0, _ => told("System"));
        sim.AddSystem("probe2", StepPhase.AfterAgents, 0, _ => told("System"));
    }

    private static int Count(string name)
    {
        var sim = Start();
        int n = 0;
        Listen(sim, e => { if (e == name) n++; });
        foreach (var (_, call) in Course()) call(sim);
        return n;
    }

    /// <summary>Some of the times an event is raised: the first few and others spread over the course.</summary>
    private static IEnumerable<int> Times(string name)
    {
        int n = Count(name);
        Assert.True(n > 0, $"{name} is never raised");
        return n <= 24 ? Enumerable.Range(0, n) : Enumerable.Range(0, 24).Select(i => (int)((long)i * n / 24));
    }

    public static IEnumerable<object[]> AllEvents => Events.Select(e => new object[] { e });

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void AFileLoadedInAHandlerIsLeftAsItIs(string name)
    {
        // Two files: one in the middle of a turn and full of orders, one from inside a handler of a turn ending.
        var files = new List<byte[]>();
        var other = Start();
        other.TurnEnded += _ => { if (files.Count == 1) files.Add(Saved(other.World)); };
        other.EnterTurnMode();
        other.OrderWork(other.ActiveAgent!, "dance", other.ActiveAgent!.Cell + new Int3(4, 0, 0));
        for (int i = 0; i < 20; i++) other.Step();
        files.Add(Saved(other.World));
        other.EndTurn();
        Assert.Equal(2, files.Count);

        foreach (int time in Times(name))
        foreach (byte[] file in files)
        {
            var sim = Start();
            int n = 0;
            bool loaded = false;
            Listen(sim, e =>
            {
                if (loaded || e != name || n++ != time) return;
                loaded = true;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
                Assert.True(file.AsSpan().SequenceEqual(Saved(sim.World)), $"{name} {time}: differs inside the handler");
            });
            int at = 0;
            foreach (var (_, call) in Course())
            {
                call(sim);
                if (loaded) break;
                at++;
            }
            Assert.True(loaded);
            Assert.True(file.AsSpan().SequenceEqual(Saved(sim.World)), $"{name} {time}: call {at} changed the loaded game");
            for (int i = 0; i < 30; i++) sim.Step();
            Assert.NotNull(sim.ActiveAgent);
        }
    }

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void ASaveMadeInAHandlerHoldsWhatIsStillToCome(string name)
    {
        foreach (int time in Times(name))
        {
            var sim = Start();
            int n = 0;
            byte[]? save = null;
            Listen(sim, e => { if (e == name && n++ == time) save = Saved(sim.World); });
            int at = 0;
            bool inStep = false;
            foreach (var (step, call) in Course())
            {
                call(sim);
                inStep = step || name == "System"; // one that runs between rounds is inside a step of the world
                if (save != null) break;
                at++;
            }
            var resumed = Load(save!, Prepare);
            resumed.RoundSettleSteps = 3;
            Assert.True(save.AsSpan().SequenceEqual(Saved(resumed.World)), $"{name} {time}: loading changes it");
            Assert.All(resumed.Entities.All, e => Assert.True(e.Placement != EntityPlacement.Held || resumed.AgentById(e.HolderId) != null, $"{name} {time}: held by nobody"));
            sim.Step();
            resumed.Step();
            // From inside a tick the rest of that tick is not made up for; everything else is.
            if (!inStep) Assert.True(Saved(sim.World).AsSpan().SequenceEqual(Saved(resumed.World)), $"{name} {time}: call {at} goes on differently");
            else Assert.Equal((sim.Mode, sim.Round, sim.ActiveAgent?.Id), (resumed.Mode, resumed.Round, resumed.ActiveAgent?.Id));
        }
    }

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void AFailingHandlerLeavesAGameThatGoesOn(string name)
    {
        foreach (int time in Times(name))
        {
            var sim = Start();
            int n = 0;
            Listen(sim, e => { if (e == name && n++ == time) throw new NotSupportedException(); });
            foreach (var (_, call) in Course())
            {
                try { call(sim); }
                catch (NotSupportedException) { break; }
            }
            Assert.True(n > time);
            byte[] save = Saved(sim.World);
            var resumed = Load(save, Prepare);
            Assert.True(save.AsSpan().SequenceEqual(Saved(resumed.World)), $"{name} {time}: loading changes it");
            Assert.All(sim.Entities.All, e => Assert.True(e.Placement != EntityPlacement.Held || sim.AgentById(e.HolderId) != null));
            sim.Step();
            if (sim.Mode != TimeMode.TurnBased) continue;
            // The turns go on, all round.
            int round = sim.Round;
            for (int i = 0; i < 4000 && sim.Round < round + 2; i++)
            {
                Assert.NotNull(sim.ActiveAgent);
                if (sim.ActiveAgent!.Team == 0) sim.EndTurn();
                sim.Step();
            }
            Assert.True(sim.Round >= round + 2, $"{name} {time}: stuck in round {sim.Round}");
        }
    }
}
