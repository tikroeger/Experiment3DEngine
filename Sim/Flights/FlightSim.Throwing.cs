namespace Sim;

/// <summary>A throw that has been thought out but not done: see <see cref="FlightSim.PlanThrow"/>.</summary>
/// <param name="From">Where it leaves the hand.</param>
/// <param name="Velocity">In mm/s, for <see cref="FlightSim.Launch(Entity, Vec3d, Int3, Agent?, string?)"/>.</param>
/// <param name="Path">Where it goes, to be drawn: <see cref="FlightPath.Reaches"/> says whether it gets to the target before it meets anything else.</param>
public sealed record ThrowPlan(Vec3d From, Int3 Velocity, FlightPath Path);

// People who throw. What they are able to is a rule of the game (ThrowSpeed); the foundation
// finds the arc.
public sealed partial class FlightSim
{
    /// <summary>The hand that throws is this far above the feet, in metres.</summary>
    public const double HandHeight = 1.4;
    /// <summary>Where somebody is aimed at who stands, above their feet.</summary>
    internal const double ChestHeight = 1.1;

    private Func<Agent, Entity, int>? _throwSpeed;
    private WorkCost _throwCost = new(0.6, 2);

    /// <summary>
    /// How fast an agent can throw a thing at most, in mm/s; 0 for not at all. Null, the default, is
    /// <see cref="UsualThrowSpeed"/> of its weight. Not saved: a game sets it at every start.
    /// </summary>
    public Func<Agent, Entity, int>? ThrowSpeed { get => _throwSpeed; set => _throwSpeed = value; }

    /// <summary>What the job <see cref="JobNames.ThrowAt"/> costs. Not saved, as <see cref="ThrowSpeed"/>.</summary>
    public WorkCost ThrowCost { get => _throwCost; set => _throwCost = value; }

    /// <summary>What a grown person manages, in mm/s: 14 m/s with a light thing, 11 with half a kilogram, 5 with five.</summary>
    public static int UsualThrowSpeed(double weight) =>
        (int)Math.Min(14_000, 1000 * Math.Sqrt(120 / (Math.Clamp(weight, 0, 1e6) + 0.4)));

    private int SpeedFor(Agent agent, Entity item) =>
        Math.Clamp(_throwSpeed != null ? _world.Ask(_throwSpeed, agent, item) : UsualThrowSpeed(_world.Entities.WeightOf(item)), 0, MaxSpeed);

    /// <summary>
    /// The speed along each axis (mm/s) with which something thrown at a point gets there, if nothing
    /// is in the way. Null if it is out of reach at that speed.
    /// </summary>
    /// <param name="speed">How fast it leaves, in mm/s.</param>
    /// <param name="gravity">As the <see cref="FlightRules.Gravity"/> of its type.</param>
    /// <param name="high">The high arc, over a wall, instead of the flat one.</param>
    public static Int3? Aim(Vec3d from, Vec3d target, int speed, int gravity = StandardGravity, bool high = false)
    {
        double x = target.X - from.X, y = target.Y - from.Y, z = target.Z - from.Z, flat = Math.Sqrt(x * x + z * z), far = Math.Sqrt(flat * flat + y * y);
        if (speed <= 0 || !(far > 0) || !double.IsFinite(far)) return null;
        double v = Math.Min(speed, MaxSpeed);
        if (gravity <= 0) return new((int)Math.Round(v * x / far), (int)Math.Round(v * y / far), (int)Math.Round(v * z / far));
        double g = gravity / 1000.0, vv = v * v / 1e6;
        if (flat < 1e-6) return vv < 2 * g * y ? null : new(0, (int)Math.Round(y > 0 ? v : -v), 0);
        double root = vv * vv - g * (g * flat * flat + 2 * y * vv);
        if (root < 0) return null;
        double slope = (vv + (high ? Math.Sqrt(root) : -Math.Sqrt(root))) / (g * flat), along = v / Math.Sqrt(1 + slope * slope);
        return new((int)Math.Round(along * x / flat), (int)Math.Round(along * slope), (int)Math.Round(along * z / flat));
    }

    /// <summary>The slowest throw that gets from one point to another, in mm/s.</summary>
    public static int LeastSpeed(Vec3d from, Vec3d target, int gravity = StandardGravity)
    {
        double x = target.X - from.X, y = target.Y - from.Y, z = target.Z - from.Z;
        double square = Math.Max(gravity, 0) / 1000.0 * (y + Math.Sqrt(x * x + y * y + z * z));
        return (int)Math.Min(Math.Ceiling(1000 * Math.Sqrt(Math.Max(square, 0))) + 1, int.MaxValue / 2);
    }

