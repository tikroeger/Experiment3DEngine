using Sim;

namespace Sim.Tests;

public class WorldTests
{
    private static World NewWorld() => new(MaterialTable.CreateDefault());

    [Fact]
    public void CellsRoundTripAcrossChunksAndNegativeCoordinates()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        var cells = new[] { new Int3(0, 0, 0), new Int3(15, 15, 15), new Int3(16, 0, 0), new Int3(-1, -1, -1), new Int3(-17, 40, 100) };
        foreach (var c in cells) w.SetSolid(c, stone);
        foreach (var c in cells) Assert.Equal(stone, w.GetSolid(c));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(1, 0, 0)));
        Assert.Equal(new Int3(-1, -1, -1), World.ChunkOf(new Int3(-1, -1, -1)));
        Assert.Equal(new Int3(-2, 2, 6), World.ChunkOf(new Int3(-17, 40, 100)));
    }

    [Fact]
    public void FullSolidDisplacesFillButSlabKeepsIt()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        var p = new Int3(3, 3, 3);

        w.SetFill(p, snow, 100);
        w.SetSolid(p, stone, CellShape.Slab);
        Assert.Equal((snow, (byte)100), w.GetFill(p));

        w.SetSolid(p, stone);
        Assert.Equal((MaterialTable.Air, (byte)0), w.GetFill(p));

        w.SetFill(p, snow, 50); // ignored: cell is a full solid
        Assert.Equal((byte)0, w.GetFill(p).Amt);
    }

    [Fact]
    public void EditOnChunkBorderDirtiesExistingNeighbour()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new Int3(20, 0, 0), stone); // creates chunk (1,0,0)
        w.TakeDirty();

        w.SetSolid(new Int3(15, 0, 5), stone); // border of chunk (0,0,0), next to (1,0,0)
        var dirty = w.TakeDirty();
        Assert.Contains(new Int3(0, 0, 0), dirty);
        Assert.Contains(new Int3(1, 0, 0), dirty);
        Assert.Equal(2, dirty.Count);
        Assert.Empty(w.TakeDirty());
    }

    [Fact]
    public void RaycastHitsFirstCellAndReportsEntryFace()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), stone);
        w.SetFill(new(4, 1, 4), snow, 10);

        var down = GridRaycast.Cast(w, 2.5, 10, 2.5, 0, -1, 0, 100);
        Assert.Equal(new Int3(2, 0, 2), down!.Value.Cell);
        Assert.Equal(Int3.Up, down.Value.Normal);
        Assert.Equal(new Int3(2, 1, 2), down.Value.OpenCell);
        Assert.Equal(9.0, down.Value.Distance, 6);

        var ontoSnow = GridRaycast.Cast(w, 4.5, 10, 4.5, 0, -1, 0, 100);
        Assert.Equal(new Int3(4, 1, 4), ontoSnow!.Value.Cell);

        var sideways = GridRaycast.Cast(w, -5, 0.5, 3.5, 1, 0, 0, 100);
        Assert.Equal(new Int3(0, 0, 3), sideways!.Value.Cell);
        Assert.Equal(new Int3(-1, 0, 0), sideways.Value.Normal);

        Assert.Null(GridRaycast.Cast(w, 2.5, 10, 2.5, 0, 1, 0, 100));
        Assert.Null(GridRaycast.Cast(w, 2.5, 10, 2.5, 0, -1, 0, 5));
    }

    [Fact]
    public void RaycastIgnoresCellsAboveTheCut()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new(0, 0, 0), stone);
        w.SetSolid(new(0, 5, 0), stone);

        Assert.Equal(new Int3(0, 5, 0), GridRaycast.Cast(w, 0.5, 10, 0.5, 0, -1, 0, 100)!.Value.Cell);
        Assert.Equal(new Int3(0, 0, 0), GridRaycast.Cast(w, 0.5, 10, 0.5, 0, -1, 0, 100, cutY: 5)!.Value.Cell);
    }

    [Fact]
    public void MesherCullsHiddenFaces()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");

        // Six sides, and a rounded edge along each side of the top.
        w.SetSolid(new(1, 1, 1), stone);
        Assert.Equal(2 * (6 + 4), ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        w.SetSolid(new(2, 1, 1), stone);
        Assert.Equal(2 * (10 + 6), ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        // A slab does not hide its neighbour's side, and always shows its own top. It has
        // square edges, so the two rounded edges running into it are closed by a triangle each.
        w.SetSolid(new(2, 1, 1), stone, CellShape.Slab);
        Assert.Equal(2 * (6 + 5 + 3) + 2, ChunkMesher.Build(w, Int3.Zero).TriangleCount);
    }

    [Fact]
    public void MesherCutawayRemovesUpperCellsAndCapsTheCut()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(1, 0, 1), new(1, 3, 1), stone); // a 4-high pillar

        Assert.Equal(2 * (4 * 4 + 2 + 4), ChunkMesher.Build(w, Int3.Zero).TriangleCount);
        Assert.Equal(2 * (2 * 4 + 2), ChunkMesher.Build(w, Int3.Zero, cutY: 2).TriangleCount);
        Assert.Equal(0, ChunkMesher.Build(w, Int3.Zero, cutY: 0).TriangleCount);
    }

    [Fact]
    public void MesherFillIsBlendedIntoTheGround()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(4, 0, 4), stone);
        w.SetFill(new(2, 1, 2), snow, 51); // a fifth of a cell

        var mesh = ChunkMesher.Build(w, Int3.Zero);
        // A lone patch (true height 1.2) is pulled down towards the ground at y = 1 on all sides
        // and dips below it within the surrounding cells. There are no vertical sides.
        float max = 0, reach = 0;
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float x = mesh.Positions[i], y = mesh.Positions[i + 1], z = mesh.Positions[i + 2];
            bool onSlope = mesh.Normals[i + 1] is > 0.5f and < 1f;
            if (!onSlope) continue;
            max = MathF.Max(max, y);
            if (y > 1.001f) reach = MathF.Max(reach, MathF.Max(MathF.Abs(x - 2.5f), MathF.Abs(z - 2.5f)));
        }
        Assert.InRange(max, 1.08f, 1.2f);
        Assert.InRange(reach, 0.6f, 1.5f);
    }

    /// <summary>Ground with a wall and a fence, uneven snow, a dug trench and a roof, across four chunks.</summary>
    private static World SnowyWorld()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(31, 0, 31), stone);
        for (int z = 0; z < 32; z++)
        for (int x = 0; x < 32; x++)
        {
            bool indoors = x is >= 12 and <= 19 && z is >= 14 and <= 19;
            bool trench = z == 9 || x == z + 3;
            int amount = indoors ? 0 : trench ? 40 : 330 + (int)(60 * Math.Sin(x * 0.8) * Math.Cos(z * 0.6));
            for (int y = 1; amount > 0; y++, amount -= 255) w.SetFill(new(x, y, z), snow, (byte)Math.Min(255, amount));
        }
        for (int y = 1; y <= 3; y++)
        {
            for (int x = 12; x <= 19; x++)
            {
                // A window at y = 2 in the front wall.
                if (x != 15 || y != 2) w.SetFace(new(x, y, 14), Axis.Z, brick);
                w.SetFace(new(x, y, 20), Axis.Z, brick);
            }
            for (int z = 14; z <= 19; z++)
            {
                w.SetFace(new(12, y, z), Axis.X, brick);
                w.SetFace(new(20, y, z), Axis.X, brick);
            }
        }
        return w;
    }

    [Fact]
    public void StructureAndFillMeshesAddUpToTheWholeChunk()
    {
        var w = SnowyWorld();
        var cut = new WallCut(1, 12, 14, 20, 20);
        foreach (var cc in w.Chunks.Keys)
        foreach (int cutY in new[] { 2, int.MaxValue })
        {
            var whole = ChunkMesher.Build(w, cc, cutY, cut);
            var structure = ChunkMesher.BuildStructure(w, cc, cutY, cut);
            var fill = ChunkMesher.BuildFill(w, cc, cutY);
            Assert.Equal(whole.Positions, structure.Positions.Concat(fill.Positions));
            Assert.Equal(whole.TriangleCount, structure.TriangleCount + fill.TriangleCount);
        }

        // Structure does not depend on fill, so a viewer may skip it when only snow changed.
        var before = ChunkMesher.BuildStructure(w, Int3.Zero).Positions;
        w.SetFill(new(5, 2, 5), 0, 0);
        Assert.Equal(before, ChunkMesher.BuildStructure(w, Int3.Zero).Positions);
    }

    [Fact]
    public void FillChangesAffectOnlyMeshesWithinReach()
    {
        // The viewer rebuilds only the chunks within the mesher's reach of a changed cell.
        var w = SnowyWorld();
        ushort snow = w.Materials.Id("snow");
        foreach (int x in new[] { 16 + ChunkMesher.ReachSide, 16 + ChunkMesher.ReachSide - 1 })
        {
            var before = ChunkMesher.BuildFill(w, Int3.Zero);
            w.SetFill(new(x, 3, 4), snow, 200);
            var after = ChunkMesher.BuildFill(w, Int3.Zero);
            bool same = before.Positions.SequenceEqual(after.Positions) && before.Colors.SequenceEqual(after.Colors);
            Assert.Equal(x - 15 > ChunkMesher.ReachSide, same);
        }
    }

    [Fact]
    public void FillSurfaceHasNoCracks()
    {
        // Every edge of the surface is shared by two triangles, except along the border of
        // the world and where the surface ends at or below the ground.
        var w = SnowyWorld();
        var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
        var vertical = new Dictionary<(int, int, int), int>();
        for (int cz = 0; cz < 2; cz++)
        for (int cx = 0; cx < 2; cx++)
        {
            var mesh = ChunkMesher.BuildFill(w, new Int3(cx, 0, cz));
            for (int t = 0; t < mesh.Indices.Count; t += 3)
            {
                var a = Key(mesh, mesh.Indices[t]);
                var b = Key(mesh, mesh.Indices[t + 1]);
                var c = Key(mesh, mesh.Indices[t + 2]);
                if (a == b || b == c || c == a) continue;
                foreach (var (from, to) in new[] { (a, b), (b, c), (c, a) })
                {
                    if (from.Item1 == to.Item1 && from.Item3 == to.Item3)
                    {
                        // Cut faces meeting in a vertical line may divide it differently: count by the millimetre.
                        int sign = Math.Sign(to.Item2 - from.Item2);
                        for (int y = Math.Min(from.Item2, to.Item2); y < Math.Max(from.Item2, to.Item2); y++)
                        {
                            var at = (from.Item1, y, from.Item3);
                            vertical[at] = vertical.GetValueOrDefault(at) + sign;
                        }
                        continue;
                    }
                    edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
                    edges[(to, from)] = edges.GetValueOrDefault((to, from)) - 1;
                }
            }
        }
        var open = edges.Where(e => e.Value > 0).Select(e => e.Key)
            .Where(e => !AtRest(e.Item1) || !AtRest(e.Item2)).ToList();
        Assert.True(open.Count == 0, $"{open.Count} open edges, e.g. {string.Join(" ", open.Take(4))}");
        var gaps = vertical.Where(e => e.Value != 0 && !AtRest(e.Key)).Select(e => e.Key).ToList();
        Assert.True(gaps.Count == 0, $"{gaps.Count} mm of open vertical edges, e.g. {string.Join(" ", gaps.Take(4))}");

        static (int, int, int) Key(MeshData m, int v) =>
            ((int)MathF.Round(m.Positions[v * 3] * 1000), (int)MathF.Round(m.Positions[v * 3 + 1] * 1000), (int)MathF.Round(m.Positions[v * 3 + 2] * 1000));
        static bool AtRest((int X, int Y, int Z) p) => p.Y <= 1001 || p.X is <= 0 or >= 32000 || p.Z is <= 0 or >= 32000;
    }

    [Fact]
    public void FillSurfaceIsSeamlessAcrossChunks()
    {
        var w = SnowyWorld();
        // Upward-facing vertices on the border x = 16, by position: one normal each side.
        Dictionary<(float, float), List<float>> Border(int cx)
        {
            var mesh = ChunkMesher.BuildFill(w, new Int3(cx, 0, 0));
            var result = new Dictionary<(float, float), List<float>>();
            for (int i = 0; i < mesh.Positions.Count; i += 3)
            {
                // Away from the trench and the house the snow is one smooth slope.
                if (mesh.Positions[i] != 16f || mesh.Positions[i + 2] is < 1f or > 7f) continue;
                result[(mesh.Positions[i + 1], mesh.Positions[i + 2])] = new() { mesh.Normals[i], mesh.Normals[i + 1], mesh.Normals[i + 2] };
            }
            return result;
        }
        var left = Border(0);
        var right = Border(1);
        Assert.NotEmpty(left);
        Assert.Equal(left.Count, right.Count);
        foreach (var (at, normal) in left)
            for (int k = 0; k < 3; k++) Assert.Equal(normal[k], right[at][k], 3);
    }

    [Fact]
    public void SnowAgainstAWallKeepsItsHeight()
    {
        // The floor indoors is far lower; neither the wall nor the window may drag the snow down to it.
        var w = SnowyWorld();
        var mesh = ChunkMesher.BuildFill(w, new Int3(0, 0, 0));
        int seen = 0;
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float x = mesh.Positions[i], y = mesh.Positions[i + 1], z = mesh.Positions[i + 2];
            if (mesh.Normals[i + 1] < 0.9f || z is < 13.2f or > 14f || x is < 13f or > 16f) continue;
            seen++;
            Assert.InRange(y, 1.9f, 2.7f);
        }
        Assert.True(seen > 20);
    }

    [Fact]
    public void MesherLevelFillStaysFlat()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water");
        // A walled basin, two by two, filled to the same level.
        w.SetSolidBox(new(0, 0, 0), new(3, 1, 3), stone);
        w.SetSolidBox(new(1, 1, 1), new(2, 1, 2), 0);
        for (int z = 1; z <= 2; z++)
        for (int x = 1; x <= 2; x++)
            w.SetFill(new(x, 1, z), water, 128);

        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        float level = 1 + 128 / 255f;
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float y = mesh.Positions[i + 1];
            bool inBasin = mesh.Positions[i] is > 0.99f and < 3.01f && mesh.Positions[i + 2] is > 0.99f and < 3.01f;
            if (inBasin && y > 1.001f && y < 1.999f) Assert.Equal(level, y, 3);
        }
    }

    [Fact]
    public void HalfMetreStepsAreDrawnAsAStaircase()
    {
        var w = DemoWorld.Create();
        const int z = DemoWorld.HouseZ1, x0 = 11, steps = 6;

        // All six cells rise towards +x and nothing else in the house counts as stairs.
        int found = 0;
        for (int y = 1; y < DemoWorld.RoofY; y++)
        for (int cz = DemoWorld.HouseZ0; cz <= DemoWorld.HouseZ1; cz++)
        for (int x = DemoWorld.HouseX0; x <= DemoWorld.HouseX1; x++)
        {
            int direction = ChunkMesher.StairDirection(w, new(x, y, cz));
            if (direction < 0) continue;
            found++;
            Assert.Equal(0, direction);
            Assert.Equal(z, cz);
        }
        Assert.Equal(steps, found);

        // The surface runs evenly from the lower floor to the upper one.
        for (float along = 0.05f; along < steps; along += 0.1f)
        {
            float x = x0 + along;
            // Where a character is between cell centres: half a metre up per cell.
            double feet = Math.Clamp(1 + 0.5 * (along + 0.5), 1, DemoWorld.UpperY);
            Assert.Equal(1 + along / 2, ChunkMesher.StairSurface(w, x, feet, z + 0.5)!.Value, 3);
        }
        // Flat next to the stairs, and left alone further away.
        Assert.Equal(1f, ChunkMesher.StairSurface(w, x0 - 0.3, 1.1, z + 0.5));
        Assert.Equal((float)DemoWorld.UpperY, ChunkMesher.StairSurface(w, x0 + steps + 0.3, DemoWorld.UpperY, z + 0.5));
        Assert.Null(ChunkMesher.StairSurface(w, 14.5, 1, DemoWorld.HouseZ0 + 0.5));
    }

    [Fact]
    public void RoundedEdgesOfPitsAndMoundsLeaveNoHoles()
    {
        // An L-shaped pit and an L-shaped mound have both kinds of corner. Seen from above,
        // the surface must cover every point exactly once: count the area of upward faces.
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(11, 1, 11), stone);
        foreach (var (x, z) in new[] { (2, 2), (3, 2), (3, 3) }) w.SetSolid(new(x, 1, z), 0);
        foreach (var (x, z) in new[] { (7, 7), (8, 7), (8, 8) }) w.SetSolid(new(x, 2, z), stone);

        var mesh = ChunkMesher.BuildStructure(w, Int3.Zero);
        double area = 0;
        for (int t = 0; t < mesh.Indices.Count; t += 3)
        {
            // Front faces are clockwise, so the y of (c - a) × (b - a) points out of the surface.
            var (ax, az) = At(mesh.Indices[t]);
            var (bx, bz) = At(mesh.Indices[t + 1]);
            var (cx, cz) = At(mesh.Indices[t + 2]);
            double up = ((cz - az) * (bx - ax) - (cx - ax) * (bz - az)) / 2;
            if (up > 0) area += up;
        }
        Assert.Equal(12 * 12, area, 3);

        (double, double) At(int v) => (mesh.Positions[v * 3], mesh.Positions[v * 3 + 2]);
    }

    [Fact]
    public void ALonePlatformIsNotAStaircase()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(8, 0, 8), stone);
        for (int z = 3; z <= 5; z++)
        for (int x = 3; x <= 5; x++)
            w.SetSolid(new(x, 1, z), stone, CellShape.Slab);
        for (int z = 0; z <= 8; z++)
        for (int x = 0; x <= 8; x++)
        for (int y = 0; y <= 1; y++)
            Assert.Equal(-1, ChunkMesher.StairDirection(w, new(x, y, z)));
    }

    [Fact]
    public void WaterStaysLevelBetweenSnowyBanks()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(7, 1, 7), stone);
        for (int z = 0; z <= 7; z++)
        for (int x = 0; x <= 7; x++)
        {
            bool pond = x is >= 2 and <= 5 && z is >= 2 and <= 5;
            if (!pond) { w.SetFill(new(x, 2, z), snow, 60); continue; }
            w.SetSolid(new(x, 1, z), 0);
            w.SetFill(new(x, 1, z), water, 200);
        }

        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        int seen = 0;
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            // Upward faces over the pond, away from its rim.
            if (mesh.Normals[i + 1] < 0.9f || mesh.Positions[i] is <= 2f or >= 6f || mesh.Positions[i + 2] is <= 2f or >= 6f) continue;
            if (mesh.Positions[i + 1] > 2f) continue; // snow leaning over the pond's corners
            seen++;
            Assert.Equal(1 + 200 / 255f, mesh.Positions[i + 1], 3);
        }
        Assert.True(seen > 50);
    }

    [Fact]
    public void MesherBuildsWallSegmentsAndCornerPosts()
    {
        var w = NewWorld();
        ushort brick = w.Materials.Id("brick");

        // One free-standing wall face: a segment (2 sides + top) and two end posts (3 sides + top each).
        w.SetFace(new(2, 0, 2), Axis.X, brick);
        Assert.Equal(2 * (3 + 4 + 4), ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        // An L-corner shares the post at the corner.
        w.SetFace(new(2, 0, 2), Axis.Z, brick);
        Assert.Equal(2 * (3 + 3 + 4 + 4 + 3), ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        // All wall geometry stays within the wall thickness of the grid lines.
        var mesh = ChunkMesher.Build(w, Int3.Zero);
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float x = mesh.Positions[i], z = mesh.Positions[i + 2];
            Assert.True(MathF.Abs(x - 2) <= ChunkMesher.WallHalf + 1e-4f || MathF.Abs(z - 2) <= ChunkMesher.WallHalf + 1e-4f);
        }
    }

    [Fact]
    public void RaycastStopsAtThinWallsFromBothSides()
    {
        var w = NewWorld();
        w.SetFace(new(5, 1, 0), Axis.X, w.Materials.Id("brick"));

        var fromWest = GridRaycast.Cast(w, 2.5, 1.5, 0.5, 1, 0, 0, 100)!.Value;
        Assert.True(fromWest.IsFace);
        Assert.Equal(new Int3(4, 1, 0), fromWest.OpenCell);
        Assert.Equal(new Int3(5, 1, 0), fromWest.FaceCell);
        Assert.Equal(Axis.X, fromWest.FaceAxis);
        Assert.Equal(2.5, fromWest.Distance, 6);

        var fromEast = GridRaycast.Cast(w, 7.5, 1.5, 0.5, -1, 0, 0, 100)!.Value;
        Assert.Equal(new Int3(5, 1, 0), fromEast.OpenCell);
        Assert.Equal(new Int3(5, 1, 0), fromEast.FaceCell);

        Assert.Null(GridRaycast.Cast(w, 2.5, 2.5, 0.5, 1, 0, 0, 100)); // passes above the wall
    }

    [Fact]
    public void SaveLoadRoundTripsTheDemoWorld()
    {
        var original = DemoWorld.Create();
        using var ms = new MemoryStream();
        WorldSerializer.Save(original, ms);

        var copy = NewWorld();
        copy.SetSolid(new Int3(500, 500, 500), copy.Materials.Id("stone")); // must disappear on load
        ms.Position = 0;
        WorldSerializer.LoadInto(copy, ms);

        Assert.Equal(original.Chunks.Count, copy.Chunks.Count);
        foreach (var (cc, chunk) in original.Chunks)
        {
            var other = copy.Chunks[cc];
            Assert.Equal(chunk.Solid, other.Solid);
            Assert.Equal(chunk.Shape, other.Shape);
            Assert.Equal(chunk.FillMat, other.FillMat);
            Assert.Equal(chunk.FillAmt, other.FillAmt);
            Assert.Equal(chunk.FaceX, other.FaceX);
            Assert.Equal(chunk.FaceY, other.FaceY);
            Assert.Equal(chunk.FaceZ, other.FaceZ);
        }
        Assert.Contains(World.ChunkOf(new Int3(500, 500, 500)), copy.TakeDirty());
    }

    [Fact]
    public void LoadRemapsMaterialsByName()
    {
        var a = NewWorld();
        a.SetSolid(Int3.Zero, a.Materials.Id("brick"));
        a.SetFill(Int3.Up, a.Materials.Id("water"), 77);
        using var ms = new MemoryStream();
        WorldSerializer.Save(a, ms);

        var table = new MaterialTable();
        table.Add(new("water", MaterialKind.Liquid, 0, 0, 1));
        table.Add(new("extra", MaterialKind.Solid, 1, 1, 1));
        table.Add(new("brick", MaterialKind.Solid, 1, 0, 0));
        foreach (var name in new[] { "stone", "grass", "wood", "roof", "snow", "sand" })
            table.Add(new(name, MaterialKind.Solid, 0, 0, 0));
        var b = new World(table);
        ms.Position = 0;
        WorldSerializer.LoadInto(b, ms);

        Assert.Equal(table.Id("brick"), b.GetSolid(Int3.Zero));
        Assert.Equal((table.Id("water"), (byte)77), b.GetFill(Int3.Up));
    }

    [Fact]
    public void LoadOfCorruptFileLeavesWorldUntouched()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(Int3.Zero, stone);
        using var ms = new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.ThrowsAny<Exception>(() => WorldSerializer.LoadInto(w, ms));
        Assert.Equal(stone, w.GetSolid(Int3.Zero));
    }

    [Fact]
    public void WallCutCoversOnlyTheBuildingTheCellIsIn()
    {
        var w = DemoWorld.Create();
        Assert.Equal(WallCut.None, WallCut.Around(w, DemoWorld.PartyStart[0])); // outdoors

        var inside = new Int3(12, 1, 12);
        var cut = WallCut.Around(w, inside);
        Assert.Equal(DemoWorld.UpperY, WallCut.CeilingAbove(w, inside));
        Assert.True(cut.IsLow(new Int3(DemoWorld.HouseX0, 1, 12)));          // west wall, own storey
        Assert.True(cut.IsLow(new Int3(DemoWorld.HouseX1 + 1, 1, 12)));      // east wall
        Assert.True(cut.IsHidden(new Int3(DemoWorld.HouseX0, 2, 12)));       // the wall above it
        Assert.False(cut.Affects(new Int3(DemoWorld.HouseX0 - 4, 1, 12)));   // something out in the yard
        Assert.False(cut.Affects(new Int3(DemoWorld.HouseX0, 0, 12)));       // below the storey

        // Lowered walls make the mesh smaller, and a ray passes where they were.
        int full = 0, lowered = 0;
        foreach (var cc in w.Chunks.Keys)
        {
            full += ChunkMesher.Build(w, cc, DemoWorld.UpperY).TriangleCount;
            lowered += ChunkMesher.Build(w, cc, DemoWorld.UpperY, cut).TriangleCount;
        }
        Assert.True(lowered < full);
        Assert.True(GridRaycast.Cast(w, 5.5, 1.5, 10.5, 1, 0, 0, 100, DemoWorld.UpperY)!.Value.IsFace);
        var through = GridRaycast.Cast(w, 5.5, 1.5, 10.5, 1, 0, 0, 100, DemoWorld.UpperY, cut);
        Assert.True(through == null || through.Value.Distance > 6);
    }

    [Fact]
    public void DirtyKindsTellFillChangesFromStructureChanges()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolid(new Int3(5, 0, 5), stone);
        w.SetSolid(new Int3(40, 0, 5), stone);
        w.TakeDirty();

        w.SetFill(new Int3(5, 1, 5), snow, 100);
        var kinds = w.TakeDirtyKinds();
        Assert.Equal((new Int3(0, 0, 0), DirtyKind.Fill), Assert.Single(kinds));
        Assert.Empty(w.TakeDirtyKinds());

        // Structure and fill changes in one chunk add up; another chunk keeps its own kind.
        w.SetFill(new Int3(5, 1, 5), snow, 120);
        w.SetFace(new Int3(5, 1, 5), Axis.X, stone);
        w.SetFill(new Int3(40, 1, 5), snow, 50);
        var byChunk = w.TakeDirtyKinds().ToDictionary(k => k.Chunk, k => k.Kind);
        Assert.Equal(DirtyKind.All, byChunk[new Int3(0, 0, 0)]);
        Assert.Equal(DirtyKind.Fill, byChunk[new Int3(2, 0, 0)]);

        // A fill change on a chunk border marks the neighbour as fill-only too.
        w.SetFill(new Int3(32, 1, 5), snow, 50);
        byChunk = w.TakeDirtyKinds().ToDictionary(k => k.Chunk, k => k.Kind);
        Assert.Equal(DirtyKind.Fill, byChunk[new Int3(2, 0, 0)]);
    }
}
