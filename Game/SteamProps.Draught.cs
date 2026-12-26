using System;
using System.Collections.Generic;
using Godot;
using static SteamModel;

/// <summary>The way of the smoke through a real plant: what stands beside the flue and helps it to draw, or takes heat out of it. The flue comes at -X with all of them.</summary>
public static partial class SteamProps
{
    /// <summary>
    /// The brick flue as <see cref="PipeView"/> draws it: from the middle of a cell to its side, and what sits in the middle where it turns. An iron band goes round where two pieces meet.
    /// </summary>
    private static (Mesh Arm, Mesh Hub) FlueMeshes()
    {
        const float wide = 0.88f;
        var arm = new ModelBuilder();
        arm.Add(ModelKit.Box(Bricks, new(wide, 0.5f, wide), 0.004f), new(0, 0.25f, 0));
        arm.Add(ModelKit.Box(Iron, new(wide + 0.07f, 0.07f, wide + 0.07f), 0.012f), new(0, 0.465f, 0));
        var hub = new ModelBuilder();
        hub.Add(ModelKit.Box(Bricks, new(wide + 0.02f, wide + 0.02f, wide + 0.02f), 0.012f), default);
        hub.Add(ModelKit.Box(Iron, new(0.46f, 0.03f, 0.46f), 0.01f), new(0, wide / 2 + 0.02f, 0)); // a lid, to sweep
        hub.Add(ModelKit.Ring(Brass, 0.07f, 0.02f), new(0, wide / 2 + 0.05f, 0));
        return (MeshOf(arm), MeshOf(hub));
    }

    /// <summary>What a line shaft runs in: a slim iron stand with a brass cap, and a case for the bevel wheels at a corner.</summary>
    private static (Mesh Bearing, Mesh Gears) ShaftStands()
    {
        var stand = new ModelBuilder();
        stand.Add(ModelKit.Box(Iron, new(0.20f, 0.04f, 0.42f), 0.01f), new(0, -0.48f, 0));
        foreach (int s in new[] { -1, 1 }) stand.Rod(Green, new(0, -0.47f, s * 0.16f), new(0, -0.06f, s * 0.045f), 0.030f, 8);
        stand.Add(ModelKit.Box(Green, new(0.06f, 0.035f, 0.20f), 0.008f), new(0, -0.27f, 0));
        stand.Add(ModelKit.Disc(Brass, 0.135f, 0.12f, 0.012f, 20), default, AlongX);
        var gears = new ModelBuilder();
        gears.Add(ModelKit.Box(Green, new(0.30f, 0.27f, 0.30f), 0.05f), default);
        gears.Add(ModelKit.Disc(Brass, 0.10f, 0.03f, 0.008f, 20), new(0, 0.145f, 0));
        foreach (int s in new[] { -1, 1 })
        {
            gears.Add(ModelKit.Disc(Brass, 0.13f, 0.04f, 0.008f, 20), new(s * 0.155f, 0, 0), AlongX);
            gears.Add(ModelKit.Disc(Brass, 0.13f, 0.04f, 0.008f, 20), new(0, 0, s * 0.155f), AlongZ);
        }
        return (MeshOf(stand), MeshOf(gears));
    }

    /// <summary>A post beside an overhead pipe along X, which hangs in a strap from its arm. The origin is on the floor under the pipe, the post stands at +Z.</summary>
    /// <param name="high">From the floor to the middle of the pipe.</param>
    public static Node3D PipePost(float high, float beside)
    {
        const float over = 0.34f;
        var b = new ModelBuilder();
        Turned(b, Iron, new(0, 0, beside), default, 20, (0.14f, 0), (0.14f, 0.03f), (0.075f, 0.07f), (0.045f, 0.22f), (0.036f, high + over + 0.06f), (0, high + over + 0.10f));
        foreach (float y in new[] { 0.24f, high - 0.45f }) b.Add(ModelKit.Disc(Brass, 0.056f, 0.035f, 0.008f, 18), new(0, y, beside));
        b.Rod(Iron, new(0, high + over, beside), new(0, high + over, -0.10f), 0.028f, 10);
        b.Rod(Iron, new(0, high - 0.40f, beside), new(0, high + over - 0.02f, beside * 0.36f), 0.018f, 8);
        b.Rod(Iron, new(0, high + over, 0), new(0, high + 0.12f, 0), 0.018f, 8);
        b.Add(ModelKit.Disc(Iron, 0.152f, 0.07f, 0.008f, 24), new(0, high, 0), AlongX);
        return b.Build("PipePost");
    }

    private static Mesh MeshOf(ModelBuilder b)
    {
        var node = b.Build("Piece");
        var mesh = node.Mesh;
        node.Free();
        return mesh;
    }

    private static void FlueCollar(ModelBuilder b)
    {
        b.Add(ModelKit.Box(Iron, new(0.05f, 0.92f, 0.92f), 0.015f), new(-0.475f, 0.5f, 0));
        foreach (int s in new[] { -1, 1 }) foreach (float y in new[] { 0.12f, 0.88f }) b.Add(ModelKit.Disc(Brass, 0.026f, 0.04f, 0.008f, 6), new(-0.44f, y, s * 0.40f), AlongX);
    }

