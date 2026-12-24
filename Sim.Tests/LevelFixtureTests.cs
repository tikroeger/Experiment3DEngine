using Sim;
using Sim.Levels;
using SnowDay;
using static Sim.Tests.LevelSupport;

namespace Sim.Tests;

/// <summary>
/// The levels that exist as C# code, written as level files: the loaded world has to be the
/// code-built one cell for cell, and the named places have to say what the code's fields say.
/// </summary>
public class LevelFixtureTests
{
    [Fact]
    public void TheDemoWorldFileIsTheDemoWorld()
    {
        var code = DemoWorld.Create();
        var level = LoadFile("demo.level");

        AssertSameCells(code, level.World);
        Assert.Equal(new Box3(new Int3(0, -1, 0), new Int3(DemoWorld.Size - 1, DemoWorld.TopY - 1, DemoWorld.Size - 1)), level.Bounds);
        Assert.Equal(Names(code.Materials), Names(level.World.Materials));
        for (int i = 0; i < DemoWorld.PartyStart.Length; i++)
            Assert.Equal(DemoWorld.PartyStart[i], level.Markers[$"party.{i + 1}"].Cell);
        Assert.Equal(
            new Box3(new Int3(DemoWorld.HouseX0, 1, DemoWorld.HouseZ0), new Int3(DemoWorld.HouseX1, DemoWorld.RoofY - 1, DemoWorld.HouseZ1)),
            level.Zones["house"].Bounds);
    }

    [Fact]
    public void TheSmallHouseFileIsTheSmallHouse() => CheckSnowLevel(new SmallHouse(), "snow-small-house.level");

    [Fact]
    public void TheCornerHouseFileIsTheCornerHouse() => CheckSnowLevel(new CornerHouse(), "snow-corner-house.level");

    private static void CheckSnowLevel(SnowLevel code, string file)
    {
        var world = code.Create();
        var level = LoadFile(file);

        // Geometry.
        AssertSameCells(world, level.World);
        Assert.Equal(new Box3(new Int3(0, -1, 0), new Int3(code.SizeX - 1, SnowLevel.TopY - 1, code.SizeZ - 1)), level.Bounds);
        Assert.Equal(code.Name, level.Name);
        Assert.Equal(Names(world.Materials), Names(level.World.Materials));
        foreach (string name in new[] { "road", "paving", "fence" })
        {
            MaterialDef a = world.Materials[world.Materials.Id(name)], b = level.World.Materials[level.World.Materials.Id(name)];
            Assert.Equal(a, b);
        }

        // Named places.
        Assert.Equal(code.Bed, level.Markers["bed"].Cell);
        Assert.Equal(code.FrontDoor, level.Markers["frontdoor"].Cell);
        Assert.Equal(code.Fireplace, level.Markers["fireplace"].Cell);
        Assert.Equal(code.BusStop, level.Markers["busstop"].Cell);
        Assert.Equal(code.Letterbox, level.Markers["letterbox"].Cell);
        Assert.Equal(code.Centre, level.Markers["centre"].Cell);

        // The house and the bus stop as regions: the same answer for every cell of the level.
        foreach (var c in level.Bounds.Cells())
        {
            Assert.Equal(code.IsIndoors(c), level.Zones.Contains("house", c));
            Assert.Equal(code.IsBusStop(c), level.Zones.Contains("busstop", c));
        }

        // Streets with their ridges and plough times.
        var streets = level.Zones.All.Where(z => z.HasTag("street")).ToList();
        Assert.Equal(code.Streets.Count, streets.Count);
        foreach (var street in code.Streets)
        {
            var zone = streets.Single(z => z.Bounds == BoxOf(street.Road));
            Assert.Equal(street.PloughAt, zone.Data.Int("plough", -1));
            var ridge = level.Zones[zone.Data.Ref("ridge")!];
            Assert.Equal(BoxOf(street.Ridge), ridge.Bounds);
        }

        // Jobs: who pays how much for which cells.
        var jobs = level.Zones.All.Where(z => z.HasTag("job")).ToList();
        Assert.Equal(code.Jobs.Count, jobs.Count);
        foreach (var job in code.Jobs)
        {
            var zone = jobs.Single(z => z.Data.Text("client") == job.Client);
            Assert.Equal(job.Task, zone.Data.Text("task"));
            Assert.Equal(job.Pay, zone.Data.Int("pay"));
            Assert.Equal(job.Place.ToHashSet(), zone.Cells().ToHashSet());
        }

        // Neighbours: a home, a shelter and a stroll, found through references.
        var people = level.ObjectsOfType("neighbour").ToList();
        Assert.Equal(code.Neighbours.Count, people.Count);
        foreach (var neighbour in code.Neighbours)
        {
            var obj = people.Single(o => o.Data.Text("name") == neighbour.Name);
            Assert.Equal(neighbour.Home, level.Markers[obj.Data.Ref("home")!].Cell);
            Assert.Equal(neighbour.Home, obj.Cell);
            Assert.Equal(neighbour.Shelter, level.Markers[obj.Data.Ref("shelter")!].Cell);
            var route = level.Routes[obj.Data.Ref("stroll")!];
            int[] waits = route.Data.Ints("wait");
            Assert.Equal(neighbour.Stroll.Count, route.Points.Count);
            for (int i = 0; i < route.Points.Count; i++)
            {
                Assert.Equal(neighbour.Stroll[i].Cell, route.Points[i].Cell);
                Assert.Equal(neighbour.Stroll[i].Facing!.Value, route.Points[i].FacingRadians!.Value, 12);
                Assert.Equal(neighbour.Stroll[i].Wait, waits[i]);
            }
            var job = level.Zones[obj.Data.Ref("job")!];
            Assert.Equal(neighbour.Name, job.Data.Text("client"));
        }
        Assert.Empty(level.BrokenReferences());
    }

