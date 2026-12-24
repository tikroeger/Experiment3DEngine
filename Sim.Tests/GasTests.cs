using Sim;

namespace Sim.Tests;

public class GasTests
{
    private static MaterialTable Table()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("fog", MaterialKind.Gas, 0.8f, 0.8f, 0.8f)); // neither rises nor sinks
        t.Add(new("miasma", MaterialKind.Gas, 0.4f, 0.6f, 0.2f) { Buoyancy = -80 });
        return t;
    }

    private static World Room(int inner, int height) => ThermalTests.Room(inner, height, Table());

    /// <summary>Exact amount of a gas in the world, in 1/256 units.</summary>
    private static long Fine(World w, ushort gas) => w.TotalGasFine(gas);
    private const int Unit = World.GasScale;

    private static int Settle(GasSim sim, int maxSteps = 20000)
    {
        int steps = 0;
        while (sim.ActiveCount > 0 && steps < maxSteps) { sim.Step(); steps++; }
        Assert.True(sim.ActiveCount == 0, $"did not settle within {maxSteps} steps");
        return steps;
    }

    private static long LayerTotal(World w, ushort gas, int inner, int y)
    {
        long sum = 0;
        for (int z = 1; z <= inner; z++)
        for (int x = 1; x <= inner; x++)
            sum += w.GetGasFine(new(x, y, z), gas);
        return sum;
    }

    [Fact]
    public void GasFillsAClosedRoomEvenlyAndIsConserved()
    {
        var w = Room(6, 3);
        ushort fog = w.Materials.Id("fog");
        var sim = new GasSim(w);

        long emitted = 0;
        for (int i = 0; i < 60; i++)
        {
            emitted += w.AddGas(new(1, 1, 1), fog, 200);
            sim.Step();
            Assert.Equal(emitted * Unit, Fine(w, fog));
        }
        Settle(sim);

        Assert.Equal(emitted * Unit, Fine(w, fog));
        int min = 255, max = 0;
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 6; z++)
        for (int x = 1; x <= 6; x++)
        {
            int a = w.GetGas(new(x, y, z), fog);
            min = Math.Min(min, a);
            max = Math.Max(max, a);
        }
        long average = emitted / (6 * 6 * 3);
        Assert.True(average > 50);
        Assert.True(max - min <= 1, $"concentration ranges from {min} to {max}");
        Assert.InRange(min, average - 1, average);
        Assert.Equal(6 * 6 * 3, w.GasCells().Count());
    }

    [Fact]
    public void GasLeaksThroughADoorButNotThroughAWall()
    {
        // Two halves of a room divided by a thin wall at x = 5.
        var w = Room(8, 3);
        ushort fog = w.Materials.Id("fog"), wood = w.Materials.Id("wood");
        for (int z = 1; z <= 8; z++)
        for (int y = 1; y <= 3; y++)
            w.SetFace(new(5, y, z), Axis.X, wood);
        var sim = new GasSim(w);
        for (int z = 1; z <= 8; z++) w.SetGas(new(2, 1, z), fog, 240);
        long total = Fine(w, fog);

        Settle(sim);
        long Beyond()
        {
            long sum = 0;
            for (int y = 1; y <= 3; y++)
            for (int z = 1; z <= 8; z++)
            for (int x = 5; x <= 8; x++)
                sum += w.GetGasFine(new(x, y, z), fog);
            return sum;
        }
        Assert.Equal(0, Beyond());
        Assert.Equal(total, Fine(w, fog));

        // Open a doorway two cells high.
        w.SetFace(new(5, 1, 4), Axis.X, MaterialTable.Air);
        w.SetFace(new(5, 2, 4), Axis.X, MaterialTable.Air);
        Assert.True(sim.ActiveCount > 0, "opening the door wakes the gas beside it");
        Settle(sim);
        Assert.Equal(total, Fine(w, fog));
        Assert.InRange(Beyond(), total / 2 - total / 50, total / 2 + total / 50);
    }

    [Fact]
    public void AThinFloorKeepsGasOnItsStorey()
    {
        var w = Room(4, 4);
        ushort smoke = w.Materials.Id("smoke"), wood = w.Materials.Id("wood");
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFace(new(x, 3, z), Axis.Y, wood);
        var sim = new GasSim(w);
        w.SetGas(new(2, 1, 2), smoke, 200);
        Settle(sim);
        Assert.Equal(200 * Unit, LayerTotal(w, smoke, 4, 1) + LayerTotal(w, smoke, 4, 2));
        Assert.Equal(0, LayerTotal(w, smoke, 4, 3) + LayerTotal(w, smoke, 4, 4));
    }

    [Fact]
    public void LightGasRisesToTheCeilingAndHeavyGasStaysOnTheFloor()
    {
        var w = Room(5, 4);
        ushort smoke = w.Materials.Id("smoke"), miasma = w.Materials.Id("miasma");
        var sim = new GasSim(w);
        for (int i = 0; i < 8; i++)
        {
            w.AddGas(new(3, 1, 3), smoke, 250);
            w.AddGas(new(3, 4, 3), miasma, 250);
            for (int k = 0; k < 10; k++) sim.Step();
        }
        Settle(sim);

        Assert.Equal(2000 * Unit, Fine(w, smoke));
        Assert.Equal(2000 * Unit, Fine(w, miasma));
        long smokeTop = LayerTotal(w, smoke, 5, 4), smokeBottom = LayerTotal(w, smoke, 5, 1);
        long heavyTop = LayerTotal(w, miasma, 5, 4), heavyBottom = LayerTotal(w, miasma, 5, 1);
        Assert.True(smokeTop > 1200 * Unit && smokeBottom < smokeTop / 10, $"smoke: {smokeTop} at the ceiling, {smokeBottom} on the floor");
        Assert.True(heavyBottom > 1200 * Unit && heavyTop < heavyBottom / 10, $"miasma: {heavyBottom} on the floor, {heavyTop} at the ceiling");
        Assert.True(LayerTotal(w, smoke, 5, 3) > LayerTotal(w, smoke, 5, 2));
    }

    [Fact]
    public void GasOutdoorsDissipates()
    {
        var w = new World(Table());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        ushort smoke = w.Materials.Id("smoke"), fog = w.Materials.Id("fog");
        var sim = new GasSim(w);
        for (int x = 6; x <= 9; x++)
        {
            w.SetGas(new(x, 1, 8), smoke, 255);
            w.SetGas(new(x, 1, 7), fog, 255);
        }
        int steps = Settle(sim);
        Assert.True(steps > 10, "it takes a moment");
        Assert.Equal(0, Fine(w, smoke));
        Assert.Equal(0, Fine(w, fog));
        Assert.Empty(w.GasCells());
    }

    [Fact]
    public void GasThatLeavesTheBoundsIsRemoved()
    {
        // A roofed corridor, so nothing dissipates on the way: the gas can only leave sideways.
        var w = new World(Table());
        ushort stone = w.Materials.Id("stone"), fog = w.Materials.Id("fog");
        w.SetSolidBox(new(0, 0, 0), new(40, 0, 2), stone);
        w.SetSolidBox(new(0, 2, 0), new(40, 2, 2), stone);
        w.SetSolidBox(new(0, 1, 0), new(40, 1, 0), stone);
        w.SetSolidBox(new(0, 1, 2), new(40, 1, 2), stone);
        var sim = new GasSim(w) { Bounds = (10, 0, 20, 2) };
        w.SetGas(new(15, 1, 1), fog, 255);
        w.SetGas(new(14, 1, 1), fog, 255);
        Settle(sim);
        Assert.True(Fine(w, fog) < 3 * Unit, $"{Fine(w, fog)} / 256 left"); // at most a trace too thin to flow
        Assert.DoesNotContain(w.GasCells(), g => g.Cell.X < 10 || g.Cell.X > 20);
    }

    [Fact]
    public void GasSimulationUsesTheBoundsOfTheMaterialSimulation()
    {
        var w = new World(Table());
        var materials = new MaterialSim(w) { Bounds = (0, 0, 7, 7) };
        var sim = new GasSim(w, materials);
        Assert.Equal((0, 0, 7, 7), sim.Bounds);
    }

    [Fact]
    public void SolidCellsHoldNoGas()
    {
        var w = Room(3, 2);
        ushort fog = w.Materials.Id("fog"), stone = w.Materials.Id("stone");
        var sim = new GasSim(w);
        w.SetGas(new(0, 1, 1), fog, 100); // inside the wall
        Assert.Equal(0, w.AddGas(new(0, 1, 1), fog, 100));
        Assert.Equal(0, Fine(w, fog));

        w.SetGas(new(2, 1, 2), fog, 255);
        Settle(sim);
        Assert.Equal(255 * Unit, Fine(w, fog));
        Assert.DoesNotContain(w.GasCells(), g => w.IsFullSolid(g.Cell));
        Assert.Equal(3 * 3 * 2, w.GasCells().Count());

        long inCell = w.GetGasFine(new(1, 1, 1), fog);
        w.SetSolid(new(1, 1, 1), stone); // walling up a cell destroys the gas in it
        Assert.Equal(255 * Unit - inCell, Fine(w, fog));
        Assert.Throws<ArgumentException>(() => w.SetGas(new(2, 1, 2), stone, 5));
    }

    [Fact]
    public void AnEmitterKeepsFeedingGasUntilRemoved()
    {
        var w = Room(4, 3);
        ushort fog = w.Materials.Id("fog");
        var sim = new GasSim(w);
        sim.SetEmitter(new(2, 1, 2), fog, 10);
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.Equal(1000 * Unit, Fine(w, fog));
        Assert.True(sim.RemoveEmitter(new(2, 1, 2), fog));
        Settle(sim);
        Assert.Equal(1000 * Unit, Fine(w, fog));
    }

    [Fact]
    public void SteamCondensesIntoWaterWhereItIsCold()
    {
        var w = Room(4, 3); // -5 °C inside
        ushort steam = w.Materials.Id("steam"), water = w.Materials.Id("water");
        var materials = new MaterialSim(w);
        var sim = new GasSim(w);
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetGas(new(x, 2, z), steam, 200);
        long before = Fine(w, steam);

        long Water()
        {
            long sum = 0;
            foreach (var chunk in w.Chunks.Values)
                for (int i = 0; i < Chunk.Volume; i++)
                    if (chunk.FillMat[i] == water) sum += chunk.FillAmt[i];
            return sum;
        }

        for (int i = 0; i < 400; i++)
        {
            sim.Step();
            materials.Step();
            Assert.Equal(before, Fine(w, steam) + 8 * Unit * Water()); // 8 steam make 1 water
        }
        Assert.True(Water() > before / Unit / 8 * 9 / 10, $"{Water()} water from {before / Unit} steam");
        Assert.True(w.GetFill(new(2, 1, 2)).Amt > 0, "the water rains down onto the floor");

        // In a hot room the steam stays steam.
        var hot = Room(4, 3);
        hot.AmbientTemperature = 120;
        var hotSim = new GasSim(hot);
        hot.SetGas(new(2, 2, 2), steam, 200);
        Settle(hotSim);
        Assert.Equal(200 * Unit, Fine(hot, steam));
    }

    [Fact]
    public void GasMovementDoesNotDirtyChunks()
    {
        var w = Room(4, 3);
        ushort fog = w.Materials.Id("fog");
        var sim = new GasSim(w);
        w.TakeDirty();
        w.SetGas(new(2, 1, 2), fog, 255);
        long version = w.GasVersion;
        for (int i = 0; i < 20; i++) sim.Step();
        Assert.Empty(w.TakeDirty());
        Assert.True(w.GasVersion > version);
    }

    /// <summary>
    /// A cell beyond the end of the world cannot be queued. When the world has grown since, the next change
    /// beside it queues it: as in a list that was saved and loaded in between.
    /// </summary>
    [Fact]
    public void ACellThatCameIntoTheWorldLaterIsQueuedByTheNextChange()
    {
        var w = new World(Table());
        w.SetSolid(new(5, 0, 5), w.Materials.Id("stone"));
        var front = new ActiveFront(w, gas: true);
        front.MarkChanged(new(0, 3, 5));
        long outside = CellKey.Pack(new(-1, 3, 5));
        Assert.DoesNotContain(outside, front.Snapshot());
        long[] saved = front.Snapshot();
        w.SetSolid(new(-5, 0, 5), w.Materials.Id("stone"));
        front.MarkChanged(new(0, 3, 5));
        Assert.Contains(outside, front.Snapshot());
        var loaded = new ActiveFront(w, gas: true);
        loaded.Restore(saved);
        loaded.MarkChanged(new(0, 3, 5));
        Assert.Equal(loaded.Snapshot(), front.Snapshot());
    }
}
