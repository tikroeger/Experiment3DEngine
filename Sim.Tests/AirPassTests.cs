using Sim;

namespace Sim.Tests;

/// <summary>
/// Heat and gas are worked out row by row and chunk by chunk, with a work list kept as bits.
/// None of that may show in what comes out.
/// </summary>
public class AirPassTests
{
    /// <summary>A table of its own, so that no change to the materials of the games touches these tests.</summary>
    private static MaterialTable Table()
    {
        var t = new MaterialTable();
        t.Add(new("rock", MaterialKind.Solid, 0, 0, 0) { Conductivity = 3 });
        t.Add(new("metal", MaterialKind.Solid, 0, 0, 0) { Conductivity = 200 });
        t.Add(new("cork", MaterialKind.Solid, 0, 0, 0) { Conductivity = 0 });
        t.Add(new("broth", MaterialKind.Liquid, 0, 0, 0) { Boil = new(100, "vapour", Units: 1, Yield: 8, Rate: 8) { LatentC = 30 } });
        t.Add(new("wax", MaterialKind.Granular, 0, 0, 0) { Melt = new(50, "broth", Units: 4, Yield: 3, Rate: 20) });
        t.Add(new("vapour", MaterialKind.Gas, 0, 0, 0) { Buoyancy = 60, Dissipation = 24, Condense = new(60, "broth", Units: 8, Yield: 1, Rate: 1) });
        t.Add(new("damp", MaterialKind.Gas, 0, 0, 0) { Buoyancy = -80, Decay = 3 });
        t.Add(new("fog", MaterialKind.Gas, 0, 0, 0));
        return t;
    }

    private static EntityDefTable Entities()
    {
        var t = new EntityDefTable();
        t.Add(new EntityDef("gate") { FaceMounted = true, Size = new(1, 2, 1), BlocksMovement = true, GasPassage = 4, HeatConductivity = 3, Openable = true, PassableWhenOpen = true });
        t.Add(new EntityDef("grate") { FaceMounted = true, BlocksMovement = true, GasPassage = 90, HeatConductivity = 20 });
        return t;
    }

    /// <summary>
    /// Everything that has a say in how heat and gas move, across the borders of chunks and
    /// with chunks missing in between: the checksum is what the first version of these
    /// simulations gave, cell by cell. If the rules are changed on purpose it changes too; if
    /// they are only made faster, then saves would no longer play on as they did.
    /// </summary>
    [Fact]
    public void AMixedSceneComesOutAsItAlwaysHas() => Assert.Equal(0x773e0a3ec7e0bdf4UL, MixedScene());

