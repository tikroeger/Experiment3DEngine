using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>Things that are no boxes (<see cref="EntityDef.Shape"/>), the places where they are worked at (<see cref="WorkPlace"/>), and the two large machines made of both.</summary>
public class WorkPlaceTests
{
    private const int Ground = 1;

    internal static EntityDefTable Defs()
    {
        var defs = PlantBuildTests.Goods();
        defs.Add(new EntityDef("ladder") { Climb = ClimbRules.Ladder });
        // An arch three long and three high, with a lever on top in the middle and a knob on its left foot.
        defs.Add(new EntityDef("arch")
        {
            Size = new(3, 3, 1), BlocksMovement = true,
            Shape = new Int3[] { new(0, 0, 0), new(2, 0, 0), new(0, 1, 0), new(2, 1, 0), new(0, 2, 0), new(1, 2, 0), new(2, 2, 0) },
            WorkPlaces = new WorkPlace[] { new("lever", new(1, 2, 0)) { For = new[] { VerbNames.Toggle } } },
            Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1), new("polish", 0.2, 1) },
        });
        // Stands on its left end; the right one reaches down past the floor.
        defs.Add(new EntityDef("hook") { Size = new(2, 2, 1), BlocksMovement = true, Shape = new Int3[] { new(0, 1, 0), new(1, 1, 0), new(1, 0, 0) }, Foundation = new Int3[] { new(0, 1, 0) } });
        return defs;
    }

    internal static Simulation Hall(int size = 24, bool faults = true)
    {
        var w = new World(MaterialTables.CreateFlammable(), Defs());
        w.SetSolidBox(new(0, -1, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = PlantBuildTests.Define(new Simulation(w) { WeatherArea = (0, 0, size - 1, size - 1, 14) }, costs: false);
        LargeMachines.AddTo(sim);
        if (faults) PlantFaults.AddTo(sim);
        sim.Building.Add(new BuildDef("arch", BuildForm.Stands, "arch"));
        sim.Building.Add(new BuildDef("hook", BuildForm.Stands, "hook"));
        sim.Building.Add(new BuildDef("planks", BuildForm.Floor, "wood"));
        sim.Building.Add(new BuildDef("wall", BuildForm.Wall, "wood"));
        return sim;
    }

    /// <summary>A platform with a ladder at its end that starts on the ground.</summary>
    private static void Platform(Simulation sim, Int3 from, Int3 to, Int3? ladder)
    {
        for (int x = from.X; x <= to.X; x++) for (int z = from.Z; z <= to.Z; z++) sim.World.SetFace(new(x, from.Y, z), Axis.Y, sim.World.Materials.Id("wood"));
        if (ladder is { } foot) for (int y = Ground; y < from.Y; y++) Assert.NotNull(sim.Entities.Spawn("ladder", foot with { Y = y }));
    }

    private static Entity Engine(Simulation sim, int rotation = 0)
    {
        var at = new Int3(8, 0, 8);
        foreach (var c in new Int3[] { new(1, 0, 0), new(2, 0, 0), new(3, 0, 0), new(4, 0, 0) }) sim.World.SetSolid(at + Turning.Cell(c, LargeMachines.EngineType.Size, rotation), 0);
        return PlantBuildTests.Put(sim, LargeMachines.Engine, at, rotation);
    }

    private static void Until(Simulation sim, Func<bool> done, int most = 6000)
    {
        for (int i = 0; i < most && !done(); i++) sim.Step();
        Assert.True(done());
    }

    [Fact]
    public void ItsCellsTurnWithItAndWhatItLeavesFreeIsFree()
    {
        for (int turn = 0; turn < 4; turn++)
        {
            var sim = Hall();
            var arch = PlantBuildTests.Put(sim, "arch", new(5, Ground, 5), turn);
            var cells = sim.Entities.CellsOf(arch);
            Assert.Equal(7, cells.Distinct().Count());
            var gap = new Int3(5, Ground, 5) + Turning.Cell(new(1, 0, 0), arch.Def.Size, turn);
            Assert.DoesNotContain(gap, cells);
            Assert.Empty(sim.Entities.At(gap));
            Assert.True(Nav.IsStandable(sim.World, gap)); // one walks through it
            Assert.False(Nav.IsStandable(sim.World, cells[0]));
            // Another thing fits into the gap, and not into the arch.
            Assert.True(sim.Building.Check("box", gap, 0).Ok);
            Assert.False(sim.Building.Check("box", cells[0], 0).Ok);
            Assert.True(sim.Building.TakeDown(sim.Building.At(cells[^1])).Ok);
            Assert.All(cells, c => Assert.Empty(sim.Entities.At(c)));
        }
    }

    [Fact]
    public void AShapeThatCannotBeIsRefused()
    {
        void Bad(EntityDef def) => Assert.Throws<ArgumentException>(() => new EntityDefTable().Add(def));
        var good = new EntityDef("x") { BlocksMovement = true, Size = new(2, 1, 1), Shape = new Int3[] { default, new(1, 0, 0) } };
        new EntityDefTable().Add(good);
        Bad(good with { Shape = Array.Empty<Int3>() });
        Bad(good with { Shape = new Int3[] { default, default, new(1, 0, 0) } });
        Bad(good with { Shape = new Int3[] { default } });
        Bad(good with { Shape = new Int3[] { default, new(2, 0, 0) } });
        Bad(good with { FaceMounted = true });
        Bad(good with { Foundation = new Int3[] { new(0, 1, 0) } });
        Bad(good with { Foundation = Array.Empty<Int3>() });
        Bad(good with { WorkPlaces = new WorkPlace[] { new("a", default), new("a", new(1, 0, 0)) } });
        Bad(good with { WorkPlaces = new WorkPlace[] { new("", default) } });
        Bad(good with { WorkPlaces = new WorkPlace[] { new("a", new(5, 0, 0)) } });
        Bad(good with { WorkPlaces = new WorkPlace[] { new("a", default) { From = new Int3[] { new(1, 0, 0) } } } });
        Bad(good with { WorkPlaces = new WorkPlace[] { new("a", default) { From = new Int3[] { new(-3, 0, 0) } } } });
    }

    [Fact]
    public void NoFloorOrWallRunsThroughItAndItReachesThroughAnOpening()
    {
        var sim = Hall();
        ushort wood = sim.World.Materials.Id("wood");
        var at = new Int3(5, Ground, 5);
        sim.World.SetFace(at + new Int3(0, 2, 0), Axis.Y, wood);
        Assert.False(sim.Building.Check("arch", at).Ok);
        Assert.Null(sim.Entities.Spawn("arch", at));
        sim.World.SetFace(at + new Int3(0, 2, 0), Axis.Y, 0);
        sim.World.SetFace(at + new Int3(1, 2, 0), Axis.Y, wood); // under the span only
        PlantBuildTests.Put(sim, "arch", at);
        // Nothing can be built through it afterwards, but beside it and over the gap.
        Assert.False(sim.Building.Check("planks", at + new Int3(0, 1, 0)).Ok);
        Assert.True(sim.Building.Check("planks", at + new Int3(1, 1, 0)).Ok);
        Assert.True(sim.Building.Check("planks", at + new Int3(0, 3, 0)).Ok);
        // A level says so too, with the line.
        var again = Hall();
        again.World.SetFace(at + new Int3(0, 2, 0), Axis.Y, wood);
        var ex = Assert.Throws<InvalidOperationException>(() => LevelEntities.SpawnOne(again.World, new("arch", at, null, null, new Dictionary<string, string>()) { Line = 12 }));
        Assert.Contains("line 12", ex.Message);
        Assert.Contains("a wall or floor runs through it", ex.Message);
        Assert.Equal(0, again.Entities.Count);
    }

    [Fact]
    public void ItStandsOnItsFoundation()
    {
        var sim = Hall();
        sim.World.SetSolid(new(6, 0, 5), 0); // the pit for the hook
        Assert.Equal(BuildReason.Unsupported, sim.Building.Check("hook", new(5, 1, 5)).First);
        Assert.True(sim.Building.Check("hook", new(5, 0, 5)).Ok);
        sim.Falls.Enabled = true;
        var hook = PlantBuildTests.Put(sim, "hook", new(5, 0, 5));
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal(new Int3(5, 0, 5), hook.Cell);
        // One works around its foot on the floor, not around the end in the pit.
        Assert.Contains(new Int3(4, 1, 5), sim.InteractionSpots(hook));
        Assert.DoesNotContain(sim.InteractionSpots(hook), c => c.X > 5);
    }

    [Fact]
    public void AVerbIsDoneWhereTheThingSaysAndTheRestAroundItsFoot()
    {
        var sim = Hall();
        sim.Verbs.Register("polish", (_, _, _, _) => true);
        var arch = PlantBuildTests.Put(sim, "arch", new(5, Ground, 5));
        var a = sim.Spawn("a", new(2, Ground, 8));
        Assert.True(sim.PreviewInteract(a, arch, "polish", out _).Accepted);
        Assert.Equal(Reason.WorkPlaceOutOfReach, sim.PreviewInteract(a, arch, VerbNames.Toggle, out _).Why);
        Assert.Equal(Reason.WorkPlaceOutOfReach, sim.OrderInteract(a, arch, VerbNames.Toggle).Why);
        Assert.Equal(WorkPlaceState.NoFooting, Assert.Single(sim.WorkPlacesOf(arch)).State);
        Platform(sim, new(5, Ground + 2, 6), new(7, Ground + 2, 6), null);
        Assert.Equal(WorkPlaceState.NoWay, Assert.Single(sim.WorkPlacesOutOfReach()).State);
        Assert.Equal(Reason.WorkPlaceOutOfReach, sim.OrderInteract(a, arch, VerbNames.Toggle).Why);
        Platform(sim, new(5, Ground + 2, 6), new(7, Ground + 2, 6), new(4, 0, 6));
        Assert.Empty(sim.WorkPlacesOutOfReach());
        Assert.True(sim.OrderInteract(a, arch, VerbNames.Toggle).Accepted);
        Until(sim, () => arch.IsOn);
        Assert.Equal(new Int3(6, Ground + 2, 6), a.Cell);
        Assert.True(sim.CanReach(a, arch, VerbNames.Toggle));
        Assert.False(sim.CanReach(a, arch, "polish"));
        // Whoever cannot climb does not get there, whoever else does.
        var b = sim.Spawn("b", new(2, Ground, 9));
        b.CanClimb = false;
        Assert.Equal(WorkPlaceState.NoWay, Assert.Single(sim.WorkPlacesOf(arch, b)).State);
        Assert.Equal(WorkPlaceState.Reached, Assert.Single(sim.WorkPlacesOf(arch)).State);
        // Not through a wall between.
        sim.World.SetFace(new(6, Ground + 2, 6), Axis.Z, sim.World.Materials.Id("wood"));
        Assert.Equal(WorkPlaceState.NoFooting, Assert.Single(sim.WorkPlacesOf(arch)).State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheBearingOfTheLargeEngineIsOiledFromAPlatform(int turn)
    {
        var sim = Hall();
        var size = LargeMachines.EngineType.Size;
        var fitter = sim.Spawn("f", new(2, Ground, 2));
        // The cursor knows before it stands there.
        Assert.Equal(3, sim.Building.WorkPlaces(LargeMachines.Engine, new(8, 0, 8), turn).Count);
        Assert.Equal(WorkPlaceState.NoFooting, sim.Building.WorkPlaces(LargeMachines.Engine, new(8, 0, 8), turn).Single(p => p.Place.Name == LargeMachines.Bearing).State);
        var engine = Engine(sim, turn);
        Assert.Equal(WorkPlaceState.Reached, sim.WorkPlacesOf(engine).Single(p => p.Place.Name == LargeMachines.Throttle).State);
        Assert.True(sim.Machines.Faults.Set(engine, "dry_bearing", 600));
        Assert.Equal(Reason.WorkPlaceOutOfReach, sim.OrderWork(fitter, JobNames.Mend, engine, data: "dry_bearing").Why);
        Int3 At(int x, int y, int z) => new Int3(8, 0, 8) + Turning.Cell(new(x, y, z), size, turn);
        foreach (int x in new[] { 1, 2, 3 }) sim.World.SetFace(At(x, 3, 3), Axis.Y, sim.World.Materials.Id("wood"));
        for (int y = 1; y < 3; y++) Assert.NotNull(sim.Entities.Spawn("ladder", At(0, y, 3)));
        Assert.Equal(new[] { LargeMachines.Cylinder }, sim.WorkPlacesOutOfReach().Select(p => p.Place.Name));
        Assert.True(sim.OrderWork(fitter, JobNames.Mend, engine, data: "dry_bearing").Accepted);
        Until(sim, () => sim.Machines.Faults.Value(engine, "dry_bearing") == 0);
        Assert.Equal(At(2, 3, 3), fitter.Cell);
        // Hurt, it is mended at the cylinder, from the storey above.
        sim.Machines.Hit(engine, 50);
        Assert.Equal(Reason.WorkPlaceOutOfReach, sim.OrderWork(fitter, JobNames.Repair, engine).Why);
    }

    [Fact]
    public void ThingsThatSayNothingAreWorkedAtAsBefore()
    {
        var sim = Hall();
        var lathe = PlantBuildTests.Put(sim, "lathe", new(5, Ground, 5));
        var box = PlantBuildTests.Put(sim, "engine", new(10, Ground, 5));
        foreach (var e in new[] { lathe, box })
        {
            Assert.Empty(sim.WorkPlacesOf(e));
            Assert.Empty(sim.WorkPlacesFor(e, JobNames.Mend, "dry_bearing"));
            Assert.Equal(sim.InteractionSpots(e), sim.InteractionSpots(e, JobNames.Mend, "dry_bearing"));
        }
        Assert.Empty(sim.WorkPlacesOutOfReach());
        sim.Machines.Faults.Set(box, "dry_bearing", 600);
        var fitter = sim.Spawn("f", new(2, Ground, 2));
        Assert.True(sim.OrderWork(fitter, JobNames.Mend, box, data: "dry_bearing").Accepted);
        // Shut in it is out of reach as it always was.
        for (int x = 9; x <= 12; x++) for (int z = 4; z <= 6; z++) for (int y = 1; y <= 2; y++) if (z != 5 || x is 9 or 12) sim.World.SetSolid(new(x, y, z), sim.World.Materials.Id("stone"));
        Assert.NotEqual(Reason.WorkPlaceOutOfReach, sim.OrderWork(fitter, JobNames.Mend, box, data: "dry_bearing").Why);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void TheLargeEngineTurnsAShaftAndTheFloorAboveHasItsOpenings(int turn)
    {
        var sim = Hall();
        var engine = Engine(sim, turn);
        var net = sim.Networks;
        var origin = engine.Cell;
        var size = engine.Def.Size;
        Int3 At(int x, int y, int z) => origin + Turning.Cell(new(x, y, z), size, turn);
        // Its floor above, everywhere but where it comes through.
        var cells = sim.Entities.CellsOf(engine).ToHashSet();
        int openings = 0;
        for (int x = 6; x < 18; x++) for (int z = 6; z < 18; z++)
            if (cells.Contains(new(x, 5, z)) && cells.Contains(new(x, 4, z))) openings++;
            else { Assert.True(sim.Building.Check("planks", new Int3(x, 5, z)).Ok || !cells.Contains(new(x, 5, z))); sim.World.SetFace(new(x, 5, z), Axis.Y, sim.World.Materials.Id("wood")); }
        Assert.Equal(4 + 4, openings);
        for (int x = 1; x > -6; x--) net.AddSegment(At(x, 4, 1), net.Catalog.KindId("wrapped_steam_pipe"));
        net.AddNode(new NetworkNodeDef("steam", 400, NetworkPortDef.Out("steam", 1) with { UpTo = 700 }), At(1, 4, 1));
        net.AddNode(new NetworkNodeDef("dry", 400, NetworkPortDef.In("water", 1)), At(1, 4, 1));
        net.AddSegment(At(4, 4, 1), net.Catalog.KindId("steam_pipe"));
        net.AddNode(new NetworkNodeDef("away", 400, NetworkPortDef.In("steam", 1)), At(4, 4, 1));
        net.AddNode(new NetworkNodeDef("away_water", 400, NetworkPortDef.In("water", 1)), At(4, 4, 1));
        ushort shaft = net.Catalog.KindId("shaft");
        net.AddSegment(At(2, 2, 3), shaft);
        net.AddNode(new NetworkNodeDef("load", 400, NetworkPortDef.In("rotation", 1) with { From = 200, Full = 300 }), At(2, 2, 3));
        sim.Steps(1200);
        Assert.True(sim.Machines.Of(engine)!.Node!.TotalCycles > 500, $"{sim.Machines.Of(engine)!.Node!.TotalCycles} cycles, steam {net.StateAt(At(1, 4, 1), net.Catalog.KindId("wrapped_steam_pipe"))}, exhaust {net.StateAt(At(4, 4, 1), net.Catalog.KindId("steam_pipe"))}, shaft {net.StateAt(At(2, 2, 3), shaft)}");
        Assert.True(net.StateAt(At(2, 2, 3), shaft).Speed > 150, $"{net.StateAt(At(2, 2, 3), shaft)} after {sim.Machines.Of(engine)!.Node!.TotalCycles}");
        // It can be hurt in the wheel as in the cylinder: it is one thing.
        Assert.Contains(engine, sim.Entities.At(At(3, 0, 0)));
        Assert.Contains(engine, sim.Entities.At(At(3, 5, 2)));
    }

    [Fact]
    public void TheTallBoilerIsFiredBelowAndMakesSteamAbove()
    {
        var sim = Hall();
        var at = new Int3(8, Ground, 8);
        var boiler = PlantBuildTests.Put(sim, LargeMachines.Boiler, at);
        var net = sim.Networks;
        ushort vessel = net.Catalog.KindId("boiler");
        Assert.False(net.TryGetSegment(at, vessel, out _));
        Assert.True(net.TryGetSegment(at + new Int3(1, 8, 0), vessel, out _));
        net.Put(at + new Int3(1, 8, 0), vessel, PlantKit.Water, 6000, 20);
        var stoker = sim.Spawn("s", new(3, Ground, 3));
        sim.Crew.Enlist(stoker);
        var heap = PlantBuildTests.Put(sim, "box", new(4, Ground, 4));
        sim.Machines.Put(heap, sim.World.EntityDefs["coal"], 200);
        sim.Crew.Add(sim.World.EntityDefs["coal"], 30, heap, boiler, keep: true);
        Until(sim, () => sim.Machines.CountOf(boiler, sim.World.EntityDefs["coal"]) > 0, 20000);
        Assert.Equal(new Int3(9, Ground, 7), stoker.Cell); // before the fire door
        int before = net.StateAt(at + new Int3(1, 8, 0), vessel).Pressure;
        var seen = new List<NetworkState>();
        for (int i = 0; i < 12 && seen.All(x => x.Pressure <= before + 300); i++)
        {
            sim.Steps(100);
            seen.Add(net.StateAt(at + new Int3(1, 8, 0), vessel));
        }
        Assert.True(seen[^1].Pressure > before + 300, string.Join("\n", seen));
        Assert.Contains(sim.WorkPlacesOutOfReach(), p => p.Place.Name == LargeMachines.Drum && p.State == WorkPlaceState.NoFooting);
        var file = PlantWorld.Bytes(sim);
        var other = Hall();
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        Assert.Equal(file, PlantWorld.Bytes(other));
        sim.Steps(100);
        other.Steps(100);
        Assert.Equal(PlantWorld.Bytes(sim), PlantWorld.Bytes(other));
    }

    [Fact]
    public void WhoeverDoesNotAskForThemHasNothingOfThem()
    {
        var sim = PlantBuildTests.Yard();
        PlantFaults.AddTo(sim);
        Assert.Null(sim.Building.DefOf(LargeMachines.Engine));
        Assert.False(sim.World.EntityDefs.TryGet(LargeMachines.Boiler, out _));
        Assert.DoesNotContain(LargeMachines.Engine, sim.Machines.Faults.DefOf("dry_bearing")!.On);
    }
}
