using Sim;
using Sim.Ai;
using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// Every place where the AI calls out to the game, with everything the game might do there:
/// each pair of (place, action) is played, and afterwards the NPC must still be doing
/// something sensible — it goes on patrolling — and the game must still save and load.
/// </summary>
public class NpcCalloutPairsTests(ITestOutputHelper output)
{
    private static readonly string[] Places = { "score", "enter", "exit", "update", "relocated", "heard", "spotted", "changed", "waypoint", "verb", "interacted", "expectation" };
    private static readonly string[] Actions = { "save", "load", "throw", "reset", "external", "passes", "player", "remove", "add" };

    public static IEnumerable<object[]> Pairs() => from p in Places from a in Actions select new object[] { p, a };

    /// <summary>The game's behaviour: every hook of it is a place the game's code runs in.</summary>
    private sealed class Hook : Behaviour
    {
        private bool _prayed;

        public Hook() { Priority = 10; }
        public Action<string, NpcBrain>? At { get; init; }
        public bool Prays { get; init; }

        public override double Score(NpcBrain b)
        {
            At?.Invoke("score", b);
            return (Prays && !_prayed) || b.Director.Clock % 120 < 40 ? Priority : 0;
        }

        public override void Enter(NpcBrain b) => At?.Invoke("enter", b);
        public override void Exit(NpcBrain b) => At?.Invoke("exit", b);
        public override void Relocated(NpcBrain b) => At?.Invoke("relocated", b);

        public override void Update(NpcBrain b, double dt)
        {
            At?.Invoke("update", b);
            if (!b.IsRunning(this)) return;
            if (Prays && !_prayed && b.World.Entities.All.FirstOrDefault(e => e.Def.Name == "altar") is { } altar)
                _prayed = b.Interact(altar, "pray") == WorkStatus.Done;
            else b.MoveTo(new(4, 1, 7));
        }
    }

    private sealed class Game
    {
        public Simulation Sim = null!;
        public NpcDirector Npcs = null!;
        public NpcArchetype Kind = null!;
        public Action<string, NpcBrain?>? At;
        public int Waypoints;
    }

    private static Game Make(bool populate, bool prays)
    {
        var g = new Game();
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone"));
        g.Sim = new Simulation(w);
        g.Npcs = g.Sim.EnableNpcs(7);
        g.Sim.Verbs.Register("altar", "pray", (s, a, t, x) =>
        {
            g.At?.Invoke("verb", g.Npcs.BrainOf(a));
            return true;
        });
        g.Kind = g.Npcs.Register(new NpcArchetype
        {
            Name = "k",
            ThinkInterval = 1,
            ReactionSeconds = 0,
            Behaviours = new Behaviour[]
            {
                new Patrol { Waypoints = new Waypoint[] { new(new(4, 1, 5)), new(new(7, 1, 5)) } },
                new Hook { At = (where, b) => g.At?.Invoke(where, b), Prays = prays },
                new Investigate { LookSeconds = 0.5 },
                new Pursue { SearchSeconds = 0.5 },
            },
        });
        g.Npcs.WaypointReached += (a, _) => { g.Waypoints++; g.At?.Invoke("waypoint", g.Npcs.BrainOf(a)); };
        g.Npcs.NoiseHeard += (a, _, _) => g.At?.Invoke("heard", g.Npcs.BrainOf(a));
        g.Npcs.TargetSpotted += (a, _) => g.At?.Invoke("spotted", g.Npcs.BrainOf(a));
        g.Npcs.BehaviourChanged += (a, _, _) => g.At?.Invoke("changed", g.Npcs.BrainOf(a));
        g.Npcs.ExpectationBroken += (a, _) => g.At?.Invoke("expectation", g.Npcs.BrainOf(a));
        g.Sim.Interacted += (a, _, _) => g.At?.Invoke("interacted", g.Npcs.BrainOf(a));
        if (!populate) return g;

        int guards = g.Sim.Factions.Define("guards");
        g.Sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        w.Entities.Spawn("altar", new(6, 1, 8));
        g.Sim.Spawn("hero", new(30, 1, 30));
        var npc = g.Sim.Spawn("npc", new(3, 1, 5));
        npc.Team = guards;
        npc.Facing = Math.PI / 2;
        g.Npcs.Add(npc, g.Kind);
        return g;
    }

