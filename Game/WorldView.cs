using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;

/// <summary>
/// Keeps the meshes in step with the Sim world: one per chunk for structure and one
/// for fill, so that moving snow or water does not rebuild the buildings. Work is
/// spread over frames, nearest to the camera first.
/// </summary>
public partial class WorldView : Node3D
{
    /// <summary>Time spent on rebuilding per frame; what does not fit waits for the next one.</summary>
    private const double BudgetMs = 3;
    /// <summary>The same right after the cutaway changed, when a slow reaction would be seen.</summary>
    private const double CutBudgetMs = 12;
    /// <summary>A chunk's fill is rebuilt at most this often while it keeps changing.</summary>
    private const double FillInterval = 0.1;
    /// <summary>A chunk waiting for one second is treated as if it were this many metres nearer.</summary>
    private const float MetresPerSecondWaiting = 40f;

    private sealed class ChunkView
    {
        public MeshInstance3D? Structure, Fill;
        /// <summary>What still has to be rebuilt, and since when.</summary>
        public DirtyKind Pending;
        public double Since;
        public double FillBuilt = double.NegativeInfinity;
    }

    private readonly Dictionary<Int3, ChunkView> _chunks = new();
    private readonly HashSet<Int3> _pending = new();
    private readonly List<(float Rank, Int3 Chunk)> _order = new();
    private StandardMaterial3D _material = null!;
    private World _world = null!;
    private double _time;
    private bool _first = true, _cutChanged;

    /// <summary>Cells at or above this level are hidden.</summary>
    public int CutY { get; private set; } = int.MaxValue;

    /// <summary>Which thin walls are lowered so they do not hide the party.</summary>
    public WallCut WallCut { get; private set; } = WallCut.None;

    public void Init(World world)
    {
        _world = world;
        _material = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Roughness = 0.9f,
        };
        _world.Changed += OnCellChanged;
        _world.MarkAllDirty();
    }

    public override void _ExitTree() => _world.Changed -= OnCellChanged;

    /// <summary>
    /// The soft fill surface looks a few cells around, so a change near a chunk border
    /// also affects neighbours that the world itself does not report.
    /// </summary>
    private void OnCellChanged(Int3 p)
    {
        const int side = ChunkMesher.ReachSide;
        var min = World.ChunkOf(new Int3(p.X - side, p.Y - ChunkMesher.ReachUp, p.Z - side));
        var max = World.ChunkOf(new Int3(p.X + side, p.Y + ChunkMesher.ReachDown, p.Z + side));
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
        {
            var cc = new Int3(x, y, z);
            if (_world.Chunks.ContainsKey(cc)) Request(cc, DirtyKind.Fill);
        }
    }

    public void SetCut(int cutY, WallCut? wallCut = null)
    {
        var cut = wallCut ?? WallCut.None;
        if (cutY == CutY && cut == WallCut) return;

        // Only what the old or the new cut touches: chunks reaching up to the lower of
        // the two levels, and for the walls, chunks in either of the two boxes.
        int lower = Math.Min(cutY, CutY), upper = Math.Max(cutY, CutY);
        foreach (var cc in _world.Chunks.Keys)
        {
            int bottom = cc.Y << Chunk.Bits, top = bottom + Chunk.Size;
            var kind = default(DirtyKind);
            if (cutY != CutY && top >= lower && bottom < upper) kind = DirtyKind.All;
            else if (cut != WallCut && (InCut(cc, cut) || InCut(cc, WallCut))) kind = DirtyKind.Structure;
            if (kind == default) continue;
            Request(cc, kind);
            _cutChanged = true;
        }
        CutY = cutY;
        WallCut = cut;
    }

    private static bool InCut(Int3 cc, WallCut cut)
    {
        int x = cc.X << Chunk.Bits, y = cc.Y << Chunk.Bits, z = cc.Z << Chunk.Bits;
        return y + Chunk.Size > cut.Y && x <= cut.MaxX && x + Chunk.Size > cut.MinX && z <= cut.MaxZ && z + Chunk.Size > cut.MinZ;
    }

    private void Request(Int3 cc, DirtyKind kind)
    {
        if (!_chunks.TryGetValue(cc, out var view)) _chunks[cc] = view = new ChunkView();
        if (view.Pending == default) view.Since = _time;
        view.Pending |= kind;
        _pending.Add(cc);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        foreach (var (cc, kind) in _world.TakeDirtyKinds()) Request(cc, kind);
        if (_pending.Count == 0) return;

        var focus = Focus();
        _order.Clear();
        foreach (var cc in _pending)
        {
            var view = _chunks[cc];
            if (view.Pending == DirtyKind.Fill && _time - view.FillBuilt < FillInterval) continue;
            var centre = new Vector3(cc.X + 0.5f, cc.Y + 0.5f, cc.Z + 0.5f) * Chunk.Size;
            _order.Add((centre.DistanceTo(focus) - (float)(_time - view.Since) * MetresPerSecondWaiting, cc));
        }
        _order.Sort(static (a, b) => a.Rank.CompareTo(b.Rank));

        // The first frame shows the whole world at once.
        double budget = _first ? double.PositiveInfinity : _cutChanged ? CutBudgetMs : BudgetMs;
        long start = Stopwatch.GetTimestamp();
        int done = 0;
        while (done < _order.Count && (done == 0 || Stopwatch.GetElapsedTime(start).TotalMilliseconds < budget))
            Rebuild(_order[done++].Chunk);
        _first = false;
        if (done == _order.Count) _cutChanged = false;
    }

    /// <summary>The point the player is looking at.</summary>
    private Vector3 Focus() => GetViewport().GetCamera3D() switch
    {
        IsoCamera iso => iso.Target,
        { } camera => camera.GlobalPosition,
        _ => Vector3.Zero,
    };

    private void Rebuild(Int3 cc)
    {
        var view = _chunks[cc];
        if ((view.Pending & DirtyKind.Structure) != 0)
            view.Structure = Show(view.Structure, ChunkMesher.BuildStructure(_world, cc, CutY, WallCut), cc, "Structure");
        if ((view.Pending & DirtyKind.Fill) != 0)
        {
            view.Fill = Show(view.Fill, ChunkMesher.BuildFill(_world, cc, CutY), cc, "Fill");
            view.FillBuilt = _time;
        }
        view.Pending = default;
        _pending.Remove(cc);
        if (!_world.Chunks.ContainsKey(cc)) _chunks.Remove(cc);
    }

    /// <summary>Puts new geometry into a mesh instance, creating or removing it as needed.</summary>
    private MeshInstance3D? Show(MeshInstance3D? instance, MeshData data, Int3 cc, string name)
    {
        if (data.Indices.Count == 0)
        {
            instance?.QueueFree();
            return null;
        }

        int vertexCount = data.VertexCount;
        var positions = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        var colors = new Color[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            int k = i * 3;
            positions[i] = new Vector3(data.Positions[k], data.Positions[k + 1], data.Positions[k + 2]);
            normals[i] = new Vector3(data.Normals[k], data.Normals[k + 1], data.Normals[k + 2]);
            colors[i] = new Color(data.Colors[k], data.Colors[k + 1], data.Colors[k + 2]);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Index] = data.Indices.ToArray();

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, _material);

        if (instance == null)
        {
            instance = new MeshInstance3D { Name = $"{name}_{cc.X}_{cc.Y}_{cc.Z}" };
            AddChild(instance);
        }
        instance.Mesh = mesh;
        return instance;
    }
}
