using System.Diagnostics;
using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>
/// One small test per defect a review of the level code found: places that could be built
/// but not saved, lookups that never came back, text the writer wrote and the reader could
/// not read, and what a prefab lost when it was stamped.
/// </summary>
public class LevelReviewTests
{
    private static World NewWorld() => new(MaterialTable.CreateDefault());
    private static byte[] Saved(World w) => LoadFixTests.Saved(w);
    private static void Load(World w, byte[] file) => LoadFixTests.Load(w, file);
    private static Box3 Box(int x0, int y0, int z0, int x1, int y1, int z1) => new(new(x0, y0, z0), new(x1, y1, z1));
    private static Level Rewritten(Level level) => LevelReader.Read(LevelWriter.Write(level));

    /// <summary>Saves, loads into a fresh world and saves again: the same bytes.</summary>
    private static void MustLoad(World w)
    {
        var file = Saved(w);
        var again = NewWorld();
        Load(again, file);
        Assert.Equal(LoadFixTests.Unzip(file), LoadFixTests.Unzip(Saved(again)));
    }

    /// <summary>Runs something that must come to an end on its own.</summary>
    private static void Within(int seconds, Action work)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(seconds * 1000), $"still running after {seconds} s");
        if (failure != null) throw new Exception(failure.GetType().Name + ": " + failure.Message, failure);
    }

    // ---- saves ----

    [Theory]
    [InlineData(-90)]
    [InlineData(360)]
    [InlineData(450)]
    [InlineData(-1)]
    public void ARoutePointWithAnyFacingCanBeSavedAndLoaded(int facing)
    {
        var w = NewWorld();
        w.Routes.Set(new Route("r", new[] { new RoutePoint(new(1, 1, 1), facing) }));
        Assert.Equal(Facing.Normalize(facing), w.Routes["r"].Points[0].Facing);
        var again = NewWorld();
        Load(again, Saved(w));
        Assert.Equal(Facing.Normalize(facing), again.Routes["r"].Points[0].Facing);
        Assert.Equal(w.Routes["r"].Points[0], again.Routes["r"].Points[0]);
    }

    [Fact]
    public void ARoutePointIsTheSameHoweverItIsMade()
    {
        var plain = new RoutePoint(new(1, 2, 3), 90);
        Assert.Equal(plain, new RoutePoint(new(1, 2, 3), 450, ""));
        Assert.Equal(plain, new RoutePoint { Cell = new(1, 2, 3), Facing = -270, Marker = "" });
        Assert.Equal(plain, plain with { Facing = 810 });
        Assert.Null(default(RoutePoint).Facing);
    }

    [Fact]
    public void WhatCannotBeSavedCannotBeBuilt()
    {
        var box = new[] { Box(0, 0, 0, 1, 1, 1) };
        Assert.Throws<ArgumentException>(() => new Zone("z", box, new string[] { null! }));
        Assert.Throws<ArgumentException>(() => new Zone("z", box, null, new Dictionary<string, string> { ["k"] = null! }));
        Assert.Throws<ArgumentException>(() => new Marker("m", default, null, new Dictionary<string, string> { ["k"] = null! }));
        Assert.Throws<ArgumentException>(() => new Route("r", new[] { new RoutePoint(default) }, new Dictionary<string, string> { ["k"] = null! }));
    }

    [Fact]
    public void TwoNamesWithHalfSurrogatesSaveAndLoad()
    {
        var w = NewWorld();
        w.Markers.Set(new Marker("a\uD800", default));
        w.Markers.Set(new Marker("a\uD801", default));
        MustLoad(w);
        var again = NewWorld();
        Load(again, Saved(w));
        Assert.True(again.Markers.Has("a\uD800") && again.Markers.Has("a\uD801"));
    }

    [Fact]
    public void OddNamesSaveAndLoad()
    {
        var w = NewWorld();
        foreach (var n in new[] { " ", "\n", "\0", "ä\u2028", "\"", "//", "@x", ",", "İı", "😀", "\r\n" })
        {
            w.Markers.Set(new Marker(n, new(int.MinValue, 0, int.MaxValue), 7, new Dictionary<string, string> { [n] = n, [""] = "" }));
            w.Zones.Set(new Zone(n, new[] { Box(1, 1, 1, 2, 2, 2) }, new[] { n, "" }));
            w.Routes.Set(new Route(n, new[] { new RoutePoint(default, 3, n) }));
        }
        MustLoad(w);
    }

    [Fact]
    public void AThrowingZoneHandlerDoesNotCostTheMarkersOfTheFile()
    {
        var source = NewWorld();
        source.Zones.Set(new Zone("z", new[] { Box(0, 0, 0, 1, 1, 1) }));
        source.Markers.Set(new Marker("new", default));
        source.Routes.Set(new Route("new", new[] { new RoutePoint(default) }));
        var w = NewWorld();
        w.Zones.Changed += _ => throw new Exception("game bug");
        Assert.ThrowsAny<Exception>(() => Load(w, Saved(source)));
        Assert.Equal((1, 1, 1), (w.Zones.Count, w.Markers.Count, w.Routes.Count));
    }

    [Fact]
    public void AThrowingZoneHandlerDoesNotKeepTheOldMarkersOverAFileWithoutPlaces()
    {
        var plain = NewWorld();
        plain.SetSolid(default, 1);
        var w = NewWorld();
        w.Zones.Set(new Zone("z", new[] { Box(0, 0, 0, 1, 1, 1) }));
        w.Markers.Set(new Marker("old", default));
        w.Zones.Changed += _ => throw new Exception("game bug");
        Assert.ThrowsAny<Exception>(() => Load(w, OldFormats.Write(plain, 5))); // no places block
        Assert.Equal((0, 0), (w.Zones.Count, w.Markers.Count));
    }

    [Fact]
    public void EveryListenerHearsEveryNameOfALoadEvenIfOneFails()
    {
        var source = NewWorld();
        source.Zones.Set(new Zone("a", new[] { Box(0, 0, 0, 1, 1, 1) }));
        source.Zones.Set(new Zone("b", new[] { Box(0, 0, 0, 1, 1, 1) }));
        source.Markers.Set(new Marker("m", default));
        source.Routes.Set(new Route("r", new[] { new RoutePoint(default) }));
        var w = NewWorld();
        w.Zones.Set(new Zone("old", new[] { Box(0, 0, 0, 1, 1, 1) }));
        var heard = new List<string>();
        w.Zones.Changed += _ => throw new Exception("game bug");
        // Whoever hears of a place finds everything of the file already there.
        w.Zones.Changed += n => heard.Add($"zone {n} ({w.Zones.Count} {w.Markers.Count} {w.Routes.Count})");
        w.Markers.Changed += n => heard.Add($"marker {n} ({w.Zones.Count} {w.Markers.Count} {w.Routes.Count})");
        w.Routes.Changed += n => heard.Add($"route {n} ({w.Zones.Count} {w.Markers.Count} {w.Routes.Count})");
        Assert.ThrowsAny<Exception>(() => Load(w, Saved(source)));
        Assert.Equal(new[] { "zone a (2 1 1)", "zone b (2 1 1)", "zone old (2 1 1)", "marker m (2 1 1)", "route r (2 1 1)" }, heard);

        heard.Clear();
        var failure = Assert.Throws<AggregateException>(() => w.Zones.Clear());
        Assert.Equal(2, failure.InnerExceptions.Count);
        Assert.Equal(new[] { "zone a (0 1 1)", "zone b (0 1 1)" }, heard);
    }

    [Fact]
    public void ASaveFromAZoneHandlerWhileLoadingHoldsTheMarkersOfTheFile()
    {
        var source = NewWorld();
        source.Zones.Set(new Zone("z", new[] { Box(0, 0, 0, 1, 1, 1) }));
        source.Markers.Set(new Marker("m", default));
        var w = NewWorld();
        byte[]? file = null;
        w.Zones.Changed += _ => file = Saved(w);
        Load(w, Saved(source));
        var again = NewWorld();
        Load(again, file!);
        Assert.Equal((1, 1), (again.Zones.Count, again.Markers.Count));
    }

    [Fact]
    public void AVeryLargeZoneCanBeAskedFor()
    {
        // "The whole map."
        var w = NewWorld();
        w.Zones.Set(new Zone("everywhere", new[] { Box(-100_000, -1000, -100_000, 100_000, 1000, 100_000) }));
        Within(10, () =>
        {
            var found = new List<Zone>();
            w.Zones.At(new(1, 1, 1), found);
            Assert.Single(found);
        });
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(4000)]
    [InlineData(16000)]
    public void TheFirstLookupInALargeZoneIsQuickAndSmall(int side)
    {
        var w = NewWorld();
        w.Zones.Set(new Zone("map", new[] { Box(0, 0, 0, side - 1, 255, side - 1) }));
        long before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        var found = new List<Zone>();
        w.Zones.At(new(1, 1, 1), found);
        long megabytes = (GC.GetAllocatedBytesForCurrentThread() - before) >> 20;
        Assert.Single(found);
        Assert.True(megabytes < 64, $"the first lookup took {megabytes} MB");
        Assert.True(clock.ElapsedMilliseconds < 3000, $"the first lookup took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void LargeAndSmallZonesComeInOrderOfTheirNames()
    {
        var w = NewWorld();
        w.Zones.Set(new Zone("b-map", new[] { Box(-100_000, 0, -100_000, 100_000, 0, 100_000) }, new[] { "t" }));
        w.Zones.Set(new Zone("a-room", new[] { Box(0, 0, 0, 3, 0, 3) }, new[] { "t" }));
        w.Zones.Set(new Zone("c-room", new[] { Box(0, 0, 0, 3, 0, 3) }));
        w.Zones.Set(new Zone("d-map", new[] { Box(-100_000, 0, 0, 100_000, 0, 0), Box(0, 0, -100_000, 0, 0, 100_000) }));
        var found = new List<Zone>();
        w.Zones.At(new(1, 0, 0), found);
        Assert.Equal(new[] { "a-room", "b-map", "c-room", "d-map" }, found.Select(z => z.Name));
        Assert.Equal("a-room", w.Zones.FirstAt(new(1, 0, 0), "t")!.Name);
        Assert.Equal("b-map", w.Zones.FirstAt(new(50, 0, 50), "t")!.Name);
        found.Clear();
        w.Zones.At(new(50, 0, 50), found);
        Assert.Equal(new[] { "b-map" }, found.Select(z => z.Name));
        w.Zones.Remove("b-map");
        Assert.Null(w.Zones.FirstAt(new(50, 0, 50), "t"));
    }

    // ---- writer against reader ----

    [Fact]
    public void AWorldWithAZoneAboveItsGroundIsWrittenReadably()
    {
        var w = NewWorld();
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        w.Zones.Set(new Zone("yard", new[] { Box(0, 1, 0, 9, 2, 9) }));
        w.Markers.Set(new Marker("spawn", new(4, 1, 4)));
        w.Routes.Set(new Route("up", new[] { new RoutePoint(new(4, 5, 4)) }));
        var level = LevelReader.Read(LevelWriter.Write(w));
        Assert.True(level.Zones.Has("yard") && level.Markers.Has("spawn") && level.Routes.Has("up"));
        Assert.Equal(Box(0, 0, 0, 9, 5, 9), level.Bounds);
    }

    [Fact]
    public void AShippedLevelsWorldIsWrittenReadably()
    {
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(LevelSupport.LevelsFolder(), "*.level"))
        {
            var level = LevelReader.Load(file);
            try { LevelReader.Read(LevelWriter.Write(level.World)); }
            catch (LevelFormatException e) { bad.Add(Path.GetFileName(file) + " -> " + e.Message); }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Theory]
    [InlineData("name \"House, garden\"")]
    [InlineData("name @home")]
    [InlineData("name \"a\tb\"")]
    [InlineData("set text=\"a\tb\"")]
    [InlineData("marker m 0,0,0 text=\"a\tb\"")]
    [InlineData("set text=\"first line\\nsecond\\r\\n\\tthird \\\\n\"")]
    public void WhatTheReaderAcceptsTheWriterWrites(string line)
    {
        var level = LevelReader.Read("level 1\nsize 2 2 2\n" + line + "\n");
        var again = Rewritten(level);
        Assert.Equal(level.Name, again.Name);
        Assert.Equal(level.Settings, again.Settings);
        Assert.Equal(level.Markers.All.Select(m => m.Data.Text("text")), again.Markers.All.Select(m => m.Data.Text("text")));
    }

    [Fact]
    public void TextInQuotesCanHoldLineBreaks()
    {
        var level = LevelReader.Read("level 1\nsize 1 1 1\nset sign=\"Keep out\\nThis means you\" path=\"C:\\\\new\\\\table\"\n");
        Assert.Equal("Keep out\nThis means you", level.Settings["sign"]);
        Assert.Equal("C:\\new\\table", level.Settings["path"]);
        Assert.Contains("set path=\"C:\\\\new\\\\table\"\nset sign=\"Keep out\\nThis means you\"\n", LevelWriter.Write(level));
    }

    [Theory]
    [InlineData("set a=b\0c", 3, 8)]
    [InlineData("set a=\"b\u0001c\"", 3, 9)]
    [InlineData("name \u007f", 3, 6)]
    public void AControlCharacterIsNotPartOfALevelFile(string line, int atLine, int atColumn)
    {
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\nsize 1 1 1\n" + line + "\n"));
        Assert.Equal((atLine, atColumn), (e.Line, e.Column));
        Assert.Contains("control character", e.Problem);
    }

    [Fact]
    public void ARoofOnTopOfTheHighestCellSurvivesWriting()
    {
        var level = LevelReader.Read("level 1\nsize 3 2 3\nwall wood 0,0,0..2,1,2 around\nwall roof 0,1,0..2,1,2 up\n");
        ushort roof = level.World.Materials.Id("roof");
        Assert.Equal(roof, level.World.GetFace(new(1, 2, 1), Axis.Y));
        string text = LevelWriter.Write(level);
        Assert.Contains("\nwall roof 0,1,0..2,1,2 up\n", text);
        var again = LevelReader.Read(text);
        Assert.Equal(roof, again.World.GetFace(new(1, 2, 1), Axis.Y));
        Assert.Equal(level.Bounds, again.Bounds);
        LevelSupport.AssertSameCells(level.World, again.World);
        Assert.Equal(text, LevelWriter.Write(again));
    }

    [Fact]
    public void ARoofOfSeveralMaterialsWithHolesSurvivesWriting()
    {
        var level = LevelReader.Read("level 1\norigin -2,3,-2\nsize 5 1 4\n" +
                                     "wall roof -2,3,-2..2,3,1 up\nwall wood -1,3,-1..0,3,0 up\nwall none 2,3,1 up\nwall none -2,3,-2 up\n");
        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text);
        LevelSupport.AssertSameCells(level.World, again.World);
        Assert.Equal(text, LevelWriter.Write(again));
        Assert.Equal(level.World.Materials.Id("wood"), again.World.GetFace(new(0, 4, 0), Axis.Y));
        Assert.Equal(MaterialTable.Air, again.World.GetFace(new(2, 4, 1), Axis.Y));
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("replace")]
    public void ARoofOnTopOfAPrefabIsStamped(string mode)
    {
        var level = LevelReader.Read("level 1\nsize 9 6 9\nprefab hut\nsize 3 2 3\nwall wood 0,0,0..2,1,2 around\nwall roof 0,1,0..2,1,2 up\nend prefab\n" +
                                     "stamp hut 3,0,3 mode=" + mode + "\n");
        var w = level.World;
        Assert.Equal(w.Materials.Id("wood"), w.GetFace(new(3, 1, 3), Axis.X));
        Assert.Equal(w.Materials.Id("wood"), w.GetFace(new(6, 1, 3), Axis.X)); // the far side is copied
        Assert.Equal(w.Materials.Id("roof"), w.GetFace(new(4, 2, 4), Axis.Y));
    }

    [Fact]
    public void AMaterialWithASpaceInTheGamesTableIsWrittenReadably()
    {
        MaterialTable Table()
        {
            var t = MaterialTable.CreateDefault();
            t.Add(new("old stone", MaterialKind.Solid, .5f, .5f, .5f));
            return t;
        }
        var w = new World(Table());
        ushort old = w.Materials.Id("old stone");
        w.SetSolid(default, old);
        w.SetFace(new(0, 0, 0), Axis.X, old);
        w.SetSolid(new(0, 2, 0), w.Materials.Id("wood"), CellShape.Slab);
        string text = LevelWriter.Write(w, new LevelWriteOptions { BaseMaterials = Table() });
        LevelSupport.AssertSameCells(w, LevelReader.Read(text, new LevelReadOptions { Materials = Table() }).World);

        // And as a material of the level's own, named in the file.
        string own = LevelWriter.Write(w);
        Assert.Contains("material \"old stone\" kind=solid", own);
        LevelSupport.AssertSameCells(w, LevelReader.Read(own).World);
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("conductivity")]
    [InlineData("colour")]
    [InlineData("nameless")]
    public void AMaterialALevelFileCannotSayIsRefused(string what)
    {
        var t = MaterialTable.CreateDefault();
        switch (what)
        {
            case "kind":
                t = new MaterialTable();
                t.Add(new("sand", MaterialKind.Solid, 1, 1, 1));
                break;
            case "conductivity": t.Add(new("copper", MaterialKind.Solid, 1, 1, 1) { Conductivity = 200 }); break;
            case "colour": t.Add(new("neon", MaterialKind.Solid, 2.5f, 1, 1)); break;
            default: t.Add(new("", MaterialKind.Solid, 1, 1, 1)); break;
        }
        var w = new World(t);
        w.SetSolid(default, (ushort)(t.Count - 1));
        var e = Assert.Throws<ArgumentException>(() => LevelWriter.Write(w));
        Assert.Contains("level file", e.Message);
    }

    [Theory]
    [InlineData(20000)]
    [InlineData(-2000)]
    public void AnAmbientTemperatureALevelFileCannotSayIsRefused(int celsius)
    {
        var w = NewWorld();
        w.AmbientTemperature = celsius;
        Assert.Throws<ArgumentException>(() => LevelWriter.Write(w));
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(10000)]
    public void TheFurthestAmbientTemperaturesAreWrittenReadably(int celsius)
    {
        var w = NewWorld();
        w.AmbientTemperature = celsius;
        Assert.Equal(w.AmbientTemperatureUnits, LevelReader.Read(LevelWriter.Write(w)).World.AmbientTemperatureUnits);
    }

    [Theory]
    [InlineData(1500, 1)]
    [InlineData(1, 300)]
    public void AWorldLargerThanTheReadersLimitIsRefused(int x, int y)
    {
        var w = NewWorld();
        w.SetSolid(default, 1);
        w.SetSolid(new(x, y, 0), 1);
        var e = Assert.Throws<ArgumentException>(() => LevelWriter.Write(w));
        Assert.Contains("larger than a level file can be", e.Message);
    }

    [Fact]
    public void AWorldOfTheLargestSizeIsWrittenReadably()
    {
        var w = NewWorld();
        w.SetSolid(default, 1);
        w.SetSolid(new(LevelReader.MaxWidth - 1, LevelReader.MaxHeight - 1, 0), 1);
        var level = LevelReader.Read(LevelWriter.Write(w));
        LevelSupport.AssertSameCells(w, level.World);
    }

    [Fact]
    public void ThingsOutsideTheBoundsOfALevelAreRefused()
    {
        Level NewLevel() => new(NewWorld(), Box(0, 0, 0, 3, 3, 3));
        var level = NewLevel();
        level.Add(new LevelObject("guard", new(5, 0, 0)));
        Assert.Contains("object guard at 5,0,0", Assert.Throws<ArgumentException>(() => LevelWriter.Write(level)).Message);

        level = NewLevel();
        level.Zones.Set(new Zone("yard", new[] { Box(0, 0, 0, 1, 1, 1), Box(2, 2, 2, 4, 2, 2) }));
        Assert.Contains("Zone 'yard'", Assert.Throws<ArgumentException>(() => LevelWriter.Write(level)).Message);

        level = NewLevel();
        level.Markers.Set(new Marker("gate", new(0, -1, 0)));
        Assert.Contains("Marker 'gate'", Assert.Throws<ArgumentException>(() => LevelWriter.Write(level)).Message);

        level = NewLevel();
        level.Routes.Set(new Route("round", new[] { new RoutePoint(new(0, 0, 0)), new RoutePoint(new(0, 0, 4)) }));
        Assert.Contains("route 'round'", Assert.Throws<ArgumentException>(() => LevelWriter.Write(level)).Message);
    }

    // ---- reader ----

    [Theory]
    [InlineData("origin 2147483647,0,0\nsize 5 1 1\nset a=b\nlegend\n# = solid stone\nend\nbox # 2147483647,0,0", 2)]
    [InlineData("origin 0,2147483647,0\nsize 5 5 5", 2)]
    [InlineData("size 5 5 5\norigin 0,0,1999999997", 3)]
    [InlineData("size 5 5 5\norigin 0,-2000000001,0", 3)]
    public void ALevelBeyondTheNumberRangeIsAFormatError(string text, int atLine) => Within(10, () =>
    {
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\n" + text + "\n"));
        Assert.Equal(atLine, e.Line);
        Assert.Contains("the furthest a level may lie", e.Problem);
    });

    [Fact]
    public void ALevelAtTheEndOfTheNumberRangeDoesNotLoop() => Within(10, () =>
    {
        Assert.Throws<LevelFormatException>(() =>
            LevelReader.Read("level 1\norigin 2147483646,0,0\nsize 2 1 1\nlegend\n# = solid stone\nend\nbox # 2147483646,0,0..2147483647,0,0\n"));
        // The furthest a level may lie is read, written and read again.
        var level = LevelReader.Read("level 1\norigin 1999999999,-2000000000,1999999996\nsize 2 3 5\nlegend\n# = solid stone\n| = wall brick\nend\n" +
                                     "box # 1999999999,-2000000000,1999999996..2000000000,-1999999998,2000000000\nwall brick 2000000000,-1999999998,2000000000 e s up\n");
        LevelSupport.AssertSameCells(level.World, Rewritten(level).World);
        Assert.Equal(30, new Box3(new(int.MaxValue - 1, 0, int.MaxValue - 2), new(int.MaxValue, 4, int.MaxValue)).Cells().Count());
        Assert.Throws<ArgumentException>(() => new Level(NewWorld(), Box(0, 0, 0, Level.MaxCoordinate + 1, 0, 0)));
    });

    [Fact]
    public void AFailedReadLeavesTheGamesMaterialTableAlone()
    {
        var t = MaterialTable.CreateDefault();
        var running = new World(t);
        int count = t.Count;
        byte repose = t[t.Id("sand")].Repose;
        Assert.Throws<LevelFormatException>(() => LevelReader.Read(
            "level 1\nsize 2 2 2\nmaterial sand repose=3\nmaterial sand repose=4\nmaterial glas kind=liquid color=1,1,1\nmaterial glas wade=9\noops\n",
            new LevelReadOptions { Materials = t }));
        Assert.Equal((count, repose), (t.Count, running.Materials[t.Id("sand")].Repose));
        Assert.False(t.TryId("glas", out _));

        // A read that works changes the table, as before.
        LevelReader.Read("level 1\nsize 2 2 2\nmaterial sand repose=3\nmaterial glas kind=liquid color=1,1,1\n", new LevelReadOptions { Materials = t });
        Assert.Equal((count + 1, (byte)3), (t.Count, t[t.Id("sand")].Repose));
    }

    [Fact]
    public void HowFastGroundTakesUpLiquidIsReadAndWritten()
    {
        var level = LevelReader.Read("level 1\nsize 1 1 1\nmaterial stone drain=40\nmaterial peat kind=solid color=0.3,0.2,0.1 drain=255\nmaterial slate kind=solid color=0.3,0.3,0.3\n");
        var m = level.World.Materials;
        Assert.Equal((40, 255, 0), (m[m.Id("stone")].Drain, m[m.Id("peat")].Drain, m[m.Id("slate")].Drain));
        string text = LevelWriter.Write(level);
        Assert.Contains("material stone drain=40\n", text);
        Assert.Contains("material peat kind=solid color=0.3,0.2,0.1 drain=255\n", text);
        Assert.Contains("material slate kind=solid color=0.3,0.3,0.3\n", text);
        var again = LevelReader.Read(text).World.Materials;
        Assert.Equal((40, 255), (again[again.Id("stone")].Drain, again[again.Id("peat")].Drain));
        // The standard soil keeps what the table gives it, and nothing is written for it.
        Assert.DoesNotContain("material soil", text);
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\nsize 1 1 1\nmaterial stone drain=256\n"));
        Assert.Contains("drain=<whole number from 0 to 255>", e.Problem);
    }

    // ---- entities out of prefabs ----

    private static Level Wide(string turn, string objects)
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("sofa") { BlocksMovement = true, Size = new(3, 1, 1) });
        defs.Add(new EntityDef("gate") { FaceMounted = true, BlocksMovement = true, Size = new(2, 2, 1) });
        return LevelReader.Read("level 1\nsize 20 5 20\nprefab p\nsize 4 3 5\n" + objects + "\nend prefab\nstamp p 8,0,8 " + turn + "\n",
            new LevelReadOptions { NewWorld = m => new World(m, defs) });
    }

    public static IEnumerable<object[]> Turns()
    {
        foreach (var rot in new[] { 0, 90, 180, 270 })
        foreach (var mirror in new[] { false, true })
            yield return new object[] { rot, mirror };
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void AWideThingInAPrefabCoversTheTurnedCells(int rot, bool mirror)
    {
        foreach (string facing in new[] { "facing=n", "facing=e", "facing=s", "facing=w", "" })
        {
            var level = Wide($"rot={rot}" + (mirror ? " mirror=x" : ""), "object sofa 0,0,1 " + facing);
            LevelEntities.Spawn(level);
            var entity = level.World.Entities.All.Single();
            var t = new LevelTransform(rot / 90, mirror);
            bool alongZ = facing is "facing=e" or "facing=w";
            var want = Enumerable.Range(0, 3)
                .Select(i => t.MapCell(alongZ ? new(0, 0, 1 + i) : new(i, 0, 1), new(4, 3, 5)) + new Int3(8, 0, 8))
                .Select(c => c.ToString()).Order();
            Assert.Equal(want, level.World.Entities.CellsOf(entity).Select(c => c.ToString()).Order());

            // And the level says the same when it is written and read again.
            var again = LevelReader.Read(LevelWriter.Write(level), new LevelReadOptions { NewWorld = m => new World(m, level.World.EntityDefs) });
            LevelEntities.Spawn(again);
            Assert.Equal(want, again.World.Entities.CellsOf(again.World.Entities.All.Single()).Select(c => c.ToString()).Order());
            Assert.Equal(entity.Rotation, again.World.Entities.All.Single().Rotation);
        }
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void AWideGateInAPrefabCoversTheTurnedFaces(int rot, bool mirror)
    {
        foreach (var (side, axis, first) in new[] { ("n", Axis.Z, new Int3(1, 0, 0)), ("s", Axis.Z, new Int3(1, 0, 1)), ("w", Axis.X, new Int3(1, 0, 1)), ("e", Axis.X, new Int3(2, 0, 1)) })
        {
            var level = Wide($"rot={rot}" + (mirror ? " mirror=x" : ""), "object gate 1,0," + (side is "n" or "s" ? "0" : "1") + " face=" + side);
            LevelEntities.Spawn(level);
            var entity = level.World.Entities.All.Single();
            var t = new LevelTransform(rot / 90, mirror);
            var want = new List<string>();
            for (int i = 0; i < 2; i++)
            for (int y = 0; y < 2; y++)
            {
                var from = axis == Axis.Z ? new Int3(first.X + i, y, first.Z) : new Int3(first.X, y, first.Z + i);
                var (cell, turned) = t.MapFace(from, axis, new(4, 3, 5));
                want.Add(new FaceRef(cell + new Int3(8, 0, 8), turned).ToString());
            }
            Assert.Equal(want.Order(), level.World.Entities.FacesOf(entity).Select(c => c.ToString()).Order());
        }
    }

    [Fact]
    public void AWideThingWithoutFacingTurnsWithItsPrefab()
    {
        var level = Wide("rot=90", "object sofa 0,0,1");
        LevelEntities.Spawn(level);
        Assert.Equal(1, level.World.Entities.All.Single().Rotation & 1);
        // What is no entity type has no direction unless one is written.
        Assert.Null(Wide("rot=90", "object guard 0,0,1").Objects.Single().Facing);
    }

    [Fact]
    public void AWideThingInAPrefabInsideAPrefabCoversTheTurnedCells()
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("sofa") { BlocksMovement = true, Size = new(3, 1, 1) });
        var level = LevelReader.Read("level 1\nsize 20 5 20\n" +
                                     "prefab inner\nsize 4 1 2\nobject sofa 0,0,1\nend prefab\n" +
                                     "prefab outer\nsize 6 1 6\nstamp inner 0,0,0 rot=90\nend prefab\n" +
                                     "stamp outer 2,0,2 rot=90\n", new LevelReadOptions { NewWorld = m => new World(m, defs) });
        LevelEntities.Spawn(level);
        var entity = level.World.Entities.All.Single();
        // inner: cells 0..2,0,1. Turned once in a 4 x 2 box: x = 2 - 1 - z = 0, z = x: 0,0,0..0,0,2.
        // Turned again in a 6 x 6 box: x = 5 - z, z = x: 3..5,0,0; then moved by 2,0,2.
        Assert.Equal(new[] { new Int3(5, 0, 2), new Int3(6, 0, 2), new Int3(7, 0, 2) }, level.World.Entities.CellsOf(entity).OrderBy(c => c.X));
    }

    [Fact]
    public void ARefusedDoorLeavesItsWall()
    {
        var level = LevelReader.Read("level 1\nsize 5 4 5\nwall brick 1,0,1..3,2,3 around\nobject door 2,0,1 face=n cut=true holds=key\n");
        ushort brick = level.World.Materials.Id("brick");
        Assert.Throws<InvalidOperationException>(() => LevelEntities.Spawn(level));
        Assert.Equal(brick, level.World.GetFace(new(2, 0, 1), Axis.Z));
        Assert.Equal(brick, level.World.GetFace(new(2, 1, 1), Axis.Z));
        Assert.Empty(level.World.Entities.All);
    }

    [Fact]
    public void AFactoryMayAddOrRemoveObjects()
    {
        var level = new Level(NewWorld(), Box(0, 0, 0, 3, 3, 3));
        level.Add(new LevelObject("a", default));
        level.Add(new LevelObject("b", default));
        level.Build(new LevelObjectFactories().RegisterFallback((lv, o) => lv.Remove(o)));
        Assert.Empty(level.Objects);

        // One removed before its turn is skipped; one added on the way waits for the next call.
        var a = new LevelObject("a", default);
        var b = new LevelObject("b", default);
        level.Add(a);
        level.Add(b);
        var built = new List<string>();
        var factories = new LevelObjectFactories().RegisterFallback((lv, o) =>
        {
            built.Add(o.Type);
            if (o.Type == "a")
            {
                lv.Remove(b);
                lv.Add(new LevelObject("c", default));
            }
        });
        level.Build(factories);
        Assert.Equal(new[] { "a" }, built);
        level.Build(factories);
        Assert.Equal(new[] { "a", "a", "c" }, built);

        // The same holds for the ready-made spawning of entities.
        var doors = LevelReader.Read("level 1\nsize 5 4 5\nobject door 2,0,1 face=n\nobject door 2,0,3 face=n\n");
        LevelEntities.Spawn(doors, (o, _) => doors.Remove(doors.Objects[^1]));
        Assert.Single(doors.World.Entities.All);
    }

    [Fact]
    public void FillStampedOntoSolidIsNotSilentlyLost()
    {
        const string head = "level 1\nsize 5 3 5\nlegend\n# = solid stone\ns = fill snow 50\nh = solid stone slab\nend\n" +
                            "prefab p\nsize 1 1 1\nbox s 0,0,0\nend prefab\nbox # 0,0,0..4,0,4\nbox h 3,0,3\n";
        // A full block has no room for fill, so the level says where the stamp went wrong.
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read(head + "stamp p 1,0,1\n"));
        Assert.Equal(14, e.Line);
        Assert.Contains("its fill would land inside the full block at 1,0,1", e.Problem);
        // On a half block, in the open and with mode=replace it arrives.
        var level = LevelReader.Read(head + "stamp p 3,0,3\nstamp p 1,1,1\nstamp p 2,0,2 mode=replace\n");
        foreach (var cell in new[] { new Int3(3, 0, 3), new Int3(1, 1, 1), new Int3(2, 0, 2) })
            Assert.Equal((byte)50, level.World.GetFill(cell).Amt);
        Assert.Equal(MaterialTable.Air, level.World.GetSolid(new(2, 0, 2)));

        // From code the stamp says what it left out.
        var prefab = LevelReader.Read("level 1\nsize 2 1 1\nlegend\ns = fill snow 50\nend\nbox s 0,0,0..1,0,0\n",
            new LevelReadOptions { Materials = level.World.Materials });
        var result = level.Stamp(prefab, new(0, 0, 4));
        Assert.Equal(new StampResult(2, new Int3(0, 0, 4)), result);
        Assert.Equal(default, level.Stamp(prefab, new(0, 2, 4)));
    }

    [Fact]
    public void APrefabReadOnItsOwnKeepsItsMaterialsWhenStampedInCode()
    {
        const string marble = "level 1\nsize 1 1 1\nmaterial marble kind=solid color=1,1,1\nlegend\nm = solid marble floor wood\n| - = wall grass\nend\nplan 0\n+-+\n|m|\n+-+\nend\nwall brick 0,0,0 up\n";
        var hut = LevelReader.Read(marble);
        // Here ash has the number marble has in the hut's table: the hut cannot come, and nothing is changed.
        var level = LevelReader.Read("level 1\nsize 3 3 3\nmaterial ash kind=granular color=0,0,0\nset a=b\nlayer 0\n...\nend\n");
        var e = Assert.Throws<ArgumentException>(() => level.Stamp(hut, new(1, 1, 1)));
        Assert.Contains("'marble'", e.Message);
        Assert.DoesNotContain(level.World.Chunks.Values, c => c.Solid.Any(s => s != 0) || c.FaceX.Any(s => s != 0));

        // With marble known here under another number, everything arrives as what it was.
        level = LevelReader.Read("level 1\nsize 3 3 3\nmaterial ash kind=granular color=0,0,0\nmaterial marble kind=solid color=1,1,1\n");
        level.Stamp(hut, new(1, 1, 1));
        var w = level.World;
        string Name(ushort id) => w.Materials[id].Name;
        Assert.NotEqual(hut.World.Materials.Id("marble"), w.Materials.Id("marble"));
        Assert.Equal("marble", Name(w.GetSolid(new(1, 1, 1))));
        Assert.Equal("wood", Name(w.GetFace(new(1, 1, 1), Axis.Y)));
        Assert.Equal("grass", Name(w.GetFace(new(2, 1, 1), Axis.X)));
        Assert.Equal("grass", Name(w.GetFace(new(1, 1, 2), Axis.Z)));
        Assert.Equal("brick", Name(w.GetFace(new(1, 2, 1), Axis.Y)));

        // A material of another kind under the same name is refused too.
        var other = LevelReader.Read("level 1\nsize 3 3 3\nmaterial marble kind=liquid color=1,1,1\n");
        Assert.Contains("is solid, but here 'marble' is liquid", Assert.Throws<ArgumentException>(() => other.Stamp(hut, new(1, 1, 1))).Message);
    }

    // ---- a second review ----

    [Theory]
    [InlineData(1_500_000_000)]
    [InlineData(2_000_000_000)]
    public void PlacesVeryFarApartAreRefusedByTheWriter(int far) => Within(10, () =>
    {
        var w = NewWorld();
        w.Markers.Set(new Marker("a", new(-far, 0, 0)));
        w.Markers.Set(new Marker("b", new(far, 0, 0)));
        Assert.Throws<ArgumentException>(() => LevelWriter.Write(w));
        Assert.Throws<ArgumentException>(() => new Level(w, Box(-far, 0, 0, far, 0, 0)));
    });

    [Fact]
    public void ARoofOfAMaterialCalledNoneSurvives()
    {
        MaterialTable Table()
        {
            var t = MaterialTable.CreateDefault();
            t.Add(new("none", MaterialKind.Solid, 1, 1, 1));
            return t;
        }
        var level = new Level(new World(Table()), Box(0, 0, 0, 1, 1, 1));
        ushort none = level.World.Materials.Id("none");
        level.World.SetFace(new(0, 2, 0), Axis.Y, none);
        level.World.SetFace(new(1, 1, 0), Axis.X, none);
        level.World.SetSolid(new(1, 0, 1), none);
        string text = LevelWriter.Write(level);
        Assert.Contains("\nwall \"none\" 0,1,0 up\n", text);
        // Both as a material of the level's own and as one the reader's table has already.
        LevelSupport.AssertSameCells(level.World, LevelReader.Read(text).World);
        string known = LevelWriter.Write(level, new LevelWriteOptions { BaseMaterials = Table() });
        var again = LevelReader.Read(known, new LevelReadOptions { Materials = Table() });
        LevelSupport.AssertSameCells(level.World, again.World);
        Assert.Equal(known, LevelWriter.Write(again, new LevelWriteOptions { BaseMaterials = Table() }));

        // Bare, the word still cuts; in quotes, it is the material.
        var cut = LevelReader.Read("level 1\nsize 2 2 2\nwall brick 0,0,0..1,1,1 up\nwall none 0,1,0 up\nwall \"none\" 1,1,1 up\n", new LevelReadOptions { Materials = Table() });
        Assert.Equal(MaterialTable.Air, cut.World.GetFace(new(0, 2, 0), Axis.Y));
        Assert.Equal(none, cut.World.GetFace(new(1, 2, 1), Axis.Y));
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\nsize 2 2 2\nwall \"none\" 1,1,1 up\n"));
        Assert.Contains("unknown material 'none'", e.Problem);
    }

    [Theory]
    [InlineData("rot=180")]
    [InlineData("mirror=x")]
    public void AWideThingTurnedOutOfTheLevelIsAFormatError(string turn)
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("sofa") { BlocksMovement = true, Size = new(3, 1, 1) });
        var options = new LevelReadOptions { NewWorld = m => new World(m, defs) };
        const string head = "level 1\nsize 9 3 9\nprefab p\nsize 1 1 1\nobject sofa 0,0,0\nend prefab\n";
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read(head + "stamp p 0,0,0 " + turn + "\n", options));
        Assert.Equal(7, e.Line);
        Assert.Contains("its sofa would come to lie at -2,0,0, outside the level", e.Problem);

        // Further in it fits, and what was read can be written.
        var level = LevelReader.Read(head + "stamp p 2,0,0 " + turn + "\n", options);
        Assert.Equal(new Int3(0, 0, 0), level.Objects[0].Cell);
        LevelReader.Read(LevelWriter.Write(level), options);

        // From code nothing has been changed by a stamp that is refused.
        var prefab = LevelReader.Read("level 1\nsize 1 1 1\nlegend\n# = solid stone\nend\nbox # 0,0,0\nobject sofa 0,0,0\nmarker m 0,0,0\n", options);
        var target = new Level(new World(MaterialTable.CreateDefault(), defs), Box(0, 0, 0, 8, 2, 8));
        Assert.Throws<ArgumentException>(() => target.Stamp(prefab, new(0, 0, 0), new LevelTransform(2)));
        Assert.Equal((0, 0, 0), (target.World.Chunks.Count, target.Markers.Count, target.Objects.Count));
    }

    [Fact]
    public void AnAddedHandlerThatThrowsLeavesNothingBehind()
    {
        var level = LevelReader.Read("level 1\nsize 5 4 5\nwall brick 1,0,1..3,2,3 around\nobject door 2,0,1 face=n cut=true\nobject chest 2,0,2 holds=key\n");
        var w = level.World;
        w.Entities.Added += _ => throw new Exception("game bug");
        Assert.ThrowsAny<Exception>(() => LevelEntities.Spawn(level));
        Assert.Equal((true, 0), (w.GetFace(new(2, 0, 1), Axis.Z) != 0, w.Entities.Count));
        Assert.ThrowsAny<Exception>(() => LevelEntities.SpawnOne(w, level.Objects[1]));
        Assert.Equal(0, w.Entities.Count);
    }

    private static byte[] FileOf(string name, bool block = true)
    {
        var w = NewWorld();
        w.SetSolid(new(name[0], 0, 0), 1);
        w.Zones.Set(new Zone("z" + name, new[] { Box(0, 0, 0, 1, 1, 1) }));
        w.Zones.Set(new Zone("both", new[] { Box(0, 0, 0, name[0], 1, 1) }));
        w.Markers.Set(new Marker("m" + name, default));
        w.Routes.Set(new Route("r" + name, new[] { new RoutePoint(default) }));
        w.Entities.Spawn("chest", new(name[0], 5, 0));
        return block ? Saved(w) : OldFormats.Write(w, 5);
    }

    [Theory]
    [InlineData("Zones", true)]
    [InlineData("Markers", true)]
    [InlineData("Routes", true)]
    [InlineData("Zones", false)]
    public void ALoadFromAHandlerDuringALoadEndsInTheInnerFile(string from, bool block)
    {
        var w = NewWorld();
        _ = new Simulation(w);
        w.Zones.Set(new Zone("start", new[] { Box(0, 0, 0, 1, 1, 1) }));
        w.Markers.Set(new Marker("start", default));
        byte[] a = FileOf("A", block), b = FileOf("B");
        bool once = false;
        string? inner = null;
        void Go()
        {
            if (once) return;
            once = true;
            try { Load(w, b); }
            catch (Exception e) { inner = e.GetBaseException().Message; }
        }
        if (from == "Zones") w.Zones.Changed += _ => Go();
        else if (from == "Markers") w.Markers.Changed += _ => Go();
        else w.Routes.Changed += _ => Go();
        string? outer = null;
        try { Load(w, a); }
        catch (Exception e) { outer = e.ToString(); }
        string got = $"zones {string.Join(",", w.Zones.All.Select(z => z.Name))}; markers {string.Join(",", w.Markers.All.Select(z => z.Name))}; " +
                     $"routes {string.Join(",", w.Routes.All.Select(z => z.Name))}; cells {(w.GetSolid(new('A', 0, 0)) != 0 ? "A" : "")}{(w.GetSolid(new('B', 0, 0)) != 0 ? "B" : "")}; " +
                     $"chest {string.Join(",", w.Entities.All.Select(e => (char)e.Cell.X))}; inner {inner}; outer {outer?.Split('\n')[0]}";
        Assert.Equal("zones both,zB; markers mB; routes rB; cells B; chest B; inner ; outer ", got);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryNameIsToldOnceWithEverythingInPlace(bool block)
    {
        var w = NewWorld();
        foreach (var n in new[] { "a", "both", "zA" })
        {
            w.Zones.Set(new Zone(n, new[] { Box(0, 0, 0, 1, 1, 1) }));
            w.Markers.Set(new Marker(n, default));
            w.Routes.Set(new Route(n, new[] { new RoutePoint(default) }));
        }
        var heard = new List<string>();
        var states = new HashSet<string>();
        string State() => $"{w.Zones.Count},{w.Markers.Count},{w.Routes.Count}";
        int thrown = 0;
        w.Zones.Changed += _ => { thrown++; throw new Exception("x"); };
        w.Markers.Changed += _ => { thrown++; throw new Exception("x"); };
        w.Zones.Changed += n => { heard.Add("z:" + n); states.Add(State()); };
        w.Markers.Changed += n => { heard.Add("m:" + n); states.Add(State()); };
        w.Routes.Changed += n => { heard.Add("r:" + n); states.Add(State()); };
        Assert.Throws<AggregateException>(() => Load(w, FileOf("A", block)));
        var markers = block ? new[] { "a", "both", "mA", "zA" } : new[] { "a", "both", "zA" };
        var routes = block ? new[] { "a", "both", "rA", "zA" } : new[] { "a", "both", "zA" };
        Assert.Equal(new[] { "z:a", "z:both", "z:zA" }.Concat(markers.Select(m => "m:" + m)).Concat(routes.Select(m => "r:" + m)), heard);
        Assert.Equal(new[] { block ? "2,1,1" : "0,0,0" }, states);
        Assert.Equal(3 + markers.Length, thrown);
    }

    [Fact]
    public void WideThingsInAPrefabInAPrefabCoverTheTurnedCellsInAll64Ways()
    {
        int n = 0;
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("sofa") { Size = new(3, 1, 2) });
        defs.Add(new EntityDef("gate") { FaceMounted = true, Size = new(2, 2, 1) });
        static string Turn(int t) => $"rot={t % 4 * 90}" + (t > 3 ? " mirror=x" : "");
        for (int a = 0; a < 8; a++)
        for (int b = 0; b < 8; b++)
        for (int k = 0; k < 10; k++)
        {
            string what = k >= 5
                ? (k == 9 ? "gate 1,0,1 face=n cut=true" : $"gate 1,0,1 face={"nesw"[k - 5]}")
                : k == 4 ? "sofa 1,0,1" : $"sofa 1,0,1 facing={"nesw"[k]}";
            Level Read(string stamp) => LevelReader.Read(
                $"level 1\nsize 20 5 20\nprefab p\nsize 5 3 6\nobject {what}\nend prefab\nprefab q\nsize 9 4 8\nstamp p 1,1,1 {Turn(a)}\nend prefab\n{stamp}\n",
                new LevelReadOptions { NewWorld = m => new World(m, defs) });
            HashSet<Int3> Cells(Level l)
            {
                LevelEntities.Spawn(l);
                return l.World.Entities.CellsOf(l.World.Entities.All.Single()).ToHashSet();
            }
            var one = Cells(Read("stamp q 0,0,0"));
            var two = Cells(Read("stamp q 5,1,5 " + Turn(b)));
            var t = new LevelTransform(b % 4, b > 3);
            Assert.True(one.Select(c => t.MapCell(c, new(9, 4, 8)) + new Int3(5, 1, 5)).ToHashSet().SetEquals(two), $"{what} {Turn(a)} then {Turn(b)}");
            n++;
        }
        Assert.Equal(640, n);
    }
}
