using Sim;

namespace Brigade;

// Which way somebody goes. The engine finds the shortest way and knows nothing of fire; here a way costs more
// the worse the places on it are, and what somebody would not walk into is no way at all.
// (Nav offers its neighbours but takes no costs of a game's own, hence a search of our own.)
public sealed partial class BrigadeGame
{
    /// <summary>How much somebody dares.</summary>
    public enum Courage : byte
    {
        /// <summary>Somebody of the house, alone: not into thick smoke, not into heat.</summary>
        Alone,
        /// <summary>Somebody of the house with a hand to hold.</summary>
        Led,
        /// <summary>The crew: through smoke and some heat, not into a fire.</summary>
        Crew,
    }

    private bool _ignoreLocks;
    private readonly List<(Int3 Cell, float Cost)> _around = new();
    private readonly PriorityQueue<Int3, (float, long)> _open = new();
    private readonly Dictionary<Int3, (Int3 From, float Cost)> _reached = new();
    private const int MaxLooked = 4000;

    private static Courage CourageOf(Person p) => p.IsCrew ? Courage.Crew : p.Leader >= 0 ? Courage.Led : Courage.Alone;

    /// <summary>Would somebody walk into a cell, as bad as it is there?</summary>
    public static bool Dares(Courage courage, in Danger d) => courage switch
    {
        Courage.Crew => d.Hot < 280 && d.Flames < 6,
        Courage.Led => d.Hot < 160 && d.Flames < 2,
        _ => d.Hot < 75 && d.Flames == 0 && d.Smoke < 80,
    };

    /// <summary>What the danger of a cell adds to the length of a way through it, in metres.</summary>
    private static float CostOf(Courage courage, in Danger d)
    {
        float cost = d.Smoke / (courage == Courage.Crew ? 90f : 30f) + d.Flames * 5 + (d.Creaks ? 12 : 0);
        int bearable = courage == Courage.Crew ? 90 : 50;
        return d.Hot > bearable ? cost + (d.Hot - bearable) / 8f : cost;
    }

    /// <summary>
    /// The best way from where somebody is to the first cell that <paramref name="goal"/> accepts, without the
    /// cell they are in; empty if they are there; null if there is none they dare to go.
    /// </summary>
    /// <param name="near">Something no farther than the goal, in metres, to look in the right direction first. Null looks everywhere.</param>
    /// <param name="throughLocks">Count locked doors as if they could be opened.</param>
    /// <param name="fearless">Go whatever it is like there: to know whether there would be a way at all.</param>
    public List<Int3>? FindWay(Person p, Func<Int3, bool> goal, Int3? near = null, bool throughLocks = false, bool fearless = false) =>
        // Leaping over what has burnt away is only for those who have no other way.
        Look(p, goal, near, throughLocks, fearless, leaps: false) ?? Look(p, goal, near, throughLocks, fearless, leaps: true);

    private List<Int3>? Look(Person p, Func<Int3, bool> goal, Int3? near, bool throughLocks, bool fearless, bool leaps)
    {
        // Those who hold the nozzle do not leap, and where all steps are whole there is nothing to leap over.
        if (leaps && (Holder == p || !StairsBroken)) return null;
        var start = p.Agent.Moving ? p.Agent.Goal ?? p.Cell : p.Cell;
        if (goal(start)) return [];
        var courage = CourageOf(p);
        var stairs = Stairs;
        _open.Clear();
        _reached.Clear();
        _reached[start] = (start, 0);
        long order = 0;
        _open.Enqueue(start, (0, 0));
        _ignoreLocks = throughLocks;
        try
        {
            for (int looked = 0; looked < MaxLooked && _open.TryDequeue(out var cell, out var reckoned); looked++)
            {
                float sofar = _reached[cell].Cost;
                if (reckoned.Item1 > sofar + Left(cell) + 0.001f) continue; // a better way here was found since
                if (cell != start && goal(cell)) return WayTo(start, cell);
                var here = DangerAt(cell);
                bool stuck = !fearless && !Dares(courage, here);
                Nav.Neighbours(World, cell, _around, ignoreFill: true, mover: p.Agent);
                if (leaps && stairs.Contains(cell)) AddLeaps(p, cell);
                foreach (var (next, length) in _around)
                {
                    var there = DangerAt(next);
                    // Whoever is in a bad place already may go on to one that is no worse.
                    if (!fearless && !Dares(courage, there) && !(stuck && there.Hot <= here.Hot + 20 && there.Flames <= here.Flames)) continue;
                    float cost = sofar + length + (fearless ? 0 : CostOf(courage, there));
                    if (_reached.TryGetValue(next, out var before) && before.Cost <= cost) continue;
                    _reached[next] = (cell, cost);
                    _open.Enqueue(next, (cost + Left(next), ++order));
                }
            }
        }
        finally { _ignoreLocks = false; }
        return null;

        float Left(Int3 c)
        {
            if (near is not { } n) return 0;
            float dx = Math.Abs(c.X - n.X), dz = Math.Abs(c.Z - n.Z);
            return Math.Max(dx, dz);
        }
    }

