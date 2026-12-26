using System;
using System.Collections.Generic;
using Godot;
using static SteamModel;

/// <summary>The small and the old: what stands in a yard about 1870, and the way of the smoke to the chimney.</summary>
public static partial class SteamProps
{
    private static Material Rust => Stuff.Enamel(new(0.115f, 0.085f, 0.075f), 0.62f, 0.9f);
    private static Material Soot => Stuff.Enamel(new(0.030f, 0.028f, 0.028f), 0.8f, 0.4f);

    private static void FireLight(SteamModel model, Vector3 at, float reach, float strong = 1) =>
        model.With(new OmniLight3D { Name = "FireLight", Position = at, OmniRange = reach, OmniAttenuation = 1.3f, LightSpecular = 0.5f }, (n, s, t) =>
        {
            var light = (OmniLight3D)n;
            light.LightColor = HeatColour(Mathf.Max(s.Heat, 0.35f));
            // Strong after dark. By day it would burn out dial and brick, which have the sun already.
            light.LightEnergy = Mathf.Lerp(strong, Mathf.Min(strong, 1.2f), Daylight.Bright) * (1.2f + 1.8f * s.Door) * s.Fire * Flicker(t);
            light.Visible = s.Fire > 0.02f;
        });

    /// <summary>A fire hole with its bars, its door and what glows behind them, facing +Z around a place on the front.</summary>
    private static void Hearth(SteamModel model, Vector3 at, float tube, float reach = 3.2f, float strong = 1)
    {
        float pit = -tube * 0.95f;
        model.With(Part("Hearth", b =>
        {
            b.Add(ModelKit.Box(Iron, new(tube * 1.62f, tube * 1.12f, 0.05f), 0.02f), at);
            b.Add(ModelKit.Box(Iron, new(tube * 1.50f, tube * 0.52f, 0.05f), 0.02f), at + new Vector3(0, pit, 0));
            b.Add(ModelKit.Box(Steel, new(tube * 1.6f, 0.03f, 0.14f), 0.01f), at + new Vector3(0, -tube * 0.60f, 0.06f));
            for (int k = 0; k < 7; k++) b.Add(ModelKit.Box(Iron, new(0.018f, tube * 0.36f, 0.025f), 0.004f), at + new Vector3((k - 3) * tube * 0.185f, pit, 0.045f));
        }));
        model.With(Ember(m => ModelKit.Box(m, new(tube * 1.24f, tube * 0.76f, 0.02f), 0.02f), at + new Vector3(0, 0, 0.022f), tube * 0.76f), (n, s, t) => (n.Visible, _) = (s.Door > 0.01f, Lit(n, s, t)));
        model.With(Ember(m => ModelKit.Box(m, new(tube * 1.26f, tube * 0.32f, 0.02f), 0.02f), at + new Vector3(0, pit, 0.022f), tube * 0.8f), (n, s, t) => Lit(n, s, t + 2));
        var door = FireDoor(tube);
        door.Position = at + new Vector3(-tube * 0.68f, 0, 0.03f);
        model.With(door, (n, s, _) => n.Rotation = new(0, -1.9f * Mathf.SmoothStep(0, 1, s.Door), 0));
        FireLight(model, at + new Vector3(0, -0.05f, 0.7f), reach, strong);
        model.FireMouth(at + new Vector3(0, tube * 0.3f, 0.03f), tube);
        bool Lit(Node3D n, SteamSigns s, float t)
        {
            Burn(n, s.Heat, t, 3.2f + 0.45f * (strong - 1));
            return true;
        }
    }

    // ---- boilers ----

