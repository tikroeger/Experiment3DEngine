using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;

/// <summary>What <see cref="IceView"/> looks like, as data.</summary>
public sealed record IceStyle
{
    /// <summary>Thin ice, through which the water shows, and thick ice.</summary>
    public Color Clear { get; init; } = new(0.50f, 0.68f, 0.78f);
    public Color Thick { get; init; } = new(0.86f, 0.93f, 0.97f);
    /// <summary>Cracks, and the edge towards open water.</summary>
    public Color Lines { get; init; } = new(0.97f, 0.99f, 1.0f);
    /// <summary>How much of what is below is covered by ice that is thin, and by ice of <see cref="ThickAt"/> or more; 0 to 1.</summary>
    public float ClearCover { get; init; } = 0.34f;
    public float ThickCover { get; init; } = 0.95f;
    /// <summary>The same for a film on the ground.</summary>
    public float SheetCover { get; init; } = 0.42f;
    /// <summary>Thickness in metres from which on ice is as white as it gets.</summary>
    public float ThickAt { get; init; } = 0.55f;
    /// <summary>How clearly old cracks in the ice show, 0 to 1.</summary>
    public float OldCracks { get; init; } = 0.55f;
    /// <summary>1 is wet and shiny, lower is duller.</summary>
    public float Gloss { get; init; } = 1;
    /// <summary>Seconds in which cracks under somebody run out, and in which they fade if the ice holds.</summary>
    public float CrackSeconds { get; init; } = 0.35f;
    public float HealSeconds { get; init; } = 8;
    /// <summary>Seconds for which the pieces of broken ice float.</summary>
    public float ShardSeconds { get; init; } = 4.5f;
    public Color Spray { get; init; } = new(0.88f, 0.94f, 0.98f, 0.55f);
}

/// <summary>
/// Shows ice (<see cref="IceSim"/>): lids on water, films on the ground and cells frozen through, as one surface without cells.
/// <c>AddChild(IceView.Create(sim, worldView))</c> is all a game needs.
///
/// The ice is painted onto the water, ground or ice the meshes show, so it lies right at the surface and follows the
/// cutaway; where snow lies on it, the snow stays as it is. The picture follows from the state alone and is right at once
/// after a load; the events <see cref="IceSim.Cracking"/> and <see cref="IceSim.Broke"/> only add cracks, floating pieces and spray.
/// </summary>
public sealed partial class IceView : Node3D
{
    /// <summary>Drawn onto the world before gas, weather and fog.</summary>
    public const int Priority = -20;
    private const float Interval = 0.1f;
    private const int MaxCracks = 8, MaxBreaks = 8, ShardsEach = 9;
    /// <summary>Snow this deep, in 1/255 m, hides the ice below it.</summary>
    private const int HiddenBy = 12;
    /// <summary>Kinds of surface, as the shader knows them.</summary>
    private const uint Lid = 64, Sheet = 128, Solid = 191, Rock = 240, Bank = 255;
    /// <summary>Under a floor, a slab or a block that is drawn: this much less for a lid or a fill of ice, and this for a cell with none.</summary>
    private const uint Under = 6, Roofed = 8;
    /// <summary>The cutaway the cells were painted for. What it hides covers nothing.</summary>
    private Cutaway _cut = Cutaway.None;

    private static Shader? _code, _shardCode;
    private static readonly StringName PCracks = "crack_at", PShow = "crack_show", PCount = "crack_count", PAge = "age";

    private sealed class Crack
    {
        public Int3 Cell;
        public Vector3 At;
        public float Age;
    }

    private sealed class Break
    {
        public required MultiMeshInstance3D Node;
        public required ShaderMaterial Paint;
        public float Age;
    }

    private Simulation _sim = null!;
    private World _world = null!;
    private WorldView? _view;
    private IceStyle _style = null!;
    private CellPaint _paint = null!;
    private SoftPuffs _puffs = null!;

