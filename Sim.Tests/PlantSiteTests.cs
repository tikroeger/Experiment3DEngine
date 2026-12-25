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
        Assert.Equal(BuildReason.TooExpensive, not.Check!.First);
        Assert.NotEmpty(not.Check.Missing);
    }

    private static Entity Put(PlantSite site, string what, int x, int y, int z, int turn = 0)
    {
        var check = site.Sim.Building.Build(new BuildOrder(new BuildItem(what, new(x, y, z), turn)));
        Assert.True(check.Ok, $"{what}: {check.First}");
        return check.Built[0].Entity!;
    }

    private static void Finish(PlantSite site, PlantTasks tasks, int i)
    {
        tasks.All[i].Do();
        for (int s = 0; s < 200 && !tasks.IsDone(i); s++) { site.Run(1); tasks.Look(); }
        Assert.True(tasks.IsDone(i), tasks.All[i].Title);
    }

    /// <summary>One cell beside the planned place, at the edge of the yard, and in a corner far from the pond, where it has to be turned.</summary>
    [Theory]
    [InlineData(12, 21)]
    [InlineData(27, 20)]
    [InlineData(33, 33)]
    public void TheFirstPlantIsBuiltAroundTheFireboxThatIsThere(int x, int z)
    {
        var site = PlantSite.Empty();
        var fire = Put(site, "firebox", x, 1, z);
        var tasks = new PlantTasks(site);
        for (int i = 0; i < tasks.All.Count; i++) Finish(site, tasks, i);
        Assert.Equal(fire, One(site, "firebox"));
        Assert.Equal(fire.Cell + Int3.Up, One(site, "boiler").Cell);
        foreach (string once in new[] { "firebox", "boiler", "safety_valve", "well", "hand_pump", "steam_valve", "open_engine", "generator", "lathe" })
            Assert.Single(site.Sim.Entities.All, e => e.Def.Name == once);
    }

    [Fact]
    public void ATaskGoesOnWithTheWellAndThePumpThatAreThere()
    {
        var site = PlantSite.Empty();
        Put(site, "firebox", 12, 1, 21);
        Put(site, "boiler", 12, 2, 21);
        Put(site, "safety_valve", 12, 3, 21);
        var well = Put(site, "well", 14, 1, 27);
        var pump = Put(site, "hand_pump", 13, 2, 23, 1); // its way out points away from the boiler
        var tasks = new PlantTasks(site);
        Finish(site, tasks, 0);
        Assert.Single(site.Sim.Entities.All, e => e.Def.Name == "safety_valve");
        Finish(site, tasks, 1);
        Assert.Equal(well, Assert.Single(site.Sim.Entities.All, e => e.Def.Name == "well"));
        Assert.Equal(pump, One(site, "hand_pump"));
        Assert.Equal(3, pump.Rotation);
    }

    [Fact]
    public void WithoutRoomATaskSaysWhatIsInTheWayAndTakesNothing()
    {
        var site = PlantSite.Empty();
        Put(site, "firebox", 12, 1, 21);
        var box = Put(site, "box", 13, 2, 21);
        long iron = site.Sim.Building.Funds!.Has(0, PlantSite.Money);
        var tasks = new PlantTasks(site);
        var not = Assert.Throws<PlantSite.CannotBuild>(() => tasks.All[0].Do());
        Assert.Equal(("boiler", BuildReason.NoSpace), (not.Item!.Def, not.Check!.First));
        Assert.Equal(iron, site.Sim.Building.Funds.Has(0, PlantSite.Money));
        Assert.True(site.Sim.Building.TakeDown(new[] { site.Sim.Building.ThingOf(box)! }).Ok);
        Finish(site, tasks, 0);

        // Something on one side of the boiler only: the plant goes to another.
        Put(site, "box", 16, 1, 21);
        Finish(site, tasks, 1);
        Finish(site, tasks, 2);
        Finish(site, tasks, 3);
    }

    private static double Far(Int3 a, Int3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static string[] Lying(PlantSite site) => site.Sim.Entities.All.Where(e => Scrap.Contains(e.Def.Name)).Select(e => $"{e.Id} {e.Def.Name} {e.Cell}").ToArray();
}
