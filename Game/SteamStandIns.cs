using Godot;
using Sim;
using Steam;

/// <summary>
/// Plain models for what the steam game has beside the machines of the plant sandbox, until each has one of its own: some of them borrow a model of the sandbox.
/// They face north and name their moving parts as <see cref="PlantModels"/> does.
/// </summary>
public static class SteamStandIns
{
    private static readonly Color Iron = new(0.16f, 0.15f, 0.15f), Copper = new(0.80f, 0.44f, 0.24f), Brass = new(0.84f, 0.63f, 0.26f), Green = new(0.10f, 0.26f, 0.20f);
    private static readonly Color Brick = new(0.40f, 0.21f, 0.15f), Wood = new(0.42f, 0.26f, 0.15f), Linen = new(0.92f, 0.88f, 0.78f), Blue = new(0.20f, 0.42f, 0.66f), Suds = new(0.80f, 0.90f, 0.92f);

    public static void Register(EntityModels models, World world)
    {
        void As(string name, string like) => models.Register(name, models.For(world.EntityDefs[like]));
        As(SteamDefs.SmallEngine, "open_engine");
        As(SteamDefs.SteamPump, "pump");
        As(SteamDefs.OldValve, "safety_valve");
        As(SteamDefs.Cock, "water_valve");
        models.Register(SteamDefs.TownMain, PlantModels.Facing(TownMain));
        models.Register(SteamDefs.Heater, PlantModels.Facing(Heater));
        models.Register("copper", PlantModels.Facing(WashCopper));
        models.Register("mangle", PlantModels.Facing(Mangle));
        models.Register("bath", PlantModels.Facing(Bath));
    }

    private static Node3D TownMain()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Iron, 0.5f), new(0.62f, 0.10f, 0.62f), 0.02f), new(0, 0.05f, 0));
        b.Rod(b.Paint(Blue, 0.4f), new(0, 0.05f, 0), new(0, 0.62f, 0), 0.12f, 16);
        b.Add(ModelKit.Disc(b.Paint(Brass, 0.3f), 0.17f, 0.08f, 0.02f, 24), new(0, 0.62f, 0));
        foreach (float z in new[] { -1f, 1f }) b.Rod(b.Paint(Blue, 0.4f), new(0, 0.5f, 0), new(0, 0.5f, z * 0.5f), 0.10f, 12);
        return b.Build("TownMain");
    }

    private static Node3D Heater()
    {
        var b = new ModelBuilder();
        b.Rod(b.Paint(Iron, 0.5f), new(0, 0, 0), new(0, 0.16f, 0), 0.16f, 16);
        b.Add(ModelKit.Disc(b.Paint(Copper, 0.3f), 0.34f, 0.62f, 0.05f, 28), new(0, 0.48f, 0));
        foreach (float y in new[] { 0.24f, 0.72f }) b.Add(ModelKit.Ring(b.Paint(Brass, 0.3f), 0.34f, 0.05f), new(0, y, 0));
        b.Rod(b.Paint(Iron, 0.5f), new(0, 0.78f, 0), new(0, 1.0f, 0), 0.08f, 12);
        return b.Build("Heater");
    }

    /// <summary>A wash copper: a round pan set in brick, with a wooden lid leaning on it.</summary>
    private static Node3D WashCopper()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Brick, 0.9f), new(1.80f, 0.72f, 1.80f), 0.04f), new(0, 0.36f, 0));
        b.Add(ModelKit.Box(b.Paint(Iron, 0.5f), new(1.86f, 0.06f, 1.86f), 0.02f), new(0, 0.74f, 0));
        b.Add(ModelKit.Disc(b.Paint(Copper, 0.25f), 0.72f, 0.16f, 0.05f, 36), new(0, 0.82f, 0));
        b.Add(ModelKit.Disc(b.Paint(Suds, 0.4f), 0.62f, 0.03f, 0.01f, 36), new(0, 0.90f, 0));
        b.Add(ModelKit.Disc(b.Paint(Wood, 0.8f), 0.58f, 0.05f, 0.01f, 28), new(0.72f, 0.52f, 0.98f), new(72, 0, 0));
        return b.Build("Copper");
    }

    /// <summary>A box mangle: rollers in an iron frame with a sheet between them.</summary>
    private static Node3D Mangle()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Green, 0.4f);
        foreach (float x in new[] { -0.82f, 0.82f })
        {
            b.Add(ModelKit.Box(iron, new(0.10f, 1.05f, 0.56f), 0.03f), new(x, 0.53f, 0));
            b.Add(ModelKit.Box(iron, new(0.16f, 0.08f, 0.86f), 0.02f), new(x, 0.04f, 0));
        }
        b.Add(ModelKit.Box(iron, new(1.70f, 0.09f, 0.16f), 0.02f), new(0, 1.04f, 0));
        b.Add(ModelKit.Box(b.Paint(Linen, 0.9f), new(1.30f, 0.02f, 0.70f), 0.01f), new(0, 0.63f, 0.20f), new(12, 0, 0));
        b.Rod(b.Paint(Iron, 0.4f), new(-1.0f, 0.5f, 0), new(-0.80f, 0.5f, 0), 0.07f, 12);
        return PropKit.Root("Mangle", b.Build("Body"), Roller(0.50f), Roller(0.76f, "Roller"));
    }

    private static MeshInstance3D Roller(float y, string name = "Spin")
    {
        var b = new ModelBuilder();
        b.Rod(b.Paint(Wood, 0.6f), new(-0.78f, 0, 0), new(0.78f, 0, 0), 0.115f, 20);
        b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.05f, 0.05f, 0.22f), 0.01f), new(-0.76f, 0, 0));
        var part = b.Build(name);
        part.Position = new(0, y, 0);
        return part;
    }

    /// <summary>A row of tubs behind a low wall of tiles.</summary>
    private static Node3D Bath()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(new Color(0.16f, 0.34f, 0.32f), 0.3f), new(2.86f, 0.56f, 1.86f), 0.03f), new(0, 0.28f, 0));
        for (int i = -1; i <= 1; i++)
        {
            b.Add(ModelKit.Box(b.Paint(Linen, 0.3f), new(0.80f, 0.12f, 1.50f), 0.05f), new(i * 0.92f, 0.60f, 0));
            b.Add(ModelKit.Box(b.Paint(new Color(0.42f, 0.68f, 0.76f), 0.1f), new(0.62f, 0.03f, 1.30f), 0.01f), new(i * 0.92f, 0.665f, 0));
            b.Rod(b.Paint(Brass, 0.3f), new(i * 0.92f, 0.60f, -0.82f), new(i * 0.92f, 0.94f, -0.70f), 0.03f, 8);
        }
        return b.Build("Bath");
    }
}
