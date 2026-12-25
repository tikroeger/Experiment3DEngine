// Measures the foundation at the largest world size the design aims for (128 × 128 × 32).
// Run with: dotnet run -c Release --project Sim.Bench
using System.Diagnostics;
using Sim;

// Only one part of it: dotnet run -c Release --project Sim.Bench -- air [part of a case's name]
if (args.Length > 0 && args[0] == "air")
{
    AirBench.Run(args.Length > 1 ? args[1] : null);
    return;
}

// "whole" is a world with every part of the foundation in it; see WholeBench for what it can be asked.
if (args is ["whole", ..])
{
    WholeBench.Run(args.Length > 1 ? args[1] : null);
    return;
}

const int Size = 128, Height = 32, Ground = 8;

// "nav" measures the looking for ways alone, "nav lift" only the cases with "lift" in their name.
if (args is ["nav", ..])
{
    NavBench.Run(args.Length > 1 ? args[1] : null);
    return;
}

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

// --- networks: 50 pipe runs of 101 segments each, a producer, a tank and two consumers on every one ---
{
    var net = new NetworkSim();
    ushort pipe = net.Catalog.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 20, LossPerCell = 5 });
    var source = new NetworkNodeDef("source", 12, NetworkPortDef.Out("water", 1));
    var tank = new NetworkNodeDef("tank", 0, NetworkPortDef.Store("water", 500, 20));
    var sinkA = new NetworkNodeDef("sink a", 6, NetworkPortDef.In("water", 1)) { Priority = 1 };
    var sinkB = new NetworkNodeDef("sink b", 8, NetworkPortDef.In("water", 1));
    Report("build 5 050 segments, 200 nodes", Ms(() =>
    {
        for (int n = 0; n < 50; n++)
        {
            // A U-shaped run: out along one row, across, and back along the next but one.
            int y = Ground + 4 + n / 25 * 2, z0 = n % 25 * 5;
            for (int i = 0; i < 50; i++) net.AddSegment(new Int3(i, y, z0), pipe);
            net.AddSegment(new Int3(49, y, z0 + 1), pipe);
            for (int i = 49; i >= 0; i--) net.AddSegment(new Int3(i, y, z0 + 2), pipe);
            net.AddNode(source, new Int3(0, y, z0));
            net.AddNode(tank, new Int3(20, y, z0));
            net.AddNode(sinkA, new Int3(40, y, z0));
            net.AddNode(sinkB, new Int3(0, y, z0 + 2));
        }
    }), $"{net.NetworkCount} networks");

    for (int i = 0; i < 500; i++) net.Step(); // fill the pipes
    var steps = new List<double>();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10_000; i++) steps.Add(Ms(net.Step));
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    steps.Sort();
    Report("10 000 network steps", steps.Sum(), $"per step: mean {steps.Average() * 1000:0.0} µs, p99 {steps[(int)(steps.Count * 0.99)] * 1000:0.0} µs, worst {steps[^1] * 1000:0.0} µs, {allocated / 10_000.0:0.0} bytes allocated per step");

    // Edits: cut a run in the middle (the network is searched and split) and mend it (merged again).
    const int edits = 2000;
    double cut = 0, mend = 0, firstStep = 0;
    for (int i = 0; i < edits; i++)
    {
        var cell = new Int3(25, Ground + 4 + i % 2 * 2, i % 25 * 5);
        cut += Ms(() => net.RemoveSegment(cell, pipe));
        mend += Ms(() => net.AddSegment(cell, pipe));
        if (i % 10 == 0) firstStep += Ms(net.Step); // the step after an edit also re-sorts the ports
    }
    Report($"{edits} cuts and mends of a 101-segment run", cut + mend, $"cut {cut / edits * 1000:0.0} µs, mend {mend / edits * 1000:0.0} µs, first step after an edit {firstStep / (edits / 10) * 1000:0.0} µs");

    using var saved = new MemoryStream();
    using var writer = new BinaryWriter(saved);
    double save = Ms(() => net.Write(writer));
    saved.Position = 0;
    using var reader = new BinaryReader(saved);
    Report("save and load the networks", save + Ms(() => net.Read(reader)), $"{saved.Length / 1024} KB");
}

// --- the same with temperature and pressure: 20 steam pipes of 200 segments that warm the air they run through ---
{
    var open = new World(MaterialTable.CreateDefault());
    var net = new NetworkSim(open);
    PlantKit.AddTo(net.Catalog);
    ushort pipe = net.Catalog.KindId("steam_pipe");
    var source = new NetworkNodeDef("source", 10, NetworkPortDef.Out("steam", 8) with { UpTo = 500 });
    var sink = new NetworkNodeDef("sink", 10, NetworkPortDef.In("steam", 4) with { From = 100, Full = 400 });
    for (int n = 0; n < 20; n++)
    {
        for (int i = 0; i < 200; i++) net.AddSegment(new Int3(i, n / 10 * 3, n % 10 * 3), pipe);
        net.AddNode(source, new Int3(0, n / 10 * 3, n % 10 * 3));
        net.AddNode(sink, new Int3(199, n / 10 * 3, n % 10 * 3));
    }
    for (int i = 0; i < 1000; i++) net.Step();
    var steps = new List<double>();
    for (int i = 0; i < 5000; i++) steps.Add(Ms(net.Step));
    steps.Sort();
    Report("5 000 steps of 4 000 segments of steam pipe", steps.Sum(), $"per step: median {steps[steps.Count / 2] * 1000:0.0} µs, p99 {steps[(int)(steps.Count * 0.99)] * 1000:0.0} µs");
}

