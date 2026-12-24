using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Brains use things through their agents, and a loaded file says everything about the NPCs too.</summary>
public class NpcInteractTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>Does one thing to one entity while the game says so; reports what the brain answered.</summary>
    private sealed class UseThing : Behaviour
    {
        public UseThing() { Priority = 10; }
        public required Func<NpcBrain, Entity?> Thing { get; init; }
        public required string Verb { get; init; }
        public Func<NpcBrain, bool> Wanted { get; init; } = _ => true;
        public bool Once { get; init; }
        private bool _done;
        private WorkStatus _last;
        public WorkStatus Last => _last;
        public List<WorkStatus> Seen { get; } = new();

        public override double Score(NpcBrain brain) => !_done && Thing(brain) != null && Wanted(brain) ? Priority : 0;

        public override void Update(NpcBrain brain, double dt)
        {
            _last = brain.Interact(Thing(brain)!, Verb);
            if (Seen.Count == 0 || Seen[^1] != _last) Seen.Add(_last);
            if (Once && _last == WorkStatus.Done) _done = true;
        }
    }

    private sealed class Scene
    {
        public required Simulation Sim;
        public required NpcDirector Npcs;
        public World World => Sim.World;
        public Entity Door => World.Entities.OnFace(new(WallX, 1, DoorZ), Axis.X)[0];
        public Entity Altar => World.Entities.At(AltarAt)[0];

        public void Run(double seconds)
        {
            for (int i = (int)Math.Round(seconds / Simulation.TickSeconds); i > 0; i--) Sim.Step();
        }

        public bool RunUntil(Func<bool> done, double maxSeconds)
        {
            for (int i = (int)Math.Round(maxSeconds / Simulation.TickSeconds); i > 0 && !done(); i--) Sim.Step();
            return done();
        }
    }

    private static readonly Int3 AltarAt = new(4, 1, 12);

    /// <summary>The game's setup. With <paramref name="populate"/>, the level too: a door in the wall, an altar, a porter and a priest.</summary>
    private static Scene Build(bool populate, Func<bool>? wanted = null, ulong seed = 3)
    {
        var w = Walled();
        var sim = new Simulation(w);
        var s = new Scene { Sim = sim, Npcs = sim.EnableNpcs(seed) };
        s.Npcs.Register(new NpcArchetype
        {
            Name = "porter",
            Behaviours = new Behaviour[]
            {
                new Idle(),
                new UseThing { Thing = b => b.World.Entities.OnFace(new(WallX, 1, DoorZ), Axis.X).FirstOrDefault(), Verb = VerbNames.Open, Wanted = b => !b.World.Entities.OnFace(new(WallX, 1, DoorZ), Axis.X)[0].IsOpen && (wanted?.Invoke() ?? true) },
            },
        });
        s.Npcs.Register(new NpcArchetype
        {
            Name = "priest",
            Behaviours = new Behaviour[] { new Idle(), new UseThing { Thing = b => b.World.Entities.At(AltarAt).FirstOrDefault(), Verb = "pray", Once = true } },
        });
        if (!populate) return s;
        Door(w);
        Assert.NotNull(w.Entities.Spawn("altar", AltarAt));
        int staff = sim.Factions.Define("staff");
        var porter = sim.Spawn("porter", new(3, 1, 5));
        var priest = sim.Spawn("priest", new(4, 1, 18));
        porter.Team = priest.Team = staff;
        s.Npcs.Add(porter, s.Npcs.ArchetypeNamed("porter")!);
        s.Npcs.Add(priest, s.Npcs.ArchetypeNamed("priest")!);
        return s;
    }

    [Fact]
    public void AGuardOpensADoorThroughItsBrain()
    {
        var s = Build(true);
        var porter = s.Sim.Agents[0];
        var brain = s.Npcs.BrainOf(porter)!;
        var use = brain.Behaviour<UseThing>()!;
        Assert.False(s.Door.IsOpen);
        Assert.True(s.RunUntil(() => use.Seen.Contains(WorkStatus.Moving), 1));
        Assert.Same(s.Door, brain.InteractTarget);
        Assert.Same(s.Door, porter.InteractTarget);
        Assert.True(s.RunUntil(() => s.Door.IsOpen, 10));
        Assert.Equal(new[] { WorkStatus.Pending, WorkStatus.Moving, WorkStatus.Working }, use.Seen.Take(3));
        s.Run(0.2);
        Assert.IsType<Idle>(brain.Current); // the door is open: nothing more to want
        Assert.Null(brain.InteractTarget);
        Assert.Null(porter.InteractTarget);
        Assert.InRange(Math.Abs(porter.Cell.X - WallX), 0, 1); // it walked up to the door to do it
    }

    [Fact]
    public void AWorkerUsesAMachineOnceAndIsToldWhenItIsDone()
    {
        var s = Build(true);
        var priest = s.Sim.Agents[1];
        var brain = s.Npcs.BrainOf(priest)!;
        var use = brain.Behaviour<UseThing>()!;
        var prayers = new List<long>();
        s.Sim.Interacted += (a, e, verb) => { if (a == priest && e == s.Altar && verb == "pray") prayers.Add(s.Sim.Tick); };
        Assert.True(s.RunUntil(() => use.Seen.Contains(WorkStatus.Done), 15));
        Assert.Single(prayers);
        Assert.Equal(WorkStatus.Done, use.Seen[^1]);
        Assert.Contains(WorkStatus.Working, use.Seen);
        Assert.DoesNotContain(WorkStatus.Failed, use.Seen);
        s.Run(3);
        Assert.Single(prayers); // done is done
        Assert.Null(brain.InteractTarget);
    }

    [Fact]
    public void WhenTheBehaviourChangesTheNpcLeavesTheThingAlone()
    {
        bool wanted = true;
        var s = Build(true, () => wanted);
        var porter = s.Sim.Agents[0];
        var brain = s.Npcs.BrainOf(porter)!;
        Assert.True(s.RunUntil(() => porter.InteractTarget != null && porter.Moving, 2));
        wanted = false;
        s.Run(0.2);
        Assert.IsType<Idle>(brain.Current);
        Assert.Null(porter.InteractTarget);
        Assert.Null(brain.InteractTarget);
        s.Run(5);
        Assert.False(s.Door.IsOpen);
    }

    [Fact]
    public void AThingThatRefusesOrIsGoneFailsWithoutBeingAskedAtEveryThink()
    {
        var s = Build(true);
        var porter = s.Sim.Agents[0];
        var brain = s.Npcs.BrainOf(porter)!;
        var use = brain.Behaviour<UseThing>()!;
        s.Door.Set(StateKeys.Locked, true);
        Assert.True(s.RunUntil(() => use.Seen.Contains(WorkStatus.Failed), 10));
        long searches = s.Npcs.PathSearches;
        s.Run(1.5);
        Assert.Equal(searches, s.Npcs.PathSearches);
        Assert.False(s.Door.IsOpen);

        s.Door.Set(StateKeys.Locked, false);
        Assert.True(s.RunUntil(() => s.Door.IsOpen, 5)); // tried again after the pause

        // The altar is carted off while the priest is on its way.
        var priest = s.Npcs.BrainOf(s.Sim.Agents[1])!;
        if (priest.InteractTarget != null)
        {
            s.World.Entities.Remove(s.Altar);
            Assert.Null(priest.InteractTarget);
            Assert.Null(s.Sim.Agents[1].InteractTarget);
        }
        Assert.Throws<ArgumentNullException>(() => brain.Interact(null!, "open"));
        Assert.Equal(WorkStatus.Failed, brain.Interact(s.Door, "no such verb"));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(40)]
    [InlineData(150)]
    public void AnInteractionUnderWayIsSavedExactly(int before)
    {
        var straight = Build(true);
        for (int i = 0; i < before; i++) straight.Sim.Step();
        byte[] save = Saved(straight.World);

        var resumed = Build(false, seed: 77);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Assert.Equal(straight.Sim.Agents.Count, resumed.Sim.Agents.Count);
        for (int id = 0; id < 2; id++)
            Assert.Equal(straight.Npcs.BrainOf(straight.Sim.Agents[id])!.InteractTarget?.Id, resumed.Npcs.BrainOf(resumed.Sim.Agents[id])!.InteractTarget?.Id);
        Assert.Equal(save, Saved(resumed.World));
        for (int i = 0; i < 900; i++)
        {
            straight.Sim.Step();
            resumed.Sim.Step();
            if (i % 30 == 0) Assert.Equal(Saved(straight.World), Saved(resumed.World));
        }
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.True(resumed.Door.IsOpen);
    }

    // ---- a file says everything ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // with an earlier load still waiting for its archetypes
    public void LoadingAFileWithoutNpcsSendsTheDirectorBackToItsStart(bool pending)
    {
        // The file: a level with its people, saved by a game that never enabled NPCs.
        var level = Walled();
        var plain = new Simulation(level);
        Door(level);
        plain.Spawn("porter", new(3, 1, 5)).Team = plain.Factions.Define("staff");
        plain.Spawn("visitor", new(15, 1, 8));
        for (int i = 0; i < 20; i++) plain.Step();
        byte[] file = Saved(level);
        Assert.DoesNotContain(level.CollectState(), b => b.Key == NpcDirector.StateKey);

        // A game in full swing loads it.
        var running = Build(true);
        running.Sim.EmitNoise(new Vec3d(4.5, 1.5, 6.5), 9);
        running.Npcs.SetGait(running.Sim.Agents[0], Gait.Run);
        running.Run(3);
        running.Sim.EmitNoise(new Vec3d(4.5, 1.5, 6.5), 9);
        Assert.True(running.Npcs.Clock > 0);
        if (pending)
        {
            var other = Build(true);
            other.Run(1);
            var stranger = new Simulation(Walled());
            stranger.EnableNpcs(5);
            WorldSerializer.LoadInto(stranger.World, new MemoryStream(Saved(other.World)));
            Assert.True(stranger.Npcs!.LoadPending);
            running = new Scene { Sim = stranger, Npcs = stranger.Npcs };
            // (its archetypes are registered only further down)
        }
        WorldSerializer.LoadInto(running.World, new MemoryStream(file));

        var fresh = pending ? new Scene { Sim = new Simulation(Walled()), Npcs = null! } : Build(false);
        if (pending) fresh = new Scene { Sim = fresh.Sim, Npcs = fresh.Sim.EnableNpcs(5) };
        WorldSerializer.LoadInto(fresh.World, new MemoryStream(file));

        Assert.False(running.Npcs.LoadPending);
        Assert.Empty(running.Npcs.Brains);
        Assert.Equal(0, running.Npcs.Clock);
        Assert.Equal(fresh.Npcs.RandomState, running.Npcs.RandomState);
        Assert.Equal(0, running.Npcs.PathSearches);
        Assert.Equal(Gait.Walk, running.Npcs.GaitOf(running.Sim.Agents[0]));
        Assert.Equal(Saved(fresh.World), Saved(running.World));

        // Both go on as the same game: the porter gets a brain and opens the door.
        foreach (var s in new[] { running, fresh })
        {
            var kind = s.Npcs.ArchetypeNamed("porter") ?? s.Npcs.Register(new NpcArchetype
            {
                Name = "porter",
                Behaviours = new Behaviour[]
                {
                    new Wander { Centre = new(4, 1, 8), Radius = 3, PauseMin = 0.1, PauseMax = 0.4 },
                    new UseThing { Thing = b => b.World.Entities.OnFace(new(WallX, 1, DoorZ), Axis.X).FirstOrDefault(), Verb = VerbNames.Open, Wanted = b => b.Director.Clock > 200 && !b.World.Entities.OnFace(new(WallX, 1, DoorZ), Axis.X)[0].IsOpen },
                },
            });
            s.Npcs.Add(s.Sim.Agents[0], kind);
        }
        int heard = 0;
        running.Npcs.NoiseHeard += (_, _, _) => heard++;
        for (int i = 0; i < 600; i++)
        {
            running.Sim.Step();
            fresh.Sim.Step();
            if (i % 20 == 0) Assert.Equal(Saved(fresh.World), Saved(running.World));
        }
        Assert.Equal(Saved(fresh.World), Saved(running.World));
        Assert.Equal(0, heard); // the noise of the game that was replaced went with it
        Assert.True(running.Door.IsOpen);
    }
}
