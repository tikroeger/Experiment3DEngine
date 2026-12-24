using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>NPCs treat doors as the agents they drive do: they open them, and locks stop them unless they carry the key.</summary>
public class NpcDoorTests
{
    private const double East = Math.PI / 2;

    private sealed class Scene
    {
        public required Simulation Sim;
        public required NpcDirector Npcs;
        public required Entity Door;
        public int Guards;
        public World World => Sim.World;

        public bool RunUntil(Func<bool> done, double maxSeconds, Action? eachTick = null)
        {
            int ticks = (int)Math.Round(maxSeconds / Simulation.TickSeconds);
            for (int i = 0; i < ticks; i++)
            {
                if (done()) return true;
                Sim.Step();
                eachTick?.Invoke();
            }
            return done();
        }
    }

    /// <summary>The walled floor with a door in its doorway and guards hostile to the player.</summary>
    private static Scene Build()
    {
        var w = Walled();
        var sim = new Simulation(w);
        var scene = new Scene { Sim = sim, Npcs = sim.EnableNpcs(3), Door = Door(w) };
        scene.Guards = sim.Factions.Define("guards");
        sim.Factions.Set(scene.Guards, Factions.Player, Relation.Hostile);
        return scene;
    }

    private static Agent Guard(Scene s, Int3 cell)
    {
        var a = s.Sim.Spawn("guard", cell);
        a.Team = s.Guards;
        s.Npcs.Add(a, new NpcArchetype
        {
            Name = "sentry",
            Behaviours = new Behaviour[] { new Idle { Post = cell, Facing = East }, new Investigate(), new Pursue { SearchSeconds = 3 } },
        });
        return a;
    }

    /// <summary>The guard sees the thief through the open door, which then falls shut (and is locked, if asked).</summary>
    private static (Scene, Agent guard, Agent thief) SpottedThenShut(bool locked, bool guardHasKey = false)
    {
        var s = Build();
        s.Door.Set(StateKeys.Key, "red");
        s.Door.Set(StateKeys.Open, true);
        var thief = s.Sim.Spawn("thief", new(WallX + 5, 1, DoorZ));
        var guard = Guard(s, new(WallX - 6, 1, DoorZ));
        if (guardHasKey)
        {
            var key = s.World.Entities.Create("key");
            key.Set(StateKeys.Key, "red");
            Assert.True(s.World.Entities.GiveTo(guard, key));
        }
        Assert.True(s.RunUntil(() => s.Npcs.BrainOf(guard)!.Current is Pursue, 5), "the guard should spot the thief through the open door");
        s.Door.Set(StateKeys.Open, false);
        if (locked) s.Door.Set(StateKeys.Locked, true);
        return (s, guard, thief);
    }

    [Fact]
    public void AGuardPursuesThroughAClosedDoorAndOpensIt()
    {
        var (s, guard, thief) = SpottedThenShut(locked: false);
        Assert.True(guard.Cell.X < WallX);
        bool caught = false;
        s.Npcs.Caught += (g, t) => caught |= g == guard && t == thief;

        Assert.True(s.RunUntil(() => caught, 15), $"the guard only got to {guard.Cell}");
        Assert.True(s.Door.IsOpen);
        Assert.True(guard.Cell.X >= WallX);
    }

    [Fact]
    public void ALockedDoorStopsAGuard()
    {
        var (s, guard, _) = SpottedThenShut(locked: true);
        bool caught = false;
        s.Npcs.Caught += (_, _) => caught = true;

        s.RunUntil(() => false, 15, () => Assert.True(guard.Cell.X < WallX, $"the guard got through to {guard.Cell}"));
        Assert.False(caught);
        Assert.True(s.Door.IsLocked);
        Assert.False(s.Door.IsOpen);
    }

    [Fact]
    public void AGuardCarryingTheKeyPassesALockedDoor()
    {
        var (s, guard, thief) = SpottedThenShut(locked: true, guardHasKey: true);
        bool caught = false;
        s.Npcs.Caught += (g, t) => caught |= g == guard && t == thief;

        Assert.True(s.RunUntil(() => caught, 15), $"the guard only got to {guard.Cell}");
        Assert.False(s.Door.IsLocked);
        Assert.True(s.Door.IsOpen);
    }

    [Fact]
    public void AGuardInvestigatesANoiseBehindAClosedDoorButNotBehindALockedOne()
    {
        foreach (bool locked in new[] { false, true })
        {
            var s = Build();
            if (locked) s.Door.Set(StateKeys.Locked, true);
            var guard = Guard(s, new(WallX - 4, 1, DoorZ));
            var at = new Int3(WallX + 3, 1, DoorZ);
            s.Sim.EmitNoise(new Vec3d(at.X + 0.5, 1.5, at.Z + 0.5), 30);
            bool arrived = s.RunUntil(() => guard.Cell == at, 12);
            Assert.Equal(!locked, arrived);
            Assert.Equal(!locked, s.Door.IsOpen);
            if (locked) Assert.True(guard.Cell.X < WallX);
        }
    }

