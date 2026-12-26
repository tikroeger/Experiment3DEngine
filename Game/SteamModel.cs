using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// What one can see of the state of a machine, by name: "speed", "fire", "level", and its faults, "dry_bearing", "loose_big_end" and whatever else a game tells. A model asks for the names it
/// knows and leaves the others alone, so a new condition needs no change here. All go from 0 to 1 unless noted; what was never told is 0, or what
/// <see cref="Usual"/> says.
/// </summary>
public sealed class SteamSigns
{
    /// <summary>A machine in good order of which nothing has been told.</summary>
    private static readonly Dictionary<string, float> Usual = new() { ["speed"] = 0.75f, ["air"] = 0.5f, ["level"] = 0.65f, ["served"] = 0.8f, ["wanted"] = 0.8f };
    private readonly Dictionary<string, float> _told = new();

    /// <summary>Angle of its shaft in radians.</summary>
    public float Turn { get; set; }

    public float this[string name]
    {
        get => _told.TryGetValue(name, out float v) ? v : Usual.GetValueOrDefault(name);
        set => _told[name] = value;
    }

    // The names that the models of <see cref="SteamProps"/> know.

    /// <summary>0 stands, 0.75 is the speed it is made for, 1 is dangerous.</summary>
    public float Speed => this["speed"];
    /// <summary>Where a pump that goes to and fro is in its stroke: 0 and 1 are the start, a half the far end.</summary>
    public float Stroke => 0.5f - 0.5f * Mathf.Cos(Mathf.Tau * this["stroke"]);

    /// <summary>
    /// How clearly a fault is to be seen, 0 to 1. Up to 0.2 it cannot even be heard and shows nothing; from there a first small sign grows until at 0.5
    /// nobody can miss it, and at 1 the thing breaks. Every fault goes through this, so that they all give the same warning.
    /// </summary>
    public float Seen(string fault)
    {
        float v = this[fault];
        return v <= 0.2f ? 0 : v < 0.5f ? 0.6f * Mathf.Pow((v - 0.2f) / 0.3f, 1.5f) : Mathf.Min(1, 0.6f + 0.8f * (v - 0.5f));
    }

    /// <summary>The big end of the connecting rod has play: the engine jerks at each end of its stroke.</summary>
    public float Knock => Mathf.Max(Seen("loose_big_end"), Seen("knock"));
    /// <summary>How far beyond its proper speed it is, 0 to 1: then belts ripple and the exhaust blows thick, so that one need not look at the governor.</summary>
    public float Racing => Mathf.Clamp((Speed - 0.80f) / 0.20f, 0, 1);
    /// <summary>
    /// How far the cylinder of an engine is jerked along its axis at this moment, in metres. Only what sits on the frame trembles: a foundation and
    /// iron bolted to it never move, or the engine looks as if it stood loose on the ground.
    /// </summary>
    public float Tremble => 0.012f * Knock * SteamModel.Jerk(Turn) + 0.008f * Racing * Mathf.Sin(Turn);
    /// <summary>How starved of air a fire is, 0 to 1: it smokes out of its door.</summary>
    public float Choking => Fire <= 0.02f ? 0 : Mathf.Clamp((0.32f - Air) / 0.22f, 0, 1);

    /// <summary>How much burns. What colour it has depends on the air as well.</summary>
    public float Fire => this["fire"];
    /// <summary>0.5 is just right; with less the fire is dark and lazy, with more pale and thin.</summary>
    public float Air => this["air"];
    /// <summary>How far the fire door stands open.</summary>
    public float Door => this["door"];
    public float Pressure => this["pressure"];
    public float Level => this["level"];

    /// <summary>How hot the fire looks, 0 to 1.</summary>
    public float Heat => Fire <= 0 ? 0 : Mathf.Clamp(0.25f + 0.25f * Fire + 0.75f * (Air - 0.3f), 0.12f, 1);
}

