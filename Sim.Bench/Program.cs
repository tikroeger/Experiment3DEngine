// Measures the foundation at the largest world size the design aims for (128 × 128 × 32).
// Run with: dotnet run -c Release --project Sim.Bench
using System.Diagnostics;
using Sim;

const int Size = 128, Height = 32, Ground = 8;

static double Ms(Action action)
{
    long start = Stopwatch.GetTimestamp();
    action();
    return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
}

static void Report(string what, double ms, string note = "") =>
    Console.WriteLine($"{what,-46}{ms,10:0.00} ms  {note}");

World Build()
{
    var materials = MaterialTable.CreateDefault();
    var world = new World(materials);
    ushort stone = materials.Id("stone"), grass = materials.Id("grass"), brick = materials.Id("brick"), wood = materials.Id("wood");

    // Rolling ground, so surfaces are not trivially flat.
    for (int x = 0; x < Size; x++)
        for (int z = 0; z < Size; z++)
        {
            int top = Ground + (int)Math.Round(2 * Math.Sin(x * 0.11) * Math.Cos(z * 0.09));
            for (int y = 0; y < top; y++) world.SetSolid(new Int3(x, y, z), y == top - 1 ? grass : stone);
        }

    // A grid of thin-walled, three-storey buildings.
    for (int bx = 8; bx + 12 < Size; bx += 20)
        for (int bz = 8; bz + 12 < Size; bz += 20)
        {
            const int floor = Ground + 2;
            world.SetSolidBox(new Int3(bx, Ground - 2, bz), new Int3(bx + 11, floor - 1, bz + 11), stone);
            for (int storey = 0; storey < 3; storey++)
            {
                int y0 = floor + storey * 3;
                for (int y = y0; y < y0 + 3; y++)
                    for (int i = 0; i < 12; i++)
                    {
                        bool door = storey == 0 && i == 5 && y < y0 + 2;
                        if (!door) world.SetFace(new Int3(bx + i, y, bz), Axis.Z, brick);
                        world.SetFace(new Int3(bx + i, y, bz + 12), Axis.Z, brick);
                        world.SetFace(new Int3(bx, y, bz + i), Axis.X, brick);
                        world.SetFace(new Int3(bx + 12, y, bz + i), Axis.X, brick);
                    }
                for (int x = bx; x < bx + 12; x++)
                    for (int z = bz; z < bz + 12; z++)
                        world.SetFace(new Int3(x, y0 + 3, z), Axis.Y, wood);
            }
        }
    return world;
}

World world = null!;
Report("build world", Ms(() => world = Build()), $"{world.Chunks.Count} chunks");

// --- meshing ---
world.TakeDirty();
int triangles = 0;
var chunkTimes = new List<double>();
double meshAll = Ms(() =>
{
    foreach (var cc in world.Chunks.Keys)
    {
        MeshData? mesh = null;
        chunkTimes.Add(Ms(() => mesh = ChunkMesher.Build(world, cc)));
        triangles += mesh!.TriangleCount;
    }
});
chunkTimes.Sort();
Report("mesh every chunk (bare ground)", meshAll, $"{triangles} triangles, worst chunk {chunkTimes[^1]:0.00} ms");

// --- snowfall and settling ---
var sim = new Simulation(world);
sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
sim.WeatherArea = (0, 0, Size - 1, Size - 1, Height - 1);
sim.Snowfall = 400;
var tickTimes = new List<double>();
int remeshed = 0, fillOnly = 0;
double remeshMs = 0;
double snowing = Ms(() =>
{
    for (int i = 0; i < 60 * 30; i++)
    {
        tickTimes.Add(Ms(sim.Step));
        // What the viewer has to do: rebuild what changed. It spreads this over frames; here it is all done at once.
        remeshMs += Ms(() =>
        {
            foreach (var (cc, kind) in world.TakeDirtyKinds())
            {
                if (!world.Chunks.ContainsKey(cc)) continue;
                remeshed++;
                if (kind == DirtyKind.Fill) { ChunkMesher.BuildFill(world, cc); fillOnly++; }
                else ChunkMesher.Build(world, cc);
            }
        });
    }
});
tickTimes.Sort();
Report("30 s of heavy snowfall, sim only", tickTimes.Sum(), $"per tick: mean {tickTimes.Average():0.000}, p99 {tickTimes[(int)(tickTimes.Count * 0.99)]:0.00}, worst {tickTimes[^1]:0.00} ms");
Report("  remeshing changed chunks during it", remeshMs, $"{remeshed} chunk rebuilds, {fillOnly} of them fill only, {remeshMs / 1800:0.00} ms per frame without a budget");

