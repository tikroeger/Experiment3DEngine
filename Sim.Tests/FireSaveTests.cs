using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Fire in saves: exact continuation, damaged blocks, files without the block, handlers that interfere.</summary>
public class FireSaveTests(ITestOutputHelper output)
{
    /// <summary>A little of everything: a wooden hut with a curtain, coal, oil on the floor, furniture, a door, rain.</summary>
    internal static Simulation Hut(bool alight = true, MaterialTable? table = null)
    {
        var sim = FireScenes.Room(4, 3, 5, out var door, table);
        door.Set(StateKeys.Open, true);
        var w = sim.World;
        ushort wood = w.Materials.Id("wood"), cloth = w.Materials.Id("cloth");
        for (int z = 4; z <= 8; z++)
        for (int x = 4; x <= 7; x++) w.SetFace(new(x, 4, z), Axis.Y, wood);
        for (int y = 1; y <= 3; y++)
        for (int x = 4; x <= 7; x++) w.SetFace(new(x, y, 7), Axis.Z, cloth);
        w.SetSolid(new(4, 1, 8), wood, CellShape.Slab);
        w.SetFill(new(7, 1, 4), w.Materials.Id("coal"), 90);
        w.SetFill(new(6, 1, 6), w.Materials.Id("oil"), 120);
        w.Entities.Spawn("chair", new(5, 1, 5));
        w.Entities.SpawnOnFace("tapestry", new(4, 1, 7), Axis.X, FaceSide.Positive);
        sim.Falling("water").Rate = 2;
        sim.Falling("water").PerHit = 5;
        sim.Fire.SetFireproof(Box3.Of(new(7, 4, 8), new(7, 5, 8)));
        if (alight) sim.Fire.Ignite(new Int3(5, 1, 5));
        return sim;
    }

    internal static Simulation Loaded(byte[] file, MaterialTable? table = null)
    {
        var sim = FireScenes.Field(16, table);
        sim.Falling("water").Rate = 2;
        sim.Falling("water").PerHit = 5;
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    [Fact]
    public void ASaveAtAnyPointCarriesOnExactly()
    {
        var sim = Hut();
        var files = new List<byte[]>();
        for (int i = 0; i <= 160; i++)
        {
            if (i % 8 == 0) files.Add(FireScenes.Save(sim.World));
            FireScenes.Steps(sim, 1);
        }
        Assert.True(sim.Fire.UnitsBurnt > 500);
        byte[] end = FireScenes.Save(sim.World);
        for (int n = 0; n < files.Count; n++)
        {
            var copy = Loaded(files[n]);
            Assert.Equal(files[n], FireScenes.Save(copy.World));
            FireScenes.Steps(copy, 161 - n * 8);
            Assert.True(end.AsSpan().SequenceEqual(FireScenes.Save(copy.World)), $"the save after {n * 8} steps went another way");
        }
    }

    [Fact]
    public void AFileWithFireBringsItBackByItselfAlsoInASimulationMadeAfterwards()
    {
        var sim = Hut();
        FireScenes.Steps(sim, 40);
        byte[] file = FireScenes.Save(sim.World);
        var world = new World(MaterialTables.CreateFlammable(), FireScenes.Defs());
        WorldSerializer.LoadInto(world, new MemoryStream(file));
        var late = new Simulation(world) { WeatherArea = sim.WeatherArea };
        late.Materials.Bounds = sim.Materials.Bounds;
        late.Falling("water").Rate = 2;
        late.Falling("water").PerHit = 5;
        Assert.Equal(sim.Fire.Fires, late.Fire.Fires);
        FireScenes.Steps(sim, 60);
        FireScenes.Steps(late, 60);
        Assert.Equal(FireScenes.Save(sim.World), FireScenes.Save(late.World));
    }

    [Fact]
    public void AFileWithoutTheBlockPutsEverythingOut()
    {
        var field = FireScenes.Field();
        _ = field.Lights; // a light map has a block of its own, which the file is to have as well
        byte[] calm = FireScenes.Save(field.World);
        Assert.DoesNotContain(field.World.CollectState(), b => b.Key == "fire");
        var sim = Hut();
        sim.Lights.Ambient = 0;
        sim.Fire.MaxBurning = 77;
        FireScenes.Steps(sim, 40);
        Assert.True(sim.Lights.Count > 0);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(calm));
        Assert.Equal(0, sim.Fire.AwakeCount);
        Assert.Empty(sim.Fire.FireproofAreas);
        Assert.Equal(FireSim.DefaultMaxBurning, sim.Fire.MaxBurning);
        Assert.Equal(0, sim.Fire.UnitsBurnt);
        Assert.Equal(0, sim.Lights.Count);
        Assert.Equal(calm, FireScenes.Save(sim.World));
    }