    private static ulong MixedScene()
    {
        var w = new World(Table(), Entities()) { AmbientTemperature = 5 };
        ushort Id(string name) => w.Materials.Id(name);
        var o = new Int3(-21, 12, -9); // the scene lies across chunk borders in every direction
        Int3 At(int x, int y, int z) => o + new Int3(x, y, z);
        w.SetSolidBox(At(0, 0, 0), At(33, 0, 27), Id("rock"));
        // A far corner: most chunks before it do not exist. On the way there gas and heat in the last
        // layers of a chunk each create several more at once (the cork keeps them from doing so one
        // after the other by way of the cells before): the order in which they come to be is part of a save.
        w.SetSolid(new(39, 36, 41), Id("rock"));
        w.SetSolid(new(39, 20, 8), Id("rock"));
        foreach (var axis in new[] { Axis.X, Axis.Z }) w.SetFace(new(32, 31, 15), axis, Id("cork"));
        w.SetGas(new(32, 31, 15), Id("fog"), 255);
        w.SetSolid(new(39, 4, -25), Id("rock"));
        foreach (var axis in new[] { Axis.X, Axis.Y }) w.SetFace(new(32, 15, -17), axis, Id("cork"));
        w.SetTemperature(new(32, 15, -17), 500);
        // Two rooms side by side with a gate between them, a roof with a grate and a hole.
        for (int y = 1; y <= 5; y++)
        for (int i = 0; i < 12; i++)
        {
            foreach (int x in new[] { 3, 15, 27 })
                if (x != 15 || i != 5 || y > 2) w.SetFace(At(x, y, 4 + i), Axis.X, Id(x == 15 ? "metal" : "rock"));
            foreach (int z in new[] { 4, 16 })
                for (int x = 3; x < 27; x += 12) w.SetFace(At(x + i, y, z), Axis.Z, Id("rock"));
        }
        for (int x = 3; x < 27; x++)
        for (int z = 4; z < 16; z++)
            if ((x, z) is not ((8, 8) or (20, 9))) w.SetFace(At(x, 6, z), Axis.Y, Id("rock"));
        var gate = w.Entities.Create("gate");
        Assert.True(w.Entities.PlaceOnFace(gate, At(15, 1, 9), Axis.X));
        Assert.True(w.Entities.PlaceOnFace(w.Entities.Create("grate"), At(8, 6, 8), Axis.Y));
        w.SetSolid(At(10, 1, 7), Id("rock"), CellShape.Slab);
        w.SetSolid(At(22, 4, 10), Id("rock"), CellShape.Slab);
        w.SetSolidBox(At(6, 1, 12), At(8, 3, 13), Id("metal"));
        // Fill up to the brim, on both sides of a border too: gas can leave such cells, not enter them.
        for (int x = 17; x < 25; x++)
        for (int z = 6; z < 14; z++) w.SetFill(At(x, 1, z), Id(x < 21 ? "wax" : "broth"), (byte)(x % 2 == 0 || x == 21 ? 255 : 130)); // x = 21 is the first of its chunk
        for (int x = 16; x < 21; x++) w.SetGas(At(x, 1, 5 + x % 3 * 3), Id("fog"), 250);

        var air = new Atmosphere(w);
        air.Gas.Bounds = (o.X + 2, o.Z, 45, 45);
        air.Thermal.SetSource(At(22, 2, 10), 400, 60);
        air.Thermal.SetSource(At(5, 2, 6), -60);
        air.Gas.SetEmitter(At(6, 1, 6), Id("fog"), 90);
        air.Gas.SetEmitter(At(30, 9, 20), Id("vapour"), 40); // in the open
        for (int x = 4; x < 9; x++) w.SetGas(At(x, 2, 9), Id("damp"), 200);
        w.SetGas(At(2, 1, 2), Id("fog"), 255); // at the edge of what is simulated

        ulong sum = 14695981039346656037;
        void Mix(int v) => sum = (sum ^ (uint)v) * 1099511628211;
        w.Changed += c => { Mix(c.X); Mix(c.Y); Mix(c.Z); };
        for (int step = 0; step < 160; step++)
        {
            if (step % 40 == 20) gate.Set(StateKeys.Open, !gate.IsOpen);
            if (step == 50) w.SetFace(At(27, 2, 8), Axis.X, 0);
            if (step == 70) w.AmbientTemperature = 30;
            if (step == 90) w.SetSolid(At(18, 2, 8), Id("rock"));
            if (step == 110) w.SetSolid(At(-30, 2, 3), Id("rock")); // the world grows
            if (step == 120) air.Thermal.RemoveSource(At(22, 2, 10));
            air.Step();
            Mix(air.Thermal.ActiveCount);
            Mix(air.Gas.ActiveCount);
        }
        foreach (var (cc, chunk) in w.Chunks) // in the order they came to be
        {
            Mix(cc.X); Mix(cc.Y); Mix(cc.Z);
            if (chunk.Temp is { } temp) foreach (short t in temp) Mix(t);
            foreach (byte f in chunk.FillAmt) Mix(f);
            foreach (var layer in chunk.Gas ?? Array.Empty<GasLayer>())
            {
                Mix(layer.Mat);
                foreach (ushort a in layer.Amt) Mix(a);
            }
        }
        return sum;
    }

