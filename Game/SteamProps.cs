using System;
using System.Collections.Generic;
using Godot;
using static PropKit;
using static SteamModel;

/// <summary>
/// Steam plant of 1870 to 1900 in enamelled iron, brass and brick: dark and warm. Every model stands on the ground in the middle of its footprint
/// and faces +Z, where the person in charge of it stands; shafts lie along X. Sizes in metres, one cell is one metre. All are
/// <see cref="SteamModel"/>s and move when shown some <see cref="SteamSigns"/>.
/// </summary>
public static partial class SteamProps
{
    /// <summary>Pipes for <see cref="PipeView.Create"/> that leave the eye to the fires: dark copper, petrol blue, bottle green, with brass where they meet.</summary>
    public static IReadOnlyDictionary<string, PipeLook> Pipes { get; } = new Dictionary<string, PipeLook>
    {
        ["steam_pipe"] = new(new(0.40f, 0.21f, 0.135f), 0.13f) { Flange = 0.19f, FlangeColor = new(0.62f, 0.43f, 0.18f), Glow = 0.10f },
        ["wrapped_steam_pipe"] = new(new(0.50f, 0.42f, 0.32f), 0.17f) { Flange = 0, Rings = 2, RingRadius = 0.18f, FlangeColor = new(0.62f, 0.43f, 0.18f), Glow = 0.03f },
        ["water_pipe"] = new(new(0.10f, 0.20f, 0.27f), 0.085f) { Flange = 0.135f, FlangeColor = new(0.62f, 0.43f, 0.18f) },
        ["thin_water_pipe"] = new(new(0.12f, 0.24f, 0.31f), 0.05f) { Flange = 0.08f, FlangeColor = new(0.62f, 0.43f, 0.18f) },
        ["exhaust_pipe"] = new(new(0.075f, 0.19f, 0.15f), 0.30f) { Flange = 0.37f, FlangeColor = new(0.62f, 0.43f, 0.18f), Glow = 0.03f },
        // Harder steel for more pressure: dark, with thick bolted rings.
        ["steel_steam_pipe"] = new(new(0.20f, 0.20f, 0.22f), 0.14f) { Flange = 0.23f, FlangeColor = new(0.42f, 0.42f, 0.45f), Glow = 0.08f },
        ["flue"] = new(BrickTone, 0.44f) { Flange = 0, Meshes = FlueMeshes },
        ["shaft"] = new(new(0.30f, 0.32f, 0.34f), 0.105f) { Flange = 0.155f, FlangeColor = Oxblood, Winding = new(0.68f, 0.62f, 0.48f), Glow = 0, Stands = ShaftStands },
    };

    /// <summary>
    /// Puts the models that exist so far under the names of the machines they are, after <see cref="PlantModels.Register"/>; a <see cref="SteamView"/> moves them.
    /// </summary>
    /// <param name="pumpFeeds">The steam pump of the game takes its steam from the boiler it feeds, at its right side, and not from a pipe behind it.</param>
    public static void Register(EntityModels models, bool pumpFeeds = false)
    {
        void Machine(string name, Func<Node3D> build) => models.Register(name, PlantModels.Facing(build));
        // In the simulation the ashes come out in front, at -Z; the doors of these are at +Z.
        Machine("firebox", () => Turned(OldFirebox()));
        Machine("boiler", () => Turned(OldBoiler()));
        Machine("water_glass", WaterGauge);
        Machine("small_engine", OldEngine);
        Machine("slide_engine", SlideEngine);
        Machine("steam_pump", () => SteamPump(pumpFeeds));
        Machine("steam_valve", StopValve);
        Machine("condensing_engine", CondensingEngine);
        Machine("condensing_turbine", CondensingTurbine);
        Machine("surface_condenser", SurfaceCondenser);
        Machine("air_pump", () => AirPump(false));
        Machine("electric_air_pump", () => AirPump(true));
        Machine("town_main", TownMain);
        Machine("exhaust_heater", ExhaustHeater);
        Machine("steam_trap", SteamTrap);
        // The boilers and engines of later years.
        Machine("cornish_boiler", () => Turned(MillBoiler(1, plant: true)));
        Machine("lancashire_boiler", () => Turned(MillBoiler(2, plant: true)));
        Machine("water_tube_boiler", () => Turned(TubeBoiler()));
        Machine("mill_engine", DropValveEngine);
        Machine("fast_engine", FastEngine);
        Machine("exhaust_head", ExhaustHead);
        Machine("high_cylinder", () => RowCylinder(1));
        Machine("middle_cylinder", () => RowCylinder(2));
        Machine("low_cylinder", () => RowCylinder(3));
        Machine("great_turbine", GreatTurbine);
        Machine("generator", Dynamo);
        Machine("great_generator", GreatGenerator);
        // From storey to storey.
        Machine(Sim.LargeMachines.Engine, FlywheelEngine);
        Machine(Sim.LargeMachines.Upright, UprightEngine);
        Machine(Sim.LargeMachines.Boiler, () => Turned(DrumBoiler()));
        // The way of the smoke.
        Machine("furnace", () => Turned(Furnace()));
        Machine("short_chimney", () => Chimney(4));
        Machine("chimney", () => Chimney(9));
        Machine("tall_chimney", () => Chimney(16, 3));
        Machine("flue_fan", () => FlueFan(false));
        Machine("electric_flue_fan", () => FlueFan(true));
        Machine("steam_jet", SteamJet);
        Machine("economiser", () => SmokeTubes(false));
        Machine("superheater", () => SmokeTubes(true));
        // Ten to sixteen of forty millimetres are a good draught.
        Machine("draught_gauge", () => Gauge("mm", 0.325f));
        // From shaft to shaft.
        Machine("belt_drive", () => LevelBelt(3, 0.32f, 0.20f));
        Machine("great_belt", () => LevelBelt(5, 0.43f, 0.34f));
        Machine("line_belt", () => HangingBelt(3, 0.27f, 0.15f));
        Machine("storey_belt", () => HangingBelt(4, 0.27f, 0.15f));
        // Where power goes out of the plant.
        Machine("power_shaft", ShaftOut);
        Machine("power_belt", BeltOut);
        Machine("power_line", LineOut);
        Machine("winch", () => Winch(false));
        Machine("electric_winch", () => Winch(true));
        // Not made for this look yet.
        Machine("old_safety_valve", PlantModels.SafetyValve);
        Machine("filling_cock", () => PlantProps.Valve(new(0.20f, 0.42f, 0.66f), new(0.13f, 0.27f, 0.42f)));
        static Node3D Turned(SteamModel model)
        {
            model.RotationDegrees = new(0, 180, 0);
            return Root("Turned", model); // PlantModels.Facing sets the rotation of what it is given
        }
    }

