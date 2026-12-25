using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>A game saved by a handler while noises are made or heard goes on exactly, though everybody is walking about.</summary>
public class SavedWhileHearingTests
{
    private const int Size = 26;

    private static readonly NpcArchetype[] Kinds =
    {
        new()
        {
            Name = "guard", ShoutLoudness = 14, Tells = new Telling { AtOnce = true, ShoutLoudness = 12 }, ThinkInterval = 4,
            Senses = new SenseConfig { ViewRange = 9, FovRadians = 3, HearingThreshold = 0 },
            Behaviours = new Behaviour[] { new Wander(), new Investigate(), new Pursue() },
        },
        new()
        {
            Name = "dog", ThinkInterval = 3, Senses = new SenseConfig { ViewRange = 5, FovRadians = 2, HearingThreshold = 0 },
            Behaviours = new Behaviour[] { new Wander(), new Investigate() },
        },
    };

    private static Simulation Make(int seed, bool full)
    {
        var w = new World(MaterialTable.CreateDefault());
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs((ulong)seed + 1);
        foreach (var kind in Kinds) npcs.Register(kind);
        if (!full) return sim;
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        for (int z = 0; z < Size; z++)
            if (z % 9 != 4) for (int y = 1; y <= 3; y++) w.SetFace(new(13, y, z), Axis.X, w.Materials.Id("brick"));
        w.SetFill(new(4, 1, 4), w.Materials.Id("sand"), 200); // so that the world has something to do in its steps
        sim.Factions.Define("guards");
        sim.Factions.Set(1, 0, Relation.Hostile);
        var r = new Random(seed);
        for (int i = 0; i < 9; i++)
        {
            var a = sim.Spawn("n" + i, new(r.Next(Size), 1, r.Next(Size)));
            a.Team = i < 7 ? 1 : 0;
            if (i < 7) npcs.Add(a, Kinds[i % 2]);
        }
        return sim;
    }

    /// <summary>What the game does before a step, the same in both games.</summary>
    private static void Play(Simulation sim, int seed, int t)
    {
        var r = new Random(seed * 10_000 + t);
        foreach (var a in sim.Agents)
            if (a.Team == 0 && !a.Moving && (sim.Mode == TimeMode.RealTime || sim.ActiveAgent == a))
            {
                sim.OrderMove(a, new(r.Next(Size), 1, r.Next(Size)));
                if (!a.Moving && sim.Mode == TimeMode.TurnBased) sim.EndTurn();
            }
        for (int i = r.Next(12) == 0 ? 6 : 0; i > 0; i--) // more at once than are heard in one step
            sim.EmitNoise(new Vec3d(r.Next(Size) + 0.5, 1.5, r.Next(Size) + 0.5), 6 + r.Next(25), r.Next(2) == 0 ? null : sim.Agents[r.Next(9)]);
    }

    private static void Listen(Simulation sim, Action<string> on)
    {
        var npcs = sim.Npcs!;
        npcs.NoiseHeard += (a, n, loud) => on($"{a.Id} hears {n.Kind} {loud}");
        npcs.AlertChanged += (a, _, now) => on($"{a.Id} is {now}");
        npcs.TargetSighted += (a, who, told) => on($"{a.Id} sights {who.Id} {told}");
        npcs.TargetSpotted += (a, who) => on($"{a.Id} spots {who.Id}");
        npcs.StimulusNoticed += (a, c, _) => on($"{a.Id} notices {c}");
        sim.NoiseEmitted += n => on($"{n.Kind} of {n.Source?.Id}");
    }

