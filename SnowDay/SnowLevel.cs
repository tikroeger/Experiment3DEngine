using Sim;

namespace SnowDay;

/// <summary>A strip of road the plough clears, and the pavement it throws the ridge onto.</summary>
/// <param name="PloughAt">When the plough comes, in minutes since midnight; 0 is before Dad gets up.</param>
public sealed record Street(Area Road, Area Ridge, int PloughAt = 0);

/// <summary>A rectangle of columns, both ends included.</summary>
public readonly record struct Area(int X0, int Z0, int X1, int Z1);

/// <summary>Work somebody in the street pays for.</summary>
public sealed record JobSite(string Client, string Task, int Pay, Int3[] Place);

/// <summary>
/// A fixed level of the snow game: where Dad lives, how the bus is reached, which streets
/// are ploughed and who needs help. It holds no state; <see cref="Create"/> builds the world.
/// </summary>
public abstract class SnowLevel
{
    /// <summary>One above the highest cell.</summary>
    public const int TopY = 7;
    protected const int RoofY = 4;

    public abstract string Name { get; }
    public abstract int SizeX { get; }
    public abstract int SizeZ { get; }

    /// <summary>Dad's house, inside the walls.</summary>
    public abstract Area House { get; }
    /// <summary>The cell just inside the front door, which faces the main road.</summary>
    public abstract Int3 FrontDoor { get; }
    /// <summary>Where the day starts: beside the bed.</summary>
    public abstract Int3 Bed { get; }
    public abstract Int3 Fireplace { get; }

    /// <summary>The cell a route to work should aim for: the edge of the road, with the pavement behind it.</summary>
    public abstract Int3 BusStop { get; }
    /// <summary>Position of the bus stop sign, for display.</summary>
    public Int3 BusStopSign => BusStop + new Int3(0, 0, 1);
    /// <summary>Position of the letterbox, for display.</summary>
    public abstract Int3 Letterbox { get; }
    /// <summary>The cells just inside the front wall of a kiosk facing the main road, for display. The outermost ones have a wall or a door, the others a counter.</summary>
    public virtual Area? KioskFront => null;
    /// <summary>What a camera should look at first.</summary>
    public abstract Int3 Centre { get; }

    public abstract IReadOnlyList<Street> Streets { get; }
    /// <summary>Something about this place the player should know, or nothing.</summary>
    public virtual string Hint => "";
    /// <summary>The clients take turns on weekdays, in this order.</summary>
    public abstract IReadOnlyList<JobSite> Jobs { get; }
    /// <summary>The clients who can be seen; an office has nobody standing around.</summary>
    public abstract IReadOnlyList<Neighbour> Neighbours { get; }

    /// <summary>The day after which the family moves to the next level, if there is one.</summary>
    public virtual int LastDay => int.MaxValue;
    public virtual SnowLevel? Next => null;

    public abstract World Create();

    public bool IsIndoors(Int3 c) =>
        c.Y >= 1 && c.Y < RoofY && c.X >= House.X0 && c.X <= House.X1 && c.Z >= House.Z0 && c.Z <= House.Z1;

    /// <summary>Standing here counts as having reached the bus.</summary>
    public bool IsBusStop(Int3 c) =>
        c.Y == 1 && Math.Abs(c.X - BusStop.X) <= 1 && c.Z >= BusStop.Z && c.Z <= BusStop.Z + 1;

    protected static MaterialTable CreateMaterials()
    {
        // Melting snow seeps away here. Real water has nowhere to drain in these levels: after one
        // day of thaw it stands in house and garden and nobody gets out.
        var t = new MaterialTable();
        var standard = MaterialTable.CreateDefault();
        for (ushort id = 1; id < standard.Count; id++)
            t.Add(standard[id].Name == "snow" ? standard[id] with { Melt = null, Evaporate = new(0, Into: "", Units: 1, Rate: 8) } : standard[id]);
        t.Add(new("road", MaterialKind.Solid, 0.25f, 0.26f, 0.29f));
        t.Add(new("paving", MaterialKind.Solid, 0.60f, 0.58f, 0.55f));
        t.Add(new("fence", MaterialKind.Solid, 0.80f, 0.70f, 0.52f));
        return t;
    }

    /// <summary>A row of cells on the ground, for a job or a path.</summary>
    protected static Int3[] Cells(int x0, int z0, int x1, int z1) =>
        (from z in Enumerable.Range(z0, z1 - z0 + 1) from x in Enumerable.Range(x0, x1 - x0 + 1) select new Int3(x, 1, z)).ToArray();

    /// <summary>A fence around a yard, one cell high, with a two-cell gate onto the pavement.</summary>
    protected static void BuildFence(World w, int x0, int x1, int z0, int z1, int gateX, ushort fence)
    {
        for (int x = x0; x < x1; x++)
        {
            if (x < gateX || x > gateX + 1) w.SetFace(new(x, 1, z0), Axis.Z, fence);
            w.SetFace(new(x, 1, z1), Axis.Z, fence);
        }
        for (int z = z0; z < z1; z++)
        {
            w.SetFace(new(x0, 1, z), Axis.X, fence);
            w.SetFace(new(x1, 1, z), Axis.X, fence);
        }
    }

    /// <summary>A shed of three by three cells, two high.</summary>
    protected static void BuildShed(World w, int x0, int z0, ushort wall, ushort roof)
    {
        for (int y = 1; y <= 2; y++)
        for (int i = 0; i < 3; i++)
        {
            w.SetFace(new(x0 + i, y, z0), Axis.Z, wall);
            w.SetFace(new(x0 + i, y, z0 + 3), Axis.Z, wall);
            w.SetFace(new(x0, y, z0 + i), Axis.X, wall);
            w.SetFace(new(x0 + 3, y, z0 + i), Axis.X, wall);
        }
        for (int z = z0; z < z0 + 3; z++)
        for (int x = x0; x < x0 + 3; x++)
            w.SetFace(new(x, 3, z), Axis.Y, roof);
    }

    /// <summary>A house of one storey with thin walls and a flat roof, still without openings.</summary>
    protected static void BuildHouse(World w, int x0, int x1, int z0, int z1, ushort wall, ushort roof, ushort floor)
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
