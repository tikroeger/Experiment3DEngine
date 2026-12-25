using Sim.Ai;

namespace Sim;

// Who sees what. One rule for everybody: what an NPC notices, what a view shows of the player's
// people and what rules ask for all end in NoticeabilityAt and NoticeabilityOf below. They work out the answer
// when asked and keep nothing. Standing questions with events are SightSim's (Sim/SightSim.cs).
public sealed partial class Simulation
{
    private SightSim? _sight;

    /// <summary>
    /// Questions about what a group sees, and watches that tell when something comes into its
    /// sight or goes out of it. Made at first use; a game that asks nothing pays nothing.
    /// </summary>
    public SightSim Sight => _sight ??= new SightSim(this);

    internal SightSim? SightIfAny => _sight;
    /// <summary>The agents as the list they are: going through it reserves no memory.</summary>
    internal List<Agent> AgentList => _agents;

    private void WatchSight() =>
        OnDemand(SightSim.StateKey, SightSim.StateVersion, () => _sight != null, () => _ = Sight, SightSim.Check);

    internal void AddSightSystem(Action<StepInfo> run) => AddEngineSystem(SightSim.SystemName, StepPhase.AfterAgents, SightSim.SystemOrder, rank: 0, run);

    /// <summary>The scenario hears of it before the game does, so that a file the game saves then holds what the rules made of it.</summary>
    internal void TellSight(SightWatch watch, bool seen) => _scenario?.Saw(watch, seen);

    /// <summary>
    /// The eyes of agents without a brain, such as the player's people: a wide view to 24 m,
    /// but in (almost) complete darkness no further than their hands reach. The game's to set, for all of them; a rule of the game and so not saved.
    /// </summary>
    public SenseConfig PeoplesSenses
    {
        get => _peoplesSenses;
        set => _peoplesSenses = value ?? throw new ArgumentNullException(nameof(value));
    }
    private SenseConfig _peoplesSenses = new() { FovRadians = Math.PI, ViewRange = 24, MinLight = 8 };

    /// <summary>What an agent sees with: the senses of its brain if it has one, otherwise <see cref="PeoplesSenses"/>.</summary>
    public SenseConfig SensesOf(Agent agent) => _npcs?.BrainOf(agent)?.Senses ?? _peoplesSenses;

    /// <summary>The light people see by: that of the NPCs if they were given a map of their own, otherwise <see cref="Lights"/>; null for full light everywhere.</summary>
    internal LightMap? LightToSeeBy => _npcs?.Light ?? _lights;

    /// <summary>
    /// How noticeable one agent is to another right now, 0 (not to be seen) to 1. The same for
    /// everybody: an NPC's <see cref="NpcBrain.NoticeabilityOf(Agent)"/> is this.
    /// </summary>
    public double NoticeabilityOf(Agent viewer, Agent other) => NoticeabilityOf(viewer, SensesOf(viewer), other);

    /// <summary>How noticeable a place is to an agent right now, 0 (not to be seen) to 1.</summary>
    public double NoticeabilityOf(Agent viewer, Int3 cell) => NoticeabilityOf(viewer, SensesOf(viewer), cell, inDark: false);

    internal double NoticeabilityOf(Agent viewer, SenseConfig cfg, Agent other)
    {
        if (!other.Present) return 0; // nobody sees one who is not there
        if (other.Spirit is { } spirit && (spirit.Hidden || spirit.Body.Seen != null)) return SpiritNoticeability(viewer, cfg, other, spirit);
        double n = NoticeabilityAt(viewer, cfg, FeetOf(other), low: IsCrawling(other));
        return n > 0 ? Seen(n, VisibilityOf(other)) : 0;
    }

    /// <summary>Noticeability of anybody, made that of somebody who is seen more or less easily.</summary>
    internal static double Seen(double noticeability, double visibility) => Math.Min(noticeability * visibility, 1);

    /// <summary>Of anybody whose feet are at a point: by the head, or by the body if that is hidden.</summary>
    /// <param name="who">Who is thought to stand in <paramref name="standing"/>, with the lights it carries; null for things as they are.</param>
    /// <param name="low">On hands and knees there.</param>
    internal double NoticeabilityAt(Agent viewer, SenseConfig cfg, Vec3d feet, Agent? who = null, Int3 standing = default, bool low = false)
    {
        if (!viewer.Present) return 0; // taken out or gone: it watches nothing
        var (x, y, z) = feet;
        var (from, eye) = (FeetOf(viewer), EyesOf(viewer));
        double dx = x - from.X, dy = y - from.Y, dz = z - from.Z;
        double d2 = dx * dx + dy * dy + dz * dz;
        if (d2 >= cfg.ViewRange * cfg.ViewRange) return 0;
        double fov = d2 <= cfg.ProximityRange * cfg.ProximityRange ? 2 * Math.PI : cfg.FovRadians;

        var head = new Vec3d(x, y + (low ? LowEyes : Perception.EyeHeight), z);
        if (!Perception.InViewCone(eye, viewer.Facing, fov, cfg.ViewRange, head)) return 0;
        var seen = head;
        if (!Perception.HasLineOfSight(World, eye, head))
        {
            seen = new Vec3d(x, y + (low ? LowHands : 0.8), z);
            if (!Perception.HasLineOfSight(World, eye, seen)) return 0;
        }
        var map = LightToSeeBy;
        byte light = map == null ? (byte)255 : who == null ? map.LightAt(seen.Cell) : map.LightIfAt(seen.Cell, who, standing);
        if (light < cfg.MinLight && d2 > cfg.ProximityRange * cfg.ProximityRange) return 0;
        return Perception.Noticeability(eye.DistanceTo(seen), cfg.ViewRange, light, cfg.DarkNoticeability);
    }

    /// <param name="inDark">Whether the place shows however dark it is: as if it lay in full light.</param>
    internal double NoticeabilityOf(Agent viewer, SenseConfig cfg, Int3 cell, bool inDark)
    {
        var eye = EyesOf(viewer);
        var point = Vec3d.CentreOf(cell);
        double dx = point.X - eye.X, dy = point.Y - eye.Y, dz = point.Z - eye.Z;
        double d2 = dx * dx + dy * dy + dz * dz;
        if (d2 >= cfg.ViewRange * cfg.ViewRange) return 0;
        bool near = d2 <= cfg.ProximityRange * cfg.ProximityRange;
        if (!Perception.InViewCone(eye, viewer.Facing, near ? 2 * Math.PI : cfg.FovRadians, cfg.ViewRange, point)) return 0;
        if (!Perception.CanSeeCell(World, eye, cell)) return 0;
        byte light = inDark ? (byte)255 : LightToSeeBy?.LightAt(cell) ?? 255;
        if (light < cfg.MinLight && !near) return 0;
        return Perception.Noticeability(Math.Sqrt(d2), cfg.ViewRange, light, cfg.DarkNoticeability);
    }
}
