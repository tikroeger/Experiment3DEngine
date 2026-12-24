using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>What a <see cref="CellOverlay"/> looks like, as data.</summary>
/// <param name="Color">Colour of cells with value 1. On snow a dark, strong tone shows best.</param>
public sealed record OverlayStyle(Color Color)
{
    /// <summary>Colour of cells with value 0; null for the same colour all over.</summary>
    public Color? LowColor { get; init; }
    /// <summary>Colour of the outline; null for that of cells with value 1.</summary>
    public Color? LineColor { get; init; }
    /// <summary>Strength of the colour inside, 0 to 1, for cells with value 1.</summary>
    public float Fill { get; init; } = 0.30f;
    /// <summary>The same for cells with value 0.</summary>
    public float LowFill { get; init; } = 0.30f;
    /// <summary>Strength of the outline around the whole area, 0 to 1.</summary>
    public float Line { get; init; } = 1f;
    /// <summary>Width of the bright part of the outline, in metres. It never gets thinner than a few pixels.</summary>
    public float LineWidth { get; init; } = 0.07f;
    /// <summary>How far inside the area the outline runs, in metres; enough to clear the foot of a thin wall.</summary>
    public float Inset { get; init; } = 0.20f;
    /// <summary>How clearly single cells show around <see cref="CellOverlay.Focus"/>, 0 to 1.</summary>
    public float CellHint { get; init; } = 0.75f;
    /// <summary>Where overlays meet, a higher one is painted over a lower one; from -5 to 5.</summary>
    public int Layer { get; init; }
    /// <summary>Seconds in which one set of cells turns into the next.</summary>
    public float FadeSeconds { get; init; } = 0.18f;
}

/// <summary>
/// Paints a set of world cells onto the ground there: a fill, and one soft outline around the whole area with rounded
/// corners and no steps along slanting edges. The cells are those a character stands in. What is painted is whatever
/// surface is drawn at their feet, so it follows snow, stairs and slabs, and cells on several storeys may be in one set.
/// Each cell may have a value from 0 to 1, for two tones or a gradient.
///
/// It is unlit and unaffected by fog, with a dark line on either side of the bright one, so that it can be read on snow, on
/// grass and on dark floors. What the cutaway hides is not painted. Setting the same cells again costs next to nothing.
/// </summary>
public partial class CellOverlay : Node3D
{
    private const string PaintShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled, cull_front, depth_test_disabled, depth_draw_never;
        stencil_mode read, compare_not_equal, 77; // GroundMarker.KeepOff

        uniform sampler2D depth : hint_depth_texture, filter_nearest;
        uniform sampler2D normals : hint_normal_roughness_texture, filter_nearest;
        // One texel per cell, the levels one above the other. r: value now, g: value before (0: not in the set),
        // b: height of the ground, a: how uneven it is.
        uniform sampler2D cells : filter_nearest, repeat_disable;
        uniform ivec3 origin;
        uniform ivec3 size;
        uniform float blend;

        uniform vec3 colour : source_color;
        uniform vec3 low_colour : source_color;
        uniform vec3 line_colour : source_color;
        uniform vec3 rim : source_color;
        uniform float fill;
        uniform float low_fill;
        uniform float line_strength;
        uniform float line_width;
        uniform float inset;
        uniform float hint;
        uniform vec4 focus;
        uniform float strength;

        vec4 cell(ivec3 c) {
            c -= origin;
            if (any(lessThan(c, ivec3(0))) || any(greaterThanEqual(c, size))) return vec4(0.0);
            return texelFetch(cells, ivec2(c.x, c.z + c.y * size.z), 0);
        }

        float ground_of(vec4 texel, int level) { return float(level) - 2.0 + texel.b * 5.0; }

        // Is there a painted cell in that column whose ground belongs with a surface at this height? x: now, y: before.
        vec2 inside(vec4 texel, int level, float height) {
            float near = step(abs(height - ground_of(texel, level)), 1.1);
            return near * step(vec2(0.002), texel.rg);
        }

