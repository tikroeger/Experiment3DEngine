using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;

/// <summary>
/// Shows everything that burns (<see cref="FireSim"/>): flames, sparks, light, char and embers, and a puff of steam or smoke when a
/// fire goes out. <c>AddChild(FireView.Create(sim, worldView))</c> is all a game needs. Smoke that spreads is gas and is drawn by
/// <see cref="GasView"/>.
///
/// Flames stand where a thing burns: on the free sides of a block, on both faces of a thin wall, on a floor, on the surface
/// of oil or coal, on and around an entity. While a wall, floor or door still holds, they are on the side that burns only, and
/// the other side slowly turns brown. Their places, sizes and movement come from where they are in the world and from
/// how much burns around them, not from the cell, so that a burning wall is one fire. Everything is drawn in one call.
///
/// The picture follows from the state alone, looked at ten times a second; a load shows it at once, and nothing depends on an
/// event arriving. Events only add short effects. What the cutaway or <see cref="Shows"/> hides is left out.
/// </summary>
public sealed partial class FireView : Node3D
{
    /// <summary>Drawn onto the world before gas, weather and fog.</summary>
    public const int CharPriority = -21;
    /// <summary>Seconds between looks at the fires, and the time in which one size turns into the next.</summary>
    private const float Interval = 0.1f;
    private const int Floats = 20;
    private const int Tongue = 0, Scrap = 1, Spark = 2;

    private sealed class Blaze
    {
        public FireInfo Info;
        /// <summary>Strength of the flames, and how strongly it glows: at the last look and the one before.</summary>
        public float Size, Before, Glow;
        public bool Burning, Shown;
        public FlameLook Look = null!;
        public ulong Seed;
        public float NextWisp;
    }

    private sealed class Lamp
    {
        public required OmniLight3D Light;
        public required MeshInstance3D Halo;
        public required ShaderMaterial HaloPaint;
        public Vector3 At, Goal;
        public float Energy, EnergyGoal, Reach, ReachGoal, Seed;
        public bool Wanted;
        /// <summary>If everything it stands for burns on the same side of walls: towards that side, and where along it they are.</summary>
        public Vector4 Wall;
        /// <summary>What the paint of its halo has been told of that.</summary>
        public Vector4 WallPainted;
    }

    private static Shader? _flameCode, _charCode, _haloCode, _scorchCode;
    private static readonly StringName PBlend = "blend", PGlow = "strength", PBurnt = "burnt", PHot = "hot", PSide = "side", PWall = "wall";

