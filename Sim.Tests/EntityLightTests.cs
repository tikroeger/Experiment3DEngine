using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Lamps are entities that keep a light in the simulation's light map, and NPCs see by it.</summary>
public class EntityLightTests
{
    private static readonly Int3 LampCell = new(WallX, 2, 8);

    [Fact]
    public void ALampKeepsALightWhilePlacedAndOn()
    {
        var w = Walled();
        var sim = NewSim(w);
        Assert.Null(sim.LightsIfAny);

        var lamp = w.Entities.SpawnOnFace("lamp", LampCell, Axis.X)!;
        var lights = sim.LightsIfAny;
        Assert.NotNull(lights);
        Assert.Same(lights, sim.Lights);
        Assert.Equal(1, lights.Count);
        // The map starts in full daylight, so that a first lamp does not plunge the world into darkness.
        Assert.Equal(255, lights.Ambient);
        Assert.Equal(255, lights.LightAt(new(WallX + 12, 1, 20)));
        lights.Ambient = 0; // night
        Assert.True(lights.LightAt(new(WallX + 1, 1, 8)) > 150);
        Assert.Equal(0, lights.LightAt(new(WallX + 12, 1, 20)));
        Assert.Equal(0, lights.LightAt(new(WallX - 2, 2, 8))); // the wall it hangs on is in the way

        lamp.Set(StateKeys.On, false);
        Assert.Equal(0, lights.Count);
        Assert.Equal(0, lights.LightAt(new(WallX + 1, 1, 8)));
        lamp.Set(StateKeys.On, true);
        Assert.Equal(1, lights.Count);
        w.Entities.Remove(lamp);
        Assert.Equal(0, lights.Count);
    }

    [Fact]
    public void ADoorShuttingBetweenALampAndACellDarkensIt()
    {
        var w = Walled();
        var sim = NewSim(w);
        w.Entities.SpawnOnFace("lamp", new(WallX - 3, 2, DoorZ), Axis.Z);
        sim.Lights.Ambient = 0;
        var beyond = new Int3(WallX + 1, 1, DoorZ);
        Assert.True(sim.Lights.LightAt(beyond) > 0);
        var door = Door(w);
        Assert.Equal(0, sim.Lights.LightAt(beyond));
        door.Set(StateKeys.Open, true);
        Assert.True(sim.Lights.LightAt(beyond) > 0);
    }

    [Fact]
    public void AskingForTheLightsFirstWorksTheSameAndAGamesOwnLightsStay()
    {
        var w = Walled();
        var sim = NewSim(w);
        var lights = sim.Lights;
        lights.Ambient = 20;
        int own = lights.AddLight(new(3, 2, 3), 4, 200);
        var lamp = w.Entities.SpawnOnFace("lamp", LampCell, Axis.X)!;
        Assert.Same(lights, sim.Lights);
        Assert.Equal(2, lights.Count);
        w.Entities.Remove(lamp);
        Assert.Equal(1, lights.Count);
        Assert.True(lights.RemoveLight(own));
    }

    [Fact]
    public void LampsLightUpAgainAfterLoading()
    {
        var w = Walled();
        var sim = NewSim(w);
        w.Entities.SpawnOnFace("lamp", LampCell, Axis.X);
        w.Entities.SpawnOnFace("lamp", new(WallX, 2, 14), Axis.X)!.Set(StateKeys.On, false);
        sim.Lights.Ambient = 0;
        byte lit = sim.Lights.LightAt(new(WallX + 2, 1, 8));
        Assert.True(lit > 0);

        // Into a running game that had lamps of its own, and into a fresh one.
        var other = NewSim(Walled());
        other.World.Entities.SpawnOnFace("lamp", new(WallX, 2, 2), Axis.X);
        var fresh = NewSim(new World(MaterialTable.CreateDefault(), Defs()));
        foreach (var target in new[] { other, fresh })
        {
            SaveAndLoad(w, target.World);
            target.Lights.Ambient = 0; // the game's setting, not the file's
            Assert.Equal(1, target.Lights.Count);
            Assert.Equal(lit, target.Lights.LightAt(new(WallX + 2, 1, 8)));
            target.World.Entities.Get(2)!.Set(StateKeys.On, true);
            Assert.Equal(2, target.Lights.Count);
        }
    }

    [Fact]
    public void SwitchingALampOnChangesWhatAGuardNotices()
    {
        var w = Walled();
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(5);
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        var lamp = w.Entities.SpawnOnFace("lamp", LampCell, Axis.X)!;
        lamp.Set(StateKeys.On, false);
        Assert.Same(sim.Lights, npcs.Light); // NPCs see by the simulation's lights without being told
        sim.Lights.Ambient = 0; // a dark night

        var thief = sim.Spawn("thief", new(WallX, 1, 8));
        var guard = sim.Spawn("guard", new(WallX + 7, 1, 8));
        guard.Team = guards;
        npcs.Add(guard, new NpcArchetype
        {
            Name = "sentry",
            Behaviours = new Behaviour[] { new Idle { Post = guard.Cell, Facing = -Math.PI / 2 }, new Pursue() },
        });
        bool spotted = false;
        npcs.TargetSpotted += (g, t) => spotted |= g == guard && t == thief;

        // In the dark the thief stands in plain view for two seconds without being made out.
        for (int i = 0; i < (int)(2 / Simulation.TickSeconds); i++) sim.Step();
        Assert.False(spotted);

        // It fumbles for the lamp.
        Assert.Equal(InteractResult.Done, sim.Interact(thief, lamp, VerbNames.Toggle));
        Assert.True(lamp.IsOn);
        Assert.True(sim.Lights.LightAt(thief.Cell) > 150);
        for (int i = 0; i < (int)(1.5 / Simulation.TickSeconds) && !spotted; i++) sim.Step();
        Assert.True(spotted, "with the lamp on the guard should make the thief out quickly");
    }

    [Fact]
    public void ALightMapOfTheGamesOwnStillTakesPrecedenceForNpcs()
    {
        var w = Walled();
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs();
        Assert.Null(npcs.Light); // no lights anywhere: everything counts as lit
        using var mine = new LightMap(w, 90);
        npcs.Light = mine;
        w.Entities.SpawnOnFace("lamp", LampCell, Axis.X);
        Assert.Same(mine, npcs.Light);
        npcs.Light = null;
        Assert.Same(sim.Lights, npcs.Light);
    }
}