/// <summary>
/// A model with parts that show how the machine is: <see cref="Show"/> puts all of them where they belong. It knows nothing of the simulation,
/// so it runs in a gallery as well as in a game.
/// </summary>
public sealed partial class SteamModel : Node3D
{
    private readonly List<Action<SteamSigns, float>> _moves = new();
    private readonly List<(Vector3 At, float Phase)> _glands = new();
    private readonly List<(Vector3 At, float Radius, bool Low)> _stacks = new();
    private float _time, _last, _puffed;

    /// <summary>A part and how it moves; it gets the signs and a clock in seconds.</summary>
    public SteamModel With(Node3D part, Action<Node3D, SteamSigns, float>? move = null)
    {
        AddChild(part);
        if (move != null) _moves.Add((signs, time) => move(part, signs, time));
        return this;
    }

    /// <summary>Another model inside this one that is shown with the same signs.</summary>
    public SteamModel Also(SteamModel other)
    {
        AddChild(other);
        _others.Add(other);
        return this;
    }

    private readonly List<SteamModel> _others = new();

    /// <summary>A place where steam blows out twice in a turn with "leaking_gland".</summary>
    public SteamModel Gland(Vector3 at, float phase = 0)
    {
        _glands.Add((at, phase));
        return this;
    }

    /// <summary>A place where smoke comes out while there is a fire: "smoke" is how black it is, from a thin haze to soot.</summary>
    /// <param name="low">A short stack, seen from above: its smoke stays low, and in a steady fire it is a brownish grey, lighter than the dark ground behind it and darker than any steam.</param>
    public SteamModel Smokes(Vector3 at, float radius, bool low = false)
    {
        _stacks.Add((at, radius, low));
        return this;
    }

    /// <summary>
    /// What smoke looks like, by which one reads a fire from afar: next to nothing (0), a thin light haze as it should be (0.1), grey (0.3), dark (0.6), black (1).
    /// Each of these is told apart from the others at a glance, against the sky as well as against brick.
    /// </summary>
    public static Color SmokeTone(float soot)
    {
        for (int i = 1; i < Smokiness.Length; i++)
            if (soot <= Smokiness[i].At) return Smokiness[i - 1].Tone.Lerp(Smokiness[i].Tone, (soot - Smokiness[i - 1].At) / (Smokiness[i].At - Smokiness[i - 1].At));
        return Smokiness[^1].Tone;
    }

    private static readonly (float At, Color Tone)[] Smokiness =
    {
        (0, new(0.80f, 0.77f, 0.73f, 0.05f)), (0.1f, new(0.72f, 0.67f, 0.61f, 0.20f)), (0.3f, new(0.23f, 0.205f, 0.195f, 0.60f)), (0.6f, new(0.085f, 0.077f, 0.075f, 0.84f)), (1, new(0.022f, 0.020f, 0.020f, 0.97f)),
    };

    public void Show(SteamSigns signs, float dt, SoftPuffs? puffs = null)
    {
        _time += dt;
        foreach (var move in _moves) move(signs, _time);
        foreach (var other in _others) other.Show(signs, dt, puffs);
        float leak = signs.Seen("leaking_gland"); // and nothing else: steam at the rod always means the packing
        if (puffs != null && leak > 0 && _last != signs.Turn)
            foreach (var (at, phase) in _glands)
                for (int half = 0; half < 2; half++)
                    if (Passed(_last, signs.Turn, phase + half * Mathf.Pi))
                        for (int i = 0; i < 1 + (int)(4 * leak); i++)
                            puffs.Add(GlobalTransform * (at + new Vector3(0.10f * (i % 3 - 1), 0.05f * (i % 2), 0)), new Color(0.93f, 0.90f, 0.86f, 0.18f + 0.40f * leak), 0.22f + 0.40f * leak, 0.5f + 0.9f * leak, 0.7f + 0.5f * leak, 0.02f * i);
        if (puffs != null && _last != signs.Turn && Passed(_last, signs.Turn, 0.4f))
            foreach (var at in _chuffs)
                for (int i = 0; i < 2 + (int)(3 * signs.Racing); i++)
                    puffs.Add(GlobalTransform * (at + Vector3.Up * 0.10f * i), new Color(0.93f, 0.90f, 0.86f, 0.40f + 0.35f * signs.Racing), 0.18f + 0.05f * i + 0.22f * signs.Racing, 1.0f + 1.6f * signs.Racing, 1.0f + 0.4f * signs.Racing, 0.025f * i);
        _last = signs.Turn;
        if (puffs != null)
        {
            Joints(signs, puffs);
            Drip(signs, puffs);
            Mouths(signs, puffs);
            Exhausts(signs, puffs);
            Wafts(signs, puffs);
            Burns(signs, puffs);
            Plumes(signs, puffs);
        }
        if (puffs == null || signs.Fire <= 0.02f || _stacks.Count == 0 || _time - _puffed < 0.22f) return;
        _puffed = _time;
        float soot = Mathf.Clamp(signs["smoke"], 0, 1);
        var tone = SmokeTone(soot);
        foreach (var (at, radius, low) in _stacks)
            if (low) puffs.Add(GlobalTransform * at, new Color(0.37f, 0.325f, 0.285f, 0.60f).Lerp(new(0.05f, 0.045f, 0.045f, 0.92f), Mathf.SmoothStep(0.45f, 0.75f, soot)), radius * (2.2f + 1.6f * soot), 1.5f, 3.4f);
            else puffs.Add(GlobalTransform * at, tone, radius * (1.9f + 2.6f * soot), 2.6f + 1.4f * signs.Fire, 2.6f + 1.8f * soot);
    }