sim.Snowfall = 0;
int settleTicks = 0;
double settle = Ms(() => { while (sim.Materials.AwakeCount > 0 && settleTicks < 60 * 120) { sim.Step(); settleTicks++; } });
Report("settle after snowfall", settle, $"{settleTicks} ticks, {sim.Materials.AwakeCount} cells still awake");

triangles = 0;
Report("mesh every chunk (snow covered)", Ms(() =>
{
    foreach (var cc in world.Chunks.Keys) triangles += ChunkMesher.Build(world, cc).TriangleCount;
}), $"{triangles} triangles");

// --- one big disturbance: a water tank bursts ---
ushort water = world.Materials.Id("water");
for (int x = 60; x < 68; x++)
    for (int z = 60; z < 68; z++)
        for (int y = Ground + 6; y < Ground + 14; y++)
            world.SetFill(new Int3(x, y, z), water, 255);
sim.Materials.WakeAll();
var floodTimes = new List<double>();
for (int i = 0; i < 60 * 20; i++) floodTimes.Add(Ms(sim.Step));
floodTimes.Sort();
Report("20 s after a 512-cell water tank bursts", floodTimes.Sum(), $"per tick: mean {floodTimes.Average():0.000}, worst {floodTimes[^1]:0.00} ms, {sim.Materials.AwakeCount} awake");

// --- navigation ---
Int3 Stand(int x, int z)
{
    for (int y = Height - 1; y >= 0; y--)
        if (Nav.IsStandable(world, new Int3(x, y, z), ignoreFill: true)) return new Int3(x, y, z);
    throw new InvalidOperationException($"nowhere to stand at {x},{z}");
}
Int3 a = Stand(2, 2), b = Stand(Size - 3, Size - 3);
List<Int3>? path = null;
Report("path corner to corner, ignoring snow", Ms(() => path = Nav.FindPath(world, a, b, 200_000, ignoreFill: true)), path == null ? "NO PATH" : $"{path.Count} steps");
Report("path corner to corner, through snow", Ms(() => path = Nav.FindPath(world, a, b, 200_000)), path == null ? "no path (snow too deep)" : $"{path.Count} steps");
Report("  the same again (warm)", Ms(() => path = Nav.FindPath(world, a, b, 200_000)), "");

// A goal that can be stood on but not reached: a walled pen with no door. The search
// has to give up at its budget, which is the worst case for an order that cannot be met.
ushort penWall = world.Materials.Id("brick");
Int3 pen = Stand(4, 60);
for (int y = pen.Y - 3; y < pen.Y + 6; y++)
{
    world.SetFace(new Int3(4, y, 60), Axis.X, penWall);
    world.SetFace(new Int3(5, y, 60), Axis.X, penWall);
    world.SetFace(new Int3(4, y, 60), Axis.Z, penWall);
    world.SetFace(new Int3(4, y, 61), Axis.Z, penWall);
}
Report("failed search, default limit", Ms(() => path = Nav.FindPath(world, a, pen, ignoreFill: true)), path == null ? "no path, as expected" : "UNEXPECTED PATH");
Report("failed search, no limit", Ms(() => path = Nav.FindPath(world, a, pen, int.MaxValue, ignoreFill: true)), path == null ? "no path, as expected" : "UNEXPECTED PATH");

// --- picking ---
var rng = new Random(1);
int hits = 0;
Report("10 000 mouse rays", Ms(() =>
{
    for (int i = 0; i < 10_000; i++)
    {
        double x = rng.NextDouble() * Size, z = rng.NextDouble() * Size;
        if (GridRaycast.Cast(world, x + 40, 60, z + 40, -0.5, -0.7, -0.5, 600) != null) hits++;
    }
}), $"{hits} hits");

// --- twenty agents crossing the map ---
var agents = new List<Agent>();
for (int i = 0; i < 20; i++) agents.Add(sim.Spawn($"a{i}", Stand(3 + i * 2, 3)));
var crowd = new List<double>();
foreach (var agent in agents) sim.OrderMove(agent, Stand(Size - 4 - agent.Id * 2 % 40, Size - 4));
for (int i = 0; i < 60 * 20; i++) crowd.Add(Ms(sim.Step));
crowd.Sort();
Report("20 agents walking for 20 s", crowd.Sum(), $"per tick: mean {crowd.Average():0.000}, worst {crowd[^1]:0.00} ms");

Console.WriteLine($"\nmemory: {GC.GetTotalMemory(true) / (1024 * 1024)} MB managed");

// --- computer-controlled agents ---
NpcBench.Run();
