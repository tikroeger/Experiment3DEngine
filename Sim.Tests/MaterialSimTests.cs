using Sim;

namespace Sim.Tests;

public class MaterialSimTests
{
    private static (World, MaterialSim) Floor(int size = 16)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return (w, new MaterialSim(w));
    }

    /// <summary>Stone box with an open top: floor at y = 0, walls up to <paramref name="height"/>.</summary>
    private static (World, MaterialSim) Basin(int inner, int height)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(inner + 1, height, inner + 1), stone);
        w.SetSolidBox(new(1, 1, 1), new(inner, height, inner), 0);
        return (w, new MaterialSim(w));
    }

    private static long Total(World w, ushort mat)
    {
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    private static int Settle(MaterialSim sim, int maxSteps = 5000)
    {
        int steps = 0;
        while (sim.AwakeCount > 0 && steps < maxSteps) { sim.Step(); steps++; }
        Assert.True(sim.AwakeCount == 0, $"did not settle within {maxSteps} steps");
        return steps;
    }

    [Fact]
    public void FillFallsToTheGroundOneCellPerStep()
    {
        var (w, sim) = Floor();
        ushort sand = w.Materials.Id("sand");
        w.SetFill(new(5, 6, 5), sand, 60);

        sim.Step();
        Assert.Equal((byte)60, w.GetFill(new(5, 5, 5)).Amt);
        Assert.Equal((byte)0, w.GetFill(new(5, 6, 5)).Amt);

        Settle(sim);
        Assert.Equal((byte)60, w.GetFill(new(5, 1, 5)).Amt);
        Assert.Equal(60, Total(w, sand));
    }

    [Fact]
    public void FallingFillStacksOnWhatIsBelow()
    {
        var (w, sim) = Basin(1, 4);
        ushort sand = w.Materials.Id("sand");
        w.SetFill(new(1, 1, 1), sand, 200);
        w.SetFill(new(1, 4, 1), sand, 200);
        Settle(sim);
        Assert.Equal((byte)255, w.GetFill(new(1, 1, 1)).Amt);
        Assert.Equal((byte)145, w.GetFill(new(1, 2, 1)).Amt);
    }

    [Fact]
    public void PileSlumpsToItsAngleOfReposeAndConservesMaterial()
    {
        var (w, sim) = Floor(24);
        ushort sand = w.Materials.Id("sand");
        byte repose = w.Materials[sand].Repose;
        for (int y = 1; y <= 4; y++) w.SetFill(new(12, y, 12), sand, 255);
        long before = Total(w, sand);

        Settle(sim);
        Assert.Equal(before, Total(w, sand));

        // The tower is gone and no step between neighbouring columns is steeper than the material holds.
        Assert.True(w.GetFill(new(12, 2, 12)).Amt < 255);
        int Height(int x, int z)
        {
            int h = 0;
            for (int y = 1; y <= 5; y++) h += w.GetFill(new(x, y, z)).Amt;
            return h;
        }
        for (int z = 1; z < 23; z++)
        for (int x = 1; x < 23; x++)
        {
            Assert.True(Math.Abs(Height(x, z) - Height(x + 1, z)) <= repose + 1, $"slope at {x},{z}");
            Assert.True(Math.Abs(Height(x, z) - Height(x, z + 1)) <= repose + 1, $"slope at {x},{z}");
        }
        // Roughly symmetric: it did not all lean one way.
        Assert.InRange(Height(11, 12) - Height(13, 12), -40, 40);
        Assert.InRange(Height(12, 11) - Height(12, 13), -40, 40);
    }

    [Fact]
    public void SnowHoldsASteeperPileThanSand()
    {
        int PeakAfterSettling(string name)
        {
            var (w, sim) = Floor(24);
            ushort mat = w.Materials.Id(name);
            for (int y = 1; y <= 3; y++) w.SetFill(new(12, y, 12), mat, 255);
            Settle(sim);
            int h = 0;
            for (int y = 1; y <= 4; y++) h += w.GetFill(new(12, y, 12)).Amt;
            return h;
        }
        Assert.True(PeakAfterSettling("snow") > PeakAfterSettling("sand"));
    }

    [Fact]
    public void ThinWallsAndFloorsHoldFill()
    {
        var (w, sim) = Floor();
        ushort sand = w.Materials.Id("sand"), brick = w.Materials.Id("brick");
        // A one-cell pen of thin walls, three high, filled to the brim.
        for (int y = 1; y <= 3; y++)
        {
            w.SetFace(new(5, y, 5), Axis.X, brick);
            w.SetFace(new(6, y, 5), Axis.X, brick);
            w.SetFace(new(5, y, 5), Axis.Z, brick);
            w.SetFace(new(5, y, 6), Axis.Z, brick);
            w.SetFill(new(5, y, 5), sand, 255);
        }
        // And some on a thin floor in mid-air.
        w.SetFace(new(10, 5, 10), Axis.Y, brick);
        w.SetFill(new(10, 5, 10), sand, 80);

        Settle(sim);
        for (int y = 1; y <= 3; y++) Assert.Equal((byte)255, w.GetFill(new(5, y, 5)).Amt);
        Assert.Equal((byte)80, w.GetFill(new(10, 5, 10)).Amt);

        // Removing a wall lets it pour out.
        w.SetFace(new(6, 1, 5), Axis.X, 0);
        w.SetFace(new(6, 2, 5), Axis.X, 0);
        w.SetFace(new(6, 3, 5), Axis.X, 0);
        Settle(sim);
        Assert.True(w.GetFill(new(5, 3, 5)).Amt < 255);
        Assert.True(w.GetFill(new(6, 1, 5)).Amt > 0);
        Assert.Equal(3 * 255 + 80, Total(w, sand));
    }

    [Fact]
    public void WaterLevelsOutInABasin()
    {
        var (w, sim) = Basin(4, 4);
        ushort water = w.Materials.Id("water");
        for (int y = 1; y <= 4; y++) w.SetFill(new(1, y, 1), water, 255);
        long before = Total(w, water);

        Settle(sim);
        Assert.Equal(before, Total(w, water));
        int expected = (int)(before / 16);
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
        {
            Assert.InRange(w.GetFill(new(x, 1, z)).Amt, expected - 6, expected + 6);
            Assert.Equal((byte)0, w.GetFill(new(x, 2, z)).Amt);
        }
    }

    [Fact]
    public void WaterRunsDownAStepAndFillsTheLowerLevelFirst()
    {
        var (w, sim) = Basin(6, 4);
        ushort water = w.Materials.Id("water"), stone = w.Materials.Id("stone");
        w.SetSolidBox(new(1, 1, 1), new(3, 1, 6), stone); // raised half of the floor
        w.SetFill(new(1, 2, 1), water, 255);
        w.SetFill(new(1, 3, 1), water, 255);
        long before = Total(w, water);

        Settle(sim);
        Assert.Equal(before, Total(w, water));
        long lower = 0;
        for (int z = 1; z <= 6; z++)
        for (int x = 4; x <= 6; x++)
            lower += w.GetFill(new(x, 1, z)).Amt;
        Assert.True(lower > before * 0.6, $"only {lower} of {before} reached the lower level");
    }

    [Fact]
    public void SandSinksThroughWater()
    {
        var (w, sim) = Basin(1, 4);
        ushort water = w.Materials.Id("water"), sand = w.Materials.Id("sand");
        w.SetFill(new(1, 1, 1), water, 255);
        w.SetFill(new(1, 2, 1), water, 255);
        w.SetFill(new(1, 3, 1), sand, 255);

        Settle(sim);
        Assert.Equal((sand, (byte)255), w.GetFill(new(1, 1, 1)));
        Assert.Equal(water, w.GetFill(new(1, 2, 1)).Mat);
        Assert.Equal(water, w.GetFill(new(1, 3, 1)).Mat);
        Assert.Equal(2 * 255, Total(w, water));
    }

    [Fact]
    public void SettledWorldStaysAsleepUntilSomethingChanges()
    {
        var (w, sim) = Floor();
        ushort snow = w.Materials.Id("snow");
        w.SetFill(new(5, 1, 5), snow, 100);
        Settle(sim);
        Assert.Equal(0, sim.AwakeCount);

        w.SetSolid(new(5, 0, 5), 0); // dig out the ground under it
        Assert.True(sim.AwakeCount > 0);
        Settle(sim);
        Assert.Equal((byte)0, w.GetFill(new(5, 1, 5)).Amt);
    }

    [Fact]
    public void SimulationIsDeterministic()
    {
        byte[] Run()
        {
            var w = DemoWorld.Create();
            var sim = new Simulation(w) { Snowfall = 20, WeatherArea = (0, 0, 31, 31, 12) };
            for (int i = 0; i < 600; i++) sim.Step();
            using var ms = new MemoryStream();
            foreach (var key in w.Chunks.Keys.OrderBy(k => k.X).ThenBy(k => k.Y).ThenBy(k => k.Z))
            {
                ms.Write(w.Chunks[key].FillAmt);
                ms.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(w.Chunks[key].FillMat.AsSpan()));
            }
            return ms.ToArray();
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void SnowfallLandsOnRoofsAndGroundButNotIndoors()
    {
        var w = DemoWorld.Create();
        ushort snow = w.Materials.Id("snow");
        // A light fall: too shallow to drift in through the door.
        var sim = new Simulation(w) { Snowfall = 50, WeatherArea = (0, 0, 31, 31, 12) };
        long before = Total(w, snow);
        for (int i = 0; i < 60 * 10; i++) sim.Step();

        Assert.True(Total(w, snow) > before + 25000);
        Assert.True(w.GetFill(new Int3(15, DemoWorld.RoofY, 13)).Amt > 0);  // on the roof
        Assert.True(w.GetFill(new Int3(25, 1, 15)).Amt > 0);               // on open ground
        Assert.Equal((byte)0, w.GetFill(new Int3(18, 1, 11)).Amt);         // not in the back room
        Assert.Equal((byte)0, w.GetFill(new Int3(18, DemoWorld.UpperY, 13)).Amt); // nor upstairs
    }

    [Fact]
    public void AgentCanWadeOutOfSnowThatBuriedIt()
    {
        var (w, _) = Floor();
        ushort snow = w.Materials.Id("snow");
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(5, 1, 5));
        w.SetFill(new(5, 1, 5), snow, 240); // deeper than can be entered
        Assert.False(Nav.IsStandable(w, a.Cell));
        Assert.True(sim.OrderMove(a, new(8, 1, 5)));
        for (int i = 0; i < 2000 && a.Moving; i++) sim.Step();
        Assert.Equal(new Int3(8, 1, 5), a.Cell);
    }

    [Fact]
    public void DepositPlacesEverythingOrNothing()
    {
        var (w, sim) = Floor();
        ushort snow = w.Materials.Id("snow"), stone = w.Materials.Id("stone");

        // More than two cells' worth stacks up in the column.
        Assert.True(sim.Deposit(3, 3, 10, snow, 600));
        Assert.Equal(600, Total(w, snow));
        Assert.Equal(255, w.GetFill(new(3, 1, 3)).Amt);
        Assert.Equal(255, w.GetFill(new(3, 2, 3)).Amt);
        Assert.Equal(90, w.GetFill(new(3, 3, 3)).Amt);

        // Under a ceiling the overflow has nowhere to go: nothing is placed.
        w.SetFill(new(8, 1, 8), snow, 200);
        w.SetSolid(new(8, 2, 8), stone);
        long before = Total(w, snow);
        Assert.False(sim.Deposit(8, 8, 1, snow, 100));
        Assert.Equal(before, Total(w, snow));
        Assert.True(sim.Deposit(8, 8, 1, snow, 55));
        Assert.Equal(before + 55, Total(w, snow));

        // The same under a thin floor.
        w.SetFill(new(12, 1, 12), snow, 200);
        w.SetFace(new(12, 2, 12), Axis.Y, stone);
        before = Total(w, snow);
        Assert.False(sim.Deposit(12, 12, 1, snow, 100));
        Assert.Equal(before, Total(w, snow));
    }
}
