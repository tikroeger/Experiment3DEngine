using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>Reaction time, sightings, per-NPC parameters, gaits, control, stimuli, work and resets.</summary>
public class NpcRound3Tests
{
    private const double East = Math.PI / 2;  // facing +X
    private const double West = -Math.PI / 2; // facing -X

    private sealed class Scene
    {
        public required Simulation Sim;
        public required NpcDirector Npcs;
        public int Guards;
        public World World => Sim.World;

        public Agent Guard(string name, Int3 cell, NpcArchetype archetype, double facing = East)
        {
            var a = Sim.Spawn(name, cell);
            a.Team = Guards;
            a.Facing = facing;
            Npcs.Add(a, archetype);
            return a;
        }

        public void Run(double seconds, Action? eachTick = null)
        {
            int ticks = (int)Math.Round(seconds / Simulation.TickSeconds);
            for (int i = 0; i < ticks; i++)
            {
                Sim.Step();
                eachTick?.Invoke();
            }
        }

        public bool RunUntil(Func<bool> done, double maxSeconds)
        {
            int ticks = (int)Math.Round(maxSeconds / Simulation.TickSeconds);
            for (int i = 0; i < ticks; i++)
            {
                if (done()) return true;
                Sim.Step();
            }
            return done();
        }
    }

    private static Scene Flat(int size = 40, ulong seed = 7)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var scene = new Scene { Sim = sim, Npcs = sim.EnableNpcs(seed) };
        scene.Guards = sim.Factions.Define("guards");
        sim.Factions.Set(scene.Guards, Factions.Player, Relation.Hostile);
        return scene;
    }

    private static void WallX(World w, int x, int z0, int z1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int z = z0; z <= z1; z++)
            w.SetFace(new(x, y, z), Axis.X, brick);
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static NpcArchetype Hunter(double reaction, string name = "hunter") => new()
    {
        Name = name,
        ReactionSeconds = reaction,
        Behaviours = new Behaviour[] { new Idle(), new Pursue() },
    };

    // ---- reaction time ----

    [Theory]
    [InlineData(0.5, 30)]
    [InlineData(1.0, 60)]
    [InlineData(0.01, 1)]
    public void AnEnemyStandingNextToAGuardIsCaughtOnlyAfterTheReactionTime(double reaction, int atLeastTicks)
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(reaction));
        s.Sim.Spawn("thief", new(11, 1, 10));
        long spotted = -1, caught = -1;
        s.Npcs.TargetSpotted += (_, _) => spotted = s.Sim.Tick;
        s.Npcs.Caught += (_, _) => { if (caught < 0) caught = s.Sim.Tick; };

        Assert.True(s.RunUntil(() => caught >= 0, 5));
        Assert.True(spotted >= 0);
        Assert.True(caught - spotted >= atLeastTicks, $"spotted at {spotted}, caught at {caught}");
        Assert.True(caught - spotted <= atLeastTicks + 2 * guard.Speed + 12, $"spotted at {spotted}, caught at {caught}");
        Assert.False(s.Npcs.BrainOf(guard)!.Reacting);
    }

    [Fact]
    public void WithNoReactionTimeAnEnemyIsCaughtInTheTickItIsSpotted()
    {
        var s = Flat();
        s.Guard("guard", new(10, 1, 10), Hunter(0));
        s.Sim.Spawn("thief", new(11, 1, 10));
        long spotted = -1, caught = -1;
        s.Npcs.TargetSpotted += (_, _) => spotted = s.Sim.Tick;
        s.Npcs.Caught += (_, _) => { if (caught < 0) caught = s.Sim.Tick; };
        Assert.True(s.RunUntil(() => caught >= 0, 5));
        Assert.Equal(spotted, caught);
    }

    [Fact]
    public void WhileReactingAGuardIsAlertButStaysWhereItIs()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(2));
        var thief = s.Sim.Spawn("thief", new(16, 1, 10));
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.True(s.RunUntil(() => brain.Threat != null, 5));
        Assert.True(brain.Reacting);
        Assert.Equal(AlertLevel.Alert, brain.Alert);
        Assert.InRange(brain.Threat!.ReactionLeft, 1.8, 2.0);
        s.Run(1.5);
        Assert.True(brain.Reacting);
        Assert.Equal(new Int3(10, 1, 10), guard.Cell);
        Assert.False(guard.Moving);
        s.Run(1);
        Assert.False(brain.Reacting);
        Assert.True(guard.Moving || s.Npcs.IsAdjacent(guard, thief));
    }

    [Fact]
    public void InTurnBasedModeAnEnemySpottedOnAGuardsTurnIsNotCaughtOnThatTurn()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(0.5) with { Senses = new SenseConfig { AwarenessGain = 50 } });
        var thief = s.Sim.Spawn("thief", new(11, 1, 10));
        thief.Initiative = 1;
        var log = new List<string>();
        s.Sim.TurnStarted += a => log.Add($"turn {a.Name}");
        s.Npcs.TargetSpotted += (_, _) => log.Add("spotted");
        s.Npcs.Caught += (_, _) => log.Add("caught");
        s.Sim.EnterTurnMode();
        for (int round = 0; round < 3; round++)
        {
            Assert.Same(thief, s.Sim.ActiveAgent);
            s.Sim.EndTurn();
            Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == thief && log[^1] == "turn thief", 5));
        }
        int spotted = log.IndexOf("spotted"), caught = log.IndexOf("caught");
        Assert.True(spotted >= 0 && caught > spotted, string.Join(", ", log));
        Assert.Contains("turn guard", log.GetRange(spotted, caught - spotted)); // a turn started in between
    }

    [Fact]
    public void AGuardToldOfAnEnemyTakesItsReactionTimeToo()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(1), facing: West);
        var thief = s.Sim.Spawn("thief", new(20, 1, 10));
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.True(brain.Reveal(thief, thief.Cell));
        Assert.True(brain.Reacting);
        s.Run(0.8);
        Assert.False(guard.Moving);
        s.Run(0.6);
        Assert.True(guard.Moving);
        // Telling it again does not start the wait again.
        Assert.True(brain.Reveal(thief, thief.Cell));
        Assert.False(brain.Reacting);
    }

    [Fact]
    public void ReactionTimeLeftIsSavedExactly()
    {
        (Scene, Agent) Game(bool populate)
        {
            var s = Flat();
            s.Npcs.Register(Hunter(2));
            var guard = s.Sim.Spawn("guard", new(10, 1, 10));
            guard.Team = s.Guards;
            guard.Facing = East;
            s.Sim.Spawn("thief", new(16, 1, 10));
            if (populate) s.Npcs.Add(guard, s.Npcs.ArchetypeNamed("hunter")!);
            return (s, guard);
        }
        var (a, guardA) = Game(true);
        Assert.True(a.RunUntil(() => a.Npcs.BrainOf(guardA)!.Reacting, 5));
        a.Run(0.3);
        double left = a.Npcs.BrainOf(guardA)!.Threat!.ReactionLeft;
        Assert.InRange(left, 0.1, 1.9);

        var (b, guardB) = Game(false);
        WorldSerializer.LoadInto(b.World, new MemoryStream(Saved(a.World)));
        Assert.Equal(left, b.Npcs.BrainOf(guardB)!.Threat!.ReactionLeft);
        Assert.Equal(Saved(a.World), Saved(b.World));
    }
}
