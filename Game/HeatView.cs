using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// Shows heat: a glowing marker for each heat source it is told about, and a debug overlay
/// with one small cube per cell that is warmer or colder than its surroundings.
/// </summary>
public partial class HeatView : Node3D
{
    private const double Interval = 0.2;
    /// <summary>Differences from ambient below this (°C) are not worth a cube.</summary>
    private const float Threshold = 1f;
    private const int FloatsPerCube = 16; // transform and colour

    private readonly Dictionary<Int3, Node3D> _markers = new();
    private World _world = null!;
    private WorldView? _cutFrom;
    private MultiMesh _cubes = null!;
    private MultiMeshInstance3D _cubesNode = null!;
    private float[] _buffer = Array.Empty<float>();
    private Mesh _core = null!, _halo = null!;
    private (long Version, Cutaway Cut) _seen = (-1, Cutaway.None);
    private double _wait;

    /// <summary>Whether the debug overlay is shown.</summary>
    public bool Overlay { get; set; }

    /// <param name="cutFrom">Heat that this view's <see cref="WorldView.Cut"/> hides is not drawn; null shows everything.</param>
    public void Init(World world, WorldView? cutFrom = null)
    {
        _world = world;
        _cutFrom = cutFrom;
        IsoCamera.IgnoreHeight(this);
        _cubes = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new BoxMesh
            {
                Size = Vector3.One,
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    VertexColorUseAsAlbedo = true,
                    VertexColorIsSrgb = true,
                },
            },
        };
        _cubesNode = new MultiMeshInstance3D
        {
            Multimesh = _cubes,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_cubesNode);

        _core = new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 16, Rings = 8 };
        _halo = new QuadMesh { Size = Vector2.One * 1.5f };
    }

    /// <summary>Marks a heat source; a target below ambient gets a cold marker. Marking a cell again replaces it.</summary>
    public void SetMarker(Int3 cell, int targetC)
    {
        RemoveMarker(cell);
        var color = targetC >= _world.AmbientTemperature
            ? new Color(1f, 0.42f, 0.10f).Lerp(new Color(1f, 0.85f, 0.55f), Math.Clamp(targetC / 800f, 0, 1))
            : new Color(0.35f, 0.70f, 1f);
        var marker = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Y + 0.4f, cell.Z + 0.5f) };
        marker.AddChild(new MeshInstance3D
        {
            Mesh = _core,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color.Lerp(Colors.White, 0.35f),
            },
        });
        marker.AddChild(new MeshInstance3D
        {
            Mesh = _halo,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ProximityFadeEnabled = true, // no hard line where the glow meets the floor
                ProximityFadeDistance = 0.6f,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                AlbedoColor = color,
                AlbedoTexture = new GradientTexture2D
                {
                    Fill = GradientTexture2D.FillEnum.Radial,
                    FillFrom = new Vector2(0.5f, 0.5f),
                    FillTo = new Vector2(1f, 0.5f),
                    Gradient = new Gradient
                    {
                        Offsets = new[] { 0f, 0.4f, 1f },
                        Colors = new[] { new Color(1, 1, 1, 0.8f), new Color(1, 1, 1, 0.25f), new Color(1, 1, 1, 0) },
                    },
                },
            },
        });
        marker.AddChild(new OmniLight3D { LightColor = color, LightEnergy = 2f, OmniRange = 5f });
        AddChild(marker);
        _markers[cell] = marker;
    }

    public void RemoveMarker(Int3 cell)
    {
        if (_markers.Remove(cell, out var marker)) marker.QueueFree();
    }

    public void ClearMarkers()
    {
        foreach (var marker in _markers.Values) marker.QueueFree();
        _markers.Clear();
    }

    public override void _Process(double delta)
    {
        var cut = _cutFrom?.Cut ?? Cutaway.None;
        foreach (var (cell, marker) in _markers) marker.Visible = !cut.IsHidden(cell);

        _cubesNode.Visible = Overlay;
        _wait -= delta;
        if (!Overlay || (_wait > 0 && _seen.Cut == cut) || _seen == (_world.TemperatureVersion, cut)) return;
        _wait = Interval;
        _seen = (_world.TemperatureVersion, cut);
        Rebuild(cut);
    }

    private void Rebuild(in Cutaway cut)
    {
        int count = 0;
        float ambient = _world.AmbientTemperature;
        foreach (var (cell, celsius) in _world.TemperatureCells())
        {
            float difference = celsius - ambient;
            if (cut.IsHidden(cell) || Math.Abs(difference) < Threshold || _world.IsFullSolid(cell)) continue;
            if ((count + 1) * FloatsPerCube > _buffer.Length)
                Array.Resize(ref _buffer, Math.Max(256 * FloatsPerCube, _buffer.Length * 2));

            float strength = Math.Clamp(MathF.Log10(Math.Abs(difference)) / 2.7f, 0, 1); // 1 at 500 °C
            float size = 0.10f + 0.28f * strength;
            var color = OverlayColor(difference, strength);
            int i = count++ * FloatsPerCube;
            Array.Clear(_buffer, i, FloatsPerCube);
            _buffer[i] = _buffer[i + 5] = _buffer[i + 10] = size;
            _buffer[i + 3] = cell.X + 0.5f;
            _buffer[i + 7] = cell.Y + 0.5f;
            _buffer[i + 11] = cell.Z + 0.5f;
            _buffer[i + 12] = color.R;
            _buffer[i + 13] = color.G;
            _buffer[i + 14] = color.B;
            _buffer[i + 15] = color.A;
        }

        int capacity = _buffer.Length / FloatsPerCube;
        if (capacity == 0) return;
        if (_cubes.InstanceCount != capacity) _cubes.InstanceCount = capacity;
        _cubes.VisibleInstanceCount = count;
        _cubes.Buffer = _buffer;
    }

    /// <summary>Blue below ambient; above it from yellow (a little warm) to deep red (hundreds of degrees).</summary>
    private static Color OverlayColor(float difference, float strength) => difference < 0
        ? new Color(0.45f, 0.75f, 1f).Lerp(new Color(0.10f, 0.20f, 1f), strength) with { A = 0.35f + 0.5f * strength }
        : new Color(1f, 0.92f, 0.35f).Lerp(new Color(0.95f, 0.08f, 0.05f), strength) with { A = 0.25f + 0.6f * strength };
}
