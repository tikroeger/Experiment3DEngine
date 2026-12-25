using System;
using Godot;

/// <summary>The coal store of the mill: a bay of planks between iron posts, full to the brim. A first model, until there is a better one.</summary>
public static class SteamCoalStore
{
    public static void Register(EntityModels models) => models.Register("coal_store", PlantModels.Facing(Build));

    private static Node3D Build()
    {
        const float wide = 4.9f, deep = 1.9f, high = 1.15f;
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.34f, 0.22f, 0.13f), 0.85f);
        var iron = b.Paint(new Color(0.13f, 0.12f, 0.12f), 0.5f);
        var brass = b.Paint(new Color(0.72f, 0.52f, 0.24f), 0.35f);
        for (int i = 0; i < 4; i++)
        {
            float y = 0.15f + i * 0.28f;
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(wood, new(wide, 0.25f, 0.07f), 0.015f), new(0, y, s * deep / 2));
                b.Add(ModelKit.Box(wood, new(0.07f, 0.25f, deep), 0.015f), new(s * wide / 2, y, 0));
            }
        }
        for (int i = 0; i < 4; i++)
            foreach (int s in new[] { -1, 1 })
            {
                var at = new Vector3((i / 3f - 0.5f) * wide, high / 2 + 0.05f, s * (deep / 2 + 0.03f));
                b.Add(ModelKit.Box(iron, new(0.11f, high + 0.1f, 0.09f), 0.02f), at);
                b.Add(ModelKit.Box(brass, new(0.15f, 0.06f, 0.13f), 0.02f), at + Vector3.Up * (high / 2 + 0.06f));
            }
        // The heap: higher in the middle, every lump its own size.
        var coal = b.Paint(new Color(0.07f, 0.07f, 0.08f), 0.35f);
        b.Add(ModelKit.Box(coal, new(wide - 0.1f, high - 0.15f, deep - 0.1f), 0.02f), new(0, high / 2 - 0.05f, 0));
        var random = new Random(5);
        for (int x = 0; x < 17; x++)
            for (int z = 0; z < 6; z++)
            {
                var at = new Vector2((x + 0.5f) / 17 - 0.5f, (z + 0.5f) / 6 - 0.5f);
                float hill = 0.45f * (1 - 4 * at.X * at.X) * (1 - 3 * at.Y * at.Y), size = 0.24f + 0.12f * (float)random.NextDouble();
                b.Add(ModelKit.Box(coal, new(size, hill + size, size), 0.05f), new(at.X * (wide - 0.3f), high - 0.15f + hill / 2, at.Y * (deep - 0.3f)));
            }
        return PropKit.Root("CoalStore", b.Build("Body"));
    }
}
