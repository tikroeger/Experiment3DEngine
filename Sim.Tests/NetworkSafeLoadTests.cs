using System.Text;
using Sim;

namespace Sim.Tests;

/// <summary>
/// The networks block of a world file: a bad one fails the load and changes nothing, and one
/// that only does not match the game's catalog never stops the simulation from stepping.
/// </summary>
public class NetworkSafeLoadTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static void Load(World w, byte[] file) => WorldSerializer.LoadInto(w, new MemoryStream(file));

    private static byte[] Bytes(NetworkSim net)
    {
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        net.Write(w);
        w.Flush();
        return ms.ToArray();
    }

    private static readonly NetworkNodeDef Source = new("source", 12, NetworkPortDef.Out("water", 1));
    private static readonly NetworkNodeDef Outlet = new("outlet", 5, NetworkPortDef.In("water", 1), NetworkPortDef.Outlet("water", 1));
    private static readonly NetworkNodeDef Radiator = new("radiator", 1, NetworkPortDef.In("water", 1)) { HeatsTo = 60 };

    private static void Define(NetworkCatalog c, bool pipes = true, bool nodes = true)
    {
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        if (pipes) c.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 40, LeakRate = 9 });
        if (!nodes) return;
        c.AddNode(Source);
        c.AddNode(Outlet);
        c.AddNode(Radiator);
    }

    private static void Configure(Simulation s)
    {
        s.WeatherArea = (-12, -12, 12, 12, 9);
        s.Materials.Bounds = (-12, -12, 12, 12);
        s.Snowfall = 4;
    }

    /// <summary>Snow, weather, a fire, smoke, and a leaking water pipe with a source, an outlet and a radiator.</summary>
    private static Simulation Scene(int seed, int steps)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(-12, -2, -12), new(12, 0, 12), stone);
        for (int x = -10; x < -5; x++)
        for (int z = -10; z < 10; z++)
            w.SetFill(new(x, 1, z), snow, (byte)(40 + (x * 31 + z * 17 + seed * 7 & 127)));
        var s = new Simulation(w);
        Configure(s);
        Define(s.Networks.Catalog);
        s.Air.Thermal.SetSource(new(-1, 1, 0), 200 + seed);
        s.Air.Gas.SetEmitter(new(1, 1, 1), w.Materials.Id("smoke"), 30);
        var n = s.Networks;
        ushort pipe = n.Catalog.KindId("pipe");
        for (int x = -9; x <= 9; x++) n.AddSegment(new(x, 6, 2), pipe);
        n.AddNode(Source, new(-9, 6, 2));
        n.AddNode(Outlet, new(9, 6, 2));
        n.AddNode(Radiator, new(0, 6, 2));
        Run(s, 0, steps);
        return s;
    }

    private static void Run(Simulation s, int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            // A pipe breaks, leaving two networks, open ends and a free id; later it is mended one cell along.
            if (i == 15) s.Networks.DestroySegment(new(3, 6, 2), 0);
            if (i == 25) s.Networks.DestroySegment(new(-4, 6, 2), 0);
            if (i == 30) s.Networks.AddSegment(new(3, 6, 2), 0);
            for (int k = 0; k < Simulation.MaterialInterval; k++) s.Step();
        }
    }

    private static (int Version, byte[] Bytes) Block(World w)
    {
        var (_, version, bytes) = w.CollectState().Single(b => b.Key == NetworkSim.StateKey);
        return (version, bytes);
    }

    /// <summary>The file of <paramref name="donor"/> with its networks block replaced.</summary>
    private static byte[] FileWithBlock(World donor, int version, byte[] bytes) =>
        OldFormats.Write(donor, 5, donor.CollectState().Where(b => b.Key != NetworkSim.StateKey).Append((NetworkSim.StateKey, version, bytes)).ToArray());

    /// <summary>The same state in the first layout: an inner version number in front, kinds without their media.</summary>
    private static byte[] FirstLayout(byte[] block)
    {
        using var r = new BinaryReader(new MemoryStream(block), Encoding.UTF8);
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write(2);
        w.Write(r.ReadInt64());
        int kinds = r.ReadInt32();
        w.Write(kinds);
        for (int i = 0; i < kinds; i++)
        {
            w.Write(r.ReadString());
            r.ReadString();
        }
        w.Write(r.ReadBytes(block.Length));
        w.Flush();
        return ms.ToArray();
    }

    private static void AssertLoadFailsAndChangesNothing(byte[] file)
    {
        var sim = Scene(1, 40);
        var twin = Scene(1, 40);
        byte[] before = Saved(sim.World);
        Assert.Equal(before, Saved(twin.World));

        Assert.Throws<InvalidDataException>(() => Load(sim.World, file));

        Assert.Equal(before, Saved(sim.World));
        Assert.False(sim.Networks.HasPendingState);
        Assert.Equal(Bytes(twin.Networks), Bytes(sim.Networks));
        Assert.Equal(twin.Tick, sim.Tick);
        Run(sim, 40, 100); // every step runs: nothing is left behind that throws later
        Run(twin, 40, 100);
        Assert.Equal(twin.Networks.Tick, sim.Networks.Tick);
        Assert.Equal(Saved(twin.World), Saved(sim.World)); // and it carries on exactly as if nothing had been tried
    }

    [Fact]
    public void TheBlockIsWrittenWithTheLayoutVersion()
    {
        var donor = Scene(3, 40);
        var (version, bytes) = Block(donor.World);
        Assert.Equal(NetworkSim.SaveVersion, version);
        Assert.Equal(Bytes(donor.Networks)[4..], bytes); // a stream of its own is the same with the number in front
        Assert.True(donor.Networks.NetworkCount >= 2 && donor.Networks.Held("water") > 0);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("cut in half")]
    [InlineData("one byte short")]
    [InlineData("too long")]
    [InlineData("a count that lies")]
    [InlineData("newer block")]
    [InlineData("block version 2")]
    [InlineData("first layout with a newer inner number")]
    [InlineData("first layout cut")]
    [InlineData("first layout too long")]
    [InlineData("this layout marked as the first")]
    [InlineData("a segment in a network that is not there")]
    public void ADamagedNetworksBlockFailsTheLoadAndChangesNothing(string how)
    {
        var donor = Scene(3, 40);
        byte[] good = Block(donor.World).Bytes, first = FirstLayout(good);
        int version = NetworkSim.SaveVersion;
        byte[] bad;
        switch (how)
        {
            case "empty": bad = Array.Empty<byte>(); break;
            case "cut in half": bad = good[..(good.Length / 2)]; break;
            case "one byte short": bad = good[..^1]; break;
            case "too long": bad = good.Append((byte)0).ToArray(); break;
            case "a count that lies":
                bad = (byte[])good.Clone();
                BitConverter.GetBytes(int.MaxValue).CopyTo(bad, 8); // the number of kinds, after the step counter
                break;
            case "newer block": bad = good; version++; break;
            case "block version 2": bad = good; version = 2; break;
            case "first layout with a newer inner number":
                bad = (byte[])first.Clone();
                BitConverter.GetBytes(3).CopyTo(bad, 0);
                version = 1;
                break;
            case "first layout cut": bad = first[..(first.Length / 2)]; version = 1; break;
            case "first layout too long": bad = first.Append((byte)0).ToArray(); version = 1; break;
            case "this layout marked as the first": bad = good; version = 1; break;
            default:
            {
                // Structure that reads to the last byte and still cannot be: found by its place after the kinds and ledgers.
                var net = new NetworkSim();
                Define(net.Catalog);
                net.AddSegment(new(0, 0, 0), 0);
                bad = Bytes(net)[4..];
                BitConverter.GetBytes(7).CopyTo(bad, bad.Length - 4 - 4 - 4 - 4 - 9 - 4 - 4); // the segment's network id
                break;
            }
        }
        AssertLoadFailsAndChangesNothing(FileWithBlock(donor.World, version, bad));
    }

    [Fact]
    public void ABlockInTheFirstLayoutStillLoadsAndContinuesExactly()
    {
        var first = Scene(2, 40);
        byte[] file = FileWithBlock(first.World, 1, FirstLayout(Block(first.World).Bytes));

        var resumed = new Simulation(new World(MaterialTable.CreateDefault()));
        Load(resumed.World, file);
        Configure(resumed);
        Define(resumed.Networks.Catalog);
        Assert.True(resumed.Networks.HasPendingState);
        resumed.Networks.LoadPendingState();
        Assert.Null(resumed.Networks.LoadProblem);
        Assert.Equal(Bytes(first.Networks), Bytes(resumed.Networks));

        Run(first, 40, 90);
        Run(resumed, 40, 90);
        Assert.Equal(Saved(first.World), Saved(resumed.World));

        // On a stream of its own the first layout starts with its number, 2.
        var alone = new NetworkSim();
        Define(alone.Catalog);
        alone.Read(new BinaryReader(new MemoryStream(FirstLayout(Block(first.World).Bytes))));
        Assert.Equal(Bytes(first.Networks), Bytes(alone));
    }

    [Fact]
    public void ASaveContinuesExactlyThroughTheCheckedBlock()
    {
        var straight = Scene(4, 100);
        var first = Scene(4, 40);
        byte[] save = Saved(first.World);

        var resumed = new Simulation(new World(MaterialTable.CreateDefault()));
        Load(resumed.World, save);
        Configure(resumed);
        Assert.Equal(save, Saved(resumed.World)); // a block still waiting is handed on as it is
        Define(resumed.Networks.Catalog);
        Run(resumed, 40, 100); // read by the first step
        Assert.False(resumed.Networks.HasPendingState);
        Assert.Equal(Bytes(straight.Networks), Bytes(resumed.Networks));
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Theory]
    [InlineData(false, false, false)] // the game defines nothing at all
    [InlineData(false, true, false)]  // the machines, but not the pipes
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]   // the pipes, but not the machines
    public void ABlockThatDoesNotMatchTheCatalogLoadsAndNeverStopsTheSimulation(bool pipes, bool nodes, bool askFirst)
    {
        var donor = Scene(3, 40);
        var from = donor.Networks;
        long held = from.Held("water"), spilled = from.Ledger("water").Spilled;
        Assert.True(held > 0);

        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        Load(sim.World, Saved(donor.World));
        Configure(sim);
        Define(sim.Networks.Catalog, pipes, nodes);
        var net = sim.Networks;
        if (askFirst) net.LoadPendingState();

        long tick = sim.Tick;
        byte[] cells = Saved(sim.World);
        for (int i = 0; i < 60 * Simulation.MaterialInterval; i++) sim.Step(); // must not throw
        Assert.Equal(tick + 60 * Simulation.MaterialInterval, sim.Tick);
        Assert.NotEqual(cells, Saved(sim.World)); // materials, heat and gas went on
        Assert.Equal(from.Tick + 60, net.Tick);

        Assert.False(net.HasPendingState);
        Assert.Null(net.LoadProblem);
        Assert.Equal(pipes ? 0 : from.SegmentCount, net.SegmentsDroppedOnRead);
        Assert.Equal(pipes ? from.SegmentCount : 0, net.SegmentCount);
        Assert.Equal(nodes ? 0 : from.Nodes.Count, net.NodesDroppedOnRead);
        Assert.Equal(nodes ? from.Nodes.Count : 0, net.Nodes.Count);
        if (!pipes && !nodes)
        {
            // Everything the pipes and machines held is accounted for.
            Assert.Equal(0, net.Held("water"));
            Assert.Equal(spilled + held, net.Ledger("water").Spilled);
        }
        Assert.True(net.Ledger("water").Spilled > spilled);

        // What is left saves and loads like any other state, and can be built on.
        var again = new Simulation(new World(MaterialTable.CreateDefault()));
        Load(again.World, Saved(sim.World));
        Define(again.Networks.Catalog);
        again.Networks.LoadPendingState();
        Assert.Equal(net.SegmentCount, again.Networks.SegmentCount);
        Assert.True(again.Networks.AddSegment(new(0, 9, 0), 0));
        for (int i = 0; i < 20; i++) again.Step();
    }

    /// <summary>
    /// Every byte of a save damaged in turn. Either the damage is found, and nothing is replaced,
    /// or what was read is a state the simulation can step, save and load again.
    /// </summary>
    [Fact]
    public void WhateverByteIsDamagedReadingFailsCleanlyOrGivesAStateThatSteps()
    {
        byte[] good = Bytes(Scene(3, 40).Networks);
        int rejected = 0, accepted = 0;
        foreach (byte flip in new byte[] { 0x01, 0x80, 0xFF })
        for (int at = 0; at < good.Length; at++)
        {
            byte[] bad = (byte[])good.Clone();
            bad[at] ^= flip;
            var net = new NetworkSim();
            Define(net.Catalog);
            net.AddSegment(new(5, 5, 5), 0);
            byte[] before = Bytes(net);
            var ex = Record.Exception(() => net.Read(new BinaryReader(new MemoryStream(bad))));
            if (ex != null)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.Equal(before, Bytes(net));
                rejected++;
                continue;
            }
            accepted++;
            Assert.Null(net.LoadProblem);
            for (int i = 0; i < 5; i++) net.Step();
            var copy = new NetworkSim();
            Define(copy.Catalog);
            copy.Read(new BinaryReader(new MemoryStream(Bytes(net))));
            Assert.Equal(Bytes(net), Bytes(copy));
        }
        Assert.True(rejected > good.Length && accepted > 0, $"rejected {rejected}, accepted {accepted} of {3 * good.Length}");
    }

    /// <summary>The same inside a world file, where a state that is accepted is stepped with the world around it.</summary>
    [Fact]
    public void ADamagedByteInAWorldFileFailsTheLoadOrLeavesAWorldThatSteps()
    {
        var donor = Scene(3, 40);
        byte[] good = Block(donor.World).Bytes;
        var random = new Random(11);
        int failed = 0;
        for (int n = 0; n < 60; n++)
        {
            byte[] bad = (byte[])good.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            var sim = Scene(1, 5);
            byte[] before = Saved(sim.World);
            var ex = Record.Exception(() => Load(sim.World, FileWithBlock(donor.World, NetworkSim.SaveVersion, bad)));
            if (ex != null)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.Equal(before, Saved(sim.World));
                failed++;
            }
            long tick = sim.Tick;
            for (int i = 0; i < 20 * Simulation.MaterialInterval; i++) sim.Step();
            Assert.Equal(tick + 20 * Simulation.MaterialInterval, sim.Tick);
            Assert.Null(sim.Networks.LoadProblem);
        }
        Assert.True(failed > 0);
    }

    // Not a matter of the networks: World.AttachState, called while a load is being committed,
    // hands over the block of the file before. Passes with the fix to Sim/WorldState.cs that is
    // being made on foundation/load-fixes; remove the Skip once that is on main.
    [Fact(Skip = "Needs the World.AttachState fix from foundation/load-fixes")]
    public void NetworksFirstUsedInAReloadedHandlerAreTheNewFiles()
    {
        var one = Scene(1, 10);
        var two = Scene(2, 0);
        for (int x = -9; x <= 9; x++) two.Networks.AddSegment(new(x, 8, 8), 0);
        Run(two, 0, 10);

        var w = new World(MaterialTable.CreateDefault());
        var sim = new Simulation(w);
        int calls = 0;
        Load(w, Saved(one.World));
        w.Reloaded += () => { if (calls++ == 0) Define(sim.Networks.Catalog); }; // e.g. a view that draws the pipes of whatever was loaded
        Load(w, Saved(two.World));
        sim.Networks.LoadPendingState();
        Assert.Equal(two.Networks.SegmentCount, sim.Networks.SegmentCount);
        Assert.Equal(Bytes(two.Networks), Bytes(sim.Networks));
    }
}