    /// <summary>
    /// A cell at the edge of the world changes while there is nothing beyond it. Then something is
    /// built out there, and it changes again before the next step: now the cell beyond has to be
    /// queued, in the game that went on as in one that was loaded, whose list knows nothing of the first time.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWorldThatGrowsAtItsEdgeGoesOnAsALoadedOne(bool gas)
    {
        var w = new World(Table());
        ushort rock = w.Materials.Id("rock"), fog = w.Materials.Id("fog");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), rock);
        var air = new Atmosphere(w);
        void Change(World world, int n)
        {
            if (gas) world.AddGas(new(0, 2, 6), fog, 50 * n);
            else world.SetTemperature(new(0, 2, 6), 100 * n);
        }
        Change(w, 1);
        w.SetSolid(new(-3, 0, 3), rock);

        var loaded = new World(Table());
        var loadedAir = new Atmosphere(loaded);
        WorldSerializer.LoadInto(loaded, new MemoryStream(Saved(w)));
        Change(w, 2);
        Change(loaded, 2);
        for (int i = 0; i < 6; i++) { air.Step(); loadedAir.Step(); }
        Assert.Equal(Saved(w), Saved(loaded));
    }

    private static byte[] Saved(World w)
    {
        using var file = new MemoryStream();
        WorldSerializer.Save(w, file);
        return file.ToArray();
    }

    /// <summary>Marking a row at once is the same as marking its cells one by one, and the list comes out in the order of the cells' keys.</summary>
    [Fact]
    public void TheWorkListIsInOrderAndHoldsEachCellOnce()
    {
        var w = new World(Table());
        ushort rock = w.Materials.Id("rock");
        w.SetSolid(new(-20, -20, -20), rock);
        w.SetSolid(new(40, 20, 40), rock);
        var single = new ActiveFront(w, gas: true);
        var rows = new ActiveFront(w, gas: false);
        var expected = new SortedSet<long>();
        uint random = 12345;
        int Next(int below) { random = random * 1664525 + 1013904223; return (int)(random >> 8) % below; }
        for (int round = 0; round < 3; round++)
        {
            for (int n = 0; n < 200; n++)
            {
                var c = new Int3(Next(60) - 20, Next(40) - 20, Next(60) - 20) is var p ? new Int3(p.X & ~15, p.Y, p.Z) : default;
                uint bits = (uint)Next(65536);
                if (single.ChunkFor(c) is not { } chunk) continue;
                rows.MarkRow(chunk, World.LocalIndex(c) >> Chunk.Bits, bits);
                for (int lx = 0; lx < 16; lx++)
                {
                    if ((bits >> lx & 1) == 0) continue;
                    var cell = new Int3(c.X + lx, c.Y, c.Z);
                    single.MarkChanged(cell);
                    foreach (var q in new[] { cell, cell + new Int3(-1, 0, 0), cell + Int3.Down, cell + new Int3(0, 0, -1) })
                        if (w.InExtent(q)) expected.Add(CellKey.Pack(q));
                }
            }
            Assert.Equal(expected, single.Snapshot());
            Assert.Equal(expected, rows.Snapshot());
            Assert.Equal(expected.Count, single.Count);
            foreach (var front in new[] { single, rows })
            {
                var looked = new List<long>();
                foreach (var row in front.Begin())
                    for (int lx = 0; lx < 16; lx++)
                        if ((row.Cells >> lx & 1) != 0) looked.Add(CellKey.Pack(World.CellAt(row.Chunk.Place, (row.Row << Chunk.Bits) + lx)));
                Assert.Equal(expected, looked);
                Assert.True(front.Empty);
            }
            expected.Clear();
        }
    }

    /// <summary>Each chunk knows the ones beside it, whatever order they came in, also after a load.</summary>
    [Fact]
    public void ChunksKnowTheirNeighbours()
    {
        var w = new World(Table());
        ushort rock = w.Materials.Id("rock");
        foreach (var c in new Int3[] { new(1, 1, 1), new(1, 1, 0), new(0, 1, 1), new(2, 1, 1), new(1, 0, 1), new(1, 1, 2), new(1, 2, 1), new(-3, 0, 0) })
            w.SetSolid(new(c.X * 16, c.Y * 16, c.Z * 16), rock);
        Check(w);
        var loaded = new World(Table());
        loaded.SetSolid(new(16, 48, 16), rock); // gone after the load
        WorldSerializer.LoadInto(loaded, new MemoryStream(Saved(w)));
        Check(loaded);

        static void Check(World w)
        {
            foreach (var (cc, chunk) in w.Chunks)
            {
                Assert.Equal(cc, chunk.Place);
                Assert.Same(w.ChunkAt(cc + new Int3(1, 0, 0)), chunk.East);
                Assert.Same(w.ChunkAt(cc + new Int3(-1, 0, 0)), chunk.West);
                Assert.Same(w.ChunkAt(cc + new Int3(0, 1, 0)), chunk.Above);
                Assert.Same(w.ChunkAt(cc + new Int3(0, -1, 0)), chunk.Below);
                Assert.Same(w.ChunkAt(cc + new Int3(0, 0, 1)), chunk.South);
                Assert.Same(w.ChunkAt(cc + new Int3(0, 0, -1)), chunk.North);
            }
        }
    }

    /// <summary>
    /// After a load nothing of the old world may stay in memory: not in the work lists, which were
    /// longer once than in the last step before the load, not by way of chunks that know their
    /// neighbours, not as layers of gas or as columns under the sky.
    /// </summary>
    [Fact]
    public void ALoadLetsGoOfTheOldWorld()
    {
        var small = new World(Table());
        small.SetSolid(new(200, 0, 200), small.Materials.Id("rock"));
        byte[] file = Saved(small);

        var w = new World(Table());
        var sim = new Simulation(w);
        var (old, one) = BusyThenQuiet(sim);
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var held = old.Where(o => o.Thing.IsAlive).GroupBy(o => o.What).Select(g => $"{g.Count()} {g.Key}");
        Assert.Equal("", string.Join(", ", held));
        GC.KeepAlive(one); // a view that has not noticed yet still holds this chunk, but none of the others
        GC.KeepAlive(sim);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (List<(string What, WeakReference Thing)> Old, Chunk One) BusyThenQuiet(Simulation sim)
    {
        var w = sim.World;
        ushort rock = w.Materials.Id("rock"), fog = w.Materials.Id("fog");
        w.SetSolidBox(new(0, 0, 0), new(63, 0, 63), rock);
        w.SetSolid(new(0, 20, 0), rock);
        for (int x = 0; x < 64; x += 3)
        for (int z = 0; z < 64; z += 3)
        {
            w.SetGas(new(x, 2, z), fog, 200);
            w.SetTemperature(new(x, 3, z), 90);
        }
        for (int i = 0; i < 10; i++) sim.Step();
        // From now on only a corner has anything to do, and the lists are short.
        foreach (var chunk in w.Chunks.Values.ToList())
            for (int i = 0; i < Chunk.Volume; i++)
            {
                var c = World.CellAt(chunk.Place, i);
                w.SetGas(c, fog, 0);
                w.SetTemperature(c, w.AmbientTemperature);
            }
        for (int i = 0; i < 60; i++) sim.Step();
        w.SetGas(new(35, 2, 35), fog, 200);
        w.SetTemperature(new(35, 2, 35), 90);
        for (int i = 0; i < 3; i++) sim.Step();
        Assert.True(sim.Air.Gas.ActiveCount > 0 && sim.Air.Thermal.ActiveCount > 0);

        var old = new List<(string, WeakReference)>();
        var one = w.Chunks.Values.First();
        foreach (var chunk in w.Chunks.Values)
        {
            if (chunk == one) continue;
            old.Add(("chunks", new(chunk)));
            foreach (var layer in chunk.Gas ?? Array.Empty<GasLayer>()) old.Add(("layers of gas", new(layer)));
            if (chunk.Cover != null && chunk.Place is not { X: 0, Z: 0 }) old.Add(("columns under the sky", new(chunk.Cover)));
        }
        Assert.Equal(3, old.Select(o => o.Item1).Distinct().Count());
        return (old, one);
    }

    [Fact]
    public void SteadyHeatAndGasAllocateNothing()
    {
        var w = new World(Table()) { AmbientTemperature = 10 };
        ushort rock = w.Materials.Id("rock"), fog = w.Materials.Id("fog");
        w.SetSolidBox(new(0, 0, 0), new(40, 12, 40), rock);
        w.SetSolidBox(new(1, 1, 1), new(39, 11, 39), 0);
        var air = new Atmosphere(w);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 100; i++) air.Step(); })); // nothing there at all

        for (int x = 1; x < 40; x++)
        for (int z = 1; z < 40; z++) w.SetGas(new(x, 3, z), fog, 90);
        air.Thermal.SetSource(new(20, 2, 20), 200);
        air.Gas.SetEmitter(new(5, 2, 5), fog, 1);
        for (int i = 0; i < 800; i++) air.Step();
        Assert.True(air.Gas.ActiveCount > 0 && air.Thermal.ActiveCount > 0);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 20; i++) air.Step(); }));
    }

    /// <summary>The cover over a column is remembered, and follows whatever is built or torn down.</summary>
    [Fact]
    public void TheSkyIsAlwaysAsTheColumnSays()
    {
        var w = new World(Table());
        ushort rock = w.Materials.Id("rock");
        uint random = 99;
        int Next(int below) { random = random * 1664525 + 1013904223; return (int)(random >> 8) % below; }
        for (int n = 0; n < 1500; n++)
        {
            var c = new Int3(Next(4) * 9 - 18, Next(40) - 20, Next(4) * 9 - 18);
            switch (Next(4))
            {
                case 0: w.SetSolid(c, rock, Next(2) == 0 ? CellShape.Slab : CellShape.Full); break;
                case 1: w.SetFace(c, Axis.Y, rock); break;
                case 2: w.SetSolid(c, 0); break;
                case 3: w.SetFace(c, Axis.Y, 0); break;
            }
            var asked = new Int3(Next(4) * 9 - 18, Next(44) - 22, Next(4) * 9 - 18);
            bool open = true;
            for (int y = asked.Y + 1; y < 40; y++) open &= w.CoverAt(new(asked.X, y, asked.Z)) == ColumnCover.None;
            open &= w.CoverAt(asked) != ColumnCover.Block;
            Assert.Equal(open, w.IsExposedToSky(asked));
        }
    }
}
