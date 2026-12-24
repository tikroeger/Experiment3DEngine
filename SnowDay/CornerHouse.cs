using Sim;
using Sim.Ai;

namespace SnowDay;

/// <summary>
/// The second level: a house on a corner, set well back from the main road. The front drive
/// is long but leads straight to the bus. The side gate is close, but the plough only gets
/// to the side street at twenty past seven.
/// </summary>
public sealed class CornerHouse : SnowLevel
{
    private const int Width = 52, Depth = 36;
    private const int RoadZ0 = 1, RoadZ1 = 4, PavementZ = 5, FenceZ = 7, FenceBackZ = 34;
    private const int HouseX0 = 28, HouseX1 = 37, HouseZ0 = 20, HouseZ1 = 27;
    private const int DoorX = 32, SideDoorZ = 22;
    private const int SidePavementX = 43, SideX0 = 44, SideX1 = 47;
    private const int KioskX0 = 4, KioskX1 = 9, KioskZ0 = 7, KioskZ1 = 11;
    public const int SidePloughAt = 7 * 60 + 20;

    public override string Name => "The corner house";
    public override int SizeX => Width;
    public override int SizeZ => Depth;
    public override Area House => new(HouseX0, HouseZ0, HouseX1, HouseZ1);
    public override Int3 FrontDoor => new(DoorX, 1, HouseZ0);
    public override Int3 Bed => new(30, 1, 25);
    public override Int3 Fireplace => new(HouseX1, 1, 25);
    public override Int3 BusStop => new(20, 1, RoadZ1);
    public override Int3 Letterbox => new(40, 1, 6);
    public override Area? KioskFront => new Area(KioskX0, KioskZ0, KioskX1, KioskZ0);
    public override Int3 Centre => new(30, 1, 14);
    /// <summary>On the side street, in front of the side gate.</summary>
    public static readonly Int3 SideStreet = new(SideX0, 1, SideDoorZ);

    public override string Hint => $"The side street is ploughed at {SnowDayGame.FormatClock(SidePloughAt)}: a short way out, but a late one";

    public override IReadOnlyList<Street> Streets { get; } =
    [
        new(new Area(0, RoadZ0, Width - 1, RoadZ1), Ridge: new Area(0, PavementZ, Width - 1, PavementZ)),
        new(new Area(SideX0, PavementZ, SideX1, Depth - 1), Ridge: new Area(SidePavementX, PavementZ + 1, SidePavementX, Depth - 1), SidePloughAt),
    ];

    public override IReadOnlyList<JobSite> Jobs { get; } =
    [
        new("Post office", "dig out the letterbox", 25, Cells(40, PavementZ, 41, PavementZ)),
        new("Mr Okafor", "clear the front of the kiosk", 60, Cells(KioskX0, KioskZ0 - 1, KioskX1, KioskZ0 - 1)),
    ];

    public override IReadOnlyList<Neighbour> Neighbours { get; } =
    [
        new("Mr Okafor", new Int3(KioskX0, 1, KioskZ0), Shelter: new Int3(KioskX0 + 2, 1, KioskZ0 + 3), Stroll:
            [new Waypoint(new Int3(KioskX1 - 1, 1, KioskZ0 - 1), Wait: 15, Facing: Math.PI), new Waypoint(new Int3(KioskX0 + 1, 1, KioskZ0 - 1), Wait: 15, Facing: Math.PI)]),
    ];

    public override World Create()
    {
        var w = new World(CreateMaterials());
        var m = w.Materials;
        ushort stone = m.Id("stone"), grass = m.Id("grass"), wood = m.Id("wood"), brick = m.Id("brick");
        ushort roof = m.Id("roof"), road = m.Id("road"), paving = m.Id("paving"), fence = m.Id("fence");

        // Ground, both streets with their pavements, the drive and the side path.
        w.SetSolidBox(new(0, -1, 0), new(Width - 1, -1, Depth - 1), stone);
        w.SetSolidBox(new(0, 0, 0), new(Width - 1, 0, Depth - 1), grass);
        w.SetSolidBox(new(0, 0, RoadZ0), new(Width - 1, 0, RoadZ1), road);
        w.SetSolidBox(new(0, 0, PavementZ), new(Width - 1, 0, PavementZ), paving);
        w.SetSolidBox(new(SidePavementX, 0, PavementZ), new(SidePavementX, 0, Depth - 1), paving);
        w.SetSolidBox(new(SideX0, 0, PavementZ), new(SideX1, 0, Depth - 1), road);
        w.SetSolidBox(new(DoorX, 0, PavementZ + 1), new(DoorX + 1, 0, HouseZ0 - 1), paving);
        w.SetSolidBox(new(HouseX1 + 1, 0, SideDoorZ), new(SidePavementX, 0, SideDoorZ), paving);
        w.SetSolidBox(new(KioskX0, 0, PavementZ + 1), new(KioskX1, 0, KioskZ0 - 1), paving);

        BuildFence(w, 12, SidePavementX, FenceZ, FenceBackZ, DoorX, fence);
        w.SetFace(new(SidePavementX, 1, SideDoorZ), Axis.X, 0);
        w.SetFace(new(SidePavementX, 1, SideDoorZ + 1), Axis.X, 0);

        // Front door, side door and windows.
        BuildHouse(w, HouseX0, HouseX1, HouseZ0, HouseZ1, brick, roof, wood);
        for (int y = 1; y <= 2; y++)
        {
            w.SetFace(new(DoorX, y, HouseZ0), Axis.Z, 0);
            w.SetFace(new(HouseX1 + 1, y, SideDoorZ), Axis.X, 0);
        }
        foreach (int x in new[] { 29, 35 }) w.SetFace(new(x, 2, HouseZ0), Axis.Z, 0);
        w.SetFace(new(HouseX0, 2, 23), Axis.X, 0);
        w.SetSolidBox(Fireplace, Fireplace with { Y = RoofY + 1 }, stone);

        // The kiosk, its counter open to the pavement, with a door at the end.
        BuildHouse(w, KioskX0, KioskX1, KioskZ0, KioskZ1, wood, roof, wood);
        for (int x = KioskX0; x < KioskX1; x++) w.SetFace(new(x, 2, KioskZ0), Axis.Z, 0);
        w.SetFace(new(KioskX0, 1, KioskZ0), Axis.Z, 0);

        BuildShed(w, 16, 28, wood, roof);
        return w;
    }
}