        float line(float d, float half_width, float pixel) {
            return 1.0 - smoothstep(half_width - 0.5 * pixel, half_width + 0.5 * pixel, abs(d));
        }

        void fragment() {
            float z = texture(depth, SCREEN_UV).r;
            vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, z, 1.0);
            vec3 at = (INV_VIEW_MATRIX * vec4(view.xyz / view.w, 1.0)).xyz;
            vec3 normal = mat3(INV_VIEW_MATRIX) * (texture(normals, SCREEN_UV).xyz * 2.0 - 1.0);
            float up = normal.y / max(length(normal), 0.001);
            if (z <= 0.0 || up < 0.2) discard;

            int level = int(floor(at.y + 0.02));
            vec4 own = cell(ivec3(int(floor(at.x)), level, int(floor(at.z))));
            if (own.r + own.g > 0.0) {
                // Close to the ground of this cell, so that low walls, tables and hats stay clean.
                float above = at.y - ground_of(own, level);
                float slack = own.a > 0.5 ? 0.62 : 0.16;
                if (above > slack || above < -slack - 0.12) discard;
            }

            // How much of the surroundings is in the set, by a quadratic spline through the middles of nine cells. Along a
            // straight edge the half runs exactly on the border and the curve can be turned back into metres; corners come
            // out round and steps as slopes, without kinks.
            ivec2 i = ivec2(floor(at.xz));
            vec2 u = at.xz - vec2(i) - 0.5, t = vec2(blend, 1.0 - blend);
            vec3 wx = vec3(0.5 * (0.5 - u.x) * (0.5 - u.x), 0.75 - u.x * u.x, 0.5 * (0.5 + u.x) * (0.5 + u.x));
            vec3 wz = vec3(0.5 * (0.5 - u.y) * (0.5 - u.y), 0.75 - u.y * u.y, 0.5 * (0.5 + u.y) * (0.5 + u.y));
            float share = 0.0, value = 0.0, here = 0.0, beside = 0.0;
            vec2 towards = vec2(0.0);
            for (int dz = -1; dz <= 1; dz++)
            for (int x = -1; x <= 1; x++) {
                vec4 texel = cell(ivec3(i.x + x, level, i.y + dz));
                vec2 there = inside(texel, level, at.y) * t;
                float w = wx[x + 1] * wz[dz + 1], part = there.x + there.y;
                share += w * part;
                value += w * dot(there, texel.rg);
                if (x == 0 && dz == 0) here = part;
                else if (x * dz == 0) { beside += part; towards += part * vec2(float(x), float(dz)); }
            }
            if (share < 0.02) discard;
            float depth_in = 1.0 - sqrt(2.0 * (1.0 - min(share, 1.0))); // metres from the edge
            // A cell on its own is too small for the curve and gets a disc; at the end of a row the disc is drawn out
            // towards the next cell and narrows to what the curve has there, so that nothing is pinched off.
            float along = clamp(dot(u, towards), 0.0, 0.5);
            float disc = here * mix(0.44, 0.34 - 0.1 * along, clamp(beside, 0.0, 1.0)) - length(u - towards * along)
                - 2.0 * clamp(beside - 1.0, 0.0, 1.0);
            float melt = max(0.12 - abs(depth_in - disc), 0.0);
            depth_in = max(depth_in, disc) + melt * melt / 0.48;
            if (depth_in <= 0.0) discard;
            value = clamp((value / share * 255.0 - 1.0) / 254.0, 0.0, 1.0);

            float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
            float core = max(0.5 * line_width, 1.1 * pixel), dark = core + max(0.035, 1.3 * pixel);
            float edge = depth_in - max(inset, dark);
            float bright = line(edge, core, pixel) * line_strength;
            float outer = line(edge, dark, pixel) * line_strength;

