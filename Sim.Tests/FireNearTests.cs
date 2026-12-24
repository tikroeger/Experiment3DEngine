using Sim;

namespace Sim.Tests;

/// <summary>
/// A cell that changes far from every fire is passed over, by chunk. So whatever puts a fire
/// out must do it just the same if a border between chunks lies between them.
/// </summary>
public class FireNearTests
{
    private const int Side = 6;

    /// <summary>
    /// Lights a heap of random things at a place, puts sand and water about them, carries some
    /// of them elsewhere and opens some walls; returns what was put out in each step, seen from that place.
    /// </summary>
    private static List<string> Play(Int3 at, int seed, bool load, out int doused)
    {
        var random = new Random(seed);
        var sim = new Simulation(FireIceYard.Empty());
        var w = sim.World;
        w.AmbientTemperature = 10;
        ushort wood = w.Materials.Id("wood"), cloth = w.Materials.Id("cloth"), coal = w.Materials.Id("coal"), stone = w.Materials.Id("stone");
        ushort[] wet = { w.Materials.Id("sand"), w.Materials.Id("water") };
        w.SetSolidBox(at + new Int3(-1, -1, -1), at + new Int3(Side, -1, Side), stone);
        Int3 Any() => at + new Int3(random.Next(Side), random.Next(Side), random.Next(Side));

        for (int i = 0; i < 14; i++) w.SetSolid(Any(), wood);
        for (int i = 0; i < 20; i++) w.SetFace(Any(), (Axis)random.Next(3), random.Next(2) == 0 ? wood : cloth);
        for (int i = 0; i < 8; i++) w.SetFill(at + new Int3(random.Next(Side), 0, random.Next(Side)), coal, (byte)random.Next(60, 256));
        var things = new List<Entity>();
        for (int i = 0; i < 40 && things.Count < 6; i++)
            if (w.Entities.Spawn("chair", Any()) is { } chair) things.Add(chair);
        for (int i = 0; i < 40 && things.Count < 9; i++)
            if (w.Entities.SpawnOnFace("tapestry", Any(), Axis.Z, FaceSide.Positive) is { } cover) things.Add(cover);

        for (int z = 0; z < Side; z++)
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++) sim.Fire.Ignite(at + new Int3(x, y, z));
        Assert.True(sim.Fire.BurningCount > 10);

        if (load) sim = FireIceYard.Loaded(FireIceYard.Saved(sim));
        w = sim.World;
        var told = new List<string>();
        int count = 0, step = 0;
        sim.Fire.Extinguished += (info, why) =>
        {
            if (why != FireEnd.Doused) return;
            count++;
            var c = info.Cell;
            told.Add($"{step} {info.Target.Part} {info.Target.EntityId} {c.X - at.X},{c.Y - at.Y},{c.Z - at.Z}");
        };
        for (; step < 12; step++)
        {
            w.SetFill(Any(), wet[random.Next(2)], 255);
            w.SetFace(Any(), (Axis)random.Next(3), 0);
            if (w.Entities.Get(things[random.Next(things.Count)].Id) is { } thing)
            {
                var to = Any();
                if (thing.Def.FaceMounted) w.Entities.PlaceOnFace(thing, to, Axis.Z, FaceSide.Positive);
                else if (random.Next(4) == 0) w.Entities.Unplace(thing);
                else w.Entities.PlaceInCells(thing, to);
            }
            sim.Fire.Step(); // nothing else, so that nothing flows
        }
        doused = count;
        return told;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFireIsPutOutAcrossTheBorderOfAChunkAsWithinOne(bool load)
    {
        int doused = 0;
        for (int seed = 0; seed < 25; seed++)
        {
            var within = Play(new(5, 5, 5), seed, load, out int count);
            doused += count;
            foreach (var at in new Int3[] { new(13, 5, 5), new(5, 13, 5), new(5, 5, 13), new(15, 15, 15), new(10, 11, 12), new(-3, 14, -2), new(-1, -1, -1) })
                Assert.Equal(within, Play(at, seed, load, out _));
        }
        Assert.True(doused > 100, $"only {doused} put out");
    }

    /// <summary>One fire alone, the last or the first cell of its chunk, so that only its own reach has the neighbouring chunks counted.</summary>
    [Fact]
    public void ALoneFireInTheCornerOfAChunkIsPutOutFromEverySide()
    {
        foreach (var at in new Int3[] { new(15, 15, 15), new(16, 16, 16) })
        foreach (var step in new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1), new(0, 1, 0) })
        foreach (bool behindWall in new[] { false, true })
        {
            var sim = new Simulation(FireIceYard.Empty());
            var w = sim.World;
            w.SetSolid(at, w.Materials.Id("wood"));
            var face = FaceRef.Between(at, at + step);
            if (behindWall)
            {
                w.SetFace(face.Cell, face.Axis, w.Materials.Id("brick"));
                w.SetFill(at + step, w.Materials.Id("sand"), 255);
            }
            Assert.True(sim.Fire.Ignite(FireTarget.Block(at)));
            sim.Fire.Step();
            Assert.Equal(1, sim.Fire.BurningCount);

            if (behindWall) w.SetFace(face.Cell, face.Axis, 0);
            else w.SetFill(at + step, w.Materials.Id("sand"), 255);
            sim.Fire.Step();
            Assert.True(sim.Fire.BurningCount == 0, $"{at} from {step}, behind a wall {behindWall}");
        }
        foreach (var (cell, axis) in new[] { (new Int3(16, 16, 16), Axis.X), (new(16, 16, 16), Axis.Z), (new(16, 16, 16), Axis.Y) })
        foreach (bool far in new[] { false, true })
        {
            if (far && axis == Axis.Y) continue; // a floor is put out from above
            var sim = new Simulation(FireIceYard.Empty());
            var w = sim.World;
            w.SetFace(cell, axis, w.Materials.Id("wood"));
            Assert.True(sim.Fire.Ignite(FireTarget.Face(cell, axis)));
            w.SetFill(far ? new FaceRef(cell, axis).Opposite : cell, w.Materials.Id("sand"), 255);
            sim.Fire.Step();
            Assert.True(sim.Fire.BurningCount == 0, $"{axis}, far side {far}");
        }
    }

    [Fact]
    public void ABurningThingPutElsewhereIsPutOutThere()
    {
        foreach (bool inSand in new[] { false, true })
        {
            var sim = FireIceYard.Ground(10, 48);
            var w = sim.World;
            ushort sand = w.Materials.Id("sand");
            var chair = w.Entities.Spawn("chair", new(5, 1, 5))!;
            Assert.True(sim.Fire.Ignite(chair));
            FireScenes.Steps(sim, 2);
            var there = new Int3(40, 1, 40);
            if (inSand) w.SetFill(there, sand, 200);
            FireScenes.Steps(sim, 1);
            Assert.True(w.Entities.PlaceInCells(chair, there));
            if (!inSand)
            {
                FireScenes.Steps(sim, 2);
                Assert.True(sim.Fire.IsBurning(FireTarget.Of(chair)));
                w.SetFill(there, sand, 200);
            }
            FireScenes.Steps(sim, 1);
            Assert.False(sim.Fire.IsBurning(FireTarget.Of(chair)));
        }
    }
}