    [Fact]
    public void ADamagedBlockChangesNothingOrLoadsWhole()
    {
        var donor = Hut();
        FireScenes.Steps(donor, 30);
        donor.Fire.Extinguish(new Int3(5, 1, 5));
        FireScenes.Steps(donor, 2);
        donor.World.SetFill(new(4, 1, 5), donor.World.Materials.Id("snow"), 100); // something doused but not yet out
        var blocks = donor.World.CollectState();
        byte[] good = blocks.Single(b => b.Key == "fire").Bytes;
        output.WriteLine($"block of {good.Length} bytes");

        var sim = Hut();
        FireScenes.Steps(sim, 10);
        byte[] before = FireScenes.Save(sim.World);
        int refused = 0, taken = 0;

        void Try(byte[] bytes, bool mustFail)
        {
            byte[] file = OldFormats.Write(donor.World, 5, blocks.Select(b => b.Key == "fire" ? (b.Key, b.Version, bytes) : b).ToArray());
            var ex = Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));
            if (ex != null)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.True(before.AsSpan().SequenceEqual(FireScenes.Save(sim.World)), "a refused file changed something");
                refused++;
                return;
            }
            Assert.False(mustFail);
            // What is accepted must run and be loadable again.
            FireScenes.Steps(sim, 2);
            Loaded(FireScenes.Save(sim.World));
            WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
            taken++;
        }

        Try(good, false);
        Assert.Equal(1, taken); // the undamaged one is fine
        for (int cut = 0; cut < good.Length; cut += cut < 80 ? 1 : 37) if (cut > 0) Try(good[..cut], true);
        Try(good.Append((byte)0).ToArray(), true);
        var random = new Random(5);
        for (int n = 0; n < 250; n++)
        {
            byte[] bad = (byte[])good.Clone();
            for (int k = random.Next(1, 4); k > 0; k--) bad[random.Next(bad.Length)] = (byte)(random.Next(3) switch { 0 => 255, 1 => random.Next(256), _ => 128 });
            Try(bad, false);
        }
        output.WriteLine($"{refused} refused, {taken} taken");
        Assert.True(refused > 150);
        // A newer layout is refused as well.
        byte[] newer = OldFormats.Write(donor.World, 5, blocks.Select(b => b.Key == "fire" ? (b.Key, b.Version + 1, b.Bytes) : b).ToArray());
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
    public void RandomPlayWithHandlersThatInterfereStaysSoundAndSavable(int seed)
    {
        var sim = Hut();
        var play = new RandomPlay(sim, seed);
        play.Run(steps: 250, check: file =>
        {
            var copy = Loaded(file);
            Assert.Equal(file, FireScenes.Save(copy.World));
            FireScenes.Steps(copy, 3);
        });
        output.WriteLine($"{play.Events} events, {play.Saves} saves inside handlers, {sim.Fire.UnitsBurnt} units burnt");
        Assert.True(play.Events > 20);

        // From here on without handlers: exactly the same after a load.
        play.Detach();
        var twin = Loaded(FireScenes.Save(sim.World));
        FireScenes.Steps(sim, 60);
        FireScenes.Steps(twin, 60);
        Assert.Equal(FireScenes.Save(sim.World), FireScenes.Save(twin.World));
    }
}

/// <summary>
/// Changes a world at random, from outside and from inside the events that this causes: lights,
/// puts out, builds, tears down, floods, opens doors, moves things. Saves from inside handlers.
/// </summary>
internal sealed class RandomPlay
{
    private readonly Simulation _sim;
    private readonly Random _random;
    private Action<byte[]> _check = _ => { };
    private int _depth;
    private bool _detached;

    public int Events, Saves;

