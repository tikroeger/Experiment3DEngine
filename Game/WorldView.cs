using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>Keeps one mesh per chunk in step with the Sim world.</summary>
public partial class WorldView : Node3D
{
    private const int RebuildsPerFrame = 16;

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
        _world.MarkAllDirty();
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

        for (int n = 0; n < RebuildsPerFrame && _queue.Count > 0; n++)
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
