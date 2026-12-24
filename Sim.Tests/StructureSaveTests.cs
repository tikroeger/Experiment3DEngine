using Sim;

namespace Sim.Tests;

/// <summary>The structure block: a save continues exactly, mid-collapse included, and a damaged block changes nothing.</summary>
public class StructureSaveTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A brick hall with a wooden roof and a tower on it, snow outside, water inside.</summary>
    private static Simulation Scene(bool populate, int seed = 0)
    {
        var w = new World(MaterialTable.CreateDefault());
        var sim = new Simulation(w);
        var s = sim.Structure;
        if (!populate) return sim;

        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(23, 0, 23), stone);
        for (int i = 4; i <= 14; i++)
        for (int y = 1; y <= 3; y++)
        {
            w.SetFace(new(4, y, i), Axis.X, brick);
            w.SetFace(new(15, y, i), Axis.X, brick);
            w.SetFace(new(i, y, 4), Axis.Z, brick);
            w.SetFace(new(i, y, 15), Axis.Z, brick);
        }
        for (int x = 4; x <= 14; x++)
        for (int z = 4; z <= 14; z++)
            w.SetFace(new(x, 4, z), Axis.Y, wood);
        for (int y = 4; y <= 8; y++) w.SetSolid(new(9, y, 9), brick);
        for (int z = 17; z <= 21; z++)
        for (int x = 2; x <= 20; x++)
            w.SetFill(new(x, 1, z), w.Materials.Id("snow"), (byte)(40 + (x * 7 + z * 13 + seed) % 100));
        w.SetFill(new(6, 1, 6), w.Materials.Id("water"), 220);
        sim.Materials.WakeAll();
        // Things that go down with the roof: a lamp under it, a chest and a key on it.
        w.Entities.SpawnOnFace("lamp", new(7, 4, 7), Axis.Y, FaceSide.Negative);
        w.Entities.SpawnOnFace("lamp", new(12, 4, 12), Axis.Y, FaceSide.Negative);
        w.Entities.Spawn("chest", new(8, 4, 6));
        w.Entities.Spawn("key", new(8, 5, 6));
        w.Entities.SpawnOnFace("door", new(4, 1, 9), Axis.X);

        s.Enabled = true;
        s.CollapseDelay = 7;
        s.MaxCollapsesPerStep = 6;
        s.ProtectBox(new(4, 1, 13), new(5, 3, 14));
        s.Plan(Piece.Block(new(18, 1, 10)), wood, out var first);
        s.Plan(Piece.Face(new(19, 1, 10), Axis.Z), brick, out var second);
        s.Contribute(first!.Id, 100 + seed);
        s.Contribute(second!.Id, 10);
        s.DamageCell(new(9, 5, 9), 30, DamageKind.Dig);
        Configure(sim);
        return sim;
    }

    private static void Configure(Simulation sim)
    {
        sim.WeatherArea = (0, 0, 23, 23, 12);
        sim.Materials.Bounds = (0, 0, 23, 23);
        sim.Snowfall = 2;
    }

    /// <summary>World steps <paramref name="from"/> to <paramref name="to"/>, with the same things done at the same steps.</summary>
    private static void Run(Simulation sim, int from, int to)
    {
        var s = sim.Structure;
        for (int step = from; step < to; step++)
        {
            if (step == 10) s.Explode(new(6, 2, 9), 3, 60);
            if (step == 14)
                for (int i = 4; i <= 14; i++)
                for (int y = 1; y <= 3; y++)
                {
                    s.Remove(Piece.Face(new(4, y, i), Axis.X)); // refused where the cells are protected
                    s.Remove(Piece.Face(new(15, y, i), Axis.X));
                }
            if (step == 30 || step == 50)
                for (int i = 4; i <= 14; i++)
                for (int y = 1; y <= 3; y++)
                    s.Remove(Piece.Face(new(i, y, step == 30 ? 4 : 15), Axis.Z));
            if (step == 45 && s.Blueprints.Count > 0) s.Contribute(s.Blueprints.First().Id, 1000);
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
        }
    }

    [Theory]
    [InlineData(5, 60)]
    [InlineData(12, 80)]   // after the blast: damage on many pieces
    [InlineData(33, 80)]   // pieces waiting to fall
    [InlineData(39, 80)]   // in the middle of a collapse, six pieces a step
    [InlineData(41, 80)]
    [InlineData(55, 60)]
    [InlineData(59, 60)]   // in the middle of the second
    [InlineData(90, 20)]
    public void ASaveTakenAtAnyPointOfACollapseContinuesExactly(int before, int after)
    {
        var straight = Scene(populate: true);
        Run(straight, 0, before + after);

        var first = Scene(populate: true);
        Run(first, 0, before);
        byte[] save = Saved(first.World);
        var resumed = Scene(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Configure(resumed);
        Assert.Equal(save, Saved(resumed.World)); // loading and saving again changes nothing
        Assert.Equal(first.Structure.UnstableCount, resumed.Structure.UnstableCount);
        Assert.Equal(first.Structure.PendingChecks, resumed.Structure.PendingChecks);
        Run(resumed, before, before + after);

        Assert.Equal(straight.Structure.BrokenCount, resumed.Structure.BrokenCount);
        Assert.Equal(straight.Structure.DebrisPlaced, resumed.Structure.DebrisPlaced);
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.True(straight.Structure.BrokenCount > 0 || before + after < 10);
    }

    [Fact]
    public void TheSceneReallyIsSavedMidCollapse()
    {
        var sim = Scene(populate: true);
        var s = sim.Structure;
        int collapses = 0;
        var stepsWithCollapses = new HashSet<long>();
        s.Broken += e =>
        {
            if (e.Cause != BreakCause.Collapse) return;
            collapses++;
            stepsWithCollapses.Add(s.StepCount);
        };
        Run(sim, 0, 33);
        Assert.True(s.UnstableCount > 0);
        Assert.True(s.DamagedCount > 0);
        Assert.Equal(12, s.ProtectedCount);
        Run(sim, 33, 40);
        Assert.True(s.UnstableCount > 0 && collapses > 0, $"unstable {s.UnstableCount}, collapses {collapses}");
        Run(sim, 40, 60);
        Assert.True(s.UnstableCount > 0);
        Run(sim, 60, 140);
        Assert.True(collapses > 60, $"{collapses} collapses");
        Assert.True(stepsWithCollapses.Count >= 10);
        Assert.Single(s.Blueprints);
        Assert.True(s.Idle);
        Assert.True(s.EntitiesUnseated >= 4, $"{s.EntitiesUnseated} entities unseated");
        Assert.All(sim.World.Entities.All, e => Assert.NotEqual(EntityPlacement.Face, e.Placement));
    }

    [Fact]
    public void EverythingInTheBlockComesBack()
    {
        var first = Scene(populate: true, seed: 3);
        Run(first, 0, 33);
        var a = first.Structure;
        a.GroundY = 2;

        // Loaded into a bare world first: the block waits for its owner.
        var world = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(world, new MemoryStream(Saved(first.World)));
        Assert.Equal(Saved(first.World), Saved(world));
        var b = new Simulation(world).Structure;

        Assert.True(b.Enabled);
        Assert.Equal((7, 6, 2), (b.CollapseDelay, b.MaxCollapsesPerStep, b.GroundY));
        Assert.Equal(a.StepCount, b.StepCount);
        Assert.Equal((a.BrokenCount, a.DebrisPlaced, a.DebrisLost, a.FillDestroyed), (b.BrokenCount, b.DebrisPlaced, b.DebrisLost, b.FillDestroyed));
        Assert.Equal(a.ProtectedCount, b.ProtectedCount);
        Assert.True(b.IsProtectedCell(new(5, 2, 13)));
        Assert.False(b.IsProtectedCell(new(6, 2, 13)));
        Assert.True(a.DamagedCount > 0 && a.UnstableCount > 0);
        Assert.Equal(a.DamagedCount, b.DamagedCount);
        Assert.Equal(a.DamageAt(Piece.Block(new(9, 5, 9))), b.DamageAt(Piece.Block(new(9, 5, 9))));
        Assert.Equal(a.UnstableCount, b.UnstableCount);
        Assert.Equal(a.PendingChecks, b.PendingChecks);
        Assert.Equal(a.Blueprints.Select(x => (x.Id, x.Piece, x.Material, x.Shape, x.Required, x.Progress, x.Blocked)),
            b.Blueprints.Select(x => (x.Id, x.Piece, x.Material, x.Shape, x.Required, x.Progress, x.Blocked)));
        Assert.Equal(2, b.Blueprints.Count);
        b.Plan(Piece.Block(new(20, 1, 2)), world.Materials.Id("wood"), out var next);
        Assert.Equal(3, next!.Id); // numbers go on where they were
    }

    [Fact]
    public void AnOlderSaveWithoutTheBlockClearsWhatWasThere()
    {
        var plain = new World(MaterialTable.CreateDefault());
        plain.SetSolidBox(new(0, 0, 0), new(5, 0, 5), plain.Materials.Id("stone"));
        byte[] save = Saved(plain); // no structure block in it

        var sim = Scene(populate: true);
        Run(sim, 0, 33);
        var s = sim.Structure;
        Assert.True(s.UnstableCount > 0 && s.DamagedCount > 0 && s.ProtectedCount > 0);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
        Assert.Equal((0, 0, 0, 0, 0), (s.UnstableCount, s.DamagedCount, s.ProtectedCount, s.PendingChecks, s.Blueprints.Count));
        Assert.Equal(0, s.BrokenCount);
        Run(sim, 33, 60);
        Assert.Equal(0, s.BrokenCount);
    }

    // ---- damaged blocks ----

    private static byte[] Block(Simulation sim) =>
        sim.World.CollectState().Single(b => b.Key == StructureSim.StateKey).Bytes;

    private static readonly Lazy<Simulation> Donor = new(() =>
    {
        var donor = Scene(populate: true, seed: 5);
        Run(donor, 0, 34);
        return donor;
    });

    /// <summary>A valid file of another game, with its structure block replaced.</summary>
    private static byte[] FileWithBlock(byte[] bytes, int version = StructureSim.StateVersion)
    {
        var donor = Donor.Value;
        (string Key, int Version, byte[] Bytes)[] blocks;
        lock (donor)
            blocks = donor.World.CollectState().Where(b => b.Key != StructureSim.StateKey)
                .Append((StructureSim.StateKey, version, bytes)).ToArray();
        lock (donor) return OldFormats.Write(donor.World, 5, blocks);
    }

    private static void AssertLoadFailsAndChangesNothing(byte[] file)
    {
        var sim = Scene(populate: true);
        var twin = Scene(populate: true);
        Run(sim, 0, 33);
        Run(twin, 0, 33);
        byte[] before = Saved(sim.World);
        Assert.Equal(before, Saved(twin.World));
        sim.World.TakeDirtyKinds();

        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));

        Assert.Equal(before, Saved(sim.World));
        Assert.Empty(sim.World.TakeDirtyKinds());
        Assert.Equal(twin.Structure.UnstableCount, sim.Structure.UnstableCount);
        Run(sim, 33, 80);
        Run(twin, 33, 80);
        Assert.Equal(Saved(twin.World), Saved(sim.World)); // and the collapse goes on as if nothing had been tried
    }

    [Fact]
    public void TheFixtureIsAGoodFileUntilItsBlockIsDamaged()
    {
        var donor = Donor.Value;
        byte[] good = FileWithBlock(Block(donor));
        var sim = Scene(populate: true);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(good));
        Assert.Equal(Saved(donor.World), Saved(sim.World));
        Assert.True(Block(donor).Length > 300);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(53)]
    [InlineData(54)]
    [InlineData(80)]
    [InlineData(200)]
    [InlineData(-1)]
    [InlineData(-9)]
    [InlineData(-30)]
    public void ABlockCutShortChangesNothing(int cut)
    {
        var donor = Donor.Value;
        byte[] block = Block(donor);
        int length = cut >= 0 ? cut : block.Length + cut;
        AssertLoadFailsAndChangesNothing(FileWithBlock(block[..length]));
    }

    [Fact]
    public void ABlockCutAtEveryLengthIsRefused()
    {
        var donor = Donor.Value;
        byte[] block = Block(donor);
        var world = new World(MaterialTable.CreateDefault());
        var s = new StructureSim(world) { Enabled = true };
        s.Protect(new(1, 2, 3));
        for (int length = 0; length < block.Length; length += length < 120 ? 1 : 5)
        {
            byte[] file = FileWithBlock(block[..length]);
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(world, new MemoryStream(file)));
            if (length % 10 == 0) Assert.True(s.Enabled && s.IsProtectedCell(new(1, 2, 3)) && world.Chunks.Count == 0);
        }
    }

    [Fact]
    public void ABlockWithBytesAfterItsEndOrFromANewerProgramChangesNothing()
    {
        var donor = Donor.Value;
        byte[] block = Block(donor);
        AssertLoadFailsAndChangesNothing(FileWithBlock(block.Append((byte)0).ToArray()));
        AssertLoadFailsAndChangesNothing(FileWithBlock(block, StructureSim.StateVersion + 1));
    }

    /// <summary>A block written by hand, field by field, so single fields can be spoilt.</summary>
    private static byte[] HandBlock(Action<Fields>? spoil = null)
    {
        var f = new Fields();
        spoil?.Invoke(f);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, System.Text.Encoding.UTF8);
        w.Write(f.Flags); w.Write(f.Ground); w.Write(f.Delay); w.Write(f.Budget); w.Write(f.Step);
        w.Write(f.Placed); w.Write(0L); w.Write(0L); w.Write(f.Broken); w.Write(0L);
        w.Write(f.Names.Length);
        foreach (string name in f.Names) w.Write(name);
        w.Write(f.Chunks.Length);
        foreach (var (cc, word) in f.Chunks)
        {
            w.Write(cc.X); w.Write(cc.Y); w.Write(cc.Z);
            w.Write(word);
            for (int i = 1; i < Chunk.Volume / 64; i++) w.Write(0UL);
        }
        w.Write(f.DamageCount ?? f.Damage.Length);
        foreach (var (key, part, name, shape, amount) in f.Damage) { w.Write(key); w.Write(part); w.Write(name); w.Write(shape); w.Write(amount); }
        w.Write(f.Pending.Length);
        foreach (var (key, part) in f.Pending) { w.Write(key); w.Write(part); }
        w.Write(f.Unstable.Length);
        foreach (var (key, part, due) in f.Unstable) { w.Write(key); w.Write(part); w.Write(due); }
        w.Write(f.NextBlueprint);
        w.Write(f.Blueprints.Length);
        foreach (var (id, key, part, name, shape, required, progress, blocked) in f.Blueprints)
        {
            w.Write(id); w.Write(key); w.Write(part); w.Write(name); w.Write(shape); w.Write(required); w.Write(progress); w.Write(blocked);
        }
        w.Flush();
        return ms.ToArray();
    }

    private static long Key(int x, int y, int z) => CellKey.Pack(new Int3(x, y, z));

    /// <summary>The fields of a block of layout 1, written by hand (layout 2 adds the waiting explosions at the end; see StructureChainTests).</summary>
    private sealed class Fields
    {
        public byte Flags = 3;
        public int Ground = 0, Delay = 5, Budget = 24, NextBlueprint = 4;
        public long Step = 40, Placed = 510, Broken = 2;
        public string[] Names = { "brick", "wood" };
        public (Int3, ulong)[] Chunks = { (new(0, 0, 0), 5UL), (new(1, 0, 0), 1UL) };
        public int? DamageCount;
        public (long, byte, int, byte, int)[] Damage = { (Key(4, 1, 4), 1, 0, 0, 7), (Key(9, 5, 9), 0, 0, 0, 30) };
        public (long, byte)[] Pending = { (Key(4, 4, 4), 2), (Key(5, 4, 4), 2) };
        public (long, byte, long)[] Unstable = { (Key(6, 4, 4), 2, 43L) };
        public (int, long, byte, int, byte, int, int, byte)[] Blueprints =
        {
            (1, Key(18, 1, 10), 0, 1, 1, 127, 100, 0),
            (3, Key(19, 1, 10), 3, 0, 0, 63, 63, (byte)BuildResult.AgentInTheWay),
        };
    }

    [Fact]
    public void TheHandWrittenBlockLoads()
    {
        var sim = Scene(populate: true);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(FileWithBlock(HandBlock(), 1)));
        var s = sim.Structure;
        Assert.Equal((true, 0, 40L, 3, 2, 2, 1), (s.Enabled, s.GroundY, s.StepCount, s.ProtectedCount, s.DamagedCount, s.PendingChecks, s.UnstableCount));
        Assert.Equal(BuildResult.AgentInTheWay, s.GetBlueprint(3)!.Blocked);
        Assert.Equal(CellShape.Slab, s.GetBlueprint(1)!.Shape);
        Assert.False(s.Idle);
    }

    public static TheoryData<string> Spoilers() => new(SpoilerTable.Keys);

    private static readonly Dictionary<string, Action<Fields>> SpoilerTable = new()
    {
        ["unknown flags"] = f => f.Flags = 4,
        ["ground level without its flag"] = f => { f.Flags = 1; f.Ground = 3; },
        ["negative delay"] = f => f.Delay = -1,
        ["no budget"] = f => f.Budget = 0,
        ["negative step"] = f => f.Step = -1,
        ["negative counter"] = f => f.Broken = -5,
        ["unknown material"] = f => f.Names = new[] { "brick", "unobtainium" },
        ["a material that is no solid"] = f => f.Names = new[] { "brick", "snow" },
        ["air as a material"] = f => f.Names = new[] { "air", "wood" },
        ["protected chunks out of order"] = f => f.Chunks = new[] { (new Int3(1, 0, 0), 1UL), (new Int3(0, 0, 0), 1UL) },
        ["the same protected chunk twice"] = f => f.Chunks = new[] { (new Int3(0, 0, 0), 1UL), (new Int3(0, 0, 0), 1UL) },
        ["an empty protected chunk"] = f => f.Chunks = new[] { (new Int3(0, 0, 0), 0UL) },
        ["a damage count beyond the data"] = f => f.DamageCount = int.MaxValue,
        ["a negative damage count"] = f => f.DamageCount = -1,
        ["one damage record too few"] = f => f.DamageCount = 1,
        ["damage out of order"] = f => Array.Reverse(f.Damage),
        ["the same piece damaged twice"] = f => f.Damage[1] = f.Damage[0],
        ["a part that does not exist"] = f => f.Damage[0].Item2 = 4,
        ["a cell that does not exist"] = f => f.Damage[0].Item1 = -1,
        ["a material outside the list"] = f => f.Damage[0].Item3 = 2,
        ["a negative material"] = f => f.Damage[0].Item3 = -1,
        ["a shape that does not exist"] = f => f.Damage[1].Item4 = 2,
        ["a thin wall as a half block"] = f => f.Damage[0].Item4 = 1,
        ["no damage in a damage record"] = f => f.Damage[0].Item5 = 0,
        ["checks out of order"] = f => Array.Reverse(f.Pending),
        ["a check of a part that does not exist"] = f => f.Pending[0].Item2 = 9,
        ["a collapse before time began"] = f => f.Unstable[0].Item3 = -1,
        ["a collapse in the far future"] = f => f.Unstable[0].Item3 = long.MaxValue,
        ["collapses with support off"] = f => { f.Flags = 0; },
        ["a blueprint numbered beyond the counter"] = f => f.NextBlueprint = 3,
        ["a blueprint counter of nought"] = f => f.NextBlueprint = 0,
        ["blueprints out of order"] = f => Array.Reverse(f.Blueprints),
        ["two blueprints for one piece"] = f => { f.Blueprints[1].Item2 = f.Blueprints[0].Item2; f.Blueprints[1].Item3 = 0; },
        ["a blueprint asking for nothing"] = f => { f.Blueprints[0].Item6 = 0; f.Blueprints[0].Item7 = 0; },
        ["more brought than asked for"] = f => f.Blueprints[0].Item7 = 128,
        ["negative progress"] = f => f.Blueprints[0].Item7 = -1,
        ["blocked before it is complete"] = f => f.Blueprints[0].Item8 = (byte)BuildResult.FillInTheWay,
        ["complete and not blocked"] = f => f.Blueprints[1].Item8 = 0,
        ["blocked for a reason that does not exist"] = f => f.Blueprints[1].Item8 = 200,
        ["a blueprint for a half wall"] = f => f.Blueprints[1].Item5 = 1,
    };

    [Theory]
    [MemberData(nameof(Spoilers))]
    public void ABlockWithOneBadFieldChangesNothing(string what)
    {
        AssertLoadFailsAndChangesNothing(FileWithBlock(HandBlock(SpoilerTable[what]), 1));
    }

    [Fact]
    public void RandomDamageNeverGetsHalfWayIn()
    {
        var donor = Donor.Value;
        byte[] block = Block(donor);
        var rng = new Random(12345);
        var sim = Scene(populate: true);
        Run(sim, 0, 33);
        int refused = 0;
        for (int round = 0; round < 150; round++)
        {
            byte[] bad = (byte[])block.Clone();
            int flips = 1 + rng.Next(3);
            for (int i = 0; i < flips; i++) bad[rng.Next(bad.Length)] ^= (byte)(1 << rng.Next(8));
            byte[] before = Saved(sim.World);
            try
            {
                WorldSerializer.LoadInto(sim.World, new MemoryStream(FileWithBlock(bad)));
            }
            catch (InvalidDataException)
            {
                refused++;
                Assert.Equal(before, Saved(sim.World));
                continue;
            }
            // It passed every check, so it is a state the simulation can live with: it must run on.
            Run(sim, 0, 3);
        }
        Assert.True(refused > 15, $"only {refused} of 150 refused");
    }
}
