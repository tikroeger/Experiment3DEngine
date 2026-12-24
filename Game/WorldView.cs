using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;

/// <summary>Keeps one mesh per chunk in step with the Sim world.</summary>
public partial class WorldView : Node3D
{
    /// <summary>Time spent on rebuilding meshes per frame; what does not fit waits for the next one.</summary>
    private const double RebuildMilliseconds = 4;

    private readonly Dictionary<Int3, MeshInstance3D> _instances = new();
    private readonly Queue<Int3> _queue = new();
    private readonly HashSet<Int3> _queued = new();
    private StandardMaterial3D _material = null!;
    private World _world = null!;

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
            if (_world.Chunks.ContainsKey(cc) && _queued.Add(cc)) _queue.Enqueue(cc);
        }
    }

    public void SetCut(int cutY, WallCut? wallCut = null)
    {
        var cut = wallCut ?? WallCut.None;
        if (cutY == CutY && cut == WallCut) return;
        CutY = cutY;
        WallCut = cut;
        _world.MarkAllDirty();
    }

    public override void _Process(double delta)
    {
        foreach (var cc in _world.TakeDirty())
            if (_queued.Add(cc)) _queue.Enqueue(cc);

        long start = Stopwatch.GetTimestamp();
        while (_queue.Count > 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds < RebuildMilliseconds)
        {
            var cc = _queue.Dequeue();
            _queued.Remove(cc);
            Rebuild(cc);
        }
    }

    private void Rebuild(Int3 cc)
    {
        var data = ChunkMesher.Build(_world, cc, CutY, WallCut);
        _instances.TryGetValue(cc, out var instance);

        if (data.Indices.Count == 0)
        {
            if (instance != null)
            {
                instance.QueueFree();
                _instances.Remove(cc);
            }
            return;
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
            instance = new MeshInstance3D { Name = $"Chunk_{cc.X}_{cc.Y}_{cc.Z}" };
            AddChild(instance);
            _instances[cc] = instance;
        }
        instance.Mesh = mesh;
    }
}
