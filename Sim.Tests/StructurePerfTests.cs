using System.Diagnostics;
using Sim;

namespace Sim.Tests;

/// <summary>
/// Cost at the size the design aims for, 128 × 128 × 32. Work is counted in pieces examined,
/// which is the same on every machine; the time limits are loose and only catch a blunder.
/// The real figures are printed by Sim.Bench.
/// </summary>
[Collection("Timing")]
public class StructurePerfTests
{
    private const int Size = 128, Ground = 8;

    /// <summary>The benchmark's town: stone ground and a grid of three-storey houses with brick walls and wooden floors.</summary>
    private static Simulation Town()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, Ground - 1, Size - 1), stone);
        for (int bx = 8; bx + 12 < Size; bx += 20)
        for (int bz = 8; bz + 12 < Size; bz += 20)
        for (int storey = 0; storey < 3; storey++)
        {
            int y0 = Ground + storey * 3;
            for (int y = y0; y < y0 + 3; y++)
            for (int i = 0; i < 12; i++)
            {
                w.SetFace(new(bx + i, y, bz), Axis.Z, brick);
                w.SetFace(new(bx + i, y, bz + 12), Axis.Z, brick);
                w.SetFace(new(bx, y, bz + i), Axis.X, brick);
                w.SetFace(new(bx + 12, y, bz + i), Axis.X, brick);
            }
            for (int x = bx; x < bx + 12; x++)
            for (int z = bz; z < bz + 12; z++)
                w.SetFace(new(x, y0 + 3, z), Axis.Y, wood);
        }
        var sim = new Simulation(w);
        sim.Structure.Enabled = true;
        return sim;
    }

    /// <summary>A wooden deck of 10 × 5 thin floors lying on two rails of rigid stone, high above the town.</summary>
    private static List<Piece> Deck(Simulation sim)
    {
        var w = sim.World;
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        var rails = new List<Piece>();
        for (int x = 20; x < 30; x++)
        {
            foreach (int z in new[] { 1, 5 })
            {
                w.SetSolid(new(x, 27, z), stone);
                rails.Add(Piece.Block(new(x, 27, z)));
            }
            for (int z = 1; z <= 5; z++) w.SetFace(new(x, 28, z), Axis.Y, wood);
        }
        return rails;
    }

    [Fact]
    public void AWorldInWhichNothingIsEditedCostsNothing()
    {
        var sim = Town();
        var s = sim.Structure;
        Deck(sim);
        for (int i = 0; i < 100; i++) s.Step();
        Assert.Equal(0, s.PiecesExamined); // building with the world's setters is no edit to check
        Assert.True(s.Idle);

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 100_000; i++) s.Step();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        Assert.Equal(0, allocated);
        Assert.Equal(0, s.PiecesExamined);
        Assert.True(ms < 50, $"100 000 idle steps took {ms:0.0} ms"); // measured: about 1 ms in a debug build

        // Snow falling and settling all over the town is no structural edit either.
        sim.WeatherArea = (0, 0, Size - 1, Size - 1, 31);
        sim.Snowfall = 200;
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal(0, s.PiecesExamined);
        Assert.Equal(0, s.BrokenCount);
    }

    [Fact]
    public void OneEditLooksOnlyAtItsSurroundings()
    {
        var sim = Town();
        var s = sim.Structure;
        // A hole knocked into a house wall: the pieces around it are checked once, and that is all.
        Assert.True(s.Break(Piece.Face(new(8, Ground + 1, 14), Axis.X)));
        s.Step();
        long afterOne = s.PiecesExamined;
        Assert.InRange(afterOne, 1, 4000); // measured: 1 765, about one house; the town has 30 000 pieces
        for (int i = 0; i < 50; i++) s.Step();
        Assert.Equal(afterOne, s.PiecesExamined);
        Assert.Equal(1, s.BrokenCount);
        Assert.True(s.Idle);
    }

    [Fact]
    public void AFiftyCellCollapseStaysWithinItsBudget()
    {
        var sim = Town();
        var s = sim.Structure;
        var rails = Deck(sim);
        int fallen = 0, most = 0, thisStep = 0;
        s.Broken += e => { if (e.Cause == BreakCause.Collapse) { fallen++; thisStep++; } };

        foreach (var rail in rails) Assert.Equal(BuildResult.Ok, s.Remove(rail));
        double worst = 0, total = 0;
        int steps = 0;
        while (!s.Idle && steps < 100)
        {
            thisStep = 0;
            long start = Stopwatch.GetTimestamp();
            s.Step();
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            worst = Math.Max(worst, ms);
            total += ms;
            most = Math.Max(most, thisStep);
            steps++;
        }

        Assert.Equal(50, fallen);
        Assert.Equal(s.MaxCollapsesPerStep, most);             // 24 a step: 24, 24, 2
        Assert.Equal(s.CollapseDelay + 4, steps);              // the delay, three steps of falling, one to find nothing left
        Assert.InRange(s.PiecesExamined, 1, 800);              // measured: 256
        Assert.True(worst < 20 && total < 40, $"worst step {worst:0.00} ms, all {total:0.00} ms"); // measured: 1.3 and 3 ms in a debug build, run cold
        for (int i = 0; i < 20; i++) s.Step();
        Assert.Equal(50, fallen);
    }
}