            float level_ground = smoothstep(0.45, 0.8, up);
            float body = mix(low_fill, fill, value) * level_ground * smoothstep(-dark - pixel, -dark + pixel, edge);
            // A little stronger towards the edge, which holds the area together.
            body *= 0.85 + 0.45 * exp(-max(edge, 0.0) * 3.0);

            // The borders of single cells, only near the place pointed at.
            vec2 f = abs(fract(at.xz) - 0.5);
            float border = 0.5 - max(f.x, f.y);
            float close = focus.w * exp(-dot(at - focus.xyz, at - focus.xyz) / 5.0);
            float grid = line(border, max(0.012, 0.6 * pixel), pixel) * hint * close * level_ground * step(dark, edge);

            float cover = max(outer * 0.85, max(body, grid * 0.6));
            vec3 tone = mix(low_colour, colour, value);
            vec3 painted = mix(tone, rim, max(outer * (1.0 - bright), grid * 0.45));
            ALPHA = clamp(max(cover, bright), 0.0, 1.0) * strength;
            ALBEDO = mix(painted, line_colour * 1.15, bright);
        }
        """;

    /// <summary>Drawn after gas and weather, and after <see cref="FogView"/>, which would darken it.</summary>
    public const int Priority = 20;

    private static Shader? _code;
    private static readonly StringName PBlend = "blend", PFocus = "focus", PStrength = "strength";

    private readonly ShaderMaterial _paint = new() { Shader = _code ??= new Shader { Code = PaintShader }, RenderPriority = Priority };
    private readonly BoxMesh _volume = new();
    private readonly MeshInstance3D _box = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
    private World _world = null!;
    private WorldView? _view;
    private OverlayStyle _style = new(Colors.White);
    private Dictionary<Int3, byte> _cells = new(), _before = new(), _spare = new();
    private Cutaway _cut = Cutaway.None;
    private byte[] _texels = Array.Empty<byte>();
    private ImageTexture? _texture;
    private Vector2I _textureSize;
    private float _blend = 1;
    private bool _dirty;
    private Vector3? _focus;

    /// <param name="view">Its cutaway is followed; null if nothing is ever cut.</param>
    public static CellOverlay Create(World world, WorldView? view, OverlayStyle style)
    {
        var overlay = new CellOverlay { Name = "CellOverlay", _world = world, _view = view };
        overlay._volume.Material = overlay._paint;
        overlay._box.Mesh = overlay._volume;
        overlay.AddChild(overlay._box);
        // After whoever decides about cells and cutaway in the same frame.
        overlay.ProcessPriority = 20;
        IsoCamera.IgnoreHeight(overlay);
        overlay._paint.SetShaderParameter(PStrength, 1f);
        overlay.Apply(style);
        return overlay;
    }

    /// <summary>May be changed at any time; the cells stay.</summary>
    public OverlayStyle Style
    {
        get => _style;
        set { if (value != _style) Apply(value); }
    }

    /// <summary>Overall strength, 0 to 1, to hold the whole overlay back for a while.</summary>
    public float Strength { set => _paint.SetShaderParameter(PStrength, value); }

    /// <summary>The place pointed at, on the ground: single cells are told apart around it. Null for nowhere.</summary>
    public Vector3? Focus
    {
        get => _focus;
        set
        {
            if (value == _focus) return;
            _focus = value;
            var at = value ?? Vector3.Zero;
            _paint.SetShaderParameter(PFocus, new Vector4(at.X, at.Y, at.Z, value == null ? 0 : 1));
        }
    }

    /// <summary>The cells shown (or about to be, from the next frame on) and their values, 1 to 255.</summary>
    public IReadOnlyDictionary<Int3, byte> Cells => _cells;

    /// <summary>How many times the picture was made anew, for tests and profiling.</summary>
    public int Uploads { get; private set; }

    private void Apply(OverlayStyle style)
    {
        _style = style;
        _paint.SetShaderParameter("colour", style.Color);
        _paint.SetShaderParameter("low_colour", style.LowColor ?? style.Color);
        var line = style.LineColor ?? style.Color;
        _paint.RenderPriority = Priority + style.Layer;
        _paint.SetShaderParameter("line_colour", line);
        _paint.SetShaderParameter("rim", Color.FromHsv(line.H, Mathf.Min(line.S * 1.2f, 1), 0.16f));
        _paint.SetShaderParameter("fill", style.Fill);
        _paint.SetShaderParameter("low_fill", style.LowFill);
        _paint.SetShaderParameter("line_strength", style.Line);
        _paint.SetShaderParameter("line_width", style.LineWidth);
        _paint.SetShaderParameter("inset", style.Inset);
        _paint.SetShaderParameter("hint", style.CellHint);
    }

    /// <summary>Shows these cells, all with value 1, in place of those before.</summary>
    public void Show(IEnumerable<Int3> cells)
    {
        _spare.Clear();
        foreach (var c in cells) _spare[c] = 255;
        Take();
    }

    /// <summary>Shows these cells, each with a value from 0 to 1, in place of those before.</summary>
    public void Show(IEnumerable<KeyValuePair<Int3, float>> cells)
    {
        _spare.Clear();
        foreach (var (c, value) in cells) _spare[c] = (byte)(1 + Math.Clamp((int)(value * 254 + 0.5f), 0, 254));
        Take();
    }

    public void Clear()
    {
        if (_cells.Count > 0) Show(Array.Empty<Int3>());
    }

    /// <summary>
    /// The snow or the steps under the cells changed height: looks at the ground again. The overlay has some tolerance and does
    /// not watch by itself.
    /// </summary>
    public void Refresh() => _dirty = true;

    private void Take()
    {
        if (Same(_spare, _cells)) return;
        // Whatever was on screen, near enough, is what the new set grows out of.
        if (_blend >= 0.5f || _before.Count == 0) (_before, _cells, _spare) = (_cells, _spare, _before);
        else (_cells, _spare) = (_spare, _cells);
        _blend = _style.FadeSeconds > 0 ? 0 : 1;
        _dirty = true;
    }

    private static bool Same(Dictionary<Int3, byte> a, Dictionary<Int3, byte> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var (c, value) in a)
            if (!b.TryGetValue(c, out byte other) || other != value) return false;
        return true;
    }

    public override void _Process(double delta)
    {
        var cut = _view?.Cut ?? Cutaway.None;
        if (cut != _cut)
        {
            _cut = cut;
            _dirty |= _cells.Count + _before.Count > 0;
        }
        if (_blend < 1)
        {
            _blend = _style.FadeSeconds > 0 ? Mathf.Min(1, _blend + (float)delta / _style.FadeSeconds) : 1;
            _paint.SetShaderParameter(PBlend, Mathf.SmoothStep(0, 1, _blend));
            if (_blend >= 1)
            {
                _before.Clear();
                if (_cells.Count == 0) { _box.Visible = false; _dirty = false; }
            }
        }
        if (!_dirty) return;
        _dirty = false;
        _paint.SetShaderParameter(PBlend, Mathf.SmoothStep(0, 1, _blend));
        Build();
    }

    // ---- the picture ----

    private void Build()
    {
        Int3 low = new(int.MaxValue, int.MaxValue, int.MaxValue), high = new(int.MinValue, int.MinValue, int.MinValue);
        Measure(_before);
        Measure(_cells);
        _box.Visible = low.X <= high.X;
        if (!_box.Visible) return;

        // One more all around, so that the area ends inside the picture.
        var origin = new Int3(low.X - 1, low.Y - 1, low.Z - 1);
        int sx = high.X - low.X + 3, sy = high.Y - low.Y + 3, sz = high.Z - low.Z + 3;
        // The texture grows in steps and is used again for smaller sets.
        var needed = new Vector2I(sx, sz * sy);
        if (_texture == null || needed.X > _textureSize.X || needed.Y > _textureSize.Y)
            _textureSize = new Vector2I((Math.Max(needed.X, _textureSize.X) + 7) & ~7, (Math.Max(needed.Y, _textureSize.Y) + 63) & ~63);
        int bytes = _textureSize.X * _textureSize.Y * 4;
        if (_texels.Length != bytes) _texels = new byte[bytes];
        else Array.Clear(_texels);

        Write(_before, 1);
        Write(_cells, 0);

        var image = Image.CreateFromData(_textureSize.X, _textureSize.Y, false, Image.Format.Rgba8, _texels);
        if (_texture == null || (Vector2I)_texture.GetSize() != _textureSize)
        {
            _texture = ImageTexture.CreateFromImage(image);
            _paint.SetShaderParameter("cells", _texture);
        }
        else _texture.Update(image);
        Uploads++;

        _paint.SetShaderParameter("origin", new Vector3I(origin.X, origin.Y, origin.Z));
        _paint.SetShaderParameter("size", new Vector3I(sx, sy, sz));
        _volume.Size = new Vector3(sx - 2, sy - 0.4f, sz - 2);
        _box.Position = new Vector3(low.X + (sx - 2) / 2f, low.Y - 0.9f + (sy - 0.4f) / 2f, low.Z + (sz - 2) / 2f);

        void Measure(Dictionary<Int3, byte> cells)
        {
            foreach (var c in cells.Keys)
            {
                if (_cut.IsHidden(c)) continue;
                low = new(Math.Min(low.X, c.X), Math.Min(low.Y, c.Y), Math.Min(low.Z, c.Z));
                high = new(Math.Max(high.X, c.X), Math.Max(high.Y, c.Y), Math.Max(high.Z, c.Z));
            }
        }

        void Write(Dictionary<Int3, byte> cells, int channel)
        {
            foreach (var (c, value) in cells)
            {
                if (_cut.IsHidden(c)) continue;
                var (ground, rough) = Ground(c);
                // A surface that belongs to a cell may be drawn a little above or below it: the top of a stair, the
                // slope of a drift. So the levels next to it know of the cell too, where they have none of their own.
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dy != 0 && cells.ContainsKey(c with { Y = c.Y + dy })) continue;
                    if (dy > 0 && cells.ContainsKey(c with { Y = c.Y + 2 })) continue;
                    int level = c.Y + dy;
                    int at = ((level - origin.Y) * sz + c.Z - origin.Z) * _textureSize.X + c.X - origin.X << 2;
                    _texels[at + channel] = value;
                    _texels[at + 2] = (byte)Math.Clamp((int)MathF.Round((ground - level + 2) * 51f), 0, 255);
                    _texels[at + 3] = rough ? (byte)255 : (byte)1;
                }
            }
        }
    }

    /// <summary>Height of what is drawn at the feet of somebody in a cell, and whether it slopes or has steps.</summary>
    private (float Height, bool Rough) Ground(Int3 c)
    {
        float feet = Nav.FeetHeight(_world, c);
        var (_, amount) = _world.GetFill(c);
        bool rough = amount > 0 || feet > c.Y || Uneven(c + Int3.Down);
        if (!rough)
            foreach (var side in Sides)
            {
                var n = c + side;
                if (_world.GetFill(n).Amt > 0 || Uneven(n) || Uneven(n + Int3.Down)) { rough = true; break; }
            }
        return (Math.Min(feet + amount / 255f, c.Y + 1f), rough);

        bool Uneven(Int3 p) => _world.GetFill(p).Amt > 0 || (_world.GetSolid(p) != MaterialTable.Air && _world.GetShape(p) == CellShape.Slab);
    }

    private static readonly Int3[] Sides = { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };
}