    public static readonly Color Bottle = new(0.065f, 0.215f, 0.165f), Oxblood = new(0.36f, 0.055f, 0.040f), Black = new(0.050f, 0.048f, 0.050f), Cream = new(0.88f, 0.80f, 0.62f);
    private static readonly Color BrassTone = new(0.90f, 0.64f, 0.27f), CopperTone = new(0.78f, 0.47f, 0.32f), SteelTone = new(0.66f, 0.66f, 0.68f);
    private static readonly Color BrickTone = new(0.35f, 0.175f, 0.120f), Mortar = new(0.17f, 0.12f, 0.095f), StoneTone = new(0.40f, 0.34f, 0.27f), Mahogany = new(0.26f, 0.085f, 0.040f);

    private static Material Brass => Stuff.Metal(BrassTone, 0.24f);
    private static Material Copper => Stuff.Metal(CopperTone, 0.28f);
    private static Material Steel => Stuff.Metal(SteelTone, 0.22f, 0.1f);
    private static Material Iron => Stuff.Enamel(Black, 0.38f);
    private static Material Green => Stuff.Enamel(Bottle, 0.26f);
    private static Material Red => Stuff.Enamel(Oxblood, 0.26f);
    private static Material Bricks => Stuff.Of(Laid.Brick, BrickTone, Mortar, 0.7f);
    /// <summary>Green glazed brick under and around a boiler. In the red of the walls behind it the boilers were one clump with them.</summary>
    private static Material Glazed => Stuff.Of(Laid.Brick, new(0.110f, 0.310f, 0.235f), new(0.035f, 0.055f, 0.045f), 0.25f);
    private static Material Stone => Stuff.Of(Laid.Plaster, StoneTone, Mortar, 0.5f);
    private static Material Wood => Stuff.Of(Laid.Boards, Mahogany, Mahogany.Darkened(0.6f), 0.1f);

    // ---- parts ----

    private static readonly Vector3 AlongX = new(0, 0, 90), AlongZ = new(90, 0, 0);

    private static MeshInstance3D Part(string name, Action<ModelBuilder> make, Vector3 at = default)
    {
        var b = new ModelBuilder();
        make(b);
        var part = b.Build(name);
        part.Position = at;
        return part;
    }

    /// <summary>A round thing with sharp steps, lying along Z or X or standing.</summary>
    private static void Turned(ModelBuilder b, Material m, Vector3 at, Vector3 lie, int sides, params (float, float)[] outline) => b.Add(ModelKit.Turned(m, sides, 35, outline), at, lie);

    /// <summary>A closed ring with a square section.</summary>
    private static ArrayMesh Hoop(Material m, float outer, float inner, float width, int sides = 48) =>
        ModelKit.Turned(m, sides, 0, (inner, -width / 2), (outer, -width / 2), (outer, width / 2), (inner, width / 2), (inner, -width / 2));

    private static void Studs(ModelBuilder b, Material m, Vector3 middle, Vector3 axis, float radius, int count, float size = 0.022f)
    {
        var side = Mathf.Abs(axis.Y) > 0.5f ? Vector3.Right : Vector3.Up;
        var turn = new Basis(new Quaternion(Vector3.Up, axis));
        var stud = ModelKit.Disc(m, size, size * 1.3f, size * 0.35f, 6);
        for (int i = 0; i < count; i++) b.Place(stud, new(turn, middle + side.Rotated(axis, Mathf.Tau * (i + 0.5f) / count) * radius));
    }

    /// <summary>A block in steps, as the time liked its pedestals.</summary>
    private static void Steps(ModelBuilder b, Material m, Vector3 foot, Vector3 size, int steps = 3, float inset = 0.05f)
    {
        float low = Mathf.Min(0.07f, size.Y / (steps + 1));
        for (int i = 0; i < steps; i++)
        {
            float high = i == steps - 1 ? size.Y - low * (steps - 1) : low;
            b.Add(ModelKit.Box(m, new(size.X - 2 * inset * i, high, size.Z - 2 * inset * i), 0.012f), foot + new Vector3(0, low * i + high / 2, 0));
        }
    }

    /// <summary>Half a sun with rays, in brass: the badge of the works. It lies against a wall that faces +Z.</summary>
    private static void Sunburst(ModelBuilder b, Vector3 at, float radius, int rays = 9)
    {
        for (int i = 0; i < rays; i++)
        {
            float angle = Mathf.Pi * (i + 0.5f) / rays, r = radius * (i % 2 == 0 ? 1 : 0.78f);
            var way = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
            b.Rod(Brass, at + way * radius * 0.30f, at + way * r, radius * 0.035f, 6);
        }
        b.Add(ModelKit.Turned(Brass, 24, 0, (radius * 0.26f, 0), (radius * 0.26f, 0.02f), (0, 0.02f)), at, AlongZ);
        b.Add(ModelKit.Box(Brass, new(radius * 2.1f, radius * 0.08f, 0.02f), 0.005f), at);
    }

    private static MeshInstance3D Needle(Vector3 at, float length) => Part("Needle", b =>
    {
        // Stouter on small dials, or it is a hair from where the player looks.
        b.Add(ModelKit.Box(Red, new(Mathf.Clamp(0.040f, length * 0.17f, length * 0.30f), length, 0.008f), 0.003f, taper: 0.4f), new(0, length * 0.38f, 0));
        b.Add(ModelKit.Disc(Brass, length * 0.13f, 0.02f, 0.004f, 12), default, AlongZ);
    }, at);

