using Sim;
using Sim.Ai;

namespace SnowDay;

/// <summary>
/// The first level: a small house in a fenced yard, a garden path to the gate, a
/// pavement, and the road with the bus stop. A neighbour lives next door.
/// </summary>
public sealed class SmallHouse : SnowLevel
{
    private const int Width = 56, Depth = 30;
    public const int RoadZ0 = 1, RoadZ1 = 4, PavementZ = 5, FenceZ = 7;
    public const int HouseX0 = 12, HouseX1 = 21, HouseZ0 = 14, HouseZ1 = 21;
    public const int DoorX = 16, GateX0 = 16, GateX1 = 17;
    /// <summary>The house next door, closer to the road than Dad's.</summary>
    private const int NeighbourX0 = 40, NeighbourX1 = 49, NeighbourZ0 = 11, NeighbourZ1 = 18, NeighbourDoorX = 44;

    public override string Name => "The small house";
    public override int SizeX => Width;
    public override int SizeZ => Depth;
    public override Area House => new(HouseX0, HouseZ0, HouseX1, HouseZ1);
    public override Int3 FrontDoor => new(DoorX, 1, HouseZ0);
    public override Int3 Bed => new(14, 1, 19);
    public override Int3 Fireplace => new(HouseX1, 1, 18);
    public override Int3 BusStop => new(25, 1, RoadZ1);
    public override Int3 Letterbox => new(34, 1, 6);
    public override Int3 Centre => new(18, 1, 12);

    public override IReadOnlyList<Street> Streets { get; } =
        [new(new Area(0, RoadZ0, Width - 1, RoadZ1), Ridge: new Area(0, PavementZ, Width - 1, PavementZ))];

    public override IReadOnlyList<JobSite> Jobs { get; } =
    [
        new("Post office", "dig out the letterbox", 20, Cells(34, PavementZ, 35, PavementZ)),
        new("Mrs Lindqvist", "clear the path next door", 45, Cells(NeighbourDoorX, PavementZ, NeighbourDoorX, NeighbourZ0 - 1)),
    ];

    public override IReadOnlyList<Neighbour> Neighbours { get; } =
    [
        new("Mrs Lindqvist", new Int3(NeighbourDoorX, 1, NeighbourZ0), Shelter: new Int3(NeighbourDoorX, 1, NeighbourZ0 + 3), Stroll:
            [new Waypoint(new Int3(34, 1, RoadZ1), Wait: 6, Facing: 0), new Waypoint(new Int3(NeighbourDoorX, 1, NeighbourZ0 - 2), Wait: 20, Facing: Math.PI)]),
    ];

    public override int LastDay => 14;
    public override SnowLevel Next => new CornerHouse();

    public override World Create()
    {
        var w = new World(CreateMaterials());
        var m = w.Materials;
        ushort stone = m.Id("stone"), grass = m.Id("grass"), wood = m.Id("wood"), brick = m.Id("brick");
        ushort roof = m.Id("roof"), road = m.Id("road"), paving = m.Id("paving"), fence = m.Id("fence");

        // Ground, road, pavement, garden path.
        w.SetSolidBox(new(0, -1, 0), new(Width - 1, -1, Depth - 1), stone);
        w.SetSolidBox(new(0, 0, 0), new(Width - 1, 0, Depth - 1), grass);
        w.SetSolidBox(new(0, 0, RoadZ0), new(Width - 1, 0, RoadZ1), road);
        w.SetSolidBox(new(0, 0, PavementZ), new(Width - 1, 0, PavementZ), paving);
        w.SetSolidBox(new(GateX0, 0, PavementZ + 1), new(GateX1, 0, HouseZ0 - 1), paving);
        w.SetSolidBox(new(NeighbourDoorX, 0, PavementZ + 1), new(NeighbourDoorX + 1, 0, NeighbourZ0 - 1), paving);

        BuildFence(w, 3, 32, FenceZ, 28, GateX0, fence);
        BuildFence(w, 36, 54, FenceZ, 28, NeighbourDoorX, fence);

        BuildHouse(w, HouseX0, HouseX1, HouseZ0, HouseZ1, brick, roof, wood);
        BuildHouse(w, NeighbourX0, NeighbourX1, NeighbourZ0, NeighbourZ1, wood, roof, wood);
        // The door next door stands open for Mrs Lindqvist.
        w.SetFace(new(NeighbourDoorX, 1, NeighbourZ0), Axis.Z, 0);
        w.SetFace(new(NeighbourDoorX, 2, NeighbourZ0), Axis.Z, 0);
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

        BuildShed(w, 26, 22, wood, roof);
        return w;
    }
}
