using Sim;

namespace Sim.Tests;

/// <summary>Snow on half steps, stairs and their edges: it covers them as one surface instead of leaving slits, flaps and hovering sheets.</summary>
public class FillOnStepsTests
{
    private const float Tolerance = 0.002f;

    private static World Ground(out ushort stone, out ushort snow)
    {
        var w = new World(MaterialTable.CreateDefault());
        stone = w.Materials.Id("stone");
        snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        return w;
    }

    private static byte OnSlab(float depth) => (byte)MathF.Round(depth * 2 * 255);
    private static byte OnBlock(float depth) => (byte)MathF.Round(depth * 255);

    private static IEnumerable<(float X, float Y, float Z)> Vertices(MeshData mesh)
    {
        for (int i = 0; i < mesh.Positions.Count; i += 3) yield return (mesh.Positions[i], mesh.Positions[i + 1], mesh.Positions[i + 2]);
    }

    /// <summary>A platform of half blocks from x = 8 on, snow of the given depth everywhere.</summary>
    private static World HalfStep(float depth, out ushort snow)
    {
        var w = Ground(out ushort stone, out snow);
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 16; x++)
        {
            if (x >= 8) w.SetSolid(new(x, 1, z), stone, CellShape.Slab);
            w.SetFill(new(x, 1, z), snow, x >= 8 ? OnSlab(depth) : OnBlock(depth));
        }
        return w;
    }

    [Theory]
    [InlineData(0.12f)]
    [InlineData(0.2f)]
    [InlineData(0.4f)]
    public void SnowOnBothSidesCoversAHalfStep(float depth)
    {
        var mesh = ChunkMesher.BuildFill(HalfStep(depth, out _), Int3.Zero);
        var edge = Vertices(mesh).Where(v => v.X == 8f && v.Z is > 3 and < 12).ToList();
        Assert.NotEmpty(edge);
        // The top of the step is at 1.5: from neither side does the surface end below it, which would show the stone.
        Assert.All(edge, v => Assert.True(v.Y >= 1.5f - Tolerance, $"{v}"));
    }

    [Fact]
    public void ThinSnowGrowsOverAHalfStepWithoutAJump()
    {
        float before = 1f;
        for (int amount = 1; amount <= 60; amount++)
        {
            var w = Ground(out ushort stone, out ushort snow);
            for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
            {
                if (x >= 8) w.SetSolid(new(x, 1, z), stone, CellShape.Slab);
                w.SetFill(new(x, 1, z), snow, (byte)amount);
            }
            float low = Vertices(ChunkMesher.BuildFill(w, Int3.Zero)).Where(v => v.X == 8f && v.Z == 8f).Min(v => v.Y);
            if (amount > 1) Assert.InRange(low - before, -Tolerance, 0.03f);
            before = low;
        }
    }

    [Fact]
    public void ClearedGroundAtTheEdgeOfAStepHasNoFlap()
    {
        var w = HalfStep(0.45f, out ushort snow);
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 8; x++) w.SetFill(new(x, 1, z), snow, OnBlock(0.1f)); // little below the step, much on it
        for (int x = 8; x < 16; x++) w.SetFill(new(x, 1, 7), snow, 0);
        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        // Where the cleared cell, the snow beside it and the snow below the step meet, all surfaces are at one height.
        foreach (float z in new[] { 7f, 8f })
        {
            var corner = Vertices(mesh).Where(v => v.X == 8f && v.Z == z).Select(v => v.Y).ToList();
            Assert.True(corner.Count > 2);
            Assert.True(corner.Max() - corner.Min() < 0.05f, $"{corner.Min()} to {corner.Max()} at z = {z}");
        }
    }

    /// <summary>Four half steps rising towards +x from x = 5, as wide as z = 4 to 10, up to a landing at y = 3.</summary>
    private static World Stairs(float depth, out ushort snow)
    {
        var w = Ground(out ushort stone, out snow);
        for (int z = 4; z <= 10; z++)
        for (int x = 5; x < 16; x++)
        {
            int half = Math.Min(x - 4, 4);
            for (int y = 1; y <= half / 2; y++) w.SetSolid(new(x, y, z), stone);
            if (half % 2 == 1) w.SetSolid(new(x, 1 + half / 2, z), stone, CellShape.Slab);
        }
        for (int z = 4; z <= 10; z++)
        for (int x = 0; x < 16; x++)
        {
            int half = Math.Clamp(x - 4, 0, 4);
            w.SetFill(new(x, 1 + half / 2, z), snow, half % 2 == 1 ? OnSlab(depth) : OnBlock(depth));
        }
        return w;
    }

    /// <summary>Height of the treads drawn at x on these stairs.</summary>
    private static float Tread(float x) => x < 5 ? 1f : x >= 9 ? 3f : 1f + 0.125f * (MathF.Floor((x - 5) * ChunkMesher.Treads) + 1);

    [Fact]
    public void TheFlightIsDrawnAsStairs()
    {
        var w = Stairs(0.2f, out _);
        Assert.Equal(0, ChunkMesher.StairDirection(w, new(5, 1, 7)));
        Assert.Equal(0, ChunkMesher.StairDirection(w, new(6, 1, 7)));
        Assert.Equal(0, ChunkMesher.StairDirection(w, new(8, 2, 7)));
    }

    [Fact]
    public void AFloorBesideAFlightThatRunsPastIsNoStep()
    {
        // The flight climbs along the wall under a floor and arrives at its height.
        var w = Stairs(0.2f, out _);
        ushort stone = w.GetSolid(new(8, 2, 4));
        w.SetSolidBox(new(0, 1, 0), new(15, 2, 3), stone);
        Assert.Equal(-1, ChunkMesher.StairDirection(w, new(7, 2, 3)));
        Assert.Equal(-1, ChunkMesher.StairDirection(w, new(8, 2, 3)));
        for (int x = 5; x <= 8; x++) Assert.Equal(0, ChunkMesher.StairDirection(w, new(x, x < 7 ? 1 : 2, 4)));
    }

    [Theory]
    [InlineData(0.06f)]
    [InlineData(0.2f)]
    [InlineData(0.45f)]
    public void SnowOnStairsFollowsTheTreads(float depth)
    {
        var mesh = ChunkMesher.BuildFill(Stairs(depth, out _), Int3.Zero);
        var middle = Vertices(mesh).Where(v => v.Z == 7.5f && v.X is >= 5 and <= 9).ToList();
        Assert.True(middle.Count >= 17);
        foreach (var (x, y, z) in middle)
        {
            // The treads on either side of the point: the higher one is covered, the lower one not far below.
            float above = Tread(x), below = Tread(x - 0.01f);
            Assert.True(y >= above - 0.01f, $"stone shows at {x}: snow {y}, tread {above}");
            Assert.True(y <= below + depth + 0.22f, $"snow hovers at {x}: snow {y}, tread {below}");
        }
    }

    [Fact]
    public void AtTheSideOfStairsSnowEndsOnTheSlope()
    {
        var mesh = ChunkMesher.BuildFill(Stairs(0.3f, out _), Int3.Zero);
        var side = Vertices(mesh).Where(v => v.Z is > 3.9f and < 3.999f && v.X is >= 5 and <= 9).ToList(); // the face on the side, just outside the stone
        Assert.NotEmpty(side);
        Assert.All(side, v => Assert.InRange(v.Y, 1f + 0.5f * (v.X - 5) - 0.01f, 1f + 0.5f * (v.X - 5) + 0.6f));
    }

    [Fact]
    public void ClearedStepsMeetTheSnowBesideThem()
    {
        var w = Stairs(0.08f, out ushort snow);
        for (int x = 5; x <= 8; x++) w.SetFill(new(x, 1 + (x - 4) / 2, 7), snow, 0);
        // Between a cleared step and the snow next to it there is one line, not two with a gap between them.
        foreach (var points in Vertices(ChunkMesher.BuildFill(w, Int3.Zero)).Where(v => v.Z == 7f && v.X is > 5 and < 9).GroupBy(v => v.X))
            Assert.True(points.Max(v => v.Y) - points.Min(v => v.Y) < 0.05f, $"{points.Min(v => v.Y)} to {points.Max(v => v.Y)} at x = {points.Key}");
    }

    /// <summary>The slope the treads of these stairs stand on: whatever fill is drawn below it is out of sight.</summary>
    private static float Slope(float x) => 1f + 0.5f * Math.Clamp(x - 5, 0f, 4f);

    [Theory]
    [InlineData(0.15f)]
    [InlineData(0.3f)]
    [InlineData(0.45f)]
    public void APathShovelledOverStairsShowsWholeTreads(float depth)
    {
        var w = Stairs(depth, out ushort snow);
        for (int x = 0; x < 16; x++) w.SetFill(new(x, 1 + Math.Clamp(x - 4, 0, 4) / 2, 7), snow, 0);
        var path = Vertices(ChunkMesher.BuildFill(w, Int3.Zero)).Where(v => v.X is >= 5 and <= 9 && v.Z is >= 7 and <= 8).ToList();
        var middle = path.Where(v => v.Z is >= 7.25f and <= 7.75f).ToList();
        Assert.True(middle.Count >= 3 * 17);
        Assert.All(middle, v => Assert.True(v.Y <= Slope(v.X), $"snow on the treads at {v}"));
        // The banks still start at the border of the cell as one surface with the snow beside it.
        Assert.All(path.Where(v => v.Z is 7f or 8f), v => Assert.InRange(v.Y, Slope(v.X) + 0.3f * depth, Slope(v.X) + depth + 0.05f));
    }

    [Fact]
    public void ASingleShovelledStepShowsItsTreads()
    {
        var w = Stairs(0.3f, out ushort snow);
        w.SetFill(new(6, 2, 7), snow, 0);
        var middle = Vertices(ChunkMesher.BuildFill(w, Int3.Zero)).Where(v => v.X is >= 6.25f and <= 6.75f && v.Z is >= 7.25f and <= 7.75f).ToList();
        Assert.True(middle.Count >= 9);
        // The treads stand up to 0.125 above the slope.
        Assert.All(middle, v => Assert.True(v.Y <= Slope(v.X) + 0.02f, $"snow on the treads at {v}"));
    }

    [Theory]
    [InlineData(0.03f)]
    [InlineData(0.06f)]
    [InlineData(0.12f)]
    public void AThinLayerLeftOnShovelledStepsCoversThem(float left)
    {
        var w = Stairs(0.4f, out ushort snow);
        for (int x = 5; x <= 8; x++) w.SetFill(new(x, 1 + (x - 4) / 2, 7), snow, x % 2 == 1 ? OnSlab(left) : OnBlock(left));
        foreach (var (x, y, z) in Vertices(ChunkMesher.BuildFill(w, Int3.Zero)).Where(v => v.X is >= 5 and < 9 && v.Z is >= 7.25f and <= 7.75f))
            Assert.True(y >= Tread(x) - 0.01f, $"stone shows at {x}, {z}: snow {y}, tread {Tread(x)}");
    }

    [Theory]
    [InlineData(0.15f)]
    [InlineData(0.3f)]
    [InlineData(0.45f)]
    public void SnowOnStairsReachesUpToLevelGroundBesideThem(float depth)
    {
        var w = Stairs(depth, out ushort snow);
        ushort stone = w.Materials.Id("stone");
        // Beside the flight, from where its second step starts, the ground is as high as the upper end of that step.
        for (int z = 11; z < 16; z++)
        for (int x = 6; x < 16; x++)
        {
            w.SetSolid(new(x, 1, z), stone);
            w.SetFill(new(x, 2, z), snow, OnBlock(depth));
        }
        for (int z = 11; z < 16; z++)
        for (int x = 0; x < 6; x++) w.SetFill(new(x, 1, z), snow, OnBlock(depth));
        var corner = Vertices(ChunkMesher.BuildFill(w, Int3.Zero)).Where(v => v.X == 6f && v.Z == 11f).ToList();
        Assert.True(corner.Count >= 4);
        // The corner of that ground, at 2, stands neither above the snow nor apart from it.
        Assert.All(corner, v => Assert.InRange(v.Y, 2f - Tolerance, 2f + depth));
        Assert.True(corner.Max(v => v.Y) - corner.Min(v => v.Y) < Tolerance);
    }

    [Theory]
    [InlineData(0.15f)]
    [InlineData(0.3f)]
    [InlineData(0.45f)]
    public void ARayMeetsSnowOnStairsWhereItIsDrawn(float depth)
    {
        var w = Stairs(depth, out _);
        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        // Only every other step: a cell with a half block in it is in the way of a ray as a whole, whatever lies on it.
        foreach (int x in new[] { 6, 8 })
        {
            float drawn = Vertices(mesh).Where(v => v.X == x + 0.5f && v.Z == 7.5f).Max(v => v.Y);
            var hit = GridRaycast.Cast(w, x + 0.5, 10, 7.5, 0, -1, 0, 20, Cutaway.None, anyFill: false);
            Assert.NotNull(hit);
            // The ray knows the control point in the middle; the curve between uneven neighbours may pass a little beside it.
            Assert.InRange(10 - hit.Value.Distance, drawn - 0.08, drawn + 0.08);
        }
    }
}