    /// <summary>
    /// A dial facing +Z: brass rim, cream face, black marks. Its hand is a part of its own. A green arc shows where the hand should stand, with its middle at
    /// <paramref name="good"/> (0 to 1 as for <see cref="Point"/>, below 0 for none), so that one can tell from afar without reading a number.
    /// </summary>
    private static void Dial(ModelBuilder b, Vector3 at, float radius, float good = 0.60f, bool red = true)
    {
        Turned(b, Brass, at, AlongZ, 32, (radius, -0.05f), (radius * 1.12f, 0), (radius * 1.12f, 0.03f), (radius, 0.045f), (radius * 0.95f, 0.02f));
        b.Add(ModelKit.Disc(b.Paint(Cream, 0.5f, 0.10f), radius, 0.02f, 0.002f, 32), at + new Vector3(0, 0, 0.012f), AlongZ);
        for (int i = -3; i <= 3 && good >= 0; i++)
        {
            float degrees = Mathf.Lerp(-120, 120, good) + i * 9;
            var way = Vector3.Up.Rotated(Vector3.Back, -Mathf.DegToRad(degrees));
            b.Add(ModelKit.Box(b.Paint(new(0.10f, 0.42f, 0.20f), 0.6f, 0.15f), new(radius * 0.17f, radius * 0.20f, 0.006f), 0.002f), at + way * radius * 0.80f + Vector3.Back * 0.022f, new(0, 0, -degrees));
        }
        for (int i = 0; i < 6 && red; i++) // where it gets dangerous
        {
            float angle = Mathf.DegToRad(70 + i * 9);
            var way = new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0);
            b.Add(ModelKit.Box(b.Paint(new(0.75f, 0.08f, 0.04f), 0.6f, 0.15f), new(radius * 0.17f, radius * 0.20f, 0.006f), 0.002f), at + way * radius * 0.80f + Vector3.Back * 0.022f, new(0, 0, -70 - i * 9));
        }
        for (int i = 0; i <= 8; i++)
        {
            float angle = Mathf.DegToRad(-120 + i * 30);
            var way = new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0);
            b.Rod(i > 6 && red ? b.Paint(new(0.75f, 0.08f, 0.04f), 0.6f) : b.Paint(Black, 0.6f), at + way * radius * 0.68f + Vector3.Back * 0.024f, at + way * radius * 0.88f + Vector3.Back * 0.024f, radius * 0.035f, 4);
        }
    }

    private static void Point(Node3D needle, float share) => needle.Rotation = new(0, 0, Mathf.DegToRad(Mathf.Lerp(120, -120, Mathf.Clamp(share, 0, 1))));

    private static void Handwheel(ModelBuilder b, Vector3 at, Vector3 lie, float radius, Material? m = null)
    {
        var turn = Basis.FromEuler(lie * (Mathf.Pi / 180));
        b.Place(ModelKit.Ring(m ?? Red, radius, radius * 0.20f), new(turn, at));
        for (int i = 0; i < 5; i++) b.Rod(m ?? Red, at, at + turn * (Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 5) * radius), radius * 0.07f, 6);
        b.Place(ModelKit.Disc(Brass, radius * 0.18f, radius * 0.35f, 0.01f, 12), new(turn, at));
    }

    /// <summary>A pipe through some corners, with flanges at both ends.</summary>
    public static void Pipe(ModelBuilder b, Material m, float radius, params Vector3[] points)
    {
        for (int i = 0; i + 1 < points.Length; i++)
        {
            b.Rod(m, points[i], points[i + 1], radius, 16);
            if (i > 0) b.Add(SoftMesh.Ball(m, radius, radius, radius, 16), points[i]);
        }
        void Flange(Vector3 at, Vector3 way)
        {
            b.Rod(Brass, at, at + way.Normalized() * 0.05f, radius * 1.45f, 20);
        }
        Flange(points[0], points[1] - points[0]);
        Flange(points[^1], points[^2] - points[^1]);
    }

    /// <summary>A wrapped steam pipe through some corners, for between two machines.</summary>
    public static Node3D SteamPipe(float radius, params Vector3[] points) => Part("SteamPipe", b =>
    {
        // Wrapped against the cold and painted, with brass bands.
        Pipe(b, Stuff.Enamel(new(0.42f, 0.34f, 0.24f), 0.6f), radius, points);
        for (int i = 0; i + 1 < points.Length; i++)
        {
            var way = points[i + 1] - points[i];
            for (float at = 0.45f; at < way.Length() - 0.3f; at += 0.9f) b.Rod(Brass, points[i] + way.Normalized() * (at - 0.025f), points[i] + way.Normalized() * (at + 0.025f), radius * 1.06f, 16);
        }
    });

    // ---- the mill engine ----

    private const float ShaftHigh = 1.5f, ShaftZ = -1f, Throw = 0.40f, RodLong = 1.70f, EngineX = 0.66f, WheelX = -0.66f, GovernorX = -0.18f, GovernorZ = 1.72f;

    /// <summary>Radius of the flywheel of the <see cref="MillEngine"/>, and where its middle is, for a belt.</summary>
    public const float WheelRadius = 1.92f;
    public static readonly Vector3 WheelMiddle = new(WheelX, ShaftHigh, ShaftZ);

    /// <summary>
    /// A horizontal engine with a slide valve, 3 x 4 x 7 cells: cylinder in mahogany and brass in front, crank and flywheel at the back. The shaft
    /// ends at the middle of the outer cells in the second row. The wheel turns in a pit in the floor. One reads it by the balls of its governor, the beat of the rod and the steam at the gland.
    /// </summary>
    public static SteamModel MillEngine()
    {
        const float cylinder = 2.45f, bore = 0.40f;
        var body = Part("Body", b =>
        {
            // A stone bed in steps, and the iron frame on it.
            Steps(b, Stone, new(EngineX, 0, 0.85f), new(1.26f, 0.74f, 5.10f), 4, 0.05f);
            b.Add(ModelKit.Box(Green, new(0.70f, 0.42f, 4.60f), 0.05f), new(EngineX, 0.93f, 0.85f));
            foreach (float s in new[] { -0.356f, 0.356f }) b.Add(ModelKit.Box(Brass, new(0.012f, 0.025f, 4.35f), 0.004f), new(EngineX + s, 1.03f, 0.85f));
            b.Add(ModelKit.Box(Green, new(0.84f, 0.07f, 4.75f), 0.025f), new(EngineX, 1.13f, 0.85f));
            // The saddle of the cylinder.
            b.Add(ModelKit.Box(Green, new(0.54f, 0.36f, 0.86f), 0.04f), new(EngineX, 1.24f, cylinder));
            // Steam comes from above, goes out below.
            Pipe(b, Copper, 0.105f, new(EngineX + 0.50f, ShaftHigh + 0.22f, cylinder), new(EngineX + 0.50f, 3.45f, cylinder));
            Turned(b, Brass, new(EngineX + 0.50f, 2.12f, cylinder), default, 24, (0.10f, -0.15f), (0.17f, -0.11f), (0.17f, 0.11f), (0.10f, 0.15f));
            b.Rod(Steel, new(EngineX + 0.50f, 2.12f, cylinder), new(EngineX + 0.50f, 2.12f, cylinder + 0.36f), 0.022f);
            Handwheel(b, new(EngineX + 0.50f, 2.12f, cylinder + 0.36f), AlongZ, 0.17f);
            // Slides of the crosshead, gland, oilers.
            foreach (float y in new[] { -0.155f, 0.155f }) b.Add(ModelKit.Box(Steel, new(0.17f, 0.045f, 1.36f), 0.01f), new(EngineX, ShaftHigh + y, 0.98f));
            foreach (float z in new[] { 0.34f, 1.62f }) b.Add(ModelKit.Box(Green, new(0.30f, 0.52f, 0.09f), 0.02f), new(EngineX, ShaftHigh - 0.09f, z));
            foreach (float z in new[] { 0.70f, 1.30f }) Oiler(b, new(EngineX, ShaftHigh + 0.18f, z));
            Turned(b, Brass, new(EngineX, ShaftHigh, cylinder - 0.68f), AlongZ, 20, (0.055f, -0.10f), (0.10f, -0.08f), (0.10f, -0.03f), (0.075f, 0.03f), (0.075f, 0.08f));
            // Bearings: one on the frame, one beyond the wheel.
            foreach (var (x, wide) in new[] { (EngineX - 0.36f, 0.24f), (-1.24f, 0.22f) })
            {
                if (x < 0) Steps(b, Stone, new(x, 0, ShaftZ), new(0.36f, 0.62f, 0.95f), 3, 0.04f);
                b.Add(ModelKit.Box(Green, new(wide, x < 0 ? 0.82f : 0.32f, 0.56f), 0.03f, taper: 0.72f), new(x, x < 0 ? 1.00f : 1.29f, ShaftZ));
                b.Add(ModelKit.Disc(Brass, 0.17f, wide * 0.95f, 0.02f, 24), new(x, ShaftHigh, ShaftZ), AlongX);
                b.Add(ModelKit.Box(Green, new(wide * 0.8f, 0.10f, 0.42f), 0.03f), new(x, ShaftHigh + 0.13f, ShaftZ));
                Oiler(b, new(x, ShaftHigh + 0.18f, ShaftZ));
            }
            // The pit of the wheel, with a kerb and a rail so that nobody falls in.
            b.Add(ModelKit.Box(b.Paint(new(0.006f, 0.005f, 0.005f), 1), new(0.84f, 0.012f, 3.80f), 0.01f), new(WheelX, 0.008f, ShaftZ));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Brass, new(0.05f, 0.045f, 3.88f), 0.012f), new(WheelX + s * 0.42f, 0.02f, ShaftZ));
                b.Add(ModelKit.Box(Brass, new(0.88f, 0.045f, 0.05f), 0.012f), new(WheelX, 0.02f, ShaftZ + s * 1.92f));
            }
            Rail(b, new(WheelX - 0.62f, 0, ShaftZ + 2.10f), new(WheelX + 0.62f, 0, ShaftZ + 2.10f));
            // The foot of the governor.
            Turned(b, Green, new(GovernorX, 0, GovernorZ), default, 24, (0.20f, 0), (0.20f, 0.10f), (0.15f, 0.12f), (0.15f, 0.22f), (0.075f, 0.36f), (0.062f, 1.55f), (0.11f, 1.62f), (0.11f, 1.70f), (0, 1.70f));
            b.Add(Hoop(Brass, 0.075f, 0.04f, 0.05f, 20), new(GovernorX, 0.95f, GovernorZ));
        });
        var model = new SteamModel { Name = "MillEngine" };
        model.With(body); // bolted to its bed and the bed to the ground: this never moves
        model.With(Part("Cylinder", b =>
        {
            // Boards held by brass bands, covers of bright steel, and at the side the box of the valve.
            Turned(b, Stuff.Of(Laid.Boards, Mahogany, Mahogany.Darkened(0.6f), 0.1f), new(EngineX, ShaftHigh, cylinder), AlongZ, 40, (bore + 0.07f, -0.46f), (bore + 0.07f, 0.46f));
            foreach (float z in new[] { -0.40f, -0.13f, 0.13f, 0.40f }) b.Add(Hoop(Brass, bore + 0.085f, bore, 0.045f), new(EngineX, ShaftHigh, cylinder + z), AlongZ);
            foreach (int s in new[] { -1, 1 })
            {
                var cover = new (float, float)[] { (bore + 0.11f, 0), (bore + 0.11f, 0.07f), (bore * 0.80f, 0.085f), (bore * 0.72f, 0.12f), (bore * 0.36f, 0.14f), (bore * 0.30f, 0.17f), (0, 0.18f) };
                b.Add(ModelKit.Turned(Steel, 40, 35, cover), new(EngineX, ShaftHigh, cylinder + s * 0.46f), new(s * 90, 0, 0));
                Studs(b, Brass, new(EngineX, ShaftHigh, cylinder + s * 0.545f), Vector3.Back, bore + 0.055f, 14);
            }
            b.Add(ModelKit.Box(Green, new(0.24f, 0.46f, 0.74f), 0.03f), new(EngineX + 0.50f, ShaftHigh, cylinder));
            b.Add(ModelKit.Box(Steel, new(0.03f, 0.40f, 0.68f), 0.02f), new(EngineX + 0.63f, ShaftHigh, cylinder));
            foreach (float y in new[] { -0.16f, 0.16f }) foreach (float z in new[] { -0.29f, -0.10f, 0.10f, 0.29f }) b.Add(ModelKit.Disc(Brass, 0.022f, 0.03f, 0.006f, 6), new(EngineX + 0.65f, ShaftHigh + y, cylinder + z), AlongX);
            Oiler(b, new(EngineX, ShaftHigh + 0.49f, cylinder));
        }), (n, s, _) => n.Position = new(0, 0, s.Tremble));
        model.With(Part("Wheel", b =>
        {
            Flywheel(b, WheelX, WheelRadius, 0.50f, 8);
            b.Rod(Steel, new(-1.5f, 0, 0), new(EngineX - 0.08f, 0, 0), 0.085f, 20);
            // The crank, a disc with a counterweight, and the pin.
            b.Add(ModelKit.Disc(Steel, 0.50f, 0.10f, 0.015f, 40), new(EngineX - 0.16f, 0, 0), AlongX);
            b.Add(Hoop(Red, 0.44f, 0.20f, 0.104f, 40), new(EngineX - 0.16f, 0, 0), AlongX);
            b.Add(ModelKit.Disc(Brass, 0.10f, 0.13f, 0.01f, 20), new(EngineX - 0.15f, 0, 0), AlongX);
            b.Rod(Steel, new(EngineX - 0.18f, 0, Throw), new(EngineX + 0.10f, 0, Throw), 0.06f, 16);
            b.Add(ModelKit.Disc(Brass, 0.15f, 0.09f, 0.012f, 24), new(-0.10f, 0, 0), AlongX); // drives the governor
        }, new(0, ShaftHigh, ShaftZ)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        model.With(Part("Rod", b =>
        {
            // From the pin at the origin towards +Z: thickest in the middle, with a brass at each end.
            b.Add(SoftMesh.Loft(Steel, new Ring[] { new(0.10f, 0.036f, 0.036f), new(RodLong / 2, 0.056f, 0.056f), new(RodLong - 0.08f, 0.036f, 0.036f) }, 14), default, AlongZ);
            foreach (var (z, r) in new[] { (0f, 0.115f), (RodLong, 0.075f) })
            {
                b.Add(ModelKit.Box(Steel, new(0.10f, r * 2.1f, r * 2.3f), 0.02f), new(0, 0, z));
                b.Add(ModelKit.Disc(Brass, r * 0.80f, 0.115f, 0.01f, 20), new(0, 0, z), AlongX);
            }
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn, Throw, RodLong);
            n.Position = new Vector3(EngineX, ShaftHigh, ShaftZ) + pin + new Vector3(0, 0.02f * s.Knock * Jerk(s.Turn), 0);
            n.Rotation = new(lean, 0, 0);
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Steel, new(0.20f, 0.26f, 0.24f), 0.025f), default);
            foreach (float y in new[] { -0.12f, 0.12f }) b.Add(ModelKit.Box(Brass, new(0.22f, 0.035f, 0.32f), 0.01f), new(0, y, 0));
            b.Rod(Steel, new(0, 0, 0.05f), new(0, 0, 1.30f), 0.042f, 14);
        }), (n, s, _) => n.Position = new(EngineX, ShaftHigh + 0.012f * s.Knock * Jerk(s.Turn), ShaftZ + Crank(s.Turn, Throw, RodLong).Reach));
        // The valve goes a quarter turn ahead of the piston, by a rod of its own beside the engine.
        const float valveX = EngineX + 0.50f;
        model.With(Part("ValveRod", b =>
        {
            b.Rod(Steel, new(0, 0, -0.10f), new(0, 0, 0.90f), 0.024f, 10);
            b.Add(ModelKit.Box(Brass, new(0.07f, 0.11f, 0.11f), 0.015f), new(0, 0, -0.10f));
        }), (n, s, _) => n.Position = new(valveX, ShaftHigh, ShaftZ + 2.10f + 0.10f * Mathf.Cos(s.Turn + 1.9f)));
        model.With(Part("Eccentric", b =>
        {
            b.Add(Hoop(Brass, 0.21f, 0.15f, 0.07f, 28), default, AlongX);
            b.Add(ModelKit.Disc(Iron, 0.15f, 0.05f, 0.01f, 24), default, AlongX);
            b.Rod(Steel, new(0, 0, 0.20f), new(0, 0, 2.00f), 0.022f, 10);
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn + 1.9f, 0.10f, 2.00f);
            (n.Position, n.Rotation) = (new Vector3(valveX, ShaftHigh, ShaftZ) + pin, new(lean, 0, 0));
        });
        model.With(Part("EccentricShaft", b => b.Rod(Steel, new(EngineX + 0.05f, 0, 0), new(valveX + 0.06f, 0, 0), 0.05f, 14), new(0, ShaftHigh, ShaftZ)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        var balls = Governor();
        model.With(balls, (n, s, _) => Swing(n, s));
        balls.Position = new(GovernorX, 1.68f, GovernorZ);
        return model.Gland(new(EngineX, ShaftHigh + 0.10f, cylinder - 0.76f)).Gland(new(valveX, ShaftHigh, cylinder - 0.42f), 1.2f)
            .Bearing(new(EngineX - 0.36f, ShaftHigh, ShaftZ), 0.17f, 0.23f);
    }

    private static void Oiler(ModelBuilder b, Vector3 at)
    {
        Turned(b, Brass, at, default, 14, (0.018f, -0.03f), (0.018f, 0.02f), (0.036f, 0.03f), (0.036f, 0.045f));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.85f, 0.48f, 0.10f), 0.12f, 0.12f), 0.030f, 0.06f, 0.008f, 12), at + Vector3.Up * 0.072f);
        Turned(b, Brass, at + Vector3.Up * 0.10f, default, 14, (0.036f, 0), (0.036f, 0.012f), (0.012f, 0.03f), (0, 0.045f));
    }

    /// <summary>A brass rail on turned posts between two places on the floor.</summary>
    public static void Rail(ModelBuilder b, Vector3 from, Vector3 to, float high = 0.90f)
    {
        int posts = Mathf.Max(1, Mathf.RoundToInt((to - from).Length() / 1.2f));
        for (int i = 0; i <= posts; i++)
        {
            var at = from.Lerp(to, i / (float)posts);
            Turned(b, Iron, at, default, 14, (0.07f, 0), (0.07f, 0.03f), (0.030f, 0.06f), (0.022f, high - 0.05f));
            b.Add(SoftMesh.Ball(Brass, 0.045f, 0.045f, 0.045f, 12), at + Vector3.Up * high);
        }
        foreach (float y in new[] { high, high * 0.55f }) b.Rod(Brass, from + Vector3.Up * y, to + Vector3.Up * y, 0.020f, 10);
    }

    /// <summary>A flywheel around the X axis with its middle at x: green rim with a line of gold, curved spokes, a brass plate that shows it turn.</summary>
    private static void Flywheel(ModelBuilder b, float x, float radius, float wide, int spokes)
    {
        float inner = radius * 0.87f;
        b.Add(Hoop(Green, radius - 0.004f, inner, wide, 72), new(x, 0, 0), AlongX);
        b.Add(Hoop(Steel, radius, radius - 0.03f, wide * 0.86f, 72), new(x, 0, 0), AlongX); // where the belt runs it is bright
        foreach (int s in new[] { -1, 1 }) b.Add(Hoop(Brass, radius * 0.955f, radius * 0.935f, 0.008f, 72), new(x + s * (wide / 2 + 0.002f), 0, 0), AlongX);
        b.Add(ModelKit.Turned(Green, 32, 0, (0, -wide * 0.55f), (radius * 0.15f, -wide * 0.55f), (radius * 0.15f, wide * 0.55f), (0, wide * 0.55f)), new(x, 0, 0), AlongX);
        b.Add(Hoop(Brass, radius * 0.12f, 0.06f, wide * 1.16f, 32), new(x, 0, 0), AlongX);
        for (int i = 0; i < spokes; i++)
        {
            var turn = new Basis(Vector3.Right, Mathf.Tau * i / spokes);
            b.Place(SoftMesh.Loft(Green, new Ring[] { new(radius * 0.13f, wide * 0.17f, radius * 0.062f), new(radius * 0.45f, wide * 0.13f, radius * 0.042f), new(radius * 0.80f, wide * 0.13f, radius * 0.040f), new(radius * 0.89f, wide * 0.17f, radius * 0.060f) }, 12), new(turn, new(x, 0, 0)));
            if (i % 4 != 0) continue;
            // Where the two halves of the rim are bolted together.
            foreach (int s in new[] { -1, 1 }) b.Place(ModelKit.Box(Brass, new(0.02f, radius * 0.10f, radius * 0.20f), 0.008f), new(turn, turn * new Vector3(0, radius * 0.925f, 0) + new Vector3(x + s * (wide / 2 + 0.006f), 0, 0)));
        }
    }

    /// <summary>Two balls that fly outwards the faster it turns, and lift a sleeve that shuts the steam.</summary>
    private static Node3D Governor()
    {
        var root = new Node3D { Name = "Governor" };
        root.AddChild(Part("Stem", b =>
        {
            b.Rod(Steel, default, new(0, 0.92f, 0), 0.020f, 10);
            Turned(b, Brass, new(0, 0.86f, 0), default, 16, (0.05f, 0), (0.05f, 0.05f), (0.02f, 0.09f), (0.03f, 0.12f), (0, 0.16f));
        }));
        root.AddChild(Part("Sleeve", b => Turned(b, Brass, default, default, 16, (0.035f, -0.05f), (0.055f, -0.04f), (0.055f, 0.04f), (0.035f, 0.05f))));
        for (int i = 0; i < 2; i++)
        {
            root.AddChild(Part($"Arm{i}", b =>
            {
                b.Rod(Steel, default, new(0, -0.46f, 0), 0.014f, 8);
                b.Add(SoftMesh.Ball(Brass, 0.095f, 0.095f, 0.095f, 20), new(0, -0.46f, 0));
            }, new(0, 0.86f, 0)));
            root.AddChild(Part($"Link{i}", b => b.Rod(Steel, default, new(0, 0.30f, 0), 0.010f, 6)));
        }
        return root;
    }

    private static void Swing(Node3D governor, SteamSigns signs)
    {
        // Half way out at the proper speed, and from there on quickly up: that is what one is to read from afar.
        float speed = Mathf.Clamp(signs.Speed, 0, 1), lean = Mathf.DegToRad(speed < 0.75f ? Mathf.Lerp(14, 40, speed / 0.75f) : Mathf.Lerp(40, 82, (speed - 0.75f) / 0.25f));
        governor.Rotation = new(0, signs.Turn * 2.0f, 0);
        // The links are as long as the piece of the arm above them, so the sleeve hangs twice as low as where they meet.
        float sleeve = 0.86f - 2 * 0.30f * Mathf.Cos(lean);
        governor.GetNode<Node3D>("Sleeve").Position = new(0, sleeve, 0);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? lean : -lean;
            governor.GetNode<Node3D>($"Arm{i}").Rotation = new(0, 0, side);
            var link = governor.GetNode<Node3D>($"Link{i}");
            (link.Position, link.Rotation) = (new(0, sleeve, 0), new(0, 0, -side));
        }
    }

    // ---- the mill boiler ----

    /// <summary>
    /// A Lancashire boiler in its brickwork, 3 x 3 x 6 cells: a drum with two fire tubes, both stoked from the front. Steam leaves at the top, smoke at
    /// the back. With <paramref name="fires"/> 1 it is a Cornish boiler of 2 x 2 x 4 cells.
    /// </summary>
    /// <param name="plant">To the cells of the simulation: the flue goes off at the right, seen from the front, and nothing stands on top, where pipes and valves will be.</param>
    public static SteamModel MillBoiler(int fires = 2, bool plant = false)
    {
        bool large = fires == 2;
        float wide = large ? 2.84f : 1.90f, longOf = large ? 5.45f : 3.60f, back = large ? -2.95f : -1.95f, wall = large ? 1.95f : 1.42f;
        float radius = large ? 1.13f : 0.76f, y = large ? 1.52f : 1.10f, front = back + longOf + (large ? 0.22f : 0.18f), tube = large ? 0.40f : 0.36f;
        // In the plant a Lancashire boiler has five cells and no more than two in height, so that pipes can lie on it.
        if (plant && large) (longOf, back, wall, radius, y, front, tube) = (4.52f, -2.46f, 1.45f, 0.95f, 1.03f, 2.24f, 0.34f);
        var tubes = large ? plant ? new[] { -0.44f, 0.44f } : new[] { -0.52f, 0.52f } : new[] { 0f };
        float glass = large ? 0.42f : 0.30f, tubeY = y - radius * 0.30f, middle = back + longOf / 2;
        var model = new SteamModel { Name = large ? "LancashireBoiler" : "CornishBoiler" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(wide, wall, longOf), 0.02f), new(0, wall / 2, middle));
            b.Add(ModelKit.Box(Stone, new(wide + 0.08f, 0.16f, longOf + 0.06f), 0.02f), new(0, 0.08f, middle));
            // A kerb of stone on top, around the crown of the drum.
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Stone, new(0.34f, 0.11f, longOf + 0.06f), 0.02f), new(s * (wide / 2 - 0.14f), wall + 0.05f, middle));
            b.Add(ModelKit.Box(Stone, new(wide + 0.08f, 0.11f, 0.34f), 0.02f), new(0, wall + 0.05f, back + 0.14f));
            // Iron straps that keep the bricks together.
            for (int i = 0; i < (large ? 4 : 3); i++)
            {
                float z = back + 0.55f + i * (longOf - 1.1f) / (large ? 3 : 2);
                foreach (int s in new[] { -1, 1 })
                {
                    b.Add(ModelKit.Box(Iron, new(0.05f, wall - 0.10f, 0.15f), 0.012f), new(s * (wide / 2 + 0.02f), wall / 2, z));
                    foreach (float h in new[] { 0.35f, wall - 0.25f }) b.Add(ModelKit.Disc(Brass, 0.045f, 0.05f, 0.012f, 8), new(s * (wide / 2 + 0.06f), h, z), AlongX);
                }
            }
            // The drum: lagged and dark on top, held by brass.
            b.Add(ModelKit.Turned(Stuff.Enamel(new(0.075f, 0.055f, 0.045f), 0.55f), 56, 0, (radius, 0.2f), (radius, longOf + 0.05f)), new(0, y, back), AlongZ);
            for (int i = 0; i < (large ? 5 : 3); i++) b.Add(Hoop(Brass, radius + 0.014f, radius - 0.02f, 0.06f, 56), new(0, y, back + 0.6f + i * (longOf - 1.0f) / (large ? 4 : 2)), AlongZ);
            // Where the smoke goes out: at the back, in the lowest row.
            foreach (float x in plant ? new[] { large ? 1f : 0.5f } : large ? new[] { 0f } : new[] { -0.5f })
            {
                b.Add(ModelKit.Box(Iron, new(0.86f, 0.86f, 0.06f), 0.02f), new(x, 0.5f, back - 0.02f));
                b.Add(ModelKit.Box(b.Paint(new(0.01f, 0.01f, 0.01f), 1), new(0.66f, 0.66f, 0.07f), 0.02f), new(x, 0.5f, back - 0.02f));
            }
            // Its front plate, with a ring of rivets and the mouths of the fires.
            b.Add(ModelKit.Turned(Iron, 56, 30, (radius + 0.05f, -0.16f), (radius + 0.05f, 0.0f), (radius - 0.02f, 0.05f), (0, 0.05f)), new(0, y, front - 0.05f), AlongZ);
            Studs(b, Brass, new(0, y, front - 0.01f), Vector3.Back, radius - 0.06f, large ? 40 : 28, 0.024f);
            foreach (float x in tubes)
            {
                Turned(b, Brass, new(x, tubeY, front), AlongZ, 40, (tube + 0.07f, 0), (tube + 0.07f, 0.05f), (tube, 0.07f), (tube, 0));
                Studs(b, Steel, new(x, tubeY, front + 0.055f), Vector3.Back, tube + 0.035f, 16, 0.014f);
                b.Add(ModelKit.Turned(Iron, 40, 0, (tube, 0), (tube, 0.03f), (0, 0.03f)), new(x, tubeY, front), AlongZ);
                b.Add(ModelKit.Box(Steel, new(tube * 1.7f, 0.035f, 0.20f), 0.01f), new(x, tubeY - tube * 0.27f, front + 0.10f)); // the sill for the shovel
            }
            // Two water glasses and the pressure between them; the badge above.
            float gauges = y + radius * 0.42f;
            foreach (int s in new[] { -1, 1 }) WaterGlass(b, new(s * glass, gauges, front + 0.06f), 0.36f);
            Dial(b, new(0, gauges + 0.05f, front + 0.05f), large ? 0.27f : 0.17f);
            if (large) Sunburst(b, new(0, y + radius * 0.74f, front + 0.012f), 0.20f);
            // Plates to stand on, a gutter for the ash.
            b.Add(ModelKit.Box(Stuff.Of(Laid.Plates, new(0.16f, 0.14f, 0.13f), new(0.03f, 0.03f, 0.03f), 0.6f), new(wide, 0.03f, large ? 0.62f : 0.48f), 0.01f), new(0, 0.015f, plant && large ? 2.19f : large ? 2.68f : 1.75f));
            if (plant)
            {
                Turned(b, Iron, new(0, y + radius - 0.03f, front - 1.1f), default, 32, (0.22f, 0), (0.22f, 0.06f), (0.17f, 0.08f), (0, 0.10f));
                Studs(b, Brass, new(0, y + radius + 0.03f, front - 1.1f), Vector3.Up, 0.195f, 12, 0.014f);
            }
            else if (large)
            {
                // On the crown: a manhole, the stop valve with its pipe, a safety valve with a dead weight.
                float top = y + radius;
                Turned(b, Iron, new(0, top - 0.03f, 1.15f), default, 32, (0.30f, 0), (0.30f, 0.10f), (0.24f, 0.13f), (0, 0.15f));
                Studs(b, Brass, new(0, top + 0.09f, 1.15f), Vector3.Up, 0.265f, 12, 0.02f);
                Turned(b, Iron, new(0, top - 0.03f, -0.35f), default, 28, (0.22f, 0), (0.22f, 0.07f), (0.14f, 0.10f), (0.14f, 0.24f), (0.20f, 0.27f), (0.20f, 0.55f), (0.12f, 0.62f), (0, 0.62f));
                b.Rod(Steel, new(0, top + 0.55f, -0.35f), new(0, top + 0.86f, -0.35f), 0.024f);
                Handwheel(b, new(0, top + 0.86f, -0.35f), default, 0.22f);
                Pipe(b, Copper, 0.14f, new(0.18f, top + 0.38f, -0.35f), new(1.05f, top + 0.38f, -0.35f));
                Turned(b, Iron, new(0, top - 0.03f, -1.75f), default, 28, (0.20f, 0), (0.20f, 0.06f), (0.09f, 0.10f), (0.09f, 0.22f));
                Turned(b, Brass, new(0, top + 0.19f, -1.75f), default, 28, (0.05f, 0), (0.17f, 0.02f), (0.19f, 0.08f), (0.19f, 0.36f), (0.15f, 0.44f), (0.04f, 0.47f), (0.04f, 0.55f), (0, 0.55f));
            }
            else
            {
                float top = y + radius;
                Turned(b, Iron, new(0, top - 0.03f, 0.1f), default, 28, (0.20f, 0), (0.20f, 0.06f), (0.12f, 0.09f), (0.12f, 0.20f));
                Pipe(b, Copper, 0.10f, new(0, top + 0.10f, 0.1f), new(0, top + 0.30f, 0.1f));
                Turned(b, Iron, new(0, top - 0.03f, -0.95f), default, 20, (0.13f, 0), (0.13f, 0.05f), (0.06f, 0.08f), (0.06f, 0.24f));
                b.Rod(Steel, new(0, top + 0.20f, -0.98f), new(0, top + 0.20f, -0.35f), 0.018f, 6);
                b.Add(SoftMesh.Ball(Brass, 0.08f, 0.08f, 0.08f, 16), new(0, top + 0.13f, -0.38f));
            }
        }));
        float gaugeY = y + radius * 0.42f;
        model.With(Needle(new(0, gaugeY + 0.05f, front + 0.085f), large ? 0.24f : 0.15f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        foreach (float x in new[] { -glass, glass })
        {
            var water = Part("Water", b => b.Add(ModelKit.Disc(b.Paint(new Color(0.14f, 0.45f, 0.62f), 0.1f, 0.5f), 0.022f, 0.36f, 0.004f, 10), new(0, 0.18f, 0)), new(x, gaugeY - 0.18f, front + 0.075f));
            model.With(water, (n, s, t) => n.Scale = new(1, Mathf.Clamp(s.Level + 0.012f * Mathf.Sin(t * 3 + x), 0.02f, 1), 1));
        }
        for (int i = 0; i < tubes.Length; i++)
        {
            float x = tubes[i];
            int own = i;
            // Behind the door the coal; below it, between the bars, the pit, which shines on the floor.
            model.FireMouth(new(x, tubeY + tube * 0.5f, front + 0.05f), tube);
            float doorY = tubeY + tube * 0.22f, pit = tubeY - tube * 0.56f;
            model.With(Ember(m => ModelKit.Box(m, new(tube * 1.24f, tube * 0.76f, 0.02f), 0.02f), new(x, doorY, front + 0.028f), tube * 0.76f), (n, s, t) =>
            {
                n.Visible = own == 0 && s.Door > 0.01f;
                Burn(n, s.Heat, t + own, 3.4f);
            });
            model.With(Ember(m => ModelKit.Box(m, new(tube * 1.20f, 0.12f, 0.02f), 0.02f), new(x, pit, front + 0.028f), 0.30f), (n, s, t) => Burn(n, s.Heat, t + own * 2, 3.2f));
            model.With(Part("Bars", b =>
            {
                for (int k = 0; k < 7; k++) b.Add(ModelKit.Box(Iron, new(0.022f, 0.13f, 0.03f), 0.004f), new((k - 3) * tube * 0.185f, 0, 0));
            }, new(x, pit, front + 0.045f)));
            var door = FireDoor(tube);
            model.With(door, (n, s, t) => n.Rotation = new(0, -1.9f * Mathf.SmoothStep(0, 1, own == 0 ? s.Door : 0), 0));
            door.Position = new(x - tube * 0.68f, doorY, front + 0.05f);
        }
        model.With(new OmniLight3D { Name = "FireLight", Position = new(0, tubeY - 0.10f, front + 0.85f), OmniRange = large ? 5.0f : 3.5f, OmniAttenuation = 1.3f, LightSpecular = 0.5f }, (n, s, t) =>
        {
            var light = (OmniLight3D)n;
            light.LightColor = HeatColour(Mathf.Max(s.Heat, 0.35f));
            light.LightEnergy = (0.7f + 2.3f * s.Door) * s.Fire * Flicker(t);
            light.Visible = s.Fire > 0.02f;
        });
        return model;
    }

    /// <summary>Half round at the top, hung at its left edge, with a slide for air.</summary>
    private static MeshInstance3D FireDoor(float tube) => Part("Door", b =>
    {
        float w = tube * 1.36f, h = tube * 0.86f;
        b.Add(ModelKit.Box(Iron, new(w, h, 0.05f), 0.02f), new(w / 2, 0, 0.03f));
        b.Add(ModelKit.Box(Steel, new(w * 0.92f, 0.030f, 0.02f), 0.006f), new(w / 2, h * 0.30f, 0.062f));
        b.Add(ModelKit.Box(Steel, new(w * 0.92f, 0.030f, 0.02f), 0.006f), new(w / 2, -h * 0.30f, 0.062f));
        b.Add(ModelKit.Turned(Brass, 24, 0, (tube * 0.24f, 0), (tube * 0.24f, 0.02f), (0, 0.02f)), new(w / 2, 0, 0.055f), AlongZ);
        for (int i = 0; i < 6; i++)
        {
            var way = Vector3.Up.Rotated(Vector3.Back, i * Mathf.Tau / 6);
            b.Rod(b.Paint(new(0.95f, 0.30f, 0.06f), 0.8f, 1.1f), new Vector3(w / 2, 0, 0.076f) + way * tube * 0.09f, new Vector3(w / 2, 0, 0.076f) + way * tube * 0.19f, 0.012f, 6);
        }
        b.Rod(Brass, new(w * 0.90f, -0.07f, 0.095f), new(w * 0.90f, 0.09f, 0.095f), 0.014f, 8);
    });

    private static void WaterGlass(ModelBuilder b, Vector3 at, float high)
    {
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(Brass, new(0.075f, 0.06f, 0.09f), 0.012f), at + new Vector3(0, s * (high / 2 + 0.03f), -0.01f));
            b.Rod(Brass, at + new Vector3(0, s * (high / 2 + 0.03f), 0), at + new Vector3(0.09f, s * (high / 2 + 0.03f), 0), 0.010f, 6);
        }
        b.Add(ModelKit.Box(b.Paint(Cream, 0.7f, 0.12f), new(0.075f, high, 0.01f), 0.004f), at + new Vector3(0, 0, -0.035f));
        foreach (float x in new[] { -0.036f, 0.036f }) b.Rod(Brass, at + new Vector3(x, -high / 2, 0), at + new Vector3(x, high / 2, 0), 0.007f, 6);
    }
}
