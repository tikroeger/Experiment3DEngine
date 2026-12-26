using System;
using Godot;
using Sim;
using Steam;

/// <summary>
/// What lies around a level of the steam game. Nothing of it is in the simulation: it is only there to be looked at, stands outside the map's working ground and
/// throws no shadow on it. A side that the camera looks over is kept low.
/// </summary>
public static partial class SteamScenery
{
    /// <summary>A light air from the right, a little away from the viewer: smoke and steam leave the thing they come from, instead of standing before its wheel and dial.</summary>
    public static readonly Vector2 Wind = new(-1.0f, -0.25f);

    private static readonly Color BrickRed = new(0.30f, 0.135f, 0.090f), BrickBrown = new(0.24f, 0.150f, 0.105f), BrickDark = new(0.19f, 0.100f, 0.080f), Joint = new(0.13f, 0.09f, 0.07f);
    private static readonly Color Slate = new(0.10f, 0.105f, 0.125f), Trim = new(0.42f, 0.35f, 0.27f);

    private static Material Brass => Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.24f);
    private static Material Iron => Stuff.Enamel(SteamProps.Black, 0.4f, 0.4f);
    private static Material Timber => Stuff.Of(Laid.Boards, new(0.27f, 0.165f, 0.095f), new(0.10f, 0.06f, 0.035f), 0.9f);

    /// <summary>
    /// A back street at dusk for the wash-house: a row of houses behind it with a shop and a mill chimney, a street with a coal wagon in front, a drying ground
    /// with sheets on lines at its right. The camera looks from the south, so only the north and the west side are built up high.
    /// </summary>
    /// <param name="west">Left of this nothing of the level is, and so on with the others: the whole street moves with these four.</param>
    public static Node3D Washhouse(float west = 2, float east = 28, float north = 3, float south = 16)
    {
        var root = Street(west, east, north, south, "SOAP & STARCH", Washing());
        // On the right the drying ground: three lines behind each other, a post at each end, baskets.
        for (int i = 0; i < 3; i++) Put(root, Line(6.2f, i), east + 2.6f + i * 2.3f, north + 6.5f + i * 0.5f, 80);
        Put(root, Basket(), east + 1.3f, north + 9.9f, 15);
        Put(root, Basket(), east + 1.9f, north + 10.7f, 60);
        return root;
    }

    /// <summary>Where the goods of the four neighbours of the <see cref="EngineYard"/> lie, over the low wall at its right.</summary>
    public static Vector3[] GoodsBeside(float east = 19, float north = 3) =>
        new Vector3[] { new(east + 2.3f, 1, north + 2.2f), new(east + 2.1f, 1, north + 5.4f), new(east + 2.1f, 1, north + 8.1f), new(east + 2.3f, 1, north + 11.3f) };

    /// <summary>
    /// The same street around an engine yard that sells its power to the trades beside it. On the right, over the low wall, lies what they live by: timber of the joinery, bales of the weavers, reels of paper for
    /// the printers, and a horse of the merry-go-round that waits for new paint.
    /// </summary>
    public static Node3D EngineYard(float west = 2, float east = 19, float north = 3, float south = 16)
    {
        var root = Street(west, east, north, south, "TIMBER & TURNERY", Bales(0.36f, (0, 0, 0.30f, 8), (0.02f, 0, -0.32f, -6), (0, 1, 0, 14)));
        // What they work with. What they make of it grows beside it over the day: see SteamGoods.
        Put(root, SawHorses(), east + 5.0f, north + 1.2f, 12);
        Put(root, Boards(3.0f, 3, 4), east + 6.9f, north + 3.0f, 88);
        Put(root, Reels(), east + 5.0f, north + 7.8f, 20);
        return root;
    }

    private static void Put(Node3D root, Node3D thing, float x, float z, float turn = 0, float y = 1)
    {
        (thing.Position, thing.RotationDegrees) = (new(x, y, z), new(0, turn, 0));
        root.AddChild(thing);
    }

    /// <summary>What both have: the ground, the houses behind and at the left, chimneys, lamps, and the street in front.</summary>
    private static Node3D Street(float west, float east, float north, float south, string shop, Node3D load)
    {
        var root = new Node3D { Name = "Street" };
        void Put(Node3D thing, float x, float z, float turn = 0, float y = 1) => SteamScenery.Put(root, thing, x, z, turn, y);
        // A hair above the map's own floor, which goes on under it; left out where the level is.
        root.AddChild(Ground(new((west + east) / 2, 1.006f, (north + south) / 2), 21, 46, new(west, north, east, south)));
        Put(Kerb(east - west + 0.26f), (west + east) / 2, south);
        foreach (float side in new[] { west, east }) Put(Kerb(south - north), side, (north + south) / 2, 90);
        Put(Kerb(east - west + 0.26f), (west + east) / 2, north, 180);

        // The row behind, across a lane, seen over the walls of the wash-house. What is lit differs from house to house.
        float row = north - 7.5f, x = west - 7;
        var fronts = new (float Wide, int Floors, Color Brick, string? Shop, int Lit)[]
        {
            (5.2f, 2, BrickBrown, null, 0b0010), (4.6f, 2, BrickRed, null, 0b0101), (6.4f, 3, BrickDark, shop, 0b1001), (4.6f, 2, BrickRed, null, 0b0100),
            (5.0f, 3, BrickBrown, null, 0b0011), (7.2f, 2, BrickRed, "THE CROSSHEAD", 0b1111), (4.6f, 2, BrickDark, null, 0b0010), (5.4f, 3, BrickRed, null, 0b1000),
        };
        foreach (var f in fronts)
        {
            Put(House(f.Wide, f.Floors, f.Brick, f.Shop, f.Lit), x + f.Wide / 2, row);
            x += f.Wide;
        }
        // On the left the row goes on along the yard, turned towards it and further away.
        float z = north - 1;
        foreach (var f in new (float Wide, int Floors, Color Brick, int Lit)[] { (5.0f, 2, BrickRed, 0b0100), (4.6f, 2, BrickDark, 0b0010), (5.4f, 2, BrickBrown, 0b0001) })
        {
            Put(House(f.Wide, f.Floors, f.Brick, null, f.Lit), west - 8, z + f.Wide / 2, 90);
            z += f.Wide;
        }
        // The mill whose engine one may run some day.
        Put(SteamProps.Chimney(16), west + 3, row - 11);
        Put(SteamProps.Chimney(9), east - 2, row - 9);

        foreach (float at in new[] { west - 4.5f, (west + east) / 2, east + 3 }) Put(SteamHall.LampPost(energy: 2.0f), at, north - 5.2f);
        Put(SteamHall.LampPost(energy: 2.0f), west - 5.2f, south - 1.5f);

        // In front the street: the wagon that brings the coal, sacks, barrels.
        Put(Wagon(), west + 3.4f, south + 3.6f, 6);
        Put(Sacks(), west + 0.2f, south + 0.6f, 20);
        Put(SteamIron.OilDrum(), west - 1.0f, south - 0.6f);
        Put(SteamIron.OilDrum(), west - 1.5f, south - 1.2f, 70);
        var cart = HandCart();
        cart.AddChild(load);
        Put(cart, east - 8.5f, south + 3.2f, -18);
        return root;
    }

    // ---- the floor ----

    /// <summary>The floor of the yard as years of stoking have left it: ways between fire, coal, ash and engine, dust where things are shovelled.</summary>
    public static FloorWear Worn(SteamGame game)
    {
        var wear = FloorWear.Create(game.World);
        Entity? coal = game.Find("coal"), fire = game.Find("fire"), pan = game.Find("pan"), ashes = game.Find("ashes"), engine = game.Find("engine");
        Int3? At(string marker) => game.World.Markers.TryGet(marker, out var m) ? m.Cell : null;
        void Way(Int3? a, Int3? b, float often) { if (a is { } from && b is { } to) wear.Way(from, to, often); }

        Way(coal?.Cell, At("stoker"), 1);
        Way(At("stoker"), fire?.Cell, 1);
        Way(At("stoker"), pan?.Cell, 0.7f);
        Way(pan?.Cell, ashes?.Cell, 1);
        Way(At("fitter"), engine?.Cell, 0.6f);
        Way(At("fitter"), ashes?.Cell, 0.5f);
        Way(At("foreman"), At("stoker"), 0.4f);
        static (float X, float Z) Middle(Entity e) => (e.Cell.X + e.Size.X / 2f, e.Cell.Z + e.Size.Z / 2f);
        if (coal != null) wear.Coal(coal.Cell, Middle(coal).X, Middle(coal).Z, 2.0f, 1.2f);
        if (coal != null && At("stoker") is { } stands) wear.Coal(stands, stands.X + 0.5f, stands.Z + 0.5f, 1.1f, 0.5f);
        if (ashes != null) wear.Ash(ashes.Cell, Middle(ashes).X, Middle(ashes).Z, 1.45f, 0.8f);
        if (pan != null) wear.Ash(pan.Cell, Middle(pan).X, Middle(pan).Z, 1.25f, 0.6f);
        return wear;
    }

    // ---- the ground ----

    private const string Cobbles = """
        shader_type spatial;
        render_mode specular_schlick_ggx, fog_disabled;
        global uniform vec4 background_top : source_color;
        global uniform vec4 background_bottom : source_color;
        uniform vec2 middle;
        uniform vec4 hole;
        uniform float near = 20.0;
        uniform float far = 46.0;
        varying vec3 at;
        float noise(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
        void vertex() { at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
        void fragment() {
            if (at.x > hole.x && at.z > hole.y && at.x < hole.z && at.z < hole.w) discard;
            // Setts in rows that are a little out of line; the nearest pixel is never sharper than the screen can show.
            vec2 p = at.xz * vec2(3.6, 5.2);
            float row = floor(p.y);
            p.x += 0.5 * mod(row, 2.0) + 0.15 * sin(row * 2.3);
            vec2 cell = floor(p), f = abs(fract(p) - 0.5) * 2.0, soft = fwidth(p) * 1.5;
            float joint = max(smoothstep(0.80 - soft.x, 0.96, f.x), smoothstep(0.74 - soft.y, 0.96, f.y));
            float tone = 0.75 + 0.5 * noise(cell);
            float damp = smoothstep(0.35, 0.75, 0.5 + 0.28 * sin(at.x * 0.43 + 1.3 * sin(at.z * 0.31)) + 0.22 * sin(at.z * 0.57 + at.x * 0.21));
            float fade = 1.0 - smoothstep(near, far, length((at.xz - middle) * vec2(0.85, 1.15)));
            ALBEDO = mix(vec3(0.115, 0.085, 0.070) * tone, vec3(0.030, 0.022, 0.019), joint) * mix(1.0, 0.86, damp) * fade;
            ROUGHNESS = mix(0.85, 0.32, damp * (1.0 - joint));
            SPECULAR = 0.4 * fade;
            EMISSION = mix(background_top.rgb, background_bottom.rgb, smoothstep(0.0, 1.0, SCREEN_UV.y)) * (1.0 - fade);
        }
        """;
    private static Shader? _cobbles;

    /// <summary>A street of setts, damp in places, that fades into the background.</summary>
    private static MeshInstance3D Ground(Vector3 middle, float near, float far, Vector4 hole)
    {
        var paint = new ShaderMaterial { Shader = _cobbles ??= new Shader { Code = Cobbles } };
        paint.SetShaderParameter("middle", new Vector2(middle.X, middle.Z));
        paint.SetShaderParameter("hole", hole);
        paint.SetShaderParameter("near", near);
        paint.SetShaderParameter("far", far);
        return new() { Name = "Ground", Mesh = new PlaneMesh { Size = new(3 * far, 3 * far) }, MaterialOverride = paint, Position = middle, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    // ---- houses ----

    /// <summary>A front of brick in a row of houses, facing +Z, with its lower edge at the origin. <paramref name="lit"/> has a bit for each window with a lamp behind it.</summary>
    private static Node3D House(float wide, int floors, Color brick, string? shop, int lit)
    {
        const float storey = 2.7f, deep = 5;
        float high = floors * storey + 0.4f;
        var b = new ModelBuilder();
        var wall = Stuff.Of(Laid.Brick, brick, Joint, 0.7f);
        var stone = Stuff.Of(Laid.Plaster, Trim, Joint, 0.5f);
        var glass = b.Paint(new(0.03f, 0.04f, 0.055f), 0.12f);
        var glow = b.Paint(new(1f, 0.62f, 0.27f), 0.6f, 0.85f);
        var frame = b.Paint(new(0.30f, 0.25f, 0.19f), 0.7f);
        b.Add(ModelKit.Box(wall, new(wide, high, deep), 0.01f), new(0, high / 2, -deep / 2));
        b.Add(ModelKit.Box(stone, new(wide + 0.06f, 0.34f, 0.10f), 0.01f), new(0, 0.17f, 0.02f));
        b.Add(ModelKit.Box(stone, new(wide + 0.10f, 0.20f, 0.34f), 0.03f), new(0, high - 0.05f, 0.08f));
        for (float x = -wide / 2 + 0.25f; x < wide / 2; x += 0.36f) b.Add(ModelKit.Box(stone, new(0.10f, 0.16f, 0.20f), 0.01f), new(x, high - 0.23f, 0.06f));
        b.Add(ModelKit.Box(Stuff.Of(Laid.Tile, Slate, Slate.Darkened(0.5f), 0.4f), new(wide + 0.1f, 1.9f, deep + 0.3f), 0.01f, taper: 0.55f), new(0, high + 0.98f, -deep / 2));
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(wall, new(0.62f, 2.1f, 0.9f), 0.01f), new(s * (wide / 2 - 0.42f), high + 1.3f, -deep / 2));
            for (int i = -1; i <= 1; i += 2) b.Add(ModelKit.Turned(b.Paint(new(0.32f, 0.15f, 0.09f), 0.9f), 12, 30, (0.12f, 0), (0.09f, 0.4f), (0.11f, 0.42f), (0.11f, 0.5f)), new(s * (wide / 2 - 0.42f), high + 2.35f, -deep / 2 + i * 0.22f));
        }

        void Window(float x, float y, float w, float h, bool light)
        {
            b.Add(ModelKit.Box(frame, new(w + 0.12f, h + 0.12f, 0.06f), 0.01f), new(x, y, 0.01f));
            b.Add(ModelKit.Box(light ? glow : glass, new(w, h, 0.03f), 0.004f), new(x, y, 0.035f));
            b.Add(ModelKit.Box(frame, new(0.035f, h, 0.03f), 0.004f), new(x, y, 0.05f));
            b.Add(ModelKit.Box(frame, new(w, 0.05f, 0.04f), 0.004f), new(x, y, 0.05f));
            b.Add(ModelKit.Box(stone, new(w + 0.30f, 0.11f, 0.20f), 0.015f), new(x, y - h / 2 - 0.10f, 0.07f));
            b.Add(ModelKit.Box(stone, new(w + 0.26f, 0.20f, 0.10f), 0.01f, taper: 0.94f), new(x, y + h / 2 + 0.15f, 0.03f));
        }

        void Door(float x)
        {
            b.Add(ModelKit.Box(stone, new(1.14f, 2.30f, 0.10f), 0.01f), new(x, 1.15f, 0.02f));
            b.Add(ModelKit.Box(Stuff.Enamel(shop == null ? SteamProps.Bottle : SteamProps.Oxblood, 0.4f), new(0.86f, 1.75f, 0.08f), 0.01f), new(x, 0.99f, 0.05f));
            b.Add(ModelKit.Box((lit & 1) != 0 ? glow : glass, new(0.80f, 0.26f, 0.06f), 0.006f), new(x, 2.05f, 0.05f));
            b.Add(SoftMesh.Ball(Brass, 0.035f, 0.035f, 0.035f, 10), new(x + 0.32f, 1.0f, 0.11f));
            b.Add(ModelKit.Box(stone, new(1.2f, 0.14f, 0.5f), 0.02f), new(x, 0.07f, 0.24f));
        }

        int across = Mathf.Max(2, Mathf.RoundToInt(wide / 2.2f)), n = 0;
        float step = wide / across;
        for (int floor = 1; floor < floors; floor++)
            for (int i = 0; i < across; i++, n++) Window(-wide / 2 + step * (i + 0.5f), storey * floor + 1.45f, 0.92f, 1.40f, (lit >> (n + 1) & 1) != 0);
        if (shop == null)
        {
            Door(-wide / 2 + step * 0.5f);
            for (int i = 1; i < across; i++) Window(-wide / 2 + step * (i + 0.5f), 1.45f, 0.98f, 1.45f, (lit >> i & 1) != 0);
            return Lived(b.Build("House"));
        }

        // Behind the windows people get up and come home each at their own hour.
        Node3D Lived(MeshInstance3D front, OmniLight3D? light = null)
        {
            float own = Mathf.PosMod(wide * 3.7f + lit * 0.61f + floors * 0.37f, 1);
            var lamp = Lamplight.Of(light, glow);
            // At six in the morning only the street lamps burn, but for a window here and there: by that one knows dawn from dusk.
            (lamp.Lit, lamp.Out) = shop != null ? (17.9f, 3) : (18.0f + 1.6f * own, own is > 0.55f and < 0.75f ? 6.6f : 3);
            lamp.Unlit = glass.AlbedoColor;
            front.AddChild(lamp);
            return front;
        }
        // A shop: a door at the side, one wide window with light in it, the name in brass over all.
        Door(-wide / 2 + 0.95f);
        float show = wide - 2.4f, middle = wide / 2 - 0.45f - show / 2;
        var board = Stuff.Enamel(SteamProps.Bottle, 0.35f, 0.4f);
        b.Add(ModelKit.Box(board, new(show + 0.24f, 1.95f, 0.12f), 0.02f), new(middle, 1.28f, 0.03f));
        b.Add(ModelKit.Box(glow, new(show, 1.42f, 0.03f), 0.004f), new(middle, 1.42f, 0.09f));
        for (int i = 1; i < 4; i++) b.Add(ModelKit.Box(board, new(0.05f, 1.42f, 0.05f), 0.004f), new(middle - show / 2 + show * i / 4, 1.42f, 0.10f));
        b.Add(ModelKit.Box(board, new(show, 0.05f, 0.05f), 0.004f), new(middle, 1.80f, 0.10f));
        for (int i = 0; i < 9; i++) b.Add(ModelKit.Disc(Iron, 0.07f + 0.03f * (i % 3), 0.20f + 0.10f * (i % 2), 0.01f, 12), new(middle - show / 2 + show * (i + 0.5f) / 9, 0.84f + 0.05f * (i % 2), 0.10f)); // what is for sale, against the light
        b.Add(ModelKit.Box(board, new(wide - 0.3f, 0.48f, 0.16f), 0.03f), new(0, 2.56f, 0.06f));
        foreach (float y in new[] { 2.34f, 2.78f }) b.Add(ModelKit.Box(Brass, new(wide - 0.3f, 0.03f, 0.18f), 0.006f), new(0, y, 0.06f));
        b.Add(ModelKit.Text(b.Paint(new(0.95f, 0.74f, 0.36f), 0.5f, 0.35f), shop, 0.27f), new(0, 2.56f, 0.16f)); // paler than brass, which would only mirror the dark street
        var house = b.Build("Shop");
        return Lived(house, new OmniLight3D { Position = new(middle, 1.7f, 1.3f), LightColor = new(1f, 0.64f, 0.32f), LightEnergy = 1.5f, OmniRange = 5.5f, LightSpecular = 0.4f });
    }

    // ---- what stands about ----

    private static Node3D Kerb(float length)
    {
        var b = new ModelBuilder();
        var stone = Stuff.Of(Laid.Plaster, new(0.24f, 0.20f, 0.165f), Joint, 0.5f);
        for (float x = -length / 2; x < length / 2; x += 1.2f) b.Add(ModelKit.Box(stone, new(1.17f, 0.16f, 0.26f), 0.03f), new(x + 0.6f, 0.04f, 0));
        foreach (float x in new[] { -length * 0.21f, length * 0.27f }) // where the rain goes
        {
            b.Add(ModelKit.Box(Iron, new(0.62f, 0.03f, 0.40f), 0.01f), new(x, 0.0f, 0.36f));
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Box(b.Paint(new(0.004f, 0.004f, 0.004f), 1), new(0.045f, 0.01f, 0.32f), 0.002f), new(x - 0.25f + 0.1f * i, 0.016f, 0.36f));
        }
        return b.Build("Kerb");
    }

    /// <summary>A wheel of wood with an iron tyre, its axle along X.</summary>
    private static void Wheel(ModelBuilder b, Vector3 at, float radius)
    {
        b.Add(ModelKit.Ring(Iron, radius, 0.055f), at, new(0, 0, 90));
        b.Add(ModelKit.Ring(Timber, radius - 0.06f, 0.08f), at, new(0, 0, 90));
        b.Rod(Timber, at - Vector3.Right * 0.10f, at + Vector3.Right * 0.10f, 0.085f, 14);
        b.Rod(Brass, at - Vector3.Right * 0.13f, at + Vector3.Right * 0.13f, 0.045f, 12);
        for (int i = 0; i < 10; i++) b.Rod(Timber, at, at + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 10) * (radius - 0.05f), 0.022f, 6);
    }

    /// <summary>The wagon that brings the coal, half unloaded, its shafts on the ground. Along X, 3.4 m long.</summary>
    private static Node3D Wagon()
    {
        var b = new ModelBuilder();
        var paint = Stuff.Enamel(SteamProps.Oxblood, 0.5f, 0.6f);
        b.Add(ModelKit.Box(Timber, new(2.7f, 0.10f, 1.30f), 0.015f), new(0, 0.86f, 0));
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(paint, new(2.7f, 0.44f, 0.05f), 0.01f), new(0, 1.12f, s * 0.64f));
            b.Add(ModelKit.Box(paint, new(0.05f, 0.44f, 1.30f), 0.01f), new(s * 1.33f, 1.12f, 0));
            for (int i = -2; i <= 2; i++) b.Add(ModelKit.Box(Iron, new(0.05f, 0.50f, 0.07f), 0.006f), new(i * 0.62f, 1.12f, s * 0.65f));
        }
        b.Add(ModelKit.Text(b.Paint(new(0.70f, 0.55f, 0.28f), 0.5f), "BLACK & SONS  COAL", 0.17f), new(0, 1.13f, 0.672f));
        for (int i = 0; i < 90; i++)
        {
            // Coal heaped towards the back end.
            float u = Mathf.PosMod(i * 0.618f, 1), v = Mathf.PosMod(i * 0.381f + 0.17f, 1), size = 0.10f + 0.09f * Mathf.PosMod(i * 0.27f, 1);
            float px = -1.2f + 2.3f * u, top = 0.95f + 0.42f * Mathf.Max(0, 1 - Mathf.Abs(px + 0.45f) / 1.3f) * (1 - Mathf.Abs(v - 0.5f));
            b.Add(ModelKit.Box(Stuff.Enamel(new(0.035f, 0.033f, 0.036f), 0.35f, 0.6f), new Vector3(1, 0.8f, 0.9f) * size, size * 0.18f), new(px, top, (v - 0.5f) * 1.15f), new(i * 47, i * 71, i * 23));
        }
        // Wheels stand at its sides, axles across.
        var wheels = new ModelBuilder();
        foreach (float px in new[] { -0.85f, 0.85f }) foreach (int s in new[] { -1, 1 }) Wheel(wheels, new(s * 0.80f, px < 0 ? 0.56f : 0.44f, px), px < 0 ? 0.54f : 0.42f);
        foreach (float px in new[] { -0.85f, 0.85f }) b.Rod(Iron, new(px, px < 0 ? 0.56f : 0.44f, -0.8f), new(px, px < 0 ? 0.56f : 0.44f, 0.8f), 0.035f, 8);
        foreach (int s in new[] { -1, 1 }) b.Rod(Timber, new(1.2f, 0.62f, s * 0.38f), new(3.3f, 0.07f, s * 0.42f), 0.045f, 10);
        var root = new Node3D { Name = "Wagon" };
        root.AddChild(b.Build("Body"));
        var turned = wheels.Build("Wheels");
        turned.RotationDegrees = new(0, 90, 0);
        root.AddChild(turned);
        return root;
    }

    private static Node3D HandCart()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(Timber, new(0.85f, 0.07f, 1.5f), 0.01f), new(0, 0.60f, 0), new(-9, 0, 0));
        foreach (int s in new[] { -1, 1 })
        {
            Wheel(b, new(s * 0.52f, 0.40f, 0.05f), 0.38f);
            b.Rod(Timber, new(s * 0.36f, 0.70f, 0.7f), new(s * 0.36f, 0.42f, -1.35f), 0.032f, 8);
        }
        b.Rod(Timber, new(-0.36f, 0.42f, -1.33f), new(0.36f, 0.42f, -1.33f), 0.028f, 8);
        return b.Build("HandCart");
    }

    private static Node3D Washing()
    {
        var b = new ModelBuilder();
        var linen = Stuff.Of(Laid.Plaster, new(0.72f, 0.67f, 0.57f), new(0.45f, 0.42f, 0.36f), 0.2f);
        b.Add(SoftMesh.Ball(linen, 0.32f, 0.24f, 0.34f, 18), new(-0.06f, 0.86f, 0.32f));
        b.Add(SoftMesh.Ball(linen, 0.30f, 0.21f, 0.30f, 18), new(0.10f, 0.80f, -0.26f));
        b.Add(SoftMesh.Ball(linen, 0.24f, 0.18f, 0.24f, 18), new(0.02f, 1.10f, 0.08f));
        return b.Build("Washing");
    }

    /// <summary>Sawn boards along X, dried in the air: layer on layer with laths between them, on bearers, the ends not quite in line.</summary>
    /// <param name="bearers">Lies on the ground on thick ones; without, on laths on top of another layer.</param>
    private static Node3D Boards(float length, int layers, int across, bool bearers = true)
    {
        var b = new ModelBuilder();
        var tones = new[] { new Color(0.37f, 0.285f, 0.195f), new Color(0.31f, 0.235f, 0.16f), new Color(0.42f, 0.335f, 0.235f) };
        const float wide = 0.24f, thick = 0.075f, gap = 0.055f;
        float deep = across * (wide + 0.03f);
        foreach (float x in new[] { -0.36f, 0, 0.36f }) b.Add(ModelKit.Box(Timber, bearers ? new(0.14f, 0.16f, deep + 0.1f) : new(0.06f, gap, deep), 0.004f), new(x * length, bearers ? 0.08f : 0.16f - gap / 2, 0));
        for (int layer = 0; layer < layers; layer++)
        {
            float y = 0.16f + layer * (thick + gap);
            for (int i = 0; i < across; i++)
            {
                int n = layer * across + i;
                if (layers > 1 && layer == layers - 1 && i % 3 == 2) continue; // some have been fetched
                float off = 0.16f * (Mathf.PosMod(n * 0.618f, 1) - 0.5f);
                b.Add(ModelKit.Box(b.Paint(tones[(n * 7 + n / 3) % 3], 0.9f), new(length + off, thick, wide), 0.006f), new(off / 2, y + thick / 2, (i + 0.5f) * (wide + 0.03f) - deep / 2));
            }
            if (layer < layers - 1) foreach (float x in new[] { -0.36f, 0, 0.36f }) b.Add(ModelKit.Box(Timber, new(0.06f, gap, deep), 0.004f), new(x * length, y + thick + gap / 2, 0));
        }
        return b.Build("Boards");
    }

    /// <summary>Two trestles with a trunk half sawn through, the saw still in it, and dust below.</summary>
    private static Node3D SawHorses()
    {
        var b = new ModelBuilder();
        foreach (float x in new[] { -0.55f, 0.55f })
            foreach (int s in new[] { -1, 1 }) b.Rod(Timber, new(x, 0, s * 0.36f), new(x, 0.92f, s * -0.20f), 0.042f, 8);
        b.Rod(Timber, new(-0.55f, 0.50f, 0), new(0.55f, 0.50f, 0), 0.034f, 8);
        var bark = Stuff.Of(Laid.Plaster, new(0.17f, 0.115f, 0.075f), new(0.07f, 0.045f, 0.03f), 1);
        b.Rod(bark, new(-1.15f, 0.80f, 0), new(1.15f, 0.80f, 0), 0.15f, 18);
        var cut = b.Paint(new(0.62f, 0.44f, 0.25f), 0.9f);
        foreach (int s in new[] { -1, 1 }) b.Rod(cut, new(s * 1.146f, 0.80f, 0), new(s * 1.156f, 0.80f, 0), 0.128f, 18);
        b.Add(ModelKit.Box(Stuff.Metal(new(0.55f, 0.55f, 0.56f), 0.35f, 0.4f), new(0.012f, 0.16f, 1.05f), 0.002f), new(0.12f, 0.90f, 0));
        foreach (int s in new[] { -1, 1 }) b.Rod(Timber, new(0.12f, 0.88f, s * 0.54f), new(0.12f, 1.16f, s * 0.56f), 0.022f, 8);
        b.Add(ModelKit.Turned(b.Paint(new(0.30f, 0.215f, 0.13f), 1), 16, 60, (0.34f, 0), (0.18f, 0.035f), (0, 0.075f)), new(0.12f, 0, 0.05f));
        return b.Build("SawHorses");
    }

    /// <summary>Bales of cloth, sewn into jute and corded, <paramref name="high"/> metres high. Each has its place, the layer it lies in and how it is turned.</summary>
    private static Node3D Bales(float high, params (float X, int Layer, float Z, float Turn)[] bales) => Bales(high, false, bales);

    /// <param name="marked">With the square of the weaving shed, for those that are theirs.</param>
    private static Node3D Bales(float high, bool marked, params (float X, int Layer, float Z, float Turn)[] bales)
    {
        var b = new ModelBuilder();
        bool small = high < 0.5f; // those on the cart lie on its bed
        var jute = Stuff.Of(Laid.Plaster, new(0.40f, 0.31f, 0.195f), new(0.20f, 0.15f, 0.09f), 0.6f);
        var cord = b.Paint(new(0.15f, 0.095f, 0.055f), 0.9f);
        var blue = b.Paint(SteamProps.MarkTone(2).Darkened(0.25f), 0.8f);
        Vector3 size = new(high * 1.65f, high, high * 1.35f);
        if (small) size = new(0.72f, high, 0.52f);
        foreach (var (x, layer, z, turn) in bales)
        {
            var place = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(turn)), new(x, (small ? 0.66f : 0) + high * (layer + 0.5f), z));
            b.Place(ModelKit.Box(jute, size, high * 0.16f), place);
            foreach (float at in new[] { -0.27f, 0.27f }) b.Place(ModelKit.Box(cord, new(0.028f, size.Y + 0.012f, size.Z + 0.012f), 0.012f), place.TranslatedLocal(new(at * size.X, 0, 0)));
            b.Place(ModelKit.Box(cord, new(size.X + 0.012f, size.Y + 0.012f, 0.028f), 0.012f), place);
            // The square of the weaving shed, as on its outlet.
            if (marked) foreach (int s in new[] { -1, 1 }) b.Place(ModelKit.Box(blue, new(high * 0.26f, high * 0.26f, 0.008f), 0.002f), place.TranslatedLocal(new(0, 0, s * (size.Z / 2 + 0.008f))));
        }
        return b.Build("Bales");
    }

    /// <summary>Reels of paper for a printing press: two stand, one lies against them, in brown wrapping that has come off one.</summary>
    private static Node3D Reels()
    {
        var b = new ModelBuilder();
        var paper = b.Paint(new(0.74f, 0.69f, 0.58f), 0.9f);
        var wrapped = Stuff.Of(Laid.Plaster, new(0.36f, 0.25f, 0.145f), new(0.22f, 0.15f, 0.09f), 0.3f);
        var core = b.Paint(new(0.05f, 0.035f, 0.025f), 1);
        var yellow = b.Paint(SteamProps.MarkTone(3).Darkened(0.2f), 0.8f);
        void Reel(Transform3D place, bool open)
        {
            const float radius = 0.42f, tall = 0.95f;
            b.Place(ModelKit.Disc(open ? paper : wrapped, radius, tall, 0.02f, 36), place);
            foreach (int s in new[] { -1, 1 })
            {
                b.Place(ModelKit.Disc(paper, radius * 0.93f, 0.012f, 0.002f, 36), place.TranslatedLocal(new(0, s * tall / 2, 0)));
                b.Place(ModelKit.Disc(core, 0.055f, 0.02f, 0.002f, 16), place.TranslatedLocal(new(0, s * (tall / 2 + 0.002f), 0)));
            }
            if (!open) foreach (float y in new[] { -0.28f, 0.28f }) b.Place(ModelKit.Disc(yellow, radius + 0.004f, 0.045f, 0.002f, 36), place.TranslatedLocal(new(0, y, 0)));
        }
        Reel(new(Basis.Identity, new(0, 0.475f, 0)), false);
        Reel(new(Basis.Identity, new(0.92f, 0.475f, -0.18f)), true);
        Reel(new(new Basis(Vector3.Up, 0.3f) * new Basis(Vector3.Back, Mathf.Pi / 2), new(0.35f, 0.42f, 0.95f)), false);
        return b.Build("Reels");
    }

    /// <summary>A horse of a merry-go-round on its brass pole, in a stand of planks. It looks along +X.</summary>
    private static Node3D RoundaboutHorse(bool stand = true)
    {
        var b = new ModelBuilder();
        var coat = b.Paint(new(0.78f, 0.72f, 0.61f), 0.35f);
        var mane = b.Paint(new(0.50f, 0.33f, 0.14f), 0.5f);
        var red = Stuff.Enamel(SteamProps.Oxblood, 0.35f);
        var green = b.Paint(SteamProps.MarkTone(4).Darkened(0.2f), 0.5f);
        if (stand) HorseStand(b);
        // Body, breast and rump; the neck rises to the head.
        b.Add(SoftMesh.Ball(coat, 0.50f, 0.25f, 0.21f, 24), new(0, 1.22f, 0));
        b.Add(SoftMesh.Ball(coat, 0.25f, 0.27f, 0.21f, 20), new(0.32f, 1.26f, 0));
        b.Add(SoftMesh.Ball(coat, 0.27f, 0.27f, 0.22f, 20), new(-0.32f, 1.26f, 0));
        PropKit.Curve(b, coat, 0.125f, new(0.42f, 1.34f, 0), new(0.55f, 1.52f, 0), new(0.60f, 1.72f, 0), new(0.68f, 1.84f, 0));
        PropKit.Curve(b, coat, 0.085f, new(0.68f, 1.84f, 0), new(0.80f, 1.78f, 0), new(0.92f, 1.66f, 0));
        PropKit.Curve(b, mane, 0.055f, new(0.62f, 1.97f, 0), new(0.51f, 1.84f, 0), new(0.44f, 1.66f, 0), new(0.34f, 1.50f, 0));
        PropKit.Curve(b, mane, 0.050f, new(-0.55f, 1.34f, 0), new(-0.70f, 1.32f, 0), new(-0.78f, 1.12f, 0), new(-0.74f, 0.88f, 0));
        foreach (int s in new[] { -1, 1 })
        {
            b.Rod(coat, new(0.66f, 1.92f, s * 0.05f), new(0.64f, 2.03f, s * 0.07f), 0.022f, 8);
            b.Add(SoftMesh.Ball(b.Paint(SteamProps.Black, 0.2f), 0.016f, 0.016f, 0.012f, 8), new(0.76f, 1.85f, s * 0.078f));
            // At full gallop: the forelegs drawn up, the hind legs stretched out.
            float lift = s > 0 ? 0.10f : 0;
            PropKit.Curve(b, coat, 0.052f, new(0.40f, 1.10f, s * 0.12f), new(0.66f, 1.00f + lift, s * 0.13f), new(0.58f, 0.74f + lift, s * 0.13f));
            PropKit.Curve(b, coat, 0.055f, new(-0.42f, 1.10f, s * 0.12f), new(-0.56f, 0.86f, s * 0.13f), new(-0.80f, 0.68f - lift, s * 0.13f));
            b.Add(SoftMesh.Ball(mane, 0.06f, 0.05f, 0.05f, 10), new(0.57f, 0.70f + lift, s * 0.13f));
            b.Add(SoftMesh.Ball(mane, 0.06f, 0.05f, 0.05f, 10), new(-0.83f, 0.65f - lift, s * 0.13f));
        }
        // Saddle, its cloth, and the breast strap.
        b.Add(ModelKit.Box(green, new(0.46f, 0.30f, 0.475f), 0.10f), new(-0.02f, 1.33f, 0));
        b.Add(ModelKit.Box(red, new(0.34f, 0.12f, 0.34f), 0.05f), new(-0.02f, 1.49f, 0));
        b.Add(ModelKit.Box(red, new(0.08f, 0.14f, 0.32f), 0.03f), new(-0.17f, 1.56f, 0));
        return b.Build("RoundaboutHorse");
    }

    private static Node3D Sacks()
    {
        var b = new ModelBuilder();
        var jute = Stuff.Of(Laid.Plaster, new(0.29f, 0.215f, 0.135f), new(0.14f, 0.10f, 0.06f), 0.8f);
        foreach (var (px, pz, tall) in new[] { (0f, 0f, 0.46f), (0.52f, 0.10f, 0.42f), (-0.36f, 0.42f, 0.40f), (0.20f, 0.52f, 0.36f) })
        {
            b.Add(SoftMesh.Ball(jute, 0.27f, tall, 0.24f, 18), new(px, tall * 0.72f, pz));
            b.Add(ModelKit.Turned(jute, 12, 30, (0.07f, 0), (0.05f, 0.06f), (0.12f, 0.16f), (0, 0.13f)), new(px, tall * 1.62f, pz));
        }
        return b.Build("Sacks");
    }

    private static Node3D Basket()
    {
        var b = new ModelBuilder();
        var wicker = Stuff.Of(Laid.Boards, new(0.40f, 0.27f, 0.14f), new(0.18f, 0.11f, 0.05f), 0.8f);
        b.Add(ModelKit.Turned(wicker, 24, 30, (0.26f, 0), (0.36f, 0.34f), (0.39f, 0.36f), (0.36f, 0.38f), (0.32f, 0.34f), (0.30f, 0.26f)), default);
        b.Add(SoftMesh.Ball(Stuff.Of(Laid.Plaster, new(0.78f, 0.74f, 0.64f), new(0.5f, 0.47f, 0.4f), 0.2f), 0.30f, 0.16f, 0.28f, 18), new(0, 0.32f, 0));
        return b.Build("Basket");
    }

    // ---- washing on the line ----

    private const string Cloth = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_lambert_wrap;
        uniform vec3 tone : source_color;
        uniform vec3 stripe : source_color;
        uniform float phase;
        varying float down;
        float swing(vec2 uv, float t) { return uv.y * (0.10 * sin(t * 1.3 + phase + uv.x * 3.0) + 0.05 * sin(t * 2.9 + phase * 2.0 + uv.x * 7.0)) + 0.025 * uv.y * sin(uv.x * 19.0 + phase); }
        void vertex() {
            down = UV.y;
            VERTEX.z += swing(UV, TIME);
            float e = 0.02;
            vec2 slope = vec2(swing(UV + vec2(e, 0.0), TIME) - swing(UV - vec2(e, 0.0), TIME), swing(UV + vec2(0.0, e), TIME) - swing(UV - vec2(0.0, e), TIME)) / (2.0 * e);
            NORMAL = normalize(vec3(-slope.x * 0.6, slope.y * 0.6, 1.0));
        }
        void fragment() {
            float band = step(abs(down - 0.86), 0.018) + step(abs(down - 0.92), 0.010);
            ALBEDO = mix(tone, stripe, clamp(band, 0.0, 1.0));
            ROUGHNESS = 0.95;
            SPECULAR = 0.1;
        }
        """;
    private static Shader? _cloth;

    /// <summary>A line along X between two posts with sheets and shirts that stir in the wind.</summary>
    private static Node3D Line(float length, int number)
    {
        const float high = 2.05f;
        var root = new Node3D { Name = "Line" };
        var b = new ModelBuilder();
        foreach (int s in new[] { -1, 1 })
        {
            b.Rod(Timber, new(s * length / 2, 0, 0), new(s * length / 2, high + 0.14f, 0), 0.05f, 10);
            b.Add(ModelKit.Box(Timber, new(0.07f, 0.07f, 0.62f), 0.01f), new(s * length / 2, high + 0.04f, 0));
            b.Rod(Timber, new(s * (length / 2 + 0.62f), 0, 0), new(s * length / 2, high * 0.72f, 0), 0.028f, 8);
        }
        var cord = b.Paint(new(0.45f, 0.38f, 0.27f), 0.9f);
        for (int i = 0; i < 8; i++)
        {
            float Sag(float t) => high - 0.13f * (1 - (2 * t - 1) * (2 * t - 1));
            b.Rod(cord, new(length * (i / 8f - 0.5f), Sag(i / 8f), 0), new(length * ((i + 1) / 8f - 0.5f), Sag((i + 1) / 8f), 0), 0.010f, 5);
        }
        root.AddChild(b.Build("Posts"));
        float at = -length / 2 + 0.35f;
        for (int i = 0; at < length / 2 - 0.9f; i++)
        {
            float wide = 0.9f + 0.55f * Mathf.PosMod((i + number) * 0.618f, 1), tall = 1.15f + 0.35f * Mathf.PosMod((i * 3 + number) * 0.381f, 1);
            if (at + wide > length / 2 - 0.2f) break;
            var paint = new ShaderMaterial { Shader = _cloth ??= new Shader { Code = Cloth } };
            paint.SetShaderParameter("tone", (i + number) % 4 == 3 ? new Color(0.36f, 0.45f, 0.52f) : new Color(0.80f, 0.76f, 0.67f));
            paint.SetShaderParameter("stripe", (i + number) % 2 == 0 ? new Color(0.45f, 0.10f, 0.07f) : new Color(0.16f, 0.26f, 0.36f));
            paint.SetShaderParameter("phase", i * 1.7f + number * 2.3f);
            root.AddChild(new MeshInstance3D
            {
                Name = $"Sheet{i}", Mesh = new PlaneMesh { Size = new(wide, tall), SubdivideWidth = 12, SubdivideDepth = 8, Orientation = PlaneMesh.OrientationEnum.Z, Material = paint },
                Position = new(at + wide / 2, high - 0.10f - tall / 2, 0),
            });
            at += wide + 0.16f;
        }
        return root;
    }
}
