using Sim;

namespace SnowDay;

/// <summary>
/// The fixed level of the snow game: a small house in a fenced yard, a garden
/// path to the gate, a pavement, and the road with the bus stop. A neighbour lives next door.
/// </summary>
public static class SnowLevel
{
    public const int SizeX = 56, SizeZ = 30;
    /// <summary>One above the highest cell.</summary>
    public const int TopY = 7;

    public const int RoadZ0 = 1, RoadZ1 = 4, PavementZ = 5, FenceZ = 7;
    public const int HouseX0 = 12, HouseX1 = 21, HouseZ0 = 14, HouseZ1 = 21, RoofY = 4;
    public const int DoorX = 16, GateX0 = 16, GateX1 = 17;

    /// <summary>The house next door, closer to the road than Dad's.</summary>
    public const int NeighbourX0 = 40, NeighbourX1 = 49, NeighbourZ0 = 11, NeighbourZ1 = 18, NeighbourDoorX = 44;

    /// <summary>The neighbour's path, from the pavement to the front door.</summary>
    public static readonly Int3[] NeighbourPath =
        Enumerable.Range(PavementZ, NeighbourZ0 - PavementZ).Select(z => new Int3(NeighbourDoorX, 1, z)).ToArray();
    /// <summary>Position of the letterbox, for display, and the pavement in front of it.</summary>
    public static readonly Int3 Letterbox = new(34, 1, 6);
    public static readonly Int3[] LetterboxPavement = { new(34, 1, PavementZ), new(35, 1, PavementZ) };

    /// <summary>Where the day starts: beside the bed.</summary>
    public static readonly Int3 Bed = new(14, 1, 19);
    /// <summary>Position of the bus stop sign, for display.</summary>
    public static readonly Int3 BusStopSign = new(25, 1, 5);
    /// <summary>The cell a route to work should aim for.</summary>
    public static readonly Int3 BusStop = new(25, 1, 4);

    public static bool IsIndoors(Int3 c) =>
        c.Y >= 1 && c.Y < RoofY && c.X >= HouseX0 && c.X <= HouseX1 && c.Z >= HouseZ0 && c.Z <= HouseZ1;

    /// <summary>Standing here counts as having reached the bus.</summary>
    public static bool IsBusStop(Int3 c) => c.Y == 1 && c.X >= 24 && c.X <= 26 && c.Z >= RoadZ1 && c.Z <= PavementZ;

    public static bool IsRoad(int z) => z >= RoadZ0 && z <= RoadZ1;

