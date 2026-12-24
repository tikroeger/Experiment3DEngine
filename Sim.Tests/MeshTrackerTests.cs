using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Sim;

namespace Sim.Tests;

public class MeshTrackerTests
{
    private static bool Same(MeshData a, MeshData b) =>
        Equal(a.Positions, b.Positions) && Equal(a.Normals, b.Normals) && Equal(a.Colors, b.Colors) && Equal(a.Indices, b.Indices);

    private static bool Equal<T>(List<T> a, List<T> b) where T : unmanaged =>
        MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(a)).SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(b)));

    /// <summary>Random edits around the corner of eight chunks: every mesh that changes must be asked for.</summary>
    [Theory]
    [InlineData(0), InlineData(8), InlineData(21)]
    public void EveryMeshThatChangesIsReported(int seed)
    {
        var random = new Random(seed);
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(9, 13, 9), new(23, 14, 23), stone);
        // Rough ground and flights of half steps around the chunk borders at x, y, z = 16, partly under snow.
        for (int x = 10; x < 23; x++)
        for (int z = 10; z < 23; z++)
        {
            int h = random.Next(4);
            if (h >= 1) w.SetSolid(new(x, 15, z), stone, h == 1 ? CellShape.Slab : CellShape.Full);
            if (h == 3) w.SetSolid(new(x, 16, z), stone, random.Next(2) == 0 ? CellShape.Slab : CellShape.Full);
            if (random.Next(3) == 0) w.SetFill(new(x, h < 2 ? 15 : h == 2 ? 16 : 17, z), snow, (byte)random.Next(20, 255));
        }

        using var tracker = new MeshTracker(w);
        tracker.Take();
        var structures = w.Chunks.Keys.ToDictionary(c => c, c => ChunkMesher.BuildStructure(w, c));
        var fills = w.Chunks.Keys.ToDictionary(c => c, c => ChunkMesher.BuildFill(w, c));
        for (int i = 0; i < 150; i++)
        {
            var p = new Int3(random.Next(12, 20), random.Next(14, 18), random.Next(12, 20));
            switch (random.Next(5))
            {
                case 0: w.SetSolid(p, 0); break;
                case 1: w.SetSolid(p, stone); break;
                case 2: w.SetSolid(p, stone, CellShape.Slab); break;
                case 3: w.SetFill(p, snow, (byte)random.Next(256)); break;
                default: w.SetFace(p, (Axis)random.Next(3), random.Next(2) == 0 ? brick : (ushort)0); break;
            }

            var reported = tracker.Take().ToDictionary(r => r.Chunk, r => r.Kind);
            foreach (var cc in w.Chunks.Keys)
            {
                var kind = reported.GetValueOrDefault(cc);
                Check(structures, cc, ChunkMesher.BuildStructure(w, cc), kind, DirtyKind.Structure, $"edit {i} at {p}");
                Check(fills, cc, ChunkMesher.BuildFill(w, cc), kind, DirtyKind.Fill, $"edit {i} at {p}");
            }
        }

        static void Check(Dictionary<Int3, MeshData> known, Int3 cc, MeshData now, DirtyKind reported, DirtyKind needed, string edit)
        {
            bool changed = !known.TryGetValue(cc, out var old) || !Same(old, now);
            Assert.False(changed && (reported & needed) == 0, $"{edit}: {needed} mesh of chunk {cc} changed but was not reported");
            known[cc] = now;
        }
    }

    [Fact]
    public void MovingFillNeverAsksForStructure()
    {
        var w = DemoWorld.Create();
        using var tracker = new MeshTracker(w);
        tracker.Take();
        ushort snow = w.Materials.Id("snow");
        for (int x = 0; x < DemoWorld.Size; x++) w.SetFill(new(x, 1, 18), snow, 90);
        var reported = tracker.Take();
        Assert.NotEmpty(reported);
        Assert.All(reported, r => Assert.Equal(DirtyKind.Fill, r.Kind));
        Assert.Empty(tracker.Take());
    }

    [Fact]
    public void AWorldHasOnlyOneTrackerAtATime()
    {
        var w = DemoWorld.Create();
        var first = new MeshTracker(w);
        Assert.Throws<InvalidOperationException>(() => new MeshTracker(w));
        using var elsewhere = new MeshTracker(DemoWorld.Create()); // another world is no conflict
        Assert.NotEmpty(first.Take()); // the refused one took nothing away

        first.Dispose();
        using var second = new MeshTracker(w);
        first.Dispose(); // a second time: must not free the place of the new one
        Assert.Throws<InvalidOperationException>(() => new MeshTracker(w));
        Assert.Throws<ObjectDisposedException>(() => first.Take());

        w.SetSolid(new(3, 3, 3), w.Materials.Id("stone"));
        Assert.NotEmpty(second.Take());
    }

    [Fact]
    public void AForgottenTrackerDoesNotKeepItsWorldAlive()
    {
        var world = Forget();
        for (int i = 0; i < 10 && world.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(world.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Forget()
        {
            var w = new World(MaterialTable.CreateDefault());
            _ = new MeshTracker(w);
            return new WeakReference(w);
        }
    }
}
