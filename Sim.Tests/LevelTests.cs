using System.Diagnostics;
using Sim;
using Sim.Levels;
using Xunit.Abstractions;
using static Sim.Tests.LevelSupport;

namespace Sim.Tests;

/// <summary>The level text format: what each statement builds, what a mistake is told, and that writing gives it back.</summary>
public class LevelTests(ITestOutputHelper output)
{
    private const string Small = """
        level 1
        name "Guard hut"
        size 5 4 4
        origin 0,0,0
        ambient 3.5
        set look=night music="low strings"
        material crystal kind=solid color=0.7,0.85,0.9 conductivity=6
        material sand repose=90

        legend
        f = floor wood
        # = solid stone
        s = solid stone slab
        d = solid stone slab fill sand 40
        ~ = fill water 120
        - | = wall brick
        ^ ; = wall crystal
        end

        layer 0 at 0,0
        #####
        #####
        #####
        #####
        end

        plan 1 at 1,0
        +-+-+-+
        |f f f|
        +     +
        ;f f f
        +     +
        |s d ~|
        +-+^+-+
        end

        zone hut 1,1,0..3,2,2 tags=indoors,room owner=@guard.post
        zone yard 0,1,3..4,1,3 0,1,0..0,1,2

        marker guard.post 2,1,1 facing=s shift=night

        route rounds @guard.post 4,1,3:w 0,1,3 loop=true wait=2,0,5

        object lamp 2,2,1 face=up circuit=hut
        object guard 2,1,1 facing=s route=@rounds
        object door 3,1,1 face=e locked=true note="opens outwards"

        """;

    private static Level ReadSmall() => LevelReader.Read(Small.Replace("\r\n", "\n"));

    // ---- reading ----