    /// <summary>A fan in a snail of iron on one cell, driven by a shaft along Z through its middle, or by a motor before it.</summary>
    public static SteamModel FlueFan(bool electric)
    {
        var model = new SteamModel { Name = "FlueFan" };
        const float axis = 0.5f;
        model.With(Part("Body", b =>
        {
            FlueCollar(b);
            b.Add(ModelKit.Box(Iron, new(0.46f, 0.42f, 0.40f), 0.03f), new(-0.25f, 0.27f, -0.06f));
            Turned(b, Green, new(0.05f, axis, -0.06f), AlongZ, 40, (0.40f, -0.20f), (0.43f, -0.17f), (0.43f, 0.17f), (0.40f, 0.20f), (0.25f, 0.20f), (0.25f, 0.05f));
            b.Add(Hoop(Brass, 0.27f, 0.23f, 0.03f, 36), new(0.05f, axis, 0.15f), AlongZ);
            b.Add(ModelKit.Disc(b.Paint(new(0.006f, 0.005f, 0.005f), 1), 0.25f, 0.01f, 0.002f, 32), new(0.05f, axis, 0), AlongZ);
            Studs(b, Brass, new(0.05f, axis, 0.145f), Vector3.Back, 0.36f, 14, 0.014f);
            b.Add(ModelKit.Box(Green, new(0.70f, 0.09f, 0.62f), 0.02f), new(0.05f, 0.045f, 0));
            if (!electric) return;
            b.Add(ModelKit.Disc(Iron, 0.15f, 0.20f, 0.03f, 28), new(0.05f, axis, 0.36f), AlongZ);
            b.Add(Hoop(Copper, 0.12f, 0.07f, 0.04f, 24), new(0.05f, axis, 0.47f), AlongZ);
            b.Add(ModelKit.Box(Iron, new(0.14f, 0.36f, 0.16f), 0.02f), new(0.05f, 0.20f, 0.36f));
        }));
        model.With(Part("Wheel", b =>
        {
            for (int i = 0; i < 8; i++)
            {
                var turn = new Basis(Vector3.Back, Mathf.Tau * i / 8);
                b.Place(ModelKit.Box(i == 0 ? Brass : Steel, new(0.025f, 0.17f, 0.09f), 0.006f), new(turn * new Basis(Vector3.Up, 0.5f), turn * new Vector3(0, 0.14f, 0)));
            }
            b.Rod(Steel, new(0, 0, -0.05f), new(0, 0, electric ? 0.24f : 0.44f), 0.045f, 14);
            b.Add(ModelKit.Disc(Brass, 0.07f, 0.10f, 0.01f, 18), default, AlongZ);
        }, new(0.05f, axis, 0.07f)), (n, s, _) => n.Rotation = new(0, 0, s.Turn));
        return model;
    }

    /// <summary>A steam jet on one cell: steam comes at -Z, and a nozzle blows it into the foot of the chimney at -X. The hand on its dial shows how hard it blows ("served").</summary>
    public static SteamModel SteamJet()
    {
        var model = new SteamModel { Name = "SteamJet" };
        model.With(Part("Body", b =>
        {
            FlueCollar(b);
            Turned(b, Green, new(-0.45f, 0.5f, 0), new(0, 0, -90), 32, (0.38f, 0), (0.38f, 0.05f), (0.30f, 0.12f), (0.14f, 0.42f), (0.14f, 0.50f), (0.18f, 0.51f), (0.18f, 0.56f), (0, 0.56f));
            foreach (var (x, r) in new[] { (-0.32f, 0.305f), (-0.08f, 0.17f) }) b.Add(Hoop(Brass, r, r - 0.06f, 0.03f, 32), new(x, 0.5f, 0), AlongX);
            Pipe(b, Copper, 0.09f, new(0.22f, 0.5f, 0), new(0.22f, 0.5f, -0.22f), new(0, 0.5f, -0.40f), new(0, 0.5f, -0.5f));
            b.Rod(Brass, new(0, 0.5f, -0.46f), new(0, 0.5f, -0.5f), 0.17f, 20);
            b.Add(SoftMesh.Ball(Iron, 0.13f, 0.13f, 0.13f, 20), new(0.22f, 0.5f, 0));
            b.Add(ModelKit.Box(Iron, new(0.16f, 0.40f, 0.16f), 0.02f, taper: 0.8f), new(0.10f, 0.20f, 0));
            b.Add(ModelKit.Box(Stone, new(0.80f, 0.06f, 0.70f), 0.02f), new(0.02f, 0.03f, 0));
            Dial(b, new(0.24f, 0.78f, 0.12f), 0.12f, good: -1);
            b.Rod(Brass, new(0.24f, 0.60f, 0.06f), new(0.24f, 0.72f, 0.08f), 0.02f, 8);
        }));
        return model.With(Needle(new(0.24f, 0.78f, 0.145f), 0.095f), (n, s, _) => Point(n, 0.75f * s["served"]));
    }

