namespace Sim;

/// <summary>Temperature and gas of a world, stepped together at the material cadence.</summary>
public sealed class Atmosphere
{
    public Atmosphere(World world, MaterialSim? materials = null)
    {
        Thermal = new ThermalSim(world);
        Gas = new GasSim(world, materials);
        Thermal.Cooled = Gas.OnCooled;
    }

    public ThermalSim Thermal { get; }
    public GasSim Gas { get; }

    /// <summary>True if neither heat nor gas is moving and no source is registered.</summary>
    public bool Idle =>
        Thermal.ActiveCount == 0 && Gas.ActiveCount == 0 && Thermal.SourceCount == 0 && Gas.EmitterCount == 0;

    /// <summary>Heat first, so that steam boiled off this step starts spreading at once.</summary>
    public void Step()
    {
        Thermal.Step();
        Gas.Step();
    }

    /// <summary>Queues every warm, cold or gas-filled cell, e.g. for a world built before the simulation.</summary>
    public void WakeAll()
    {
        Thermal.WakeAll();
        Gas.WakeAll();
    }
}