    public static MaterialTable CreateMaterials()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("road", MaterialKind.Solid, 0.25f, 0.26f, 0.29f));
        t.Add(new("paving", MaterialKind.Solid, 0.60f, 0.58f, 0.55f));
        t.Add(new("fence", MaterialKind.Solid, 0.80f, 0.70f, 0.52f));
        return t;
    }

    public static World Create()
    {
        var w = new World(CreateMaterials());
        var m = w.Materials;
        ushort stone = m.Id("stone"), grass = m.Id("grass"), wood = m.Id("wood"), brick = m.Id("brick");
        ushort roof = m.Id("roof"), road = m.Id("road"), paving = m.Id("paving"), fence = m.Id("fence");

        // Ground, road, pavement, garden path.
        w.SetSolidBox(new(0, -1, 0), new(SizeX - 1, -1, SizeZ - 1), stone);
        w.SetSolidBox(new(0, 0, 0), new(SizeX - 1, 0, SizeZ - 1), grass);
        w.SetSolidBox(new(0, 0, RoadZ0), new(SizeX - 1, 0, RoadZ1), road);
        w.SetSolidBox(new(0, 0, PavementZ), new(SizeX - 1, 0, PavementZ), paving);
        w.SetSolidBox(new(GateX0, 0, PavementZ + 1), new(GateX1, 0, HouseZ0 - 1), paving);
        w.SetSolidBox(new(NeighbourDoorX, 0, PavementZ + 1), new(NeighbourDoorX + 1, 0, NeighbourZ0 - 1), paving);

        BuildFence(w, 3, 32, GateX0, fence);
        BuildFence(w, 36, 54, NeighbourDoorX, fence);

        BuildHouse(w, HouseX0, HouseX1, HouseZ0, HouseZ1, brick, roof, wood);
        BuildHouse(w, NeighbourX0, NeighbourX1, NeighbourZ0, NeighbourZ1, wood, roof, wood);
        // Nobody is let in next door: the door is shut.
        w.SetFace(new(NeighbourDoorX, 1, NeighbourZ0), Axis.Z, roof);
        w.SetFace(new(NeighbourDoorX, 2, NeighbourZ0), Axis.Z, roof);
        w.SetFace(new(42, 2, NeighbourZ0), Axis.Z, 0);
        w.SetFace(new(47, 2, NeighbourZ0), Axis.Z, 0);

        // Front door and windows.
        w.SetFace(new(DoorX, 1, HouseZ0), Axis.Z, 0);
        w.SetFace(new(DoorX, 2, HouseZ0), Axis.Z, 0);
        w.SetFace(new(13, 2, HouseZ0), Axis.Z, 0);
        w.SetFace(new(19, 2, HouseZ0), Axis.Z, 0);
        w.SetFace(new(HouseX0, 2, 17), Axis.X, 0);
        w.SetFace(new(15, 2, HouseZ1 + 1), Axis.Z, 0);

        // Fireplace with a chimney through the roof.
        w.SetSolidBox(new(HouseX1, 1, 18), new(HouseX1, RoofY + 1, 18), stone);

        // A garden shed.
        for (int y = 1; y <= 2; y++)
        {
            for (int x = 26; x <= 28; x++)
            {
                w.SetFace(new(x, y, 22), Axis.Z, wood);
                w.SetFace(new(x, y, 25), Axis.Z, wood);
            }
            for (int z = 22; z <= 24; z++)
            {
                w.SetFace(new(26, y, z), Axis.X, wood);
                w.SetFace(new(29, y, z), Axis.X, wood);
            }
        }
        for (int z = 22; z <= 24; z++)
        for (int x = 26; x <= 28; x++)
            w.SetFace(new(x, 3, z), Axis.Y, roof);

        return w;
    }

    /// <summary>A fence around a yard, one cell high, with a two-cell gate onto the pavement.</summary>
    private static void BuildFence(World w, int fenceX0, int fenceX1, int gateX, ushort fence)
    {
        const int fenceBackZ = 28;
        for (int x = fenceX0; x < fenceX1; x++)
        {
            if (x < gateX || x > gateX + 1) w.SetFace(new(x, 1, FenceZ), Axis.Z, fence);
            w.SetFace(new(x, 1, fenceBackZ), Axis.Z, fence);
        }
        for (int z = FenceZ; z < fenceBackZ; z++)
        {
            w.SetFace(new(fenceX0, 1, z), Axis.X, fence);
            w.SetFace(new(fenceX1, 1, z), Axis.X, fence);
        }
    }

    /// <summary>A house of one storey with thin walls and a flat roof, still without openings.</summary>
    private static void BuildHouse(World w, int x0, int x1, int z0, int z1, ushort wall, ushort roof, ushort floor)
    {
        w.SetSolidBox(new(x0, 0, z0), new(x1, 0, z1), floor);
        for (int y = 1; y < RoofY; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                w.SetFace(new(x, y, z0), Axis.Z, wall);
                w.SetFace(new(x, y, z1 + 1), Axis.Z, wall);
            }
            for (int z = z0; z <= z1; z++)
            {
                w.SetFace(new(x0, y, z), Axis.X, wall);
                w.SetFace(new(x1 + 1, y, z), Axis.X, wall);
            }
        }
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
            w.SetFace(new(x, RoofY, z), Axis.Y, roof);
    }
}
