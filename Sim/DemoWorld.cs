namespace Sim;

/// <summary>
/// A small test scene: a two-storey house with thin walls on a lawn, with a
/// snow field, a drift, a sand heap and a pond.
/// </summary>
public static class DemoWorld
{
    public const int Size = 32;
    /// <summary>One above the highest cell, i.e. the cut level that shows everything.</summary>
    public const int TopY = 8;

    // House footprint in cells (inclusive). Walls sit on the outer faces.
    public const int HouseX0 = 10, HouseX1 = 19, HouseZ0 = 10, HouseZ1 = 16;
    /// <summary>Feet level of the upper storey.</summary>
    public const int UpperY = 4;
    public const int RoofY = 7;

    /// <summary>Where the party starts: in front of the door.</summary>
    public static readonly Int3[] PartyStart = { new(14, 1, 8), new(13, 1, 9), new(15, 1, 9) };

    public static World Create()
    {
        var w = new World(MaterialTable.CreateDefault());
        var m = w.Materials;
        ushort stone = m.Id("stone"), grass = m.Id("grass"), wood = m.Id("wood"), brick = m.Id("brick");
        ushort roof = m.Id("roof"), snow = m.Id("snow"), sand = m.Id("sand"), water = m.Id("water");

        // Ground.
        w.SetSolidBox(new(0, -1, 0), new(Size - 1, -1, Size - 1), stone);
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), grass);
        w.SetSolidBox(new(HouseX0, 0, HouseZ0), new(HouseX1, 0, HouseZ1), wood);

        // Outer walls, two storeys of three cells each.
        for (int y = 1; y < RoofY; y++)
        {
            for (int x = HouseX0; x <= HouseX1; x++)
            {
                w.SetFace(new(x, y, HouseZ0), Axis.Z, brick);
                w.SetFace(new(x, y, HouseZ1 + 1), Axis.Z, brick);
            }
            for (int z = HouseZ0; z <= HouseZ1; z++)
            {
                w.SetFace(new(HouseX0, y, z), Axis.X, brick);
                w.SetFace(new(HouseX1 + 1, y, z), Axis.X, brick);
            }
        }

        // Front door (two cells high) and windows on both storeys.
        w.SetFace(new(14, 1, HouseZ0), Axis.Z, 0);
        w.SetFace(new(14, 2, HouseZ0), Axis.Z, 0);
        foreach (int y in new[] { 2, 5 })
        {
            w.SetFace(new(11, y, HouseZ0), Axis.Z, 0);
            w.SetFace(new(17, y, HouseZ0), Axis.Z, 0);
            w.SetFace(new(13, y, HouseZ1 + 1), Axis.Z, 0);
            w.SetFace(new(HouseX0, y, 12), Axis.X, 0);
            w.SetFace(new(HouseX1 + 1, y, 12), Axis.X, 0);
        }

        // Interior wall on the ground floor, with a doorway.
        for (int y = 1; y <= 3; y++)
        for (int z = HouseZ0; z <= 13; z++)
            w.SetFace(new(16, y, z), Axis.X, wood);
        w.SetFace(new(16, 1, 12), Axis.X, 0);
        w.SetFace(new(16, 2, 12), Axis.X, 0);

        // Staircase along the back wall: six half-metre steps up to the upper storey.
        const int stairZ = HouseZ1, stairX0 = 11, steps = 6;
        for (int i = 0; i < steps; i++)
        {
            int x = stairX0 + i;
            int halfSteps = i + 1;
            int full = halfSteps / 2;
            for (int k = 0; k < full; k++) w.SetSolid(new(x, 1 + k, stairZ), wood);
            if (halfSteps % 2 == 1) w.SetSolid(new(x, 1 + full, stairZ), wood, CellShape.Slab);
        }

        // Upper floor (open above the stairs) and roof.
        for (int z = HouseZ0; z <= HouseZ1; z++)
        for (int x = HouseX0; x <= HouseX1; x++)
        {
            bool stairwell = z == stairZ && x >= stairX0 && x < stairX0 + steps;
            if (!stairwell) w.SetFace(new(x, UpperY, z), Axis.Y, wood);
            w.SetFace(new(x, RoofY, z), Axis.Y, roof);
        }

        // Snow field in front of the house, uneven depth.
        for (int z = 1; z <= 7; z++)
        for (int x = 3; x <= 28; x++)
        {
            double h = (Math.Sin(x * 0.7) + Math.Cos(z * 0.9) + 2.2) / 4.2;
            w.SetFill(new(x, 1, z), snow, (byte)Math.Clamp(h * 255, 20, 255));
        }

        // A deep drift against the west wall.
        for (int z = 11; z <= 15; z++)
        {
            w.SetFill(new(HouseX0 - 1, 1, z), snow, 255);
            w.SetFill(new(HouseX0 - 1, 2, z), snow, (byte)(60 + 30 * (z - 11)));
            w.SetFill(new(HouseX0 - 2, 1, z), snow, 170);
            w.SetFill(new(HouseX0 - 3, 1, z), snow, 70);
        }

        // Sand heap.
        for (int z = 21; z <= 27; z++)
        for (int x = 3; x <= 9; x++)
        {
            int d = Math.Max(Math.Abs(x - 6), Math.Abs(z - 24));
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
