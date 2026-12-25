using Godot;

// What the customers make of the power they buy, piece by piece.
public static partial class SteamScenery
{
    /// <summary>How many pieces a customer's goods come in.</summary>
    public const int Pieces = 8;

    /// <summary>
    /// One piece of what a customer makes, where it lies in the pile: planks of the joinery, bales of the weavers, newspapers of the printers, horses of the fairground,
    /// of which every other piece is the pole and its stand. Whoever is not known makes bales.
    /// </summary>
    public static Node3D Goods(string customer, int piece)
    {
        var root = new Node3D { Name = $"{customer}{piece}" };
        // Two by two, then the same on top.
        Vector3 At(float x, float y, float z) => new((piece & 1) == 0 ? -x / 2 : x / 2, piece / 4 * y, (piece & 2) == 0 ? -z / 2 : z / 2);
        switch (customer)
        {
            case "joinery":
                Put(root, Boards(3.0f, 1, 5, bearers: piece == 0), 0, 0, 90 + piece * 5 % 3 - 1, piece * 0.13f);
                break;
            case "fair":
                float z = piece / 2 * 1.05f - 1.45f;
                if (piece % 2 == 1) Put(root, RoundaboutHorse(stand: false), 0, z, 205, 0);
                else
                {
                    var b = new ModelBuilder();
                    HorseStand(b);
                    Put(root, b.Build("Stand"), 0, z, 205, 0);
                }
                break;
            case "printers":
                var here = At(1.02f, 0.49f, 0.82f);
                Put(root, Newspapers(), here.X, here.Z, piece * 37 % 9 - 4, here.Y);
                break;
            default:
                var place = At(1.14f, 0.62f, 0.96f);
                Put(root, Bales(0.62f, true, (0, 0, 0, piece * 53 % 13 - 6)), place.X, place.Z, 0, place.Y);
                break;
        }
        return root;
    }

    private static void HorseStand(ModelBuilder b)
    {
        foreach (float turn in new[] { 0f, 90f }) b.Add(ModelKit.Box(Timber, new(1.3f, 0.12f, 0.16f), 0.01f), new(0, 0.06f, 0), new(0, turn, 0));
        b.Rod(Brass, new(0, 0.10f, 0), new(0, 2.35f, 0), 0.032f, 14);
        b.Add(SoftMesh.Ball(Brass, 0.06f, 0.06f, 0.06f, 14), new(0, 2.37f, 0));
    }

    /// <summary>Four corded piles of newspapers on a board, one with the yellow slip of the printing-house.</summary>
    private static Node3D Newspapers()
    {
        var b = new ModelBuilder();
        var paper = b.Paint(new(0.70f, 0.66f, 0.56f), 0.95f);
        var ink = b.Paint(new(0.24f, 0.22f, 0.20f), 0.95f);
        var cord = b.Paint(new(0.15f, 0.095f, 0.055f), 0.9f);
        b.Add(ModelKit.Box(Timber, new(0.96f, 0.06f, 0.74f), 0.01f), new(0, 0.03f, 0));
        foreach (int x in new[] { -1, 1 })
            foreach (int z in new[] { -1, 1 })
            {
                var at = new Vector3(x * 0.235f, 0.27f, z * 0.18f);
                b.Add(ModelKit.Box(paper, new(0.43f, 0.42f, 0.33f), 0.015f), at);
                b.Add(Flat(ink, new(0.34f, 0.004f, 0.09f)), at + new Vector3(0, 0.211f, -0.08f));
                for (int i = 0; i < 3; i++) b.Add(Flat(ink, new(0.34f, 0.004f, 0.016f)), at + new Vector3(0, 0.211f, 0.01f + i * 0.04f));
                b.Add(Flat(cord, new(0.018f, 0.432f, 0.342f)), at);
                b.Add(Flat(cord, new(0.442f, 0.432f, 0.018f)), at);
            }
        b.Add(Flat(b.Paint(SteamProps.MarkTone(3), 0.8f), new(0.20f, 0.006f, 0.15f)), new(0.235f, 0.489f, 0.18f), new(0, 14, 0));
        return b.Build("Newspapers");

        static BoxMesh Flat(Material m, Vector3 size) => new() { Size = size, Material = m };
    }
}