    private static Box3 BoxOf(Area a) => new(new Int3(a.X0, 1, a.Z0), new Int3(a.X1, 1, a.Z1));

    [Fact]
    public void ASnowLevelLoadsIntoTheGamesOwnMaterials()
    {
        // The game's snow has rules a level file cannot state (it seeps away instead of
        // melting into water). Reading into the game's table keeps them.
        var code = new SmallHouse().Create();
        var level = LoadFile("snow-small-house.level", new LevelReadOptions { Materials = code.Materials });

        Assert.Same(code.Materials, level.World.Materials);
        var snow = level.World.Materials[level.World.Materials.Id("snow")];
        Assert.Null(snow.Melt);
        Assert.NotNull(snow.Evaporate);
        AssertSameCells(code, level.World);
    }

    [Fact]
    public void TheShedPrefabIsFoundNextToTheLevel()
    {
        var level = LoadFile("snow-small-house.level");
        ushort wood = level.World.Materials.Id("wood"), roof = level.World.Materials.Id("roof");
        Assert.Equal(wood, level.World.GetFace(new Int3(26, 1, 22), Axis.Z));
        Assert.Equal(wood, level.World.GetFace(new Int3(29, 2, 24), Axis.X));
        Assert.Equal(roof, level.World.GetFace(new Int3(27, 3, 23), Axis.Y));
    }

    // ---- the museum of the heist (its code lives on another branch) ----

    private const int X0 = 6, X1 = 33, Z0 = 6, Z1 = 23, HallX0 = 17, HallX1 = 22, CrossZ = 13;
    private const int GroundY = 1, UpperY = 4, RoofY = 7, StairX = 17, StairZ0 = 17, StairSteps = 6;

