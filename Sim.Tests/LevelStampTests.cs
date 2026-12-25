using Sim;
using Sim.Levels;
using static Sim.Tests.LevelSupport;

namespace Sim.Tests;

/// <summary>Prefabs: a fragment stamped into a level turned by quarter turns and mirrored, with everything in it turned alike.</summary>
public class LevelStampTests
{
    private const string Hut = """
        level 1
        size 20 8 30
        legend
        # = solid stone
        - | = wall brick
        end
        prefab hut
        size 3 1 2
        plan 0
        +-+
         # .
        end
        zone room 0,0,0..1,0,0 tags=room owner=@post
        marker post 2,0,1 facing=e
        route rounds @post 0,0,1:n 1,0,0 watch=@room
        object guard 0,0,0 face=n facing=n home=@post route=@rounds
        end prefab

        """;

    private static Level Stamped(string stamp) => LevelReader.Read(Hut.Replace("\r\n", "\n") + stamp + "\n");

    [Fact]
    public void UnturnedAStampIsACopyAtTheOffset()
    {
        var level = Stamped("stamp hut 10,5,20");
        var w = level.World;
        Assert.Equal(w.Materials.Id("brick"), w.GetFace(new Int3(10, 5, 20), Axis.Z));
        Assert.True(w.IsFullSolid(new Int3(10, 5, 20)));
        Assert.Equal(new Int3(12, 5, 21), level.Markers["post"].Cell);
        Assert.Equal(90, level.Markers["post"].Facing);
        Assert.Equal(new Box3(new Int3(10, 5, 20), new Int3(11, 5, 20)), level.Zones["room"].Bounds);
        Assert.Equal(new RoutePoint[] { new(new Int3(12, 5, 21), 90, "post"), new(new Int3(10, 5, 21), 0), new(new Int3(11, 5, 20)) }, level.Routes["rounds"].Points);
        var guard = Assert.Single(level.Objects);
        Assert.Equal((new Int3(10, 5, 20), Side.North, 0), (guard.Cell, guard.Face, guard.Facing));
        Assert.Equal((new Int3(10, 5, 20), Axis.Z), guard.WorldFace);
    }

