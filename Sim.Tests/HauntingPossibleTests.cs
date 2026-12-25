using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>What a haunted house can do with what the engine had before (DESIGN.md section 31, the short list).</summary>
public class HauntingPossibleTests
{
    private static World House()
    {
        var w = Walled();
        w.Markers.Set(new Marker("hall", new(5, 1, 5)));
        return w;
    }

    [Fact]
    public void ADoorShutsByItself_AndAVoiceComesFromNowhere()
    {
        var w = House();
        var door = Door(w);
        door.Set("name", "cellar");
        door.Set(StateKeys.Open, true);
        var sim = NewSim(w);
        w.Zones.Set(new Zone("hall", [Box3.Of(new(2, 1, 2), new(6, 2, 8))]));
        sim.Scenario.RegisterAction("whisper", (_, _, _) => sim.EmitNoise(new Vec3d(5, 2, 5), 6));
        sim.Scenario.LoadJson("""
            { "triggers": [ { "name": "slam", "on": { "enter": "hall" }, "do": [
              { "entity": "cellar", "state": "open", "to": false }, { "call": "whisper" } ] } ] }
            """);
        int noises = 0;
        sim.NoiseEmitted += n => { if (n.Source == null) noises++; };
        sim.Spawn("a", new(4, 1, 4));
        for (int i = 0; i < 12; i++) sim.Step();
        Assert.False(door.IsOpen);
        Assert.True(noises >= 1);
    }

    [Fact]
    public void AColdSpot_AndALampThatGoesOut()
    {
        var defs = Defs();
        defs.Add(new EntityDef("chill") { HeatSource = -30, Size = new(1, 1, 1) });
        defs.Add(new EntityDef("bulb") { LightRadius = 6, LightIntensity = 200 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(12, 0, 12), w.Materials.Id("stone"));
        var sim = NewSim(w);
        w.Entities.Spawn("chill", new(3, 1, 3));
        var bulb = w.Entities.Spawn("bulb", new(8, 1, 8))!;
        sim.Lights.Ambient = 0;
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(w.GetTemperature(new(3, 1, 3)) < 0);
        Assert.True(sim.Lights.LightAt(new(8, 1, 7)) > 100);
        bulb.Set(StateKeys.On, false);
        Assert.Equal(0, sim.Lights.LightAt(new(8, 1, 7)));
    }

    [Fact]
    public void AnApparitionComesAndGoes()
    {
        var sim = NewSim(House());
        var ghost = sim.Spawn("ghost", new(5, 1, 5));
        sim.TakeOut(ghost);
        Assert.False(ghost.Present);
        Assert.True(sim.BringBack(ghost, new(6, 1, 6)));
        Assert.True(ghost.Present);
    }
}
