using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Godot;
using Sim;
using Sim.Ai;

/// <summary>How <see cref="FogView"/> darkens the picture, as data.</summary>
public sealed record FogStyle
{
    /// <summary>What covers places never seen, and how much of them (0 to 1).</summary>
    public Color Unseen { get; init; } = new(0.045f, 0.055f, 0.08f);
    public float UnseenCover { get; init; } = 0.97f;
    /// <summary>What covers places seen before but not now. A greyish tone takes away colour as well as light.</summary>
    public Color Remembered { get; init; } = new(0.13f, 0.15f, 0.19f);
    public float RememberedCover { get; init; } = 0.62f;
    /// <summary>What complete darkness looks like, and how much of the picture it takes.</summary>
    public Color Dark { get; init; } = new(0.010f, 0.014f, 0.032f);
    public float DarkCover { get; init; } = 0.97f;
    /// <summary>Below 1 a little light already shows a lot, above 1 it takes more.</summary>
    public float LightCurve { get; init; } = 1.2f;
    /// <summary>Seconds in which one picture turns into the next.</summary>
    public float FadeSeconds { get; init; } = 0.3f;
}

/// <summary>
/// Two things a game can switch on, each by itself. <see cref="FogOfWar"/>: what no member of the party sees is dimmed, and
/// what none ever saw is covered. <see cref="Darkness"/>: cells are as dark as the simulation's <see cref="LightMap"/> says, so
/// that what looks dark is where one is hard to see.
///
/// Sight comes from <see cref="Perception.VisibleCells(World, Vec3d, double, double, double, ICollection{Int3}, VisibleCellFilter)"/>,
/// all around each member of the party, worked out again when one enters another cell or something changed near by that can be
/// seen, in portions of an eighth of a circle spread over frames. Neither shines through walls: the soft edges of the picture stop
/// at walls, floors and closed doors.
///
/// The view hides nothing by itself; ask <see cref="Shows(Agent)"/> and <see cref="Shows(Entity)"/> for characters and things.
/// </summary>
public partial class FogView : Node3D
{
    private const string FogShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled, cull_disabled, depth_test_disabled, depth_draw_never;

        uniform sampler2D depth : hint_depth_texture, filter_nearest;
        uniform sampler2D normals : hint_normal_roughness_texture, filter_nearest;
        // A layer per level and a texel per cell. r, g: seen before and now (0 never, a half earlier, 1 in view);
        // b, a: light before and now.
        uniform sampler2DArray cells : filter_nearest, repeat_disable;
        // Bits: thin wall towards -x, floor below, thin wall towards -z, block.
        uniform sampler2DArray walls : filter_nearest, repeat_disable;
        uniform ivec3 origin;
        uniform ivec3 size;
        uniform float blend;
        uniform float fog_on;
        uniform float dark_on;
        uniform vec3 unseen : source_color;
        uniform vec3 remembered : source_color;
        uniform vec3 dark : source_color;
        uniform float unseen_cover;
        uniform float remembered_cover;
        uniform float dark_cover;
        uniform float light_curve;

        vec2 value(ivec3 c) {
            c = clamp(c - origin, ivec3(0), size - 1);
            vec4 t = texelFetch(cells, ivec3(c.x, c.z, c.y), 0);
            return mix(t.rb, t.ga, blend);
        }
        int wall(ivec3 c) {
            c = clamp(c - origin, ivec3(0), size - 1);
            return int(texelFetch(walls, ivec3(c.x, c.z, c.y), 0).r * 255.0 + 0.5);
        }
        // Can one look from a cell to the next one along an axis? The higher cell owns what is between them.
        float open(int here, int there, bool higher, int bit) {
            return (there & 8) == 0 && ((higher ? there : here) & bit) == 0 ? 1.0 : 0.0;
        }