    /// <summary>
    /// A bearing: with "dry_bearing" the grey smoke of burnt oil rises from it, darker than any steam, so that one sees from afar which machine it is;
    /// soon its ring glows. <paramref name="radius"/> is that of the brass around the shaft, which lies along X.
    /// </summary>
    public SteamModel Bearing(Vector3 at, float radius, float wide)
    {
        var paint = new StandardMaterial3D { AlbedoColor = new(0.16f, 0.07f, 0.04f), Roughness = 0.6f, EmissionEnabled = true, Emission = new(1f, 0.16f, 0.03f) };
        var ring = new MeshInstance3D { Name = "HotBearing", Mesh = ModelKit.Disc(paint, radius * 1.10f, wide * 1.10f, 0.01f, 24), Position = at, RotationDegrees = new(0, 0, 90), Visible = false };
        var light = new OmniLight3D { LightColor = new(1f, 0.24f, 0.06f), OmniRange = 1.5f + 5 * radius, LightSpecular = 0.3f };
        ring.AddChild(light);
        // Dark and dense right over the brass, where it hangs, and lighter in a column above the machine: all dark it was lost at dusk, all light it was taken for mist.
        _joints.Add(new("dry_bearing", at + Vector3.Up * 1.5f * radius, new(0.050f, 0.044f, 0.046f), 0.30f + radius, 0.55f, 1.6f, 0.045f));
        _joints.Add(new("dry_bearing", at + Vector3.Up * radius, new(0.34f, 0.35f, 0.37f), 0.40f + radius, 2.0f, 2.7f, 0.050f));
        return With(ring, (n, s, t) =>
        {
            float hot = Mathf.Clamp((s.Seen("dry_bearing") - 0.05f) / 0.55f, 0, 1);
            n.Visible = hot > 0;
            paint.EmissionEnergyMultiplier = 3.5f * hot * Flicker(t);
            light.LightEnergy = 3.2f * hot * Flicker(t);
        }).Sparks(at, radius);
    }

