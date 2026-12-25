using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;

/// <summary>
/// What only this game has in its world: the hose on the ground, the water, floors that flicker before they fall and the
/// dust when they do; and it puts those who lie, crawl or are carried into that position.
/// </summary>
public partial class BrigadeEffects : Node3D
{
    private BrigadeGame _game = null!;
    private WorldView _view = null!;
    private IReadOnlyList<AgentView> _people = null!;
    private MeshInstance3D? _hose, _nozzle;
    private readonly StandardMaterial3D _canvas = new() { AlbedoColor = new Color(0.86f, 0.74f, 0.48f), Roughness = 0.9f, EmissionEnabled = true, Emission = new Color(0.86f, 0.70f, 0.40f), EmissionEnergyMultiplier = 0.22f };
    private readonly StandardMaterial3D _water = new()
    {
        AlbedoColor = new Color(0.72f, 0.88f, 1f, 0.62f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.1f,
        EmissionEnabled = true, Emission = new Color(0.45f, 0.70f, 0.95f), EmissionEnergyMultiplier = 0.45f,
    };
    private readonly MeshInstance3D _stream = new() { Name = "Stream", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly ImmediateMesh _streamMesh = new();
    private SoftPuffs _spray = null!, _dust = null!;
    private CellOverlay _creaks = null!, _puddles = null!;
    private int _hoseSeen = -1;
    private Cutaway _cutSeen = Cutaway.None;
    private double _time, _spraySince, _lookIn;
    private readonly List<BrokenEvent> _fallen = new();

    public static BrigadeEffects Create(BrigadeGame game, WorldView view, IReadOnlyList<AgentView> people)
    {
        // After the figures, which put themselves upright in every frame.
        var node = new BrigadeEffects { Name = "Effects", _game = game, _view = view, _people = people, ProcessPriority = 30 };
        node._stream.Mesh = node._streamMesh;
        node._stream.MaterialOverride = node._water;
        node.AddChild(node._stream);
        node._spray = SoftPuffs.Create(160);
        node.AddChild(node._spray);
        node._dust = SoftPuffs.Create(200);
        node.AddChild(node._dust);
        node._puddles = CellOverlay.Create(game.World, view, new OverlayStyle(new Color(0.35f, 0.60f, 0.90f)) { Fill = 0.20f, LowFill = 0.12f, Line = 0, CellHint = 0, Layer = 0 });
        node.AddChild(node._puddles);
        node._creaks = CellOverlay.Create(game.World, view, new OverlayStyle(new Color(1f, 0.36f, 0.10f)) { Fill = 0.5f, Line = 1, CellHint = 1, Layer = 1, FadeSeconds = 0.05f });
        node.AddChild(node._creaks);
        game.CameDown += node.OnFallen;
        return node;
    }

    public override void _ExitTree() => _game.CameDown -= OnFallen;

    private void OnFallen(BrokenEvent e)
    {
        if (_fallen.Count < 60) _fallen.Add(e);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        Pose();
        ShowHose();
        ShowWater(delta);
        if ((_lookIn -= delta) <= 0)
        {
            _lookIn = 0.15;
            _creaks.Show(_game.Creaking.Select(p => p.Cell));
            _puddles.Show(_game.House.Cells().Where(c => _game.World.GetFill(c).Amt > 1));
        }
        // It flickers, and faster than anything else on the screen.
        _creaks.Strength = 0.35f + 0.65f * Mathf.Abs(Mathf.Sin((float)_time * 7));
        foreach (var e in _fallen)
        {
            var at = new Vector3(e.Piece.Cell.X + 0.5f, e.Piece.Cell.Y + 0.1f, e.Piece.Cell.Z + 0.5f);
            if (_view.IsHidden(e.Piece.Cell)) continue;
            _dust.Add(at, new Color(0.46f, 0.40f, 0.34f, 0.75f), 0.9f, 0.6f, 1.6f);
            _dust.Add(at + new Vector3(0.2f, -1.6f, 0.1f), new Color(0.40f, 0.35f, 0.30f, 0.6f), 1.1f, 0.4f, 2.2f, 0.25f);
        }
        _fallen.Clear();
    }

    private static Vector3 At(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);

    /// <summary>Figures stand upright by themselves; here they are laid down, bent, turned to the fire or taken up.</summary>
    private void Pose()
    {
        foreach (var view in _people)
        {
            if (_game.PersonOf(view.Agent) is not { } p) continue;
            float turn = view.Rotation.Y;
            switch (p.State)
            {
                case PersonState.Carried:
                    var carrier = _people[p.Leader];
                    var over = carrier.Basis.Orthonormalized() * new Vector3(-0.62f, 0, 0.02f);
                    view.Position = carrier.Position + new Vector3(0, 1.28f, 0) + over;
                    view.Rotation = new Vector3(0, carrier.Rotation.Y, -Mathf.Pi / 2);
                    break;
                case PersonState.Down or PersonState.Dead or PersonState.Asleep:
                    view.Position = At(view.Agent) + new Vector3(0, 0.22f, 0);
                    view.Rotation = new Vector3(-Mathf.Pi / 2, turn, 0);
                    break;
                case PersonState.Hiding:
                    view.Position = At(view.Agent) + new Vector3(0, 0.12f, 0);
                    view.Rotation = new Vector3(1.2f, turn, 0);
                    break;
                default:
                    if (p.Crawls) view.Rotation = new Vector3(1.05f, turn, 0);
                    else if (_game.Holder == p && _game.SprayAt is { } aim && !p.Agent.Moving)
                        view.Rotation = new Vector3(0, Mathf.Atan2(aim.X + 0.5f - view.Position.X, aim.Z + 0.5f - view.Position.Z), 0);
                    break;
            }
        }
    }

    // ---- the hose ----

    private void ShowHose()
    {
        int seen = _game.Hose.Count * 31 + (_game.Holder?.Id ?? 9);
        foreach (var c in _game.Hose) seen = seen * 31 + c.GetHashCode();
        if (seen == _hoseSeen && _cutSeen == _view.Cut) return;
        (_hoseSeen, _cutSeen) = (seen, _view.Cut);
        _hose?.QueueFree();
        _nozzle?.QueueFree();
        (_hose, _nozzle) = (null, null);

        var b = new ModelBuilder();
        var part = new List<Vector3>();
        for (int i = 0; i < _game.Hose.Count; i++)
        {
            var c = _game.Hose[i];
            if (_view.IsHidden(c)) { Piece(); continue; }
            // It does not lie as straight as a ruler.
            float wave = i == 0 || i == _game.Hose.Count - 1 ? 0 : 0.13f * Mathf.Sin(i * 1.9f);
            part.Add(new Vector3(c.X + 0.5f + wave, Nav.FeetHeight(_game.World, c) + 0.07f, c.Z + 0.5f - wave));
        }
        Piece();
        _hose = b.Build("Hose");
        AddChild(_hose);
        if (_game.Holder != null || _view.IsHidden(_game.NozzleCell)) return;
        var metal = new ModelBuilder();
        metal.Rod(metal.Paint(new Color(0.90f, 0.70f, 0.28f), 0.25f, 0.4f), new(0, 0.10f, -0.05f), new(0, 0.14f, 0.45f), 0.05f, 10);
        _nozzle = metal.Build("Nozzle");
        _nozzle.Position = new Vector3(_game.NozzleCell.X + 0.5f, Nav.FeetHeight(_game.World, _game.NozzleCell), _game.NozzleCell.Z + 0.5f);
        AddChild(_nozzle);

        void Piece()
        {
            if (part.Count > 1) PropKit.Curve(b, _canvas, 0.065f, part.ToArray());
            part.Clear();
        }
    }

    // ---- the water ----

    private void ShowWater(double delta)
    {
        _streamMesh.ClearSurfaces();
        if (_game.SprayHits is not { } hit || _game.Holder is not { } holder || _view.IsHidden(holder.Cell)) return;
        var view = _people[holder.Id];
        var from = view.Position + new Vector3(0, 1.05f, 0) + view.Basis.Orthonormalized() * new Vector3(0.15f, 0, 0.45f);
        var to = new Vector3(hit.X + 0.5f, hit.Y + 0.4f, hit.Z + 0.5f);
        float far = from.DistanceTo(to), high = Mathf.Min(0.7f, far * 0.09f);
        const int steps = 14, sides = 6;
        float thick = _game.Paired ? 0.075f : 0.05f;
        _streamMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Vector3 Middle(float t) => from.Lerp(to, t) + new Vector3(0, 4 * high * t * (1 - t), 0);
        for (int i = 0; i < steps; i++)
        {
            float a = i / (float)steps, c = (i + 1f) / steps;
            Vector3 p = Middle(a), q = Middle(c), along = (q - p).Normalized();
            var side = along.Cross(Vector3.Up).Normalized();
            var up = side.Cross(along);
            float Wide(float t, int n) => thick * (0.7f + 1.9f * t) * (1 + 0.22f * Mathf.Sin((float)_time * -34 + t * 40 + n));
            for (int s = 0; s < sides; s++)
            {
                Vector3 Out(int n) => side * Mathf.Cos(Mathf.Tau * n / sides) + up * Mathf.Sin(Mathf.Tau * n / sides);
                Vector3 o1 = Out(s), o2 = Out(s + 1);
                Corner(p + o1 * Wide(a, s), o1); Corner(q + o1 * Wide(c, s), o1); Corner(q + o2 * Wide(c, s + 1), o2);
                Corner(p + o1 * Wide(a, s), o1); Corner(q + o2 * Wide(c, s + 1), o2); Corner(p + o2 * Wide(a, s + 1), o2);
            }
        }
        _streamMesh.SurfaceEnd();
        if ((_spraySince += delta) < 0.05) return;
        _spraySince = 0;
        float n = (float)_time * 7.3f;
        _spray.Add(to + new Vector3(0.4f * Mathf.Sin(n * 3), 0.1f, 0.4f * Mathf.Cos(n * 5)), new Color(0.82f, 0.91f, 1f, 0.55f), 0.55f, 0.5f, 0.7f);
        if (_game.World.GetTemperature(hit) > 80) _spray.Add(to, new Color(0.92f, 0.93f, 0.95f, 0.5f), 1.0f, 1.4f, 1.6f);

        void Corner(Vector3 at, Vector3 normal)
        {
            _streamMesh.SurfaceSetNormal(normal);
            _streamMesh.SurfaceAddVertex(at);
        }
    }
}