    [Fact]
    public void ALevelFileBuildsWhatItDraws()
    {
        var level = ReadSmall();
        var w = level.World;
        var m = w.Materials;
        ushort stone = m.Id("stone"), wood = m.Id("wood"), brick = m.Id("brick"), crystal = m.Id("crystal");

        Assert.Equal("Guard hut", level.Name);
        Assert.Equal(new Box3(new Int3(0, 0, 0), new Int3(4, 3, 3)), level.Bounds);
        Assert.Equal(3.5f, w.AmbientCelsius);
        Assert.Equal("night", level.Settings["look"]);
        Assert.Equal("low strings", level.Settings["music"]);
        Assert.Equal(6, m[crystal].Conductivity);
        Assert.Equal(90, m[m.Id("sand")].Repose);
        Assert.Equal(MaterialKind.Granular, m[m.Id("sand")].Kind);

        // The ground layer and the cells of the plan.
        Assert.True(w.IsFullSolid(new Int3(4, 0, 3)));
        Assert.Equal(wood, w.GetFace(new Int3(1, 1, 0), Axis.Y));
        Assert.Equal(wood, w.GetFace(new Int3(3, 1, 1), Axis.Y));
        Assert.Equal((stone, CellShape.Slab), (w.GetSolid(new Int3(1, 1, 2)), w.GetShape(new Int3(1, 1, 2))));
        Assert.Equal((m.Id("sand"), (byte)40), w.GetFill(new Int3(2, 1, 2)));
        Assert.Equal(CellShape.Slab, w.GetShape(new Int3(2, 1, 2)));
        Assert.Equal((m.Id("water"), (byte)120), w.GetFill(new Int3(3, 1, 2)));

        // Walls: the north side of the first row is the z-face of those cells, the south
        // side of the last row the z-face of the cells beyond, and likewise east and west.
        for (int x = 1; x <= 3; x++) Assert.Equal(brick, w.GetFace(new Int3(x, 1, 0), Axis.Z));
        Assert.Equal(brick, w.GetFace(new Int3(1, 1, 3), Axis.Z));
        Assert.Equal(crystal, w.GetFace(new Int3(2, 1, 3), Axis.Z));
        Assert.Equal(brick, w.GetFace(new Int3(3, 1, 3), Axis.Z));
        Assert.Equal(brick, w.GetFace(new Int3(1, 1, 0), Axis.X));
        Assert.Equal(crystal, w.GetFace(new Int3(1, 1, 1), Axis.X));
        Assert.Equal(brick, w.GetFace(new Int3(1, 1, 2), Axis.X));
        Assert.Equal(brick, w.GetFace(new Int3(4, 1, 0), Axis.X));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(4, 1, 1), Axis.X)); // the doorway
        Assert.Equal(brick, w.GetFace(new Int3(4, 1, 2), Axis.X));
        Assert.True(w.WallBetween(new Int3(1, 1, 0), new Int3(0, 1, 0)));
        Assert.False(w.WallBetween(new Int3(1, 1, 0), new Int3(2, 1, 0)));
        // Nothing but the drawn walls.
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(2, 1, 1), Axis.X));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(2, 1, 1), Axis.Z));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(1, 2, 0), Axis.Z));
    }

    [Fact]
    public void NamedThingsCarryTheirData()
    {
        var level = ReadSmall();

        var hut = level.Zones["hut"];
        Assert.Equal(new[] { "indoors", "room" }, hut.Tags);
        Assert.Equal("guard.post", hut.Data.Ref("owner"));
        Assert.True(hut.Contains(new Int3(2, 2, 1)));
        Assert.Equal(2, level.Zones["yard"].Boxes.Count);
        Assert.Equal(8, level.Zones["yard"].Cells().Count());

        var post = level.Markers["guard.post"];
        Assert.Equal((new Int3(2, 1, 1), 180), (post.Cell, post.Facing));
        Assert.Equal(0.0, post.FacingRadians!.Value, 12); // south is +z, where an agent's facing is 0
        Assert.Equal("night", post.Data.Text("shift"));

        var rounds = level.Routes["rounds"];
        Assert.Equal(new RoutePoint[]
        {
            new(new Int3(2, 1, 1), 180, "guard.post"), new(new Int3(4, 1, 3), 270), new(new Int3(0, 1, 3)),
        }, rounds.Points);
        Assert.Equal(new[] { 2, 0, 5 }, rounds.Data.Ints("wait"));
        Assert.True(rounds.Data.Flag("loop"));

        Assert.Equal(new[] { "lamp", "guard", "door" }, level.Objects.Select(o => o.Type));
        var lamp = level.Objects[0];
        Assert.Equal((new Int3(2, 3, 1), Axis.Y), lamp.WorldFace);
        var door = level.Objects[2];
        Assert.Equal(Side.East, door.Face);
        Assert.Equal((new Int3(4, 1, 1), Axis.X), door.WorldFace);
        Assert.Equal("opens outwards", door.Data.Text("note"));
        Assert.Equal("rounds", level.Objects[1].Data.Ref("route"));
        Assert.Empty(level.BrokenReferences());
    }

    [Fact]
    public void ShapesStatementsAndFillGridsBuildCells()
    {
        var level = LevelReader.Read("""
            level 1
            size 8 6 8
            origin -2,-1,-2
            legend
            # = solid stone
            end
            box # -2,-1,-2..5,-1,5
            wall wood 0,0,0..2,1,2 around
            wall none 1,0,0..1,1,0 n     // a doorway
            wall brick 4,0,4 n e s w up down
            stairs wood -2,0,5 n 5
            fill snow 0 at 3,-1
              .  10  20
            255   .   0
            end
            """);
        var w = level.World;
        ushort wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");

        Assert.True(w.IsFullSolid(new Int3(-2, -1, -2)));
        Assert.True(w.IsFullSolid(new Int3(5, -1, 5)));
        Assert.Equal(wood, w.GetFace(new Int3(0, 1, 0), Axis.Z));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(1, 0, 0), Axis.Z));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(1, 1, 0), Axis.Z));
        Assert.Equal(wood, w.GetFace(new Int3(3, 0, 1), Axis.X));
        Assert.Equal(wood, w.GetFace(new Int3(1, 0, 3), Axis.Z));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(1, 0, 1), Axis.X));
        // One cell closed on all six sides.
        foreach (var (cell, axis) in new[]
                 {
                     (new Int3(4, 0, 4), Axis.X), (new Int3(5, 0, 4), Axis.X), (new Int3(4, 0, 4), Axis.Z),
                     (new Int3(4, 0, 5), Axis.Z), (new Int3(4, 0, 4), Axis.Y), (new Int3(4, 1, 4), Axis.Y),
                 })
            Assert.Equal(brick, w.GetFace(cell, axis));

        // Five half-metre steps going north: ½, 1, 1½, 2, 2½ metres.
        Assert.Equal(CellShape.Slab, w.GetShape(new Int3(-2, 0, 5)));
        Assert.True(w.IsFullSolid(new Int3(-2, 0, 4)));
        Assert.True(w.IsFullSolid(new Int3(-2, 0, 3)));
        Assert.Equal((wood, CellShape.Slab), (w.GetSolid(new Int3(-2, 1, 3)), w.GetShape(new Int3(-2, 1, 3))));
        Assert.True(w.IsFullSolid(new Int3(-2, 1, 2)));
        Assert.True(w.IsFullSolid(new Int3(-2, 1, 1)));
        Assert.Equal(CellShape.Slab, w.GetShape(new Int3(-2, 2, 1)));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(-2, 2, 2)));

        Assert.Equal((byte)0, w.GetFill(new Int3(3, 0, -1)).Amt);
        Assert.Equal((snow, (byte)10), w.GetFill(new Int3(4, 0, -1)));
        Assert.Equal((snow, (byte)20), w.GetFill(new Int3(5, 0, -1)));
        Assert.Equal((snow, (byte)255), w.GetFill(new Int3(3, 0, 0)));
        Assert.Equal((byte)0, w.GetFill(new Int3(5, 0, 0)).Amt);
    }

    [Fact]
    public void LaterStatementsPaintOverEarlierOnesAndBlanksLeaveThingsAlone()
    {
        var level = LevelReader.Read("""
            level 1
            size 3 3 3
            legend
            # = solid stone
            w = solid wood
            - | = wall brick
            end
            box # 0,0,0..2,2,2
            layer 1..2
            w.

             w
            end
            plan 0
            +-+
               .
            + +
            end
            """);
        var w = level.World;
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        foreach (int y in new[] { 1, 2 })
        {
            Assert.Equal(wood, w.GetSolid(new Int3(0, y, 0)));
            Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(1, y, 0)));   // a dot empties
            Assert.Equal(stone, w.GetSolid(new Int3(2, y, 0)));               // a short row leaves the rest
            Assert.Equal(stone, w.GetSolid(new Int3(1, y, 1)));               // an empty row leaves everything
            Assert.Equal(stone, w.GetSolid(new Int3(0, y, 2)));               // a blank leaves the cell
            Assert.Equal(wood, w.GetSolid(new Int3(1, y, 2)));
        }
        Assert.Equal(stone, w.GetSolid(new Int3(0, 0, 0)));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(1, 0, 0)));
        Assert.Equal(w.Materials.Id("brick"), w.GetFace(new Int3(0, 0, 0), Axis.Z));
    }

    // ---- mistakes ----

    public static IEnumerable<object[]> Mistakes()
    {
        const string head = "level 1\nsize 4 3 4\nlegend\n# = solid stone\n- | = wall brick\nend\n";
        object[] Case(string text, int line, int col, string says) => new object[] { text, line, col, says };

        yield return Case("", 1, 1, "must start with 'level 1'");
        yield return Case("size 4 3 4\n", 1, 1, "expected 'level 1' as the first line, found 'size'");
        yield return Case("level 2\n", 1, 7, "this program reads version 1");
        yield return Case("level 1\nname x\n", 2, 1, "has no 'size <x> <y> <z>' line");
        yield return Case("level 1\nsize 4 3\n", 2, 9, "expected 'size <x> <y> <z>'");
        yield return Case("level 1\nsize 4 three 4\n", 2, 8, "expected the height (cells along y), a whole number from 1 to 256, found 'three'");
        yield return Case("level 1\nsize 4 3 4 5\n", 2, 12, "unexpected '5'");
        yield return Case("level 1\nlayer 0\n", 2, 1, "put 'size <x> <y> <z>' above it");
        yield return Case("level 1\nsize 4 3 4\nwibble 3\n", 3, 1, "unknown statement 'wibble'; expected one of: name, size");
        yield return Case("level 1\nsize 4 3 4\nlegend\n# = solid brik\nend\n", 4, 11, "unknown material 'brik' (materials: stone, grass, wood, brick");
        yield return Case("level 1\nsize 4 3 4\nlegend\n# = solid stone fill snow 20\nend\n", 4, 17, "a full solid block leaves no room for fill");
        yield return Case("level 1\nsize 4 3 4\nlegend\n# = solid stone\n# = solid wood\nend\n", 5, 1, "cell symbol '#' is already defined on line 4");
        yield return Case("level 1\nsize 4 3 4\nlegend\n. = solid stone\nend\n", 4, 1, "'.' always means 'nothing here'");
        yield return Case("level 1\nsize 4 3 4\nlegend\nab = solid stone\nend\n", 4, 1, "a legend symbol is a single character, found 'ab'");
        yield return Case("level 1\nsize 4 3 4\nlegend\n# = solid stone\n", 3, 1, "this legend is never closed: 'end' is missing");
        yield return Case("level 1\nsize 4 3 4\nlegend\n~ = fill snow 300\nend\n", 4, 15, "the fill amount must be from 1 to 255, found 300");
        yield return Case("level 1\nsize 4 3 4\nlegend\n~ = wall steam\nend\n", 4, 10, "'steam' is a gas");
        yield return Case(head + "layer 0\n##x#\nend\n", 8, 3, "unknown cell symbol 'x'; the legend has: # .");
        yield return Case(head + "layer 0\n#####\nend\n", 8, 5, "this position would be x = 4, outside the level, which spans x 0..3");
        yield return Case(head + "layer 0\n#\n#\n#\n#\n#\nend\n", 12, 1, "this row would be z = 4, outside the level, which spans z 0..3");
        yield return Case(head + "layer 3\n#\nend\n", 7, 7, "height 3 is outside the level, which spans y 0..2");
        yield return Case(head + "layer 2..1\n#\nend\n", 7, 7, "the range 2..1 runs downwards");
        yield return Case(head + "layer 0 at 9,0\n#\nend\n", 7, 12, "the corner 9,0 is outside the level");
        yield return Case(head + "layer 0\n#\n", 7, 1, "this layer is never closed: 'end' is missing");
        yield return Case(head + "layer 0\n#\t#\nend\n", 8, 2, "a tab inside a grid");
        yield return Case(head + "plan 0\n+-+\n|#?\nend\n", 9, 3, "unknown wall symbol '?'");
        yield return Case(head + "plan 0\n+#+\nend\n", 8, 2, "unknown wall symbol '#' (it is a cell symbol, and this position is the edge between two cells)");
        yield return Case(head + "plan 0\n+-+\n|-|\nend\n", 9, 2, "unknown cell symbol '-' (it is a wall symbol, and this position is a cell)");
        yield return Case(head + "fill snow 0\n10 x\nend\n", 8, 4, "expected a fill amount (or '.' for 'leave as it is'), a whole number from 0 to 255, found 'x'");
        yield return Case(head + "box # 0,0,0..3,0,3\nfill snow 0\n. 10\nend\n", 9, 3, "cell 1,0,0 is a full solid block and cannot hold fill");
        yield return Case(head + "box # 0,0,0..4,0,0\n", 7, 7, "0,0,0..4,0,0 reaches outside the level, which spans 0,0,0..3,2,3");
        yield return Case(head + "box ? 0,0,0\n", 7, 5, "unknown cell symbol '?'");
        yield return Case(head + "wall brick 0,0,0 north\n", 7, 18, "expected a side (n, e, s, w, up, down) or 'around', found 'north'");
        yield return Case(head + "wall brick 0,0\n", 7, 15, "expected 'wall <material|none>");
        yield return Case(head + "stairs wood 0,0,0 e 7\n", 7, 21, "7 steps going e from 0,0,0 end at 6,3,0, outside the level");
        yield return Case(head + "stairs wood 0,0,0 up 2\n", 7, 19, "expected the direction the stairs climb in (n, e, s or w), found 'up'");
        yield return Case(head + "marker a 9,0,0\n", 7, 10, "cell 9,0,0 is outside the level, which spans 0,0,0..3,2,3");
        yield return Case(head + "marker a 0,0,0\nmarker a 1,0,0\n", 8, 8, "marker 'a' already exists");
        yield return Case(head + "marker a 0,0,0 facing=up\n", 7, 16, "expected a direction: n, e, s, w or whole degrees clockwise from north, found 'up'");
        yield return Case(head + "marker a 0,0,0 k=1 k=2\n", 7, 20, "'k' is given twice");
        yield return Case(head + "marker a 0,0,0 loose\n", 7, 16, "expected <key>=<value>, found 'loose'");
        yield return Case(head + "zone z tags=a\n", 7, 8, "zone 'z' needs at least one box or cell before its settings");
        yield return Case(head + "zone z 0,0,0..1,1\n", 7, 8, "expected a cell <x>,<y>,<z> or a box <x>,<y>,<z>..<x>,<y>,<z>, found '0,0,0..1,1'");
        yield return Case(head + "route r @nobody\n", 7, 9, "'@nobody' refers to nothing: there is no marker named 'nobody' above this line (nothing is named yet)");
        yield return Case(head + "route r 0,0,0:q\n", 7, 9, "expected a direction");
        yield return Case(head + "marker here 0,0,0\nobject guard 0,0,0 home=@here post=@there\n", 8, 31,
            "'@there' refers to nothing: there is no marker, zone, route or object named 'there' (names: here)");
        yield return Case(head + "zone a 0,0,0 next=@b,@c\nzone b 1,0,0\n", 7, 14, "'@c' refers to nothing");
        yield return Case(head + "object lamp 0,0,0 face=left\n", 7, 19, "expected face=n, e, s, w, up or down, found 'left'");
        yield return Case(head + "object lamp 0,0,0 note=\"never closed\n", 7, 24, "this quote is never closed");
        yield return Case(head + "stamp hut 0,0,0\n", 7, 7, "unknown prefab 'hut'; none is defined above this line and no file of that name was found");
        yield return Case(head + "prefab hut\nsize 5 1 1\nend prefab\nstamp hut 0,0,0\n", 10, 7,
            "cannot stamp 'hut' at 0,0,0: it would cover 0,0,0..4,0,0, which is not inside the level (0,0,0..3,2,3)");
        yield return Case(head + "prefab hut\nsize 2 1 1\nmarker m 0,0,0\nend prefab\nstamp hut 0,0,0\nstamp hut 2,0,0\n", 12, 7,
            "marker 'm' already exists; stamp under another name with as=<prefix>");
        yield return Case(head + "prefab hut\nsize 2 1 1\nend prefab\nstamp hut 0,0,0 rot=45\n", 10, 17, "expected rot=0, 90, 180 or 270");
        yield return Case(head + "prefab hut\nsize 2 1 1\n", 7, 1, "prefab 'hut' is never closed: 'end prefab' is missing");
        yield return Case(head + "prefab hut\nbox # 0,0,0\nend prefab\n", 8, 1, "'box' needs to know how large the prefab is");
        yield return Case(head + "prefab hut\nsize 2 1 1\nambient 4\nend prefab\n", 9, 1, "'ambient' belongs to the level, not to a prefab");
        yield return Case(head + "prefab hut\nsize 2 1 1\nobject o 0,0,0 at=@outside\nend prefab\nmarker outside 0,0,0\n", 9, 16, "'@outside' refers to nothing");
        yield return Case(head + "end\n", 7, 1, "'end' without a block being open");
        yield return Case(head + "material mud color=0.4,0.3,0.2\n", 7, 10, "material 'mud' is new, so it needs kind=… and color=…");
        yield return Case(head + "material stone kind=liquid\n", 7, 10, "material 'stone' is solid and cannot become liquid");
        yield return Case(head + "material stone color=1,2,3\n", 7, 16, "expected color=<r>,<g>,<b> with three numbers from 0 to 1, found '1,2,3'");
        yield return Case(head + "material stone hardness=3\n", 7, 16, "unknown material setting 'hardness'");
        yield return Case(head + "ambient warm\n", 7, 9, "expected a temperature in °C, found 'warm'");
    }

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void AMistakeIsReportedWithItsPlaceAndWhatWasExpected(string text, int line, int column, string says)
    {
        var ex = Assert.Throws<LevelFormatException>(() => LevelReader.Read(text, new LevelReadOptions { SourceName = "test.level" }));
        Assert.Contains(says, ex.Problem);
        Assert.Equal((line, column), (ex.Line, ex.Column));
        Assert.StartsWith($"test.level({line},{column}): ", ex.Message);
        Assert.Equal("test.level", ex.File);
    }

    [Fact]
    public void AMistakeInAPrefabFileNamesThatFile()
    {
        var options = new LevelReadOptions
        {
            SourceName = "main.level",
            Prefabs = name => name == "hut" ? "level 1\nsize 2 2 2\nwall plasterr 0,0,0 n\n" : null,
        };
        var ex = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\nsize 4 4 4\nstamp hut 0,0,0\n", options));
        Assert.Equal(("hut.level", 3, 6), (ex.File, ex.Line, ex.Column));
        Assert.Contains("unknown material 'plasterr'", ex.Problem);

        options.Prefabs = name => $"level 1\nsize 1 1 1\nstamp {(name == "a" ? "b" : "a")} 0,0,0\n";
        ex = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\nsize 4 4 4\nstamp a 0,0,0\n", options));
        Assert.Contains("stamps itself", ex.Problem);
    }

    // ---- writing ----

    [Fact]
    public void WritingALevelThatWasReadGivesTheSameWorldAndThenTheSameText()
    {
        var level = ReadSmall();
        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text);

        AssertSameCells(level.World, again.World);
        Assert.Equal(text, LevelWriter.Write(again));
        Assert.Equal(level.Objects.Select(Describe), again.Objects.Select(Describe));
        Assert.Equal(level.Routes["rounds"].Points, again.Routes["rounds"].Points);
        Assert.Equal(6, again.World.Materials[again.World.Materials.Id("crystal")].Conductivity);
        Assert.Equal(90, again.World.Materials[again.World.Materials.Id("sand")].Repose);
        // The author's symbols are kept, so a diff of an edited level stays small.
        Assert.Contains("\nd = solid stone slab fill sand 40\n", text);
        Assert.Contains("\n^ ; = wall crystal\n", text);
        Assert.Contains("\n+-+^+-+\n", text);
    }

    private static string Describe(LevelObject o) =>
        $"{o.Type} {o.Cell} {o.Facing} {o.Face} {string.Join(";", o.Data.Select(p => p.Key + "=" + p.Value))}";

    /// <summary>The one form the writer produces. Text already in that form comes back character for character.</summary>
    private const string Canonical = """
        level 1
        name "Guard hut"
        size 5 3 4
        origin 0,0,0
        ambient -5
        set look=night
        material crystal kind=solid color=0.7,0.85,0.9

        legend
        ~ = fill water 120
        f = floor wood
        # = solid stone
        - | = wall brick
        ^ ; = wall crystal
        end

        layer 0 at 0,0
        #####
        #####
        #####
        #####
        end

        plan 1..2 at 1,0
        +-+-+-+
        |f f f|
        +     +
        ;f f f
        +     +
        |. . ~|
        +-+^+-+
        end

        zone hut 1,1,0..3,2,2 tags=indoors,room owner=@guard.post
        zone yard 0,1,3..4,1,3 0,1,0

        marker guard.post 2,1,1 facing=s shift=night

        route rounds @guard.post 4,1,3:w 0,1,3:45 wait=2,0,5

        object lamp 2,2,1 face=up circuit=hut
        object guard 2,1,1 facing=s route=@rounds
        object door 3,1,1 face=e note="opens outwards"

        """;

    [Fact]
    public void TextInTheWritersFormComesBackCharacterForCharacter()
    {
        string text = Canonical.Replace("\r\n", "\n");
        Assert.Equal(text, LevelWriter.Write(LevelReader.Read(text)));
    }

    [Fact]
    public void AWorldBuiltInCodeIsWrittenAndReadBackCellForCell()
    {
        var code = DemoWorld.Create();
        string text = LevelWriter.Write(code);
        var level = LevelReader.Read(text);

        AssertSameCells(code, level.World);
        Assert.Equal(new Box3(new Int3(0, -1, 0), new Int3(31, 7, 31)), level.Bounds);
        Assert.Equal(text, LevelWriter.Write(level));
        // The snow field has far more depths than a legend should list: they are written as numbers.
        Assert.Contains("\nfill snow 1 at 3,1\n", text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnyWorldSurvivesWritingAndReading(int seed)
    {
        // Scattered content of every kind, across chunk borders and below zero, with walls on
        // the outermost faces and names that need quoting.
        var rng = new Random(seed);
        var mats = MaterialTable.CreateDefault();
        mats.Add(new("bone", MaterialKind.Solid, 0.9f, 0.88f, 0.8f, Destructible: false) { Conductivity = 5 });
        mats.Add(new("ash", MaterialKind.Granular, 0.4f, 0.4f, 0.42f, Repose: 60) { WadeLimit = 250 });
        var w = new World(mats) { AmbientCelsius = seed * 2.25f };
        string[] solids = { "stone", "grass", "wood", "brick", "roof", "bone" };
        string[] fills = { "snow", "sand", "water", "ash" };
        Int3 lo = new(-20, -3, -9), hi = new(19, 6, 22);
        Int3 Any() => new(rng.Next(lo.X, hi.X + 1), rng.Next(lo.Y, hi.Y + 1), rng.Next(lo.Z, hi.Z + 1));
        for (int i = 0; i < 900; i++)
        {
            var p = Any();
            switch (rng.Next(6))
            {
                case 0: w.SetSolid(p, mats.Id(solids[rng.Next(solids.Length)])); break;
                case 1: w.SetSolid(p, mats.Id(solids[rng.Next(solids.Length)]), CellShape.Slab); break;
                case 2: w.SetFill(p, mats.Id(fills[rng.Next(fills.Length)]), (byte)rng.Next(1, 256)); break;
                case 3: w.SetFace(p, Axis.X, mats.Id(solids[rng.Next(solids.Length)])); break;
                case 4: w.SetFace(p, Axis.Y, mats.Id(solids[rng.Next(solids.Length)])); break;
                default: w.SetFace(p, Axis.Z, mats.Id(solids[rng.Next(solids.Length)])); break;
            }
        }
        w.SetSolid(lo, mats.Id("stone"));
        w.SetSolid(hi, mats.Id("stone"));
        if (seed == 2) w.SetFill(new Int3(0, 0, 0), mats.Id("stone"), 9); // nothing forbids a strange fill
        w.Zones.Set(new Zone("the cellar", new[] { Box3.Of(Any(), Any()), Box3.Of(Any(), Any()) }, new[] { "dark room", "b" },
            new Dictionary<string, string> { ["note"] = "say \"hello\" \\ twice", ["empty"] = "", ["exit"] = "@way out", ["eq"] = "a=b" }));
        w.Markers.Set(new Marker("way out", Any(), 135, new Dictionary<string, string> { ["k"] = "//not a comment" }));
        w.Markers.Set(new Marker("x=1", Any()));
        w.Routes.Set(new Route("r", new[] { new RoutePoint(Any(), 90), new RoutePoint(w.Markers["way out"].Cell, 135, "way out"), new RoutePoint(Any()) }));
        var level = Level.FromWorld(w);
        level.Name = "A \"quoted\" name";
        level.Add(new LevelObject("crate", Any(), 200, Side.Down, new Dictionary<string, string> { ["label"] = "this way up" }));
        level.Settings["title"] = "two words";

        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text);

        AssertSameCells(w, again.World);
        Assert.Equal(level.Bounds, again.Bounds);
        Assert.Equal(level.Name, again.Name);
        Assert.Equal(text, LevelWriter.Write(again));
        Assert.Equal(w.Zones["the cellar"].Boxes, again.Zones["the cellar"].Boxes);
        Assert.Equal(w.Zones["the cellar"].Tags, again.Zones["the cellar"].Tags);
        Assert.Equal(w.Zones["the cellar"].Data, again.Zones["the cellar"].Data);
        Assert.Equal((w.Markers["way out"].Cell, 135), (again.Markers["way out"].Cell, again.Markers["way out"].Facing));
        Assert.Equal("//not a comment", again.Markers["way out"].Data.Text("k"));
        Assert.True(again.Markers.Has("x=1"));
        Assert.Equal(w.Routes["r"].Points, again.Routes["r"].Points);
        Assert.Equal(level.Objects.Select(Describe), again.Objects.Select(Describe));
        Assert.Equal("two words", again.Settings["title"]);
        var bone = again.World.Materials[again.World.Materials.Id("bone")];
        Assert.Equal((false, (byte)5), (bone.Destructible, bone.Conductivity));
        var ash = again.World.Materials[again.World.Materials.Id("ash")];
        Assert.Equal((MaterialKind.Granular, (byte)60, (byte)250), (ash.Kind, ash.Repose, ash.WadeLimit));
    }

    [Fact]
    public void TheComparisonNoticesASingleChangedCell()
    {
        // The identity tests are only worth something if the comparison is strict.
        var a = DemoWorld.Create();
        foreach (var edit in new Action<World>[]
                 {
                     w => w.SetFace(new Int3(14, 3, 10), Axis.Z, 0),
                     w => w.SetFill(new Int3(5, 1, 3), w.Materials.Id("snow"), 1),
                     w => w.SetSolid(new Int3(11, 1, 16), w.Materials.Id("wood")),
                     w => w.SetFace(new Int3(40, 9, 40), Axis.Y, w.Materials.Id("roof")),
                 })
        {
            var b = DemoWorld.Create();
            edit(b);
            Assert.NotNull(FirstDifference(a, b));
        }
        Assert.Null(FirstDifference(a, DemoWorld.Create()));
    }

    [Fact]
    public void WhatCannotBeWrittenIsRefusedWithAReason()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.Zones.Set(new Zone("a,b", new[] { new Box3(Int3.Zero, Int3.Zero) }));
        Assert.Contains("'a,b' cannot be written as a zone name", Assert.Throws<ArgumentException>(() => LevelWriter.Write(w)).Message);

        w = new World(MaterialTable.CreateDefault());
        w.Markers.Set(new Marker("m", Int3.Zero, null, new Dictionary<string, string> { ["two words"] = "x" }));
        Assert.Contains("cannot be written as a key", Assert.Throws<ArgumentException>(() => LevelWriter.Write(w)).Message);

        w = new World(MaterialTable.CreateDefault());
        w.Markers.Set(new Marker("m", Int3.Zero, null, new Dictionary<string, string> { ["facing"] = "x" }));
        Assert.Contains("has a meaning of its own", Assert.Throws<ArgumentException>(() => LevelWriter.Write(w)).Message);
    }

    [Fact]
    public void AnEmptyWorldIsALevelOfOneEmptyCell()
    {
        string text = LevelWriter.Write(new World(MaterialTable.CreateDefault()));
        Assert.Equal("level 1\nsize 1 1 1\norigin 0,0,0\nambient -5\n", text);
        Assert.Empty(LevelReader.Read(text).World.Chunks);
    }

    // ---- size ----

    [Fact]
    public void AFullSizeLevelLoadsQuickly()
    {
        // 128 × 32 × 128: ground, eight storeys of rooms with thin walls and floors, stairs,
        // snow of every depth on the roofs and outside.
        var w = new World(MaterialTable.CreateDefault());
        var m = w.Materials;
        ushort stone = m.Id("stone"), grass = m.Id("grass"), wood = m.Id("wood"), brick = m.Id("brick"), snow = m.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(127, 0, 127), stone);
        w.SetSolidBox(new(0, 1, 0), new(127, 1, 127), grass);
        for (int floor = 0; floor < 8; floor++)
        {
            int y0 = 2 + floor * 3;
            for (int z = 8; z < 120; z++)
            for (int x = 8; x < 120; x++)
            {
                w.SetFace(new(x, y0, z), Axis.Y, wood);
                for (int y = y0; y < y0 + 3; y++)
                {
                    if (x % 8 == 0 && z % 8 != 3) w.SetFace(new(x, y, z), Axis.X, brick);
                    if (z % 8 == 0 && x % 8 != 3) w.SetFace(new(x, y, z), Axis.Z, brick);
                }
                if (x % 16 == 5 && z % 16 == 5) w.SetSolid(new(x, y0, z), wood, CellShape.Slab);
            }
        }
        for (int z = 0; z < 128; z++)
        for (int x = 0; x < 128; x++)
        {
            bool roof = x is >= 8 and < 120 && z is >= 8 and < 120;
            if (roof) w.SetFace(new(x, 26, z), Axis.Y, wood);
            w.SetFill(new(x, roof ? 26 : 2, z), snow, (byte)(1 + (x * 31 + z * 17) % 255));
        }
        w.SetSolid(new(127, 31, 127), stone);

        var clock = Stopwatch.StartNew();
        string text = LevelWriter.Write(w);
        double writeMs = clock.Elapsed.TotalMilliseconds;

        LevelReader.Read(text); // once to warm up
        clock.Restart();
        var level = LevelReader.Read(text);
        double readMs = clock.Elapsed.TotalMilliseconds;

        output.WriteLine($"128 × 32 × 128: {text.Length / 1024} KiB of text in {text.Count(c => c == '\n')} lines; written in {writeMs:F0} ms, read in {readMs:F0} ms");
        Assert.Equal(new Int3(128, 32, 128), level.Bounds.Size);
        AssertSameCells(w, level.World);
        Assert.True(readMs < 3000, $"reading took {readMs:F0} ms");
        Assert.True(text.Length < 3_000_000, $"the text is {text.Length} characters");
    }
}