    private static void Expect(Game g)
    {
        foreach (var b in g.Npcs.Brains) b.Expect("as it was", new(6, 1, 5), () => g.Npcs.Clock < 45 || g.Npcs.Clock > 400);
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void WhateverTheGameDoesThereTheNpcCarriesOn(string place, string action)
    {
        bool prays = place is "verb" or "interacted";
        var g = Make(true, prays);
        Expect(g);
        var sim = g.Sim;
        var npc = sim.Agents[1];
        var hero = sim.Agents[0];
        byte[]? checkpoint = null, saved = null;
        long fired = -1;
        int thrown = 0;

        g.At = (where, brain) =>
        {
            if (where != place || fired >= 0 || checkpoint == null || g.Npcs.Clock < 30) return;
            fired = sim.Tick;
            switch (action)
            {
                case "save": saved = LoadFixTests.Saved(sim.World); break;
                case "load": LoadFixTests.Load(sim.World, checkpoint); Expect(g); break;
                case "throw": throw new InvalidOperationException("the game's own mistake");
                case "reset": brain?.Reset(); break;
                case "external": if (brain != null) brain.Control = BrainControl.External; break;
                case "passes": if (brain != null) brain.Control = BrainControl.Passes; break;
                case "player": npc.Team = Factions.Player; break;
                case "remove": g.Npcs.Remove(npc); break;
                case "add": g.Npcs.Add(npc, g.Kind); Expect(g); break;
            }
        };

        for (int t = 0; t < 1500 && (fired < 0 || sim.Tick < fired + 420); t++)
        {
            if (t == 20) checkpoint = LoadFixTests.Saved(sim.World);
            if (fired < 0)
            {
                if (t == 35 && place == "heard") sim.EmitNoise(new Vec3d(8.5, 1.5, 5.5), 12);
                if (t == 35 && place == "spotted") sim.Teleport(hero, new(8, 1, 5));
                if (t == 50 && place == "relocated") sim.Teleport(npc, new(5, 1, 9));
            }
            else if (sim.Tick == fired + 1)
            {
                if (sim.Agents.Count > 0 && sim.Agents[0].Cell != new Int3(30, 1, 30)) sim.Teleport(sim.Agents[0], new(30, 1, 30)); // the intruder is gone again
            }
            else if (sim.Tick == fired + 60)
            {
                // The scene is over: the NPC is its brain's again.
                var a = sim.Agents[1];
                a.Team = sim.Factions.Define("guards");
                if (g.Npcs.BrainOf(a) is { } b) b.Control = BrainControl.Ai;
                else
                {
                    g.Npcs.Add(a, g.Kind);
                    Expect(g);
                }
                g.Waypoints = 0;
            }
            try
            {
                sim.Step();
            }
            catch (InvalidOperationException e) when (e.Message == "the game's own mistake")
            {
                thrown++;
            }
        }

        Assert.True(fired >= 0, $"never got to {place}");
        Assert.Equal(action == "throw" ? 1 : 0, thrown);
        var after = sim.Agents[1];
        output.WriteLine($"{place} + {action}: fired at tick {fired}; {g.Waypoints} waypoints in the six seconds from one second after; now {g.Npcs.BrainOf(after)?.Current?.Name} at {after.Cell}");
        Assert.True(g.Waypoints >= 1, $"after {action} in {place} the NPC reached {g.Waypoints} waypoints in six seconds");

        // And the game still saves and loads: now, and from the save made inside the call.
        foreach (byte[]? file in new[] { LoadFixTests.Saved(sim.World), saved })
        {
            if (file == null) continue;
            var again = Make(false, prays);
            LoadFixTests.Load(again.Sim.World, file);
            Expect(again);
            Assert.Equal(LoadFixTests.Unzip(file), LoadFixTests.Unzip(LoadFixTests.Saved(again.Sim.World)));
            for (int i = 0; i < 420; i++)
            {
                if (i == 3 && again.Sim.Agents[0].Cell != new Int3(30, 1, 30)) again.Sim.Teleport(again.Sim.Agents[0], new(30, 1, 30));
                again.Sim.Step();
            }
            Assert.True(again.Waypoints >= 1, $"loaded from a save ({(file == saved ? "made in " + place : "made afterwards")}) the NPC reached {again.Waypoints} waypoints");
        }
    }
}
