using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Steam;

/// <summary>What the fitter has chalked on the ground: the places of a set that is being bought. The piece that comes next glows, those after it are faint.</summary>
public sealed partial class SteamMarks : Node3D
{
    private static readonly Color Chalk = new(1f, 0.90f, 0.66f), Amber = new(1f, 0.62f, 0.14f);
    private readonly StandardMaterial3D _next = Paint(Amber, 1), _fill = Paint(Amber, 0.2f), _later = Paint(Chalk, 0.30f);
    /// <summary>Around the glowing lines, so that they stand out by day and beside copper as well.</summary>
    private readonly StandardMaterial3D _casing = Paint(new(0.05f, 0.025f, 0.01f), 0.72f, behind: true);
    private readonly List<Aabb> _bodies = new();
    private SteamGame _game = null!;
    private (string Set, int Left) _drawn = ("", -1);
    private double _time;

    /// <summary>The set on show, or null.</summary>
    public SetDef? Shown { get; set; }
    /// <summary>The set the mouse is on in the shop: its places are shown as long as it stays there, and cannot be clicked. Only while none is chosen.</summary>
    public SetDef? Glimpse { get; set; }

    public static SteamMarks Create(SteamGame game)
    {
        var marks = new SteamMarks { Name = "Marks", _game = game };
        IsoCamera.IgnoreHeight(marks);
        return marks;
    }

    private static StandardMaterial3D Paint(Color color, float alpha, bool behind = false) => new()
    {
        RenderPriority = behind ? 0 : 1,
        AlbedoColor = color with { A = alpha }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    /// <summary>Does this ray meet any of the marks?</summary>
    public bool Meets(Vector3 from, Vector3 along) => Shown != null && _bodies.Any(b => b.IntersectsSegment(from, from + along * Pointer.Reach));

    /// <summary>Above the middle of the piece that comes next.</summary>
    public Vector3? Top { get; private set; }

    public override void _Process(double delta)
    {
        _time += delta;
        _next.AlbedoColor = Amber with { A = 0.88f + 0.12f * Mathf.Sin((float)_time * 4) };
        _fill.AlbedoColor = Amber with { A = 0.34f + 0.12f * Mathf.Sin((float)_time * 4) };
        var set = Shown ?? Glimpse;
        var key = set == null ? ("", 0) : (set.Name, set.Pieces.Sum(p => _game.Missing(p).Count));
        if (key == _drawn) return;
        _drawn = key;
        foreach (var child in GetChildren()) child.QueueFree();
        _bodies.Clear();
        Top = null;
        if (set == null) return;
        bool next = true;
        foreach (var piece in set.Pieces)
        {
            var items = _game.Missing(piece);
            if (items.Count == 0) continue;
            Draw(piece, items, next);
            next = false;
        }
    }

    private void Draw(PieceDef piece, IReadOnlyList<BuildItem> items, bool next)
    {
        var building = _game.Sim.Building;
        var line = next ? _next : _later;
        if (building.DefOf(piece.Thing)!.Form == BuildForm.Pipe)
        {
            var cells = items.Select(i => new Vector3(i.Cell.X, i.Cell.Y, i.Cell.Z) + Vector3.One * 0.5f).ToList();
            for (int i = 0; i < cells.Count; i++)
            {
                Box(cells[i], Vector3.One * 0.20f, line);
                _bodies.Add(new Aabb(cells[i] - Vector3.One * 0.45f, Vector3.One * 0.9f));
                if (i + 1 < cells.Count && cells[i].DistanceTo(cells[i + 1]) < 1.1f) Box((cells[i] + cells[i + 1]) / 2, (cells[i + 1] - cells[i]).Abs() * 0.8f + Vector3.One * 0.08f, line);
                if (next) Box(cells[i], Vector3.One * 0.30f, _casing);
            }
            if (next) Top = cells[cells.Count / 2] + Vector3.Up * 0.6f;
            return;
        }
        foreach (var item in items)
        {
            var size = building.SizeOf(item.Def, item.Rotation);
            var (low, wide) = (new Vector3(item.Cell.X, item.Cell.Y, item.Cell.Z) + Vector3.One * 0.04f, new Vector3(size.X, size.Y, size.Z) - Vector3.One * 0.08f);
            var middle = low + wide / 2;
            _bodies.Add(new Aabb(low - Vector3.One * 0.1f, wide + Vector3.One * 0.2f));
            if (next) Box(middle, wide, _fill);
            foreach (float a in new[] { -0.5f, 0.5f })
                foreach (float b in new[] { -0.5f, 0.5f })
                {
                    Edge(new(0, a * wide.Y, b * wide.Z), Vector3.Right * wide.X);
                    Edge(new(a * wide.X, 0, b * wide.Z), Vector3.Up * wide.Y);
                    Edge(new(a * wide.X, b * wide.Y, 0), Vector3.Back * wide.Z);
                }
            if (next) Top = middle + Vector3.Up * (wide.Y / 2 + 0.25f);

            void Edge(Vector3 at, Vector3 length)
            {
                Box(middle + at, length + Vector3.One * (next ? 0.055f : 0.04f), line);
                if (next) Box(middle + at, length + Vector3.One * 0.13f, _casing);
            }
        }
    }

    private void Box(Vector3 middle, Vector3 size, Material paint) =>
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = paint, Position = middle, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
}