    /// <summary>
    /// A small standing boiler on one cell, two cells high: riveted plates, a fire hole at its foot, a glass, a dial and a lever valve. Its smoke goes
    /// out at the top, where an iron stack fits on. <paramref name="stack"/> metres of stack may stand on it already.
    /// </summary>
    public static SteamModel UprightBoiler(float stack = 0)
    {
        var model = new SteamModel { Name = "UprightBoiler" };
        const float radius = 0.44f, top = 1.80f;
        model.With(Part("Body", b =>
        {
            Turned(b, Iron, default, default, 40, (0.48f, 0), (0.48f, 0.10f), (radius, 0.13f), (radius, top - 0.12f), (radius - 0.05f, top - 0.03f), (0.20f, top + 0.03f), (0, top + 0.03f));
            foreach (float y in new[] { 0.66f, 1.20f, 1.64f })
            {
                b.Add(Hoop(Rust, radius + 0.014f, radius - 0.02f, 0.07f, 40), new(0, y, 0));
                foreach (int s in new[] { -1, 1 }) Studs(b, Steel, new(0, y + s * 0.018f, 0), Vector3.Up, radius + 0.010f, 30, 0.011f);
            }
            for (int i = 0; i < 8; i++) b.Add(SoftMesh.Ball(Steel, 0.012f, 0.012f, 0.012f, 6), new Vector3(0, 0.74f + i * 0.055f, radius).Rotated(Vector3.Up, 0.95f)); // the seam along the plate
            b.Add(Hoop(Brass, radius + 0.018f, radius - 0.02f, 0.03f, 40), new(0, top - 0.13f, 0));
            WaterGlass(b, new(-0.17f, 1.34f, radius + 0.03f), 0.24f);
            Dial(b, new(0.13f, 1.42f, radius + 0.03f), 0.095f);
            // Steam to the right, at half a metre and a half; a lever with a weight on the left.
            Pipe(b, Copper, 0.05f, new(radius * 0.7f, 1.5f, 0), new(0.5f, 1.5f, 0));
            Turned(b, Brass, new(-0.27f, top - 0.04f, 0.10f), default, 16, (0.06f, 0), (0.06f, 0.03f), (0.035f, 0.05f), (0.035f, 0.16f), (0, 0.16f));
            b.Rod(Steel, new(-0.33f, top + 0.14f, 0.10f), new(0.10f, top + 0.17f, 0.28f), 0.010f, 6);
            b.Add(SoftMesh.Ball(Iron, 0.055f, 0.055f, 0.055f, 14), new(0.08f, top + 0.12f, 0.27f));
            Turned(b, Soot, new(0, top, 0), default, 28, (0.17f, 0), (0.17f, 0.12f), (0.14f, 0.12f));
            if (stack > 0) Stack(b, top + 0.05f, stack, 0.135f);
        }));
        Hearth(model, new(0, 0.46f, radius), 0.21f);
        model.With(Needle(new(0.13f, 1.42f, radius + 0.06f), 0.075f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Water(0.24f, new(-0.17f, 1.22f, radius + 0.045f)), (n, s, t) => Level(n, s, t));
        return stack > 0 ? model.Smokes(new(0, top + 0.1f + stack, 0), 0.135f) : model;
    }

    private static MeshInstance3D Water(float high, Vector3 at) =>
        Part("Water", b => b.Add(ModelKit.Disc(b.Paint(new Color(0.14f, 0.45f, 0.62f), 0.1f, 0.5f), 0.022f, high, 0.004f, 10), new(0, high / 2, 0)), at);

    private static void Level(Node3D n, SteamSigns s, float t) => n.Scale = new(1, Mathf.Clamp(s.Level + 0.012f * Mathf.Sin(t * 3 + n.Position.X), 0.02f, 1), 1);

    /// <summary>
    /// An old boiler that has seen better days, on two by two cells and one high, to stand on an <see cref="OldFirebox"/>: a short riveted drum lying
    /// between its patched ends, with rust below and brass that somebody still polishes.
    /// </summary>
    public static SteamModel OldBoiler()
    {
        var model = new SteamModel { Name = "OldBoiler" };
        const float radius = 0.62f, y = 0.40f;
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Glazed, new(1.96f, 0.30f, 1.90f), 0.02f), new(0, 0.15f, -0.02f)); // it lies in its brickwork
            b.Add(ModelKit.Turned(Rust, 44, 30, (0, 0), (radius * 0.6f, 0.02f), (radius, 0.10f), (radius, 1.82f), (radius * 0.6f, 1.90f), (0, 1.92f)), new(0, y - 0.05f, -0.96f), AlongZ);
            foreach (float z in new[] { -0.82f, -0.28f, 0.28f, 0.82f })
            {
                b.Add(Hoop(Iron, radius + 0.013f, radius - 0.02f, 0.08f, 44), new(0, y - 0.05f, z), AlongZ);
                foreach (int s in new[] { -1, 1 }) Studs(b, Steel, new(0, y - 0.05f, z + s * 0.022f), Vector3.Back, radius + 0.010f, 40, 0.011f);
            }
            // At each side of both cells a flange, for a pipe or shut with a plate.
            foreach (int sx in new[] { -1, 1 })
                foreach (float z in new[] { -0.5f, 0.5f })
                {
                    b.Rod(Rust, new(sx * 0.50f, 0.5f, z), new(sx * 0.95f, 0.5f, z), 0.10f, 18);
                    b.Rod(Iron, new(sx * 0.93f, 0.5f, z), new(sx * 0.995f, 0.5f, z), 0.155f, 20);
                    // Shut with a plate until a pipe comes, whose flange then hides it.
                    b.Rod(Steel, new(sx * 0.985f, 0.5f, z), new(sx * 0.999f, 0.5f, z), 0.145f, 20);
                    Studs(b, Brass, new(sx * 0.999f, 0.5f, z), Vector3.Right * sx, 0.115f, 8, 0.014f);
                }
            // A patch, for which nobody had the right colour.
            var patch = new Basis(Vector3.Back, -0.75f);
            b.Place(ModelKit.Box(Stuff.Enamel(new(0.17f, 0.075f, 0.050f), 0.6f, 0.8f), new(0.30f, 0.03f, 0.36f), 0.012f), new(patch, new Vector3(0, y - 0.05f, 0) + patch * new Vector3(0, radius + 0.004f, 0)));
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 0, 1 }) b.Place(SoftMesh.Ball(Steel, 0.014f, 0.010f, 0.014f, 6), new(patch, new Vector3(0, y - 0.05f, 0) + patch * new Vector3(sx * 0.12f, radius + 0.022f, sz * 0.14f)));
            WaterGlass(b, new(-0.20f, y + 0.10f, 0.99f), 0.26f);
            Dial(b, new(0.16f, y + 0.12f, 0.98f), 0.13f, good: 0.43f); // old as it is: 2.3 to 3.8 of its seven bar, its safety valve blows at four
        }));
        Glows(model, m => ModelKit.Turned(m, 44, 30, (0, 0), (radius * 0.6f, 0.02f), (radius, 0.10f), (radius, 1.82f), (radius * 0.6f, 1.90f), (0, 1.92f)), new(0, y - 0.05f, -0.965f), AlongZ, y - 0.25f, y + 0.70f);
        model.With(Needle(new(0.16f, y + 0.12f, 1.01f), 0.105f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Water(0.26f, new(-0.20f, y - 0.03f, 1.005f)), (n, s, t) => Level(n, s, t));
        return model;
    }

    /// <summary>
    /// A lamp by which a machine is tended after dark: a brass stem that bends over, an enamelled shade and an opal globe in it. Its light falls from above and before, on the side one looks at.
    /// </summary>
    /// <param name="foot">Where the stem stands.</param>
    /// <param name="over">The middle of the shade.</param>
    /// <param name="before">How far before the shade the light is, towards +Z.</param>
    private static void WorkLamp(SteamModel model, Vector3 foot, Vector3 over, float before, float energy, float reach)
    {
        var opal = new StandardMaterial3D { AlbedoColor = new(1f, 0.80f, 0.50f), Roughness = 0.4f, EmissionEnabled = true, Emission = new(1f, 0.72f, 0.38f), EmissionEnergyMultiplier = 1.8f };
        model.With(Part("WorkLamp", b =>
        {
            Vector3 bend = new(foot.X, over.Y + 0.16f, foot.Z), end = over + new Vector3(0, 0.16f, 0);
            Turned(b, Brass, foot, default, 16, (0.05f, 0), (0.05f, 0.02f), (0.02f, 0.05f));
            Pipe(b, Brass, 0.016f, foot, bend, end, over + new Vector3(0, 0.08f, 0));
            Turned(b, Green, over, default, 28, (0.20f, 0), (0.20f, 0.012f), (0.10f, 0.075f), (0.04f, 0.10f), (0, 0.10f));
            b.Add(Hoop(Brass, 0.204f, 0.19f, 0.014f, 28), over);
            b.Add(SoftMesh.Ball(opal, 0.09f, 0.085f, 0.09f, 18), over - new Vector3(0, 0.05f, 0));
        }));
        model.AddChild(Lamplight.Of(new OmniLight3D { LightColor = new(1f, 0.80f, 0.54f), OmniRange = reach, LightEnergy = energy, LightSpecular = 0.4f, Position = over + new Vector3(0, 0.25f, before) }, opal));
    }

    /// <summary>The brick hearth under an <see cref="OldBoiler"/>, on two by two cells and one high. Smoke leaves at the back of its first cell.</summary>
    public static SteamModel OldFirebox()
    {
        var model = new SteamModel { Name = "OldFirebox" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Glazed, new(1.96f, 0.98f, 1.90f), 0.02f), new(0, 0.49f, -0.02f));
            b.Add(ModelKit.Box(Stone, new(2.0f, 0.10f, 1.94f), 0.015f), new(0, 0.05f, -0.02f));
            foreach (float x in new[] { -0.90f, 0.90f }) b.Add(ModelKit.Box(Iron, new(0.10f, 0.92f, 0.04f), 0.01f), new(x, 0.50f, 0.95f));
            b.Add(ModelKit.Box(Iron, new(1.94f, 0.07f, 0.04f), 0.01f), new(0, 0.94f, 0.95f));
            foreach (float x in new[] { -0.90f, 0.90f }) foreach (float y in new[] { 0.25f, 0.94f }) b.Add(ModelKit.Disc(Brass, 0.035f, 0.05f, 0.01f, 8), new(x, y, 0.975f), AlongZ);
            b.Add(ModelKit.Box(Soot, new(0.50f, 0.50f, 0.06f), 0.02f), new(0.5f, 0.5f, -0.97f));
            // A hearth plate with a lip in front. The coal of the simulation lies in this cell, and where the floor ends here its edge would hang out below.
            b.Add(ModelKit.Box(Iron, new(1.98f, 0.44f, 0.09f), 0.02f), new(0, -0.10f, 1.0f));
            b.Add(ModelKit.Box(Steel, new(1.98f, 0.025f, 0.10f), 0.008f), new(0, 0.125f, 1.0f));
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Iron, 0.022f, 0.03f, 0.008f, 8), new(-0.85f + 0.34f * i, -0.22f, 1.045f), AlongZ);
        }));
        // Wide, and with light on the ground before it: whether there is fire is what one looks for first.
        Hearth(model, new(-0.12f, 0.63f, 0.95f), 0.47f, 6.5f, 3.4f);
        // Each time the door is opened a little smoke comes out over it, for thirty years now.
        model.With(new MeshInstance3D { Name = "Blackened", Mesh = new QuadMesh { Size = new(1.72f, 0.84f) }, MaterialOverride = Smoked, Position = new(0, 0.55f, 0.9345f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off }, (_, _, _) => { });
        // Light over boiler and fire, and no lamp to be seen: its pole and shade only stood between water glass, whistle and chimney, where there is enough to read.
        model.AddChild(Lamplight.Of(new OmniLight3D { LightColor = new(1f, 0.80f, 0.54f), OmniRange = 4.6f, LightEnergy = 2.0f, LightSpecular = 0.4f, Position = new(-0.55f, 2.50f, 2.10f) }));
        // An iron stack in the corner behind the boiler. It smokes as long as anything burns, so that one sees from the other end of the works when the fire is out.
        model.With(Part("Stack", b =>
        {
            Stack(b, 0.98f, OldStack, 0.12f);
            foreach (float y in new[] { 1.02f, 0.98f + OldStack }) b.Add(Hoop(Brass, 0.155f, 0.11f, 0.05f, 24), new(0, y, 0));
        }, new(-0.82f, 0, -0.80f)));
        // The fire shines up through it: a red mouth, and after dark the smoke is lit from below.
        var mouth = new StandardMaterial3D { AlbedoColor = new(0.02f, 0.015f, 0.012f), EmissionEnabled = true, Emission = new(1f, 0.34f, 0.08f) };
        model.With(new MeshInstance3D { Name = "Mouth", Mesh = ModelKit.Disc(mouth, 0.10f, 0.02f, 0.004f, 20), Position = new(-0.82f, 1.075f + OldStack, -0.80f) },
            (n, s, t) => mouth.EmissionEnergyMultiplier = 4 * s.Heat * Flicker(t));
        model.With(new OmniLight3D { Name = "MouthLight", LightColor = new(1f, 0.50f, 0.20f), OmniRange = 4.2f, OmniAttenuation = 0.8f, LightSpecular = 0, Position = new(-0.80f, 1.25f + OldStack, -0.40f) }, (n, s, t) =>
            (n.Visible, ((OmniLight3D)n).LightEnergy) = (s.Fire > 0.02f, 9 * s.Heat * Flicker(t) * (1 - 0.92f * Daylight.Bright)));
        return model.Smokes(new(-0.82f, 0.75f + OldStack, -0.80f), 0.27f, low: true); // from inside it: a puff has come some way before one sees it
    }

    private const float OldStack = 1.7f;
    private static StandardMaterial3D? _smoked;
    /// <summary>Soot on a wall over a fire door: black above it, thinner to the sides and upwards.</summary>
    private static StandardMaterial3D Smoked => _smoked ??= new() { AlbedoTexture = Smoke(), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 1, Roughness = 0.95f };

    private static ImageTexture Smoke()
    {
        const int wide = 192, high = 108;
        var noise = new FastNoiseLite { Seed = 3, Frequency = 0.03f };
        var bytes = new byte[wide * high * 4];
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                float u = (x + 0.5f) / wide * 2 - 1, up = 1 - (y + 0.5f) / high; // the door ends at about two thirds
                float spread = Mathf.Lerp(0.62f, 1.05f, up), side = 1 - Mathf.SmoothStep(spread * 0.40f, spread, Mathf.Abs(u) + 0.10f * noise.GetNoise2D(x * 2, y));
                float dark = side * Mathf.SmoothStep(-0.10f, 0.62f, up) * (0.86f + 0.3f * noise.GetNoise2D(x * 3, y * 0.7f + 200));
                (bytes[4 * (y * wide + x)], bytes[4 * (y * wide + x) + 1], bytes[4 * (y * wide + x) + 2]) = (9, 8, 8);
                bytes[4 * (y * wide + x) + 3] = (byte)(255 * Mathf.Clamp(0.92f * dark, 0, 1));
            }
        var image = Image.CreateFromData(wide, high, false, Image.Format.Rgba8, bytes);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>
    /// A furnace for a flue, on two by two cells and one high: like an <see cref="OldFirebox"/>, but with a cast front, and a slide before the ash pit by which one lets in air
    /// ("damper"). Its flue goes off at the back of the cell at the right.
    /// </summary>
    public static SteamModel Furnace()
    {
        var model = new SteamModel { Name = "Furnace" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(1.96f, 0.96f, 1.86f), 0.02f), new(0, 0.48f, -0.04f));
            b.Add(ModelKit.Box(Stone, new(2.0f, 0.10f, 1.92f), 0.015f), new(0, 0.05f, -0.03f));
            b.Add(ModelKit.Box(Iron, new(1.90f, 0.90f, 0.05f), 0.02f), new(0, 0.50f, 0.90f));
            foreach (float y in new[] { 0.10f, 0.92f }) b.Add(ModelKit.Box(Green, new(1.94f, 0.06f, 0.07f), 0.015f), new(0, y, 0.92f));
            foreach (float x in new[] { -0.92f, -0.50f, 0.50f, 0.92f }) b.Add(ModelKit.Box(Green, new(0.06f, 0.88f, 0.07f), 0.015f), new(x, 0.51f, 0.92f));
            foreach (float x in new[] { -0.92f, -0.50f, 0.50f, 0.92f }) foreach (float y in new[] { 0.10f, 0.92f }) b.Add(ModelKit.Disc(Brass, 0.032f, 0.05f, 0.01f, 8), new(x, y, 0.955f), AlongZ);
            Sunburst(b, new(-0.71f, 0.50f, 0.93f), 0.13f);
            // The scale beside the slide.
            b.Add(ModelKit.Box(Brass, new(0.05f, 0.62f, 0.02f), 0.006f), new(0.71f, 0.50f, 0.935f));
            for (int i = 0; i <= 5; i++) b.Add(ModelKit.Box(b.Paint(Black, 0.6f), new(0.05f, 0.010f, 0.022f), 0.002f), new(0.71f, 0.22f + 0.112f * i, 0.936f));
            // The collar of the flue.
            b.Add(ModelKit.Box(Iron, new(0.96f, 0.94f, 0.06f), 0.02f), new(0.5f, 0.5f, -0.97f));
        }));
        Hearth(model, new(0, 0.62f, 0.92f), 0.32f);
        model.With(Part("Slide", b =>
        {
            b.Add(ModelKit.Box(Brass, new(0.18f, 0.045f, 0.05f), 0.012f), default);
            b.Rod(Iron, default, new(0, 0, 0.10f), 0.014f, 8);
            b.Add(SoftMesh.Ball(Red, 0.035f, 0.035f, 0.035f, 12), new(0, 0, 0.11f));
        }), (n, s, _) => n.Position = new(0.71f, 0.22f + 0.56f * Mathf.Clamp(s["damper"], 0, 1), 0.955f));
        return model;
    }

    /// <summary>A pot that lets water out of a steam pipe and keeps the steam: cast iron on a foot, with a bolted lid. The arrow on it shows where the water goes, to +X.</summary>
    public static SteamModel SteamTrap()
    {
        var model = new SteamModel { Name = "SteamTrap" };
        return model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(0.52f, 0.08f, 0.52f), 1, 0.03f);
            Turned(b, Iron, new(0, 0.08f, 0), default, 28, (0.17f, 0), (0.17f, 0.03f), (0.07f, 0.07f), (0.07f, 0.16f), (0.20f, 0.24f), (0.24f, 0.34f), (0.24f, 0.56f));
            Turned(b, Green, new(0, 0.62f, 0), default, 28, (0.29f, 0), (0.29f, 0.05f), (0.24f, 0.07f), (0.22f, 0.10f), (0, 0.10f));
            Studs(b, Brass, new(0, 0.675f, 0), Vector3.Up, 0.265f, 8, 0.018f);
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Iron, new(s * 0.18f, 0.5f, 0), new(s * 0.46f, 0.5f, 0), 0.075f, 18);
                b.Rod(Brass, new(s * 0.45f, 0.5f, 0), new(s * 0.5f, 0.5f, 0), 0.13f, 24);
            }
            var white = b.Paint(Cream, 0.6f);
            b.Add(ModelKit.Box(white, new(0.20f, 0.02f, 0.05f), 0.008f), new(-0.04f, 0.727f, 0));
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(white, new(0.14f, 0.02f, 0.045f), 0.008f), new(0.045f, 0.727f, s * 0.042f), new(0, s * 45, 0));
        }));
    }

    // ---- engines ----

    /// <summary>
    /// A small engine with one cylinder on two by two cells: the shaft runs along X at half a metre, or at <paramref name="shaft"/>; the wheel is at -X.
    /// </summary>
    public static SteamModel SmallEngine() => LittleEngine("SmallEngine", 0.5f, 0.88f, -0.60f, 0.34f, 0.42f, new(0.55f, 0, 0.10f), 1.70f, false);

    /// <summary>
    /// A small worn engine on the two cells by one that the engine of the sandbox has. There is room for a short stroke only, so its cylinder stands
    /// upright on four legs over the shaft, as such engines did in workshops. The wheel is 1.52 m high and dips into a pit a quarter of a metre deep.
    /// </summary>
    public static SteamModel OldEngine()
    {
        const float throwOf = 0.12f, rod = 0.42f, wheel = 0.76f, wheelX = 0.40f, wide = 0.20f, x = -0.42f, foot = 0.5f, head = 1.22f;
        var model = new SteamModel { Name = "OldEngine" };
        var bright = Stuff.Enamel(new(0.13f, 0.36f, 0.27f), 0.28f); // lighter than other iron: it stands low between pipes, and in the evening its legs sank into the floor
        model.With(Part("Body", b =>
        {
            // Two blocks of stone, and between them the pit in which the wheel runs: it is higher than the shaft stands over the ground.
            Steps(b, Stone, new(-0.36f, 0, 0), new(1.22f, 0.14f, 0.96f), 2, 0.03f);
            Steps(b, Stone, new(0.77f, 0, 0), new(0.42f, 0.14f, 0.96f), 2, 0.03f);
            b.Add(ModelKit.Box(b.Paint(new(0.006f, 0.005f, 0.005f), 1), new(wide + 0.06f, 0.012f, 1.22f), 0.004f), new(wheelX, 0.010f, 0));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Brass, new(0.022f, 0.05f, 1.26f), 0.008f), new(wheelX + s * (wide / 2 + 0.035f), 0.025f, 0));
                b.Add(ModelKit.Box(Brass, new(wide + 0.09f, 0.05f, 0.022f), 0.008f), new(wheelX, 0.025f, s * 0.62f));
            }
            foreach (int s in new[] { -1, 1 })
            {
                // Four stout legs that lean together under the cylinder, with a heavy plate on them.
                foreach (int e in new[] { -1, 1 })
                {
                    b.Add(ModelKit.Box(bright, new(0.11f, 0.94f, 0.12f), 0.02f), new(x + e * 0.20f, 0.60f, s * 0.31f), new(s * -7, 0, 0));
                    b.Add(ModelKit.Box(Brass, new(0.15f, 0.05f, 0.17f), 0.012f), new(x + e * 0.20f, 0.17f, s * 0.36f));
                }
                b.Add(ModelKit.Box(bright, new(0.36f, 0.07f, 0.06f), 0.012f), new(x, 0.52f, s * 0.325f));
                b.Add(ModelKit.Box(Steel, new(0.09f, 0.40f, 0.025f), 0.006f), new(x, 0.88f, s * 0.085f));
            }
            foreach (float bx in new[] { x - 0.20f, x + 0.20f, 0.78f })
            {
                b.Add(ModelKit.Box(Green, new(0.13f, 0.42f, 0.28f), 0.02f, taper: 0.7f), new(bx, 0.33f, 0));
                b.Add(ModelKit.Disc(Brass, 0.085f, 0.12f, 0.01f, 18), new(bx, foot, 0), AlongX);
                Oiler(b, new(bx, foot + 0.11f, 0));
            }
            b.Add(ModelKit.Box(bright, new(0.62f, 0.09f, 0.74f), 0.02f), new(x, head - 0.17f, 0));
            b.Add(ModelKit.Box(Brass, new(0.635f, 0.018f, 0.755f), 0.006f), new(x, head - 0.17f, 0));
            b.Add(ModelKit.Box(Green, new(0.14f, 0.28f, 0.26f), 0.015f), new(x - 0.32f, head + 0.09f, 0));
            Turned(b, Brass, new(x, head - 0.19f, 0), default, 16, (0.04f, 0), (0.055f, 0.01f), (0.055f, 0.05f));
            Pipe(b, Copper, 0.050f, new(-0.5f, head + 0.06f, -0.12f), new(-0.5f, head + 0.06f, -0.32f), new(-0.5f, 1.92f, -0.32f)); // the exhaust
            Pipe(b, Copper, 0.045f, new(x - 0.34f, head, 0.08f), new(x - 0.46f, head, 0.08f), new(x - 0.46f, 0.5f, 0.08f), new(-1f, 0.5f, 0.08f));
        }));
        model.With(Part("Cylinder", b =>
        {
            Turned(b, Wood, new(x, head - 0.08f, 0), default, 32, (0.26f, 0), (0.26f, 0.34f));
            foreach (float dy in new[] { 0f, 0.15f, 0.30f }) b.Add(Hoop(Brass, 0.270f, 0.22f, 0.034f, 36), new(x, head - 0.06f + dy, 0));
            Turned(b, Steel, new(x, head + 0.26f, 0), default, 32, (0.31f, 0), (0.31f, 0.05f), (0.20f, 0.08f), (0.06f, 0.12f), (0, 0.12f));
            Studs(b, Brass, new(x, head + 0.32f, 0), Vector3.Up, 0.265f, 12, 0.017f);
        }), (n, s, _) => n.Position = new(0, 0.6f * s.Tremble, 0));
        model.With(Part("Wheel", b =>
        {
            Flywheel(b, wheelX, wheel, wide, 6);
            b.Rod(Steel, new(x - 0.28f, 0, 0), new(x - 0.07f, 0, 0), 0.055f, 16);
            b.Rod(Steel, new(x + 0.07f, 0, 0), new(1f, 0, 0), 0.055f, 16);
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Steel, new(0.045f, 0.11f, 0.26f), 0.015f), new(x + s * 0.07f, 0, throwOf / 2));
            b.Rod(Steel, new(x - 0.08f, 0, throwOf), new(x + 0.08f, 0, throwOf), 0.035f, 12);
        }, new(0, foot, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        // The same crank, only that its cylinder is above: a quarter turn from lying.
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, 0.03f, 0), new(0, rod - 0.02f, 0), 0.022f, 10);
            b.Add(ModelKit.Disc(Brass, 0.055f, 0.06f, 0.01f, 16), default, AlongX);
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn + Mathf.Pi / 2, throwOf, rod);
            (n.Position, n.Rotation) = (new(x, foot + pin.Z, -pin.Y), new(lean, 0, 0));
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Brass, new(0.11f, 0.09f, 0.14f), 0.012f), default);
            b.Rod(Steel, default, new(0, 0.30f, 0), 0.020f, 10);
        }), (n, s, _) => n.Position = new(x, foot + Crank(s.Turn + Mathf.Pi / 2, throwOf, rod).Reach + 0.012f * s.Knock * Jerk(s.Turn), 0));
        WorkLamp(model, new(0.90f, 0.14f, -0.38f), new(0.42f, 2.10f, 0.05f), 1.0f, 2.4f, 4.6f);
        return model.Gland(new(x, head - 0.16f, 0.05f)).Bearing(new(0.78f, foot, 0), 0.085f, 0.12f) // the one beyond the wheel, which stands free: between the legs nobody saw it
            .Chuffs(new(-0.5f, 1.98f, -0.32f));
    }

    /// <summary>A lying engine of any size below the <see cref="MillEngine"/>. The cylinder is at +Z.</summary>
    private static SteamModel LittleEngine(string name, float shaftHigh, float wheel, float wheelX, float crankX, float cylinderZ, Vector3 governor, float governorScale, bool worn)
    {
        const float throwOf = 0.15f, rod = 0.62f, shaftZ = -0.5f, bore = 0.155f;
        var paint = worn ? Rust : Red;
        float x = crankX, middle = shaftZ + rod + throwOf + 0.52f, bed = shaftHigh - 0.26f;
        var model = new SteamModel { Name = name };
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, new(x, 0, 0.05f), new(0.62f, bed - 0.06f, 1.86f), 2, 0.03f);
            b.Add(ModelKit.Box(paint, new(0.40f, 0.14f, 1.78f), 0.03f), new(x, bed, 0.05f));
            b.Add(ModelKit.Box(paint, new(0.26f, 0.16f, 0.40f), 0.02f), new(x, shaftHigh - 0.15f, middle));
            b.Add(ModelKit.Box(paint, new(0.12f, 0.20f, 0.34f), 0.015f), new(x + 0.22f, shaftHigh, middle));
            Pipe(b, Copper, 0.045f, new(x + 0.22f, shaftHigh + 0.10f, middle), new(x + 0.22f, 1.0f, middle));
            Pipe(b, Copper, 0.050f, new(x + 0.22f, shaftHigh, middle - 0.16f), new(x + 0.22f, shaftHigh, middle - 0.30f), new(x + 0.22f, 1.56f, middle - 0.30f)); // the exhaust
            Handwheel(b, new(x + 0.22f, shaftHigh + 0.26f, middle + 0.13f), AlongZ, 0.075f);
            b.Rod(Steel, new(x + 0.22f, shaftHigh + 0.26f, middle), new(x + 0.22f, shaftHigh + 0.26f, middle + 0.13f), 0.010f, 6);
            foreach (float y in new[] { -0.075f, 0.075f }) b.Add(ModelKit.Box(Steel, new(0.085f, 0.022f, 0.52f), 0.005f), new(x, shaftHigh + y, shaftZ + rod));
            b.Add(ModelKit.Box(paint, new(0.15f, 0.24f, 0.05f), 0.01f), new(x, shaftHigh - 0.05f, shaftZ + rod - 0.26f));
            foreach (float bx in new[] { x - 0.17f, wheelX - 0.26f })
            {
                if (bx < x - 0.5f) Steps(b, Stone, new(bx, 0, shaftZ), new(0.22f, bed - 0.05f, 0.44f), 2, 0.02f);
                b.Add(ModelKit.Box(paint, new(0.12f, 0.22f, 0.24f), 0.015f, taper: 0.75f), new(bx, shaftHigh - 0.10f, shaftZ));
                b.Add(ModelKit.Disc(Brass, 0.08f, 0.13f, 0.01f, 18), new(bx, shaftHigh, shaftZ), AlongX);
                Oiler(b, new(bx, shaftHigh + 0.10f, shaftZ));
            }
            float reach = Mathf.Sqrt(Mathf.Max(0, wheel * wheel - shaftHigh * shaftHigh)) + 0.10f; // where the wheel dips into the floor
            b.Add(ModelKit.Box(b.Paint(new(0.006f, 0.005f, 0.005f), 1), new(0.26f, 0.012f, 2 * Mathf.Min(reach, 0.49f)), 0.01f), new(wheelX, 0.008f, shaftZ));
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Brass, new(0.025f, 0.03f, 2 * Mathf.Min(reach, 0.49f)), 0.006f), new(wheelX + s * 0.14f, 0.012f, shaftZ));
            Turned(b, paint, new(governor.X - 0.43f, 0, governor.Z), default, 18, (0.09f, 0), (0.09f, 0.05f), (0.035f, 0.12f), (0.03f, 0.62f), (0.05f, 0.66f), (0, 0.66f));
        }));
        model.With(Part("Cylinder", b =>
        {
            Turned(b, Wood, new(x, shaftHigh, middle), AlongZ, 32, (bore + 0.03f, -0.20f), (bore + 0.03f, 0.20f));
            foreach (float z in new[] { -0.17f, 0f, 0.17f }) b.Add(Hoop(Brass, bore + 0.038f, bore, 0.028f, 32), new(x, shaftHigh, middle + z), AlongZ);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Turned(Steel, 32, 35, (bore + 0.06f, 0), (bore + 0.06f, 0.035f), (bore * 0.7f, 0.05f), (bore * 0.3f, 0.09f), (0, 0.09f)), new(x, shaftHigh, middle + s * 0.20f), new(s * 90, 0, 0));
                Studs(b, Brass, new(x, shaftHigh, middle + s * 0.24f), Vector3.Back, bore + 0.028f, 10, 0.013f);
            }
        }), (n, s, _) => n.Position = new(0, 0, 0.6f * s.Tremble));
        model.With(Part("Wheel", b =>
        {
            Flywheel(b, wheelX, Mathf.Min(wheel, 0.49f + shaftHigh * 0.8f), 0.16f, 6);
            b.Rod(Steel, new(-1f, 0, 0), new(x - 0.05f, 0, 0), 0.040f, 14);
            b.Add(ModelKit.Disc(Steel, 0.20f, 0.05f, 0.01f, 32), new(x - 0.07f, 0, 0), AlongX);
            b.Rod(Steel, new(x - 0.08f, 0, throwOf), new(x + 0.05f, 0, throwOf), 0.030f, 12);
        }, new(0, shaftHigh, shaftZ)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, 0, 0.03f), new(0, 0, rod - 0.02f), 0.021f, 10);
            foreach (var (z, r) in new[] { (0f, 0.055f), (rod, 0.036f) }) b.Add(ModelKit.Disc(Brass, r, 0.055f, 0.008f, 16), new(0, 0, z), AlongX);
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn, throwOf, rod);
            (n.Position, n.Rotation) = (new Vector3(x, shaftHigh, shaftZ) + pin + new Vector3(0, 0.01f * s.Knock * Jerk(s.Turn), 0), new(lean, 0, 0));
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Brass, new(0.10f, 0.125f, 0.12f), 0.012f), default);
            b.Rod(Steel, default, new(0, 0, 0.50f), 0.020f, 10);
        }), (n, s, _) => n.Position = new(x, shaftHigh, shaftZ + Crank(s.Turn, throwOf, rod).Reach));
        var balls = Governor();
        (balls.Position, balls.Scale) = (new(governor.X - 0.43f, 0.64f, governor.Z), Vector3.One / governorScale);
        model.With(balls, (n, s, _) =>
        {
            Swing(n, s);
            n.Scale = Vector3.One / governorScale;
        });
        return model.Gland(new(x, shaftHigh + 0.05f, middle - 0.30f)).Bearing(new(x - 0.17f, shaftHigh, shaftZ), 0.08f, 0.13f).Chuffs(new(x + 0.22f, 1.62f, middle - 0.30f));
    }

    // ---- water by hand ----

    /// <summary>A cast-iron pump on one cell with a long lever: "stroke" moves it. Water comes out towards +Z.</summary>
    public static SteamModel HandPump()
    {
        var model = new SteamModel { Name = "HandPump" };
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(0.80f, 0.14f, 0.80f), 2, 0.06f);
            Turned(b, Green, new(0, 0.14f, 0), default, 28, (0.19f, 0), (0.19f, 0.06f), (0.11f, 0.12f), (0.10f, 0.62f), (0.15f, 0.70f), (0.15f, 0.98f), (0.17f, 1.0f), (0.17f, 1.05f), (0.06f, 1.12f), (0, 1.12f));
            foreach (float y in new[] { 0.28f, 0.80f, 1.10f }) b.Add(Hoop(Brass, y > 0.5f ? 0.158f : 0.115f, 0.08f, 0.03f, 28), new(0, y, 0));
            PropKit.Curve(b, Green, 0.045f, new(0, 0.98f, 0.12f), new(0, 1.0f, 0.26f), new(0, 0.95f, 0.36f), new(0, 0.84f, 0.38f));
            b.Add(ModelKit.Box(Green, new(0.05f, 0.30f, 0.07f), 0.012f), new(0, 1.24f, -0.13f));
            b.Rod(Copper, new(-0.5f, 0.5f, 0), new(-0.08f, 0.5f, 0), 0.05f, 14);
        }));
        model.With(Part("Handle", b =>
        {
            PropKit.Curve(b, Iron, 0.020f, new(0, 0, 0.14f), new(0, 0.02f, 0), new(0, -0.02f, -0.25f), new(0, -0.22f, -0.46f), new(0, -0.50f, -0.52f));
            b.Add(SoftMesh.Ball(Brass, 0.035f, 0.035f, 0.035f, 10), new(0, -0.52f, -0.52f));
        }, new(0, 1.36f, -0.13f)), (n, s, _) => n.Rotation = new(Mathf.Lerp(-0.10f, 0.75f, s.Stroke), 0, 0));
        model.With(Part("Piston", b => b.Rod(Steel, new(0, -0.35f, 0), new(0, 0.02f, 0), 0.014f, 8)), (n, s, _) =>
        {
            float a = Mathf.Lerp(-0.10f, 0.75f, s.Stroke);
            n.Position = new(0, 1.36f - 0.14f * Mathf.Sin(a), 0);
        });
        return model;
    }

    /// <summary>
    /// A small steam pump on one cell, 1.3 high: steam in the cylinder at the top, water in the one at the bottom, and between them, in the open, the rod
    /// that both share. "stroke" moves it; with "runs_empty" it races without water, shakes and spits. Water runs along X at half a metre, from -X to +X; steam comes in from
    /// behind at half a metre too, or, if it <paramref name="feeds"/> the boiler that drives it, at +X above the water; it goes up out of a short pipe, a puff for each stroke.
    /// </summary>
    public static SteamModel SteamPump(bool feeds = false)
    {
        const float travel = 0.13f, rodAt = 0.74f;
        var model = new SteamModel { Name = "SteamPump" };
        // The stone, the water end and the stays are fast to the ground; what sits on top of them trembles.
        Vector3 Shake(SteamSigns s, float t) => 0.008f * s.Seen("runs_empty") * new Vector3(Mathf.Sin(t * 47), 0.5f * Mathf.Sin(t * 61), Mathf.Sin(t * 53));
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(0.86f, 0.12f, 0.80f), 2, 0.05f);
            // Water below: a stout green barrel, a box of valves with its pipes, a copper bell for the air.
            Turned(b, Green, new(0, 0.12f, 0), default, 32, (0.22f, 0), (0.22f, 0.05f), (0.16f, 0.08f), (0.16f, 0.40f), (0.21f, 0.42f), (0.21f, 0.47f), (0.07f, 0.49f), (0.05f, 0.54f));
            Studs(b, Brass, new(0, 0.59f, 0), Vector3.Up, 0.18f, 10, 0.014f);
            b.Add(ModelKit.Box(Green, new(0.40f, 0.26f, 0.20f), 0.025f), new(0, 0.42f, 0.18f));
            b.Add(ModelKit.Box(Steel, new(0.34f, 0.20f, 0.02f), 0.012f), new(0, 0.42f, 0.285f));
            foreach (float x in new[] { -0.13f, 0.13f }) foreach (float y in new[] { 0.35f, 0.49f }) b.Add(ModelKit.Disc(Brass, 0.013f, 0.02f, 0.004f, 6), new(x, y, 0.30f), AlongZ);
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Copper, new(s * 0.14f, 0.5f, 0), new(s * 0.45f, 0.5f, 0), 0.062f, 16);
                b.Rod(Brass, new(s * 0.45f, 0.5f, 0), new(s * 0.5f, 0.5f, 0), 0.10f, 18);
            }
            Turned(b, Copper, new(0.27f, 0.56f, 0.02f), default, 20, (0.035f, 0), (0.035f, 0.05f), (0.085f, 0.10f), (0.085f, 0.24f), (0.05f, 0.31f), (0, 0.33f));
            // Four stays carry the steam cylinder, so that one sees the rod.
            for (int i = 0; i < 4; i++)
            {
                var way = Vector3.Right.Rotated(Vector3.Up, Mathf.Pi / 4 + i * Mathf.Pi / 2) * 0.165f;
                b.Rod(Steel, way + Vector3.Up * 0.58f, way + Vector3.Up * 0.94f, 0.016f, 8);
            }
        }));
        model.With(Part("Cylinder", b =>
        {
            Turned(b, Steel, new(0, 0.92f, 0), default, 32, (0.05f, 0), (0.21f, 0), (0.21f, 0.045f), (0.17f, 0.05f));
            Turned(b, Wood, new(0, 0.965f, 0), default, 32, (0.175f, 0), (0.175f, 0.27f));
            foreach (float y in new[] { 0.99f, 1.10f, 1.21f }) b.Add(Hoop(Brass, 0.183f, 0.14f, 0.024f, 32), new(0, y, 0));
            Turned(b, Steel, new(0, 1.235f, 0), default, 32, (0.21f, 0), (0.21f, 0.04f), (0.13f, 0.055f), (0.05f, 0.085f), (0, 0.085f));
            Studs(b, Brass, new(0, 1.28f, 0), Vector3.Up, 0.175f, 10, 0.013f);
            b.Add(ModelKit.Box(Green, new(0.17f, 0.24f, 0.12f), 0.015f), new(0, 1.10f, -0.22f));
            if (feeds) Pipe(b, Copper, 0.045f, new(0, 1.10f, -0.27f), new(0, 1.10f, -0.36f), new(0.36f, 1.10f, -0.36f), new(0.36f, 0.74f, -0.36f), new(0.5f, 0.74f, -0.36f));
            else Pipe(b, Copper, 0.045f, new(0, 1.10f, -0.27f), new(0, 1.10f, -0.38f), new(0, 0.5f, -0.38f), new(0, 0.5f, -0.5f));
            b.Rod(Copper, new(0.10f, 1.20f, -0.22f), new(0.10f, 1.40f, -0.22f), 0.030f, 12); // the spent steam
            b.Rod(Brass, new(0.10f, 1.38f, -0.22f), new(0.10f, 1.41f, -0.22f), 0.042f, 14);
            Oiler(b, new(-0.10f, 1.31f, 0));
        }), (n, s, t) => n.Position = Shake(s, t));
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, -0.18f, 0), new(0, 0.22f, 0), 0.032f, 14);
            // The clamp, which also throws the little lever of the valve.
            b.Add(ModelKit.Disc(Brass, 0.075f, 0.06f, 0.012f, 20), default);
            b.Add(ModelKit.Box(Red, new(0.26f, 0.035f, 0.05f), 0.01f), new(-0.10f, 0, 0));
            b.Add(SoftMesh.Ball(Brass, 0.03f, 0.03f, 0.03f, 10), new(-0.24f, 0, 0));
        }), (n, s, t) => n.Position = new Vector3(0, rodAt + travel * (s.Stroke - 0.5f), 0) + Shake(s, t) * 0.5f);
        return model.Exhaust(new(0.10f, 1.44f, -0.22f)).Joint("runs_empty", new(-0.42f, 0.62f, 0), 0.10f).Joint("leaking_gland", new(0.06f, 0.92f, 0.05f), 0.12f);
    }

    /// <summary>A stop valve in a steam pipe along X, on one cell: "opening" lifts and turns its wheel, "leaking_joint" lets steam out at its flange.</summary>
    public static SteamModel StopValve()
    {
        var model = new SteamModel { Name = "StopValve" };
        model.With(Part("Body", b =>
        {
            b.Rod(Copper, new(-0.5f, 0.5f, 0), new(0.5f, 0.5f, 0), 0.10f, 18);
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Brass, new(s * 0.45f, 0.5f, 0), new(s * 0.5f, 0.5f, 0), 0.155f, 20);
                b.Rod(Iron, new(s * 0.20f, 0.5f, 0), new(s * 0.27f, 0.5f, 0), 0.165f, 24);
                Studs(b, Brass, new(s * 0.28f, 0.5f, 0), Vector3.Right, 0.135f, 8, 0.014f);
            }
            b.Add(SoftMesh.Ball(Iron, 0.21f, 0.185f, 0.185f, 24), new(0, 0.5f, 0));
            Turned(b, Iron, new(0, 0.62f, 0), default, 24, (0.13f, 0), (0.13f, 0.06f), (0.165f, 0.07f), (0.165f, 0.11f), (0.07f, 0.13f), (0.055f, 0.20f), (0, 0.20f));
            foreach (int s in new[] { -1, 1 }) b.Rod(Steel, new(s * 0.09f, 0.74f, 0), new(s * 0.09f, 0.98f, 0), 0.014f, 8);
            b.Add(ModelKit.Box(Iron, new(0.24f, 0.04f, 0.06f), 0.012f), new(0, 0.98f, 0));
        }));
        model.With(Part("Wheel", b =>
        {
            b.Rod(Steel, new(0, -0.30f, 0), new(0, 0.02f, 0), 0.018f, 8);
            // Larger and brighter than the others, for the main valve is to be found through steam; and closed between the spokes, or one clicks through it on what is behind.
            Handwheel(b, default, default, 0.31f, Stuff.Enamel(new(0.72f, 0.075f, 0.045f), 0.30f));
            b.Add(ModelKit.Disc(Stuff.Enamel(new(0.42f, 0.045f, 0.030f), 0.45f), 0.30f, 0.016f, 0.004f, 32), new(0, -0.02f, 0));
        }), (n, s, _) => (n.Position, n.Rotation) = (new(0, 1.04f + 0.09f * s["opening"], 0), new(0, 3.25f * Mathf.Pi * s["opening"], 0)));
        return model.Joint("leaking_joint", new(0.24f, 0.67f, 0.06f), 0.26f);
    }

    /// <summary>Two feet under a <see cref="StopValve"/> that has no pipe to hang in.</summary>
    public static Node3D ValveStand() => Part("ValveStand", b =>
    {
        Steps(b, Stone, default, new(1.0f, 0.10f, 0.42f), 2, 0.03f);
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(Iron, new(0.07f, 0.30f, 0.22f), 0.015f, taper: 0.6f), new(s * 0.36f, 0.25f, 0));
            b.Add(Hoop(Iron, 0.125f, 0.09f, 0.07f, 24), new(s * 0.36f, 0.5f, 0), AlongX);
        }
    });

    // ---- the way of the smoke ----

    /// <summary>A brick channel for smoke on one cell, straight along Z or turning from +Z to +X.</summary>
    public static Node3D Flue(bool corner = false) => Part("Flue", b =>
    {
        const float wide = 0.80f, high = 0.86f;
        void Leg(Vector3 way)
        {
            bool x = way.X != 0;
            b.Add(ModelKit.Box(Bricks, x ? new(0.5f, high, wide) : new(wide, high, 0.5f), 0.006f), way * 0.25f + Vector3.Up * high / 2);
            b.Add(ModelKit.Box(Iron, x ? new(0.46f, 0.06f, wide + 0.06f) : new(wide + 0.06f, 0.06f, 0.46f), 0.012f), way * 0.27f + Vector3.Up * (high + 0.03f));
        }
        Leg(Vector3.Back);
        Leg(corner ? Vector3.Right : Vector3.Forward);
        if (corner) b.Add(ModelKit.Box(Bricks, new(wide, high, wide), 0.006f), Vector3.Up * high / 2);
        if (corner) b.Add(ModelKit.Box(Iron, new(wide + 0.06f, 0.06f, wide + 0.06f), 0.012f), Vector3.Up * (high + 0.031f));
        b.Add(ModelKit.Ring(Brass, 0.07f, 0.02f), new(0, high + 0.09f, 0), new(corner ? 0 : 90, 0, 0)); // to lift the plate and sweep
    });

    /// <summary>An iron stack in riveted lengths.</summary>
    private static void Stack(ModelBuilder b, float from, float high, float radius)
    {
        var outline = new List<(float, float)>();
        int lengths = Math.Max(1, Mathf.RoundToInt(high / 1.2f));
        for (int i = 0; i < lengths; i++)
        {
            float a = high * i / lengths, e = high * (i + 1) / lengths;
            outline.AddRange(new[] { (radius * 1.08f, a), (radius * 1.08f, a + 0.09f), (radius, a + 0.09f), (radius, e) });
        }
        outline.AddRange(new[] { (radius * 1.25f, high + 0.04f), (radius * 1.25f, high + 0.12f), (radius * 0.85f, high + 0.12f), (radius * 0.85f, high - 0.3f) });
        Turned(b, Soot, new(0, from, 0), default, 28, outline.ToArray());
        for (int i = 1; i <= lengths; i++) Studs(b, Steel, new(0, from + high * (i - 1) / lengths + 0.045f, 0), Vector3.Up, radius * 1.08f, 16, 0.010f);
    }

    /// <summary>Where the smoke of a <see cref="Chimney"/> comes out, above its foot.</summary>
    public static Vector3 ChimneyTop(int cells) => new(0, cells + 0.1f, 0);

    /// <summary>
    /// A chimney of so many cells: up to five an iron stack on one cell held by stays, else of brick on two by two or more, with a damper at its foot that
    /// "damper" opens. The higher it is, the more bands and the grander its head.
    /// </summary>
    /// <param name="wide">Cells of its foot, for one of brick.</param>
    public static SteamModel Chimney(int cells, int wide = 2)
    {
        var model = new SteamModel { Name = "Chimney" };
        if (cells <= 5)
        {
            model.With(Part("Body", b =>
            {
                b.Add(ModelKit.Box(Bricks, new(0.92f, 0.94f, 0.92f), 0.01f), new(0, 0.47f, 0));
                b.Add(ModelKit.Box(Stone, new(0.98f, 0.10f, 0.98f), 0.015f), new(0, 0.97f, 0));
                Stack(b, 1.02f, cells - 1.02f, 0.21f);
                b.Add(Hoop(Iron, 0.27f, 0.20f, 0.06f, 28), new(0, cells * 0.72f, 0));
                for (int i = 0; i < 4; i++)
                {
                    var way = Vector3.Right.Rotated(Vector3.Up, Mathf.Pi / 4 + i * Mathf.Pi / 2);
                    b.Rod(Steel, new Vector3(0, cells * 0.72f, 0) + way * 0.26f, new Vector3(0, 1.02f, 0) + way * 0.62f, 0.008f, 5);
                }
            }));
            Damper(model, 0.42f, 0.47f);
            return model.Smokes(ChimneyTop(cells), 0.21f);
        }
        float grown = wide / 2f, foot = 0.90f * grown, head = Mathf.Lerp(0.62f, 0.52f, Mathf.InverseLerp(6, 18, cells)) * grown, baseHigh = Mathf.Min(3f, cells * 0.24f);
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(wide - 0.08f, baseHigh, wide - 0.08f), 0.01f), new(0, baseHigh / 2, 0));
            b.Add(ModelKit.Box(Stone, new(wide, 0.18f, wide), 0.02f), new(0, 0.09f, 0));
            for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(Stone, new(wide + 0.04f - 0.12f * i, 0.10f, wide + 0.04f - 0.12f * i), 0.015f), new(0, baseHigh + 0.05f + 0.10f * i, 0));
            float shaft = baseHigh + 0.30f, neck = cells - 1.1f;
            var round = Stuff.Of(Laid.Brick, BrickTone, Mortar, 0.35f, 2f / Mathf.Tau * 3 * grown); // eighteen bricks round, whatever the taper
            Turned(b, round, default, default, 40, (foot, shaft), (head, neck));
            // Bands of stone and iron, then a head that steps outwards.
            int bands = Mathf.Max(1, (cells - 6) / 3);
            for (int i = 1; i <= bands; i++)
            {
                float t = i / (bands + 1f), r = Mathf.Lerp(foot, head, t), y = Mathf.Lerp(shaft, neck, t);
                b.Add(Hoop(Iron, r + 0.035f, r - 0.05f, 0.09f, 40), new(0, y, 0));
            }
            Turned(b, Stone, new(0, neck - 0.55f, 0), default, 40, (head + 0.01f, 0), (head + 0.06f, 0.04f), (head + 0.06f, 0.14f), (head + 0.01f, 0.18f));
            for (int i = 0; i < 20; i++)
            {
                var way = Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * i / 20);
                b.Place(ModelKit.Box(Stone, new(0.07f, 0.36f, 0.10f), 0.01f), new(new Basis(Vector3.Up, Mathf.Pi / 2 + Mathf.Tau * i / 20), way * (head + 0.05f) + Vector3.Up * (neck - 0.05f)));
            }
            Turned(b, Stone, new(0, neck + 0.10f, 0), default, 40, (head + 0.02f, 0), (head + 0.14f, 0.06f), (head + 0.14f, 0.24f), (head + 0.24f, 0.32f), (head + 0.24f, 0.52f), (head + 0.10f, 0.60f), (head + 0.10f, 1.0f), (head - 0.12f, 1.0f), (head - 0.12f, 0.2f));
            Turned(b, Soot, default, default, 28, (0, neck + 0.75f), (head - 0.12f, neck + 0.75f));
        }));
        Damper(model, wide / 2f - 0.03f, 0.5f);
        return model.Smokes(ChimneyTop(cells), head * 0.8f);
    }

    /// <summary>An iron slide at the foot of a chimney with a chain and a weight, on the side towards +Z.</summary>
    private static void Damper(SteamModel model, float z, float y)
    {
        model.With(Part("Frame", b =>
        {
            b.Add(ModelKit.Box(Iron, new(0.62f, 0.72f, 0.06f), 0.015f), new(0, y, z));
            b.Add(ModelKit.Box(b.Paint(new(0.006f, 0.005f, 0.005f), 1), new(0.46f, 0.52f, 0.065f), 0.01f), new(0, y - 0.03f, z));
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Steel, new(0.035f, 1.0f, 0.10f), 0.008f), new(s * 0.27f, y + 0.14f, z + 0.02f));
        }));
        model.With(Part("Damper", b =>
        {
            b.Add(ModelKit.Box(Rust, new(0.50f, 0.54f, 0.03f), 0.008f), default);
            b.Add(ModelKit.Ring(Brass, 0.05f, 0.018f), new(0, 0.20f, 0.03f), AlongZ);
        }), (n, s, _) => n.Position = new(0, y - 0.03f + 0.36f * Mathf.Clamp(s["damper"], 0, 1), z + 0.05f));
    }
}
