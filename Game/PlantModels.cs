using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// Models for the machines, gauges and goods of a plant (<see cref="PlantMachines"/>), simple and readable from afar. They fill their
/// footprint and face north (-Z) as the machines of the simulation do, so that every port of a model is where the pipe has to go: half a metre up, in the middle of a cell.
///
/// What moves are child nodes that <see cref="MachineView"/> looks for by name: "Spin" turns about X, "Rod" goes to and fro along X, "Wheel" is a
/// handwheel, "Throw" a lever, "Needle" a hand on a dial, "Level" is scaled upwards, "Glow" lights up, "Skin" glows when it gets too hot, "Swing" is an arm, "Fill" what a box holds.
/// A game replaces any of them by registering a model of its own under the same name afterwards.
/// </summary>
public static class PlantModels
{
    private static readonly Color Iron = new(0.23f, 0.25f, 0.28f), Steel = new(0.60f, 0.64f, 0.69f), Copper = new(0.80f, 0.44f, 0.24f);
    private static readonly Color Brass = new(0.84f, 0.63f, 0.26f), Dark = new(0.10f, 0.10f, 0.12f), Green = new(0.18f, 0.40f, 0.34f);
    private static readonly Color Red = new(0.76f, 0.15f, 0.11f), Cream = new(0.94f, 0.91f, 0.82f), Brick = new(0.58f, 0.28f, 0.21f), Blue = new(0.20f, 0.42f, 0.66f);
    private static readonly Color Yellow = new(0.96f, 0.74f, 0.14f), Wood = new(0.55f, 0.38f, 0.23f), Stone = new(0.50f, 0.50f, 0.52f);

    /// <summary>One colour for each thing that flows: the same on pipes, on the marks of the building cursor and in lists.</summary>
    public static Color ColorOf(string medium) => medium switch
    {
        PlantKit.Steam => new(0.96f, 0.60f, 0.28f), PlantKit.Water => new(0.30f, 0.62f, 1.0f), PlantKit.Rotation => new(0.80f, 0.84f, 0.90f), PlantKit.Power => new(1f, 0.86f, 0.25f),
        PlantKit.Heat => new(1f, 0.36f, 0.20f), "coal" => new(0.42f, 0.40f, 0.46f), "ash" => new(0.68f, 0.66f, 0.64f), "smoke" => new(0.50f, 0.50f, 0.54f), _ => new(0.62f, 0.90f, 0.62f),
    };

    public static void Register(EntityModels models)
    {
        void Machine(string name, Func<Node3D> build) => models.Register(name, Facing(build));
        Machine("firebox", Firebox);
        Machine("boiler", Boiler);
        Machine("tank", Tank);
        Machine("electric_heater", Heater);
        Machine("safety_valve", SafetyValve);
        Machine("whistle", Whistle);
        Machine("coal_hopper", Hopper);
        Machine("ash_pan", AshPan);
        Machine("engine", () => Engine(false));
        Machine("open_engine", () => Engine(true));
        Machine("turbine", Turbine);
        Machine("generator", Generator);
        Machine("clutch", () => Gearbox(null));
        Machine("gearbox_up", () => Gearbox("1:2"));
        Machine("gearbox_down", () => Gearbox("2:1"));
        Machine("well", Well);
        Machine("pump", () => Pump(Green, false));
        Machine("electric_pump", () => Pump(Blue, true));
        Machine("hand_pump", HandPump);
        Machine("tap", Tap);
        Machine("condenser", Condenser);
        Machine("cooling_tower", CoolingTower);
        Machine("steam_valve", () => PlantProps.Valve(Copper, Red, 1.6f));
        Machine("water_valve", () => PlantProps.Valve(Blue, Red));
        Machine("reducing_valve", () => PlantProps.Valve(Copper, Yellow));
        Machine("radiator_valve", () => PlantProps.Valve(Copper, Cream));
        Machine("one_way_valve", () => OneWay(Blue));
        Machine("steam_trap", () => OneWay(Brass));
        Machine("thin_fitting", () => OneWay(Steel));
        Machine("pressure_gauge", () => Dial(Cream, "bar"));
        Machine("tachometer", () => Dial(new(0.80f, 0.88f, 0.95f), "rpm"));
        Machine("power_meter", () => Dial(new(0.98f, 0.90f, 0.62f), "%"));
        Machine("water_glass", () => Glass(new(0.25f, 0.60f, 1f)));
        Machine("thermometer", () => Glass(new(0.92f, 0.18f, 0.12f)));
        Machine("regulator", Regulator);
        Machine("handwheel", Handwheel);
        Machine("lever", Lever);
        Machine("box", Crate);
        Machine("arm", Arm);
        Machine("lathe", Lathe);
        foreach (string good in new[] { "coal", "ash", "iron", "part" })
            models.Register(good, new(_ => Good(good)) { HeldSize = 0.46f });
        foreach (string piece in new[] { PlantSite.Plate, PlantSite.Shard, PlantSite.LostGauge, PlantSite.Ember })
            models.Register(piece, new(_ => Scrap(piece)) { HeldSize = 0.5f });
    }

    /// <summary>
    /// A model that faces north. The node of an <see cref="EntityView"/> turns the other way round than the footprint of a machine, so that east and
    /// west would be swapped; here that is put right. Each machine has a copy of its own, for it glows and moves by itself.
    /// </summary>
    public static EntityModel Facing(Func<Node3D> build) => new(shape =>
    {
        var body = build();
        if (shape.Variant is 1) body.Rotation = new Vector3(0, Mathf.Pi, 0);
        return PropKit.Root("Machine", body);
    }) { Variant = (e, _) => e.Rotation & 1, Shared = false };

    // ---- parts ----

    /// <summary>The end of a pipe that comes out of a machine: from <paramref name="inner"/> to the edge of the cell.</summary>
    private static void Port(ModelBuilder b, Color color, Vector3 inner, Vector3 edge, float radius = PlantProps.PipeRadius)
    {
        var way = (edge - inner).Normalized();
        b.Rod(b.Paint(color, 0.35f), inner, edge, radius, 16);
        b.Rod(b.Paint(Iron, 0.45f), edge - way * 0.07f, edge, radius + 0.07f, 16);
    }

    private static MeshInstance3D Part(string name, Vector3 at, Action<ModelBuilder> make)
    {
        var b = new ModelBuilder();
        make(b);
        var part = b.Build(name);
        part.Position = at;
        return part;
    }

