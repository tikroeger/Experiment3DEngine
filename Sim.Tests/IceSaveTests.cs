using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Ice in saves: exact continuation, damaged blocks, files without the block, handlers that interfere.</summary>
public class IceSaveTests(ITestOutputHelper output)
{
    /// <summary>The hut of the fire tests in winter: a pond before the door, somebody on it, snow about, and the hut alight.</summary>
    private static Simulation Winter()
    {
        var sim = FireSaveTests.Hut(table: IceTests.Table());
        var w = sim.World;
        ushort water = w.Materials.Id("water");
        w.AmbientTemperature = -6;
        w.SetSolidBox(new(0, -2, 0), new(15, -1, 15), w.Materials.Id("stone"));
        for (int z = 9; z <= 13; z++)
        for (int x = 9; x <= 13; x++)
        {
            w.SetSolid(new(x, 0, z), 0);
            w.SetFill(new(x, 0, z), water, 200);
        }
        for (int x = 0; x < 16; x++) w.SetFill(new(x, 1, 1), water, 12);
        for (int x = 0; x < 16; x++) w.SetFill(new(x, 1, 14), w.Materials.Id("snow"), 60);
        sim.Spawn("skater", new(11, 1, 11));
        return sim;
    }

    private static Simulation Loaded(byte[] file) => FireSaveTests.Loaded(file, IceTests.Table());

    /// <summary>Ice beside the world always fits what is in the world.</summary>
    private static void Sound(Simulation sim)
    {
        var w = sim.World;
        ushort water = w.Materials.Id("water");
        foreach (var c in sim.Ice.Cells)
        {
            if (c.Form == IceForm.Lid)
            {
                Assert.Equal(water, w.GetFill(c.Cell).Mat);
                Assert.InRange(c.Units, 1, w.GetFill(c.Cell).Amt);
            }
            else
            {
                Assert.InRange(c.Units, 1, IceSim.MaxSheet);
                Assert.False(w.IsFullSolid(c.Cell));
            }
        }
        Assert.Equal(sim.Ice.Cells.Count > 0, w.Ice != null);
    }

    [Fact]
    public void ASaveAtAnyPointCarriesOnExactly()
    {
        var sim = Winter();
        var files = new List<byte[]>();
        int broke = 0;
        sim.Ice.Broke += (_, _) => broke++;
        for (int i = 0; i <= 320; i++)
        {
            if (i % 20 == 0) files.Add(FireScenes.Save(sim.World));
            if (i == 200) sim.World.AmbientTemperature = 5;
            FireScenes.Steps(sim, 1);
        }
        output.WriteLine($"{sim.Ice.UnitsFrozen} frozen, {sim.Ice.UnitsThawed} thawed, broke {broke} times");
        Assert.True(broke > 0 && sim.Ice.UnitsFrozen > 500 && sim.Ice.UnitsThawed > 100);
        byte[] end = FireScenes.Save(sim.World);
        for (int n = 0; n < files.Count; n++)
        {
            var copy = Loaded(files[n]);
            Assert.Equal(files[n], FireScenes.Save(copy.World));
            for (int i = n * 20; i <= 320; i++)
            {
                if (i == 200) copy.World.AmbientTemperature = 5;
                FireScenes.Steps(copy, 1);
            }
            Assert.True(end.AsSpan().SequenceEqual(FireScenes.Save(copy.World)), $"the save after {n * 20} steps went another way");
        }
    }

    [Fact]
    public void AFileWithIceBringsItBackByItselfAlsoInASimulationMadeAfterwards()
    {
        var sim = Winter();
        FireScenes.Steps(sim, 150);
        byte[] file = FireScenes.Save(sim.World);
        var world = new World(IceTests.Table(), FireScenes.Defs());
        WorldSerializer.LoadInto(world, new MemoryStream(file));
        var late = new Simulation(world) { WeatherArea = sim.WeatherArea };
        late.Materials.Bounds = sim.Materials.Bounds;
        late.Falling("water").Rate = 2;
        late.Falling("water").PerHit = 5;
        Assert.NotEmpty(late.Ice.Cells);
        Assert.Equal(sim.Ice.Cells, late.Ice.Cells);
        FireScenes.Steps(sim, 100);
        FireScenes.Steps(late, 100);
        Assert.Equal(FireScenes.Save(sim.World), FireScenes.Save(late.World));
    }

