using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>The fixture with three floors and a ship (Levels/storeys.level): everybody gets where they should, and nobody where they should not.</summary>
public class StoreysTests
{
    private static StoreysSite New() => new(File.ReadAllText(Path.Combine(LevelSupport.LevelsFolder(), StoreysSite.LevelName)));

    private static void Go(Simulation sim, Agent a, Int3 to)
    {
        var order = sim.OrderMove(a, to);
        Assert.True(order.Accepted, $"{a.Name} to {to}: {order.Why}");
        for (int i = 0; i < 6000 && a.Moving; i++) sim.Step();
        Assert.Equal(to, a.Cell);
    }

    /// <summary>To look at it, nobody has to look after it: the drum is fed, the wheel turns, and the valves keep up with the fire.</summary>
    [Fact]
    public void LeftToItselfTheWheelTurnsAndNothingBursts()
    {
        var site = New();
        var (boiler, engine) = (site.Sim.Machines.Of(site.Find("boiler"))!, site.Sim.Machines.Of(site.Find("engine"))!);
        for (int i = 0; i < 10 * 3600; i++) site.Sim.Step();
        Assert.False(boiler.Broken);
        Assert.True(engine.Node!.Speed > 800);
        Assert.InRange(site.Sim.Networks.StateAt(site.Find("boiler").Cell + new Int3(1, 8, 1), site.Sim.Networks.Catalog.KindId("boiler")).Level, 300, 1000);
    }

    [Fact]
    public void EveryWorkPlaceCanBeReachedAndNoneWithoutItsLadder()
    {
        var site = New();
        Assert.Equal(5, site.World.Entities.All.Sum(e => site.Sim.WorkPlacesOf(e).Count));
        Assert.Empty(site.Sim.WorkPlacesOutOfReach());
        // The oiler is in the ship and gets to none.
        Assert.Equal(5, site.Sim.WorkPlacesOutOfReach(site.Oiler).Count);
        site.World.Entities.Remove(site.World.Entities.LadderIn(new(12, 5, 6))!);
        var lost = Assert.Single(site.Sim.WorkPlacesOutOfReach());
        Assert.Equal((LargeMachines.Bearing, WorkPlaceState.NoWay), (lost.Place.Name, lost.State));
    }

    [Fact]
    public void OneGetsFromTheCellarToTheGalleryAndMendsWhatIsThere()
    {
        var site = New();
        var (sim, fitter, engine) = (site.Sim, site.Fitter, site.Find("engine"));
        Go(sim, fitter, new(3, 1, 3));
        Go(sim, fitter, new(12, 9, 2)); // behind the wheel
        Go(sim, fitter, new(18, 5, 2));
        Assert.True(sim.Machines.Faults.Set(engine, "dry_bearing", 500));
        Assert.True(sim.OrderWork(fitter, JobNames.Mend, engine, data: "dry_bearing").Accepted);
        for (int i = 0; i < 6000 && fitter.Job != null; i++) sim.Step();
        Assert.Equal(0, sim.Machines.Faults.Value(engine, "dry_bearing"));
        Assert.Equal(new Int3(14, 7, 6), fitter.Cell);
        sim.Machines.Hit(engine, 30);
        Assert.True(sim.OrderWork(fitter, JobNames.Repair, engine).Accepted);
        for (int i = 0; i < 9000 && fitter.Job != null; i++) sim.Step();
        Assert.Equal(9, fitter.Cell.Y);
    }

    [Fact]
    public void TheStokerFiresTheBoilerFromBelowAndSteamComesOutAbove()
    {
        var site = New();
        var sim = site.Sim;
        var main = sim.Machines.Of(site.Find("main"))!.Node!;
        ushort pipe = sim.Networks.Catalog.KindId("wrapped_steam_pipe"), shaft = sim.Networks.Catalog.KindId("shaft");
        main.Opening = 300;
        int fastest = 0, highest = 0;
        for (int i = 0; i < 300 && fastest < 60; i++)
        {
            sim.Steps(20);
            Assert.True(site.Stoker.Cell.Y == 1, $"{site.Stoker.Cell}");
            highest = Math.Max(highest, sim.Networks.StateAt(new(13, 8, 4), pipe).Pressure);
            fastest = Math.Max(fastest, sim.Networks.StateAt(new(14, 6, 6), shaft).Speed);
        }
        Assert.True(highest > 100 && fastest >= 60, $"{highest} in the pipe, {fastest} turns");
        Assert.DoesNotContain(sim.Machines.All, m => m.Status == MachineStatus.Broken);
    }

