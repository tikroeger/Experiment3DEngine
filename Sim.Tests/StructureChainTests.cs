using Sim;

namespace Sim.Tests;

/// <summary>
/// Explosions asked for inside another explosion wait for the next step, in the order asked,
/// so many a step, and are saved while they wait.
/// </summary>
public class StructureChainTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private sealed class Yard
    {
        public readonly World World = new(MaterialTable.CreateDefault());
        public readonly StructureSim S;
        public readonly List<(long Step, Int3 Centre)> WentOff = new();
        public readonly ushort Glass;

        /// <summary>A stone yard. A "barrel" is a glass block; the only game code is: a barrel broken by a blast explodes.</summary>
        public Yard()
        {
            World.SetSolidBox(new(0, 0, 0), new(47, 0, 23), World.Materials.Id("stone"));
            Glass = World.Materials.Id("glass");
            S = new StructureSim(World);
            S.Broken += e =>
            {
                if (e.Material == Glass && !e.Piece.IsFace && e.Kind == DamageKind.Blast && e.Cause == BreakCause.Damage)
                    S.Explode(e.Piece.Cell, 4, 400);
            };
            S.Exploded += e => WentOff.Add((S.StepCount, e.Centre));
        }

        public void Barrel(int x, int z) => World.SetSolid(new(x, 1, z), Glass);

        /// <summary>A row of barrels three cells apart, a brick wall beside it that takes damage, and a ring of barrels round the last one.</summary>
        public Yard Laid()
        {
            for (int i = 0; i < 6; i++) Barrel(4 + 3 * i, 4);
            for (int x = 2; x <= 24; x++) World.SetFace(new(x, 1, 6), Axis.Z, World.Materials.Id("brick"));
            // Round the last barrel of the row (19, 4): five more, all reached by its blast at once.
            Barrel(21, 2); Barrel(22, 4); Barrel(21, 3); Barrel(19, 2); Barrel(17, 2);
            return this;
        }
    }

    [Fact]
    public void AChainOfBarrelsGoesOffOneStepAfterAnotherWithoutBookkeepingInTheGame()
    {
        var yard = new Yard();
        for (int i = 0; i < 6; i++) yard.Barrel(4 + 3 * i, 4);
        var s = yard.S;

        s.Explode(new(4, 2, 4), 3, 400); // above the first barrel
        Assert.Equal(new[] { (0L, new Int3(4, 2, 4)) }, yard.WentOff);
        Assert.Equal(new[] { (new Int3(4, 1, 4), 4, 400) }, s.QueuedExplosions); // the barrel waits
        Assert.False(s.Idle);
        Assert.Equal(yard.Glass, yard.World.GetSolid(new(7, 1, 4)));

        for (int i = 0; i < 10; i++) s.Step();
        var expected = new List<(long, Int3)> { (0, new(4, 2, 4)) };
        for (int i = 0; i < 6; i++) expected.Add((i + 1, new(4 + 3 * i, 1, 4)));
        Assert.Equal(expected, yard.WentOff);
        Assert.Empty(s.QueuedExplosions);
        Assert.True(s.Idle);
        for (int i = 0; i < 6; i++) Assert.Equal(MaterialTable.Air, yard.World.GetSolid(new(4 + 3 * i, 1, 4)));
    }

    [Fact]
    public void OnlySoManyGoOffInOneStepAndTheRestWaitInTheOrderAsked()
    {
        var yard = new Yard();
        var s = yard.S;
        s.MaxExplosionsPerStep = 2;
        // Far apart, so none sets off another.
        var asked = new List<Int3>();
        for (int i = 0; i < 5; i++)
        {
            asked.Add(new(5 + 9 * (4 - i), 1, 12)); // asked in an order that is not the order of the cells
            s.QueueExplosion(asked[i], 2, 100);
        }
        Assert.Empty(yard.WentOff);

        s.Step();
        Assert.Equal(new[] { (1L, asked[0]), (1L, asked[1]) }, yard.WentOff);
        Assert.Equal(3, s.QueuedExplosions.Count);
        s.Step();
        s.Step();
        Assert.Equal(new[] { (1L, asked[0]), (1L, asked[1]), (2L, asked[2]), (2L, asked[3]), (3L, asked[4]) }, yard.WentOff);
        Assert.True(s.Idle);

        Assert.Throws<ArgumentOutOfRangeException>(() => s.MaxExplosionsPerStep = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.QueueExplosion(default, StructureSim.MaxBlastRadius + 1, 5));
        s.QueueExplosion(default, 3, 0); // no power: nothing to wait for
        Assert.Empty(s.QueuedExplosions);
    }

    [Fact]
    public void WhatAnExplosionOfThisStepAsksForWaitsForTheNextEvenWithRoomLeft()
    {
        var yard = new Yard().Laid();
        var s = yard.S;
        s.MaxExplosionsPerStep = 3;
        s.Explode(new(4, 2, 4), 3, 400);
        var perStep = new List<int>();
        for (int i = 0; i < 12; i++)
        {
            int before = yard.WentOff.Count;
            s.Step();
            perStep.Add(yard.WentOff.Count - before);
        }
        // The row, one a step; the ring round its end is reached by the last two, and goes off three a step at most.
        Assert.Equal(new[] { 1, 1, 1, 1, 1 }, perStep.Take(5));
        Assert.All(perStep, n => Assert.InRange(n, 0, 3));
        Assert.Contains(3, perStep);
        Assert.Equal(1 + 11, yard.WentOff.Count); // each barrel exactly once
        Assert.True(s.Idle);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void AChainContinuesExactlyAcrossASaveInTheMiddleOfIt(int before)
    {
        const int total = 14;
        Yard Start()
        {
            var yard = new Yard().Laid();
            yard.S.MaxExplosionsPerStep = 2;
            yard.S.Explode(new(4, 2, 4), 3, 400);
            return yard;
        }
        var straight = Start();
        for (int i = 0; i < total; i++) straight.S.Step();
        Assert.True(straight.S.Idle);
        Assert.Equal(12, straight.WentOff.Count);

        var first = Start();
        for (int i = 0; i < before; i++) first.S.Step();
        Assert.NotEmpty(first.S.QueuedExplosions); // in the middle of the chain
        byte[] save = Saved(first.World);

        var resumed = new Yard(); // the game's handler again, nothing else
        resumed.S.MaxExplosionsPerStep = 9; // the file's setting replaces this
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Assert.Equal(2, resumed.S.MaxExplosionsPerStep);
        Assert.Equal(first.S.QueuedExplosions, resumed.S.QueuedExplosions);
        Assert.Equal(save, Saved(resumed.World));
        for (int i = before; i < total; i++) resumed.S.Step();

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.Equal(straight.WentOff.Skip(first.WentOff.Count), resumed.WentOff);

        // A file without the block leaves nothing waiting.
        WorldSerializer.LoadInto(first.World, new MemoryStream(Saved(new World(MaterialTable.CreateDefault()))));
        Assert.Empty(first.S.QueuedExplosions);
    }

    [Fact]
    public void ABlockOfTheFirstLayoutStillLoadsAndDamagedQueuesFailTheLoad()
    {
        var yard = new Yard().Laid();
        yard.S.Explode(new(4, 2, 4), 3, 400);
        yard.S.Step();
        var blocks = yard.World.CollectState().ToArray();
        int at = Array.FindIndex(blocks, b => b.Key == StructureSim.StateKey);
        byte[] whole = blocks[at].Bytes;
        Assert.Equal(2, blocks[at].Version);
        Assert.Single(yard.S.QueuedExplosions);
        const int entry = 17, tail = 8 + entry; // the cap, the count, one explosion

        byte[] File(byte[] bytes, int version)
        {
            var copy = blocks.ToArray();
            copy[at] = (StructureSim.StateKey, version, bytes);
            return OldFormats.Write(yard.World, 5, copy);
        }

        // Layout 1 ended before the queue.
        var old = new Yard();
        WorldSerializer.LoadInto(old.World, new MemoryStream(File(whole[..^tail], 1)));
        Assert.Empty(old.S.QueuedExplosions);
        Assert.Equal(4, old.S.MaxExplosionsPerStep);
        Assert.Equal(yard.S.DamagedCount, old.S.DamagedCount);
        Assert.Equal(yard.S.BrokenCount, old.S.BrokenCount);

        void Fails(byte[] bytes)
        {
            var target = new Yard().Laid();
            target.S.QueueExplosion(new(30, 1, 12), 2, 50);
            byte[] was = Saved(target.World);
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(target.World, new MemoryStream(File(bytes, 2))));
            Assert.Equal(was, Saved(target.World));
        }
        byte[] With(int offsetFromEnd, params byte[] value)
        {
            var copy = (byte[])whole.Clone();
            value.CopyTo(copy, copy.Length - offsetFromEnd);
            return copy;
        }
        Fails(whole[..^1]);                              // cut short
        Fails(whole[..^entry]);                          // an explosion missing
        Fails(whole.Append((byte)0).ToArray());          // too long
        Fails(With(tail, 0, 0, 0, 0));                   // a cap of 0
        Fails(With(entry + 4, 2, 0, 0, 0));              // two announced, one there
        Fails(With(entry + 4, 255, 255, 255, 255));      // a negative count
        Fails(With(5, 0));                               // radius 0
        Fails(With(5, StructureSim.MaxBlastRadius + 1)); // radius too large
        Fails(With(4, 0, 0, 0, 0));                      // no power
        Fails(With(4, 255, 255, 255, 255));              // negative power
    }
}