    private Simulation _sim = null!;
    private World _world = null!;
    private WorldView? _view;
    private FireStyle _style = null!;
    private CellPaint _char = null!;
    private SoftPuffs _puffs = null!;
    private readonly ShaderMaterial _flamePaint = new();
    private readonly ShaderMaterial _scorchPaint = new();
    private readonly MultiMesh _flames = new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true };
    private readonly MultiMeshInstance3D _flameNode = new() { Name = "Flames", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
    private float[] _buffer = Array.Empty<float>();
    private int _count;
    private Vector3 _low, _high;

    private readonly Dictionary<FireTarget, Blaze> _blazes = new();
    private readonly List<FireTarget> _gone = new();
    private readonly Dictionary<Int3, int> _crowd = new();
    /// <summary>What is painted with char. Cells to look at again because the world changed there.</summary>
    private readonly HashSet<FireTarget> _charred = new();
    private readonly HashSet<Int3> _touched = new();
    private readonly HashSet<int> _charredThings = new();
    private readonly Dictionary<(Int3 Block, int Way), Lamp> _lamps = new();
    private readonly Stack<Lamp> _spareLamps = new();
    private readonly List<(FireInfo Info, FireEnd? Why)> _news = new();
    private long _seen = -1;
    private Cutaway _cut = Cutaway.None;
    private float _since = Interval, _blend = 1;
    private double _time;
    private bool _instant = true, _reloaded = true, _still = true;

    /// <summary>
    /// Is something in this open cell to be seen? For fog of war: <c>fire.Shows = fog.InView</c>. Null shows everything. A
    /// fire is drawn if one of the open cells around it is in view.
    /// </summary>
    public Func<Int3, bool>? Shows { get; set; }
    /// <summary>The node that shows an entity, so that it is charred: <c>fire.NodeOf = e => things.NodeOf(e.Id)</c>. Without this, entities burn but do not turn black.</summary>
    public Func<Entity, Node3D?>? NodeOf { get; set; }
    /// <summary>
    /// Shows something in the node of an entity while all its parts stand as if it were shut: <c>fire.AtRest = (e, look) => things.AtRest(e.Id, look)</c>.
    /// So a door that is charred on one side is found to be so on the right one while it stands open. Without this, one that is met
    /// open is black on both sides until it is shut.
    /// </summary>
    public Action<Entity, Action<Node3D>>? AtRest { get; set; }

    /// <summary>Things drawn with flames or embers now, and the single tongues, scraps and sparks.</summary>
    public int BlazeCount => _blazes.Count;
    public int FlameCount => _count;
    public int LightCount => _lamps.Count;
    public double LastFrameMs { get; private set; }
    public double WorstFrameMs { get; private set; }

    /// <param name="view">Its cutaway is followed; null if nothing is ever cut.</param>
    public static FireView Create(Simulation sim, WorldView? view, FireStyle? style = null)
    {
        var fire = new FireView { Name = "FireView", _sim = sim, _world = sim.World, _view = view, ProcessPriority = 15 };
        IsoCamera.IgnoreHeight(fire);
        fire._char = CellPaint.Create(_charCode ??= GD.Load<Shader>("res://char.gdshader"), CharPriority, "burnt", "glow", "side");
        fire.AddChild(fire._char);
        fire._flamePaint.Shader = _flameCode ??= GD.Load<Shader>("res://flame.gdshader");
        fire._scorchPaint.Shader = _scorchCode ??= new Shader { Code = ScorchShader };
        fire._flames.Mesh = Drop(fire._flamePaint);
        fire._flameNode.Multimesh = fire._flames;
        fire.AddChild(fire._flameNode);
        fire._puffs = SoftPuffs.Create(0);
        fire.AddChild(fire._puffs);
        fire.Style = style ?? new FireStyle();

        sim.Fire.Extinguished += fire.OnExtinguished;
        sim.Fire.BurntOut += fire.OnBurntOut;
        fire._world.Changed += fire.OnChanged;
        fire._world.Reloaded += fire.OnReloaded;
        return fire;
    }

    public override void _ExitTree()
    {
        _sim.Fire.Extinguished -= OnExtinguished;
        _sim.Fire.BurntOut -= OnBurntOut;
        _world.Changed -= OnChanged;
        _world.Reloaded -= OnReloaded;
    }

    /// <summary>May be changed at any time.</summary>
    public FireStyle Style
    {
        get => _style;
        set
        {
            _style = value;
            _flamePaint.SetShaderParameter("core", value.Core);
            _flamePaint.SetShaderParameter("tip", value.Tip);
            _flamePaint.SetShaderParameter("brightness", value.Brightness);
            _flamePaint.SetShaderParameter("speed", value.Speed);
            _flamePaint.SetShaderParameter("sway", value.Sway);
            _char.SetParameter("char_colour", value.CharColor);
            _char.SetParameter("ember_colour", value.EmberColor);
            _char.SetParameter("char_cover", value.CharCover);
            _char.SetParameter("ember_strength", value.EmberStrength);
            _scorchPaint.SetShaderParameter("char_colour", value.CharColor);
            _scorchPaint.SetShaderParameter("ember_colour", value.EmberColor);
            _scorchPaint.SetShaderParameter("char_cover", value.CharCover);
            _puffs.Most = value.MaxPuffs;
            foreach (var blaze in _blazes.Values) blaze.Look = LookOf(blaze.Info);
            _seen = -1;
        }
    }

    /// <summary>The part of a flame's height that is below the ground it stands on, so that it is broad where it comes out.</summary>
    private const float Foot = 0.2f;

    /// <summary>A rounded flame of height 1 and width 1, slender at both ends; what stands on the ground is sunk by <see cref="Foot"/>.</summary>
    private static ArrayMesh Drop(Material material) => SoftMesh.Loft(material, new Ring[]
    {
        new(-0.12f, 0.01f, 0.01f), new(0.00f, 0.17f, 0.17f), new(0.13f, 0.36f, 0.36f), new(0.28f, 0.47f, 0.47f),
        new(0.44f, 0.40f, 0.40f), new(0.62f, 0.24f, 0.24f), new(0.82f, 0.09f, 0.09f), new(1.0f, 0.005f, 0.005f),
    }, sides: 9, smoothing: 1);

    // ---- what happens ----

    // Events come at moments of the simulation's choosing, perhaps in the middle of a step: they are only noted down.
    private void OnExtinguished(FireInfo info, FireEnd why) => Note(info, why);
    private void OnBurntOut(FireInfo info) => Note(info, null);
    private void Note(FireInfo info, FireEnd? why)
    {
        if (_news.Count < 64) _news.Add((info, why));
    }

    private void OnChanged(Int3 cell)
    {
        if (_charred.Count > 0) _touched.Add(cell);
    }

    private void OnReloaded() => _reloaded = true;

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        _time += delta;
        UpdateView((float)delta);
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (_time > 1) WorstFrameMs = Math.Max(WorstFrameMs, LastFrameMs);
    }

    private void UpdateView(float dt)
    {
        if (_reloaded)
        {
            // Nothing glides from what was there before to what the file holds.
            _reloaded = false;
            _instant = true;
            _blazes.Clear();
            _news.Clear();
            _puffs.Clear();
            _char.Clear();
            _charred.Clear();
            _touched.Clear();
            foreach (int id in _charredThings)
                if (_world.Entities.Get(id) is { } e) Scorch(e, 0, 0);
            _charredThings.Clear();
            foreach (var lamp in _lamps.Values) Rest(lamp);
            _lamps.Clear();
            FindCharred();
        }
        if (_news.Count > 0) Tell();

        var cut = _view?.Cut ?? Cutaway.None;
        bool recut = cut != _cut;
        _cut = cut;
        _since += dt;
        if (_since >= Interval || _instant || recut)
        {
            // While something burns, and while fog of war may uncover it, it is looked at each time; otherwise only for a new version.
            bool news = _seen != _sim.Fire.Version || recut || _instant;
            if (news || !_still || _blazes.Count > 0) Look();
            if (_touched.Count > 0) LookAtTouched();
            if (_charredThings.Count > 0) ScorchThings();
            _char.Flush();
            _since = 0;
            _instant = false;
        }
        if (_count > 0 || _blend < 1)
        {
            _blend = Mathf.Min(1, _blend + dt / Interval);
            _flamePaint.SetShaderParameter(PBlend, _blend);
        }
        if (_lamps.Count > 0) Shine(dt);
    }

    // ---- reading the simulation ----

    private void Look()
    {
        _seen = _sim.Fire.Version;
        foreach (var blaze in _blazes.Values) blaze.Burning = false;
        _crowd.Clear();
        var fires = _sim.Fire.BurningCount > 0 ? _sim.Fire.Fires : Array.Empty<FireInfo>();
        foreach (var info in fires)
        {
            if (!_blazes.TryGetValue(info.Target, out var blaze))
                _blazes[info.Target] = blaze = new Blaze { Look = LookOf(info), Seed = SeedOf(info.Target) };
            blaze.Info = info;
            blaze.Burning = true;
            if (!info.Choked) _crowd[info.Cell] = _crowd.GetValueOrDefault(info.Cell) + 1;
        }

        _count = 0;
        _gone.Clear();
        foreach (var (target, blaze) in _blazes)
        {
            blaze.Before = blaze.Size;
            float goal = blaze.Burning ? Strength(blaze) : 0, glow = blaze.Burning ? Glow(blaze) : 0;
            blaze.Size = _instant ? goal : Glide(blaze.Size, goal, blaze.Burning ? 0.30f : 0.45f);
            if (_instant) blaze.Before = blaze.Size;
            blaze.Glow = _instant ? glow : Glide(blaze.Glow, glow, 0.12f);
            blaze.Shown = IsShown(blaze.Info);
            // Embers fade for longer than flames, but only on something that is still there.
            if (!blaze.Burning && blaze.Size + blaze.Before + blaze.Glow <= 0) _gone.Add(target);

            if (target.Part == FirePart.Entity) _charredThings.Add(target.EntityId);
            else Char(target, Embers(target));
            if (!blaze.Shown) continue;
            if (blaze.Size + blaze.Before > 0) Place(blaze);
            if (blaze.Burning && blaze.Info.Choked) Smoulder(blaze);
        }
        foreach (var target in _gone) _blazes.Remove(target);
        _still = _blazes.Count == 0;
        Upload();
        Lights(fires);

        static float Glide(float from, float to, float share)
        {
            float now = from + (to - from) * share;
            return Math.Abs(now - to) < 0.012f ? to : now;
        }
    }

    private FlameLook LookOf(FireInfo info)
    {
        string? name = info.Target.Part == FirePart.Entity ? _world.Entities.Get(info.Target.EntityId)?.Def.Name : _world.Materials[info.Material].Name;
        return name != null && _style.Fuels.TryGetValue(name, out var look) ? look : _style.Flames;
    }

    /// <summary>How large the flames are to be, about 0 to 1.6: by age, by what is left, and by what burns around.</summary>
    private float Strength(Blaze blaze)
    {
        var info = blaze.Info;
        if (info.Choked) return 0; // no flame without air, see Smoulder
        float age = info.Age / 10f, grown = Mathf.SmoothStep(0, 1, age / Math.Max(_style.GrowSeconds, 0.01f));
        float size = 0.30f + 0.70f * grown;
        // Flares up for a moment when it catches.
        if (age < 0.7f) size += 0.35f * (1 - age / 0.7f);
        size *= info.Target.Part == FirePart.Fill
            ? 0.55f + 0.45f * Mathf.Sqrt(Math.Min(info.Fuel / 160f, 1))
            : 0.45f + 0.55f * Mathf.SmoothStep(0, 0.35f, info.Fuel / (float)Math.Max(info.Fuel + info.Burnt, 1));
        int around = 0;
        var c = info.Cell;
        for (int y = -1; y <= 0; y++)
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
            around += _crowd.GetValueOrDefault(new Int3(c.X + x, c.Y + y, c.Z + z));
        return size * (0.80f + 0.60f * Math.Min((around - 1) / 9f, 1));
    }

    private static float Glow(Blaze blaze)
    {
        var info = blaze.Info;
        float share = info.Burnt / (float)Math.Max(info.Burnt + info.Fuel, 1);
        float glow = info.Target.Part == FirePart.Fill ? Math.Min(info.Age / 60f, 1) : Mathf.SmoothStep(0, 0.35f, share);
        return blaze.Look.Embers * (0.15f + 0.85f * glow) * (info.Choked ? 0.45f : 1);
    }

    // ---- what is to be seen ----

    private Axis AxisOf(FireInfo info) => info.Target.Part == FirePart.Entity ? _world.Entities.Get(info.Target.EntityId)?.Axis ?? Axis.X : info.Target.Axis;

    /// <summary>From such a thing towards the side that burns; zero for all that burns on every side.</summary>
    private Vector3 Towards(FireInfo info) => info.Side == FaceSide.Both ? Vector3.Zero : Towards(info.Side, AxisOf(info));

    private static Vector3 Towards(FaceSide side, Axis axis)
    {
        if (side == FaceSide.Both) return Vector3.Zero;
        var across = axis switch { Axis.X => Vector3.Right, Axis.Y => Vector3.Up, _ => Vector3.Back };
        return side == FaceSide.Positive ? across : -across;
    }

    private bool IsShown(FireInfo info)
    {
        var t = info.Target;
        var c = t.IsFace ? t.Cell : info.Cell; // (that of the fire may be on the other side of a wall)
        bool oneSide = info.Side != FaceSide.Both;
        if (oneSide && Shows != null && !Shows(info.Cell)) return false;
        switch (t.Part)
        {
            case FirePart.Block:
                if (_cut.IsHidden(c)) return false;
                return Shows == null || Shows(c) || Beside(c);
            case FirePart.FaceX or FirePart.FaceZ:
                if (_cut.IsWallHidden(c, t.Axis)) return false;
                return Shows == null || Shows(c) || Shows(new FaceRef(c, t.Axis).Opposite);
            case FirePart.FaceY:
                if (_cut.IsHidden(c)) return false;
                return Shows == null || Shows(c) || Shows(c + Int3.Down);
            case FirePart.Fill:
                if (_cut.IsHidden(c)) return false;
                return Shows == null || Shows(c) || Shows(c + Int3.Up);
            default:
                if (_world.Entities.Get(t.EntityId) is { Placement: EntityPlacement.Face, Axis: not Axis.Y } e
                    ? _cut.IsWallHidden(e.Cell, e.Axis) && _cut.IsHidden(c) : _cut.IsHidden(c)) return false;
                return Shows == null || oneSide || Shows(c) || Shows(c + Int3.Up);
        }

        bool Beside(Int3 p)
        {
            foreach (var side in Sides)
                if (Shows!(p + side)) return true;
            return Shows!(p + Int3.Up);
        }
    }

    private static readonly Int3[] Sides = { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };

    // ---- flames ----

    // The same thing burns the same way in every run and after every load.
    private static ulong SeedOf(FireTarget t)
    {
        ulong h = (ulong)(uint)t.Cell.X * 0x9E3779B97F4A7C15 ^ (ulong)(uint)t.Cell.Y * 0xC2B2AE3D27D4EB4F ^ (ulong)(uint)t.Cell.Z * 0x165667B19E3779F9;
        return h ^ ((ulong)t.Part + 1) * 0xD6E8FEB86659FD93 ^ (ulong)(uint)t.EntityId * 0xFF51AFD7ED558CCD;
    }

    private static float Random(ulong seed, int n)
    {
        ulong h = seed + (ulong)(n + 1) * 0x9E3779B97F4A7C15;
        h = (h ^ h >> 30) * 0xBF58476D1CE4E5B9;
        h = (h ^ h >> 27) * 0x94D049BB133111EB;
        return ((h ^ h >> 31) >> 40) / (float)(1 << 24);
    }

    /// <summary>Some parts of a large fire are taller than others, over several metres and regardless of the cells.</summary>
    private static float Swell(Vector3 at) =>
        1 + 0.22f * Mathf.Sin(at.X * 0.9f + at.Z * 0.5f + at.Y) + 0.16f * Mathf.Sin(at.Z * 1.3f - at.X * 0.6f + 2);

    private void Place(Blaze blaze)
    {
        var (seed, look, info) = (blaze.Seed, blaze.Look, blaze.Info);
        // A flame is wider than a wall is thick: on one side only, it stands so far out that nothing of it shows on the other.
        var to = Towards(info);
        float apart = to == Vector3.Zero ? 0.05f : 0.05f + 0.55f * look.Width;
        // A wall is where its target says; the fire on it may be in the cell on the other side. A floor burns from below or above.
        var c = info.Target.Part is FirePart.FaceX or FirePart.FaceZ ? info.Target.Cell : info.Cell;
        var corner = new Vector3(c.X, c.Y, c.Z);
        // Inside a fire flames stay hot up to their ends; only at its upper edge do they cool to tips.
        float goesOn = Math.Min(_crowd.GetValueOrDefault(info.Cell + Int3.Up), 1);
        float ceiling = Ceiling(info.Target.Part == FirePart.Block ? c + Int3.Up : info.Cell);
        int n = 0;
        // The open cells that what is added next burns in, and the way towards the wall or block it burns on: no flame comes out
        // on the other side of a wall around them, but it may touch the thing that burns.
        Int3 first = info.Cell, last = info.Cell, own = default;
        bool kept = true;
        Bounds bounds = default;
        switch (info.Target.Part)
        {
            case FirePart.Block:
            {
                float top = _world.GetSolid(c) != MaterialTable.Air && _world.GetShape(c) == CellShape.Slab ? 0.5f : 1;
                bool open = top < 1 || !_world.IsFullSolid(c + Int3.Up) || _cut.IsHidden(c + Int3.Up);
                first = last = top < 1 ? c : c + Int3.Up;
                if (open) Level(top);
                foreach (var side in Sides)
                {
                    var beside = c + side;
                    if (_world.IsFullSolid(beside) || _world.WallBetween(c, beside)) continue;
                    var outward = new Vector3(side.X, 0, side.Z);
                    var foot = corner + new Vector3(0.5f, 0, 0.5f) + outward * 0.53f;
                    (first, last, own) = (beside, beside, new Int3(-side.X, 0, -side.Z));
                    Lick(foot, new Vector3(side.Z, 0, side.X), outward, 2, top);
                }
                break;
            }
            case FirePart.FaceX or FirePart.FaceZ:
            {
                var axis = info.Target.Axis;
                Vector3 along = axis == Axis.X ? Vector3.Back : Vector3.Right, across = axis == Axis.X ? Vector3.Right : Vector3.Back;
                bool low = _cut.IsWallLow(c, axis);
                float height = low ? ChunkMesher.LowWallHeight : 1;
                bool free = low || _world.GetFace(c + Int3.Up, axis) == MaterialTable.Air;
                var middle = corner + along * 0.5f;
                kept = false; // on top of the wall it is above those beside it
                if (free) Row(middle + to * apart + new Vector3(0, height - 0.05f, 0), along, 2, low ? 0.7f : 1);
                kept = true;
                var behind = new FaceRef(c, axis).Opposite;
                (first, last, own) = (c, c, behind - c);
                if (to.Dot(across) >= 0 && !_world.IsFullSolid(c)) Lick(middle + across * (ChunkMesher.WallHalf + 0.02f), along, across, low ? 1 : 2, height);
                (first, last, own) = (behind, behind, c - behind);
                if (to.Dot(across) <= 0 && !_world.IsFullSolid(behind)) Lick(middle - across * (ChunkMesher.WallHalf + 0.02f), along, -across, low ? 1 : 2, height);
                break;
            }
            case FirePart.FaceY:
                Level(to.Y < 0 ? 0.55f : ChunkMesher.FloorThickness); // from below, along the ceiling
                break;
            case FirePart.Fill:
                Level(FillHeight(c));
                break;
            default:
                if (_world.Entities.Get(info.Target.EntityId) is { } e) PlaceOn(e);
                break;
        }

        // Tongues over the whole cell, but not through the walls around it.
        void Level(float height)
        {
            float left = Edge(new(-1, 0, 0)), right = Edge(new(1, 0, 0)), back = Edge(new(0, 0, -1)), front = Edge(new(0, 0, 1));
            Spread(corner + new Vector3(left, height, back), Vector3.Right * (1 - left - right), Vector3.Back * (1 - back - front), 3, 1);
        }

        float Edge(Int3 side) => IsClosed(first, first + side, out _) || _world.IsFullSolid(first + side) ? 0.32f : 0;

        // Tongues spread over a level place, a little beyond its edges.
        void Spread(Vector3 from, Vector3 a, Vector3 b, int count, float scale)
        {
            count = Math.Max(1, (int)(count * look.Density + 0.5f));
            for (int i = 0; i < count; i++)
            {
                // Evenly, but not in rows.
                float u = (i + 0.15f + 0.7f * Random(seed, n)) / count, v = Random(seed, n + 1);
                Add(Tongue, from + a * (u * 1.1f - 0.05f) + b * (v * 1.1f - 0.05f), 0.8f + 0.5f * Random(seed, n + 2), scale, sunk: Foot);
                n += 3;
            }
            Loose(from + (a + b) * 0.5f, (a + b) * 0.42f, scale);
        }

        // Tongues along a line: the top of a wall.
        void Row(Vector3 middle, Vector3 along, int count, float scale)
        {
            for (int i = 0; i < count; i++, n += 3)
                Add(Tongue, middle + along * ((i + 0.2f + 0.6f * Random(seed, n)) / count - 0.5f), 0.85f + 0.5f * Random(seed, n + 1), scale, sunk: Foot);
            Loose(middle, along * 0.4f, scale);
        }

        // Tongues up a side of something.
        void Lick(Vector3 foot, Vector3 along, Vector3 outward, int count, float height)
        {
            count = Math.Max(1, (int)(count * look.Density + 0.5f));
            for (int i = 0; i < count; i++, n += 3)
            {
                float up = Random(seed, n + 1) * height * 0.8f - 0.1f;
                var at = foot + along * ((i + Random(seed, n)) / count - 0.5f) + outward * apart + new Vector3(0, up, 0);
                Add(Tongue, at, (1.05f + 0.55f * Random(seed, n + 2)) * (height < 1 ? 0.55f : 1), 1.0f, goesOn);
            }
        }

        void Loose(Vector3 middle, Vector3 half, float scale)
        {
            for (int i = 0; i < 2; i++, n += 3)
                Add(Scrap, middle + half * (Random(seed, n) * 2 - 1), 0.85f + 0.4f * Random(seed, n + 1), 0.45f * scale);
            if (Random(seed, 999) < look.Sparks && ceiling == float.MaxValue) Add(Spark, middle, 1, 1);
        }

        void PlaceOn(Entity e)
        {
            var size = e.Def.Size;
            if (e.Placement == EntityPlacement.Face)
            {
                var axis = e.Axis;
                var foot = new Vector3(e.Cell.X, e.Cell.Y, e.Cell.Z);
                if (to.Y < 0) ceiling = foot.Y;
                kept = axis != Axis.Y;
                if (axis == Axis.Y) { Spread(foot + new Vector3(0, to.Y < 0 ? -0.45f : 0.1f, 0), Vector3.Right * size.X, Vector3.Back * size.Z, 2 * size.X * size.Z, 0.7f); return; }
                Vector3 along = axis == Axis.X ? Vector3.Back : Vector3.Right, across = axis == Axis.X ? Vector3.Right : Vector3.Back;
                for (int y = 0; y < size.Y; y++)
                for (int i = 0; i < size.X; i++)
                {
                    var middle = foot + along * (i + 0.5f) + new Vector3(0, y, 0);
                    var front = e.Cell + new Int3(axis == Axis.X ? 0 : i, y, axis == Axis.X ? i : 0);
                    var behind = new FaceRef(front, axis).Opposite;
                    (first, last, own) = (front, front, behind - front);
                    if (e.Side != FaceSide.Negative && to.Dot(across) >= 0) Lick(middle + across * 0.16f, along, across, 2, 1);
                    (first, last, own) = (behind, behind, front - behind);
                    if (e.Side != FaceSide.Positive && to.Dot(across) <= 0) Lick(middle - across * 0.16f, along, -across, 2, 1);
                }
                kept = false;
                Loose(foot + to * apart + along * size.X * 0.5f + new Vector3(0, size.Y * 0.7f, 0), along * 0.4f * size.X, 1);
                return;
            }
            var extent = e.Size;
            var from = new Vector3(e.Cell.X, Nav.FeetHeight(_world, e.Cell), e.Cell.Z);
            float height = 0.75f * extent.Y;
            int area = extent.X * extent.Z;
            (first, last) = (e.Cell, e.Cell + new Int3(extent.X - 1, extent.Y - 1, extent.Z - 1));
            Spread(from + new Vector3(0.12f, height * 0.75f, 0.12f), Vector3.Right * (extent.X - 0.24f), Vector3.Back * (extent.Z - 0.24f), 3 * area, 0.85f);
            for (int i = 0; i < extent.X; i++)
            {
                Lick(from + new Vector3(i + 0.5f, 0, 0.06f), Vector3.Right, Vector3.Forward, 1, height);
                Lick(from + new Vector3(i + 0.5f, 0, extent.Z - 0.06f), Vector3.Right, Vector3.Back, 1, height);
            }
            for (int i = 0; i < extent.Z; i++)
            {
                Lick(from + new Vector3(0.06f, 0, i + 0.5f), Vector3.Back, Vector3.Left, 1, height);
                Lick(from + new Vector3(extent.X - 0.06f, 0, i + 0.5f), Vector3.Back, Vector3.Right, 1, height);
            }
        }

        void Add(int kind, Vector3 at, float height, float width, float goesOn = 0, float sunk = 0)
        {
            if (_buffer.Length < (_count + 1) * Floats) Array.Resize(ref _buffer, Math.Max(256 * Floats, _buffer.Length * 2));
            float w = kind == Spark ? 0.075f : look.Width * width;
            if (kept && kind != Spark) Keep(ref at, ref w, kind);
            float h = kind == Spark ? 2.6f : look.Height * height * Swell(at);
            // Tongues sway up to a sixth higher, scraps fly up to a third higher.
            if (kind != Spark) h = Math.Min(h, Math.Max(ceiling - at.Y, 0.3f) / (kind == Tongue ? 1.2f : 1.5f));
            var into = _buffer.AsSpan(_count * Floats, Floats);
            into.Clear();
            into[0] = into[10] = w;
            into[5] = h;
            (into[3], into[7], into[11]) = (at.X, at.Y - sunk * h * Math.Min(blaze.Size, 1), at.Z);
            var color = look.Color.SrgbToLinear();
            (into[12], into[13], into[14], into[15]) = (color.R, color.G, color.B, goesOn);
            (into[16], into[17]) = (Random(seed, 5000 + n + kind), kind);
            (into[18], into[19]) = (blaze.Before, blaze.Size);
            (_low, _high) = _count == 0 ? (at, at) : (_low.Min(at), _high.Max(at));
            _count++;
        }

        // Moves a flame away from the walls around its cell until nothing of it comes out behind them, and makes it slimmer
        // where there is not room enough. In the thickness of a wall it is not seen.
        void Keep(ref Vector3 at, ref float w, int kind)
        {
            var cell = new Int3(Math.Clamp(Mathf.FloorToInt(at.X), first.X, last.X), Math.Clamp(Mathf.FloorToInt(at.Y), first.Y, last.Y), Math.Clamp(Mathf.FloorToInt(at.Z), first.Z, last.Z));
            if (bounds.Cell != cell || bounds.Own != own || !bounds.Known) bounds = BoundsOf(cell, own);
            // As wide as flame.gdshader makes a tongue at most, half of it; scraps drift instead.
            float size = Math.Max(blaze.Before, blaze.Size), half = kind == Tongue ? 0.57f * w * (0.35f + 0.65f * size) : 0.47f * w + 0.18f * look.Height;
            float room = Math.Min(half, Math.Min(bounds.High.X - bounds.Low.X, bounds.High.Y - bounds.Low.Y) / 2);
            if (room < half) w *= room / half;
            // (Not Math.Clamp: where a flame just fits, the two ends may be the wrong way round by a rounding error, and it would throw.)
            at.X = Math.Max(bounds.Low.X + room, Math.Min(at.X, bounds.High.X - room));
            at.Z = Math.Max(bounds.Low.Y + room, Math.Min(at.Z, bounds.High.Y - room));
        }
    }

    /// <summary>How far flames in a cell may reach, along x and z: up to the far side of the walls around it.</summary>
    private readonly record struct Bounds(Int3 Cell, Int3 Own, bool Known, Vector2 Low, Vector2 High);

    private Bounds BoundsOf(Int3 cell, Int3 own)
    {
        const float far = 100;
        return new(cell, own, true,
            new(cell.X - Reach(new(-1, 0, 0)), cell.Z - Reach(new(0, 0, -1))), new(cell.X + 1 + Reach(new(1, 0, 0)), cell.Z + 1 + Reach(new(0, 0, 1))));

        float Reach(Int3 side) => side != own && IsClosed(cell, cell + side, out float thick) ? thick : far;
    }

    /// <summary>Is there a thin wall between two cells side by side, or something shut? And half its thickness.</summary>
    private bool IsClosed(Int3 a, Int3 b, out float thick)
    {
        thick = ChunkMesher.WallHalf;
        if (_world.WallBetween(a, b)) return true;
        thick = 0.03f;
        var face = FaceRef.Between(a, b);
        foreach (var e in _world.Entities.OnFace(face.Cell, face.Axis))
            if (e.Blocking && e.Def.BlocksMovement) return true;
        return false;
    }

    /// <summary>Where the next floor or block above is, so that no flame comes out on top of it. Only three cells up; what the cutaway hides does not count.</summary>
    private float Ceiling(Int3 c)
    {
        for (int i = 0; i < 3; i++)
        {
            var above = c + Int3.Up;
            if (_cut.IsHidden(above)) break;
            if (_world.GetFace(above, Axis.Y) != MaterialTable.Air || _world.IsFullSolid(above)) return above.Y;
            c = above;
        }
        return float.MaxValue;
    }

    /// <summary>
    /// Height of the drawn surface above the bottom of the cell. What lies on another material in the cell below is drawn
    /// right on top of it, as the mesher does.
    /// </summary>
    private float FillHeight(Int3 c)
    {
        bool slab = _world.GetSolid(c) != MaterialTable.Air;
        var (mat, amount) = _world.GetFill(c);
        float top = ChunkMesher.FillTop(amount, slab);
        var below = _world.GetFill(c + Int3.Down);
        if (!slab && below.Amt > 0 && below.Mat != mat && _world.GetFace(c, Axis.Y) == MaterialTable.Air)
            top -= 1 - ChunkMesher.FillTop(below.Amt, _world.GetSolid(c + Int3.Down) != MaterialTable.Air);
        return top;
    }

    private void Upload()
    {
        _flameNode.Visible = _count > 0;
        if (_count == 0) return;
        if (_flames.InstanceCount * Floats != _buffer.Length) _flames.InstanceCount = _buffer.Length / Floats;
        _flames.Buffer = _buffer;
        _flames.VisibleInstanceCount = _count;
        _flameNode.CustomAabb = new Aabb(_low, _high - _low).Grow(4);
        _blend = _instant ? 1 : 0;
        _flamePaint.SetShaderParameter(PBlend, _blend);
    }

    // ---- light ----

    private static Int3 BlockOf(Int3 c) => new(c.X >> 2, c.Y >> 2, c.Z >> 2);

    /// <summary>
    /// One lamp for each light of the simulation, or for several that are close together, in the middle of the fires it stands for, so that it moves with them
    /// instead of jumping from one to the next.
    /// </summary>
    private void Lights(IReadOnlyList<FireInfo> fires)
    {
        foreach (var lamp in _lamps.Values) lamp.Wanted = false;
        if (fires.Count > 0)
        {
            _middles.Clear();
            foreach (var info in fires)
            {
                var cell = info.Cell;
                // Fires on the two sides of a wall are never one light: it would be in the wall and shine on both.
                var key = (BlockOf(cell), WayOf(info));
                var m = _middles.GetValueOrDefault(key);
                bool burns = !info.Choked && _blazes[info.Target].Shown;
                var wall = WallOf(info);
                if (m.Count > 0) wall = Common(m.Wall, wall);
                _middles[key] = (m.Sum + new Vector3(cell.X + 0.5f, cell.Y + 0.9f, cell.Z + 0.5f), m.Count + 1, m.Shown + (burns ? 1 : 0), wall);
            }
            // Lights close to each other are taken together: one that throws shadows looks better than three that shine through walls.
            // A lamp that is lit already stays the one that the others join, so that nothing flips to and fro.
            var lights = _sim.Fire.Lights;
            for (int pass = 0; pass < 2; pass++)
                foreach (var light in lights)
                for (int way = 0; way < 7; way++)
                {
                    var key = (BlockOf(light.Cell), way);
                    if (_lamps.TryGetValue(key, out var lamp) && lamp.Wanted) continue;
                    // Light of what is not to be seen would give it away; smouldering gives next to none.
                    if (!_middles.TryGetValue(key, out var m) || m.Shown == 0) continue;
                    var at = m.Sum / m.Count;
                    float energy = _style.LightEnergy * light.Intensity / 255f * (0.35f + 0.65f * m.Shown / m.Count), reach = light.Radius + _style.LightReach;
                    if (pass == 0 && (lamp == null || lamp.EnergyGoal <= 0)) continue;
                    if (Near(at, m.Wall) is { } other)
                    {
                        float apart = other.Goal.DistanceTo(at), share = energy / (other.EnergyGoal + energy);
                        other.Goal = other.Goal.Lerp(at, share);
                        other.EnergyGoal = Math.Min(Math.Max(other.EnergyGoal, energy) + 0.3f * Math.Min(other.EnergyGoal, energy), 1.4f * _style.LightEnergy);
                        other.ReachGoal = Math.Max(other.ReachGoal, reach + apart * 0.5f);
                        other.Wall = Common(other.Wall, m.Wall);
                        continue;
                    }
                    if (lamp == null) { _lamps[key] = lamp = NewLamp(key.Item1, way); lamp.At = at; lamp.Reach = reach; }
                    (lamp.Wanted, lamp.Goal, lamp.EnergyGoal, lamp.ReachGoal, lamp.Wall) = (true, at, energy, reach, m.Wall);
                }
            _byStrength.Clear();
            foreach (var lamp in _lamps.Values)
                if (lamp.Wanted) _byStrength.Add(lamp);
            _byStrength.Sort(static (a, b) => b.EnergyGoal.CompareTo(a.EnergyGoal));
            for (int i = 0; i < _byStrength.Count; i++)
            {
                var lamp = _byStrength[i];
                lamp.At = _instant ? Free(lamp.Goal) : lamp.At.Lerp(Free(lamp.Goal), 0.25f);
                if (_instant) (lamp.Energy, lamp.Reach) = (lamp.EnergyGoal, lamp.ReachGoal);
                bool shadows = i < _style.ShadowLights;
                if (lamp.Light.ShadowEnabled != shadows) lamp.Light.ShadowEnabled = shadows;
            }
        }
        foreach (var lamp in _lamps.Values)
            if (!lamp.Wanted) lamp.EnergyGoal = 0;

        // Not one on the other side of a wall: taken together they would be in the wall and shine on both.
        Lamp? Near(Vector3 at, Vector4 wall)
        {
            Lamp? best = null;
            float distance = _style.LightSpacing;
            foreach (var lamp in _lamps.Values)
                if (lamp.Wanted && (lamp.Wall == default || wall == default || Along(lamp.Wall) == Along(wall)) && lamp.Goal.DistanceTo(at) is var d && d < distance) (best, distance) = (lamp, d);
            return best;
        }

        // Not inside the block that burns: there it would light nothing.
        Vector3 Free(Vector3 at)
        {
            for (int i = 0; i < 4; i++, at.Y += 1)
                if (!_world.IsFullSolid(new Int3(Mathf.FloorToInt(at.X), Mathf.FloorToInt(at.Y), Mathf.FloorToInt(at.Z)))) break;
            return at;
        }
    }

    /// <summary>0 for a fire on all sides, else 1 to 6 for the side that burns.</summary>
    private int WayOf(FireInfo info) => info.Side == FaceSide.Both ? 0 : 1 + 2 * (int)AxisOf(info) + (info.Side == FaceSide.Positive ? 1 : 0);

    private static Vector3 Along(Vector4 wall) => new(wall.X, wall.Y, wall.Z);

    private Vector4 WallOf(FireInfo info)
    {
        var to = Towards(info);
        if (to == Vector3.Zero) return default;
        // The cell on the high side begins at the wall, the one on the low side ends there.
        float at = to.Dot(new Vector3(info.Cell.X, info.Cell.Y, info.Cell.Z)) - (info.Side == FaceSide.Negative ? 1 : 0);
        return new(to.X, to.Y, to.Z, at);
    }

    private static Vector4 Common(Vector4 a, Vector4 b) => Along(a) == Along(b) ? a with { W = Math.Min(a.W, b.W) } : default;

    private readonly Dictionary<(Int3 Block, int Way), (Vector3 Sum, int Count, int Shown, Vector4 Wall)> _middles = new();
    private readonly List<Lamp> _byStrength = new();

    private Lamp NewLamp(Int3 block, int way)
    {
        if (!_spareLamps.TryPop(out var lamp))
        {
            var paint = new ShaderMaterial { Shader = _haloCode ??= new Shader { Code = HaloShader }, RenderPriority = 2 };
            lamp = new Lamp
            {
                HaloPaint = paint,
                Light = new OmniLight3D { OmniAttenuation = 1.1f, ShadowBias = 0.06f, ShadowNormalBias = 1.5f, ShadowBlur = 2, OmniShadowMode = OmniLight3D.ShadowMode.Cube },
                Halo = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * 2 }, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off },
            };
            AddChild(lamp.Light);
            lamp.Light.AddChild(lamp.Halo);
        }
        lamp.Seed = Random((ulong)(uint)block.X * 7919 ^ (ulong)(uint)block.Y * 104729 ^ (ulong)(uint)block.Z * 1299709, 1 + way) * 100;
        lamp.Energy = 0;
        lamp.Light.Visible = true;
        return lamp;
    }

    private void Rest(Lamp lamp)
    {
        lamp.Light.Visible = false;
        _spareLamps.Push(lamp);
    }

    private readonly List<(Int3 Block, int Way)> _dark = new();

    private void Shine(float dt)
    {
        _dark.Clear();
        foreach (var (key, lamp) in _lamps)
        {
            lamp.Energy = Mathf.Lerp(lamp.Energy, lamp.EnergyGoal, 1 - Mathf.Exp(-(lamp.EnergyGoal > lamp.Energy ? 4.5f : 3f) * dt));
            lamp.Reach = Mathf.Lerp(lamp.Reach, lamp.ReachGoal, 1 - Mathf.Exp(-3 * dt));
            if (!lamp.Wanted && lamp.Energy < 0.02f) { _dark.Add(key); continue; }
            float t = (float)(_time * _style.Speed) + lamp.Seed;
            float beat = 0.5f * Mathf.Sin(t * 7.3f) + 0.3f * Mathf.Sin(t * 12.7f + 1) + 0.2f * Mathf.Sin(t * 23.1f + 2);
            float strength = lamp.Energy * (1 + _style.Flicker * beat);
            var light = lamp.Light;
            light.LightColor = _style.LightColor;
            light.LightEnergy = strength;
            light.OmniRange = lamp.Reach;
            // The shadows sway a little with the flames.
            light.Position = lamp.At + new Vector3(Mathf.Sin(t * 5.1f), 0.6f * Mathf.Sin(t * 6.7f + 1), Mathf.Sin(t * 4.3f + 2)) * 0.05f;
            lamp.Halo.Visible = _style.Halo > 0;
            lamp.Halo.Scale = Vector3.One * _style.HaloRadius;
            lamp.HaloPaint.SetShaderParameter("colour", _style.LightColor);
            if (lamp.WallPainted != lamp.Wall) lamp.HaloPaint.SetShaderParameter(PWall, lamp.WallPainted = lamp.Wall);
            lamp.HaloPaint.SetShaderParameter(PGlow, _style.Halo * strength / Math.Max(_style.LightEnergy, 0.01f));
        }
        foreach (var key in _dark)
        {
            Rest(_lamps[key]);
            _lamps.Remove(key);
        }
    }

    private const string HaloShader = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
        uniform vec3 colour : source_color;
        uniform float strength;
        uniform vec4 wall; // towards the side that burns, if it is only one, and how far along it the wall is
        uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
        varying vec2 disc;
        varying float middle;
        float in_front(vec2 uv, mat4 unproject) { // metres by which what is seen there is nearer than the fire
            vec4 seen = unproject * vec4(uv * 2.0 - 1.0, textureLod(depth_texture, uv, 0.0).r, 1.0);
            return seen.z / seen.w - middle;
        }
        void vertex() {
            disc = VERTEX.xy;
            VERTEX = (VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0)).xyz + vec3(VERTEX.xy * length(MODEL_MATRIX[0].xyz), 0.0);
            middle = VERTEX.z;
        }
        void fragment() {
            float r = min(length(disc), 1.0);
            // Not in front of a wall that the fire is behind, and not at all if the whole fire is.
            vec4 clip = PROJECTION_MATRIX * vec4(NODE_POSITION_VIEW, 1.0);
            vec2 centre = clip.xy / clip.w * 0.5 + 0.5, step = vec2(0.5 * PROJECTION_MATRIX[0][0], 0.5 * abs(PROJECTION_MATRIX[1][1]));
            float open = 0.0;
            for (int i = 0; i < 5; i++) {
                vec2 off = i == 4 ? vec2(0.0) : vec2(cos(float(i) * 1.5708), sin(float(i) * 1.5708)) * 0.7;
                open += 0.2 * (1.0 - smoothstep(1.3, 2.0, in_front(centre + off * step, INV_PROJECTION_MATRIX)));
            }
            float cover = open * (1.0 - smoothstep(1.0, 2.1, in_front(SCREEN_UV, INV_PROJECTION_MATRIX)));
            // From behind a wall that burns on its other side only, nothing on this side of it glows, however near the fire is.
            if (dot(wall.xyz, wall.xyz) > 0.5 && dot(INV_VIEW_MATRIX[2].xyz, wall.xyz) < 0.0) {
                vec4 seen = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, textureLod(depth_texture, SCREEN_UV, 0.0).r, 1.0);
                vec3 there = (INV_VIEW_MATRIX * vec4(seen.xyz / seen.w, 1.0)).xyz;
                if (dot(there, wall.xyz) < wall.w - 0.02) cover = 0.0;
            }
            ALBEDO = colour;
            ALPHA = strength * (1.0 - r) * (1.0 - r) * (1.0 + r) * cover;
        }
        """;

    // ---- char ----

    private static (Int3 Cell, int Shift) SlotOf(FireTarget t) => (t.Cell, t.Part switch { FirePart.FaceX => 8, FirePart.FaceY => 16, FirePart.FaceZ => 24, _ => 0 });

    private readonly Dictionary<Int3, uint> _burnt = new(), _glow = new(), _side = new();

    /// <summary>How much something glows on screen: not at all out of view, or one could tell that it burns there.</summary>
    private float Embers(FireTarget t) => _blazes.TryGetValue(t, out var blaze) && blaze.Shown ? blaze.Glow : 0;

    /// <summary>Paints one block, wall, floor or fill as far as it has burnt and glows.</summary>
    private void Char(FireTarget t, float glow, FaceSide? side = null)
    {
        // A block and the fill of its cell have one place between them; on a half block the wood counts.
        if (t.Part == FirePart.Fill && _world.GetSolid(t.Cell) != MaterialTable.Air)
        {
            // If that one shows nothing of its own, what is left there is the glow of the fill it was built onto.
            var block = FireTarget.Block(t.Cell);
            if (_charred.Contains(block) || _blazes.ContainsKey(block)) return;
            glow = 0;
        }
        int gone = t.Part == FirePart.Fill ? 0 : _sim.Fire.BurntOf(t);
        int units = t.Part != FirePart.Block ? 63 : _world.GetShape(t.Cell) == CellShape.Slab ? 128 : 255;
        // It shows early and grows slowly after that.
        uint share = gone <= 0 ? 0 : (uint)Math.Clamp((int)(255 * Math.Pow(Math.Min(gone / (double)units, 1), 0.6)), 1, 255);
        Write(_burnt, 0, share);
        Write(_glow, 1, (uint)Math.Clamp((int)(glow * 255 + 0.5f), 0, 255));
        // Kept when the fire is out, so that the other side does not turn black in that moment.
        if (_blazes.TryGetValue(t, out var blaze)) side = blaze.Info.Side;
        if (side is { } known) Write(_side, 2, (uint)known);
        if (share > 0) _charred.Add(t);
        else _charred.Remove(t);

        void Write(Dictionary<Int3, uint> values, int layer, uint value)
        {
            var (cell, shift) = SlotOf(t);
            uint old = values.GetValueOrDefault(cell), now = old & ~(0xFFu << shift) | value << shift;
            if (now == old) return;
            if (now == 0) values.Remove(cell);
            else values[cell] = now;
            _char.Set(cell, layer, now);
        }
    }

    /// <summary>A charred wall may have been taken away, or replaced by a new one.</summary>
    private void LookAtTouched()
    {
        foreach (var c in _touched)
        {
            Again(FireTarget.Block(c));
            Again(FireTarget.Face(c, Axis.X));
            Again(FireTarget.Face(c, Axis.Y));
            Again(FireTarget.Face(c, Axis.Z));
        }
        _touched.Clear();

        void Again(FireTarget t)
        {
            if (_charred.Contains(t)) Char(t, Embers(t));
        }
    }

    /// <summary>After a load: what was burnt before and does not burn now.</summary>
    private void FindCharred()
    {
        _burnt.Clear();
        _glow.Clear();
        _side.Clear();
        _thingSides.Clear();
        foreach (var charred in _sim.Fire.Charred)
            if (charred.Target.Part != FirePart.Entity) Char(charred.Target, 0, charred.Side);
            else
            {
                _charredThings.Add(charred.Target.EntityId);
                _thingSides[charred.Target.EntityId] = charred.Side;
            }
    }

    private readonly List<int> _clean = new();
    /// <summary>On which side things burn, or did when they went out.</summary>
    private readonly Dictionary<int, FaceSide> _thingSides = new();

    private void ScorchThings()
    {
        _clean.Clear();
        foreach (int id in _charredThings)
        {
            var e = _world.Entities.Get(id);
            if (e == null) { _clean.Add(id); continue; }
            var t = FireTarget.Of(e);
            if (_blazes.TryGetValue(t, out var blaze)) _thingSides[id] = blaze.Info.Side;
            Scorch(e, _sim.Fire.BurntOf(t) / (float)Math.Max(e.Def.FuelUnits, 1), Embers(t));
        }
        foreach (int id in _clean)
        {
            _charredThings.Remove(id);
            _thingSides.Remove(id);
        }
    }

    /// <summary>
    /// Blackens the model of an entity by a layer over its materials. A model may be built anew at any time, so this is done
    /// again at every look; somebody else's layer, like the outline of what is pointed at, goes first.
    /// </summary>
    private void Scorch(Entity e, float burnt, float hot)
    {
        var to = e.Placement == EntityPlacement.Face ? Towards(_thingSides.GetValueOrDefault(e.Id), e.Axis) : Vector3.Zero;
        if (NodeOf?.Invoke(e) is not { } node) return;
        Visit(node);
        if (to == Vector3.Zero || burnt <= 0 && hot <= 0) return;
        // By the model, so that the charred side of a door stays that when it is opened.
        _burntTowards = to;
        if (AtRest != null) AtRest(e, _markSide ??= MarkSide);
        else if (!e.IsOpen) MarkSide(node);

        void Visit(Node n)
        {
            if (n is MeshInstance3D mesh)
            {
                bool own = mesh.MaterialOverlay == _scorchPaint;
                if (burnt <= 0 && hot <= 0) { if (own) mesh.MaterialOverlay = null; }
                else if (own || mesh.MaterialOverlay == null)
                {
                    if (!own) mesh.MaterialOverlay = _scorchPaint;
                    if (to == Vector3.Zero || !own) mesh.SetInstanceShaderParameter(PSide, Vector3.Zero);
                    mesh.SetInstanceShaderParameter(PBurnt, burnt);
                    mesh.SetInstanceShaderParameter(PHot, hot);
                }
            }
            for (int i = 0, count = n.GetChildCount(); i < count; i++) Visit(n.GetChild(i));
        }
    }

    private Action<Node3D>? _markSide;
    private Vector3 _burntTowards;

    /// <summary>Tells the charred parts of a model, which stand as they do when it is shut, which side of them that is.</summary>
    private void MarkSide(Node n)
    {
        if (n is MeshInstance3D mesh && mesh.MaterialOverlay == _scorchPaint)
            mesh.SetInstanceShaderParameter(PSide, mesh.GlobalBasis.Orthonormalized().Inverse() * _burntTowards);
        for (int i = 0, count = n.GetChildCount(); i < count; i++) MarkSide(n.GetChild(i));
    }

    private const string ScorchShader = """
        shader_type spatial;
        render_mode unshaded, shadows_disabled, depth_draw_never, fog_disabled;
        uniform vec3 char_colour : source_color;
        uniform vec3 ember_colour : source_color;
        uniform float char_cover;
        instance uniform float burnt = 0.0;
        instance uniform float hot = 0.0;
        instance uniform vec3 side = vec3(0.0); // towards the side that burns, if it is only one, in the space of the mesh
        varying vec3 at;
        varying float facing;
        float hash(vec3 p) {
            p = fract(p * vec3(0.1031, 0.1030, 0.0973));
            p += dot(p, p.yxz + 33.33);
            return fract((p.x + p.y) * p.z);
        }
        float noise(vec3 p) {
            vec3 i = floor(p), f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            vec4 low = vec4(hash(i), hash(i + vec3(1, 0, 0)), hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)));
            vec4 high = vec4(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)));
            vec4 m = mix(low, high, f.z);
            return mix(mix(m.x, m.y, f.x), mix(m.z, m.w, f.x), f.y);
        }
        void vertex() {
            at = VERTEX;
            facing = dot(normalize(NORMAL), side);
        }
        void fragment() {
            bool behind = facing < -0.5;
            float gone = behind ? burnt * 0.3 : burnt, glows = behind ? 0.0 : hot;
            float broad = noise(at * 4.0), fine = noise(at * 13.0 + 9.0);
            float dark = smoothstep(0.0, 0.4, pow(gone, 0.6) * 1.6 - 0.45 * broad * (1.0 - gone) - 0.1 * fine);
            float seam = 1.0 - smoothstep(0.0, 0.10, abs(fine - 0.5));
            float ember = clamp(glows * 1.2 - 0.5 * broad, 0.0, 1.0) * seam * (0.75 + 0.25 * sin(TIME * 2.3 + broad * 30.0));
            ALPHA = clamp(max(dark * char_cover * (behind ? 0.6 : 1.0), ember), 0.0, 1.0);
            ALBEDO = mix(char_colour * (0.7 + 0.6 * fine), ember_colour * (1.0 + ember), ember);
        }
        """;

    // ---- short effects ----

    private void Tell()
    {
        foreach (var (info, why) in _news)
        {
            if (!IsShown(info)) continue;
            var place = info.Cell;
            var at = new Vector3(place.X + 0.5f, place.Y + 0.4f, place.Z + 0.5f);
            if (info.Side == FaceSide.Both && info.Target.Part is FirePart.FaceX) at.X -= 0.5f;
            if (info.Side == FaceSide.Both && info.Target.Part is FirePart.FaceZ) at.Z -= 0.5f;
            // Under a floor that has not burnt through it stays below and spreads there.
            float free = Towards(info).Y < 0 ? 0.15f : 1;
            ulong seed = SeedOf(info.Target);
            switch (why)
            {
                case null:
                    Cloud(at, seed, _style.Ash, 2, 0.75f, 0.9f * free, 1.6f);
                    break;
                case FireEnd.Doused:
                    Cloud(at, seed, _style.Steam, 3, 0.85f, 1.7f * free, 1.9f);
                    break;
                case FireEnd.NoAir:
                    Cloud(at, seed, _style.Smoke, 2, 0.6f, 1.1f * free, 2.4f);
                    break;
                case FireEnd.Removed:
                    break;
                default:
                    Cloud(at, seed, _style.Smoke.Lerp(_style.Steam, 0.4f), 2, 0.6f, 1.2f * free, 1.8f);
                    break;
            }
        }
        _news.Clear();
    }

    private void Cloud(Vector3 at, ulong seed, Color color, int count, float radius, float rise, float seconds)
    {
        for (int i = 0; i < count; i++)
        {
            var off = new Vector3(Random(seed, i * 5) - 0.5f, 0.5f * Random(seed, i * 5 + 1), Random(seed, i * 5 + 2) - 0.5f) * 0.8f;
            float vary = 0.8f + 0.4f * Random(seed, i * 5 + 3);
            _puffs.Add(at + off, color, radius * vary, rise * vary, seconds * vary, delay: 0.12f * i);
        }
    }

    /// <summary>A fire without air: no flames, a thread of smoke now and then.</summary>
    private void Smoulder(Blaze blaze)
    {
        if (_time < blaze.NextWisp) return;
        ulong turn = blaze.Seed + (ulong)(_time * 10);
        blaze.NextWisp = (float)_time + 0.7f + Random(turn, 0);
        var c = blaze.Info.Cell;
        bool under = Towards(blaze.Info).Y < 0; // a floor that has not burnt through
        _puffs.Add(new Vector3(c.X + Random(turn, 1), c.Y + (under ? 0.5f : 0.7f), c.Z + Random(turn, 2)), _style.Smoke with { A = _style.Smoke.A * 0.7f }, 0.30f, under ? 0.15f : 1.1f, 2.2f);
    }
}