    [Fact]
    public void InTheShipOneCrawlsUnderThePlatesAndGetsPastTheOther()
    {
        var site = New();
        var (sim, oiler, mate) = (site.Sim, site.Oiler, site.Mate);
        var bilge = site.Find("bilge");
        Assert.True(Nav.IsCrawlway(site.World, new(31, 1, 6)));
        Assert.False(sim.PreviewInteract(mate, bilge, VerbNames.Unload, out var way).Accepted, string.Join(" ", way?.Cells ?? Array.Empty<Int3>()));
        Assert.Equal(Reason.CannotCrawl, sim.WhyNotCrawl(mate, new(31, 1, 6)));
        // They change places in one gangway, one cell wide.
        Go(sim, mate, new(37, 2, 4));
        Assert.True(sim.OrderMove(oiler, new(37, 2, 4)).Accepted);
        Assert.True(sim.OrderMove(mate, new(28, 2, 4)).Accepted);
        for (int i = 0; i < 2500 && (oiler.Moving || mate.Moving); i++) sim.Step();
        Assert.Equal((new Int3(37, 2, 4), new Int3(28, 2, 4)), (oiler.Cell, mate.Cell));
        Assert.True(sim.OrderInteract(oiler, bilge, VerbNames.Unload).Accepted);
        for (int i = 0; i < 6000 && oiler.Job != null; i++) sim.Step();
        Assert.True(sim.IsCrawling(oiler));
        Assert.Equal(3, sim.Entities.CarriedWeight(oiler));
        Go(sim, oiler, new(30, 6, 6)); // out by the ladder, and up on deck
        Assert.False(sim.IsCrawling(oiler));
    }

    [Fact]
    public void ItsWalksAreAsTheyShouldBe()
    {
        var w = New().World;
        ushort grating = w.Materials.Id("grating");
        // No walk is deeper than 3 m, but where it leads from one to the next.
        foreach (int y in new[] { 6, 7, 9 })
            for (int x = 0; x < 41; x++)
            {
                int deep = 0;
                for (int z = 0; z < 13; z++)
                {
                    deep = w.GetFace(new(x, y, z), Axis.Y) == grating ? deep + 1 : 0;
                    Assert.True(deep <= 3 || y == 9 && x is 7 or 8, $"{x},{y},{z}");
                }
            }
        // Nobody can walk off the gallery or the platform.
        foreach (var c in w.Markers["fitter"] is var m ? Nav.NearbyStandable(w, m.Cell, 600) : new())
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var beside = c + new Int3(dx, 0, dz);
                if (c.Y is not (7 or 9) || Nav.IsPerch(w, c) || Nav.IsPerch(w, beside) || Nav.IsPerch(w, beside + Int3.Down) || w.GetFace(beside, Axis.Y) != 0) continue;
                Assert.True(w.Entities.FaceBlocksMovement(FaceRef.Between(c, beside)) || w.Entities.At(beside).Any(e => e.Def.BlocksMovement) || w.WallBetween(c, beside), $"{c} to {beside}");
            }
    }

    [Fact]
    public void ItIsSavedAndGoesOnTheSame()
    {
        var site = New();
        site.Sim.OrderMove(site.Oiler, new(31, 1, 6));
        site.Sim.Steps(60);
        var file = PlantWorld.Bytes(site.Sim);
        var other = New();
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        Assert.Equal(file, PlantWorld.Bytes(other.Sim));
        for (int i = 0; i < 5; i++)
        {
            site.Sim.Steps(40);
            other.Sim.Steps(40);
            Assert.Equal(PlantWorld.Bytes(site.Sim), PlantWorld.Bytes(other.Sim));
        }
    }
}