    [Fact]
    public void AFileWithoutTheBlockHasNoIceBesideTheWorld()
    {
        var field = FireScenes.Field(16, IceTests.Table());
        byte[] calm = FireScenes.Save(field.World);
        Assert.DoesNotContain(field.World.CollectState(), b => b.Key == "ice"); // nothing has happened yet
        var sim = Winter();
        FireScenes.Steps(sim, 60);
        Assert.NotNull(sim.World.Ice);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(calm));
        Assert.Null(sim.World.Ice);
        Assert.Empty(sim.Ice.Cells);
        Assert.Equal(0, sim.Ice.AwakeCount);
        Assert.Equal(0, sim.Ice.UnitsFrozen);
        Assert.Equal(calm, FireScenes.Save(sim.World));
    }

    [Fact]
    public void ADamagedBlockChangesNothingOrLoadsWhole()
    {
        var donor = Winter();
        FireScenes.Steps(donor, 150);
        var blocks = donor.World.CollectState();
        byte[] good = blocks.Single(b => b.Key == "ice").Bytes;
        output.WriteLine($"block of {good.Length} bytes");
        var sim = Winter();
        FireScenes.Steps(sim, 10);
        byte[] before = FireScenes.Save(sim.World);
        int refused = 0, taken = 0;

        void Try(byte[] bytes, bool mustFail)
        {
            byte[] file = OldFormats.Write(donor.World, 5, blocks.Select(b => b.Key == "ice" ? (b.Key, b.Version, bytes) : b).ToArray());
            var ex = Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));
            if (ex != null)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.True(before.AsSpan().SequenceEqual(FireScenes.Save(sim.World)), "a refused file changed something");
                refused++;
                return;
            }
            Assert.False(mustFail);
            Sound(sim);
            FireScenes.Steps(sim, 2);
            Sound(sim);
            Loaded(FireScenes.Save(sim.World));
            WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
            taken++;
        }

        Try(good, false);
        Assert.Equal(1, taken);
        for (int cut = 1; cut < good.Length; cut += cut < 80 ? 1 : 37) Try(good[..cut], true);
        Try(good.Append((byte)0).ToArray(), true);
        var random = new Random(6);
        for (int n = 0; n < 250; n++)
        {
            byte[] bad = (byte[])good.Clone();
            for (int k = random.Next(1, 4); k > 0; k--) bad[random.Next(bad.Length)] = (byte)(random.Next(3) switch { 0 => 255, 1 => random.Next(256), _ => 128 });
            Try(bad, false);
        }
        output.WriteLine($"{refused} refused, {taken} taken");
        Assert.True(refused > 100);
        byte[] newer = OldFormats.Write(donor.World, 5, blocks.Select(b => b.Key == "ice" ? (b.Key, b.Version + 1, b.Bytes) : b).ToArray());
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(newer)));
        Assert.Equal(before, FireScenes.Save(sim.World));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void RandomPlayWithHandlersThatInterfereStaysSoundAndSavable(int seed)
    {
        var sim = Winter();
        var play = new RandomPlay(sim, seed);
        play.Run(steps: 250, check: file =>
        {
            Sound(sim);
            var copy = Loaded(file);
            Assert.Equal(file, FireScenes.Save(copy.World));
            FireScenes.Steps(copy, 3);
            Sound(copy);
        });
        Sound(sim);
        output.WriteLine($"{play.Events} events, {play.Saves} saves inside handlers, {sim.Ice.UnitsFrozen} frozen, {sim.Ice.UnitsThawed} thawed, {sim.Ice.UnitsDestroyed} destroyed");
        Assert.True(sim.Ice.UnitsFrozen > 0);

        play.Detach();
        var twin = Loaded(FireScenes.Save(sim.World));
        FireScenes.Steps(sim, 60);
        FireScenes.Steps(twin, 60);
        Assert.Equal(FireScenes.Save(sim.World), FireScenes.Save(twin.World));
    }
}