    /// <summary>
    /// A few sparks that a dry shaft throws off its bearing: small, bright and moving, as nothing else is among all the steam and lamps. One burst in <c>every</c> seconds, so
    /// that even at four times the pace there are fewer than three a second, and no light with it.
    /// </summary>
    private SteamModel Sparks(Vector3 at, float radius)
    {
        const int most = 14;
        const float every = 1.8f, lasts = 1.1f;
        var paint = new StandardMaterial3D { AlbedoColor = new(0.9f, 0.6f, 0.2f), EmissionEnabled = true, Emission = new(1f, 0.60f, 0.18f), EmissionEnergyMultiplier = 2.6f, // brighter, and the glow round them would be a flash
           
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 2 }; // drawn after the smoke, which would hide them
        var bit = new BoxMesh { Size = new(0.035f, 0.035f, 0.26f), Material = paint };
        var bits = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = bit, InstanceCount = most };
        var node = new MultiMeshInstance3D { Name = "Sparks", Multimesh = bits, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new(new(-2.5f, -1.5f, -2.5f), new(5, 4.5f, 5)), Visible = false };
        return With(node, (n, s, t) =>
        {
            float seen = s.Seen("dry_bearing"), since = Mathf.PosMod(t, every);
            n.Visible = seen > 0 && s.Speed > 0.05f && since < lasts; // from the first chirp on: the ear asks where, and the eye is to have the answer
            if (!n.Visible) return;
            int burst = Mathf.FloorToInt(t / every), count = Mathf.Min(most, 7 + (int)(10 * seen));
            for (int i = 0; i < most; i++)
            {
                float Any(int salt) => Mathf.PosMod(Mathf.Sin((burst * 37 + i * 11 + salt) * 12.9898f) * 43758.547f, 1);
                float left = lasts * (0.55f + 0.45f * Any(1)), gone = since - 0.25f * Any(2), size = i < count && gone > 0 && gone < left ? 1 - gone / left : 0;
                // Off the top of the shaft to both sides, then down.
                var way = new Vector3(1.6f * (Any(3) - 0.5f), 1.9f + 1.7f * Any(4), (Any(5) < 0.5f ? -1 : 1) * (0.7f + 1.5f * Any(6)));
                var now = way + Vector3.Down * 4.2f * gone;
                var place = way * gone + Vector3.Down * 2.1f * gone * gone + Vector3.Up * radius;
                if (place.Y < 0.03f - at.Y) size = 0;
                bits.SetInstanceTransform(i, new(Basis.LookingAt(now, Mathf.Abs(now.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up).Scaled(Vector3.One * Mathf.Max(0.0001f, Mathf.Sqrt(size))), place));
            }
        });
    }