        // A quadratic spline through the middles of nine cells of one level, which turns steps into soft slopes, but not
        // through walls: what lies behind one counts as what is in front of it.
        vec2 around(ivec3 c, vec2 u) {
            const ivec3 X = ivec3(1, 0, 0), Z = ivec3(0, 0, 1);
            int w = wall(c), wl = wall(c - X), wr = wall(c + X), wn = wall(c - Z), wf = wall(c + Z);
            int wln = wall(c - X - Z), wrn = wall(c + X - Z), wlf = wall(c - X + Z), wrf = wall(c + X + Z);
            float l = open(w, wl, false, 1), r = open(w, wr, true, 1), n = open(w, wn, false, 4), f = open(w, wf, true, 4);
            vec2 own = value(c);
            vec2 vl = mix(own, value(c - X), l), vr = mix(own, value(c + X), r);
            vec2 vn = mix(own, value(c - Z), n), vf = mix(own, value(c + Z), f);
            float ln = max(l * open(wl, wln, false, 4), n * open(wn, wln, false, 1));
            float rn = max(r * open(wr, wrn, false, 4), n * open(wn, wrn, true, 1));
            float lf = max(l * open(wl, wlf, true, 4), f * open(wf, wlf, false, 1));
            float rf = max(r * open(wr, wrf, true, 4), f * open(wf, wrf, true, 1));
            vec2 vln = mix(0.5 * (vl + vn), value(c - X - Z), ln), vrn = mix(0.5 * (vr + vn), value(c + X - Z), rn);
            vec2 vlf = mix(0.5 * (vl + vf), value(c - X + Z), lf), vrf = mix(0.5 * (vr + vf), value(c + X + Z), rf);
            vec3 wx = vec3(0.5 * (0.5 - u.x) * (0.5 - u.x), 0.75 - u.x * u.x, 0.5 * (0.5 + u.x) * (0.5 + u.x));
            vec3 wz = vec3(0.5 * (0.5 - u.y) * (0.5 - u.y), 0.75 - u.y * u.y, 0.5 * (0.5 + u.y) * (0.5 + u.y));
            return wz.x * (wx.x * vln + wx.y * vn + wx.z * vrn) + wz.y * (wx.x * vl + wx.y * own + wx.z * vr)
                + wz.z * (wx.x * vlf + wx.y * vf + wx.z * vrf);
        }

        void vertex() { POSITION = vec4(VERTEX.xy * 2.0, 1.0, 1.0); }

        void fragment() {
            float z = texture(depth, SCREEN_UV).r;
            if (z <= 0.0) discard; // beyond the edge of the world
            vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, z, 1.0);
            vec3 at = (INV_VIEW_MATRIX * vec4(view.xyz / view.w, 1.0)).xyz;
            vec3 normal = mat3(INV_VIEW_MATRIX) * (texture(normals, SCREEN_UV).xyz * 2.0 - 1.0);
            normal /= max(length(normal), 0.001);

            // A surface belongs to the cell in front of it, that of deep snow to the one above.
            vec3 p = at + normal * (normal.y > 0.5 ? 0.55 : 0.3);
            ivec3 c = ivec3(floor(p));
            if ((wall(c) & 8) != 0) { p = at + vec3(0.0, 0.55, 0.0); c = ivec3(floor(p)); }
            vec3 f = p - vec3(c) - 0.5;
            vec2 v = around(c, f.xz);
            // The levels blend as well: all the way up a wall, and where a slope of snow passes from one to the next.
            float over = abs(normal.y) < 0.6 ? abs(f.y) : max(abs(f.y) - 0.2, 0.0) / 0.6;
            ivec3 sy = ivec3(0, f.y < 0.0 ? -1 : 1, 0);
            if (over > 0.0 && open(wall(c), wall(c + sy), f.y > 0.0, 2) > 0.5) v = mix(v, around(c + sy, f.xz), over);

            float seen = clamp(v.x, 0.0, 1.0);
            float early = clamp(seen * 2.0, 0.0, 1.0), now = clamp(seen * 2.0 - 1.0, 0.0, 1.0);
            float fog = mix(mix(unseen_cover, remembered_cover, early), 0.0, now) * fog_on;
            float gloom = dark_cover * (1.0 - pow(clamp(v.y, 0.0, 1.0), light_curve)) * dark_on;
            vec3 fog_colour = mix(mix(unseen, remembered, early), dark, gloom); // the veil is not to glow in the dark

