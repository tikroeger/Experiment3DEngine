using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Godot;
using Sim;

/// <summary>
/// Draws all gas of a world as soft, drifting volumes. Colour comes from the material and
/// thickness from the concentration, so a new gas needs no work here.
///
/// Every chunk near gas gets a small volume texture with one texel per cell, and a shader
/// marches through it (gas.gdshader). The volumes are refreshed about ten times a second,
/// only where the gas changed, and the picture glides from one state to the next.
/// </summary>
public partial class GasView : Node3D
{
    /// <summary>Cells per side of a volume: the chunk and one cell of its neighbours all around.</summary>
    private const int Side = Chunk.Size + 2;
    private const int Volume = Side * Side * Side;
    /// <summary>The structure is remembered one cell further out, because a cell's far sides belong to the next cell.</summary>
    private const int RawSide = Side + 2;
    private const int SliceBytes = Side * Side * 8;
    private const byte SolidBit = 8;
    /// <summary>Concentration to this power is drawn as density; below 1 it keeps thin gas visible.</summary>
    private const float ThinBoost = 0.6f;

    /// <summary>Seconds between looks at the world, and the time the picture takes to follow.</summary>
    public double Interval { get; set; } = 0.1;
    /// <summary>Opacity: optical depth per metre at full concentration.</summary>
    public float Thickness { get; set; } = 2.0f;
    /// <summary>Speed of the drifting motion; 0 freezes it.</summary>
    public float Drift { get; set; } = 1.0f;

    /// <summary>
    /// Colour of the ambient light on the gas; its energy is always the scene's. If null, it is
    /// the scene's own colour, or a neutral one where that comes from a sky.
    /// </summary>
    public Color? Ambient { get; set; }

    /// <summary>Number of chunk volumes being drawn.</summary>
    public int VolumeCount => _views.Count;

    /// <summary>One chunk's volume.</summary>
    private sealed class ChunkGas
    {
        public required MeshInstance3D Node;
        public required ShaderMaterial Material;
        /// <summary>The picture moves from one of these to the other; the older one is overwritten next.</summary>
        public readonly ImageTexture3D[] Gas = new ImageTexture3D[2];
        public int Newest;
        public bool Moving;
        public required ImageTexture3D ClosedSides;

        public Int3 Chunk;
        public readonly float[] Sum = new float[Volume * 4];
        public byte[] Shown = new byte[SliceBytes * Side];
        public byte[] Next = new byte[SliceBytes * Side];
        public bool Any, WasAny;
        /// <summary>The cells holding gas, in the new state and in the one before.</summary>
        public Int3 Min, Max, OldMin, OldMax;
        /// <summary>Thin walls (bits 0–2) and full solids (bit 3) around the chunk as last seen.</summary>
        public readonly byte[] Raw = new byte[RawSide * RawSide * RawSide];
        public bool StructureChanged;
    }

    private static readonly StringName PBlend = "blend", PCutY = "cut_y", PFrom = "gas_from", PTo = "gas_to";
    private static readonly StringName PBoxMin = "box_min", PBoxMax = "box_max", POrigin = "chunk_origin", PClosed = "closed_sides";
    private static readonly StringName PNoise = "noise_texture", PThickness = "thickness", PDrift = "drift_speed";
    private static readonly StringName PSunDirection = "sun_direction", PSunColor = "sun_color", PAmbient = "ambient_color";

    private readonly Dictionary<Int3, ChunkGas> _views = new();
    private readonly Stack<ChunkGas> _spare = new();
    private readonly List<Int3> _gone = new();
    private readonly byte[] _sliceBytes = new byte[SliceBytes];
    private readonly byte[] _sideBytes = new byte[Side * Side * 4];
    private readonly Image[] _gasSlices = new Image[Side], _sideSlices = new Image[Side];
    private readonly Godot.Collections.Array<Image> _gasImages = new(), _sideImages = new();
    private readonly byte[] _nearRow = new byte[RawSide * RawSide * RawSide], _nearPlane = new byte[RawSide * RawSide * RawSide], _near = new byte[RawSide * RawSide * RawSide];
    private Color[] _colors = Array.Empty<Color>();

