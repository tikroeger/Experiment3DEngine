using Sim;

namespace Sim.Tests;

/// <summary>A save continues exactly: N steps, save, load, M steps equals N + M steps without a break.</summary>
public class SaveReplayTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>Everything at once: weather, a fire melting snow and boiling water, smoke and steam, a thaw later on.</summary>
    private static Simulation Scene(bool populate)
    {
        var w = new World(MaterialTable.CreateDefault());
        if (!populate) return new Simulation(w);

        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(23, 0, 23), stone);
        w.SetSolidBox(new(3, 1, 3), new(7, 1, 3), stone);
        for (int z = 4; z <= 16; z++)
        for (int x = 4; x <= 16; x++)
            w.SetFill(new(x, 1, z), snow, (byte)(60 + (x * 7 + z * 13) % 120));
        for (int z = 6; z <= 9; z++) w.SetFace(new(12, 1, z), Axis.X, wood);
        w.SetFill(new(9, 1, 9), w.Materials.Id("water"), 200);

        var sim = new Simulation(w) { WeatherArea = (0, 0, 23, 23, 10) };
        sim.Materials.Bounds = (0, 0, 23, 23);
        sim.Snowfall = 3;
        sim.Falling("water").Rate = 1;
        sim.Air.Thermal.SetSource(new(9, 1, 9), 400);
        sim.Air.Gas.SetEmitter(new(10, 2, 10), w.Materials.Id("smoke"), 60);
        return sim;
    }

    private static void Configure(Simulation sim)
    {
        // What a game sets up again after loading: settings that are not part of the world file.
        sim.WeatherArea = (0, 0, 23, 23, 10);
        sim.Materials.Bounds = (0, 0, 23, 23);
        sim.Snowfall = 3;
        sim.Falling("water").Rate = 1;
    }

    private static void Run(Simulation sim, int from, int to)
    {
        for (int step = from; step < to; step++)
        {
            if (step == 260) sim.World.AmbientTemperature = 5; // the weather turns: thaw
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(40, 100)]
    [InlineData(150, 200)]
    [InlineData(300, 120)]
    public void LoadingASaveContinuesExactlyAsIfNothingHadHappened(int before, int after)
    {
        var straight = Scene(populate: true);
        Run(straight, 0, before + after);

        var first = Scene(populate: true);
        Run(first, 0, before);
        var resumed = Scene(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(Saved(first.World)));
        Configure(resumed);
        Run(resumed, before, before + after);

        Assert.NotEmpty(straight.World.GasCells());
        Assert.NotEmpty(straight.World.TemperatureCells());
        Assert.True(straight.Air.Thermal.ActiveCount > 0 && straight.Air.Gas.ActiveCount > 0 && straight.Materials.AwakeCount > 0);
        Assert.Equal(straight.Tick, resumed.Tick);
        Assert.Equal(straight.Air.Thermal.ActiveCount, resumed.Air.Thermal.ActiveCount);
        Assert.Equal(straight.Air.Gas.ActiveCount, resumed.Air.Gas.ActiveCount);
        Assert.Equal(straight.Materials.AwakeCount, resumed.Materials.AwakeCount);
        Assert.Equal(straight.Air.Thermal.RemainderLost, resumed.Air.Thermal.RemainderLost);
        // Cell for cell: solids, fill, faces, temperature, gas, and the simulations' own state.
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void AStateBlockLoadedBeforeItsOwnerExistsIsKeptForIt()
    {
        var first = Scene(populate: true);
        Run(first, 0, 60);
        byte[] save = Saved(first.World);

        // Load into a bare world, then attach the simulation: it still picks up where the save was.
        var world = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(world, new MemoryStream(save));
        Assert.Equal(save, Saved(world)); // and saving without an owner loses nothing
        var resumed = new Simulation(world);
        Configure(resumed);
        Assert.Equal(first.Tick, resumed.Tick);
        Assert.Equal(first.Air.Gas.ActiveCount, resumed.Air.Gas.ActiveCount);

        Run(first, 60, 160);
        Run(resumed, 60, 160);
        Assert.Equal(Saved(first.World), Saved(resumed.World));
    }

    [Fact]
    public void AVersion3FileWithoutStateBlocksStillLoads()
    {
        // A world with nothing attached saves an empty list of state blocks: the last four
        // bytes. Cutting them off and putting 3 in the header gives exactly the version 3 layout.
        var source = new World(MaterialTable.CreateDefault()) { AmbientTemperature = 7 };
        source.SetSolidBox(new(0, 0, 0), new(7, 0, 7), source.Materials.Id("stone"));
        source.SetFill(new(2, 1, 2), source.Materials.Id("snow"), 90);
        source.SetTemperature(new(3, 1, 3), 40);
        source.SetGas(new(4, 1, 4), source.Materials.Id("smoke"), 200);

        using var raw = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(new MemoryStream(Saved(source)), System.IO.Compression.CompressionMode.Decompress))
            gz.CopyTo(raw);
        byte[] bytes = raw.ToArray()[..^4];
        Assert.Equal(4, BitConverter.ToInt32(bytes, 4));
        BitConverter.GetBytes(3).CopyTo(bytes, 4);
        using var packed = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            gz.Write(bytes);
        packed.Position = 0;

        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        var w = sim.World;
        WorldSerializer.LoadInto(w, packed);
        Assert.Equal(7, w.AmbientTemperature);
        Assert.Equal((w.Materials.Id("snow"), (byte)90), w.GetFill(new(2, 1, 2)));
        Assert.Equal(40f, w.GetTemperature(new(3, 1, 3)));
        Assert.Equal((byte)200, w.GetGas(new(4, 1, 4), w.Materials.Id("smoke")));
        // Without saved state the simulations fall back to looking at everything warm or gassy.
        Assert.True(sim.Air.Thermal.ActiveCount > 0 && sim.Air.Gas.ActiveCount > 0);
    }

    [Fact]
    public void AGameCanSaveStateOfItsOwnWithTheWorld()
    {
        var w = new World(MaterialTable.CreateDefault());
        int coins = 42;
        w.AttachState("game", writer => writer.Write(coins), reader => coins = reader.ReadInt32());
        byte[] save = Saved(w);
        coins = 0;
        WorldSerializer.LoadInto(w, new MemoryStream(save));
        Assert.Equal(42, coins);
    }
}