    /// <summary>
    /// Tubes in the way of the smoke, on one cell; what they warm goes through the pipe at +X. An economiser has straight ones of cast iron with green caps, for water; a superheater
    /// hairpins of steel over its casing, for steam, and they glow a little while the smoke is hot ("warm").
    /// </summary>
    public static SteamModel SmokeTubes(bool steam)
    {
        var model = new SteamModel { Name = steam ? "Superheater" : "Economiser" };
        const float casing = 0.72f;
        model.With(Part("Body", b =>
        {
            FlueCollar(b);
            b.Add(ModelKit.Box(Bricks, new(0.84f, casing, 0.90f), 0.01f), new(-0.05f, casing / 2, 0));
            b.Add(ModelKit.Box(Iron, new(0.88f, 0.05f, 0.94f), 0.012f), new(-0.05f, casing + 0.02f, 0));
            var pipe = steam ? Copper : Iron;
            // The header at the right, which is one with the pipe.
            b.Rod(pipe, new(0.40f, 0.5f, 0), new(0.5f, 0.5f, 0), 0.13f, 18);
            b.Rod(Brass, new(0.45f, 0.5f, 0), new(0.495f, 0.5f, 0), 0.19f, 20);
            b.Rod(pipe, new(0.40f, 0.5f, -0.38f), new(0.40f, 0.5f, 0.38f), 0.09f, 16);
            foreach (int s in new[] { -1, 1 }) b.Rod(Brass, new(0.40f, 0.5f, s * 0.36f), new(0.40f, 0.5f, s * 0.41f), 0.11f, 16);
            if (steam) return;
            for (int x = 0; x < 3; x++)
                for (int z = 0; z < 4; z++)
                {
                    Vector3 at = new(-0.33f + 0.24f * x, casing, -0.33f + 0.22f * z);
                    b.Rod(Iron, at, at + Vector3.Up * 0.20f, 0.062f, 14);
                    Turned(b, Green, at + Vector3.Up * 0.20f, default, 14, (0.08f, 0), (0.08f, 0.04f), (0.03f, 0.07f), (0, 0.07f));
                }
            // The chain that draws the scrapers up and down.
            b.Rod(Steel, new(-0.40f, casing + 0.34f, 0), new(0.24f, casing + 0.34f, 0), 0.014f, 8);
            foreach (float x in new[] { -0.40f, 0.24f }) b.Rod(Steel, new(x, casing, 0), new(x, casing + 0.36f, 0), 0.016f, 8);
        }));
        if (!steam) return model;
        var hot = new StandardMaterial3D { AlbedoColor = new(0.36f, 0.30f, 0.27f), Metallic = 0.6f, Roughness = 0.45f, EmissionEnabled = true, Emission = new(1f, 0.22f, 0.04f) };
        return model.With(Part("Tubes", b =>
        {
            for (int i = 0; i < 5; i++)
            {
                float z = -0.36f + 0.18f * i;
                PropKit.Curve(b, hot, 0.035f, new(-0.34f, casing, z), new(-0.34f, casing + 0.16f, z), new(-0.24f, casing + 0.27f, z), new(0.10f, casing + 0.27f, z), new(0.20f, casing + 0.16f, z), new(0.20f, casing, z));
            }
        }), (_, s, t) => hot.EmissionEnergyMultiplier = 0.9f * s["warm"] * Flicker(t * 0.5f));
    }

    /// <summary>A dial on a post, facing +Z, with a thin pipe to what it reads at -Z. A <see cref="MachineView"/> moves its hand.</summary>
    /// <param name="good">Where the green arc has its middle, as a share of the scale; below 0 there is none.</param>
    public static Node3D Gauge(string word, float good)
    {
        const float high = 0.66f, radius = 0.27f;
        var root = new Node3D { Name = "Gauge" };
        root.AddChild(Part("Body", b =>
        {
            Turned(b, Green, default, default, 24, (0.17f, 0), (0.17f, 0.04f), (0.07f, 0.09f), (0.045f, 0.16f), (0.045f, 0.40f), (0.07f, 0.44f), (0, 0.44f));
            b.Add(Hoop(Brass, 0.075f, 0.03f, 0.025f, 20), new(0, 0.15f, 0));
            Dial(b, new(0, high, 0.08f), radius, good, red: false);
            b.Add(ModelKit.Text(b.Paint(Black, 0.6f), word, radius * 0.26f), new(0, high - radius * 0.52f, 0.106f));
            Pipe(b, Copper, 0.025f, new(0, high, 0.04f), new(0, high, -0.20f), new(0, 0.5f, -0.30f), new(0, 0.5f, -0.5f));
        }));
        root.AddChild(Needle(new(0, high, 0.115f), radius * 0.80f));
        return root;
    }
}
