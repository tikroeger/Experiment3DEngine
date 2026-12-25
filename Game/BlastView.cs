using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// Shows a boiler that goes up: a flash, a ball of fire, sparks, a cloud of smoke that climbs, a jolt of the picture, and trails behind what flies
/// (which <see cref="FlightView"/> draws). What stays follows from the state alone and is there after a load as well: black ground around every
/// boiler that is broken. The torn boiler itself is shown by <see cref="MachineView"/>.
/// </summary>
public sealed partial class BlastView : Node3D
{
    private static readonly Color Black = new(0.09f, 0.08f, 0.08f, 0.85f), Grey = new(0.30f, 0.28f, 0.28f, 0.65f), Steam = new(0.95f, 0.96f, 0.98f, 0.70f), Fire = new(1f, 0.50f, 0.14f);

    private Simulation _sim = null!;
    private IsoCamera _camera = null!;
    private SoftPuffs _puffs = null!;
    private readonly Dictionary<int, Decal> _scorched = new();
    private readonly List<int> _gone = new();
    private static ImageTexture? _soot;
    private double _time, _look, _trail, _shakes, _lastBlast = -10;

    /// <summary>How fast the simulation goes compared with the clock: 0 while it is paused.</summary>
    public float Pace { get; set; } = 1;

    public static BlastView Create(Simulation sim, IsoCamera camera)
    {
        var view = new BlastView { Name = "Blasts", _sim = sim, _camera = camera, ProcessPriority = 13 };
        view.AddChild(view._puffs = SoftPuffs.Create(700));
        IsoCamera.IgnoreHeight(view);
        sim.Networks.Alarm += view.OnAlarm;
        sim.Flights.Happened += view.OnFlight;
        return view;
    }

    public override void _ExitTree()
    {
        _sim.Networks.Alarm -= OnAlarm;
        _sim.Flights.Happened -= OnFlight;
        if (_shakes > 0) (_camera.HOffset, _camera.VOffset) = (0, 0);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (Pace > 0 && _sim.Flights.Count > 0 && _time >= _trail)
        {
            _trail = _time + 0.03;
            Trails();
        }
        if ((_look -= delta) <= 0)
        {
            _look = 0.1;
            ShowScorched();
        }
        if (_shakes <= 0) return;
        _shakes = Math.Max(0, _shakes - delta * 1.6);
        float hard = 0.38f * (float)(_shakes * _shakes);
        (_camera.HOffset, _camera.VOffset) = (hard * Mathf.Sin((float)_time * 61), hard * Mathf.Sin((float)_time * 47 + 1));
    }

    // ---- what flies ----

    /// <summary>Smoke behind the plates, sparks of fire behind the coals.</summary>
    private void Trails()
    {
        foreach (var flight in _sim.Flights.All)
        {
            if (flight.Cause != "boiler") continue;
            bool ember = flight.Thing.Def.Name == PlantSite.Ember;
            _puffs.Add(new((float)flight.Position.X, (float)flight.Position.Y, (float)flight.Position.Z), ember ? new Color(Fire, 0.45f) : Grey, ember ? 0.13f : 0.30f, ember ? 0.05f : 0.25f, ember ? 0.22f : 1.1f);
        }
    }

    /// <summary>A coal hisses where it comes down.</summary>
    private void OnFlight(FlightNews news)
    {
        if (news is not { Kind: FlightNewsKind.Landed, Type: PlantSite.Ember }) return;
        for (int i = 0; i < 5; i++)
            _puffs.Add(new((float)news.Point.X + 0.7f * Mathf.Sin(i * 2.4f), (float)news.Point.Y + 0.2f, (float)news.Point.Z + 0.7f * Mathf.Cos(i * 2.4f)), new Color(Steam, 0.5f), 0.6f + 0.1f * i, 1.6f, 1.5f, delay: 0.06f * i);
    }

    // ---- the ground ----

    private void ShowScorched()
    {
        foreach (var m in _sim.Machines.All)
        {
            if (!m.Broken || !PlantSite.IsBoiler(_sim, m.Def) || m.Entity is not { Placement: EntityPlacement.Cells } e) continue;
            var at = new Vector3(e.Cell.X + e.Size.X / 2f, e.Cell.Y, e.Cell.Z + e.Size.Z / 2f);
            if (!_scorched.TryGetValue(m.Id, out var mark))
            {
                AddChild(_scorched[m.Id] = mark = new Decal { Size = new(11, 4.5f, 11), TextureAlbedo = _soot ??= Soot(), UpperFade = 0.3f, LowerFade = 0.1f, NormalFade = 0.25f, Rotation = new(0, m.Id, 0) });
                IsoCamera.IgnoreHeight(mark);
            }
            mark.Position = at;
        }
        _gone.Clear();
        foreach (int id in _scorched.Keys)
            if (_sim.Entities.Get(id) is not { Placement: EntityPlacement.Cells } e || _sim.Machines.Of(e) is not { Broken: true }) _gone.Add(id);
        foreach (int id in _gone)
        {
            _scorched[id].QueueFree();
            _scorched.Remove(id);
        }
    }

