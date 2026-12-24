using System.Runtime.InteropServices;
using Sim;

namespace Sim.Tests;

public class CutawayTests
{
    private const int Size = 48, Roof = 4;
    /// <summary>Someone in the house with thin walls, and someone in the one built of blocks.</summary>
    private static readonly Int3 InHouse = new(15, 1, 15), InBlockHouse = new(34, 1, 15);

    private static bool Same(MeshData a, MeshData b) =>
        Equal(a.Positions, b.Positions) && Equal(a.Normals, b.Normals) && Equal(a.Colors, b.Colors) && Equal(a.Indices, b.Indices);

    private static bool Equal<T>(List<T> a, List<T> b) where T : unmanaged =>
        MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(a)).SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(b)));

    /// <summary>
    /// Two houses across several chunks. The first has thin walls, is L-shaped (x 12–19, z 12–19
    /// without the corner from 16, 16) and has a chimney, a tower standing in its corner, a hill
    /// behind it and a fence running up to it. The second is built of blocks (x 30–38, z 12–19).
    /// </summary>
    private static World Village(int snowDepth, bool hill = true)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood"), roof = w.Materials.Id("roof"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);

        for (int z = 12; z <= 19; z++)
        for (int x = 12; x <= 19; x++)
        {
            if (!InL(x, z)) continue;
            w.SetFace(new(x, Roof, z), Axis.Y, roof);
            for (int y = 1; y <= Roof; y++) // the walls stand up above the roof as a parapet
            {
                if (!InL(x - 1, z)) w.SetFace(new(x, y, z), Axis.X, brick);
                if (!InL(x + 1, z)) w.SetFace(new(x + 1, y, z), Axis.X, brick);
                if (!InL(x, z - 1) && (x != 14 || y > 2)) w.SetFace(new(x, y, z), Axis.Z, brick);
                if (!InL(x, z + 1)) w.SetFace(new(x, y, z + 1), Axis.Z, brick);
            }
        }
        w.SetSolidBox(new(12, 1, 17), new(12, Roof + 1, 17), stone); // chimney
        w.SetSolidBox(new(18, 1, 18), new(18, Roof + 2, 18), stone); // the tower
        for (int x = 20; x <= 25; x++) w.SetFace(new(x, 1, 12), Axis.Z, wood); // the fence
        if (hill)
        {
            w.SetSolidBox(new(9, 1, 21), new(17, Roof + 1, 24), stone);
            w.SetSolidBox(new(9, 1, 20), new(14, Roof, 20), stone);
        }

        w.SetSolidBox(new(30, 1, 12), new(38, Roof - 1, 19), brick);
        w.SetSolidBox(new(31, 1, 13), new(37, Roof - 1, 18), 0);
        w.SetSolidBox(new(34, 1, 12), new(34, 2, 12), 0); // door
        w.SetSolidBox(new(30, Roof, 12), new(38, Roof, 19), wood);

        for (int z = 0; z < Size && snowDepth > 0; z++)
        for (int x = 0; x < Size; x++)
        {
            int y = 1;
            bool covered = WallCut.CeilingAbove(w, new(x, 0, z)) is { } above && above >= Roof;
            for (int k = 1; k < 10; k++)
                if (w.GetSolid(new(x, k, z)) != 0 || w.GetFace(new(x, k, z), Axis.Y) != 0) y = w.GetSolid(new(x, k, z)) != 0 ? k + 1 : k;
            int amount = (covered ? Math.Min(snowDepth, 220) : snowDepth) + (int)(40 * Math.Sin(x * 0.8) * Math.Cos(z * 0.6));
            for (; amount > 0; y++, amount -= 255) w.SetFill(new(x, y, z), snow, (byte)Math.Min(255, amount));
        }
        return w;

        static bool InL(int x, int z) => x is >= 12 and <= 19 && z is >= 12 and <= 19 && !(x >= 16 && z >= 16);
    }

    private static IEnumerable<MeshData> Fills(World w, Cutaway cut) => w.Chunks.Keys.Select(cc => ChunkMesher.BuildFill(w, cc, cut));

    /// <summary>Highest vertex within a range of columns, away from its border.</summary>
    private static float Top(World w, Cutaway cut, int x0, int z0, int x1, int z1, float inset = 0.3f)
    {
        float top = 0;
        foreach (var cc in w.Chunks.Keys)
        {
            var at = ChunkMesher.Build(w, cc, cut).Positions;
            for (int i = 0; i < at.Count; i += 3)
                if (at[i] >= x0 + inset && at[i] <= x1 + 1 - inset && at[i + 2] >= z0 + inset && at[i + 2] <= z1 + 1 - inset) top = Math.Max(top, at[i + 1]);
        }
        return top;
    }

    [Fact]
    public void OneRoofIsTheExactGroundPlanOfTheBuilding()
    {
        var w = Village(0);
        var house = Cutaway.Around(w, InHouse);
        Assert.Equal((Roof, 1), (house.Y, house.WallY));
        for (int z = 5; z < 28; z++)
        for (int x = 5; x < 45; x++)
            Assert.True((x is >= 12 and <= 19 && z is >= 12 and <= 19 && !(x >= 16 && z >= 16)) == house.Covers(x, z), $"{x}, {z}");

        // Block walls and their corners are part of the building, thin walls either way.
        var blocks = Cutaway.Around(w, InBlockHouse);
        for (int z = 5; z < 28; z++)
        for (int x = 5; x < 45; x++)
            Assert.True((x is >= 30 and <= 38 && z is >= 12 and <= 19) == blocks.Covers(x, z), $"{x}, {z}");

        Assert.Equal(Cutaway.None, Cutaway.Around(w, new(24, 1, 15)));
        Cutaway.Around(w, new(12, 1, 17)); // inside the chimney: anything but an exception
        Assert.Equal(house, Cutaway.Around(w, new(13, 1, 13)));
        Assert.NotEqual(house, blocks);
        Assert.Equal(int.MaxValue, Cutaway.Around(w, InHouse, lowWalls: false).WallY);
    }

    [Fact]
    public void StairsBelongToTheBuildingOnEveryStorey()
    {
        var w = DemoWorld.Create();
        var plan = Footprint.Box(DemoWorld.HouseX0, DemoWorld.HouseZ0, DemoWorld.HouseX1, DemoWorld.HouseZ1);
        Assert.Equal(new Cutaway(DemoWorld.UpperY, 1, plan), Cutaway.Around(w, new(12, 1, 12)));
        Assert.Equal(new Cutaway(DemoWorld.RoofY, 4, plan), Cutaway.Around(w, new(12, 4, 12)));
    }

    [Fact]
    public void ClimbingStairsChangesTheCutOnceOnArrival()
    {
        var w = DemoWorld.Create();
        var below = Cutaway.Around(w, new(12, 1, 12));
        var above = Cutaway.Around(w, new(18, DemoWorld.UpperY, 12));
        for (int x = 11; x <= 16; x++)
        {
            // Under the opening there is only the roof overhead, three levels above the ceiling of the room.
            int y = 1;
            while (w.IsFullSolid(new(x, y, DemoWorld.HouseZ1))) y++;
            var step = new Int3(x, y, DemoWorld.HouseZ1);
            Assert.Equal(DemoWorld.RoofY, WallCut.CeilingAbove(w, step));
            Assert.Equal(y < DemoWorld.UpperY ? below : above, Cutaway.Around(w, step));
        }

        // Never higher than what is right overhead: a low porch against a higher room.
        ushort roof = w.Materials.Id("roof");
        for (int z = 11; z <= 13; z++) w.SetFace(new(DemoWorld.HouseX1 + 1, 3, z), Axis.Y, roof);
        Assert.Equal(3, Cutaway.Around(w, new(DemoWorld.HouseX1 + 1, 1, 12)).Y);
    }

    [Fact]
    public void OnlyTheBuildingOneIsInIsCut()
    {
        var w = Village(150);
        var cut = Cutaway.Around(w, InHouse, lowWalls: false);

        // The roof, the snow on it, the parapet and the chimney are gone; the rest stands as before.
        Assert.True(Top(w, Cutaway.None, 12, 12, 19, 15) > Roof + 0.5f);
        Assert.InRange(Top(w, cut, 11, 12, 19, 15), 3.9f, Roof);
        Assert.InRange(Top(w, cut, 12, 17, 12, 17, inset: 0), 3.9f, Roof);
        Assert.True(Top(w, cut, 18, 18, 18, 18) > Roof + 3); // the tower in the corner of the L
        Assert.True(Top(w, cut, 9, 21, 17, 24) > Roof + 2);  // the hill
        Assert.True(cut.IsWallHidden(new(20, Roof, 13), Axis.X));
        Assert.False(cut.IsWallHidden(new(20, Roof - 1, 13), Axis.X));

        // The neighbour is untouched down to the last triangle, with lowered walls too.
        foreach (var c in new[] { cut, Cutaway.Around(w, InHouse) })
            Assert.True(Same(ChunkMesher.Build(w, new(2, 0, 0)), ChunkMesher.Build(w, new(2, 0, 0), c)));

        // The snow around the house lies as it did, from two cells away on.
        var before = GroundSnow(Cutaway.None);
        var after = GroundSnow(cut);
        Assert.True(before.Count > 1000);
        Assert.Equal(before, after);

        HashSet<(float, float, float)> GroundSnow(Cutaway c)
        {
            var result = new HashSet<(float, float, float)>();
            foreach (var mesh in Fills(w, c))
                for (int i = 0; i < mesh.Positions.Count; i += 3)
                {
                    var (x, y, z) = (mesh.Positions[i], mesh.Positions[i + 1], mesh.Positions[i + 2]);
                    if (x is < 9.9f or > 22.1f || z is < 9.9f or > 22.1f) result.Add((x, y, z));
                }
            return result;
        }
    }

    [Fact]
    public void LevelAndLoweredWallsAreCutWithinTheirBox()
    {
        // Callers that pass a level and a wall cut separately get the same picture for a house without corners.
        var w = Village(150);
        var cell = InBlockHouse;
        var cut = Cutaway.Around(w, cell);
        Assert.Equal(cut, Cutaway.From(WallCut.CeilingAbove(w, cell)!.Value, WallCut.Around(w, cell)));
        Assert.Equal(cut, Cutaway.From(cut.Y, cut.Walls));
        var high = Cutaway.Around(w, cell, lowWalls: false);
        Assert.Equal(high, Cutaway.From(high.Y, high.Walls));
        Assert.Equal(new Cutaway(3), Cutaway.From(3, WallCut.None));
        Assert.Equal(new Cutaway(3), Cutaway.From(3, null));
        Assert.Equal(WallCut.None, new Cutaway(3).Walls);
    }

    [Fact]
    public void ALevelAloneCutsTheWholeWorld()
    {
        var w = Village(400);
        var everywhere = Footprint.Box(-8, -8, Size + 8, Size + 8);
        for (int y = 0; y <= 8; y += 2)
        {
            var cut = new Cutaway(y);
            foreach (var cc in w.Chunks.Keys)
            {
                var mesh = ChunkMesher.Build(w, cc, cut);
                Assert.True(Same(mesh, ChunkMesher.Build(w, cc, y)));
                Assert.True(Same(mesh, ChunkMesher.Build(w, cc, cut with { Area = everywhere })));
                for (int i = 1; i < mesh.Positions.Count; i += 3) Assert.True(mesh.Positions[i] <= y + 1e-4f);
            }
        }
    }

    [Theory]
    [InlineData(100), InlineData(900)]
    public void SnowAroundACutBuildingHasNoCracks(int depth)
    {
        var w = Village(depth);
        // The surface may end on whatever carries it, such as the ground, a roof or the hill, and against blocks.
        foreach (var cut in new[] { Cutaway.Around(w, InHouse), Cutaway.Around(w, InBlockHouse), new Cutaway(3) })
            SurfaceChecks.HasNoCracks(Fills(w, cut), $"{cut}", p =>
                p.X is <= 0 or >= Size || p.Z is <= 0 or >= Size || p.Y <= 1.001f || AtSomething(cut, p.X, p.Y, p.Z));

        bool AtSomething(Cutaway cut, float x, float y, float z)
        {
            for (int dz = -1; dz <= 1; dz += 2)
            for (int dx = -1; dx <= 1; dx += 2)
            {
                // Down to the lower end of the snow's edge where it hangs over the rounding of a block.
                var p = new Int3((int)MathF.Floor(x + dx * 0.26f), (int)MathF.Floor(y + ChunkMesher.Bevel + 0.002f), (int)MathF.Floor(z + dz * 0.26f));
                if (y <= p.Y + 0.01f && !cut.IsHidden(p + Int3.Down) && (w.GetFace(p, Axis.Y) != 0 || w.IsFullSolid(p + Int3.Down))) return true;
                p = p with { Y = (int)MathF.Floor(y) };
                if (!cut.IsHidden(p) && w.IsFullSolid(p)) return true;
            }
            return false;
        }
    }

    [Theory]
    [InlineData(0), InlineData(900)]
    public void NoHolesAreSeenAroundACutBuilding(int depth)
    {
        var w = Village(depth);
        foreach (var cut in new[]
        {
            Cutaway.Around(w, InHouse), Cutaway.Around(w, InHouse, lowWalls: false),
            Cutaway.Around(w, InBlockHouse), new Cutaway(5, 1, Footprint.Box(10, 14, 16, 22)),
        })
        {
            var meshes = w.Chunks.Keys.Select(cc => ChunkMesher.Build(w, cc, cut)).ToList();
            foreach (var direction in new[] { (0.7f, -1f, 0.5f), (-0.5f, -1f, -0.7f) })
            {
                var where = new List<string>();
                int holes = SurfaceChecks.HolesSeen(meshes, direction, (8, 9), (42, 27), 0.17f, where);
                Assert.True(holes == 0, $"{cut} from {direction}: {holes}, e.g. {string.Join(" ", where.Take(6))}");
            }
        }
    }

    [Fact]
    public void SlicedBlocksAreClosedAndFlat()
    {
        // A stepped pile of blocks, cut at its corner, through its middle and around a single column.
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(2, 0, 2), new(10, 2, 10), stone);
        w.SetSolidBox(new(4, 3, 4), new(10, 3, 10), stone);
        foreach (var cut in new[]
        {
            Cutaway.None, new Cutaway(2, Area: Footprint.Box(0, 0, 5, 6)), new Cutaway(1, Area: Footprint.Box(5, 0, 6, 12)),
            new Cutaway(3, Area: Footprint.Box(7, 7, 7, 7)), new Cutaway(3, Area: Footprint.Box(4, 6, 4, 6)),
        })
        {
            var mesh = new[] { ChunkMesher.BuildStructure(w, Int3.Zero, cut) };
            foreach (var direction in new[] { (0.7f, -1f, 0.5f), (-0.6f, -1f, 0.8f), (-0.5f, -1f, -0.7f), (0.8f, -1f, -0.6f) })
            {
                var where = new List<string>();
                int holes = SurfaceChecks.HolesSeen(mesh, direction, (1, 1), (13, 13), 0.06f, where);
                Assert.True(holes == 0, $"{cut} from {direction}: {holes}, e.g. {string.Join(" ", where.Take(6))}");
            }
        }

        // The rounded edge ends before the slice: the last block has its square corner there.
        var sliced = ChunkMesher.BuildStructure(w, Int3.Zero, new Cutaway(2, Area: Footprint.Box(0, 0, 5, 6)));
        Assert.Contains(Enumerable.Range(0, sliced.VertexCount), i =>
            (sliced.Positions[i * 3], sliced.Positions[i * 3 + 1], sliced.Positions[i * 3 + 2]) == (6, 3, 2) && sliced.Normals[i * 3 + 1] == 1);
    }

    [Fact]
    public void ASlicedFloorShowsItsEdge()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort wood = w.Materials.Id("wood");
        w.SetFace(new(3, 2, 3), Axis.Y, wood);
        int alone = ChunkMesher.Build(w, Int3.Zero).TriangleCount;
        w.SetFace(new(4, 2, 3), Axis.Y, wood);
        Assert.Equal(alone, ChunkMesher.Build(w, Int3.Zero, new Cutaway(2, Area: Footprint.Box(4, 3, 4, 3))).TriangleCount);
    }

    [Fact]
    public void SnowEndsInAStraightFaceWhereTheBlocksUnderItAreCut()
    {
        // A plateau with a metre of snow, and the snow hidden from a few columns of it.
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 1, 15), w.Materials.Id("stone"));
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 16; x++)
            w.SetFill(new(x, 2, z), w.Materials.Id("snow"), 250);
        foreach (int size in new[] { 1, 4 })
        {
            var at = ChunkMesher.BuildFill(w, Int3.Zero, new Cutaway(2, Area: Footprint.Box(6, 6, 5 + size, 5 + size))).Positions;
            float lowest = 9;
            bool corner = false;
            for (int i = 0; i < at.Count; i += 3)
            {
                float x = at[i], y = at[i + 1], z = at[i + 2];
                Assert.False(x > 6.001f && x < 5.999f + size && z > 6.001f && z < 5.999f + size, $"snow inside the cut at {x}, {y}, {z}");
                if (x is > 5 and < 11 && z is > 5 and < 11) lowest = Math.Min(lowest, y);
                corner |= x == 6 && z == 6 && y > 2.9f;
            }
            Assert.True(corner);
            // Down over the rounding that the block below may have, not just to the level of the ground.
            Assert.Equal(2 - ChunkMesher.Bevel, lowest, 3);
        }
    }

    /// <summary>Cuts of all kinds one after the other: every mesh that changes must be asked for, and not many others.</summary>
    [Theory]
    [InlineData(1), InlineData(2)]
    public void EveryMeshThatACutChangesIsReported(int seed)
    {
        var random = new Random(seed);
        var w = Village(420);
        // Rough ground under snow, with walls and floors, around a corner of eight chunks (x, z = 32, y = 16).
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick");
        for (int z = 25; z < 40; z++)
        for (int x = 25; x < 40; x++)
        {
            int y = random.Next(10, 19), depth = random.Next(4) == 0 ? 0 : random.Next(60, 900);
            w.SetSolidBox(new(x, 9, z), new(x, y - 1, z), stone);
            if (random.Next(4) == 0) w.SetSolid(new(x, y, z), stone, CellShape.Slab);
            if (random.Next(5) == 0) w.SetFace(new(x, y, z), (Axis)random.Next(3), brick);
            for (; depth > 0; y++, depth -= 255) w.SetFill(new(x, y, z), snow, (byte)Math.Min(255, depth));
        }

        using var tracker = new MeshTracker(w);
        tracker.Take();
        var cut = Cutaway.None;
        var structures = w.Chunks.Keys.ToDictionary(c => c, c => ChunkMesher.BuildStructure(w, c, cut));
        var fills = w.Chunks.Keys.ToDictionary(c => c, c => ChunkMesher.BuildFill(w, c, cut));
        int reported = 0, all = 0;
        for (int i = 0; i < 30; i++)
        {
            var next = random.Next(8) switch
            {
                0 => Cutaway.Around(w, InHouse, random.Next(2) == 0),
                1 => Cutaway.Around(w, InBlockHouse, random.Next(2) == 0),
                2 => Cutaway.None,
                3 or 4 when random.Next(2) == 0 && cut.Area != null => cut with { Y = random.Next(9, 21) },
                4 => cut with { WallY = random.Next(1, 20), Area = cut.Area ?? Footprint.Box(15, 15, 16, 16) },
                3 => new Cutaway(random.Next(1, 20)),
                _ => RandomBox(),
            };
            next = next with { Side = (ViewSide)random.Next(5) };
            tracker.Recut(cut, next);
            cut = next;
            var kinds = tracker.Take().ToDictionary(r => r.Chunk, r => r.Kind);
            foreach (var cc in w.Chunks.Keys)
            {
                var kind = kinds.GetValueOrDefault(cc);
                Check(structures, cc, ChunkMesher.BuildStructure(w, cc, cut), (kind & DirtyKind.Structure) != 0, $"cut {i}, {cut}: structure");
                Check(fills, cc, ChunkMesher.BuildFill(w, cc, cut), (kind & DirtyKind.Fill) != 0, $"cut {i}, {cut}: fill");
            }
            if (cut.Area != null) { all += w.Chunks.Count; reported += kinds.Count; }
        }
        Assert.True(reported < all);

        Cutaway RandomBox()
        {
            int x = random.Next(25, 40), z = random.Next(25, 40), y = random.Next(11, 21);
            return new Cutaway(y, random.Next(2) == 0 ? int.MaxValue : random.Next(9, y + 1), Footprint.Box(x, z, x + random.Next(5), z + random.Next(5)));
        }

        static void Check(Dictionary<Int3, MeshData> known, Int3 cc, MeshData now, bool reported, string what)
        {
            if (!reported) Assert.True(Same(known[cc], now), $"{what} of chunk {cc} changed but was not reported");
            known[cc] = now;
        }
    }

    [Fact]
    public void EnteringAHouseRebuildsOnlyTheChunksItReaches()
    {
        var w = Village(150);
        using var tracker = new MeshTracker(w);
        tracker.Take();
        var cut = Cutaway.Around(w, InBlockHouse); // columns 30–38, 12–19
        Assert.True(tracker.Recut(Cutaway.None, cut));
        Assert.Equal(new Int3[] { new(1, 0, 0), new(1, 0, 1), new(2, 0, 0), new(2, 0, 1) }, tracker.Take().Select(t => t.Chunk).OrderBy(c => (c.X, c.Z)));
        Assert.False(tracker.Recut(cut, Cutaway.Around(w, InBlockHouse)));
        Assert.Empty(tracker.Take());

        // Raising the walls does nothing where all are made of blocks, and leaves the snow alone where they are thin.
        Assert.False(tracker.Recut(cut, Cutaway.Around(w, InBlockHouse, lowWalls: false)));
        Assert.Empty(tracker.Take());
        Assert.True(tracker.Recut(Cutaway.Around(w, InHouse), Cutaway.Around(w, InHouse, lowWalls: false)));
        var raised = tracker.Take();
        Assert.NotEmpty(raised);
        Assert.All(raised, t => Assert.Equal(DirtyKind.Structure, t.Kind));
    }
}
