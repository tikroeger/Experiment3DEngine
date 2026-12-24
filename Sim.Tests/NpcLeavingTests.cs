using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>NPCs when agents leave and files are loaded in the middle of what they tell.</summary>
public class NpcLeavingTests
{
    private static readonly NpcArchetype Guard = new()
    {
        Name = "guard",
        Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() },
    };
    private static readonly NpcArchetype Deaf = new()
    {
        Name = "short-sighted",
        Behaviours = new Behaviour[] { new Idle(), new Investigate() },
        Senses = new SenseConfig { ViewRange = 1 },
    };
    private static readonly NpcArchetype Companion = new()
    {
        Name = "companion",
        Behaviours = new Behaviour[] { new Idle(), new Follow(), new Acknowledge() },
    };

    private static void Setup(Simulation sim)
    {
        var npcs = sim.EnableNpcs(3);
        npcs.Register(Guard);
        npcs.Register(Deaf);
        npcs.Register(Companion);
    }

    private static Simulation Start()
    {
        var sim = NewSim(Floor());
        Setup(sim);
        sim.Factions.Set(sim.Factions.Define("guards"), Factions.Player, Relation.Hostile);
        return sim;
    }

    private static Agent Npc(Simulation sim, NpcArchetype kind, Int3 cell, NpcParameters? parameters = null)
    {
        var agent = sim.Spawn(kind.Name, cell);
        agent.Team = 1;
        sim.Npcs!.Add(agent, kind, parameters);
        return agent;
    }

    private static void SameFrom(Simulation sim, int steps)
    {
        var copy = Load(Saved(sim.World), Setup);
        for (int i = 0; i < steps; i++)
        {
            sim.Step();
            copy.Step();
        }
        Assert.Equal(Saved(sim.World), Saved(copy.World));
    }

    [Theory]
    [InlineData("emitted", false)]
    [InlineData("heard", false)]
    [InlineData("heard", true)]
    [InlineData("alert", false)]
    [InlineData("spotted", true)]
    [InlineData("behaviour", true)]
    [InlineData("caught", true)]
    public void ALoadInAnNpcEventLeavesTheFile(string which, bool turns)
    {
        // A file in which things are under way: a turn, a noise waiting.
        var other = Start();
        Npc(other, Guard, new(5, 1, 5));
        other.Spawn("x", new(5, 1, 12));
        if (turns) other.EnterTurnMode();
        for (int i = 0; i < 9; i++) other.Step();
        other.EmitNoise(new Vec3d(8, 1, 8), 20);
        byte[] file = Saved(other.World);

        foreach (bool look in new[] { false, true })
        {
            var sim = Start();
            Npc(sim, Guard, new(12, 1, 5));
            var a = sim.Spawn("a", new(12, 1, 12));
            a.FootstepLoudness = 20;
            bool done = false;
            void Do()
            {
                if (done) return;
                done = true;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
                if (look) _ = sim.Npcs!.Brains.Count;
            }
            var npcs = sim.Npcs!;
            if (which == "emitted") sim.NoiseEmitted += _ => Do();
            if (which == "heard") npcs.NoiseHeard += (_, _, _) => Do();
            if (which == "alert") npcs.AlertChanged += (_, _, _) => Do();
            if (which == "spotted") npcs.TargetSpotted += (_, _) => Do();
            if (which == "behaviour") npcs.BehaviourChanged += (_, _, _) => Do();
            if (which == "caught") npcs.Caught += (_, _) => Do();

            if (turns) sim.EnterTurnMode();
            else sim.OrderMove(a, new(12, 1, 20));
            if (which == "heard" && turns) sim.EmitNoise(new Vec3d(12, 1, 12), 20);
            for (int i = 0; i < 2000 && !done; i++)
            {
                if (turns && sim.ActiveAgent == a) sim.EndTurn();
                if (!done) sim.Step();
            }
            Assert.True(done);
            Assert.Equal(file, Saved(sim.World));
        }
    }

    [Fact]
    public void ANoiseWhoseHandlerLoadsAFileIsNotHeardInTheLoadedGame()
    {
        var sim = Start();
        var a = sim.Spawn("a", new(5, 1, 5));
        byte[] file = Saved(sim.World);
        sim.NoiseEmitted += _ => WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        sim.EmitNoise(new Vec3d(5, 1, 5), 9, a);
        Assert.Equal(file, Saved(sim.World));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInterestInSomebodyWhoLeftWhileBeingHeardIsSavedAsItIs(bool forGood)
    {
        var sim = Start();
        var first = Npc(sim, Deaf, new(5, 1, 5));
        var second = Npc(sim, Deaf, new(7, 1, 5));
        var walker = sim.Spawn("walker", new(5, 1, 9));
        walker.FootstepLoudness = 20;
        int heard = 0;
        sim.Npcs!.NoiseHeard += (_, noise, _) =>
        {
            if (noise.Source != walker || heard++ > 0) return;
            if (forGood) sim.Despawn(walker); else sim.TakeOut(walker);
        };
        sim.OrderMove(walker, new(9, 1, 9));
        for (int i = 0; i < 200 && heard == 0; i++) sim.Step();
        if (forGood)
        {
            Assert.Equal(1, heard); // the steps of nobody are heard by nobody
            Assert.Null(sim.Npcs.BrainOf(first)!.Interest);
            Assert.Null(sim.Npcs.BrainOf(second)!.Interest);
        }
        SameFrom(sim, 30);

        sim.Npcs.BrainOf(first)!.SetInterest(new(9, 1, 9), InterestKind.Oddity, walker);
        Assert.Equal(forGood, sim.Npcs.BrainOf(first)!.Interest!.Source == null);
        SameFrom(sim, 30);
    }

    [Fact]
    public void AnEnemyWhoLeavesAsItIsSpottedIsNeitherSightedNorShoutedAbout()
    {
        var sim = Start();
        Npc(sim, Guard, new(5, 1, 5));
        Npc(sim, Guard, new(7, 1, 5));
        sim.Spawn("a", new(6, 1, 9));
        int spotted = 0;
        sim.Npcs!.TargetSpotted += (_, target) => { spotted++; sim.Despawn(target); };
        sim.Npcs.TargetSighted += (_, target, _) => Assert.Fail($"sighted {target.Name}, who is gone");
        sim.NoiseEmitted += noise => Assert.NotEqual(NoiseKind.Alarm, noise.Kind);
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(1, spotted);
        SameFrom(sim, 30);
    }

    [Fact]
    public void NpcsGoOnAsBeforeWhenSomebodyOfALowerIdHasLeft()
    {
        var sim = Start();
        var gone = sim.Spawn("gone", new(1, 1, 1));
        var guard = Npc(sim, Guard, new(5, 1, 5));
        var leader = Npc(sim, Deaf, new(20, 1, 20));
        var companion = Npc(sim, Companion, new(18, 1, 20), new NpcParameters { Leader = leader, Subject = leader });
        var intruder = sim.Spawn("intruder", new(6, 1, 11));
        sim.Npcs!.SetGait(leader, Gait.Sneak);
        sim.Despawn(gone);
        Assert.Equal(Gait.Walk, sim.Npcs.GaitOf(gone));
        for (int i = 0; i < 300 && sim.Npcs.BrainOf(guard)!.Threat == null; i++) sim.Step();
        Assert.Same(intruder, sim.Npcs.BrainOf(guard)!.Threat!.Target);

        var copy = Load(Saved(sim.World), Setup);
        foreach (var s in new[] { sim, copy })
        {
            var npcs = s.Npcs!;
            Assert.Equal(3, npcs.Brains.Count);
            Assert.Same(s.AgentById(intruder.Id), npcs.BrainOf(s.AgentById(guard.Id)!)!.Threat!.Target);
            var parameters = npcs.BrainOf(s.AgentById(companion.Id)!)!.Parameters;
            Assert.Same(s.AgentById(leader.Id), parameters.Leader);
            Assert.Same(s.AgentById(leader.Id), parameters.Subject);
            Assert.Equal(Gait.Sneak, npcs.GaitOf(s.AgentById(leader.Id)!));
        }
        SameFrom(sim, 200);

        // Then the leader leaves as well: whoever followed it goes by what its archetype says, here nobody.
        sim.Despawn(leader);
        var left = sim.Npcs.BrainOf(companion)!;
        Assert.Null(left.Parameters.Leader);
        Assert.Null(left.Parameters.Subject);
        left.Parameters = new NpcParameters { Leader = leader, Subject = intruder };
        Assert.Null(left.Parameters.Leader);
        Assert.Same(intruder, left.Parameters.Subject);
        SameFrom(sim, 200);
    }

    /// <summary>A turn of an NPC is long: it looks, thinks, walks, thinks again. Wherever it is saved, it goes on from there.</summary>
    [Fact]
    public void ASaveAnywhereInTheTurnsOfNpcsContinues()
    {
        var sim = Start();
        Npc(sim, Guard, new(5, 1, 5));
        Npc(sim, Deaf, new(15, 1, 5));
        var a = sim.Spawn("a", new(8, 1, 16));
        sim.EnterTurnMode();
        int inTurn = 0;
        for (int i = 0; i < 400; i++)
        {
            if (sim.ActiveAgent == a)
            {
                if (i % 3 == 0) sim.EmitNoise(new Vec3d(12, 1, 9), 15);
                sim.EndTurn();
            }
            else if (sim.ActiveAgent != null) inTurn++;
            var copy = Load(Saved(sim.World), Setup);
            sim.Step();
            copy.Step();
            Assert.True(Saved(sim.World).AsSpan().SequenceEqual(Saved(copy.World)), $"tick {i}, round {sim.Round}");
        }
        Assert.True(inTurn > 100 && sim.Round > 2, $"{inTurn} ticks in turns of NPCs, round {sim.Round}");
    }
}
