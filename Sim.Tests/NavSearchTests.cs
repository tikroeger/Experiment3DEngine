using Sim;

namespace Sim.Tests;

public class NavSearchTests
{
    private static World Floor(int size)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    private static void Pen(World w, int x0, int z0, int x1, int z1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 2; y++)
        {
            for (int x = x0; x <= x1; x++) { w.SetFace(new(x, y, z0), Axis.Z, brick); w.SetFace(new(x, y, z1 + 1), Axis.Z, brick); }
            for (int z = z0; z <= z1; z++) { w.SetFace(new(x0, y, z), Axis.X, brick); w.SetFace(new(x1 + 1, y, z), Axis.X, brick); }
        }
    }

    [Fact]
    public void AGoalInAClosedPenIsRefusedWithoutSearchingTheMap()
    {
        var w = Floor(96);
        Pen(w, 40, 40, 43, 43);
        var outside = new Int3(2, 1, 2);
        var inside = new Int3(41, 1, 41);

        // A budget far too small to cover the map: only the pen check can answer this.
        Assert.Null(Nav.FindPath(w, outside, inside, maxExpanded: int.MaxValue));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) Assert.Null(Nav.FindPath(w, outside, inside, maxExpanded: int.MaxValue));
        Assert.True(watch.ElapsedMilliseconds < 200, $"20 refused searches took {watch.ElapsedMilliseconds} ms");

        // Inside the pen, and out of it once there is a door, paths are found as before.
        Assert.NotNull(Nav.FindPath(w, new Int3(43, 1, 43), inside));
        w.SetFace(new Int3(40, 1, 41), Axis.X, MaterialTable.Air);
        w.SetFace(new Int3(40, 2, 41), Axis.X, MaterialTable.Air);
        var path = Nav.FindPath(w, outside, inside);
        Assert.NotNull(path);
        Assert.Equal(inside, path![^1]);
    }

    [Fact]
    public void APenLargerThanTheCheckStillFallsBackToTheFullSearch()
    {
        var w = Floor(64);
        Pen(w, 10, 10, 40, 40); // 961 cells, more than Nav.PenCheckCells
        Assert.Null(Nav.FindPath(w, new Int3(2, 1, 2), new Int3(25, 1, 25)));
        Assert.NotNull(Nav.FindPath(w, new Int3(12, 1, 12), new Int3(38, 1, 38)));
    }

    [Fact]
    public void StartingInsideAPenDoesNotCountAsPenned()
    {
        var w = Floor(32);
        Pen(w, 10, 10, 12, 12);
        var path = Nav.FindPath(w, new Int3(10, 1, 10), new Int3(12, 1, 12));
        Assert.NotNull(path);
    }
}