    /// <summary>
    /// How an agent would throw something into a cell: gently, so that it stays lying about there. Tries the flat arc
    /// and then the high one, and takes the first that gets there; if none does, the first there is, whose
    /// path then shows what is in the way. Null if it is too far, or cannot be thrown at all.
    /// </summary>
    public ThrowPlan? PlanThrow(Agent agent, Entity item, Int3 target)
    {
        Heights(target, null, out long slab, out long fill);
        double ground = Math.Max(slab, fill) / (double)UnitsPerCell;
        return Plan(agent, item, new Vec3d(target.X + 0.5, target.Y + Math.Min(ground + 0.05, 1), target.Z + 0.5), gently: true, (b, _) => b.Cell == target);
    }

    /// <summary>How an agent would throw something at somebody, where they stand now: with all their strength. See <see cref="PlanThrow(Agent, Entity, Int3)"/>.</summary>
    public ThrowPlan? PlanThrow(Agent agent, Entity item, Agent target) =>
        target == agent || !target.Present ? null
        : Plan(agent, item, new Vec3d(target.X, target.Y + _sim.HeightOn(target, ChestHeight, Simulation.LowHands), target.Z), gently: false, (_, met) => met.Agent == target);

    /// <summary>How an agent would throw something at a thing in the world: with all their strength. See <see cref="PlanThrow(Agent, Entity, Int3)"/>.</summary>
    public ThrowPlan? PlanThrow(Agent agent, Entity item, Entity target)
    {
        if (target == item) return null;
        var store = _world.Entities;
        if (target.Placement == EntityPlacement.Cells)
        {
            var size = target.Size;
            var middle = new Vec3d(target.Cell.X + size.X / 2.0, target.Cell.Y + size.Y / 2.0, target.Cell.Z + size.Z / 2.0);
            var cells = store.CellsOf(target);
            return Plan(agent, item, middle, gently: false, (b, met) => met.Thing == target || cells.Contains(b.Cell));
        }
        if (target.Placement != EntityPlacement.Face) return null;
        var faces = store.FacesOf(target);
        var centre = Vec3d.CentreOf(faces[faces.Count / 2].Cell);
        centre = target.Axis switch { Axis.X => centre with { X = target.Cell.X }, Axis.Y => centre with { Y = target.Cell.Y }, _ => centre with { Z = target.Cell.Z } };
        // On a wall it is the wall that is hit, in one of the faces it covers.
        return Plan(agent, item, centre, gently: false, (b, met) => met.Thing == target || met.With == Meets.Wall && faces.Contains(FaceRef.Between(b.Cell, met.Next)));
    }

    private ThrowPlan? Plan(Agent agent, Entity item, Vec3d target, bool gently, Func<Body, Contact, bool> aim)
    {
        if (!CanFly(item)) return null;
        int most = SpeedFor(agent, item), gravity = RulesOf(item.Def).Gravity;
        if (most <= 0) return null;
        var from = new Vec3d(agent.X, agent.Y + _sim.HeightOn(agent, HandHeight, Simulation.LowHands), agent.Z);
        int least = LeastSpeed(from, target, gravity);
        if (least > most) return null;
        int rotation = item.Placement is EntityPlacement.Cells or EntityPlacement.Face ? item.Rotation : -1;
        double weight = _world.Entities.WeightOf(item);
        // A gentle throw needs a little more than the least, or its two arcs were one.
        int soft = gravity > 0 ? Math.Min(most, least + least / 8) : Math.Min(most, 6000);
        ThrowPlan? first = null;
        foreach (var (speed, high) in gently ? stackalloc (int, bool)[] { (soft, false), (most, false), (soft, true), (most, true) }
                     : stackalloc (int, bool)[] { (most, false), (soft, false), (soft, true), (most, true) })
        {
            if (Aim(from, target, speed, gravity, high) is not { } velocity) continue;
            if (Preview(item.Def, item, weight, from, velocity, rotation, agent, aim) is not { } path) return null;
            var plan = new ThrowPlan(from, velocity, path);
            if (path.Reaches) return plan;
            first ??= plan;
        }
        return first;
    }

    /// <summary>
    /// An agent throws a thing it carries, at once and without a cost: for a game's own job or verb.
    /// To have it done as work, with its time and points, see <see cref="Simulation.OrderThrow(Agent, Entity, Int3)"/>.
    /// </summary>
    public Flight? Throw(Agent agent, Entity item, ThrowPlan plan) =>
        agent.Present && _world.Entities.CarrierOf(item) == agent.Id ? Launch(item, plan.From, plan.Velocity, agent) : null;
}
