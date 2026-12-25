using Sim;

namespace Sim.Tests;

/// <summary>The yard of the plant sandbox (Game/PlantSite.cs) without a window: what becomes of it when its boiler goes up.</summary>
public class PlantSiteTests
{
    private static readonly string[] Scrap = { PlantSite.Plate, PlantSite.Shard, PlantSite.LostGauge };

    /// <summary>The finished plant without its safety valve and with everything shut, until the boiler bursts.</summary>
    private static PlantSite Burst()
    {
        var site = PlantSite.Finished();
        var sim = site.Sim;
        foreach (var rule in PlantSite.Rules) sim.Machines.Switch(sim.Entities.At(rule.At).First(e => e.Def.Name == PlantMachines.Regulator), false);
        sim.Machines.Of(site.Named("fire"))!.Node!.Opening = PlantSite.Open;
        foreach (string shut in new[] { "main", "feed", "fill" }) sim.Machines.Of(site.Named(shut))!.Node!.Opening = 0;
        Assert.True(sim.Building.TakeDown(new[] { sim.Building.ThingOf(One(site, "safety_valve"))! }).Ok);
        bool up = false;
        sim.Networks.Alarm += a => up |= a.What == NetworkAlarmKind.Burst;
        for (int i = 0; i < 300 * 60 && !up; i++) sim.Step();
        Assert.True(up);
        return site;
    }

    private static Entity One(PlantSite site, string type) => site.Sim.Entities.All.First(e => e.Def.Name == type);

    [Fact]
    public void ABoilerThatGoesUpThrowsItsPiecesAbout()
    {
        var site = Burst();
        var sim = site.Sim;
        var fire = One(site, "firebox").Cell;
        site.Run(0.2);
        Assert.True(sim.Machines.Of(One(site, "boiler"))!.Broken); // by the engine; the game damages only what is around it
        Assert.True(sim.Machines.Of(One(site, "firebox"))!.Broken);
        Assert.True(sim.Flights.Count >= 30, $"{sim.Flights.Count} fly");

        // In the middle of the flight it is saved, and all goes on in the same way.
        using var file = new MemoryStream();
        site.Save(file);
        file.Position = 0;
        var other = PlantSite.Load(file);
        site.Run(6);
        other.Run(6);
        Assert.Equal(Lying(site), Lying(other));

        Assert.Equal(0, sim.Flights.Count);
        Assert.DoesNotContain(sim.Entities.All, e => e.Def.Name is PlantMachines.PressureGauge or PlantMachines.WaterGlass);
        Assert.Equal(2, sim.Entities.All.Count(e => e.Def.Name == PlantSite.LostGauge));
        Assert.True(sim.Entities.All.Count(e => e.Def.Name == PlantSite.Plate && Far(e.Cell, fire) > 4) >= 4, "the plates lie about the yard");
        Assert.True(sim.Entities.All.Count(e => e.Def.Name == PlantSite.Ember && sim.Fire.IsBurning(e)) >= 5, "coals burn where they came down");
        site.Run(90);
        Assert.DoesNotContain(sim.Entities.All, e => e.Def.Name == PlantSite.Ember && sim.Fire.IsBurning(e));
        Assert.False(sim.Machines.Of(One(site, "lathe"))!.Broken);
    }

    private static double Far(Int3 a, Int3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static string[] Lying(PlantSite site) => site.Sim.Entities.All.Where(e => Scrap.Contains(e.Def.Name)).Select(e => $"{e.Id} {e.Def.Name} {e.Cell}").ToArray();
}