    /// <summary>Black in the middle, with rays that run out to the edge.</summary>
    private static ImageTexture Soot()
    {
        const int size = 256;
        var noise = new FastNoiseLite { Seed = 7, Frequency = 0.022f };
        var image = Image.CreateEmpty(size, size, true, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var from = new Vector2(x - size / 2f + 0.5f, y - size / 2f + 0.5f) / (size / 2f);
                float far = from.Length();
                var ray = from.Normalized() * 60;
                float reach = 0.62f + 0.42f * noise.GetNoise2D(ray.X * 2.2f, ray.Y * 2.2f) + 0.16f * noise.GetNoise2D(x * 2.5f + 500, y * 2.5f);
                float dark = 1 - Mathf.SmoothStep(reach * 0.35f, Mathf.Min(reach + 0.12f, 0.98f), far);
                image.SetPixel(x, y, new Color(0.035f, 0.03f, 0.028f, 0.94f * dark));
            }
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    // ---- the moment itself ----

    private void OnAlarm(NetworkAlarm alarm)
    {
        if (alarm.What != NetworkAlarmKind.Burst || _sim.Networks.Catalog.Kinds[alarm.Kind].Blast <= 0) return;
        var at = new Vector3(alarm.Cell.X + 0.5f, alarm.Cell.Y + 0.5f, alarm.Cell.Z + 0.5f);
        // It is told once for a whole boiler, and each of its cells gives its smoke. If a second one goes up with it, one flash is enough.
        bool first = _time - _lastBlast > 1;
        _lastBlast = _time;
        _shakes = 1;
        // What is added later is drawn over the rest: the steam lies over the fire of the first cell, and that of the others over the steam.
        Burning(at);
        if (first)
        {
            RollAway(at);
            Flash(at);
            Sparks(at);
        }
        foreach (var cell in _sim.Machines.CellsOf(alarm))
            if (cell != alarm.Cell) Burning(new Vector3(cell.X + 0.5f, cell.Y + 0.5f, cell.Z + 0.5f), Later);
    }

    /// <summary>Seconds by which the other cells of a boiler burn after the first: so the ball of fire lasts.</summary>
    private const float Later = 0.1f;

    /// <summary>The fire and smoke of one cell.</summary>
    private void Burning(Vector3 here, float later = 0)
    {
        for (int i = 0; i < 9; i++)
        {
            var way = Vector3.Right.Rotated(Vector3.Up, i * 2.4f) * 1.7f * Mathf.Sqrt(i / 9f);
            _puffs.Add(here + way + Vector3.Up * 0.4f, new Color(1f, 0.62f - 0.04f * (i % 4), 0.22f, 0.95f), 1.5f, 1.8f, 0.7f, delay: later + 0.01f * i);
            _puffs.Add(here + way * 1.3f, Black, 1.7f, 3.5f + 0.5f * (i % 4), 3.6f, delay: later + 0.18f + 0.05f * i);
            _puffs.Add(here + way * 0.5f + Vector3.Up * (1.5f + 0.3f * i), i % 3 == 0 ? Grey : Black, 1.5f + 0.1f * i, 5f, 5.0f, delay: later + 0.35f + 0.16f * i);
        }
    }

    /// <summary>Steam rolls away along the ground.</summary>
    private void RollAway(Vector3 at)
    {
        for (int i = 0; i < 26; i++)
            for (int ring = 0; ring < 2; ring++)
            {
                float odd = Mathf.PosMod(i * 0.618f + ring * 0.31f, 1); // no two alike, so that it is no string of balls
                _puffs.Add(at + Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 26 + ring + odd * 0.3f) * (1.6f + 1.7f * ring + 1.3f * odd) + Vector3.Down * (1.1f - 0.5f * odd), new Color(Steam, 0.35f + 0.3f * odd),
                    0.7f + 0.9f * odd, 0.3f + 0.7f * odd, 1.0f + 0.9f * odd, delay: 0.03f + 0.10f * ring + 0.06f * odd);
            }
    }

    private void Flash(Vector3 at)
    {
        var paint = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, DisableFog = true,
            AlbedoColor = new Color(1f, 0.86f, 0.60f, 0.95f), NoDepthTest = true,
        };
        var ball = new MeshInstance3D { Mesh = SoftMesh.Ball(paint, 1, 1, 1, 24), Position = at + Vector3.Up * 1.2f, Scale = Vector3.One * 0.6f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var light = new OmniLight3D { Position = at + Vector3.Up * 2, LightColor = new Color(1f, 0.72f, 0.42f), OmniRange = 17, LightEnergy = 16, OmniAttenuation = 0.8f };
        AddChild(ball);
        AddChild(light);
        var fade = CreateTween().SetParallel();
        fade.TweenProperty(ball, "scale", Vector3.One * 3.4f, 0.28).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
        fade.TweenProperty(paint, "albedo_color", new Color(1f, 0.42f, 0.08f, 0), 0.75).SetEase(Tween.EaseType.In);
        fade.TweenProperty(light, "light_energy", 0.0, 1.3).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quad);
        fade.Chain().TweenCallback(Callable.From(() =>
        {
            ball.QueueFree();
            light.QueueFree();
        }));
    }

    private void Sparks(Vector3 at)
    {
        var paint = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.72f, 0.28f), DisableFog = true };
        var sparks = new CpuParticles3D
        {
            Position = at + Vector3.Up * 0.5f, OneShot = true, Amount = 90, Lifetime = 1.7, Explosiveness = 1, Mesh = new BoxMesh { Size = new(0.045f, 0.30f, 0.045f), Material = paint },
            Direction = Vector3.Up, Spread = 75, InitialVelocityMin = 5, InitialVelocityMax = 13, Gravity = Vector3.Down * 9.8f, ParticleFlagAlignY = true, ScaleAmountMin = 0.5f, ScaleAmountMax = 1.2f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Emitting = true,
        };
        AddChild(sparks);
        sparks.Finished += sparks.QueueFree;
    }
}