    /// <summary>The stairwell from the ground floor to the roof.</summary>
    private Box3 Stairs => new(World.Zones["s1.stairwell"].Bounds.Min, new Int3(World.Zones["s1.stairwell"].Bounds.Max.X, House.Max.Y, World.Zones["s1.stairwell"].Bounds.Max.Z));
    private bool StairsBroken
    {
        get
        {
            ushort treads = World.Materials.Id("treads");
            int left = Stairs.Cells().Count(c => World.GetSolid(c) == treads);
            return left < 6 * (Call.Storeys - 1);
        }
    }

    private static readonly (int X, int Z)[] Straight = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>
    /// Where a step has burnt away one can still leap: down as far as a storey, up over a gap of one step. Nobody
    /// does that with the nozzle in hand.
    /// </summary>
    private void AddLeaps(Person p, Int3 cell)
    {
        if (Holder == p) return;
        foreach (var (dx, dz) in Straight)
        {
            for (int far = 1; far <= 2; far++)
            {
                var over = new Int3(cell.X + dx * far, cell.Y, cell.Z + dz * far);
                var before = new Int3(over.X - dx, over.Y + 1, over.Z - dz);
                if (World.WallBetween(before, over + Int3.Up) || World.GetSolid(over + Int3.Up) != MaterialTable.Air || DoorBetween(before, over + Int3.Up) is { IsOpen: false }) break;
                for (int dy = far == 2 ? 1 : 0; dy >= -3; dy--)
                {
                    var to = new Int3(over.X, over.Y + dy, over.Z);
                    if (World.GetSolid(to) != MaterialTable.Air && !Nav.IsStandable(World, to, ignoreFill: true)) break;
                    if (!Nav.IsStandable(World, to, ignoreFill: true)) { if (World.GetFace(to, Axis.Y) != MaterialTable.Air) break; continue; }
                    if (!Nav.CanStep(World, cell, to, ignoreFill: true, mover: p.Agent)) _around.Add((to, 9 + 5 * Math.Abs(dy)));
                    break;
                }
            }
        }
    }

    /// <summary>Is this a step only a leap can make? Two cells on, or farther down than a stair.</summary>
    private bool IsLeap(Person p, Int3 next)
    {
        if (!Stairs.Contains(p.Cell) || Holder == p || !Nav.IsStandable(World, next, ignoreFill: true)) return false;
        _around.Clear();
        AddLeaps(p, p.Cell);
        return _around.Any(a => a.Cell == next);
    }

    private List<Int3> WayTo(Int3 start, Int3 end)
    {
        var way = new List<Int3>();
        for (var c = end; c != start; c = _reached[c].From) way.Add(c);
        way.Reverse();
        return way;
    }

    public List<Int3>? FindWay(Person p, Int3 to, bool throughLocks = false, bool fearless = false) => FindWay(p, c => c == to, to, throughLocks, fearless);

    /// <summary>The way out into the street, or the yard if that is better.</summary>
    public List<Int3>? WayOut(Person p) => FindWay(p, Outside);

    /// <summary>The shut or open door between two neighbouring cells, or null.</summary>
    public Entity? DoorBetween(Int3 a, Int3 b)
    {
        if (a.X != b.X && a.Z != b.Z) return null;
        var level = new Int3(b.X, a.Y, b.Z);
        foreach (var e in World.Entities.Between(a, level))
            if (IsDoor(e)) return e;
        return null;
    }
}
