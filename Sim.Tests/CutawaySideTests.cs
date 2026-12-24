using Sim;

namespace Sim.Tests;

/// <summary>Which walls of an opened building are lowered depends on where the viewer stands: see <see cref="ViewSide"/>.</summary>
public class CutawaySideTests
{
    private const int Roof = 4, Size = 40;
    private static readonly ViewSide[] Sides = { ViewSide.LowXLowZ, ViewSide.HighXLowZ, ViewSide.LowXHighZ, ViewSide.HighXHighZ };

    /// <summary>
    /// A house with thin walls three metres high on all outer faces of the plan, two rows of parapet above the roof, and
    /// inner walls where asked for. Snow lies outside.
    /// </summary>
    private static World House(Func<int, int, bool> plan, params (Int3 Cell, Axis Axis)[] inner)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        for (int z = 1; z < Size - 1; z++)
        for (int x = 1; x < Size - 1; x++)
        {
            bool here = plan(x, z);
            if (here) w.SetFace(new(x, Roof, z), Axis.Y, wood);
            else w.SetFill(new(x, 1, z), snow, 200);
            for (int y = 1; y <= Roof + 1; y++)
            {
                if (here != plan(x - 1, z)) w.SetFace(new(x, y, z), Axis.X, brick);
                if (here != plan(x, z - 1)) w.SetFace(new(x, y, z), Axis.Z, brick);
            }
        }
        foreach (var (cell, axis) in inner)
            for (int y = 1; y < Roof; y++) w.SetFace(cell with { Y = y }, axis, wood);
        return w;
    }

    private static bool Box(int x, int z) => x is >= 14 and <= 21 && z is >= 14 and <= 19;
    private static bool L(int x, int z) => x is >= 12 and <= 21 && z is >= 12 and <= 21 && !(x >= 17 && z >= 17);

    private static IEnumerable<(Int3 Cell, Axis Axis)> Walls(World w)
    {
        for (int y = 1; y <= Roof + 1; y++)
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
            foreach (var axis in new[] { Axis.X, Axis.Z })
                if (w.GetFace(new(x, y, z), axis) != 0) yield return (new(x, y, z), axis);
    }

    /// <summary>The lines on which walls stand at full height, such as "x14": those on the low face of the cells with x = 14.</summary>
    private static string Standing(World w, Cutaway cut)
    {
        var lines = new SortedSet<string>();
        foreach (var group in Walls(w).Where(i => i.Cell.Y < Roof).GroupBy(i => (i.Axis, At: i.Axis == Axis.X ? i.Cell.X : i.Cell.Z)))
        {
            var open = group.Select(i => cut.IsWallOpen(i.Cell, i.Axis)).Distinct().ToList();
            Assert.True(open.Count == 1, $"{group.Key} is partly lowered from {cut.Side}");
            if (!open[0]) lines.Add($"{(group.Key.Axis == Axis.X ? "x" : "z")}{group.Key.At}");
        }
        return string.Join(" ", lines);
    }

    [Theory]
    [InlineData(ViewSide.Any, "")]
    [InlineData(ViewSide.LowXLowZ, "x22 z20")]
    [InlineData(ViewSide.HighXLowZ, "x14 z20")]
    [InlineData(ViewSide.LowXHighZ, "x22 z14")]
    [InlineData(ViewSide.HighXHighZ, "x14 z14")]
    public void OnlyTheOuterWallsAtTheBackStand(ViewSide side, string expected)
    {
        var w = House(Box, (new(18, 1, 14), Axis.X), (new(18, 1, 15), Axis.X), (new(14, 1, 17), Axis.Z), (new(15, 1, 17), Axis.Z));
        var cut = Cutaway.Around(w, new(16, 1, 15)) with { Side = side };
        // The inner walls on x = 18 and z = 17 have a room behind them from every side.
        Assert.Equal(expected, Standing(w, cut));

        foreach (var (cell, axis) in Walls(w))
        {
            // Above the storey everything is gone, over a standing wall too.
            if (cell.Y >= Roof) Assert.True(cut.IsWallHidden(cell, axis) && cut.IsWallOpen(cell, axis));
            else
            {
                bool open = cut.IsWallOpen(cell, axis);
                Assert.Equal(open && cell.Y == 1, cut.IsWallLow(cell, axis));
                Assert.Equal(open && cell.Y > 1, cut.IsWallHidden(cell, axis));
            }
        }
        // With all walls up the side makes no difference.
        var full = cut with { WallY = int.MaxValue };
        Assert.Equal("x14 x18 x22 z14 z17 z20", Standing(w, full));
    }

    [Theory]
    [InlineData(ViewSide.LowXLowZ, "x17 x22 z17 z22")]
    [InlineData(ViewSide.HighXLowZ, "x12 z22")] // z17 would hide the other wing across the corner
    [InlineData(ViewSide.LowXHighZ, "x22 z12")] // and so would x17
    [InlineData(ViewSide.HighXHighZ, "x12 z12")]
    public void InTheCornerOfAnLWallsStandUnlessAWingIsBehindThem(ViewSide side, string expected)
    {
        var w = House(L);
        Assert.Equal(expected, Standing(w, Cutaway.Around(w, new(14, 1, 14)) with { Side = side }));
    }

    [Fact]
    public void WallsAroundACourtyardAreLowered()
    {
        // A yard of 4 by 4 under the open sky, with rooms all around it.
        var w = House((x, z) => x is >= 10 and <= 23 && z is >= 10 and <= 23 && !(x is >= 15 and <= 18 && z is >= 15 and <= 18));
        var cut = Cutaway.Around(w, new(12, 1, 12));
        Assert.False(cut.Covers(16, 16));
        Assert.Equal("x24 z24", Standing(w, cut with { Side = ViewSide.LowXLowZ }));
        Assert.Equal("x10 z10", Standing(w, cut with { Side = ViewSide.HighXHighZ }));
    }

    [Fact]
    public void AnotherWingFartherAwayThanAWallCanHideDoesNotCount()
    {
        // Two wings side by side, joined at the far end: the gap is wider than a wall of three metres hides, then narrower.
        foreach (int gap in new[] { 8, 3 })
        {
            var w = House((x, z) => z is >= 10 and <= 20 && x is >= 5 and <= 8 || z is >= 10 and <= 20 && x > 8 + gap && x <= 12 + gap
                || z is 9 && x >= 5 && x <= 12 + gap);
            var cut = Cutaway.Around(w, new(6, 1, 15)) with { Side = ViewSide.LowXLowZ };
            Assert.Equal(gap == 8, !cut.IsWallOpen(new(9, 2, 15), Axis.X));
        }
    }

    [Fact]
    public void ABuildingOfBlocksLooksTheSameFromEverySide()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        w.SetSolidBox(new(3, 1, 3), new(12, Roof, 12), stone);
        w.SetSolidBox(new(4, 1, 4), new(11, Roof - 1, 11), 0);
        for (int z = 4; z <= 11; z++)
        for (int y = 1; y < Roof; y++) w.SetFace(new(8, y, z), Axis.X, wood); // a thin wall between two rooms
        var cut = Cutaway.Around(w, new(5, 1, 5));
        Assert.True(cut.IsWallLow(new(8, 1, 6), Axis.X));
        using var tracker = new MeshTracker(w);
        tracker.Take();
        foreach (var side in Sides) Assert.False(tracker.Recut(cut, cut with { Side = side }));
    }

    [Fact]
    public void TheSideChangesOnlyClearlyPastAnAxis()
    {
        static ViewSide Turn(ViewSide side, double degrees) =>
            side.Follow(7 * Math.Sin(degrees * Math.PI / 180), 7 * Math.Cos(degrees * Math.PI / 180));

        // Starting exactly on an axis gives one of the two sides, and it stays.
        foreach (double axis in new[] { 0.0, 90, 180, 270 })
        {
            var start = Turn(ViewSide.Any, axis);
            Assert.NotEqual(ViewSide.Any, start);
            Assert.Equal(start, Turn(start, axis));
        }
        // Swaying around an axis changes nothing, from either side.
        foreach (double from in new[] { 60.0, 120 })
        {
            var side = Turn(ViewSide.Any, from);
            foreach (double at in new[] { 90, 95, 85, 94, 86, 90 }) Assert.Equal(side, Turn(side, at));
        }
        // A whole turn changes it four times, either way round, and each time six degrees late.
        foreach (int direction in new[] { 1, -1 })
        {
            var side = Turn(ViewSide.Any, 45);
            var changes = new List<int>();
            for (int d = 1; d <= 360; d++)
            {
                var next = Turn(side, 45 + direction * d);
                if (next != side) changes.Add(d);
                side = next;
            }
            Assert.Equal(new[] { 51, 141, 231, 321 }, changes);
            Assert.Equal(ViewSide.HighXHighZ, side);
        }
        // From straight above there is no direction.
        Assert.Equal(ViewSide.LowXHighZ, ViewSide.LowXHighZ.Follow(0, 0));
        Assert.Equal(ViewSide.Any, ViewSide.Any.Follow(double.NaN, 0));
    }

    [Fact]
    public void WhatIsDrawnIsWhatIsClicked()
    {
        var w = House(L, (new(15, 1, 13), Axis.X), (new(13, 1, 18), Axis.Z));
        foreach (var side in Sides.Append(ViewSide.Any))
        {
            var cut = Cutaway.Around(w, new(14, 1, 14)) with { Side = side };
            var meshes = w.Chunks.Keys.Select(cc => ChunkMesher.BuildStructure(w, cc, cut)).ToList();
            foreach (var (cell, axis) in Walls(w))
            {
                // Through the middle of every piece of wall, above the snow and the height of a lowered one.
                (double x, double y, double z) = axis == Axis.X ? (cell.X + 0.0, cell.Y + 0.9, cell.Z + 0.5) : (cell.X + 0.5, cell.Y + 0.9, cell.Z + 0.0);
                var hit = axis == Axis.X
                    ? GridRaycast.Cast(w, x - 0.4, y, z, 1, 0, 0, 0.8, cut)
                    : GridRaycast.Cast(w, x, y, z - 0.4, 0, 0, 1, 0.8, cut);
                bool clicked = hit is { IsFace: true } h && h.FaceCell == cell && h.FaceAxis == axis;
                Assert.True(clicked == IsDrawn(meshes, axis, x, y, z), $"wall {cell} along {axis} from {side}: clicked {clicked}");
            }
        }

        // Is there a side of a wall within its thickness of this point?
        static bool IsDrawn(List<MeshData> meshes, Axis axis, double x, double y, double z)
        {
            foreach (var m in meshes)
                for (int t = 0; t < m.Indices.Count; t += 3)
                {
                    int a = m.Indices[t] * 3, b = m.Indices[t + 1] * 3, c = m.Indices[t + 2] * 3;
                    int across = axis == Axis.X ? 0 : 2, along = 2 - across;
                    if (Math.Abs(m.Normals[a + across]) < 0.9f || Math.Abs(m.Positions[a + across] - (across == 0 ? x : z)) > ChunkMesher.WallHalf + 1e-3) continue;
                    double u = along == 0 ? x : z;
                    double s1 = Turn(a, b), s2 = Turn(b, c), s3 = Turn(c, a);
                    if (s1 >= 0 && s2 >= 0 && s3 >= 0 || s1 <= 0 && s2 <= 0 && s3 <= 0) return true;

                    double Turn(int p, int q) =>
                        (m.Positions[q + along] - m.Positions[p + along]) * (y - m.Positions[p + 1]) - (m.Positions[q + 1] - m.Positions[p + 1]) * (u - m.Positions[p + along]);
                }
            return false;
        }
    }

    [Fact]
    public void WhereAStandingWallMeetsALowOneNothingIsOpen()
    {
        var w = House(L, (new(15, 1, 12), Axis.X), (new(12, 1, 18), Axis.Z)); // inner walls that run into the outer ones
        foreach (var side in Sides)
        {
            var cut = Cutaway.Around(w, new(14, 1, 14)) with { Side = side };
            var meshes = w.Chunks.Keys.Select(cc => ChunkMesher.Build(w, cc, cut)).ToList();
            foreach (var direction in new[] { (0.7f, -1f, 0.5f), (-0.6f, -1f, 0.8f), (-0.5f, -1f, -0.7f), (0.8f, -1f, -0.6f) })
            {
                var where = new List<string>();
                int holes = SurfaceChecks.HolesSeen(meshes, direction, (6, 6), (28, 28), 0.13f, where);
                Assert.True(holes == 0, $"{side} from {direction}: {holes}, e.g. {string.Join(" ", where.Take(6))}");
            }
        }
    }

    [Fact]
    public void TurningTheViewRebuildsEveryWallThatChangesAndNoSnow()
    {
        var w = House(L);
        using var tracker = new MeshTracker(w);
        tracker.Take();
        var cut = Cutaway.Around(w, new(14, 1, 14)) with { Side = ViewSide.LowXLowZ };
        var known = w.Chunks.Keys.ToDictionary(c => c, c => ChunkMesher.Build(w, c, cut));
        foreach (var side in new[] { ViewSide.HighXLowZ, ViewSide.HighXHighZ, ViewSide.LowXHighZ, ViewSide.LowXLowZ, ViewSide.HighXHighZ, ViewSide.Any })
        {
            Assert.True(tracker.Recut(cut, cut with { Side = side }));
            cut = cut with { Side = side };
            var reported = tracker.Take();
            Assert.All(reported, r => Assert.Equal(DirtyKind.Structure, r.Kind));
            Assert.True(reported.Count < w.Chunks.Count);
            foreach (var cc in w.Chunks.Keys)
            {
                var now = ChunkMesher.Build(w, cc, cut);
                if (!reported.Any(r => r.Chunk == cc))
                    Assert.True(now.Positions.SequenceEqual(known[cc].Positions) && now.Colors.SequenceEqual(known[cc].Colors), $"{cc} changed from {side} but was not reported");
                known[cc] = now;
            }
        }
        Assert.False(tracker.Recut(cut, cut));
    }

    [Fact]
    public void RaysPastStandingWallsAllocateNothing()
    {
        var w = House(L);
        var cut = Cutaway.Around(w, new(14, 1, 14)) with { Side = ViewSide.HighXHighZ };
        // Seen from high x and high z, low over the floor: the back wall is hit, not the snow behind it.
        Assert.Equal(new Int3(12, 2, 14), Shoot()!.Value.FaceCell);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Shoot();
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());

        RayHit? Shoot() => GridRaycast.Cast(w, 30, 14.3, 14.5, -1, -0.68, 0, 100, cut);
    }
}