    [Fact]
    public void AQuarterTurnMovesANorthWallToTheEastSide()
    {
        // Clockwise seen from above: the 3 × 2 hut becomes 2 × 3, its north side the east side.
        var level = Stamped("stamp hut 10,5,20 rot=90");
        var w = level.World;
        ushort brick = w.Materials.Id("brick");
        Assert.True(w.IsFullSolid(new Int3(11, 5, 20)));
        Assert.Equal(brick, w.GetFace(new Int3(12, 5, 20), Axis.X)); // the east side of 11,5,20 belongs to 12,5,20
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(11, 5, 20), Axis.Z));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(10, 5, 20), Axis.Z));
        Assert.Equal(1, CountFaces(w));

        Assert.Equal((new Int3(10, 5, 22), 180), (level.Markers["post"].Cell, level.Markers["post"].Facing));
        Assert.Equal(new Box3(new Int3(11, 5, 20), new Int3(11, 5, 21)), level.Zones["room"].Bounds);
        Assert.Equal(new RoutePoint[] { new(new Int3(10, 5, 22), 180, "post"), new(new Int3(10, 5, 20), 90), new(new Int3(11, 5, 21)) }, level.Routes["rounds"].Points);
        var guard = Assert.Single(level.Objects);
        Assert.Equal((new Int3(11, 5, 20), Side.East, 90), (guard.Cell, guard.Face, guard.Facing));
        Assert.Equal((new Int3(12, 5, 20), Axis.X), guard.WorldFace);
    }

    [Fact]
    public void AHalfTurnAndThreeQuarterTurns()
    {
        var half = Stamped("stamp hut 10,5,20 rot=180");
        Assert.True(half.World.IsFullSolid(new Int3(12, 5, 21)));
        Assert.Equal(half.World.Materials.Id("brick"), half.World.GetFace(new Int3(12, 5, 22), Axis.Z)); // south side of 12,5,21
        Assert.Equal((new Int3(10, 5, 20), 270), (half.Markers["post"].Cell, half.Markers["post"].Facing));
        Assert.Equal(Side.South, half.Objects[0].Face);

        var three = Stamped("stamp hut 10,5,20 rot=270");
        Assert.True(three.World.IsFullSolid(new Int3(10, 5, 22)));
        Assert.Equal(three.World.Materials.Id("brick"), three.World.GetFace(new Int3(10, 5, 22), Axis.X)); // west side
        Assert.Equal((new Int3(11, 5, 20), 0), (three.Markers["post"].Cell, three.Markers["post"].Facing));
        Assert.Equal((Side.West, 270), (three.Objects[0].Face, three.Objects[0].Facing));
    }

    [Fact]
    public void MirroringSwapsEastAndWestOrNorthAndSouth()
    {
        var x = Stamped("stamp hut 10,5,20 mirror=x");
        Assert.True(x.World.IsFullSolid(new Int3(12, 5, 20)));
        Assert.Equal(x.World.Materials.Id("brick"), x.World.GetFace(new Int3(12, 5, 20), Axis.Z)); // still the north side
        Assert.Equal((new Int3(10, 5, 21), 270), (x.Markers["post"].Cell, x.Markers["post"].Facing));
        Assert.Equal(new Box3(new Int3(11, 5, 20), new Int3(12, 5, 20)), x.Zones["room"].Bounds);
        Assert.Equal((Side.North, 0), (x.Objects[0].Face, x.Objects[0].Facing));

        var z = Stamped("stamp hut 10,5,20 mirror=z");
        Assert.True(z.World.IsFullSolid(new Int3(10, 5, 21)));
        Assert.Equal(z.World.Materials.Id("brick"), z.World.GetFace(new Int3(10, 5, 22), Axis.Z)); // now the south side
        Assert.Equal((new Int3(12, 5, 20), 90), (z.Markers["post"].Cell, z.Markers["post"].Facing));
        Assert.Equal((Side.South, 180), (z.Objects[0].Face, z.Objects[0].Facing));

        // Mirrored east–west, then a quarter turn.
        var both = Stamped("stamp hut 10,5,20 mirror=x rot=90");
        Assert.True(both.World.IsFullSolid(new Int3(11, 5, 22)));
        Assert.Equal(both.World.Materials.Id("brick"), both.World.GetFace(new Int3(12, 5, 22), Axis.X));
        Assert.Equal((new Int3(10, 5, 20), 0), (both.Markers["post"].Cell, both.Markers["post"].Facing));
    }

    [Theory]
    [InlineData("rot=90", "stairs wood 0,0,0 s 4")]
    [InlineData("rot=180", "stairs wood 3,0,0 w 4")]
    [InlineData("rot=270", "stairs wood 0,0,3 n 4")]
    [InlineData("mirror=x", "stairs wood 3,0,0 w 4")]
    [InlineData("mirror=z", "stairs wood 0,0,0 e 4")]
    [InlineData("mirror=x rot=90", "stairs wood 0,0,3 n 4")]
    public void StairsClimbInTheTurnedDirection(string turn, string same)
    {
        const string head = "level 1\nsize 4 2 4\n";
        var stamped = LevelReader.Read(head + "prefab flight\nsize 4 2 1\nstairs wood 0,0,0 e 4\nend prefab\nstamp flight 0,0,0 " + turn + "\n");
        var direct = LevelReader.Read(head + same + "\n");
        Assert.Null(FirstDifference(direct.World, stamped.World));
        Assert.Equal(6, direct.World.Chunks.Values.Sum(c => c.Solid.Count(s => s != 0)));
    }

    public static IEnumerable<object[]> Turns() =>
        from mirror in new[] { false, true } from turns in new[] { 0, 1, 2, 3 } select new object[] { turns, mirror };

    [Theory]
    [MemberData(nameof(Turns))]
    public void EveryCellAndFaceLandsWhereItsCentreTurnsTo(int turns, bool mirror)
    {
        // The stamp works on corners of the cell lattice. This checks it against the same
        // turn worked out on centres instead: a cell's centre, and the centre of each face.
        var size = new Int3(5, 3, 4);
        var origin = new Int3(-2, 1, 3);
        var mats = MaterialTable.CreateDefault();
        var prefab = new Level(new World(mats), new Box3(origin, origin + size - new Int3(1, 1, 1)));
        var rng = new Random(turns * 2 + (mirror ? 1 : 0));
        ushort[] solids = { mats.Id("stone"), mats.Id("wood"), mats.Id("brick") };
        ushort Solid() => solids[rng.Next(solids.Length)];
        for (int y = 0; y < size.Y; y++)
        for (int z = 0; z <= size.Z; z++)
        for (int x = 0; x <= size.X; x++)
        {
            var p = origin + new Int3(x, y, z);
            bool inside = x < size.X && z < size.Z;
            if (inside && rng.Next(4) == 0) prefab.World.SetSolid(p, Solid(), rng.Next(2) == 0 ? CellShape.Slab : CellShape.Full);
            if (inside && rng.Next(4) == 0) prefab.World.SetFill(p, mats.Id("snow"), (byte)rng.Next(1, 256));
            if (inside && rng.Next(3) == 0) prefab.World.SetFace(p, Axis.Y, Solid());
            if (z < size.Z && rng.Next(3) == 0) prefab.World.SetFace(p, Axis.X, Solid());
            if (x < size.X && rng.Next(3) == 0) prefab.World.SetFace(p, Axis.Z, Solid());
        }

        var at = new Int3(7, -2, 9);
        var level = new Level(new World(mats), new Box3(new Int3(0, -4, 0), new Int3(31, 7, 31)));
        level.Stamp(prefab, at, new LevelTransform(turns, mirror));

        // In doubled coordinates a cell's centre is all odd, and a face's centre is even on its axis.
        (int X, int Y, int Z) Turn(int x, int y, int z)
        {
            int w = 2 * size.X, d = 2 * size.Z;
            if (mirror) x = w - x;
            for (int t = 0; t < turns; t++)
            {
                (x, z) = (d - z, x);
                (w, d) = (d, w);
            }
            return (x, y, z);
        }

        var expected = new World(mats);
        int faces = 0;
        for (int y = 0; y < size.Y; y++)
        for (int z = 0; z <= size.Z; z++)
        for (int x = 0; x <= size.X; x++)
        {
            var p = origin + new Int3(x, y, z);
            if (x < size.X && z < size.Z)
            {
                var (cx, cy, cz) = Turn(2 * x + 1, 2 * y + 1, 2 * z + 1);
                var to = new Int3((cx - 1) / 2, (cy - 1) / 2, (cz - 1) / 2) + at;
                if (prefab.World.GetSolid(p) != 0) expected.SetSolid(to, prefab.World.GetSolid(p), prefab.World.GetShape(p));
                var (fm, fa) = prefab.World.GetFill(p);
                if (fa != 0) expected.SetFill(to, fm, fa);
                if (prefab.World.GetFace(p, Axis.Y) != 0) { expected.SetFace(to, Axis.Y, prefab.World.GetFace(p, Axis.Y)); faces++; }
            }
            if (prefab.World.GetFace(p, Axis.X) is var fx and not 0) { Wall(2 * x, 2 * y + 1, 2 * z + 1, fx); faces++; }
            if (prefab.World.GetFace(p, Axis.Z) is var fz and not 0) { Wall(2 * x + 1, 2 * y + 1, 2 * z, fz); faces++; }
        }

        void Wall(int x2, int y2, int z2, ushort mat)
        {
            var (cx, cy, cz) = Turn(x2, y2, z2);
            if (cx % 2 == 0) expected.SetFace(new Int3(cx / 2, (cy - 1) / 2, (cz - 1) / 2) + at, Axis.X, mat);
            else expected.SetFace(new Int3((cx - 1) / 2, (cy - 1) / 2, cz / 2) + at, Axis.Z, mat);
        }

        Assert.Null(FirstDifference(expected, level.World));
        Assert.True(faces > 40);
        Assert.Equal(faces, CountFaces(level.World));

        // Turning back gives the fragment again: a mirrored turn undoes itself, a plain one is undone by the rest of the circle.
        var turned = new Level(level.World, new Box3(at, at + new LevelTransform(turns, mirror).MapSize(size) - new Int3(1, 1, 1)));
        var back = new Level(new World(mats), prefab.Bounds);
        back.Stamp(turned, origin, mirror ? new LevelTransform(turns, true) : new LevelTransform(4 - turns));
        Assert.Null(FirstDifference(prefab.World, back.World));
    }

    private static int CountFaces(World w) =>
        w.Chunks.Values.Sum(c => c.FaceX.Count(f => f != 0) + c.FaceY.Count(f => f != 0) + c.FaceZ.Count(f => f != 0));

    [Fact]
    public void StampedTwiceUnderTwoNamesEverythingKeepsItsOwnReferences()
    {
        var level = Stamped("stamp hut 0,0,0 as=west\nstamp hut 10,0,0 as=east rot=180\nobject sign 5,0,5 points=@west.post,@east.room");

        Assert.Equal(new[] { "east.post", "west.post" }, level.Markers.All.Select(m => m.Name));
        Assert.Equal(new[] { "east.room", "west.room" }, level.Zones.All.Select(z => z.Name));
        Assert.Equal(new[] { "east.rounds", "west.rounds" }, level.Routes.All.Select(r => r.Name));
        Assert.Equal("west.post", level.Zones["west.room"].Data.Ref("owner"));
        Assert.Equal("east.room", level.Routes["east.rounds"].Data.Ref("watch"));
        Assert.Equal("east.post", level.Routes["east.rounds"].Points[0].Marker);
        Assert.Equal(level.Markers["east.post"].Cell, level.Routes["east.rounds"].Points[0].Cell);
        var guards = level.ObjectsOfType("guard").ToList();
        Assert.Equal(new[] { "west.post", "east.post" }, guards.Select(g => g.Data.Ref("home")));
        Assert.Equal(new[] { "west.rounds", "east.rounds" }, guards.Select(g => g.Data.Ref("route")));
        Assert.Equal(new[] { "west.post", "east.room" }, level.ObjectsOfType("sign").Single().Data.Refs("points"));
        Assert.Empty(level.BrokenReferences());

        // And all of it survives being written out and read again.
        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text);
        Assert.Equal(text, LevelWriter.Write(again));
        Assert.Equal(level.Routes["east.rounds"].Points, again.Routes["east.rounds"].Points);
    }

    private const string Storey = """
        level 1
        size 20 4 6
        prefab storey
        size 5 3 5
        object door 1,0,1 name=left_door
        object lever 2,0,1 opens=@left_door with=@post
        object chest 3,0,1 name=chest holds=key,key holds.2.name=spare label="An old chest"
        object lamp 4,0,1
        marker post 0,0,0
        end prefab

        """;

    [Fact]
    public void ObjectsOfTwoCopiesHaveNamesOfTheirOwn()
    {
        var level = LevelReader.Read(Storey + "stamp storey 0,0,0 as=s1\nstamp storey 6,0,0 as=s2 rot=90\nstamp storey 12,0,0");
        string[] Of(string type, string key) => level.ObjectsOfType(type).Select(o => o.Data.Text(key) ?? "-").ToArray();
        Assert.Equal(new[] { "s1.left_door", "s2.left_door", "left_door" }, Of("door", "name"));
        Assert.Equal(new[] { "@s1.left_door", "@s2.left_door", "@left_door" }, Of("lever", "opens"));
        Assert.Equal(new[] { "-", "-", "-" }, Of("lamp", "name"));
        Assert.Equal(new[] { "s1.chest", "s2.chest", "chest" }, Of("chest", "name"));
        Assert.Equal(new[] { "s1.spare", "s2.spare", "spare" }, Of("chest", "holds.2.name"));
        Assert.Equal(new[] { "-", "-", "-" }, Of("chest", "holds.1.name"));
        Assert.All(Of("chest", "label"), l => Assert.Equal("An old chest", l));
        Assert.Empty(level.BrokenReferences());
        string text = LevelWriter.Write(level);
        Assert.Equal(text, LevelWriter.Write(LevelReader.Read(text)));
    }

    [Fact]
    public void ObjectsKeepSharedNamesIfTheStampSaysSo()
    {
        var level = LevelReader.Read(Storey + "stamp storey 0,0,0 as=s1 names=shared\nstamp storey 6,0,0 as=s2 names=shared\nstamp storey 12,0,0 as=s3 names=own");
        Assert.Equal(new[] { "left_door", "left_door", "s3.left_door" }, level.ObjectsOfType("door").Select(o => o.Data.Text("name")));
        Assert.Equal(new[] { "@left_door", "@left_door", "@s3.left_door" }, level.ObjectsOfType("lever").Select(o => o.Data.Text("opens")));
        Assert.Equal(new[] { "s1.post", "s2.post", "s3.post" }, level.ObjectsOfType("lever").Select(o => o.Data.Ref("with")));
        Assert.Contains("names= goes with as=", Assert.Throws<LevelFormatException>(() => LevelReader.Read(Storey + "stamp storey 0,0,0 names=shared")).Message);
        Assert.Contains("names=own", Assert.Throws<LevelFormatException>(() => LevelReader.Read(Storey + "stamp storey 0,0,0 as=a names=both")).Message);
    }

    [Fact]
    public void MergeLeavesWhatTheFragmentDoesNotCoverAndReplaceCutsItsWholeBox()
    {
        const string text = """
            level 1
            size 6 2 6
            legend
            # = solid stone
            w = solid wood
            - | = wall brick
            end
            box # 0,0,0..5,1,5
            wall brick 0,0,0..5,1,5 around
            prefab chamber
            size 3 2 3
            layer 0
            ...
            .w.
            ...
            end
            end prefab
            stamp chamber 0,0,0
            stamp chamber 3,0,3 mode=replace
            """;
        var w = LevelReader.Read(text).World;
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick");

        // Merged: only the wooden block was written.
        Assert.Equal(wood, w.GetSolid(new Int3(1, 0, 1)));
        Assert.Equal(stone, w.GetSolid(new Int3(0, 0, 0)));
        Assert.Equal(stone, w.GetSolid(new Int3(1, 1, 1)));
        Assert.Equal(brick, w.GetFace(new Int3(0, 0, 0), Axis.X));

        // Replaced: the box is the chamber, empty cells and missing walls included.
        Assert.Equal(wood, w.GetSolid(new Int3(4, 0, 4)));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(3, 0, 3)));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(5, 1, 5)));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(6, 0, 5), Axis.X));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(5, 1, 6), Axis.Z));
        Assert.Equal(stone, w.GetSolid(new Int3(2, 0, 3)));
        Assert.Equal(brick, w.GetFace(new Int3(6, 0, 2), Axis.X));
    }

    [Fact]
    public void AStampThatDoesNotFitChangesNothing()
    {
        var mats = MaterialTable.CreateDefault();
        var prefab = new Level(new World(mats), new Box3(Int3.Zero, new Int3(3, 0, 1)));
        prefab.World.SetSolid(Int3.Zero, mats.Id("stone"));
        prefab.Markers.Set(new Marker("m", Int3.Zero));
        var level = new Level(new World(mats), new Box3(Int3.Zero, new Int3(4, 0, 2)));
        level.Markers.Set(new Marker("m", new Int3(4, 0, 2)));

        Assert.Throws<ArgumentException>(() => level.Stamp(prefab, new Int3(2, 0, 0)));                       // too far east
        Assert.Throws<ArgumentException>(() => level.Stamp(prefab, Int3.Zero, new LevelTransform(1)));        // too deep once turned
        Assert.Throws<ArgumentException>(() => level.Stamp(prefab, Int3.Zero));                               // the name is taken
        Assert.Empty(level.World.Chunks);
        Assert.Equal(new Int3(4, 0, 2), level.Markers["m"].Cell);

        level.Stamp(prefab, Int3.Zero, prefix: "a");
        Assert.Equal(Int3.Zero, level.Markers["a.m"].Cell);
        Assert.True(level.World.IsFullSolid(Int3.Zero));
    }

    private static Level From(string lines, string stamp = "stamp hut2 10,5,20") => Stamped($"prefab hut2 from hut\n{lines}end prefab\n{stamp}");

    [Fact]
    public void APrefabFromAnotherSaysOnlyWhatIsDifferent()
    {
        Assert.Equal(LevelWriter.Write(Stamped("stamp hut 10,5,20 rot=90 as=a")), LevelWriter.Write(From("", "stamp hut2 10,5,20 rot=90 as=a")));

        var level = From("box . 0,0,0\nwall none 0,0,0..1,0,0 n\nmarker post 0,0,0 facing=s\nwithout object guard\nobject chair 1,0,1\n");
        var w = level.World;
        Assert.Equal((MaterialTable.Air, MaterialTable.Air), (w.GetSolid(new Int3(10, 5, 20)), w.GetFace(new Int3(10, 5, 20), Axis.Z)));
        Assert.Equal((new Int3(10, 5, 20), 180), (level.Markers["post"].Cell, level.Markers["post"].Facing!.Value));
        Assert.Equal(new RoutePoint(new Int3(10, 5, 20), 180, "post"), level.Routes["rounds"].Points[0]); // it goes by the marker
        Assert.Equal("chair", Assert.Single(level.Objects).Type);
        // The first one is as it was.
        Assert.Equal(LevelWriter.Write(Stamped("stamp hut 1,1,1")), LevelWriter.Write(From("without object guard\n", "stamp hut 1,1,1")));
        // And one from that one again.
        Assert.Empty(Stamped("prefab b from hut\nwithout object guard 0,0,0\nend prefab\nprefab c from b\nmarker extra 0,0,1\nend prefab\nstamp c 0,0,0").Objects);
    }

    [Theory]
    [InlineData("size 3 1 2\n", "has its size from 'hut'")]
    [InlineData("origin 1,1,1\n", "has its origin from 'hut'")]
    [InlineData("without object cat\n", "'hut' has no object 'cat'")]
    [InlineData("without object guard 1,0,0\n", "'hut' has no object 'guard' at 1,0,0")]
    [InlineData("without cat x\n", "unexpected 'cat'")]
    [InlineData("without marker post\n", "refers to what is not there any more")]
    [InlineData("marker post 0,0,0\nmarker post 0,0,1\n", "marker 'post' already exists")]
    public void MistakesInAPrefabFromAnother(string lines, string message) =>
        Assert.Contains(message, Assert.Throws<LevelFormatException>(() => From(lines)).Message);

    [Theory]
    [InlineData("prefab x from y\nend prefab", "unknown prefab 'y'")]
    [InlineData("prefab x like hut\nend prefab", "unexpected 'like'")]
    [InlineData("prefab x from\nend prefab", "unexpected 'from'")]
    [InlineData("without marker post", "for a prefab made from another one")]
    public void MistakesAboutPrefabsFromOthers(string lines, string message) =>
        Assert.Contains(message, Assert.Throws<LevelFormatException>(() => Stamped(lines)).Message);
}