    private readonly Dictionary<Int3, (IceForm Form, int Units)> _lids = new(), _sheets = new();
    /// <summary>Cells filled with ice. The simulation does not list them, so they are kept here.</summary>
    private readonly HashSet<Int3> _solid = new();
    private readonly HashSet<Int3> _touched = new(), _stale = new(), _now = new();
    private readonly List<Int3> _gone = new();
    private bool[] _isIce = Array.Empty<bool>();
    private readonly List<Crack> _cracks = new();
    private readonly List<Break> _breaks = new();
    private readonly List<(Int3 Cell, Vector3 At, int Units)> _news = new();
    private bool _freezes, _reloaded = true;
    private long _seen = -1;
    /// <summary>Time in which the simulation counts one step of a crack.</summary>
    private const double StepSeconds = 1.0 / 10;
    private float _since = Interval;
    private double _time;

    /// <summary>Is something in this cell to be seen? For fog of war: <c>ice.Shows = fog.InView</c>. It concerns cracks and floating pieces; the ice itself is dimmed with the ground.</summary>
    public Func<Int3, bool>? Shows { get; set; }

    /// <summary>Cells of ice shown now, in any form.</summary>
    public int CellCount => _lids.Count + _sheets.Count + _solid.Count;
    public double LastFrameMs { get; private set; }
    public double WorstFrameMs { get; private set; }

    /// <param name="view">Its cutaway is followed; null if nothing is ever cut.</param>
    public static IceView Create(Simulation sim, WorldView? view, IceStyle? style = null)
    {
        var ice = new IceView { Name = "IceView", _sim = sim, _world = sim.World, _view = view, ProcessPriority = 15 };
        IsoCamera.IgnoreHeight(ice);
        ice._paint = CellPaint.Create(_code ??= GD.Load<Shader>("res://ice.gdshader"), Priority, "ice");
        ice.AddChild(ice._paint);
        ice._puffs = SoftPuffs.Create(48);
        ice.AddChild(ice._puffs);
        ice.Style = style ?? new IceStyle();
        sim.Ice.Cracking += ice.OnCracking;
        sim.Ice.Broke += ice.OnBroke;
        ice._world.Changed += ice.OnChanged;
        ice._world.Reloaded += ice.OnReloaded;
        return ice;
    }

    public override void _ExitTree()
    {
        _sim.Ice.Cracking -= OnCracking;
        _sim.Ice.Broke -= OnBroke;
        _world.Changed -= OnChanged;
        _world.Reloaded -= OnReloaded;
    }

    /// <summary>May be changed at any time.</summary>
    public IceStyle Style
    {
        get => _style;
        set
        {
            _style = value;
            _paint.SetParameter("clear_colour", value.Clear);
            _paint.SetParameter("thick_colour", value.Thick);
            _paint.SetParameter("line_colour", value.Lines);
            _paint.SetParameter("clear_cover", value.ClearCover);
            _paint.SetParameter("thick_cover", value.ThickCover);
            _paint.SetParameter("sheet_cover", value.SheetCover);
            _paint.SetParameter("thick_at", value.ThickAt);
            _paint.SetParameter("lines", value.OldCracks);
            _paint.SetParameter("gloss", value.Gloss);
        }
    }

    // ---- what happens ----

    // Snow falling changes thousands of cells; as long as nothing freezes this is one comparison.
    private void OnChanged(Int3 cell)
    {
        if (_freezes || _solid.Count > 0) _touched.Add(cell);
    }

    private void OnReloaded() => _reloaded = true;

    private void OnCracking(Int3 cell, Agent agent)
    {
        // After a load this can be told a second time, and it can also start again while the old crack is healing.
        int known = _cracks.FindIndex(c => c.Cell == cell);
        if (known >= 0 && _cracks[known].Age <= _style.CrackSeconds) return;
        if (known >= 0) _cracks.RemoveAt(known);
        AddCrack(cell, agent, 0);
    }