// --- structure: damage, explosions, support and collapse ---
{
    var structure = sim.Structure;
    structure.Enabled = true;
    ushort stoneId = world.Materials.Id("stone"), woodId = world.Materials.Id("wood");

    long idleBytes = GC.GetAllocatedBytesForCurrentThread();
    double idle = Ms(() => { for (int i = 0; i < 1_000_000; i++) structure.Step(); });
    idleBytes = GC.GetAllocatedBytesForCurrentThread() - idleBytes;
    Report("1 000 000 structure steps, nothing edited", idle, $"{idle:0.0} ns per step, {idleBytes} bytes allocated, {structure.PiecesExamined} pieces examined");

    var rock = Piece.Block(new Int3(2, 3, 2));
    double hitting = Ms(() => { for (int i = 0; i < 100_000; i++) { structure.Damage(rock, 10, DamageKind.Dig); structure.Repair(rock, 10); } });
    Report("100 000 hits on a block, each mended again", hitting, $"{hitting * 10:0.0} ns per hit and repair");

    // One wall piece of a house knocked out and put back, again and again: what it costs to
    // check everything that may have hung on it. The first passes run cold code and are left out.
    var hole = Piece.Face(new Int3(28, Ground + 3, 34), Axis.X);
    ushort brickId = world.Materials.Id("brick");
    var passes = new List<double>();
    long before = 0;
    for (int i = 0; i < 400; i++)
    {
        if (i == 100) { passes.Clear(); before = structure.PiecesExamined; }
        structure.Remove(hole);
        passes.Add(Ms(structure.Step));
        structure.Place(hole, brickId);
        passes.Add(Ms(structure.Step));
    }
    passes.Sort();
    Report("600 support passes after one wall piece each", passes.Sum(), $"per pass: median {passes[passes.Count / 2]:0.000}, p99 {passes[(int)(passes.Count * 0.99)]:0.000} ms, {(structure.PiecesExamined - before) / passes.Count} pieces examined, {structure.UnstableCount} unstable");

    // A deck of 50 thin wooden floors on two stone rails, high over the town; the rails are taken away.
    var rails = new List<Piece>();
    for (int x = 20; x < 30; x++)
    {
        foreach (int z in new[] { 1, 5 })
        {
            world.SetSolid(new Int3(x, 27, z), stoneId);
            rails.Add(Piece.Block(new Int3(x, 27, z)));
        }
        for (int z = 1; z <= 5; z++) world.SetFace(new Int3(x, 28, z), Axis.Y, woodId);
    }
    before = structure.PiecesExamined;
    long brokenBefore = structure.BrokenCount;
    double removing = Ms(() => { foreach (var rail in rails) structure.Remove(rail); });
    var collapse = new List<double>();
    while (!structure.Idle && collapse.Count < 200) collapse.Add(Ms(structure.Step));
    Report("a 50-cell collapse, start to finish", removing + collapse.Sum(), $"{structure.BrokenCount - brokenBefore} pieces fell in {collapse.Count} steps, worst step {collapse.Max():0.000} ms, {structure.PiecesExamined - before} pieces examined");

    // The top storey of a house loses its walls: 144 pieces of roof come down, 24 a step.
    before = structure.PiecesExamined;
    brokenBefore = structure.BrokenCount;
    removing = Ms(() =>
    {
        for (int y = Ground + 8; y < Ground + 11; y++)
            for (int i = 0; i < 12; i++)
            {
                structure.Remove(Piece.Face(new Int3(48 + i, y, 48), Axis.Z));
                structure.Remove(Piece.Face(new Int3(48 + i, y, 60), Axis.Z));
                structure.Remove(Piece.Face(new Int3(48, y, 48 + i), Axis.X));
                structure.Remove(Piece.Face(new Int3(60, y, 48 + i), Axis.X));
            }
    });
    collapse.Clear();
    while (!structure.Idle && collapse.Count < 200) collapse.Add(Ms(structure.Step));
    Report("a roof of 144 pieces falls", removing + collapse.Sum(), $"{structure.BrokenCount - brokenBefore} pieces fell in {collapse.Count} steps, worst step {collapse.Max():0.000} ms, {structure.PiecesExamined - before} pieces examined");

    brokenBefore = structure.BrokenCount;
    int blasted = 0;
    double blast = Ms(() => blasted = structure.Explode(new Int3(74, Ground + 4, 74), 8, 400));
    Report("an explosion of radius 8 inside a house", blast, $"{blasted} pieces broken");
    collapse.Clear();
    while (!structure.Idle && collapse.Count < 400) collapse.Add(Ms(structure.Step));
    Report("  and what comes down after it", collapse.Sum(), $"{structure.BrokenCount - brokenBefore - blasted} more pieces in {collapse.Count} steps, worst step {collapse.Max():0.000} ms");
}

Console.WriteLine($"\nmemory: {GC.GetTotalMemory(true) / (1024 * 1024)} MB managed");

// --- gas and heat in the air ---
AirBench.Run();

// --- fire and ice ---
FireIceBench.Run();
DangerBench.Run();

// --- computer-controlled agents ---
NavBench.Run(null);
NpcBench.Run();
CarriedLightBench.Run();
SoundBench.Run();