/// <summary>The example in DESIGN.md is a level that loads, and says what the text around it claims.</summary>
public class LevelDocumentationTests
{
    [Fact]
    public void TheExampleInTheDesignDocumentLoads()
    {
        string design = File.ReadAllText(Path.Combine(Path.GetDirectoryName(LevelSupport.LevelsFolder())!, "DESIGN.md")).Replace("\r\n", "\n");
        int start = design.IndexOf("```level\n", StringComparison.Ordinal) + "```level\n".Length;
        string text = design[start..design.IndexOf("\n```", start, StringComparison.Ordinal)] + "\n";

        var level = LevelReader.Read(text, new LevelReadOptions { SourceName = "DESIGN.md example" });
        var w = level.World;
        Assert.Equal("Guard hut", level.Name);
        Assert.Equal(new Int3(7, 4, 6), level.Bounds.Size);
        Assert.Equal(w.Materials.Id("frosted"), w.GetFace(new Int3(1, 1, 2), Axis.X));      // the west window
        Assert.Equal(w.Materials.Id("frosted"), w.GetFace(new Int3(2, 1, 4), Axis.Z));      // the south window
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(4, 1, 2), Axis.X));            // the doorway
        Assert.Equal(w.Materials.Id("brick"), w.GetFace(new Int3(4, 2, 2), Axis.X));      // closed one level up
        Assert.Equal(w.Materials.Id("roof"), w.GetFace(new Int3(2, 3, 2), Axis.Y));
        Assert.Equal(CellShape.Slab, w.GetShape(new Int3(5, 1, 1)));
        Assert.True(w.IsFullSolid(new Int3(5, 1, 2)));
        Assert.Equal((byte)255, w.GetFill(new Int3(6, 1, 5)).Amt);
        Assert.Equal(new[] { 440, 460 }, level.Zones["yard"].Data.Ints("plough"));
        Assert.Equal(4, level.Routes["rounds"].Points.Count);
        Assert.Equal("post", level.Routes["rounds"].Points[0].Marker);
        Assert.Empty(level.BrokenReferences());

        // The objects become entities with the ready-made factory; the guard is left for the game.
        var rest = LevelEntities.Spawn(level);
        Assert.Equal("guard", Assert.Single(rest).Type);
        Assert.True(Assert.Single(w.Entities.OnFace(new Int3(4, 1, 2), Axis.X)).IsLocked);
        Assert.Equal(4, w.Entities.Count); // door, lamp, chest and the key inside it

        string written = LevelWriter.Write(level);
        Assert.Equal(written, LevelWriter.Write(LevelReader.Read(written)));
    }
}