    private void AddCrack(Int3 cell, Agent agent, float age)
    {
        if (_cracks.Count < MaxCracks) _cracks.Add(new Crack { Cell = cell, Age = age, At = new Vector3((float)agent.X, cell.Y + _world.GetFill(cell).Amt / 255f, (float)agent.Z) });
    }

    private void OnBroke(Int3 cell, int units)
    {
        if (_news.Count < 32) _news.Add((cell, new Vector3(cell.X + 0.5f, cell.Y + _world.GetFill(cell).Amt / 255f, cell.Z + 0.5f), units));
    }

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
        _since += dt;
        if (!_reloaded && _next < _batch.Count) Repaint(Budget);
        else if (_reloaded || _since >= Interval)
        {
            _since = 0;
            bool all = _reloaded | FindIce();
            _reloaded = false;
            var cut = _view?.Cut ?? Cutaway.None;
            if (cut != _cut)
            {
                _cut = cut;
                foreach (var c in _lids.Keys) if (RoofNear(c)) _stale.Add(c);
                foreach (var c in _solid) if (RoofNear(c)) _stale.Add(c);
            }
            if (all) StartAnew();
            if (_seen != _sim.Ice.Version) ReadCells();
            if (_touched.Count > 0) LookAtTouched();
            _batch.Clear();
            _batch.AddRange(_stale);
            _stale.Clear();
            _next = 0;
            if (all) Repaint(double.MaxValue); // a load does not show half of the ice
            else if (_batch.Count > 0) Repaint(Budget);
        }
        if (_news.Count > 0) Tell();
        if (_cracks.Count > 0) RunCracks(dt);
        if (_breaks.Count > 0) Float(dt);
    }

    // ---- reading the simulation ----

    /// <summary>Which materials are ice. A game may change its table while it runs. Returns true if that has become different.</summary>
    private bool FindIce()
    {
        var table = _world.Materials;
        if (!table.CanFreeze && !_freezes && _isIce.Length == table.Count) return false;
        var ice = new bool[table.Count];
        for (ushort id = 1; id < ice.Length; id++)
        {
            var def = table[id];
            if (def.Freeze is { } freeze && table.TryId(freeze.Into, out ushort into)) ice[into] = true;
            // Ice that was put there stays ice, whether or not anything freezes.
            ice[id] |= def is { Kind: MaterialKind.Granular, Rigid: true, Slippery: > 0 };
        }
        _freezes = table.CanFreeze;
        if (ice.AsSpan().SequenceEqual(_isIce)) return false;
        _isIce = ice;
        return true;
    }

    private bool IsIce(ushort material) => material < _isIce.Length && _isIce[material];

    private void StartAnew()
    {
        _paint.Clear();
        _lids.Clear();
        _sheets.Clear();
        _solid.Clear();
        _touched.Clear();
        _stale.Clear();
        _batch.Clear();
        _next = 0;
        _cracks.Clear();
        ShowCracks();
        _news.Clear();
        _puffs.Clear();
        foreach (var b in _breaks) b.Node.QueueFree();
        _breaks.Clear();
        _seen = -1;
        FindIce();
        foreach (var crack in _sim.Ice.Cracks) AddCrack(crack.Cell, crack.On, crack.Steps * (float)StepSeconds);
        if (!Array.Exists(_isIce, static i => i)) return;
        foreach (var (cc, chunk) in _world.Chunks)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillAmt[i] > 0 && IsIce(chunk.FillMat[i]))
                {
                    var c = new Int3((cc.X << Chunk.Bits) + (i & 15), (cc.Y << Chunk.Bits) + (i >> 8), (cc.Z << Chunk.Bits) + (i >> 4 & 15));
                    _solid.Add(c);
                    _stale.Add(c);
                }
    }

    /// <summary>Takes over lids and sheets, and notes the cells where something is different.</summary>
    private void ReadCells()
    {
        _now.Clear();
        bool known = _sim.Ice.ChangedSince(_seen, _now);
        _seen = _sim.Ice.Version;
        if (known)
        {
            foreach (var c in _now)
            {
                Take(_lids, IceForm.Lid, c, _sim.Ice.LidIn(c));
                Take(_sheets, IceForm.Sheet, c, _sim.Ice.SheetIn(c));
            }
            return;
        }
        var cells = _sim.Ice.Cells;
        Read(IceForm.Lid, _lids);
        Read(IceForm.Sheet, _sheets);

        void Take(Dictionary<Int3, (IceForm, int Units)> shown, IceForm form, Int3 c, int units)
        {
            if (units == shown.GetValueOrDefault(c).Units) return;
            if (units == 0) shown.Remove(c);
            else shown[c] = (form, units);
            _stale.Add(c);
        }

        void Read(IceForm form, Dictionary<Int3, (IceForm, int Units)> shown)
        {
            _now.Clear();
            foreach (var ice in cells)
            {
                if (ice.Form != form) continue;
                _now.Add(ice.Cell);
                if (shown.TryGetValue(ice.Cell, out var old) && old.Units == ice.Units) continue;
                shown[ice.Cell] = (form, ice.Units);
                _stale.Add(ice.Cell);
            }
            if (_now.Count == shown.Count) return;
            _gone.Clear();
            foreach (var c in shown.Keys) if (!_now.Contains(c)) _gone.Add(c);
            foreach (var c in _gone)
            {
                shown.Remove(c);
                _stale.Add(c);
            }
        }
    }

    /// <summary>Fill or structure has changed: ice as a fill of its own may have come or gone, and snow may lie on ice.</summary>
    private void LookAtTouched()
    {
        foreach (var c in _touched)
        {
            var (material, amount) = _world.GetFill(c);
            bool ice = amount > 0 && IsIce(material);
            if (ice ? _solid.Add(c) : _solid.Remove(c)) _stale.Add(c);
            else if (ice || Known(c) || Known(c + Int3.Down) || BesideLid(c) || BesideLid(c + Int3.Down)) _stale.Add(c);
        }
        _touched.Clear();

        bool Known(Int3 c) => _lids.ContainsKey(c) || _sheets.ContainsKey(c) || _solid.Contains(c);

        // Ice runs on under its bank, but not over open water, and that may flow there or drain away.
        bool BesideLid(Int3 c)
        {
            if (_lids.Count == 0) return false;
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
                if (_lids.ContainsKey(new Int3(c.X + x, c.Y, c.Z + z))) return true;
            return false;
        }
    }

    // ---- the picture ----

    /// <summary>Milliseconds per frame for working out the picture. A large lake that freezes or is snowed on takes several frames for it.</summary>
    private const double Budget = 1;

    /// <summary>The changes being worked on, up to where that is done.</summary>
    private readonly List<Int3> _batch = new();
    private int _next;

    /// <summary>
    /// Works out the texels of all cells that follow from a change, and shows them once all are done. Each follows from the state
    /// of the world alone, so it does not matter if that goes on in the meantime: what changes then comes with the next batch.
    /// </summary>
    private void Repaint(double budget)
    {
        long start = Stopwatch.GetTimestamp();
        for (; _next < _batch.Count; _next++)
        {
            if ((_next & 31) == 31 && Stopwatch.GetElapsedTime(start).TotalMilliseconds > budget) return;
            var c = _batch[_next];
            Paint(c);
            Paint(c + Int3.Down);
            // Only the bank of a lid depends on what is beside it, not the lid itself: within a lake that is nothing.
            Banks(c);
            if (_lids.ContainsKey(c + Int3.Down)) Banks(c + Int3.Down);
        }
        _paint.Flush();

        void Banks(Int3 c)
        {
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
                if ((x != 0 || z != 0) && new Int3(c.X + x, c.Y, c.Z + z) is var n && !_lids.ContainsKey(n)) Paint(n);
        }

        void Paint(Int3 c) => _paint.Set(c, 0, Texel(c));
    }

    /// <summary>
    /// The ice whose surface lies in a cell, as ice.gdshader reads it, or 0. Ice on a full block is the surface of the
    /// block, so it belongs to the cell of that.
    /// </summary>
    private uint Texel(Int3 c)
    {
        var above = c + Int3.Up;
        bool under = IsRoof(above) && !_cut.IsHidden(above);
        var (material, amount) = _world.GetFill(c);
        if (amount > 0 && IsIce(material)) return Value(255, Top(c, amount), Free(above), under ? Solid - Under : Solid);
        if (_lids.TryGetValue(c, out var lid)) return Value(lid.Units, Top(c, amount), Free(above), under ? Lid - Under : Lid);

        // On a floor or a half block it lies inside its cell, otherwise at the very bottom, on the cell below.
        bool floor = _world.GetFace(c, Axis.Y) != MaterialTable.Air;
        if ((floor || IsSlab(c)) && _sheets.TryGetValue(c, out var sheet))
            return Value(sheet.Units, IsSlab(c) ? 0.5f : ChunkMesher.FloorThickness, Free(c), Sheet);
        if (_world.GetFace(above, Axis.Y) == MaterialTable.Air && !IsSlab(above) && _sheets.TryGetValue(above, out sheet))
            return Value(sheet.Units, 1, Free(above), Sheet);

        // The bank of a frozen pond: the ice runs on under it, so that it does not end short of the shore.
        if (_lids.Count == 0) return 0;
        if (amount > 0 && _world.Materials[material].Kind == MaterialKind.Liquid) return under ? Roofed << 24 : 0;
        int thickest = 0;
        Int3 best = default;
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
        {
            var n = new Int3(c.X + x, c.Y, c.Z + z);
            if (!_lids.TryGetValue(n, out lid) || lid.Units <= thickest) continue;
            (thickest, best) = (lid.Units, n);
        }
        return thickest == 0 ? 0 : Value(thickest, Top(best, _world.GetFill(best).Amt), Free(best + Int3.Up), _world.IsFullSolid(c) || under ? Rock : Bank);

        static uint Value(int units, float height, float free, uint kind) =>
            (uint)Math.Clamp(units, 1, 255) | (uint)(Math.Clamp(height, 0, 1) * 255 + 0.5f) << 8 | (uint)(free * 255 + 0.5f) << 16 | kind << 24;
    }

    /// <summary>
    /// How high the surface of the fill of a cell is drawn in it. Under a floor, a slab or a block it stops <see cref="ChunkMesher.LidGap"/>
    /// below the top of the cell, which is where the top of the floor is: that is not to look frozen.
    /// </summary>
    private float Top(Int3 c, byte amount)
    {
        float top = ChunkMesher.FillTop(amount, IsSlab(c));
        var above = c + Int3.Up;
        return IsRoof(above) && !_cut.IsHidden(above) ? Math.Min(top, 1 - ChunkMesher.LidGap) : top;
    }

    /// <summary>Is there a floor, a slab or a block at the bottom of a cell, so that it covers the one below?</summary>
    private bool IsRoof(Int3 c) => _world.GetFace(c, Axis.Y) != MaterialTable.Air || _world.GetSolid(c) != MaterialTable.Air;

    /// <summary>Is there one over a cell or one of those around it, which are painted together with it?</summary>
    private bool RoofNear(Int3 c)
    {
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
            if (IsRoof(new Int3(c.X + x, c.Y + 1, c.Z + z))) return true;
        return false;
    }

    /// <summary>How much of the ice below the fill of a cell is to be seen, 0 to 1.</summary>
    private float Free(Int3 c)
    {
        var (material, amount) = _world.GetFill(c);
        if (amount == 0 || IsIce(material)) return 1;
        int hides = _world.Materials[material].Kind == MaterialKind.Liquid ? HiddenBy * 5 : HiddenBy;
        return Math.Max(0, 1 - amount / (float)hides);
    }

    private bool IsSlab(Int3 c) => _world.GetSolid(c) != MaterialTable.Air && _world.GetShape(c) == CellShape.Slab;

    // ---- giving way ----

    private void RunCracks(float dt)
    {
        for (int i = _cracks.Count - 1; i >= 0; i--)
        {
            var crack = _cracks[i];
            crack.Age += dt;
            if (crack.Age > _style.CrackSeconds + _style.HealSeconds || _sim.Ice.LidIn(crack.Cell) == 0 && !_solid.Contains(crack.Cell)) _cracks.RemoveAt(i);
        }
        ShowCracks();
    }

    private readonly Vector4[] _crackAt = new Vector4[MaxCracks];
    private readonly float[] _crackShow = new float[MaxCracks];

    private void ShowCracks()
    {
        int n = 0;
        foreach (var crack in _cracks)
        {
            if (Hidden(crack.Cell)) continue;
            float grown = Mathf.Min(1, crack.Age / Math.Max(_style.CrackSeconds, 0.01f));
            _crackAt[n] = new Vector4(crack.At.X, crack.At.Y, crack.At.Z, 0.35f + 0.65f * grown);
            _crackShow[n++] = 1 - Mathf.SmoothStep(0.35f, 1, (crack.Age - _style.CrackSeconds) / Math.Max(_style.HealSeconds, 0.01f));
        }
        _paint.SetParameter(PCracks, _crackAt);
        _paint.SetParameter(PShow, _crackShow);
        _paint.SetParameter(PCount, n);
    }

    private bool Hidden(Int3 c) => (_view?.Cut ?? Cutaway.None).IsHidden(c) || Shows != null && !Shows(c) && !Shows(c + Int3.Up);

    /// <summary>Ice has broken: pieces tip and float for a while, and it splashes.</summary>
    private void Tell()
    {
        foreach (var (cell, at, units) in _news)
        {
            if (Hidden(cell) || _breaks.Count >= MaxBreaks) continue;
            var paint = new ShaderMaterial { Shader = _shardCode ??= new Shader { Code = ShardShader } };
            float white = Mathf.Clamp(units / 255f / Math.Max(_style.ThickAt, 0.01f), 0, 1);
            paint.SetShaderParameter("colour", _style.Clear.Lerp(_style.Thick, 0.45f + 0.55f * white));
            paint.SetShaderParameter("lasts", _style.ShardSeconds);
            var pieces = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Plate(paint), InstanceCount = ShardsEach };
            float thick = Mathf.Clamp(units / 255f, 0.025f, 0.12f);
            uint h = (uint)(cell.X * 73856093 ^ cell.Z * 19349663 ^ cell.Y * 83492791);
            for (int i = 0; i < ShardsEach; i++)
            {
                float a = i * 2.39996f + Next(), r = 0.46f * Mathf.Sqrt((i + 0.3f) / ShardsEach), size = 0.13f + 0.13f * Next();
                var turn = new Basis(Vector3.Up, Next() * Mathf.Tau).Scaled(new Vector3(size, thick, size * (0.7f + 0.5f * Next())));
                pieces.SetInstanceTransform(i, new Transform3D(turn, new Vector3(Mathf.Cos(a) * r, -thick * 0.4f, Mathf.Sin(a) * r)));
                pieces.SetInstanceCustomData(i, new Color(Next(), Next(), Next(), Next()));
            }
            var node = new MultiMeshInstance3D { Multimesh = pieces, Position = at, CustomAabb = new Aabb(-Vector3.One * 1.5f, Vector3.One * 3) };
            AddChild(node);
            _breaks.Add(new Break { Node = node, Paint = paint });
            for (int i = 0; i < 4; i++)
            {
                float a = i * 1.7f + Next();
                _puffs.Add(at + new Vector3(Mathf.Cos(a), 0.1f, Mathf.Sin(a)) * 0.28f, _style.Spray, 0.22f + 0.2f * Next(), 0.35f + 0.5f * Next(), 0.6f + 0.3f * Next(), 0.04f * i);
            }

            float Next()
            {
                h = h * 1664525 + 1013904223;
                return (h >> 8) / (float)(1 << 24);
            }
        }
        _news.Clear();
    }

    private void Float(float dt)
    {
        for (int i = _breaks.Count - 1; i >= 0; i--)
        {
            var b = _breaks[i];
            b.Age += dt;
            b.Paint.SetShaderParameter(PAge, b.Age);
            if (b.Age < _style.ShardSeconds) continue;
            b.Node.QueueFree();
            _breaks.RemoveAt(i);
        }
    }

    /// <summary>An irregular piece of ice with five corners, 2 wide and 1 thick.</summary>
    private static ArrayMesh Plate(Material material)
    {
        var top = new[] { new Vector2(1, 0.1f), new(0.25f, 0.95f), new(-0.8f, 0.7f), new(-0.9f, -0.45f), new(0.2f, -1) };
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetSmoothGroup(uint.MaxValue); // flat faces
        for (int i = 0; i < top.Length; i++)
        {
            Vector2 a = top[i], b = top[(i + 1) % top.Length];
            Triangle(new(0, 0.5f, 0), new(a.X, 0.5f, a.Y), new(b.X, 0.5f, b.Y));
            Vector3 la = new(a.X * 0.9f, -0.5f, a.Y * 0.9f), lb = new(b.X * 0.9f, -0.5f, b.Y * 0.9f);
            Triangle(new(a.X, 0.5f, a.Y), la, new(b.X, 0.5f, b.Y));
            Triangle(new(b.X, 0.5f, b.Y), la, lb);
        }
        tool.GenerateNormals();
        tool.SetMaterial(material);
        return tool.Commit();

        void Triangle(Vector3 a, Vector3 b, Vector3 c)
        {
            tool.AddVertex(a);
            tool.AddVertex(b);
            tool.AddVertex(c);
        }
    }

    private const string ShardShader = """
        shader_type spatial;
        render_mode cull_disabled;
        stencil_mode write, compare_always, 77; // no ice is painted onto them
        uniform vec3 colour : source_color;
        uniform float age;
        uniform float lasts = 4.5;
        void vertex() {
            // INSTANCE_CUSTOM: four numbers of its own.
            vec4 r = INSTANCE_CUSTOM;
            float wild = exp(-age * 1.3), left = 1.0 - smoothstep(0.55, 1.0, age / lasts - 0.25 * (r.x - 0.5));
            float a = (0.75 * wild + 0.05) * sin(age * (3.0 + 2.0 * r.y) + r.x * 6.3), b = (0.65 * wild + 0.05) * cos(age * (2.6 + 2.0 * r.z) + r.y * 6.3);
            vec3 p = mat3(MODEL_MATRIX) * VERTEX * left, n = normalize(mat3(MODEL_MATRIX) * NORMAL);
            mat3 tip = mat3(vec3(cos(a), sin(a), 0.0), vec3(-sin(a), cos(a), 0.0), vec3(0.0, 0.0, 1.0))
                * mat3(vec3(1.0, 0.0, 0.0), vec3(0.0, cos(b), sin(b)), vec3(0.0, -sin(b), cos(b)));
            vec3 at = MODEL_MATRIX[3].xyz;
            at.y += 0.35 * sin(min(age * 5.0, PI)) * r.w * step(age * 5.0, PI) + 0.012 * sin(age * 2.0 + r.z * 6.3) - 0.06 * (1.0 - left);
            at.xz += (r.yz - 0.5) * 0.25 * (1.0 - wild);
            VERTEX = (inverse(MODEL_MATRIX) * vec4(at + tip * p, 1.0)).xyz;
            NORMAL = normalize(transpose(mat3(MODEL_MATRIX)) * (tip * n));
        }
        void fragment() {
            ALBEDO = colour;
            ROUGHNESS = 0.22;
            SPECULAR = 0.6;
        }
        """;
}
