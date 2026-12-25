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

    [Fact]
    public void TheBoxesOfTheYardStayAndSoDoesTheMoney()
    {
        var site = PlantSite.Empty();
        var b = site.Sim.Building;
        foreach (string name in new[] { "depot", "coal", "ashes", "store" })
            Assert.Equal(PlantSite.BelongsToYard, b.TakeDown(new[] { b.ThingOf(site.Named(name))! }).First);
        // A box somebody has built is another matter.
        var box = b.Build(new BuildOrder(new BuildItem("box", new(10, 1, 10)))).Built[0];
        Assert.True(b.TakeDown(new[] { box }).Ok);
        Assert.True(b.Undo().IsNone);
    }

    [Fact]
    public void AFinishedPlantIsNotUndoneAndWhatIsTakenDownKeepsItsName()
    {
        var site = PlantSite.Finished();
        var b = site.Sim.Building;
        Assert.Equal(0, b.UndoCount(0));
        foreach (string name in new[] { "lathe", "main" })
        {
            Assert.True(b.TakeDown(new[] { b.ThingOf(site.Named(name))! }).Ok);
            Assert.True(b.Undo().IsNone);
            site.Named(name); // is there again
        }
    }

    [Fact]
    public void TheTasksGoOnWithWhatThePlayerHasBuiltAnew()
    {
        var site = PlantSite.Finished();
        var b = site.Sim.Building;
        var main = site.Named("main");
        var cell = main.Cell;
        Assert.True(b.TakeDown(new[] { b.ThingOf(main)! }).Ok);
        Assert.True(b.Build(new BuildOrder(new BuildItem("steam_valve", cell))).Ok);
        site.Sim.Machines.Of(site.Sim.Entities.At(cell).First(e => e.Def.Name == "steam_valve"))!.Node!.Opening = PlantSite.Open;
        site.Run(5);
        var tasks = new PlantTasks(site);
        tasks.Look();
        Assert.Equal(0, tasks.Next);
        tasks.All[0].Do();
        for (int i = 0; i < 120 && tasks.Next == 0; i++) { site.Run(1); tasks.Look(); }
        Assert.Equal(1, tasks.Next);

        // The list is the right one after a load, whatever has been taken down.
        Assert.True(b.TakeDown(new[] { b.ThingOf(site.Named("drain"))! }).Ok);
        using var file = new MemoryStream();
        site.Save(file);
        file.Position = 0;
        var loaded = new PlantTasks(PlantSite.Load(file));
        Assert.Equal(tasks.Heading, loaded.Heading);
        Assert.Equal(1, loaded.Next);
    }

    [Fact]
    public void DoneTwiceATaskOrdersItsGoodsOnceAndSaysWhatIsMissing()
    {
        var site = PlantSite.Empty();
        var tasks = new PlantTasks(site);
        for (int i = 0; i < 3; i++) tasks.All[0].Do();
        for (int i = 0; i < 3; i++) tasks.All[2].Do();
        Assert.Single(site.Sim.Crew.Hauls);
        Assert.True(site.Sim.Building.UndoCount(0) > 0);

        site.Sim.Building.Funds!.Take(0, PlantSite.Money, (int)site.Sim.Building.Funds.Has(0, PlantSite.Money) - 3);
        var not = Assert.Throws<PlantSite.CannotBuild>(() => tasks.All[1].Do());
        Assert.Equal(BuildReason.TooExpensive, not.Check.First);
        Assert.NotEmpty(not.Check.Missing);
    }

    private static double Far(Int3 a, Int3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static string[] Lying(PlantSite site) => site.Sim.Entities.All.Where(e => Scrap.Contains(e.Def.Name)).Select(e => $"{e.Id} {e.Def.Name} {e.Cell}").ToArray();
}