    /// <summary>
    /// At every step somewhere in the hearing or the footsteps a file is saved. One step later
    /// the loaded game has told the rest of what the unbroken one told, and is the same to the last byte.
    /// </summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TheLoadedGameHearsTheRestFromWhereEverybodyStood(bool turns)
    {
        int compared = 0, sighted = 0, walking = 0, heard = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            var sim = Make(seed, full: true);
            if (turns) sim.EnterTurnMode();
            var log = new List<string>();
            var files = new List<(byte[] File, int At, bool Moving)>();
            Listen(sim, what =>
            {
                log.Add(what);
                if (sim.Npcs!.MakingOrHearing && files.Count < 40) files.Add((LoadFixTests.Saved(sim.World), log.Count, sim.Agents.Any(a => a.Moving)));
            });
            var pick = new Random(seed);
            for (int t = 0; t < 420; t++)
            {
                log.Clear();
                files.Clear();
                Play(sim, seed, t);
                sim.Step();
                if (files.Count == 0 || pick.Next(3) != 0 && !log.Any(z => z.Contains(" sights "))) continue;
                // Rather one of the rare moments, if there was one: whoever is called sees the enemy before it is alert.
                int rare = files.FindIndex(f => log[f.At - 1].Contains(" sights "));
                var (file, at, moving) = files[rare >= 0 ? rare : pick.Next(files.Count)];
                if (rare >= 0) sighted++;
                int logged = log.Count;
                Play(sim, seed, t + 1);
                sim.Step();

                var other = Make(seed, full: false);
                LoadFixTests.Load(other.World, file);
                Assert.Equal(file, LoadFixTests.Saved(other.World));
                _ = other.Npcs!.Brains;
                Assert.Equal(file, LoadFixTests.Saved(other.World));
                var rest = new List<string>();
                Listen(other, rest.Add);
                // The rest of the step first, as far as it goes on its own, then the next as the game plays it.
                other.EndOwedStep();
                Assert.Equal(log.Take(logged).Skip(at), rest);
                heard += rest.Count(z => z.Contains(" hears "));
                Play(other, seed, t + 1);
                other.Step();
                Assert.Equal(log.Skip(at), rest);
                Assert.Equal(LoadFixTests.Saved(sim.World), LoadFixTests.Saved(other.World));
                compared++;
                if (moving) walking++;
                t++;
            }
        }
        Assert.True(compared > 100 && walking > 50 && heard > 100 && (sighted > 0 || turns), $"{compared} compared, {walking} while somebody walked, {heard} heard after loading, {sighted} sighted");
    }

    private static List<(string Key, int Version, byte[] Bytes)> SavedInHearing(out Simulation sim)
    {
        var made = sim = Make(3, full: true);
        List<(string, int, byte[])>? blocks = null;
        made.Npcs!.NoiseHeard += (_, _, _) => blocks ??= made.World.CollectState();
        for (int i = 0; i < 5; i++) made.Step();
        made.EmitNoise(new Vec3d(12.5, 1.5, 12.5), 30);
        made.Step();
        return blocks!;
    }

    /// <summary>A file of the layout before does not say that a step is to be finished: those still to hear the noise hear it in the next one, as they did.</summary>
    [Fact]
    public void AFileOfTheLayoutBeforeIsHeardToItsEndInTheNextStep()
    {
        var sim = Make(3, full: true);
        (int Version, byte[] Bytes) old = (0, Array.Empty<byte>());
        List<(string Key, int Version, byte[] Bytes)>? blocks = null;
        int first = 0, second = 0;
        sim.Npcs!.NoiseHeard += (_, n, _) =>
        {
            if (n.Kind != NoiseKind.Other) return;
            if (first++ == 0) (old, blocks) = (sim.Npcs.BlockInLayout(6), sim.World.CollectState());
        };
        for (int i = 0; i < 5; i++) sim.Step();
        sim.EmitNoise(new Vec3d(12.5, 1.5, 12.5), 30);
        sim.Step();
        Assert.Equal(5, old.Version);
        var after = Make(3, full: false);
        var file = blocks!.Select(b => b.Key == NpcDirector.StateKey ? (b.Key, old.Version, old.Bytes) : b).ToArray();
        LoadFixTests.Load(after.World, OldFormats.Write(sim.World, 5, file));
        after.Npcs!.NoiseHeard += (_, n, _) => { if (n.Kind == NoiseKind.Other) second++; };
        long tick = after.Tick;
        after.Step();
        Assert.Equal(tick + 1, after.Tick);
        Assert.True(first > 2);
        Assert.Equal(first - 1, second);
    }

    [Theory]
    [InlineData(0, 4)] [InlineData(1, 3)] [InlineData(5, 255)] [InlineData(9, 255)] [InlineData(13, 128)]
    public void ADamagedStepIsRefused(int at, byte value)
    {
        var blocks = SavedInHearing(out var sim);
        int npcs = blocks.FindIndex(b => b.Key == NpcDirector.StateKey);
        byte[] bytes = (byte[])blocks[npcs].Bytes.Clone();
        // Hearing, in real time, one noise due, and the searches left of those a step has.
        var good = new List<byte> { 2, 0 };
        good.AddRange(BitConverter.GetBytes(1));
        good.AddRange(BitConverter.GetBytes(sim.Npcs!.MaxSoundsPerTick - 1));
        int step = bytes.AsSpan().IndexOf(good.ToArray());
        Assert.True(step > 0);
        sim.World.PrepareState(blocks); // as it is it can be read
        bytes[step + at] = value;
        blocks[npcs] = (blocks[npcs].Key, blocks[npcs].Version, bytes);
        Assert.Throws<InvalidDataException>(() => sim.World.PrepareState(blocks));
    }
}
