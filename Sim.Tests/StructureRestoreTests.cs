using Sim;

namespace Sim.Tests;

/// <summary>
/// A file that holds the structure block brings the system back by itself, at the same place
/// in the step, whether the game mentions it or not; and a collapse keeps to the world's clock
/// in turn-based mode.
/// </summary>
public class StructureRestoreTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A wooden deck of 9 × 9 on four brick walls, snow falling on it; one wall after another is taken away.</summary>
    private static Simulation Build()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(19, 0, 19), stone);
        for (int i = 5; i <= 13; i++)
        for (int y = 1; y <= 2; y++)
        {
            w.SetFace(new(5, y, i), Axis.X, brick);
            w.SetFace(new(14, y, i), Axis.X, brick);
            w.SetFace(new(i, y, 5), Axis.Z, brick);
            w.SetFace(new(i, y, 14), Axis.Z, brick);
        }
        for (int x = 5; x <= 13; x++)
        for (int z = 5; z <= 13; z++)
            w.SetFace(new(x, 3, z), Axis.Y, wood);
        w.SetSolid(new(9, 3, 9), brick);
        w.Entities.Spawn("chest", new(7, 3, 7));
        var sim = new Simulation(w);
        Configure(sim);
        var s = sim.Structure;
        s.Enabled = true;
        s.MaxCollapsesPerStep = 5;
        s.DamageCell(new(9, 3, 9), 50, DamageKind.Dig);
        // Three walls go at once: the deck hangs on the fourth, and what is more than six cells out is doomed.
        for (int i = 5; i <= 13; i++)
        for (int y = 1; y <= 2; y++)
        {
            s.Remove(Piece.Face(new(5, y, i), Axis.X));
            s.Remove(Piece.Face(new(i, y, 5), Axis.Z));
            s.Remove(Piece.Face(new(i, y, 14), Axis.Z));
        }
        return sim;
    }

    /// <summary>What a game sets again after loading. It never mentions the structure.</summary>
    private static void Configure(Simulation sim)
    {
        sim.WeatherArea = (0, 0, 19, 19, 10);
        sim.Materials.Bounds = (0, 0, 19, 19);
        sim.Snowfall = 2;
    }

    private static void Ticks(Simulation sim, int n)
    {
        for (int i = 0; i < n; i++) sim.Step();
    }

    private static void AssertMidCollapse(Simulation sim)
    {
        var s = sim.Structure;
        Assert.True(s.BrokenCount > 0 && s.UnstableCount > 0, $"broken {s.BrokenCount}, unstable {s.UnstableCount}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALoaderThatNeverMentionsTheStructureContinuesTheCollapseExactly(bool worldLoadedFirst)
    {
        const int before = 44, after = 200;
        var straight = Build();
        Ticks(straight, before + after);

        var first = Build();
        Ticks(first, before);
        AssertMidCollapse(first);
        byte[] save = Saved(first.World);

        Simulation resumed;
        if (worldLoadedFirst)
        {
            var world = new World(MaterialTable.CreateDefault());
            WorldSerializer.LoadInto(world, new MemoryStream(save));
            resumed = new Simulation(world);
        }
        else
        {
            resumed = new Simulation(new World(MaterialTable.CreateDefault()));
            Assert.Empty(resumed.SystemsIn(StepPhase.AfterWorld));
            WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        }
        Configure(resumed);
        Assert.Equal(new[] { "structure" }, resumed.SystemsIn(StepPhase.AfterWorld)); // it is back, unasked
        Assert.Equal(save, Saved(resumed.World));
        Ticks(resumed, after);

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.True(resumed.Structure.BrokenCount > first.Structure.BrokenCount);
        Assert.Equal(straight.Structure.BrokenCount, resumed.Structure.BrokenCount);
        Assert.True(resumed.Structure.Idle);
    }

    [Fact]
    public void AGameWithoutStructureGetsNoneFromAFileWithoutTheBlock()
    {
        var plain = new Simulation(new World(MaterialTable.CreateDefault()));
        plain.World.SetSolidBox(new(0, 0, 0), new(5, 0, 5), plain.World.Materials.Id("stone"));
        Ticks(plain, 30);
        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        WorldSerializer.LoadInto(sim.World, new MemoryStream(Saved(plain.World)));
        Assert.Empty(sim.SystemsIn(StepPhase.AfterWorld));
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == StructureSim.StateKey);
    }

    [Theory]
    [InlineData(0)] // the game adds its system, then uses the structure
    [InlineData(1)] // the other way round
    [InlineData(2)] // the game adds its system and a load brings the structure
    [InlineData(3)] // a load brings the structure, then the game adds its system
    public void TheStructureRunsAtTheSamePlaceInTheStepHoweverItCameToBe(int how)
    {
        byte[] save;
        {
            var first = Build();
            Ticks(first, 44);
            save = Saved(first.World);
        }

        // A game's own system in the same phase with the same order number: it sees, each world
        // step, how many pieces had fallen by the time it ran.
        var seen = new List<long>();
        Simulation sim;
        void AddProbe(Simulation to) => to.AddSystem("probe", StepPhase.AfterWorld, 0, _ => seen.Add(to.Structure.BrokenCount));

        switch (how)
        {
            case 0:
                sim = new Simulation(new World(MaterialTable.CreateDefault()));
                AddProbe(sim);
                _ = sim.Structure;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
                break;
            case 1:
                sim = new Simulation(new World(MaterialTable.CreateDefault()));
                _ = sim.Structure;
                AddProbe(sim);
                WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
                break;
            case 2:
                sim = new Simulation(new World(MaterialTable.CreateDefault()));
                AddProbe(sim);
                WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
                break;
            default:
                sim = new Simulation(new World(MaterialTable.CreateDefault()));
                WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
                AddProbe(sim);
                break;
        }
        Configure(sim);
        Assert.Equal(new[] { "structure", "probe" }, sim.SystemsIn(StepPhase.AfterWorld));

        long brokenBefore = sim.Structure.BrokenCount;
        var after = new List<long>();
        for (int step = 0; step < 30; step++)
        {
            Ticks(sim, Simulation.MaterialInterval);
            after.Add(sim.Structure.BrokenCount);
        }
        // The probe always ran after the structure: it saw each step's collapses in that same step.
        Assert.Equal(after, seen);
        Assert.True(after[^1] > brokenBefore);
        Assert.Equal(Reference.Value, Saved(sim.World));
    }

    /// <summary>The same 44 + 180 ticks without a break and without a probe.</summary>
    private static readonly Lazy<byte[]> Reference = new(() =>
    {
        var straight = Build();
        Ticks(straight, 44 + 30 * Simulation.MaterialInterval);
        return Saved(straight.World);
    });

    [Fact]
    public void ABadStructureBlockFailsTheLoadBeforeAnythingChangesEvenWhenNobodyOwnsIt()
    {
        var donor = Build();
        Ticks(donor, 44);
        var blocks = donor.World.CollectState().ToArray();
        for (int i = 0; i < blocks.Length; i++)
            if (blocks[i].Key == StructureSim.StateKey) blocks[i].Bytes = blocks[i].Bytes[..^3];
        byte[] bad = OldFormats.Write(donor.World, 5, blocks);

        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        sim.World.SetSolidBox(new(0, 0, 0), new(5, 0, 5), sim.World.Materials.Id("stone"));
        Configure(sim);
        Ticks(sim, 60);
        byte[] before = Saved(sim.World);
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(bad)));
        Assert.Equal(before, Saved(sim.World));
        Assert.Empty(sim.SystemsIn(StepPhase.AfterWorld));
    }

    // ---- turn-based mode ----

    private static Simulation TurnScene()
    {
        var sim = Build();
        sim.Snowfall = 0;
        sim.Spawn("walker", new(2, 1, 2));
        sim.EnterTurnMode();
        return sim;
    }

    /// <summary>The walker walks a little each round and ends its turn; in between the player thinks for a while.</summary>
    private static void Rounds(Simulation sim, int from, int to)
    {
        var walker = sim.Agents[0];
        for (int round = from; round < to; round++)
        {
            Ticks(sim, 25); // thinking
            sim.OrderMove(walker, new(2 + (round + 1) % 2 * 3, 1, 2));
            for (int i = 0; i < 400 && sim.ActionInProgress; i++) sim.Step();
            sim.EndTurn(); // the world settles before the next round
        }
    }

    [Fact]
    public void InTurnBasedModeACollapseWaitsWhileThePlayerThinksAndGoesOnWithActionsAndBetweenRounds()
    {
        var sim = TurnScene();
        var s = sim.Structure;
        var walker = sim.Agents[0];
        Ticks(sim, 600); // ten seconds of thinking
        Assert.Equal(0, s.StepCount);
        Assert.Equal(0, s.UnstableCount); // not even looked at yet
        Assert.True(s.PendingChecks > 0);
        long broken = s.BrokenCount;

        // Somebody acts: the world's clock runs, and the structure with it.
        sim.OrderMove(walker, new(3, 1, 2));
        for (int i = 0; i < 400 && sim.ActionInProgress; i++) sim.Step();
        long acted = s.StepCount;
        Assert.True(acted > 0);
        Assert.True(s.UnstableCount > 0); // found, and waiting out its delay

        // Thinking again: nothing moves.
        long fallen = s.BrokenCount;
        Ticks(sim, 600);
        Assert.Equal(acted, s.StepCount);
        Assert.Equal(fallen, s.BrokenCount);

        // Between two rounds the world settles, and the collapse goes on with it, one step for each world step.
        sim.EndTurn();
        Assert.Equal(acted + sim.RoundSettleSteps, s.StepCount);
        Assert.True(s.BrokenCount > fallen, "nothing fell while the world settled");

        // And the next round waits again.
        long settled = s.StepCount; fallen = s.BrokenCount;
        Ticks(sim, 600);
        Assert.Equal(settled, s.StepCount);
        Assert.Equal(fallen, s.BrokenCount);

        Rounds(sim, 1, 6);
        Assert.True(s.BrokenCount > broken + 10, $"{s.BrokenCount - broken} pieces fell");
    }

    /// <summary>The reviewer's case: a small tower cut at its foot in turn-based mode, nobody moving at all.</summary>
    [Fact]
    public void ACollapseWaitsWhileThePlayerThinks()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        sim.Spawn("a", new(9, 1, 9));
        var s = sim.Structure;
        s.Enabled = true;
        ushort wood = w.Materials.Id("wood");
        for (int y = 1; y < 4; y++) s.Place(Piece.Block(new(3, y, 3)), wood);
        s.Place(Piece.Block(new(4, 3, 3)), wood);
        Ticks(sim, 60);
        sim.EnterTurnMode();
        s.Remove(Piece.Block(new(3, 1, 3)));

        Ticks(sim, 600);
        Assert.Equal(0, s.BrokenCount); // nothing fell during thinking
        for (int k = 0; k < 6; k++)
        {
            sim.EndTurn();
            Ticks(sim, 30);
        }
        Assert.Equal(3, s.BrokenCount); // the world settles between rounds, and the tower comes down with it
        Assert.True(s.Idle);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void InTurnBasedModeACollapseContinuesExactlyAcrossASave(int before)
    {
        const int total = 8;
        var straight = TurnScene();
        Rounds(straight, 0, total);

        var first = TurnScene();
        Rounds(first, 0, before);
        byte[] save = Saved(first.World);
        var resumed = new Simulation(new World(MaterialTable.CreateDefault()));
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Configure(resumed);
        resumed.Snowfall = 0;
        Assert.Equal(TimeMode.TurnBased, resumed.Mode);
        Assert.Equal(save, Saved(resumed.World));
        Rounds(resumed, before, total);

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.True(straight.Structure.BrokenCount > first.Structure.BrokenCount || first.Structure.UnstableCount == 0);
        Assert.True(straight.Structure.BrokenCount > 10);
    }
}