    /// <summary>A visitor just west of the door with a monster coming from the west: the way out is through the door.</summary>
    private static (Scene, Agent civ, Agent monster) Cornered(bool locked)
    {
        var s = Build();
        if (locked) s.Door.Set(StateKeys.Locked, true);
        int civilians = s.Sim.Factions.Define("civilians");
        s.Sim.Factions.Set(civilians, Factions.Player, Relation.Hostile, mutual: false);
        var civ = s.Sim.Spawn("visitor", new(WallX - 2, 1, DoorZ));
        civ.Team = civilians;
        s.Npcs.Add(civ, new NpcArchetype
        {
            Name = "visitor",
            Senses = new SenseConfig { FovRadians = 2 * Math.PI },
            Behaviours = new Behaviour[] { new Idle(), new Flee { SafeDistance = 12 } },
        });
        var monster = s.Sim.Spawn("monster", new(WallX - 7, 1, DoorZ));
        return (s, civ, monster);
    }

    [Fact]
    public void AFleeingNpcRunsThroughAClosedDoor()
    {
        var (s, civ, _) = Cornered(locked: false);
        Assert.True(s.RunUntil(() => civ.Cell.X >= WallX, 6), $"the visitor only got to {civ.Cell}");
        Assert.True(s.Door.IsOpen);
    }

    [Fact]
    public void AFleeingNpcDoesNotPickCellsBehindALockedDoor()
    {
        var (s, civ, monster) = Cornered(locked: true);
        var goals = new HashSet<Int3>();
        s.RunUntil(() => false, 6, () =>
        {
            if (civ.Goal is { } g) goals.Add(g);
            Assert.True(civ.Cell.X < WallX, $"the visitor got through to {civ.Cell}");
        });
        Assert.NotEmpty(goals); // it did run, somewhere
        Assert.All(goals, g => Assert.True(g.X < WallX, $"it headed for {g}, behind the locked door"));
        Assert.False(s.Door.IsOpen);

        // What it reckons it can reach says the same.
        var costs = s.Sim.WalkCosts(new(WallX - 1, 1, DoorZ), 30, civ, 600);
        Assert.DoesNotContain(costs.Keys, c => c.X >= WallX);
        s.Door.Set(StateKeys.Locked, false);
        Assert.Contains(s.Sim.WalkCosts(new(WallX - 1, 1, DoorZ), 30, civ, 600).Keys, c => c.X >= WallX);
        Assert.NotNull(monster);
    }

    [Fact]
    public void ApproachingATargetBehindAClosedDoorMeansStandingOnItsSide()
    {
        var s = Build();
        var guard = Guard(s, new(WallX - 1, 1, DoorZ));
        var thief = s.Sim.Spawn("thief", new(WallX, 1, DoorZ));
        // Face to face with only the door between: not touching, and the cell before the door is no place to catch from.
        Assert.False(s.Npcs.IsAdjacent(guard, thief));
        Assert.NotEqual(guard.Cell, s.Npcs.ApproachCell(guard, thief.Cell));
        s.Door.Set(StateKeys.Open, true);
        Assert.True(s.Npcs.IsAdjacent(guard, thief));
        Assert.Equal(guard.Cell, s.Npcs.ApproachCell(guard, thief.Cell));
    }

    [Fact]
    public void AGroupSentToARoomBehindALockedDoorSpreadsOnlyWhereEachCanGo()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        door.Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        var keeper = sim.Spawn("keeper", new(WallX - 3, 1, DoorZ));
        var other = sim.Spawn("other", new(WallX - 3, 1, DoorZ + 1));
        var key = w.Entities.Create("key");
        key.Set(StateKeys.Key, "red");
        w.Entities.GiveTo(keeper, key);

        // Spots near a cell, as each of them would find them.
        var forKeeper = Nav.NearbyStandable(w, new(WallX - 1, 1, DoorZ), 40, mover: keeper);
        var forOther = Nav.NearbyStandable(w, new(WallX - 1, 1, DoorZ), 40, mover: other);
        Assert.Contains(forKeeper, c => c.X >= WallX);
        Assert.DoesNotContain(forOther, c => c.X >= WallX);
        // Nobody in particular: the lock stays shut.
        Assert.DoesNotContain(Nav.NearbyStandable(w, new(WallX - 1, 1, DoorZ), 40), c => c.X >= WallX);
    }
}