    public RandomPlay(Simulation sim, int seed)
    {
        _sim = sim;
        _random = new Random(seed);
        sim.Fire.Ignited += _ => Interfere();
        sim.Fire.BurntOut += _ => Interfere();
        sim.Fire.Extinguished += (_, _) => Interfere();
        sim.Ice.Cracking += (_, _) => Interfere();
        sim.Ice.Broke += (_, _) => Interfere();
        sim.World.Changed += _ => { if (_random.Next(200) == 0) Interfere(); };
        sim.World.TemperatureChanged += _ => { if (_random.Next(300) == 0) Interfere(); };
        sim.World.GasChanged += _ => { if (_random.Next(300) == 0) Interfere(); };
    }

    public void Detach() => _detached = true;

    public void Interfere()
    {
        if (_detached || _depth > 1) return;
        Events++;
        _depth++;
        try
        {
            if (_random.Next(12) == 0)
            {
                Saves++;
                _check(FireScenes.Save(_sim.World));
            }
            if (_random.Next(2) == 0) Act();
        }
        finally { _depth--; }
    }

    private Int3 Cell() => new(_random.Next(3, 9), _random.Next(1, 5), _random.Next(3, 10));

    public void Act()
    {
        var w = _sim.World;
        var c = Cell();
        ushort Mat(params string[] names)
        {
            string name = names[_random.Next(names.Length)];
            return w.Materials.TryId(name, out ushort id) ? id : (ushort)0;
        }
        switch (_random.Next(w.Materials.CanFreeze ? 23 : 18))
        {
            case 0: case 1: case 2: _sim.Fire.Ignite(c); break;
            case 3: _sim.Fire.Extinguish(c); break;
            case 4: w.SetSolid(c, Mat("wood", "stone", "air", "air"), _random.Next(2) == 0 ? CellShape.Full : CellShape.Slab); break;
            case 5: case 6: w.SetFace(c, (Axis)_random.Next(3), Mat("wood", "cloth", "brick", "air")); break;
            case 7: case 8: w.SetFill(c, Mat("water", "snow", "oil", "coal", "sand", "ice", "air"), (byte)_random.Next(256)); break;
            case 9:
                foreach (var e in w.Entities.All.ToList())
                    if (e.Def.Openable) e.Set(StateKeys.Open, !e.IsOpen);
                break;
            case 10: w.Entities.Spawn("chair", c); break;
            case 11: w.Entities.SpawnOnFace("tapestry", c, _random.Next(2) == 0 ? Axis.X : Axis.Z, (FaceSide)_random.Next(3)); break;
            case 12:
                if (w.Entities.All.Where(e => e.Def.Burn != null).ToList() is { Count: > 0 } things)
                {
                    var thing = things[_random.Next(things.Count)];
                    if (_random.Next(2) == 0) w.Entities.Remove(thing);
                    else if (!thing.Def.FaceMounted) w.Entities.PlaceInCells(thing, c);
                    else w.Entities.Unplace(thing);
                }
                break;
            case 13: w.SetTemperature(c, _random.Next(-100, 900)); break;
            case 14: w.AmbientTemperature = _random.Next(-20, 30); break;
            case 15:
                var box = Box3.Of(c, Cell());
                if (!_sim.Fire.SetFireproof(box) || _random.Next(3) > 0) _sim.Fire.ClearFireproof(box);
                break;
            case 16: _sim.Fire.MaxBurning = _random.Next(3) == 0 ? 4 : 512; break;
            case 18: _sim.Ice.Break(c); break;
            case 19: w.SetFill(c, Mat("water", "ice"), (byte)_random.Next(1, 40)); break;
            case 20:
                if (_sim.Agents.Count > 0) _sim.Teleport(_sim.Agents[_random.Next(_sim.Agents.Count)], c);
                break;
            case 21: _sim.Ice.Freeze(c, _random.Next(1, 300)); break;
            case 22: _sim.Ice.Thaw(c, _random.Next(1, 300)); break;
            case 17: w.SetGas(c, Mat("smoke", "steam"), (byte)_random.Next(256)); break;
        }
    }

    public void Run(int steps, Action<byte[]> check)
    {
        _check = check;
        for (int i = 0; i < steps; i++)
        {
            if (_random.Next(3) == 0) Act();
            FireScenes.Steps(_sim, 1);
        }
    }
}