    /// <summary>A part that can light up, with a paint of its own; dark until somebody sets it.</summary>
    private static MeshInstance3D Glow(Color color, Vector3 at, Func<Material, Mesh> make, Vector3 degrees = default, string name = "Glow")
    {
        var paint = new StandardMaterial3D { AlbedoColor = name == "Skin" ? color : color.Darkened(0.65f), Roughness = 0.5f, EmissionEnabled = true, Emission = color, EmissionEnergyMultiplier = 0 };
        return new MeshInstance3D { Name = name, Mesh = make(paint), Position = at, RotationDegrees = degrees };
    }

    private static void Bed(ModelBuilder b, float x, float z, float high = 0.12f) =>
        b.Add(ModelKit.Box(b.Paint(Stone, 0.9f), new(x, high, z), 0.03f), new(0, high / 2, 0));

    private static void Lying(ModelBuilder b, Mesh mesh, Vector3 at) => b.Add(mesh, at, new(0, 0, 90));

    // ---- fire and steam ----

    private static Node3D Firebox()
    {
        var b = new ModelBuilder();
        var brick = b.Paint(Brick, 0.9f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Box(brick, new(1.94f, 0.94f, 1.90f), 0.04f), new(0, 0.47f, 0.02f));
        // It stands on a plate, on which the coal of its first cell may spread.
        b.Add(ModelKit.Box(b.Paint(Iron.Lightened(0.12f), 0.7f), new(2.62f, 0.07f, 2.62f), 0.03f), new(-0.35f, 0.035f, -0.35f));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(b.Paint(Brick.Darkened(0.25f), 0.95f), new(1.955f, 0.02f, 1.915f), 0.04f, 0.005f), new(0, 0.18f + i * 0.2f, 0.02f));
        b.Add(ModelKit.Box(iron, new(1.98f, 0.08f, 1.98f), 0.03f), new(0, 0.95f, 0));
        // The front over its first cell, with the hole where one sees the fire, and the grate below it.
        b.Add(ModelKit.Box(iron, new(0.86f, 0.80f, 0.06f), 0.02f), new(-0.5f, 0.45f, -0.95f));
        foreach (float x in new[] { -0.84f, -0.16f }) b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.05f, 0.62f, 0.05f), 0.015f), new(x, 0.50f, -0.985f));
        for (int i = 0; i < 6; i++) b.Add(ModelKit.Box(b.Paint(Dark, 0.6f), new(0.03f, 0.16f, 0.03f), 0.01f), new(-0.75f + i * 0.1f, 0.14f, -0.985f));
        b.Add(ModelKit.Box(iron, new(0.60f, 0.60f, 0.06f), 0.03f), new(0.5f, 0.45f, -0.95f));
        b.Add(ModelKit.Disc(b.Paint(Steel, 0.3f), 0.09f, 0.05f, 0.01f), new(0.5f, 0.45f, -0.99f), new(90, 0, 0));
        // Where the smoke leaves.
        b.Add(ModelKit.Box(iron, new(0.5f, 0.42f, 0.10f), 0.03f), new(-0.5f, 0.45f, 0.95f));
        var fire = new Color(1f, 0.48f, 0.12f);
        return PropKit.Root("Firebox", b.Build("Body"),
            Glow(fire, new(-0.5f, 0.52f, -0.985f), m => ModelKit.Box(m, new(0.52f, 0.36f, 0.03f), 0.012f)),
            new OmniLight3D { Name = "Light", Position = new(-0.5f, 0.5f, -1.5f), LightColor = fire, OmniRange = 2.8f, LightEnergy = 0, LightSpecular = 0.2f });
    }

    private static Node3D Boiler()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.45f);
        // The skin is a part of its own: it glows when the boiler has run dry.
        for (int i = 0; i < 3; i++)
        {
            b.Add(ModelKit.Box(iron, new(1.99f, 0.86f, 0.09f), 0.045f), new(0, 0.48f, -0.72f + i * 0.72f));
            foreach (float x in new[] { -0.8f, -0.4f, 0f, 0.4f, 0.8f }) b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.035f, 0.025f, 0.035f, 6), new(x, 0.92f, -0.72f + i * 0.72f));
        }
        b.Add(ModelKit.Disc(iron, 0.30f, 0.12f, 0.03f), new(-0.35f, 0.94f, -0.36f));
        b.Add(ModelKit.Disc(b.Paint(Brass, 0.3f), 0.20f, 0.10f, 0.04f), new(-0.35f, 1.02f, -0.36f));
        return PropKit.Root("Boiler", b.Build("Body"), Glow(Green.Lightened(0.10f), new(0, 0.47f, 0), m => ModelKit.Box(m, new(1.94f, 0.92f, 1.94f), 0.30f, 0.26f), name: "Skin"));
    }

    /// <summary>What a boiler is after it has gone up: its floor, with the sides torn open and bent outwards.</summary>
    public static Node3D TornBoiler()
    {
        var b = new ModelBuilder();
        var (burnt, inside, edge) = (b.Paint(new(0.09f, 0.10f, 0.10f), 0.85f), b.Paint(new(0.17f, 0.12f, 0.10f), 0.95f), b.Paint(Steel.Darkened(0.35f), 0.4f));
        b.Add(ModelKit.Box(burnt, new(1.90f, 0.26f, 1.90f), 0.10f), new(0, 0.15f, 0));
        b.Add(ModelKit.Box(inside, new(1.55f, 0.06f, 1.55f), 0.03f), new(0, 0.29f, 0));
        for (int i = 0; i < 12; i++)
        {
            float turn = i * 30 + 7 * (i % 3), high = 0.42f + 0.17f * (i * 5 % 4), lean = 24 + 11 * (i * 7 % 5);
            var stands = new Transform3D(Basis.FromEuler(new(0, Mathf.DegToRad(turn), 0)), Vector3.Up * 0.20f) * new Transform3D(Basis.Identity, Vector3.Back * 0.90f)
                * new Transform3D(Basis.FromEuler(new(Mathf.DegToRad(lean), 0, Mathf.DegToRad(6 * (i % 3 - 1)))), Vector3.Zero);
            b.Place(ModelKit.Box(burnt, new(0.46f, high, 0.045f), 0.015f, taper: 0.45f), stands * new Transform3D(Basis.Identity, Vector3.Up * high / 2));
            b.Place(ModelKit.Box(edge, new(0.20f, 0.035f, 0.05f), 0.01f), stands * new Transform3D(Basis.Identity, Vector3.Up * high));
        }
        var glow = b.Paint(new(1f, 0.38f, 0.10f), 0.8f, 1.8f);
        for (int i = 0; i < 9; i++)
        {
            var at = Vector3.Right.Rotated(Vector3.Up, i * 2.4f) * 0.62f * Mathf.Sqrt(i / 9f) + Vector3.Up * 0.35f;
            b.Add(ModelKit.Box(i % 3 == 0 ? glow : burnt, Vector3.One * (0.15f + 0.02f * (i % 4)), 0.03f), at, new(20 * i, 35 * i, 0));
        }
        return PropKit.Root("Torn", b.Build("Body"));
    }

    /// <summary>What a blast throws about; the middle of it is where it turns around in the air.</summary>
    public static Node3D Scrap(string what)
    {
        var b = new ModelBuilder();
        var burnt = b.Paint(new(0.13f, 0.17f, 0.16f), 0.7f);
        switch (what)
        {
            case PlantSite.Plate: // a sheet of the skin, bent, with rivets along one side
                for (int i = -1; i <= 1; i++) b.Add(ModelKit.Box(i == 1 ? b.Paint(Green.Darkened(0.35f), 0.6f) : burnt, new(0.30f, 0.05f, 0.62f - 0.12f * Mathf.Abs(i)), 0.015f), new(i * 0.27f, 0.10f - 0.07f * Mathf.Abs(i), 0.03f * i), new(0, 0, -26 * i));
                for (int i = -1; i <= 1; i++) b.Add(SoftMesh.Ball(b.Paint(Brass.Darkened(0.2f), 0.4f), 0.035f, 0.03f, 0.035f, 6), new(-0.30f, 0.09f, 0.17f * i));
                break;
            case PlantSite.Shard:
                b.Rod(b.Paint(Copper.Darkened(0.25f), 0.5f), new(-0.32f, 0.09f, 0), new(0.18f, 0.09f, 0), 0.085f, 12);
                b.Rod(burnt, new(0.16f, 0.09f, 0), new(0.34f, 0.14f, 0.09f), 0.075f, 10);
                b.Rod(b.Paint(Iron, 0.5f), new(-0.34f, 0.09f, 0), new(-0.27f, 0.09f, 0), 0.14f, 12);
                break;
            case PlantSite.LostGauge:
                b.Add(ModelKit.Disc(b.Paint(Brass, 0.4f), 0.24f, 0.08f, 0.02f, 20), new(0, 0.05f, 0), new(8, 0, 0));
                b.Add(ModelKit.Disc(b.Paint(Cream.Darkened(0.3f), 0.8f), 0.20f, 0.09f, 0.005f, 20), new(0, 0.05f, 0), new(8, 0, 0));
                b.Rod(b.Paint(Red, 0.5f), new(0, 0.11f, 0), new(0.10f, 0.11f, 0.11f), 0.015f, 6);
                b.Rod(b.Paint(Copper, 0.4f), new(0, 0.05f, -0.22f), new(0.06f, 0.05f, -0.40f), 0.035f, 8);
                break;
            default:
                var glow = b.Paint(new(1f, 0.40f, 0.10f), 0.8f, 2.4f);
                foreach (var (x, z, s) in new[] { (-0.05f, 0f, 0.15f), (0.08f, 0.05f, 0.12f), (0.02f, -0.09f, 0.11f) }) b.Add(ModelKit.Box(s > 0.12f ? b.Paint(Dark, 0.9f) : glow, Vector3.One * s, 0.03f), new(x, s / 2, z), new(15, 60 * x * 10, 10));
                b.Add(SoftMesh.Ball(glow, 0.08f, 0.06f, 0.08f, 8), new(0, 0.10f, 0.02f));
                break;
        }
        return PropKit.Root("Scrap", b.Build("Body"));
    }

    private static Node3D Tank()
    {
        var b = new ModelBuilder();
        var steel = b.Paint(Blue.Darkened(0.15f), 0.5f);
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(steel, new(0.06f, 0.96f, 1f), 0.02f), new(s * 0.47f, 0.48f, 0));
            b.Add(ModelKit.Box(steel, new(1f, 0.96f, 0.06f), 0.02f), new(0, 0.48f, s * 0.47f));
        }
        b.Add(ModelKit.Box(steel, new(0.98f, 0.05f, 0.98f), 0.02f), new(0, 0.03f, 0));
        return PropKit.Root("Tank", b.Build("Body"), Part("Level", new(0, 0.05f, 0), w => w.Add(ModelKit.Box(w.Paint(new Color(0.24f, 0.52f, 0.86f), 0.1f), new(0.90f, 0.88f, 0.90f), 0.02f), new(0, 0.44f, 0))));
    }

    private static Node3D Heater()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Iron, 0.5f), new(0.6f, 0.16f, 0.6f), 0.04f), new(0, 0.08f, 0));
        foreach (float x in new[] { -0.2f, 0.2f }) b.Rod(b.Paint(Cream, 0.4f), new(x, 0.14f, 0), new(x, 0.34f, 0), 0.05f);
        return PropKit.Root("Heater", b.Build("Body"), Glow(new(1f, 0.42f, 0.16f), new(0, 0.36f, 0), m => ModelKit.Ring(m, 0.22f, 0.07f)));
    }

    internal static Node3D SafetyValve()
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.3f);
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.20f, 0.08f, 0.02f), new(0, 0.04f, 0));
        b.Add(ModelKit.Disc(brass, 0.12f, 0.34f, 0.02f), new(0, 0.24f, 0));
        b.Add(SoftMesh.Ball(brass, 0.17f, 0.10f, 0.17f, 14), new(0, 0.42f, 0));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Ring(b.Paint(Steel, 0.3f), 0.08f, 0.03f), new(0, 0.50f + i * 0.05f, 0));
        b.Rod(b.Paint(Red, 0.4f), new(-0.05f, 0.72f, 0), new(0.34f, 0.66f, 0), 0.025f);
        b.Add(SoftMesh.Ball(b.Paint(Red, 0.4f), 0.06f, 0.06f, 0.06f, 10), new(0.36f, 0.66f, 0));
        return b.Build("SafetyValve");
    }

    private static Node3D Whistle()
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.25f);
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.16f, 0.06f, 0.02f), new(0, 0.03f, 0));
        b.Rod(brass, new(0, 0, 0), new(0, 0.34f, 0), 0.05f);
        b.Add(ModelKit.Disc(brass, 0.11f, 0.05f, 0.01f), new(0, 0.34f, 0));
        b.Add(ModelKit.Disc(brass, 0.10f, 0.30f, 0.04f), new(0, 0.58f, 0));
        return b.Build("Whistle");
    }

    private static Node3D Hopper()
    {
        var b = new ModelBuilder();
        var paint = b.Paint(new Color(0.34f, 0.36f, 0.40f), 0.6f);
        // A bin low enough for a belt, and a screw that carries the coal forward and out over the edge.
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(paint, new(0.06f, 0.40f, 0.94f), 0.02f), new(s * 0.44f, 0.20f, 0));
            b.Add(ModelKit.Box(paint, new(0.94f, 0.40f, 0.06f), 0.02f), new(0, 0.20f, s * 0.44f));
        }
        b.Add(ModelKit.Box(b.Paint(Yellow, 0.6f), new(0.98f, 0.05f, 0.98f), 0.02f), new(0, 0.025f, 0));
        b.Rod(b.Paint(Iron, 0.5f), new(0.26f, 0.30f, 0.30f), new(0.26f, 0.62f, -0.50f), 0.11f, 14);
        b.Add(ModelKit.Box(b.Paint(Yellow, 0.5f), new(0.22f, 0.22f, 0.24f), 0.03f), new(0.26f, 0.32f, 0.34f));
        return PropKit.Root("Hopper", b.Build("Body"), Part("Fill", new(0, 0.04f, 0), c => Lumps(c, new(0.09f, 0.09f, 0.11f), 0.40f, 0.36f)));
    }

    private static void Lumps(ModelBuilder b, Color color, float wide, float high)
    {
        var coal = new[] { b.Paint(color, 0.35f), b.Paint(color.Lightened(0.08f), 0.3f) };
        b.Add(ModelKit.Box(coal[0], new(wide * 2, high * 0.8f, wide * 2), 0.03f), new(0, high * 0.4f, 0));
        var dice = new Random(5);
        for (int i = 0; i < 36; i++)
        {
            float size = 0.10f + 0.07f * (float)dice.NextDouble();
            b.Add(ModelKit.Box(coal[i % 2], new Vector3(1, 0.8f, 0.9f) * size, size * 0.2f),
                new((i % 6 - 2.5f) / 3 * wide, high * 0.82f + 0.05f * (float)dice.NextDouble(), (i / 6 - 2.5f) / 3 * wide), new(dice.Next(90), dice.Next(90), dice.Next(90)));
        }
    }

    private static Node3D AshPan()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron.Lightened(0.08f), 0.6f);
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(iron, new(0.05f, 0.22f, 0.84f), 0.02f), new(s * 0.40f, 0.11f, 0));
            b.Add(ModelKit.Box(iron, new(0.84f, 0.22f, 0.05f), 0.02f), new(0, 0.11f, s * 0.40f));
        }
        b.Add(ModelKit.Box(iron, new(0.84f, 0.04f, 0.84f), 0.02f), new(0, 0.02f, 0));
        b.Rod(b.Paint(Brass, 0.3f), new(-0.18f, 0.20f, -0.46f), new(0.18f, 0.20f, -0.46f), 0.025f);
        return PropKit.Root("AshPan", b.Build("Body"), Part("Fill", new(0, 0.03f, 0), a => a.Add(ModelKit.Box(a.Paint(new Color(0.62f, 0.60f, 0.58f), 0.95f), new(0.74f, 0.20f, 0.74f), 0.06f, taper: 0.8f), new(0, 0.10f, 0))));
    }

    // ---- power ----

    private static Node3D Engine(bool open)
    {
        var b = new ModelBuilder();
        var green = b.Paint(Green, 0.4f);
        var iron = b.Paint(Iron, 0.5f);
        var brass = b.Paint(Brass, 0.3f);
        Bed(b, 1.96f, 0.92f);
        Port(b, Copper, new(-0.80f, 0.5f, 0), new(-1f, 0.5f, 0));
        Lying(b, ModelKit.Disc(green, 0.30f, 0.62f, 0.03f, 24), new(-0.56f, 0.5f, 0));
        foreach (float x in new[] { -0.87f, -0.25f }) Lying(b, ModelKit.Disc(iron, 0.34f, 0.07f, 0.02f, 24), new(x, 0.5f, 0));
        foreach (float x in new[] { -0.70f, -0.42f }) Lying(b, ModelKit.Disc(brass, 0.31f, 0.04f, 0.01f, 24), new(x, 0.5f, 0));
        b.Add(ModelKit.Box(iron, new(0.60f, 0.20f, 0.44f), 0.03f), new(-0.56f, 0.20f, 0));
        // What is left of the steam goes up from the first cell.
        b.Rod(b.Paint(Copper, 0.35f), new(-0.5f, 0.75f, 0), new(-0.5f, open ? 1.45f : 1f, 0), open ? 0.12f : PlantProps.PipeRadius, 16);
        b.Rod(iron, new(-0.5f, open ? 1.40f : 0.93f, 0), new(-0.5f, open ? 1.48f : 1f, 0), open ? 0.16f : PlantProps.PipeRadius + 0.07f, 16);
        // Guides of the rod, bearings of the shaft.
        foreach (float z in new[] { -0.12f, 0.12f }) b.Rod(b.Paint(Steel, 0.3f), new(-0.22f, 0.5f, z), new(0.30f, 0.5f, z), 0.025f);
        foreach (float x in new[] { 0.32f, 0.86f }) b.Add(ModelKit.Box(iron, new(0.12f, 0.46f, 0.26f), 0.03f, taper: 0.7f), new(x, 0.33f, 0));
        return PropKit.Root("Engine", b.Build("Body"),
            Part("Rod", new(0.02f, 0.5f, 0), r =>
            {
                r.Rod(r.Paint(Steel, 0.25f), new(-0.24f, 0, 0), new(0.14f, 0, 0), 0.04f);
                r.Add(ModelKit.Box(r.Paint(Brass, 0.3f), new(0.14f, 0.16f, 0.32f), 0.02f), new(0.04f, 0, 0));
            }),
            Part("Spin", new(0.62f, 0.5f, 0), w => Flywheel(w, 0.46f)));
    }

    /// <summary>Of bare iron: red is only what a hand can turn.</summary>
    private static void Flywheel(ModelBuilder b, float radius)
    {
        var iron = b.Paint(Steel.Darkened(0.42f), 0.4f);
        Lying(b, ModelKit.Ring(iron, radius - 0.05f, 0.11f), default);
        Lying(b, ModelKit.Disc(iron, 0.10f, 0.18f, 0.02f), default);
        for (int i = 0; i < 5; i++) b.Rod(i == 0 ? b.Paint(Cream, 0.5f) : iron, default, Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 5) * (radius - 0.06f), 0.032f, 6);
        b.Rod(b.Paint(Steel, 0.25f), new(-0.32f, 0, 0), new(0.38f, 0, 0), 0.06f, 12);
    }

    private static Node3D Turbine()
    {
        var b = new ModelBuilder();
        var green = b.Paint(Green, 0.4f);
        var iron = b.Paint(Iron, 0.5f);
        Bed(b, 2.96f, 0.96f, 0.16f);
        b.Add(ModelKit.Box(b.Paint(Yellow, 0.7f), new(2.97f, 0.04f, 0.97f), 0.03f), new(0, 0.13f, 0));
        Port(b, Copper, new(-1.32f, 0.5f, 0), new(-1.5f, 0.5f, 0));
        b.Add(SoftMesh.Loft(green, new Ring[] { new(0, 0.24f, 0.24f), new(0.10f, 0.30f, 0.30f), new(0.9f, 0.36f, 0.36f), new(1.7f, 0.46f, 0.46f), new(1.85f, 0.47f, 0.47f), new(1.95f, 0.28f, 0.28f) }, 28), new(-1.38f, 0.5f, 0), new(0, 0, -90));
        foreach (var (x, r) in new[] { (-1.22f, 0.35f), (-0.62f, 0.39f), (0.02f, 0.45f) }) Lying(b, ModelKit.Disc(iron, r + 0.02f, 0.06f, 0.02f, 28), new(x, 0.5f, 0));
        b.Rod(b.Paint(Copper, 0.35f), new(-1f, 0.72f, 0), new(-1f, 1f, 0), PlantProps.PipeRadius, 16);
        b.Rod(iron, new(-1f, 0.93f, 0), new(-1f, 1f, 0), PlantProps.PipeRadius + 0.07f, 16);
        foreach (float x in new[] { 0.72f, 1.36f }) b.Add(ModelKit.Box(iron, new(0.14f, 0.52f, 0.34f), 0.03f, taper: 0.7f), new(x, 0.38f, 0));
        return PropKit.Root("Turbine", b.Build("Body"), Part("Spin", new(1.04f, 0.5f, 0), s =>
        {
            s.Rod(s.Paint(Steel, 0.25f), new(-0.5f, 0, 0), new(0.46f, 0, 0), 0.07f, 12);
            Lying(s, ModelKit.Disc(s.Paint(Steel.Darkened(0.42f), 0.4f), 0.24f, 0.14f, 0.03f, 24), default);
            for (int i = 0; i < 6; i++) Lying(s, ModelKit.Disc(s.Paint(i == 0 ? Cream : Brass, 0.3f), 0.035f, 0.19f, 0.01f, 8), Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * 0.17f);
        }));
    }

    private static Node3D Generator()
    {
        var b = new ModelBuilder();
        var paint = b.Paint(new Color(0.28f, 0.38f, 0.52f), 0.45f);
        var iron = b.Paint(Iron, 0.5f);
        Bed(b, 0.92f, 0.92f);
        Lying(b, ModelKit.Disc(paint, 0.34f, 0.62f, 0.04f, 28), new(0, 0.5f, 0));
        for (int i = 0; i < 5; i++) Lying(b, ModelKit.Disc(paint, 0.38f, 0.04f, 0.012f, 28), new(-0.24f + i * 0.12f, 0.5f, 0));
        b.Add(ModelKit.Box(iron, new(0.60f, 0.24f, 0.60f), 0.03f), new(0, 0.22f, 0));
        b.Add(ModelKit.Box(iron, new(0.34f, 0.18f, 0.30f), 0.03f), new(0, 0.92f, 0));
        return PropKit.Root("Generator", b.Build("Body"),
            Part("Spin", new(-0.42f, 0.5f, 0), s =>
            {
                Lying(s, ModelKit.Disc(s.Paint(Steel, 0.3f), 0.18f, 0.09f, 0.02f), default);
                s.Add(ModelKit.Box(s.Paint(Cream, 0.4f), new(0.10f, 0.12f, 0.05f), 0.01f), new(0, 0.13f, 0));
            }),
            Glow(new(1f, 0.86f, 0.30f), new(0, 1.05f, 0), m => SoftMesh.Ball(m, 0.09f, 0.10f, 0.09f, 12)));
    }

    private static Node3D Gearbox(string? ratio)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron.Lightened(0.06f), 0.5f);
        Bed(b, 0.84f, 0.80f);
        b.Add(ModelKit.Box(iron, new(0.52f, 0.66f, 0.62f), 0.06f), new(0, 0.44f, 0));
        foreach (float x in new[] { -0.30f, 0.30f }) Lying(b, ModelKit.Disc(b.Paint(ratio == null ? Steel : Brass, 0.35f), 0.17f, 0.10f, 0.02f), new(x, 0.5f, 0));
        foreach (float x in new[] { -0.42f, 0.42f }) b.Rod(b.Paint(Steel, 0.25f), new(x - 0.08f, 0.5f, 0), new(x + 0.08f, 0.5f, 0), 0.06f, 12);
        if (ratio != null) b.Add(ModelKit.Text(b.Paint(Yellow, 0.6f), ratio, 0.16f), new(0, 0.80f, 0), new(-90, 180, 0));
        else b.Rod(b.Paint(Red, 0.4f), new(0, 0.74f, 0), new(0.12f, 1.08f, 0), 0.03f);
        return b.Build("Gearbox");
    }

    // ---- water ----

    private static Node3D Pump(Color color, bool electric)
    {
        var b = new ModelBuilder();
        var paint = b.Paint(color, 0.4f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Box(iron, new(0.70f, 0.08f, 0.66f), 0.03f), new(0, 0.04f, 0));
        foreach (float x in new[] { -1f, 1f }) Port(b, Blue, new(x * 0.18f, 0.5f, 0), new(x * 0.5f, 0.5f, 0));
        b.Add(ModelKit.Disc(paint, 0.31f, 0.34f, 0.06f, 28), new(0, 0.5f, -0.06f), new(90, 0, 0));
        b.Add(ModelKit.Disc(b.Paint(Brass, 0.3f), 0.09f, 0.40f, 0.02f), new(0, 0.5f, -0.07f), new(90, 0, 0));
        b.Add(ModelKit.Box(iron, new(0.30f, 0.24f, 0.36f), 0.03f), new(0, 0.18f, 0));
        if (electric)
        {
            b.Add(ModelKit.Disc(b.Paint(Yellow, 0.5f), 0.19f, 0.34f, 0.04f, 20), new(0, 0.5f, 0.28f), new(90, 0, 0));
            for (int i = 0; i < 3; i++) b.Add(ModelKit.Disc(b.Paint(Yellow.Darkened(0.2f), 0.5f), 0.21f, 0.03f, 0.01f, 20), new(0, 0.5f, 0.20f + i * 0.08f), new(90, 0, 0));
        }
        return PropKit.Root("Pump", b.Build("Body"), Glow(new(0.45f, 1f, 0.50f), new(0, 0.84f, -0.06f), m => SoftMesh.Ball(m, 0.06f, 0.06f, 0.06f, 10)));
    }

    private static Node3D HandPump()
    {
        var b = new ModelBuilder();
        var red = b.Paint(Red, 0.4f);
        foreach (float x in new[] { -1f, 1f }) Port(b, Blue, new(x * 0.10f, 0.5f, 0), new(x * 0.5f, 0.5f, 0));
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.22f, 0.06f, 0.02f), new(0, 0.03f, 0));
        b.Add(ModelKit.Disc(red, 0.15f, 0.90f, 0.03f), new(0, 0.48f, 0));
        b.Rod(b.Paint(Steel, 0.3f), new(0, 0.9f, 0), new(0, 1.12f, 0), 0.03f);
        b.Rod(red, new(0, 1.08f, -0.08f), new(0, 0.86f, 0.44f), 0.03f);
        return b.Build("HandPump");
    }

    private static Node3D Well()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Ring(b.Paint(Stone, 0.9f), 0.36f, 0.16f), new(0, 0.06f, 0));
        b.Rod(b.Paint(Blue, 0.35f), new(0, -0.6f, 0), new(0, 0.5f, 0), 0.13f, 16);
        b.Add(ModelKit.Disc(b.Paint(Blue, 0.4f), 0.26f, 0.32f, 0.05f, 24), new(0, 0.44f, 0));
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.29f, 0.05f, 0.015f, 24), new(0, 0.30f, 0));
        b.Add(ModelKit.Disc(b.Paint(Yellow, 0.5f), 0.15f, 0.26f, 0.05f, 20), new(0, 0.72f, 0));
        return PropKit.Root("Well", b.Build("Body"), Glow(new(0.45f, 1f, 0.50f), new(0, 0.88f, 0), m => SoftMesh.Ball(m, 0.06f, 0.06f, 0.06f, 10)));
    }

    private static Node3D Tap()
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.3f);
        b.Add(SoftMesh.Ball(brass, 0.13f, 0.13f, 0.13f, 14), new(0, 0.5f, 0));
        PropKit.Curve(b, brass, 0.07f, new(0, 0.5f, 0), new(0, 0.54f, -0.24f), new(0, 0.50f, -0.40f), new(0, 0.34f, -0.44f));
        return PropKit.Root("Tap", b.Build("Body"), Part("Wheel", new(0, 0.74f, 0), w => Wheel(w, Red, 0.13f)));
    }

    private static void Wheel(ModelBuilder b, Color color, float radius)
    {
        var paint = b.Paint(color, 0.4f);
        b.Add(ModelKit.Ring(paint, radius, 0.04f));
        b.Rod(b.Paint(Brass, 0.3f), new(0, -0.22f, 0), new(0, 0.02f, 0), 0.028f);
        for (int i = 0; i < 4; i++) b.Rod(paint, default, Vector3.Right.Rotated(Vector3.Up, i * Mathf.Pi / 2) * radius, 0.017f, 6);
    }

    private static Node3D Condenser()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.5f);
        Bed(b, 1.80f, 0.80f, 0.08f);
        Port(b, Copper, new(-0.80f, 0.5f, 0), new(-1f, 0.5f, 0));
        Port(b, Blue, new(0.80f, 0.5f, 0), new(1f, 0.5f, 0));
        Lying(b, ModelKit.Disc(b.Paint(Copper, 0.35f), 0.38f, 0.84f, 0.03f, 28), new(-0.42f, 0.5f, 0));
        Lying(b, ModelKit.Disc(b.Paint(Blue, 0.35f), 0.38f, 0.84f, 0.03f, 28), new(0.42f, 0.5f, 0));
        foreach (float x in new[] { -0.84f, 0f, 0.84f }) Lying(b, ModelKit.Disc(iron, 0.43f, 0.07f, 0.02f, 28), new(x, 0.5f, 0));
        foreach (float x in new[] { -0.45f, 0.45f }) b.Add(ModelKit.Box(iron, new(0.14f, 0.20f, 0.62f), 0.03f), new(x, 0.14f, 0));
        return b.Build("Condenser");
    }

    private static Node3D CoolingTower()
    {
        var b = new ModelBuilder();
        var shell = b.Paint(new Color(0.74f, 0.73f, 0.70f), 0.9f);
        // Pipes come in and go out in its first row.
        foreach (float x in new[] { -1f, 1f }) Port(b, Blue, new(x * 0.6f, 0.5f, -0.5f), new(x, 0.5f, -0.5f));
        b.Add(ModelKit.Disc(b.Paint(Stone, 0.9f), 0.98f, 0.14f, 0.03f, 32), new(0, 0.07f, 0));
        for (int i = 0; i < 12; i++)
        {
            var way = Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 12);
            b.Rod(b.Paint(Stone, 0.9f), way * 0.88f + new Vector3(0, 0.10f, 0), way * 0.84f + new Vector3(0, 0.44f, 0), 0.04f, 6);
        }
        b.Add(ModelKit.Disc(b.Paint(new Color(0.26f, 0.52f, 0.80f), 0.15f), 0.82f, 0.05f, 0.01f, 32), new(0, 0.20f, 0));
        b.Add(SoftMesh.Loft(shell, new Ring[] { new(0, 0.90f, 0.90f), new(0.5f, 0.74f, 0.74f), new(1.0f, 0.64f, 0.64f), new(1.35f, 0.64f, 0.64f), new(1.56f, 0.70f, 0.70f) }, 32), new(0, 0.42f, 0));
        b.Add(ModelKit.Ring(shell, 0.66f, 0.10f), new(0, 1.98f, 0));
        b.Add(ModelKit.Disc(b.Paint(Dark, 0.95f), 0.62f, 0.03f, 0.005f, 32), new(0, 1.985f, 0));
        return b.Build("CoolingTower");
    }

    /// <summary>What sits in a line of pipe and has no wheel: an arrow says which way it lets through.</summary>
    private static Node3D OneWay(Color color)
    {
        var b = new ModelBuilder();
        foreach (float x in new[] { -1f, 1f }) Port(b, color, new(x * 0.1f, 0.5f, 0), new(x * 0.5f, 0.5f, 0));
        b.Add(ModelKit.Box(b.Paint(Iron, 0.45f), new(0.46f, 0.40f, 0.40f), 0.08f), new(0, 0.5f, 0));
        var white = b.Paint(Cream, 0.6f);
        b.Add(ModelKit.Box(white, new(0.20f, 0.02f, 0.06f), 0.01f), new(-0.06f, 0.71f, 0));
        foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(white, new(0.17f, 0.02f, 0.05f), 0.01f), new(0.07f, 0.71f, s * 0.05f), new(0, s * 45, 0));
        return b.Build("OneWay");
    }

    // ---- gauges and what sets things ----

    /// <summary>How far a needle goes to either side, in degrees.</summary>
    public const float DialReach = 130;

    /// <summary>A dial with its back to what it reads (ahead of it), leaning back so that one reads it from above.</summary>
    private static Node3D Dial(Color face, string unit)
    {
        const float r = 0.36f;
        var b = new ModelBuilder();
        b.Rod(b.Paint(Copper, 0.35f), new(0, 0.5f, -0.05f), new(0, 0.5f, -0.5f), 0.05f, 10);
        var body = b.Build("Body");
        var d = new ModelBuilder();
        d.Add(ModelKit.Disc(d.Paint(Brass, 0.3f), r, 0.10f, 0.03f, 28), default, new(90, 0, 0));
        d.Add(ModelKit.Disc(d.Paint(face, 0.6f), r * 0.88f, 0.11f, 0.005f, 28), default, new(90, 0, 0));
        for (int i = 0; i <= 8; i++)
        {
            float turn = Mathf.Lerp(DialReach, -DialReach, i / 8f);
            d.Add(ModelKit.Box(d.Paint(i >= 6 ? Red : Dark, 0.6f), new(0.032f, 0.075f, 0.01f), 0.002f), Vector3.Up.Rotated(Vector3.Back, Mathf.DegToRad(turn)) * r * 0.70f + Vector3.Back * 0.058f, new(0, 0, turn));
        }
        d.Add(ModelKit.Text(d.Paint(Dark, 0.6f), unit, 0.085f), new(0, -r * 0.48f, 0.05f));
        var dial = d.Build("Dial");
        dial.Position = new(0, 0.54f, 0.02f);
        dial.RotationDegrees = new(-32, 0, 0);
        var needle = Part("Needle", new(0, 0, 0.068f), n =>
        {
            n.Rod(n.Paint(Red, 0.5f), new(0, -0.06f, 0), new(0, r * 0.66f, 0), 0.017f, 6);
            n.Add(SoftMesh.Ball(n.Paint(Dark), 0.04f, 0.04f, 0.02f, 8));
        });
        dial.AddChild(needle);
        return PropKit.Root("Dial", body, dial);
    }

    private static Node3D Glass(Color liquid)
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.3f);
        b.Rod(b.Paint(Copper, 0.35f), new(0, 0.5f, 0), new(0, 0.5f, -0.5f), 0.05f, 10);
        b.Add(ModelKit.Box(b.Paint(Cream, 0.6f), new(0.34f, 0.80f, 0.05f), 0.02f), new(0, 0.52f, 0));
        foreach (float y in new[] { 0.13f, 0.91f }) b.Add(ModelKit.Disc(brass, 0.10f, 0.09f, 0.02f), new(0, y, 0.10f));
        for (int i = 0; i <= 5; i++) b.Add(ModelKit.Box(b.Paint(i is 0 or 5 ? Red : Dark, 0.6f), new(0.07f, 0.018f, 0.01f), 0.002f), new(0.12f, 0.20f + i * 0.13f, 0.03f));
        var paint = new StandardMaterial3D { AlbedoColor = liquid, Roughness = 0.15f, EmissionEnabled = true, Emission = liquid, EmissionEnergyMultiplier = 0.35f };
        var level = new MeshInstance3D { Name = "Level", Mesh = ModelKit.Disc(paint, 0.055f, 1, 0.002f, 12) };
        // It is scaled from its foot.
        var foot = new Node3D { Name = "Level", Position = new(0, 0.18f, 0.10f) };
        level.Name = "Liquid";
        level.Position = new(0, 0.5f, 0);
        foot.AddChild(level);
        return PropKit.Root("Glass", b.Build("Body"), foot);
    }

    private static Node3D Regulator()
    {
        var b = new ModelBuilder();
        b.Rod(b.Paint(Iron, 0.5f), new(0, 0, 0), new(0, 0.3f, 0), 0.06f);
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.20f, 0.05f, 0.02f), new(0, 0.025f, 0));
        b.Add(ModelKit.Box(b.Paint(Green, 0.45f), new(0.62f, 0.56f, 0.30f), 0.05f), new(0, 0.56f, 0));
        b.Add(ModelKit.Disc(b.Paint(Cream, 0.6f), 0.17f, 0.32f, 0.01f, 24), new(-0.10f, 0.58f, 0), new(90, 0, 0));
        // Seen from both sides: the arm of the governor shows how far it holds its valve open.
        return PropKit.Root("Regulator", b.Build("Body"),
            Part("Needle", new(-0.10f, 0.58f, 0), n => { foreach (int s in new[] { -1, 1 }) n.Rod(n.Paint(Red, 0.5f), new(0, -0.03f, s * 0.17f), new(0, 0.13f, s * 0.17f), 0.016f, 6); }),
            Glow(new(0.45f, 1f, 0.50f), new(0.20f, 0.88f, 0), m => SoftMesh.Ball(m, 0.07f, 0.07f, 0.07f, 12)));
    }

    private static Node3D Handwheel()
    {
        var b = new ModelBuilder();
        b.Rod(b.Paint(Iron, 0.5f), new(0, 0, 0), new(0, 0.7f, 0), 0.06f);
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.22f, 0.06f, 0.02f), new(0, 0.03f, 0));
        return PropKit.Root("Handwheel", b.Build("Body"), Part("Wheel", new(0, 0.80f, 0), w => Wheel(w, Red, 0.30f)));
    }

    private static Node3D Lever()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Iron, 0.5f), new(0.30f, 0.34f, 0.44f), 0.04f), new(0, 0.17f, 0));
        var arm = Part("Throw", new(0, 0.30f, 0), l =>
        {
            l.Rod(l.Paint(Steel, 0.3f), default, new(0, 0.55f, 0), 0.035f);
            l.Add(SoftMesh.Ball(l.Paint(Red, 0.4f), 0.08f, 0.08f, 0.08f, 12), new(0, 0.58f, 0));
        });
        return PropKit.Root("Lever", b.Build("Body"), arm);
    }

    // ---- goods ----

    private static Node3D Crate()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.8f);
        var trim = b.Paint(Wood.Darkened(0.25f), 0.8f);
        foreach (int s in new[] { -1, 1 })
        {
            for (int i = 0; i < 3; i++)
            {
                b.Add(ModelKit.Box(wood, new(0.05f, 0.19f, 0.86f), 0.015f), new(s * 0.42f, 0.13f + i * 0.21f, 0));
                b.Add(ModelKit.Box(wood, new(0.86f, 0.19f, 0.05f), 0.015f), new(0, 0.13f + i * 0.21f, s * 0.42f));
            }
            foreach (int t in new[] { -1, 1 }) b.Add(ModelKit.Box(trim, new(0.10f, 0.68f, 0.10f), 0.02f), new(s * 0.42f, 0.34f, t * 0.42f));
        }
        b.Add(ModelKit.Box(trim, new(0.86f, 0.05f, 0.86f), 0.02f), new(0, 0.03f, 0));
        var paint = new StandardMaterial3D { AlbedoColor = Wood, Roughness = 0.7f };
        var heap = new ModelBuilder();
        var rng = new Random(3);
        heap.Add(ModelKit.Box(paint, new(0.78f, 0.50f, 0.78f), 0.02f), new(0, 0.25f, 0));
        for (int i = 0; i < 25; i++) heap.Add(ModelKit.Box(paint, new(0.17f, 0.11f, 0.13f), 0.02f), new((i % 5 - 2) * 0.155f, 0.50f + 0.03f * (float)rng.NextDouble(), (i / 5 - 2) * 0.155f), new(rng.Next(-20, 20), rng.Next(180), rng.Next(-20, 20)));
        var fill = heap.Build("Fill");
        fill.Position = new(0, 0.05f, 0);
        return PropKit.Root("Crate", b.Build("Body"), fill);
    }

    /// <summary>It takes from behind (+Z) and puts down in front; "Swing" at 0 is behind.</summary>
    private static Node3D Arm()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Disc(b.Paint(Iron, 0.5f), 0.36f, 0.12f, 0.03f, 24), new(0, 0.06f, 0));
        b.Add(ModelKit.Disc(b.Paint(Yellow, 0.5f), 0.20f, 0.44f, 0.04f, 20), new(0, 0.32f, 0));
        var swing = Part("Swing", default, a =>
        {
            var yellow = a.Paint(Yellow, 0.5f);
            a.Add(SoftMesh.Ball(a.Paint(Iron, 0.5f), 0.17f, 0.15f, 0.17f, 14), new(0, 0.58f, 0));
            a.Rod(yellow, new(0, 0.58f, 0), new(0, 1.10f, 0.42f), 0.075f, 10);
            a.Add(SoftMesh.Ball(a.Paint(Iron, 0.5f), 0.11f, 0.11f, 0.11f, 12), new(0, 1.10f, 0.42f));
            a.Rod(yellow, new(0, 1.10f, 0.42f), new(0, 0.92f, 0.95f), 0.06f, 10);
            foreach (float x in new[] { -0.12f, 0.12f }) a.Rod(a.Paint(Iron, 0.5f), new(x * 0.4f, 0.90f, 0.95f), new(x, 0.70f, 0.95f), 0.025f, 6);
        });
        swing.AddChild(new Node3D { Name = "Load", Position = new(0, 0.50f, 0.95f) });
        return PropKit.Root("Arm", b.Build("Body"), swing);
    }

    private static Node3D Lathe()
    {
        var b = new ModelBuilder();
        var paint = b.Paint(new Color(0.36f, 0.48f, 0.42f), 0.45f);
        var steel = b.Paint(Steel, 0.3f);
        foreach (float x in new[] { -0.62f, 0.62f }) b.Add(ModelKit.Box(paint, new(0.46f, 0.42f, 0.66f), 0.04f), new(x, 0.21f, 0));
        b.Add(ModelKit.Box(paint, new(1.86f, 0.12f, 0.72f), 0.03f), new(0, 0.47f, 0));
        foreach (float z in new[] { -0.16f, 0.16f }) b.Add(ModelKit.Box(steel, new(1.30f, 0.05f, 0.07f), 0.01f), new(0.24f, 0.55f, z));
        b.Add(ModelKit.Box(paint, new(0.46f, 0.52f, 0.60f), 0.05f), new(-0.66f, 0.78f, 0));
        b.Add(ModelKit.Box(paint, new(0.24f, 0.34f, 0.34f), 0.04f), new(0.74f, 0.70f, 0));
        b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.20f, 0.14f, 0.40f), 0.02f), new(0.16f, 0.64f, -0.06f));
        return PropKit.Root("Lathe", b.Build("Body"),
            Part("Spin", new(-0.36f, 0.82f, 0), s =>
            {
                Lying(s, ModelKit.Disc(s.Paint(Iron, 0.4f), 0.17f, 0.12f, 0.02f), default);
                s.Add(ModelKit.Box(s.Paint(Cream, 0.4f), new(0.13f, 0.06f, 0.06f), 0.01f), new(0, 0.15f, 0));
                s.Rod(s.Paint(Steel, 0.2f), default, new(0.98f, 0, 0), 0.055f, 12);
            }),
            Glow(new(1f, 0.90f, 0.62f), new(-0.66f, 1.08f, 0), m => SoftMesh.Ball(m, 0.07f, 0.07f, 0.07f, 12)));
    }

    /// <summary>A handful of goods, about 0.4 wide, that lies on a belt or in a hand. Names it does not know become small crates.</summary>
    public static MeshInstance3D Good(string name)
    {
        var b = new ModelBuilder();
        switch (name)
        {
            case "coal":
            case "ash":
                var color = name == "coal" ? new Color(0.10f, 0.10f, 0.12f) : new Color(0.62f, 0.60f, 0.58f);
                foreach (var (x, z, s) in new[] { (-0.08f, -0.05f, 0.19f), (0.09f, -0.04f, 0.16f), (0.01f, 0.09f, 0.18f), (0.01f, 0.0f, 0.15f) })
                    b.Add(ModelKit.Box(b.Paint(s > 0.17f ? color.Lightened(0.07f) : color, name == "coal" ? 0.3f : 0.95f), new Vector3(1, 0.85f, 0.95f) * s, s * 0.22f), new(x, s == 0.15f ? 0.20f : 0.08f, z), new(18 * x * 10, 70 * z * 10, 14));
                break;
            case "iron":
                foreach (var (x, y) in new[] { (-0.10f, 0.05f), (0.10f, 0.05f), (0f, 0.15f) }) b.Add(ModelKit.Box(b.Paint(Steel, 0.3f), new(0.17f, 0.09f, 0.36f), 0.02f, taper: 0.8f), new(x, y, 0));
                break;
            case "part":
                b.Add(ModelKit.Disc(b.Paint(Brass, 0.3f), 0.14f, 0.09f, 0.015f), new(0, 0.05f, 0));
                b.Add(ModelKit.Disc(b.Paint(Iron, 0.4f), 0.05f, 0.12f, 0.01f), new(0, 0.06f, 0));
                for (int i = 0; i < 8; i++) b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.07f, 0.09f, 0.055f), 0.01f), Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 8) * 0.15f + new Vector3(0, 0.05f, 0), new(0, i * 45, 0));
                break;
            default:
                b.Add(ModelKit.Box(b.Paint(Wood, 0.8f), new(0.30f, 0.26f, 0.30f), 0.03f), new(0, 0.13f, 0));
                break;
        }
        return b.Build("Good");
    }

    /// <summary>What a heap of some goods looks like in a box.</summary>
    public static Color HeapColor(string good) => good switch { "coal" => new(0.11f, 0.11f, 0.13f), "ash" => new(0.62f, 0.60f, 0.58f), "iron" => Steel, "part" => Brass, _ => Wood };
}