    private World _world = null!;
    private WorldView? _cutFrom;
    private Cutaway _seenCut = Cutaway.None;
    private DirectionalLight3D? _sun;
    private Shader _shader = null!;
    private BoxMesh _box = null!;
    private ImageTexture3D _noise = null!;
    private long _seen = -1;
    private double _blend = 1;
    private (Vector3 Direction, Color Sun, Color Ambient, float Thickness, float Drift) _look;

    /// <param name="cutFrom">Gas in cells that this view's <see cref="WorldView.Cut"/> hides is not drawn; null shows everything.</param>
    /// <param name="sun">Light that shades the gas; if null, the first directional light in the scene.</param>
    public void Init(World world, WorldView? cutFrom = null, DirectionalLight3D? sun = null)
    {
        _world = world;
        _cutFrom = cutFrom;
        _sun = sun;
        IsoCamera.IgnoreHeight(this);
        _shader = GD.Load<Shader>("res://gas.gdshader");
        _box = new BoxMesh { Size = Vector3.One };
        for (int z = 0; z < Side; z++)
        {
            _gasImages.Add(_gasSlices[z] = Image.CreateEmpty(Side, Side, false, Image.Format.Rgbah));
            _sideImages.Add(_sideSlices[z] = Image.CreateEmpty(Side, Side, false, Image.Format.Rgba8));
        }
        _noise = MakeNoise();
        _world.Changed += OnCellChanged;
        _world.Reloaded += OnReloaded;
    }

    public override void _ExitTree()
    {
        _world.Changed -= OnCellChanged;
        _world.Reloaded -= OnReloaded;
    }