    /// <summary>
    /// The drain cocks of a cylinder, at its foot. "drains" is how much water still stands in it, 1 to 0: that shoots out in an arc with a little steam, and leaves a puddle
    /// that dries once it is over. Brass cocks that are always there, so that one knows where to look.
    /// </summary>
    /// <param name="at">Between the two cocks; they point along +Z.</param>
    /// <param name="floor">How far below that the water falls.</param>
    public SteamModel Drains(Vector3 at, float apart, float floor)
    {
        const int each = 16;
        const float lasts = 0.62f;
        float down = (floor + 0.35f * lasts) * 2 / (lasts * lasts), wet = 0, before = -1;
        var water = new StandardMaterial3D { AlbedoColor = new(0.42f, 0.66f, 0.80f), Roughness = 0.1f, EmissionEnabled = true, Emission = new(0.22f, 0.44f, 0.56f), EmissionEnergyMultiplier = 0.45f }; // bluer than steam
        var drops = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new(0.045f, 0.045f, 0.15f), Material = water }, InstanceCount = 2 * each };
        var jets = new MultiMeshInstance3D { Name = "Drains", Multimesh = drops, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new(new(-1, -floor - 0.2f, -0.2f), new(2, floor + 0.8f, 1.6f)), Visible = false };
        With(jets, (n, s, t) =>
        {
            float left = Mathf.Clamp(s["drains"], 0, 1);
            n.Visible = left > 0;
            if (left <= 0) return;
            for (int i = 0; i < 2 * each; i++)
            {
                int side = i < each ? -1 : 1, k = i % each;
                float gone = Mathf.PosMod(t + (k + 0.5f * (side + 1) / 2) * lasts / each, lasts), shake = Mathf.Sin(k * 7.3f + side) * 0.07f;
                var way = new Vector3(side * 0.12f + shake, 0.35f + shake, 0.95f + 0.45f * left);
                var place = way * gone + Vector3.Down * 0.5f * down * gone * gone + Vector3.Right * side * apart / 2;
                // Less and less water: every other drop fails, then most.
                float size = k % 4 < 1 + 3 * left ? 0.6f + 0.4f * left : 0.0001f;
                drops.SetInstanceTransform(i, new(Basis.LookingAt(way + Vector3.Down * down * gone, Vector3.Up).Scaled(Vector3.One * size), place));
            }
        });
        var film = new StandardMaterial3D { AlbedoColor = new(0.05f, 0.045f, 0.04f, 0.62f), Roughness = 0.12f, MetallicSpecular = 0.4f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        var puddle = new MeshInstance3D { Name = "Puddle", Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.004f, RadialSegments = 36, Rings = 0, Material = film }, Position = at + new Vector3(0, 0.006f - floor, 0.72f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        With(puddle, (n, s, t) =>
        {
            float dt = before < 0 ? 0 : t - before;
            before = t;
            wet = Mathf.MoveToward(wet, s["drains"] > 0 ? 1 : 0, dt / (s["drains"] > 0 ? 5 : 25));
            n.Visible = wet > 0.02f;
            n.Scale = new(1.7f * Mathf.Sqrt(Mathf.Max(wet, 0.01f)), 1, 0.8f * Mathf.Sqrt(Mathf.Max(wet, 0.01f)));
        });
        foreach (int side in new[] { -1, 1 }) _drains.Add(at + new Vector3(side * apart / 2, 0, 0.10f));
        return this;
    }

    private readonly List<Vector3> _drains = new();
    private float _drained;

    private void Drip(SteamSigns signs, SoftPuffs puffs)
    {
        if (_drains.Count == 0 || signs["drains"] <= 0 || _time < _drained) return;
        _drained = _time + 0.32f;
        foreach (var at in _drains) puffs.Add(GlobalTransform * at, new Color(0.93f, 0.92f, 0.90f, 0.42f), 0.32f, 0.55f, 1.1f);
    }

    /// <summary>A joint out of which steam blows, a thread at first and then a plume.</summary>
    public SteamModel Joint(string fault, Vector3 at, float radius)
    {
        _joints.Add(new(fault, at, new(0.93f, 0.90f, 0.86f), radius, 1.5f, 1.1f, 0.05f));
        return this;
    }

    /// <summary>An open exhaust: a small puff with each turn of the wheel, and thick quick ones when the engine races.</summary>
    public SteamModel Chuffs(Vector3 at)
    {
        _chuffs.Add(at);
        return this;
    }

    private readonly List<Vector3> _chuffs = new();

    /// <summary>Where the spent steam of a pump goes out, with a puff each time "stroke" begins anew.</summary>
    public SteamModel Exhaust(Vector3 at)
    {
        _exhausts.Add(at);
        return this;
    }

    /// <summary>Where steam wafts off while "served" says that warmth comes: thin and seldom with little of it, white and thick with plenty.</summary>
    public SteamModel Steams(Vector3 at, float radius)
    {
        _wafts.Add((at, radius));
        return this;
    }

    private readonly List<(Vector3 At, float Radius)> _wafts = new();
    private float _wafted;

    private void Wafts(SteamSigns signs, SoftPuffs puffs)
    {
        float served = Mathf.Clamp(signs["served"], 0, 1);
        if (_wafts.Count == 0 || served < 0.03f || _time < _wafted) return;
        _wafted = _time + 0.70f - 0.45f * served;
        int i = 0;
        foreach (var (at, radius) in _wafts)
            puffs.Add(GlobalTransform * (at + new Vector3(radius * Mathf.Sin(_time * 3.7f + i++), 0, radius * Mathf.Cos(_time * 2.9f + i))), new Color(0.97f, 0.95f, 0.92f, 0.06f + 0.42f * served), radius * (1.0f + 1.1f * served), 0.4f + 1.5f * served, 2.4f);
    }

    /// <summary>
    /// The open end of an exhaust pipe on a roof: "blows" is how much steam comes out. With "strokes" it comes in time with the shaft, twice in a turn, as from an engine with a piston, by which one hears and
    /// sees from afar how fast it runs; without, in one even plume, as from a turbine.
    /// </summary>
    public SteamModel Blows(Vector3 at, float radius)
    {
        _blows.Add((at, radius));
        return this;
    }

    private readonly List<(Vector3 At, float Radius)> _blows = new();
    private float _blown, _lastTurn;

    private void Plumes(SteamSigns signs, SoftPuffs puffs)
    {
        float much = Mathf.Clamp(signs["blows"], 0, 1), turn = signs.Turn;
        bool strokes = signs["strokes"] > 0.5f, now = strokes ? turn != _lastTurn && (Passed(_lastTurn, turn, 0) || Passed(_lastTurn, turn, Mathf.Pi)) : _time - _blown > 0.11f;
        _lastTurn = turn;
        if (_blows.Count == 0 || much < 0.02f || !now) return;
        _blown = _time;
        var tone = new Color(0.95f, 0.92f, 0.88f, (strokes ? 0.30f : 0.16f) + 0.34f * much);
        foreach (var (at, radius) in _blows)
            for (int i = 0; i < (strokes ? 3 : 1); i++)
                puffs.Add(GlobalTransform * (at + new Vector3(0.05f * Mathf.Sin(_time * 7 + i * 2), 0.10f * i, 0.05f * Mathf.Cos(_time * 5 + i))), tone, radius * (0.9f + 1.5f * much), 1.6f + 2.6f * much, 1.1f + 1.3f * much, 0.03f * i);
    }

    /// <summary>A winding that gets too hot with "hot_windings": thin brown smoke.</summary>
    public SteamModel Scorches(Vector3 at, float radius)
    {
        _joints.Add(new("hot_windings", at, new(0.36f, 0.27f, 0.19f), radius, 1.3f, 1.9f, 0.12f));
        return this;
    }

    /// <summary>A place where leather slips on iron and burns: brown smoke with "slips".</summary>
    public SteamModel Rubs(Vector3 at, float radius)
    {
        _rubs.Add((at, radius));
        return this;
    }

    private readonly List<(Vector3 At, float Radius)> _rubs = new();
    private float _rubbed;

    private void Burns(SteamSigns signs, SoftPuffs puffs)
    {
        float slips = Mathf.Clamp((signs["slips"] - 0.12f) / 0.6f, 0, 1);
        if (_rubs.Count == 0 || slips <= 0 || _time - _rubbed < 0.32f - 0.18f * slips) return;
        _rubbed = _time;
        foreach (var (at, radius) in _rubs) puffs.Add(GlobalTransform * at, new Color(0.40f, 0.30f, 0.20f, 0.22f + 0.45f * slips), radius * (0.8f + 1.2f * slips), 1.1f, 1.5f);
    }

    private readonly List<Vector3> _exhausts = new();
    private float _stroke;

    private void Exhausts(SteamSigns signs, SoftPuffs puffs)
    {
        float stroke = Mathf.PosMod(signs["stroke"], 1);
        if (stroke < _stroke - 0.3f)
            foreach (var at in _exhausts)
                for (int i = 0; i < 3; i++) puffs.Add(GlobalTransform * (at + Vector3.Up * 0.06f * i), new Color(0.93f, 0.90f, 0.86f, 0.55f), 0.17f + 0.04f * i, 0.9f, 0.9f, 0.03f * i);
        _stroke = stroke;
    }

    /// <summary>A fire door, out of which smoke rolls when the fire gets too little air. It is paler than soot, or nobody would see it before a black boiler in a dark room.</summary>
    public SteamModel FireMouth(Vector3 at, float wide)
    {
        _mouths.Add((at, wide));
        return this;
    }

    private readonly List<(Vector3 At, float Wide)> _mouths = new();
    private float _rolled;

    private void Mouths(SteamSigns signs, SoftPuffs puffs)
    {
        if (signs.Choking <= 0 || _time - _rolled < 0.16f) return;
        _rolled = _time;
        foreach (var (at, wide) in _mouths)
            puffs.Add(GlobalTransform * (at + new Vector3(wide * 0.35f * Mathf.Sin(_time * 5), 0, 0.10f)), new Color(0.23f, 0.195f, 0.175f, 0.80f * signs.Choking), 0.25f + wide * 1.5f, 2.6f, 3.0f);
    }

    private sealed record Place(string Fault, Vector3 At, Color Tone, float Radius, float Rise, float Seconds, float Every)
    {
        public float Next { get; set; }
    }

    private readonly List<Place> _joints = new();

    private void Joints(SteamSigns signs, SoftPuffs puffs)
    {
        foreach (var j in _joints)
        {
            float seen = signs.Seen(j.Fault);
            if (seen <= 0 || _time < j.Next) continue;
            if (j.Fault == "dry_bearing") seen = Mathf.Sqrt(seen); // by the time the ear has it and the card speaks of it, one sees where it is
            j.Next = _time + j.Every * (2.2f - 1.2f * seen);
            puffs.Add(GlobalTransform * j.At, new Color(j.Tone, 0.20f + 0.60f * seen), j.Radius * (0.6f + 1.4f * seen), j.Rise * (0.4f + 1.4f * seen), j.Seconds * (0.7f + 0.5f * seen));
        }
    }

    private static bool Passed(float from, float to, float angle) => Mathf.Floor((to - angle) / Mathf.Tau) != Mathf.Floor((from - angle) / Mathf.Tau);

    // ---- how things move ----

    /// <summary>
    /// A crank on a shaft along X with the cylinder towards +Z: where its pin is for an angle, how far the crosshead is from the shaft, and how the
    /// connecting rod between them leans.
    /// </summary>
    public static (Vector3 Pin, float Reach, float Lean) Crank(float turn, float throwOf, float rod)
    {
        float y = -Mathf.Sin(turn) * throwOf, z = Mathf.Cos(turn) * throwOf;
        return (new(0, y, z), z + Mathf.Sqrt(rod * rod - y * y), Mathf.Asin(y / rod));
    }

    /// <summary>How far a loose engine is thrown at this moment, -1 to 1: hard at each dead centre, then it dies away.</summary>
    public static float Jerk(float turn)
    {
        float since = Mathf.PosMod(turn, Mathf.Pi);
        return Mathf.Exp(-since * 5) * Mathf.Cos(since * 22) * (Mathf.PosMod(turn, Mathf.Tau) < Mathf.Pi ? 1 : -1);
    }

    private static readonly Color[] Heats = { new(0.05f, 0.02f, 0.02f), new(0.55f, 0.06f, 0.02f), new(1f, 0.24f, 0.04f), new(1f, 0.50f, 0.12f), new(1f, 0.80f, 0.42f) };

    /// <summary>The colour of a fire, by which one reads it.</summary>
    public static Color HeatColour(float heat)
    {
        float t = Mathf.Clamp(heat, 0, 1) * (Heats.Length - 1);
        int i = Mathf.Min((int)t, Heats.Length - 2);
        return Heats[i].Lerp(Heats[i + 1], t - i);
    }

    /// <summary>Fire never burns evenly.</summary>
    public static float Flicker(float time, float seed = 0) => 0.90f + 0.07f * Mathf.Sin(time * 7.3f + seed) + 0.05f * Mathf.Sin(time * 17.1f + seed * 3);

    private static Shader? _fire;

    /// <summary>A piece of fire with a paint of its own, <paramref name="high"/> metres high around its origin and seen from +Z; <see cref="Burn"/> sets it.</summary>
    public static MeshInstance3D Ember(Func<Material, Mesh> make, Vector3 at, float high)
    {
        var paint = new ShaderMaterial { Shader = _fire ??= GD.Load<Shader>("res://firebed.gdshader") };
        paint.SetShaderParameter("foot", -high / 2);
        paint.SetShaderParameter("head", high / 2);
        return new MeshInstance3D { Name = "Ember", Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Mesh = make(paint) };
    }

    public static void Burn(Node3D ember, float heat, float time, float strength = 1.6f)
    {
        var paint = (ShaderMaterial)((MeshInstance3D)ember).Mesh.SurfaceGetMaterial(0);
        paint.SetShaderParameter(PColour, HeatColour(heat));
        paint.SetShaderParameter(PHeat, heat);
        paint.SetShaderParameter(PStrength, strength * Flicker(time, ember.Position.X * 9));
        paint.SetShaderParameter(PClock, time);
    }

    private static readonly StringName PColour = "colour", PHeat = "heat", PStrength = "strength", PClock = "clock";
}