    /// <summary>The world-building part of Heist/HeistLevel.cs, without the entities.</summary>
    private static World MuseumInCode()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("marble", MaterialKind.Solid, 0.82f, 0.80f, 0.76f));
        t.Add(new("plaster", MaterialKind.Solid, 0.70f, 0.66f, 0.58f));
        t.Add(new("railing", MaterialKind.Solid, 0.25f, 0.25f, 0.28f));
        var w = new World(t);
        ushort grass = t.Id("grass"), brick = t.Id("brick"), roof = t.Id("roof"), wood = t.Id("wood");
        ushort marble = t.Id("marble"), plaster = t.Id("plaster"), railing = t.Id("railing");

        w.SetSolidBox(new(0, 0, 0), new(39, 0, 29), grass);
        w.SetSolidBox(new(X0, 0, Z0), new(X1, 0, Z1), marble);
        for (int y = GroundY; y < RoofY; y++)
        {
            for (int x = X0; x <= X1; x++)
            {
                w.SetFace(new(x, y, Z0), Axis.Z, brick);
                w.SetFace(new(x, y, Z1 + 1), Axis.Z, brick);
            }
            for (int z = Z0; z <= Z1; z++)
            {
                w.SetFace(new(X0, y, z), Axis.X, brick);
                w.SetFace(new(X1 + 1, y, z), Axis.X, brick);
                w.SetFace(new(HallX0, y, z), Axis.X, plaster);
                w.SetFace(new(HallX1 + 1, y, z), Axis.X, plaster);
            }
            for (int x = X0; x <= X1; x++)
                if (x < HallX0 || x > HallX1) w.SetFace(new(x, y, CrossZ), Axis.Z, plaster);
        }
        for (int i = 0; i < StairSteps; i++)
        {
            int z = StairZ0 + i, full = (i + 1) / 2;
            for (int k = 0; k < full; k++) w.SetSolid(new(StairX, GroundY + k, z), wood);
            if ((i + 1) % 2 == 1) w.SetSolid(new(StairX, GroundY + full, z), wood, CellShape.Slab);
        }
        for (int z = Z0; z <= Z1; z++)
        for (int x = X0; x <= X1; x++)
        {
            bool stairwell = x == StairX && z >= StairZ0 && z < StairZ0 + StairSteps;
            if (!stairwell) w.SetFace(new(x, UpperY, z), Axis.Y, wood);
            w.SetFace(new(x, RoofY, z), Axis.Y, roof);
        }
        foreach (var pen in new Int3[] { new(2, 1, 27), new(4, 1, 27), new(6, 1, 27) })
        for (int y = 0; y < 2; y++)
        {
            var c = new Int3(pen.X, pen.Y + y, pen.Z);
            w.SetFace(c, Axis.X, railing);
            w.SetFace(new(c.X + 1, c.Y, c.Z), Axis.X, railing);
            w.SetFace(c, Axis.Z, railing);
            w.SetFace(new(c.X, c.Y, c.Z + 1), Axis.Z, railing);
        }

        void Doorway(Int3 cell, Axis axis)
        {
            w.SetFace(cell, axis, 0);
            w.SetFace(cell + Int3.Up, axis, 0);
        }
        Doorway(new(19, GroundY, Z0), Axis.Z);
        Doorway(new(HallX0, GroundY, 9), Axis.X);
        Doorway(new(HallX1 + 1, GroundY, 9), Axis.X);
        Doorway(new(HallX0, GroundY, 15), Axis.X);
        Doorway(new(HallX1 + 1, GroundY, 18), Axis.X);
        Doorway(new(HallX0, UpperY, StairZ0 + StairSteps - 1), Axis.X);
        Doorway(new(HallX1 + 1, UpperY, 18), Axis.X);
        w.SetFace(new(10, GroundY + 1, Z1 + 1), Axis.Z, 0);
        w.SetFace(new(28, GroundY + 1, Z1 + 1), Axis.Z, 0);
        w.SetFace(new(X1 + 1, GroundY + 1, 18), Axis.X, 0);
        w.SetFace(new(10, UpperY + 1, Z1 + 1), Axis.Z, 0);
        w.SetFace(new(X1 + 1, UpperY + 1, 18), Axis.X, 0);
        return w;
    }

    [Fact]
    public void TheMuseumFileHasTheMuseumsGeometry()
    {
        var code = MuseumInCode();
        var level = LoadFile("heist-museum.level");
        AssertSameCells(code, level.World);
        Assert.Equal(Names(code.Materials), Names(level.World.Materials));
    }

    [Fact]
    public void TheMuseumsObjectsSitOnTheFacesTheCodeSpawnsThemOn()
    {
        var level = LoadFile("heist-museum.level");

        // Every door hangs in a face that is open, two cells high.
        var doors = level.ObjectsOfType("heist.door").ToList();
        Assert.Equal(5, doors.Count);
        var expected = new Dictionary<string, (Int3, Axis)>
        {
            ["door.service"] = (new(19, GroundY, Z0), Axis.Z),
            ["door.storage"] = (new(HallX0, GroundY, 9), Axis.X),
            ["door.guard"] = (new(HallX1 + 1, GroundY, 9), Axis.X),
            ["door.vault"] = (new(HallX0, UpperY, 22), Axis.X),
            ["door.office"] = (new(HallX1 + 1, UpperY, 18), Axis.X),
        };
        foreach (var door in doors)
        {
            var face = door.WorldFace!.Value;
            Assert.Equal(expected[door.Data.Text("tag")!], face);
            Assert.Equal(MaterialTable.Air, level.World.GetFace(face.Cell, face.Axis));
            Assert.Equal(MaterialTable.Air, level.World.GetFace(face.Cell + Int3.Up, face.Axis));
        }
        Assert.Equal("vault", doors.Single(d => d.Data.Text("tag") == "door.vault").Data.Text("key"));
        Assert.True(doors.Single(d => d.Data.Text("tag") == "door.vault").Data.Flag("locked"));

        // A lamp hangs under the floor face three cells above the storey's feet level.
        var lamps = level.ObjectsOfType("heist.lamp").Select(l => l.WorldFace!.Value).ToList();
        Assert.Equal(new (Int3, Axis)[]
        {
            (new(19, 4, 9), Axis.Y), (new(19, 4, 19), Axis.Y), (new(28, 4, 9), Axis.Y), (new(12, 7, 20), Axis.Y), (new(28, 7, 18), Axis.Y),
        }, lamps);
        foreach (var (cell, axis) in lamps) Assert.NotEqual(MaterialTable.Air, level.World.GetFace(cell, axis));

        // Factories turn objects into things without the level code knowing what they are.
        var made = new List<string>();
        var factories = new LevelObjectFactories()
            .Register("heist.door", (_, o) => made.Add("door " + o.Data.Text("tag")))
            .Register("window", (_, _) => made.Add("window"));
        var left = level.Build(factories);
        Assert.Equal(5, made.Count(m => m.StartsWith("door ")));
        Assert.Equal(5, made.Count(m => m == "window"));
        Assert.Equal(new[] { "heist.case", "heist.desk", "heist.lamp", "heist.switch" }, left.Select(o => o.Type).Distinct().Order());

        Assert.True(level.Zones.Contains("exit", new Int3(35, 1, 2)));
        Assert.True(level.Zones.Contains("vault", new Int3(10, 4, 18)));
        Assert.Equal(new Int3[] { new(9, 1, 2), new(10, 1, 2), new(11, 1, 2) }, level.Routes["entry"].Cells);
        Assert.Equal("12", level.Settings["light"]);
    }

    [Theory]
    [InlineData("demo.level")]
    [InlineData("snow-small-house.level")]
    [InlineData("snow-corner-house.level")]
    [InlineData("heist-museum.level")]
    public void EveryLevelFileSurvivesWritingAndReading(string file)
    {
        var level = LoadFile(file);
        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text);

        AssertSameCells(level.World, again.World);
        Assert.Equal(level.Bounds, again.Bounds);
        Assert.Equal(level.Name, again.Name);
        Assert.Equal(level.Settings, again.Settings);
        Assert.Equal(Names(level.World.Materials), Names(again.World.Materials));
        Assert.Equal(text, LevelWriter.Write(again));
        // The saved worlds are the same bytes too, places included.
        Assert.Equal(Saved(level.World), Saved(again.World));
    }

    private static List<string> Names(MaterialTable t)
    {
        var names = new List<string>();
        for (ushort i = 0; i < t.Count; i++) names.Add(t[i].Name);
        return names;
    }
}