    /// <summary>CPU time this view took in the last frame, and the most it ever took after its first second.</summary>
    public double LastFrameMs { get; private set; }
    public double WorstFrameMs { get; private set; }
    private double _age;

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        UpdateView(delta);
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if ((_age += delta) > 1) WorstFrameMs = Math.Max(WorstFrameMs, LastFrameMs);
    }

    private void UpdateView(double delta)
    {
        if (_blend < 1)
        {
            _blend = Math.Min(1, _blend + delta / Math.Max(Interval, 0.001));
            if (_blend > 0.999) Settle();
        }
        var cut = _cutFrom?.Cut ?? Cutaway.None;
        if (_blend >= 1 && (_seen != _world.GasVersion || _seenCut != cut)) Refresh(cut);
        if (_views.Count == 0) return;

        UpdateLook();
        // Hidden cells are left out of the volumes. A cut through the whole world is also a clean edge.
        int level = cut.Area == null ? cut.Y : int.MaxValue;
        float cutY = level == int.MaxValue ? 1e6f : level;
        foreach (var view in _views.Values)
        {
            view.Node.Visible = view.Node.Position.Y - view.Node.Scale.Y / 2 < level;
            view.Material.SetShaderParameter(PBlend, (float)_blend);
            view.Material.SetShaderParameter(PCutY, cutY);
        }
    }

    // ---- reading the world ----

    /// <summary>Reads all gas and starts the move towards it.</summary>
    private void Refresh(in Cutaway cut)
    {
        _seenCut = cut;
        _seen = _world.GasVersion;
        if (_colors.Length != _world.Materials.Count)
        {
            _colors = new Color[_world.Materials.Count];
            for (ushort id = 0; id < _colors.Length; id++)
            {
                var def = _world.Materials[id];
                _colors[id] = new Color(def.R, def.G, def.B).SrgbToLinear();
            }
        }

        foreach (var view in _views.Values)
        {
            Array.Clear(view.Sum);
            (view.WasAny, view.OldMin, view.OldMax) = (view.Any, view.Min, view.Max);
            view.Any = false;
        }

        ChunkGas? own = null;
        foreach (var (cell, mat, amt) in _world.GasCells())
        {
            if (cut.IsHidden(cell)) continue;
            var color = _colors[mat];
            float a = amt / 255f;
            // The cell itself, and the rim of every chunk it borders on.
            var min = World.ChunkOf(new Int3(cell.X - 1, cell.Y - 1, cell.Z - 1));
            var max = World.ChunkOf(new Int3(cell.X + 1, cell.Y + 1, cell.Z + 1));
            if (min == max)
            {
                if (own == null || own.Chunk != min) own = ViewOf(min);
                Add(own, cell, color, a);
                continue;
            }
            for (int y = min.Y; y <= max.Y; y++)
            for (int z = min.Z; z <= max.Z; z++)
            for (int x = min.X; x <= max.X; x++)
                Add(ViewOf(new Int3(x, y, z)), cell, color, a);
        }

        bool moving = false;
        foreach (var view in _views.Values)
        {
            Array.Clear(view.Next);
            var next = MemoryMarshal.Cast<byte, Half>(view.Next.AsSpan());
            var sum = view.Sum;
            for (int i = 0; i < sum.Length; i += 4)
            {
                if (sum[i + 3] == 0) continue;
                float density = MathF.Pow(sum[i + 3], ThinBoost), scale = density / sum[i + 3];
                next[i] = (Half)(sum[i] * scale);
                next[i + 1] = (Half)(sum[i + 1] * scale);
                next[i + 2] = (Half)(sum[i + 2] * scale);
                next[i + 3] = (Half)density;
            }
            if (view.Next.AsSpan().SequenceEqual(view.Shown)) continue;

            (view.Shown, view.Next) = (view.Next, view.Shown);
            view.Newest ^= 1;
            Upload(view.Gas[view.Newest], view.Shown);
            view.Material.SetShaderParameter(PFrom, view.Gas[view.Newest ^ 1]);
            view.Material.SetShaderParameter(PTo, view.Gas[view.Newest]);
            view.Moving = true;
            moving = true;
            // While the picture moves, the box has to hold both states; Settle shrinks it again.
            if (!view.Any) (view.Min, view.Max) = (view.OldMin, view.OldMax);
            else if (view.WasAny) Place(view, Low(view.Min, view.OldMin), High(view.Max, view.OldMax));
            else Place(view, view.Min, view.Max);
        }
        foreach (var view in _views.Values)
            if (view.StructureChanged) UploadStructure(view);
        if (moving) _blend = 0;
    }

    private static void Add(ChunkGas view, Int3 cell, Color color, float amount)
    {
        int lx = cell.X - (view.Chunk.X << Chunk.Bits) + 1;
        int ly = cell.Y - (view.Chunk.Y << Chunk.Bits) + 1;
        int lz = cell.Z - (view.Chunk.Z << Chunk.Bits) + 1;
        int i = (lx + Side * (ly + Side * lz)) * 4;
        var sum = view.Sum;
        sum[i] += color.R * amount;
        sum[i + 1] += color.G * amount;
        sum[i + 2] += color.B * amount;
        sum[i + 3] += amount;

        if (!view.Any)
        {
            view.Any = true;
            view.Min = view.Max = cell;
            return;
        }
        view.Min = Low(view.Min, cell);
        view.Max = High(view.Max, cell);
    }

    private static Int3 Low(Int3 a, Int3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    private static Int3 High(Int3 a, Int3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

    /// <summary>The move is complete: what was new is now simply what is there.</summary>
    private void Settle()
    {
        _blend = 1;
        _gone.Clear();
        foreach (var (cc, view) in _views)
        {
            if (!view.Any)
            {
                _gone.Add(cc);
                continue;
            }
            if (!view.Moving) continue;
            view.Moving = false;
            view.Material.SetShaderParameter(PFrom, view.Gas[view.Newest]);
            Place(view, view.Min, view.Max);
        }
        foreach (var cc in _gone)
        {
            var view = _views[cc];
            _views.Remove(cc);
            view.Node.Visible = false;
            _spare.Push(view);
        }
    }

    /// <summary>
    /// Puts the box around the gas, one cell wider for the soft edge but inside the chunk.
    /// Its sorting box is always the whole chunk, which keeps chunks in the right order.
    /// </summary>
    private static void Place(ChunkGas view, Int3 low, Int3 high)
    {
        var origin = new Vector3(view.Chunk.X, view.Chunk.Y, view.Chunk.Z) * Chunk.Size;
        var far = origin + Vector3.One * Chunk.Size;
        var min = (new Vector3(low.X, low.Y, low.Z) - Vector3.One).Clamp(origin, far);
        var max = (new Vector3(high.X, high.Y, high.Z) + Vector3.One * 2).Clamp(origin, far);
        var size = (max - min).Max(Vector3.One * 0.01f);
        view.Node.Position = (min + max) / 2;
        view.Node.Scale = size;
        view.Node.CustomAabb = new Aabb((origin - view.Node.Position) / size, Vector3.One * Chunk.Size / size);
        view.Material.SetShaderParameter(POrigin, origin);
        view.Material.SetShaderParameter(PBoxMin, min);
        view.Material.SetShaderParameter(PBoxMax, max);
    }

    // ---- volumes ----

    private ChunkGas ViewOf(Int3 cc)
    {
        if (_views.TryGetValue(cc, out var view)) return view;
        if (!_spare.TryPop(out view)) view = NewView();
        view.Chunk = cc;
        view.Any = view.WasAny = false;
        view.Moving = false;
        Array.Clear(view.Sum);
        _views[cc] = view;
        if (view.Shown.AsSpan().ContainsAnyExcept((byte)0))
        {
            Array.Clear(view.Shown);
            Upload(view.Gas[view.Newest], view.Shown);
        }
        ReadStructure(view);
        _look = default; // new material: hand out the lighting again
        return view;
    }

    private ChunkGas NewView()
    {
        var material = new ShaderMaterial { Shader = _shader };
        var node = new MeshInstance3D
        {
            Mesh = _box,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(node);
        var sides = new ImageTexture3D();
        sides.Create(Image.Format.Rgba8, Side, Side, Side, false, _sideImages);
        var view = new ChunkGas { Node = node, Material = material, ClosedSides = sides };
        for (int i = 0; i < 2; i++)
        {
            foreach (var slice in _gasSlices) slice.Fill(new Color(0, 0, 0, 0));
            view.Gas[i] = new ImageTexture3D();
            view.Gas[i].Create(Image.Format.Rgbah, Side, Side, Side, false, _gasImages);
        }
        material.SetShaderParameter(PClosed, sides);
        material.SetShaderParameter(PNoise, _noise);
        material.SetShaderParameter(PFrom, view.Gas[1]);
        material.SetShaderParameter(PTo, view.Gas[0]);
        return view;
    }

    private void Upload(ImageTexture3D texture, byte[] data)
    {
        for (int z = 0; z < Side; z++)
        {
            Buffer.BlockCopy(data, z * SliceBytes, _sliceBytes, 0, SliceBytes);
            _gasSlices[z].SetData(Side, Side, false, Image.Format.Rgbah, _sliceBytes);
        }
        texture.Update(_gasImages);
    }

    // ---- walls ----

    private byte StructureAt(Int3 p) => (byte)(
        (_world.GetFace(p, Axis.X) != MaterialTable.Air ? 1 : 0)
        | (_world.GetFace(p, Axis.Y) != MaterialTable.Air ? 2 : 0)
        | (_world.GetFace(p, Axis.Z) != MaterialTable.Air ? 4 : 0)
        | (_world.IsFullSolid(p) ? SolidBit : 0));

    private void ReadStructure(ChunkGas view)
    {
        Array.Clear(view.Raw);
        int ox = (view.Chunk.X << Chunk.Bits) - 2, oy = (view.Chunk.Y << Chunk.Bits) - 2, oz = (view.Chunk.Z << Chunk.Bits) - 2;
        // Straight from the arrays of the chunk and its neighbours; asking cell by cell takes milliseconds.
        for (int cy = view.Chunk.Y - 1; cy <= view.Chunk.Y + 1; cy++)
        for (int cz = view.Chunk.Z - 1; cz <= view.Chunk.Z + 1; cz++)
        for (int cx = view.Chunk.X - 1; cx <= view.Chunk.X + 1; cx++)
        {
            if (!_world.Chunks.TryGetValue(new Int3(cx, cy, cz), out var chunk)) continue;
            int bx = (cx << Chunk.Bits) - ox, by = (cy << Chunk.Bits) - oy, bz = (cz << Chunk.Bits) - oz;
            int x0 = Math.Max(0, bx), x1 = Math.Min(RawSide, bx + Chunk.Size);
            for (int z = Math.Max(0, bz); z < Math.Min(RawSide, bz + Chunk.Size); z++)
            for (int y = Math.Max(0, by); y < Math.Min(RawSide, by + Chunk.Size); y++)
            {
                int from = Chunk.Index(x0 - bx, y - by, z - bz), to = x0 + RawSide * (y + RawSide * z);
                for (int x = x0; x < x1; x++, from++, to++)
                {
                    int bits = chunk.FaceX[from] != MaterialTable.Air ? 1 : 0;
                    if (chunk.FaceY[from] != MaterialTable.Air) bits |= 2;
                    if (chunk.FaceZ[from] != MaterialTable.Air) bits |= 4;
                    if (chunk.Solid[from] != MaterialTable.Air && chunk.Shape[from] == (byte)CellShape.Full) bits |= SolidBit;
                    view.Raw[to] = (byte)bits;
                }
            }
        }
        view.StructureChanged = true;
    }

    private void UploadStructure(ChunkGas view)
    {
        view.StructureChanged = false;
        const int dx = 1, dy = RawSide, dz = RawSide * RawSide;
        var raw = view.Raw;
        // Only open cells next to some wall, floor or block have anything closed.
        Spread(raw, _nearRow, dx);
        Spread(_nearRow, _nearPlane, dy);
        Spread(_nearPlane, _near, dz);
        for (int z = 0; z < Side; z++)
        {
            Array.Clear(_sideBytes);
            for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                int i = x + 1 + (y + 1) * dy + (z + 1) * dz, o = (x + y * Side) * 4;
                if (_near[i] == 0 || (raw[i] & SolidBit) != 0) continue;
                _sideBytes[o] = (byte)(
                    (Open(raw, i, -dx, 1) ? 0 : 1) | (Open(raw, i, -dy, 2) ? 0 : 2) | (Open(raw, i, -dz, 4) ? 0 : 4)
                    | (Open(raw, i, dx, 1) ? 0 : 8) | (Open(raw, i, dy, 2) ? 0 : 16) | (Open(raw, i, dz, 4) ? 0 : 32));
                _sideBytes[o + 1] = (byte)(ClosedCorners(raw, i, dx, 1, dy, 2) | ClosedCorners(raw, i, dx, 1, dz, 4) << 4);
                _sideBytes[o + 2] = (byte)ClosedCorners(raw, i, dy, 2, dz, 4);
                int corners = 0;
                for (int corner = 0; corner < 8; corner++)
                {
                    int a = (corner & 1) != 0 ? dx : -dx, b = (corner & 2) != 0 ? dy : -dy, c = (corner & 4) != 0 ? dz : -dz;
                    if (!OpenCorner(raw, i, a, b, c)) corners |= 1 << corner;
                }
                _sideBytes[o + 3] = (byte)corners;
            }
            _sideSlices[z].SetData(Side, Side, false, Image.Format.Rgba8, _sideBytes);
        }
        view.ClosedSides.Update(_sideImages);
    }

    /// <summary>
    /// Whether gas can pass from a remembered cell to the next one along an axis.
    /// <paramref name="step"/> is the distance in the array, negative for the low side, and
    /// <paramref name="face"/> the bit of the thin wall on that axis, which the higher cell owns.
    /// </summary>
    private static bool Open(byte[] raw, int i, int step, int face) =>
        (raw[i + step] & SolidBit) == 0 && (raw[Math.Max(i, i + step)] & face) == 0;

    /// <summary>Which of the four diagonal neighbours in a plane cannot be reached by way of either side.</summary>
    private static int ClosedCorners(byte[] raw, int i, int da, int faceA, int db, int faceB)
    {
        int bits = 0;
        for (int corner = 0; corner < 4; corner++)
        {
            int a = (corner & 1) != 0 ? da : -da, b = (corner & 2) != 0 ? db : -db;
            if (!OpenDiagonal(raw, i, a, faceA, b, faceB)) bits |= 1 << corner;
        }
        return bits;
    }

    /// <summary>Each cell gets what it or its neighbours on one axis have.</summary>
    private static void Spread(byte[] from, byte[] to, int step)
    {
        for (int i = step; i < from.Length - step; i++) to[i] = (byte)(from[i - step] | from[i] | from[i + step]);
    }

    private static bool OpenDiagonal(byte[] raw, int i, int a, int faceA, int b, int faceB) =>
        Open(raw, i, a, faceA) && Open(raw, i + a, b, faceB)
        || Open(raw, i, b, faceB) && Open(raw, i + b, a, faceA);

    private static bool OpenCorner(byte[] raw, int i, int x, int y, int z) =>
        Open(raw, i, x, 1) && OpenDiagonal(raw, i + x, y, 2, z, 4)
        || Open(raw, i, y, 2) && OpenDiagonal(raw, i + y, x, 1, z, 4)
        || Open(raw, i, z, 4) && OpenDiagonal(raw, i + z, x, 1, y, 2);

    /// <summary>Snow and water change all the time; only a changed wall, floor or block matters here.</summary>
    private void OnCellChanged(Int3 p)
    {
        if (_views.Count == 0) return;
        var min = World.ChunkOf(new Int3(p.X - 2, p.Y - 2, p.Z - 2));
        var max = World.ChunkOf(new Int3(p.X + 2, p.Y + 2, p.Z + 2));
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
        {
            if (!_views.TryGetValue(new Int3(x, y, z), out var view)) continue;
            int i = p.X - (x << Chunk.Bits) + 2
                + RawSide * (p.Y - (y << Chunk.Bits) + 2 + RawSide * (p.Z - (z << Chunk.Bits) + 2));
            byte now = StructureAt(p);
            if (view.Raw[i] == now) continue;
            view.Raw[i] = now;
            view.StructureChanged = true;
            _seen = -1;
        }
    }

    private void OnReloaded()
    {
        foreach (var view in _views.Values) ReadStructure(view);
        _seen = -1;
    }

    // ---- light and noise ----

    /// <summary>Follows the scene's sun and ambient light, so gas darkens with the day.</summary>
    private void UpdateLook()
    {
        _sun ??= GetTree().Root.FindChildren("*", nameof(DirectionalLight3D), true, false) is { Count: > 0 } found
            ? (DirectionalLight3D)found[0]
            : null;
        var sun = _sun is { Visible: true } ? _sun.LightColor.SrgbToLinear() * _sun.LightEnergy : Colors.Black;
        var env = GetViewport().World3D.Environment;
        // Ambient light that comes from a sky has no single colour to read; a neutral one stands in.
        var ambientColor = Ambient ?? (env is { AmbientLightSource: Godot.Environment.AmbientSource.Color }
            ? env.AmbientLightColor
            : new Color(0.64f, 0.68f, 0.76f));
        var ambient = ambientColor.SrgbToLinear() * (env?.AmbientLightEnergy ?? 0.5f);
        var look = (_sun?.GlobalBasis.Z ?? Vector3.Up, sun, ambient, Thickness, Drift);
        if (look == _look) return;
        _look = look;
        foreach (var view in _views.Values)
        {
            view.Material.SetShaderParameter(PSunDirection, look.Item1);
            view.Material.SetShaderParameter(PSunColor, new Vector3(sun.R, sun.G, sun.B));
            view.Material.SetShaderParameter(PAmbient, new Vector3(ambient.R, ambient.G, ambient.B));
            view.Material.SetShaderParameter(PThickness, Thickness);
            view.Material.SetShaderParameter(PDrift, Drift);
        }
    }

    /// <summary>Tiling value noise: three independent smooth fields and one with finer puffs.</summary>
    private static ImageTexture3D MakeNoise()
    {
        const int size = 32;
        var random = new Random(7);
        var data = new float[4][];
        for (int channel = 0; channel < 4; channel++)
        {
            data[channel] = new float[size * size * size];
            int octaves = channel == 3 ? 3 : 2;
            float weight = 1, total = 0;
            for (int octave = 0, grid = 4; octave < octaves; octave++, grid *= 2, weight *= 0.5f)
            {
                AddOctave(data[channel], size, grid, weight, random);
                total += weight;
            }
            for (int i = 0; i < data[channel].Length; i++) data[channel][i] /= total;
        }

        var images = new Godot.Collections.Array<Image>();
        var bytes = new byte[size * size * 4];
        for (int z = 0; z < size; z++)
        {
            for (int i = 0; i < size * size; i++)
            for (int channel = 0; channel < 4; channel++)
                bytes[i * 4 + channel] = (byte)Math.Clamp(data[channel][z * size * size + i] * 255f, 0, 255);
            images.Add(Image.CreateFromData(size, size, false, Image.Format.Rgba8, bytes));
        }
        var texture = new ImageTexture3D();
        texture.Create(Image.Format.Rgba8, size, size, size, false, images);
        GC.KeepAlive(images); // see Surfaces.AddTriangles
        return texture;
    }

    private static void AddOctave(float[] into, int size, int grid, float weight, Random random)
    {
        var lattice = new float[grid * grid * grid];
        for (int i = 0; i < lattice.Length; i++) lattice[i] = random.NextSingle();
        float At(int x, int y, int z) => lattice[x % grid + grid * (y % grid + grid * (z % grid))];
        static float Smooth(float t) => t * t * (3 - 2 * t);

        for (int z = 0, i = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++, i++)
        {
            float gx = x * grid / (float)size, gy = y * grid / (float)size, gz = z * grid / (float)size;
            int x0 = (int)gx, y0 = (int)gy, z0 = (int)gz;
            float fx = Smooth(gx - x0), fy = Smooth(gy - y0), fz = Smooth(gz - z0);
            float low = Mathf.Lerp(
                Mathf.Lerp(At(x0, y0, z0), At(x0 + 1, y0, z0), fx),
                Mathf.Lerp(At(x0, y0 + 1, z0), At(x0 + 1, y0 + 1, z0), fx), fy);
            float high = Mathf.Lerp(
                Mathf.Lerp(At(x0, y0, z0 + 1), At(x0 + 1, y0, z0 + 1), fx),
                Mathf.Lerp(At(x0, y0 + 1, z0 + 1), At(x0 + 1, y0 + 1, z0 + 1), fx), fy);
            into[i] += weight * Mathf.Lerp(low, high, fz);
        }
    }
}