            // First the darkness, then the fog on top of it, as one layer.
            float cover = 1.0 - (1.0 - gloom) * (1.0 - fog);
            ALPHA = cover;
            ALBEDO = (fog_colour * fog + dark * gloom * (1.0 - fog)) / max(cover, 0.001);
        }
        """;

    /// <summary>After gas and weather, before the ground overlays.</summary>
    public const int Priority = 10;
    private const int Slices = 8;
    private const byte Earlier = 128, InSight = 255;
    /// <summary>Snow piling up or being cleared is looked at again no more often than this.</summary>
    private const double FillInterval = 0.5;
    /// <summary>Light levels are looked at again no more often than this.</summary>
    private const double LightInterval = 0.2;

    private sealed class Viewer
    {
        public required Agent Agent;
        /// <summary>What it sees, from where, and what of the next picture is ready.</summary>
        public List<Int3> Seen = new(), Next = new();
        public Int3? From, NextFrom;
        public int Slice;
        public bool Stale;
        public double StaleSince = double.NegativeInfinity;
    }

    private Simulation _sim = null!;
    private World _world = null!;
    private SightChanges _changes = null!;
    private FogStyle _style = null!;
    private MeshInstance3D _screen = null!;
    private readonly ShaderMaterial _paint = new() { RenderPriority = Priority };
    private static Shader? _code;

    private readonly List<Viewer> _viewers = new();
    private int _nextViewer;
    private bool _fogOfWar, _darkness, _instant = true;
    private double _time;

    // One entry per cell of all chunks there are; x, then z, then y.
    private Int3 _origin, _size;
    private int _chunksSeen = -1;
    private byte[] _count = Array.Empty<byte>(), _light = Array.Empty<byte>(), _texels = Array.Empty<byte>(), _walls = Array.Empty<byte>();
    private bool[] _known = Array.Empty<bool>();
    private bool[] _moving = Array.Empty<bool>(), _wallsStale = Array.Empty<bool>();
    private Texture2DArray? _cellTexture, _wallTexture;
    private byte[] _layer = Array.Empty<byte>(), _wallLayer = Array.Empty<byte>();
    private float _blend = 1;
    private bool _changed, _learned;

    /// <summary>The levels shown are those of this map at this version.</summary>
    private (LightMap? Map, long Version) _lightSeen;
    private bool _lightStale = true;
    private int _lightAt = -1;
    private double _lightTime = double.NegativeInfinity;
    private bool _lightChanged;

    /// <summary>Whose eyes count; by default those of the player's team.</summary>
    public Func<Agent, bool> Eyes { get; set; } = a => a.Team == Factions.Player;
    /// <summary>How far they see, in metres.</summary>
    public double Range { get; set; } = 20;
    /// <summary>Milliseconds per frame for sight, and as much again for light; at least one portion is done if any is due.</summary>
    public double BudgetMs { get; set; } = 1.5;
    public double LastFrameMs { get; private set; }
    /// <summary>Portions of sight worked out so far, an eighth of a circle each.</summary>
    public int Portions { get; private set; }
    /// <summary>
    /// The most cells kept, at about 16 bytes each with the textures. The view keeps the whole box around all chunks; in a
    /// world too wide for that, only a part around the party, and what lies outside counts as never seen.
    /// </summary>
    public int MaxCells { get; set; } = 1 << 22;
    /// <summary>Is everything on screen up to date?</summary>
    public bool Settled { get; private set; }

    public static FogView Create(Simulation sim, FogStyle? style = null)
    {
        var fog = new FogView { Name = "FogView", _sim = sim, _world = sim.World, ProcessPriority = 5 };
        fog._paint.Shader = _code ??= new Shader { Code = FogShader };
        fog._screen = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = Vector2.One, Material = fog._paint },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(Vector3.One * -5000, Vector3.One * 10000),
            Visible = false,
        };
        fog.AddChild(fog._screen);
        IsoCamera.IgnoreHeight(fog);
        fog.Style = style ?? new FogStyle();
        fog._changes = SightChanges.Of(sim);
        fog._changes.Changed += fog.OnChanged;
        fog._changes.Reset += fog.OnReset;
        return fog;
    }

    public override void _ExitTree()
    {
        _changes.Changed -= OnChanged;
        _changes.Reset -= OnReset;
    }

    public FogStyle Style
    {
        get => _style;
        set
        {
            _style = value;
            _paint.SetShaderParameter("unseen", value.Unseen);
            _paint.SetShaderParameter("remembered", value.Remembered);
            _paint.SetShaderParameter("dark", value.Dark);
            _paint.SetShaderParameter("unseen_cover", value.UnseenCover);
            _paint.SetShaderParameter("remembered_cover", value.RememberedCover);
            _paint.SetShaderParameter("dark_cover", value.DarkCover);
            _paint.SetShaderParameter("light_curve", value.LightCurve);
        }
    }

    /// <summary>Cover what the party does not see. What it saw while this was off is not remembered.</summary>
    public bool FogOfWar
    {
        get => _fogOfWar;
        set
        {
            if (value == _fogOfWar) return;
            _fogOfWar = value;
            _instant = _learned = true;
            if (value) return;
            foreach (var v in _viewers) Count(v.Seen, -1);
            _viewers.Clear();
        }
    }

    /// <summary>Show how dark it is, by <see cref="Simulation.LightsIfAny"/>.</summary>
    public bool Darkness
    {
        get => _darkness;
        set
        {
            if (value == _darkness) return;
            _darkness = value;
            _instant = true;
            _lightStale = true;
        }
    }

    /// <summary>Does somebody of the party see this cell now? Always true while there is no fog of war.</summary>
    public bool InView(Int3 cell) => !_fogOfWar || Index(cell) is >= 0 and var i && _count[i] > 0;

    /// <summary>Has the party ever seen this cell?</summary>
    public bool WasSeen(Int3 cell) => !_fogOfWar || Index(cell) is >= 0 and var i && _known[i];

    /// <summary>
    /// Does the party know the ground of this cell? As <see cref="WasSeen"/>, but deep snow hides the cell it fills, so there
    /// the one above counts too.
    /// </summary>
    public bool Knows(Int3 cell) => WasSeen(cell) || _world.GetFill(cell).Amt >= 128 && WasSeen(cell + Int3.Up);

    /// <summary>Raised when <see cref="WasSeen"/> may answer differently for some cell, at most once per frame.</summary>
    public event Action? KnownChanged;

    /// <summary>Is a character to be drawn: one of the party's own, or in view?</summary>
    public bool Shows(Agent agent) => !_fogOfWar || Eyes(agent) || InView(agent.Cell) || InView(agent.Cell + Int3.Up);

    /// <summary>
    /// Is a thing to be drawn? What can be carried off only while it is in view, as nobody knows whether it is still there;
    /// what stays in its place always, since the fog covers it where it was never seen.
    /// </summary>
    public bool Shows(Entity e)
    {
        if (!_fogOfWar || !e.Def.Carriable || e.Placement is EntityPlacement.Held) return true;
        if (e.Placement == EntityPlacement.Face) return InView(e.Cell) || InView(new FaceRef(e.Cell, e.Axis).Opposite);
        return e.Placement != EntityPlacement.Cells || InView(e.Cell) || InView(e.Cell + Int3.Up);
    }

    /// <summary>Forgets everything seen so far, for example on entering another level.</summary>
    public void Forget()
    {
        Array.Clear(_known);
        foreach (var v in _viewers) Count(v.Seen, 0);
        _changed = _learned = true;
    }

    // ---- saving ----

    /// <summary>
    /// Saves what the party has seen with the world, under a key of the game's own. Without this, or loading a save without it,
    /// everything out of view is unknown after a load.
    /// </summary>
    public void SaveWith(string key) => _world.AttachState(key, 1, SaveSeen, (r, _) =>
    {
        int n = r.ReadInt32();
        if (n < 0 || n > 1 << 20) throw new InvalidDataException("The record of places seen is damaged");
        var chunks = new List<(Int3 Chunk, byte[] Bits)>();
        for (int i = 0; i < n; i++)
        {
            var cc = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            var bits = r.ReadBytes(Chunk.Size * Chunk.Size * Chunk.Size / 8);
            if (bits.Length < Chunk.Size * Chunk.Size * Chunk.Size / 8) throw new InvalidDataException("The record of places seen is cut short");
            chunks.Add((cc, bits));
        }
        return () =>
        {
            Fit();
            foreach (var (cc, bits) in chunks)
                for (int i = 0; i < bits.Length * 8; i++)
                    if ((bits[i >> 3] & 1 << (i & 7)) != 0 && Index(CellOf(cc, i)) is >= 0 and var at) _known[at] = true;
            _changed = _learned = true;
        };
    });

    private void SaveSeen(BinaryWriter w)
    {
        var chunks = new List<(Int3 Chunk, byte[] Bits)>();
        foreach (var cc in _world.Chunks.Keys)
        {
            byte[]? bits = null;
            for (int i = 0; i < Chunk.Size * Chunk.Size * Chunk.Size; i++)
                if (Index(CellOf(cc, i)) is >= 0 and var at && _known[at])
                    (bits ??= new byte[Chunk.Size * Chunk.Size * Chunk.Size / 8])[i >> 3] |= (byte)(1 << (i & 7));
            if (bits != null) chunks.Add((cc, bits));
        }
        chunks.Sort((a, b) => (a.Chunk.X, a.Chunk.Y, a.Chunk.Z).CompareTo((b.Chunk.X, b.Chunk.Y, b.Chunk.Z)));
        w.Write(chunks.Count);
        foreach (var (cc, bits) in chunks)
        {
            w.Write(cc.X);
            w.Write(cc.Y);
            w.Write(cc.Z);
            w.Write(bits);
        }
    }

    private static Int3 CellOf(Int3 chunk, int i) => new((chunk.X << Chunk.Bits) + (i & 15), (chunk.Y << Chunk.Bits) + (i >> 8), (chunk.Z << Chunk.Bits) + (i >> 4 & 15));

    // ---- what happens ----

    private void OnReset()
    {
        _chunksSeen = -1;
        Array.Clear(_known);
        Array.Clear(_count);
        _viewers.Clear();
        _instant = _learned = true;
        _lightStale = true;
    }

    private void OnChanged(Int3 cell, bool structure)
    {
        if (structure)
        {
            // A wall is on the low side of its cell and concerns the one next to it as well.
            int layer = cell.Y - _origin.Y;
            if (layer >= 0 && layer < _wallsStale.Length) _wallsStale[layer] = true;
        }
        foreach (var v in _viewers)
        {
            if (v.From is not { } from) continue;
            double dx = cell.X - from.X, dy = cell.Y - from.Y, dz = cell.Z - from.Z, reach = Range + 1;
            if (dx * dx + dy * dy + dz * dz > reach * reach) continue;
            v.Stale = true;
            if (structure) v.StaleSince = double.NegativeInfinity;
        }
    }

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        _time += delta;
        _screen.Visible = _fogOfWar || _darkness;
        if (_screen.Visible) Update((float)delta);
        if (_learned)
        {
            _learned = false;
            KnownChanged?.Invoke();
        }
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private void Update(float dt)
    {
        Fit();
        _paint.SetShaderParameter("fog_on", _fogOfWar ? 1f : 0f);
        _paint.SetShaderParameter("dark_on", _darkness ? 1f : 0f);
        if (_blend < 1)
        {
            _blend = _style.FadeSeconds > 0 ? Mathf.Min(1, _blend + dt / _style.FadeSeconds) : 1;
            _paint.SetShaderParameter("blend", _blend);
        }
        bool pending = _fogOfWar && Look();
        if (_darkness) pending |= Illuminate();
        for (int y = 0; y < _wallsStale.Length; y++)
            if (_wallsStale[y]) UploadWalls(y);
        // A little later rather than every frame, while several members of the party walk.
        if (_changed && (_instant || _blend >= 0.35f)) Compose();
        Settled = !pending && !_changed && _blend >= 1;
        if (!pending) _instant = false;
    }

    // ---- sight ----

    /// <summary>Works on what the party sees, as long as there is time in this frame. Returns true if more is to be done.</summary>
    private bool Look()
    {
        for (int i = _viewers.Count - 1; i >= 0; i--)
        {
            var v = _viewers[i];
            if (Sees(v.Agent) && Contains(_sim.Agents, v.Agent)) continue;
            Count(v.Seen, -1);
            _viewers.RemoveAt(i);
            _changed = true;
        }
        foreach (var agent in _sim.Agents)
            if (Sees(agent) && !_viewers.Exists(v => v.Agent == agent)) _viewers.Add(new Viewer { Agent = agent });

        long start = Stopwatch.GetTimestamp();
        bool pending = false;
        for (int turn = 0; turn < _viewers.Count; turn++)
        {
            var v = _viewers[_nextViewer % _viewers.Count];
            while (Due(v))
            {
                if (!_instant && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= BudgetMs) return true;
                Portion(v);
            }
            pending |= v.Stale;
            _nextViewer++;
        }
        return pending;
    }

    /// <summary>Those taken out of the game for a while see nothing.</summary>
    private bool Sees(Agent agent) => !agent.TakenOut && Eyes(agent);

    private static bool Contains(IReadOnlyList<Agent> agents, Agent agent)
    {
        for (int i = 0; i < agents.Count; i++) if (agents[i] == agent) return true;
        return false;
    }

    private bool Due(Viewer v) => v.NextFrom != null || v.From != v.Agent.Cell || v.Stale && _time - v.StaleSince >= FillInterval;

    /// <summary>An eighth of the circle. When the last one is done, the picture changes over from the old place to the new one.</summary>
    private void Portion(Viewer v)
    {
        if (v.NextFrom is not { } from)
        {
            v.NextFrom = from = v.Agent.Cell;
            v.Next.Clear();
            v.Slice = 0;
            v.Stale = false;
            v.StaleSince = _time;
        }
        const double width = 2 * Math.PI / Slices;
        Perception.VisibleCells(_world, Perception.EyePosition(_world, from), (v.Slice + 0.5) * width, width, Range, v.Next);
        Portions++;
        if (++v.Slice < Slices) return;

        Count(v.Seen, -1);
        (v.Seen, v.Next) = (v.Next, v.Seen);
        Count(v.Seen, 1);
        v.From = from;
        v.NextFrom = null;
        _changed = true;
    }

    /// <summary>Adds a list of cells to, or takes it off, the number of eyes on each. Cells on the seam of two portions are in it twice, both times.</summary>
    private void Count(List<Int3> cells, int by)
    {
        foreach (var c in cells)
        {
            int i = Index(c);
            if (i < 0) continue;
            _count[i] = (byte)Math.Clamp(_count[i] + by, 0, 255);
            if (by < 0 || _known[i]) continue;
            _known[i] = _learned = true;
        }
    }

    // ---- light ----

    private bool Illuminate()
    {
        var map = _sim.LightsIfAny;
        // A pass once begun is finished, and the next waits a moment: snow falling around a lamp changes the levels all the time.
        bool news = _lightSeen != (map, map?.Version ?? 0);
        if (_lightStale || news && _lightAt < 0 && (_instant || _time - _lightTime >= LightInterval))
        {
            _lightStale = false;
            _lightTime = _time;
            _lightSeen = (map, map?.Version ?? 0);
            _lightAt = 0;
        }
        if (_lightAt < 0) return news;

        long start = Stopwatch.GetTimestamp();
        int row = _size.X;
        while (_lightAt < _light.Length)
        {
            int z = _lightAt / row % _size.Z, y = _lightAt / row / _size.Z;
            var c = new Int3(_origin.X, _origin.Y + y, _origin.Z + z);
            for (int x = 0; x < row; x++)
            {
                int i = _lightAt + x;
                byte level = map?.LightAt(c with { X = c.X + x }) ?? 255;
                if (_light[i] == level) continue;
                _light[i] = level;
                _lightChanged = true;
            }
            _lightAt += row;
            if (!_instant && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= BudgetMs) break;
        }
        if (_lightAt < _light.Length) return true;
        _lightAt = -1;
        _changed |= _lightChanged;
        _lightChanged = false;
        return false;
    }

    // ---- the picture ----

    private int Index(Int3 c)
    {
        int x = c.X - _origin.X, y = c.Y - _origin.Y, z = c.Z - _origin.Z;
        return (uint)x < (uint)_size.X && (uint)y < (uint)_size.Y && (uint)z < (uint)_size.Z ? x + _size.X * (z + _size.Z * y) : -1;
    }

    /// <summary>Makes room for all chunks there are. What was seen is kept.</summary>
    private void Fit()
    {
        if (_world.Chunks.Count == 0 || _world.Chunks.Count == _chunksSeen && !(_limited && Outside())) return;
        _chunksSeen = _world.Chunks.Count;
        _fittedFor = PartyCell() is { } party ? World.ChunkOf(party) : null;
        Int3 low = new(int.MaxValue, int.MaxValue, int.MaxValue), high = new(int.MinValue, int.MinValue, int.MinValue);
        foreach (var cc in _world.Chunks.Keys)
        {
            low = new(Math.Min(low.X, cc.X), Math.Min(low.Y, cc.Y), Math.Min(low.Z, cc.Z));
            high = new(Math.Max(high.X, cc.X), Math.Max(high.Y, cc.Y), Math.Max(high.Z, cc.Z));
        }
        Limit(ref low, ref high);
        var origin = new Int3(low.X << Chunk.Bits, low.Y << Chunk.Bits, low.Z << Chunk.Bits);
        var size = new Int3(high.X - low.X + 1 << Chunk.Bits, high.Y - low.Y + 1 << Chunk.Bits, high.Z - low.Z + 1 << Chunk.Bits);
        Array.Fill(_wallsStale, true);
        if (origin == _origin && size == _size) return;

        var (oldOrigin, oldSize, oldKnown) = (_origin, _size, _known);
        (_origin, _size) = (origin, size);
        int area = size.X * size.Z, volume = area * size.Y;
        _count = new byte[volume];
        _known = new bool[volume];
        _light = new byte[volume];
        _walls = new byte[volume];
        _texels = new byte[volume * 4];
        _layer = new byte[area * 4];
        _wallLayer = new byte[area];
        _moving = new bool[size.Y];
        _wallsStale = new bool[size.Y];
        Array.Fill(_wallsStale, true);
        for (int i = 0; i < oldKnown.Length; i++)
            if (oldKnown[i] && Index(new(oldOrigin.X + i % oldSize.X, oldOrigin.Y + i / oldSize.X / oldSize.Z, oldOrigin.Z + i / oldSize.X % oldSize.Z)) is >= 0 and var at)
                _known[at] = true;
        foreach (var v in _viewers) Count(v.Seen, 1);

        _cellTexture = NewTexture(Image.Format.Rgba8);
        _wallTexture = NewTexture(Image.Format.R8);
        _paint.SetShaderParameter("cells", _cellTexture);
        _paint.SetShaderParameter("walls", _wallTexture);
        _paint.SetShaderParameter("origin", new Vector3I(origin.X, origin.Y, origin.Z));
        _paint.SetShaderParameter("size", new Vector3I(size.X, size.Y, size.Z));
        _instant = true;
        _changed = true;
        _lightStale = true;
    }

    /// <summary>Cuts a box of chunks down to what <see cref="MaxCells"/> and textures can hold, always at the side farthest from the party.</summary>
    private void Limit(ref Int3 low, ref Int3 high)
    {
        const int widest = 1024, tallest = 128; // in chunks: 16384 texels, 2048 layers
        var (l, h) = (low, high);
        var here = new Int3((l.X + h.X) / 2, (l.Y + h.Y) / 2, (l.Z + h.Z) / 2);
        foreach (var agent in _sim.Agents)
            if (Sees(agent) && World.ChunkOf(agent.Cell) is var cc && cc.X >= l.X && cc.X <= h.X && cc.Y >= l.Y && cc.Y <= h.Y && cc.Z >= l.Z && cc.Z <= h.Z)
            {
                here = cc;
                break;
            }
        _limited = false;
        while (true)
        {
            int x = h.X - l.X + 1, y = h.Y - l.Y + 1, z = h.Z - l.Z + 1;
            bool full = (double)x * y * z * (Chunk.Size * Chunk.Size * Chunk.Size) > MaxCells;
            if (!full && x <= widest && z <= widest && y <= tallest || x == 1 && y == 1 && z == 1) break;
            _limited = true;
            if (y > tallest || x <= widest && z <= widest && y >= x && y >= z) Shrink(Axis.Y);
            else Shrink(x >= z ? Axis.X : Axis.Z);
        }
        if (_limited && !_limitTold)
        {
            _limitTold = true;
            GD.PushWarning($"FogView: the world is too wide, only chunks {l} to {h} around the party are kept (see FogView.MaxCells)");
        }
        (low, high) = (l, h);

        void Shrink(Axis axis)
        {
            int from = Along(l), to = Along(h), at = Along(here);
            if (at - from > to - at) l = With(l, at - (at - from - 1) / 2);
            else h = With(h, at + (to - at - 1) / 2);

            int Along(Int3 c) => axis == Axis.X ? c.X : axis == Axis.Y ? c.Y : c.Z;
            Int3 With(Int3 c, int value) => axis == Axis.X ? c with { X = value } : axis == Axis.Y ? c with { Y = value } : c with { Z = value };
        }
    }

    private bool _limited, _limitTold;

    /// <summary>Where the party was when the part to keep was chosen, so that it is chosen once only if the party is off the map.</summary>
    private Int3? _fittedFor;

    /// <summary>In a world of which only a part is kept: has the party walked out of that part?</summary>
    private bool Outside() => PartyCell() is { } cell && Index(cell) < 0 && World.ChunkOf(cell) != _fittedFor;

    private Int3? PartyCell()
    {
        foreach (var agent in _sim.Agents)
            if (Sees(agent)) return agent.Cell;
        return null;
    }

    private Texture2DArray NewTexture(Image.Format format)
    {
        var layers = new Godot.Collections.Array<Image>();
        for (int y = 0; y < _size.Y; y++) layers.Add(Image.CreateEmpty(_size.X, _size.Z, false, format));
        var texture = new Texture2DArray();
        texture.CreateFromImages(layers);
        GC.KeepAlive(layers); // see Surfaces.AddTriangles
        return texture;
    }

    /// <summary>Starts the change from what is on screen now to how things are, level by level where there is a difference.</summary>
    private void Compose()
    {
        _changed = false;
        float t = _instant ? 1 : _blend;
        int area = _size.X * _size.Z;
        for (int y = 0; y < _size.Y; y++)
        {
            bool upload = _moving[y], differs = false;
            int first = y * area;
            for (int i = first, k = first * 4; i < first + area; i++, k += 4)
            {
                byte sight = _count[i] > 0 ? InSight : _known[i] ? Earlier : (byte)0, light = _light[i];
                if (_texels[k + 1] == sight && _texels[k + 3] == light && _texels[k] == sight && _texels[k + 2] == light) continue;
                _texels[k] = _instant ? sight : Between(_texels[k], _texels[k + 1], t);
                _texels[k + 2] = _instant ? light : Between(_texels[k + 2], _texels[k + 3], t);
                _texels[k + 1] = sight;
                _texels[k + 3] = light;
                upload = true;
                differs |= _texels[k] != sight || _texels[k + 2] != light;
            }
            _moving[y] = differs;
            if (!upload) continue;
            Buffer.BlockCopy(_texels, first * 4, _layer, 0, _layer.Length);
            _cellTexture!.UpdateLayer(Image.CreateFromData(_size.X, _size.Z, false, Image.Format.Rgba8, _layer), y);
        }
        _blend = _instant ? 1 : 0;
        _paint.SetShaderParameter("blend", _blend);
    }

    private static byte Between(byte a, byte b, float t) => (byte)(a + (b - a) * t + 0.5f);

    private void UploadWalls(int y)
    {
        _wallsStale[y] = false;
        int area = _size.X * _size.Z, first = y * area;
        var blockers = _world.Blockers;
        for (int z = 0, i = 0; z < _size.Z; z++)
        for (int x = 0; x < _size.X; x++, i++)
        {
            var p = new Int3(_origin.X + x, _origin.Y + y, _origin.Z + z);
            int bits = _world.IsFullSolid(p) ? 8 : 0;
            if (_world.GetFace(p, Axis.X) != MaterialTable.Air || blockers?.BlocksFaceSight(p, Axis.X) == true) bits |= 1;
            if (_world.GetFace(p, Axis.Y) != MaterialTable.Air) bits |= 2;
            if (_world.GetFace(p, Axis.Z) != MaterialTable.Air || blockers?.BlocksFaceSight(p, Axis.Z) == true) bits |= 4;
            _wallLayer[i] = (byte)bits;
        }
        if (_wallLayer.AsSpan().SequenceEqual(_walls.AsSpan(first, area))) return;
        Buffer.BlockCopy(_wallLayer, 0, _walls, first, area);
        _wallTexture!.UpdateLayer(Image.CreateFromData(_size.X, _size.Z, false, Image.Format.R8, _wallLayer), y);
    }
}
