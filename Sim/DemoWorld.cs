namespace Sim;

/// <summary>A small test scene: a two-storey house on a lawn, with snow, a sand heap and a pond.</summary>
public static class DemoWorld
{
    public const int Size = 32;
    /// <summary>One above the highest cell, i.e. the cut level that shows everything.</summary>
    public const int TopY = 9;

    public static World Create()
    {
        var w = new World(MaterialTable.CreateDefault());
        var m = w.Materials;
        ushort stone = m.Id("stone"), grass = m.Id("grass"), wood = m.Id("wood"), brick = m.Id("brick");
        ushort roof = m.Id("roof"), snow = m.Id("snow"), sand = m.Id("sand"), water = m.Id("water");

        // Ground.
        w.SetSolidBox(new(0, -1, 0), new(Size - 1, -1, Size - 1), stone);
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), grass);

        // House shell: footprint x 10..20, z 10..17.
        const int x0 = 10, x1 = 20, z0 = 10, z1 = 17;
        w.SetSolidBox(new(x0, 0, z0), new(x1, 0, z1), wood);                    // ground floor
        w.SetSolidBox(new(x0, 1, z0), new(x1, 7, z1), brick);                   // solid block...
        w.SetSolidBox(new(x0 + 1, 1, z0 + 1), new(x1 - 1, 3, z1 - 1), 0);       // ...hollow ground storey
        w.SetSolidBox(new(x0 + 1, 5, z0 + 1), new(x1 - 1, 7, z1 - 1), 0);       // ...hollow upper storey
        w.SetSolidBox(new(x0 + 1, 4, z0 + 1), new(x1 - 1, 4, z1 - 1), wood);    // upper floor
        w.SetSolidBox(new(x0, 8, z0), new(x1, 8, z1), roof);

        // Door and windows.
        w.SetSolidBox(new(14, 1, z0), new(14, 2, z0), 0);
        foreach (int y in new[] { 2, 6 })
        {
            w.SetSolid(new(12, y, z0), 0);
            w.SetSolid(new(17, y, z0), 0);
            w.SetSolid(new(x0, y, 13), 0);
            w.SetSolid(new(x1, y, 13), 0);
            w.SetSolid(new(15, y, z1), 0);
        }

        // Staircase along the back wall: eight half-metre steps up to the upper floor.
        const int stairZ = z1 - 1;
        w.SetSolidBox(new(11, 4, stairZ), new(17, 4, stairZ), 0); // stairwell opening
        for (int i = 0; i < 8; i++)
        {
            int x = 11 + i;
            int halfSteps = i + 1;
            int full = halfSteps / 2;
            for (int k = 0; k < full; k++) w.SetSolid(new(x, 1 + k, stairZ), wood);
            if (halfSteps % 2 == 1) w.SetSolid(new(x, 1 + full, stairZ), wood, CellShape.Slab);
        }

        // Snow field in front of the house, uneven depth.
        for (int z = 2; z <= 8; z++)
        for (int x = 3; x <= 28; x++)
        {
            double h = (Math.Sin(x * 0.7) + Math.Cos(z * 0.9) + 2.2) / 4.2;
            w.SetFill(new(x, 1, z), snow, (byte)Math.Clamp(h * 255, 20, 255));
        }

        // A deep drift against the west wall.
        for (int z = 11; z <= 16; z++)
        {
            w.SetFill(new(x0 - 1, 1, z), snow, 255);
            w.SetFill(new(x0 - 1, 2, z), snow, (byte)(60 + 30 * (z - 11)));
            w.SetFill(new(x0 - 2, 1, z), snow, 170);
            w.SetFill(new(x0 - 3, 1, z), snow, 70);
        }

        // Sand heap.
        for (int z = 20; z <= 26; z++)
        for (int x = 3; x <= 9; x++)
        {
            int d = Math.Max(Math.Abs(x - 6), Math.Abs(z - 23));
            int height = (3 - d) * 150; // in 1/255 cells
            for (int y = 1; height > 0; y++, height -= 255)
                w.SetFill(new(x, y, z), sand, (byte)Math.Min(height, 255));
        }

        // Pond.
        w.SetSolidBox(new(24, 0, 21), new(28, 0, 27), 0);
        for (int z = 21; z <= 27; z++)
        for (int x = 24; x <= 28; x++)
            w.SetFill(new(x, 0, z), water, 200);

        return w;
    }
}
