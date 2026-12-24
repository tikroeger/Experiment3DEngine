using Sim;

namespace Sim.Tests;

/// <summary>How temperature and gas fit in with the rest of the simulation: its clock and its change notifications.</summary>
public class AtmosphereIntegrationTests
{
    private static Simulation Flat()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        return new Simulation(w) { WeatherArea = (0, 0, 11, 11, 6) };
    }

    [Fact]
    public void InTurnModeHeatAndGasOnlyMoveWhenTheWorldDoes()
    {
        var sim = Flat();
        var w = sim.World;
        ushort smoke = w.Materials.Id("smoke");
        sim.Spawn("a", new(1, 1, 1));
        sim.EnterTurnMode();
        for (int i = 0; i < 200 && sim.ActionInProgress; i++) sim.Step();
        Assert.False(sim.ActionInProgress);

        sim.Air.Thermal.SetSource(new(6, 1, 6), 200);
        w.SetGas(new(8, 1, 8), smoke, 200);
        long heat = w.TemperatureVersion, gas = w.GasVersion;

        // Nobody acts: however long the player thinks, nothing warms up and no smoke drifts.
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(heat, w.TemperatureVersion);
        Assert.Equal(gas, w.GasVersion);
        Assert.Equal((float)w.AmbientTemperature, w.GetTemperature(new(7, 1, 6)));
        Assert.Equal((byte)200, w.GetGas(new(8, 1, 8), smoke));

        // The round ends: the world settles for a few steps, and heat and gas move with it.
        sim.EndTurn();
        Assert.True(w.TemperatureVersion > heat);
        Assert.True(w.GasVersion > gas);
        Assert.True(w.GetTemperature(new(7, 1, 6)) > w.AmbientTemperature);
        Assert.True(w.GetGas(new(8, 1, 8), smoke) < 200);
    }

    [Fact]
    public void HeatAndGasRaiseNoChangedEventsAndDirtyNothing()
    {
        var sim = Flat();
        var w = sim.World;
        w.TakeDirtyKinds();
        int changes = 0;
        w.Changed += _ => changes++;

        w.SetTemperature(new(3, 1, 3), 80);
        w.SetGas(new(4, 1, 4), w.Materials.Id("smoke"), 255);
        w.AddGas(new(4, 1, 5), w.Materials.Id("steam"), 100);
        sim.Air.Thermal.SetSource(new(6, 1, 6), 90); // warm, but below any phase point of what is around
        sim.Air.Gas.SetEmitter(new(8, 1, 8), w.Materials.Id("smoke"), 30);
        w.AmbientTemperature = 70; // too warm for the steam to condense into water, which would be a fill change
        for (int i = 0; i < 300; i++) sim.Step();

        Assert.True(w.TemperatureVersion > 0 && w.GasVersion > 0);
        Assert.Equal(0, changes);
        Assert.Empty(w.TakeDirtyKinds());
    }
}
