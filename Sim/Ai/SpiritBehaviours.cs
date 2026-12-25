namespace Sim.Ai;

// Behaviours that suit those who haunt a place. They work for anybody with a brain, but make
// most sense for agents with a body of their own (AgentBody): the way is found for whatever
// the agent passes through, and what bars it bars these behaviours too.

/// <summary>
/// Drifts about the place it belongs to: around what it is bound to (<see cref="Tie"/>), else around
/// <see cref="NpcParameters.Centre"/> or <see cref="Centre"/>, up and down as well if it floats.
/// </summary>
public sealed class Haunt : Behaviour
{
    private Int3? _target;
    private double _pause;

    public Haunt() { Priority = 2; }

    /// <summary>Where it haunts if it is bound to nothing.</summary>
    public Int3 Centre { get; init; }
    /// <summary>How far it drifts, in cells.</summary>
    public int Radius { get; init; } = 6;
    /// <summary>How far above the place, if it floats.</summary>
    public int Height { get; init; } = 2;
    public double PauseMin { get; init; } = 2;
    public double PauseMax { get; init; } = 8;

    protected internal override string? Problem() => NotBelowZero(("radius", Radius), ("height", Height), ("pauseMin", PauseMin), ("pauseMax", PauseMax)) ?? (PauseMin > PauseMax ? "'pauseMin' is more than 'pauseMax'" : null);

    public override double Score(NpcBrain brain) => Priority;
    public override void Enter(NpcBrain brain) => _target = null;
    public override void Relocated(NpcBrain brain) => _target = null;

    public override void Update(NpcBrain brain, double dt)
    {
        if (_target == null)
        {
            _pause -= dt;
            if (_pause > 0) return;
            var home = brain.Sim.SpiritHome(brain.Agent) ?? brain.Parameters.Centre ?? Centre;
            if (brain.Agent.Body is { Floats: true } && Height > 0) home = home with { Y = home.Y + brain.Random(Height + 1) };
            _target = brain.RandomCellNear(home, brain.Parameters.Radius ?? Radius);
            if (_target == null) return;
        }
        if (brain.MoveTo(_target.Value) is MoveStatus.Arrived or MoveStatus.Failed)
        {
            _target = null;
            _pause = PauseMin + (PauseMax - PauseMin) * brain.RandomDouble();
        }
    }
}

/// <summary>
/// Follows somebody without being seen: keeps between <see cref="Near"/> and <see cref="Far"/> cells away, looks at
/// it, and as soon as it can be seen itself moves to a place near by where it cannot. Whom: <see cref="NpcParameters.Subject"/>,
/// else the nearest of <see cref="People"/>. Everybody in <see cref="People"/> counts as somebody who must not see it.
/// </summary>
public sealed class Stalk : Behaviour
{
    private Int3? _spot;
    private double _rest;

    public Stalk() { Priority = 20; }

    /// <summary>The tag of those it follows and hides from.</summary>
    public string People { get; init; } = "team:0";
    public int Near { get; init; } = 4;
    public int Far { get; init; } = 10;
    /// <summary>Follows nobody farther away than this, in cells.</summary>
    public int Range { get; init; } = 30;
    /// <summary>Seconds between two attempts to find a better place.</summary>
    public double RestSeconds { get; init; } = 1;

    protected internal override string? Problem() => NotBelowZero(("near", Near), ("far", Far), ("range", Range), ("restSeconds", RestSeconds)) ?? (Near > Far ? "'near' is more than 'far'" : null) ?? Scenarios.Scenario.NameProblem(People, "tag");

    public override double Score(NpcBrain brain) => brain.Nearest(People, Range) != null ? Priority : 0;
    public override void Enter(NpcBrain brain) => _spot = null;
    public override void Relocated(NpcBrain brain) => _spot = null;

    public override void Update(NpcBrain brain, double dt)
    {
        if (brain.Nearest(People, Range) is not { } prey) return;
        _rest -= dt;
        if (_spot is { } going)
        {
            if (brain.MoveTo(going) is not (MoveStatus.Arrived or MoveStatus.Failed)) return;
            _spot = null;
        }
        brain.FaceTowards(prey.X, prey.Z);
        double apart = brain.DistanceTo(prey);
        if (_rest > 0 || apart >= Near && apart <= Far && !brain.WouldBeSeen(brain.Agent.Cell, People)) return;
        _rest = RestSeconds;
        // The nearest of a few places at the right distance that nobody sees.
        double best = double.MaxValue;
        for (int i = 0; i < 12; i++)
        {
            if (brain.RandomCellNear(prey.Cell, Far) is not { } c) continue;
            double x = c.X + 0.5 - prey.X, y = c.Y - prey.Y, z = c.Z + 0.5 - prey.Z, d = Math.Sqrt(x * x + y * y + z * z);
            if (d < Near || d > Far || brain.DistanceTo(c) >= best || brain.WouldBeSeen(c, People)) continue;
            best = brain.DistanceTo(c);
            _spot = c;
        }
    }
}

/// <summary>
/// Appears before somebody and vanishes again. Hidden (<see cref="SpiritSim.Hide"/>) for a while, it then shows itself at a
/// place one of <see cref="People"/> has in view, looks at it, and is gone when it has been looked at for long enough, when
/// somebody comes too near, or when nobody has noticed it. For agents with a body of their own; others it does nothing for.
/// </summary>
public sealed class Apparition : Behaviour
{
    private bool _shown;
    private double _wait, _seen;

    public Apparition() { Priority = 30; }

    public string People { get; init; } = "team:0";
    /// <summary>How far from whom it appears before it shows itself, in cells.</summary>
    public int Near { get; init; } = 4;
    public int Far { get; init; } = 9;
    public double HiddenMin { get; init; } = 20;
    public double HiddenMax { get; init; } = 60;
    /// <summary>Seconds it stays once somebody sees it.</summary>
    public double SeenSeconds { get; init; } = 2;
    /// <summary>Seconds it stays if nobody does.</summary>
    public double UnseenSeconds { get; init; } = 10;
    /// <summary>Gone at once when somebody is this near, in cells.</summary>
    public double Shy { get; init; } = 2.5;

    protected internal override string? Problem() =>
        NotBelowZero(("near", Near), ("far", Far), ("hiddenMin", HiddenMin), ("hiddenMax", HiddenMax), ("seenSeconds", SeenSeconds), ("unseenSeconds", UnseenSeconds), ("shy", Shy))
        ?? (Near > Far ? "'near' is more than 'far'" : HiddenMin > HiddenMax ? "'hiddenMin' is more than 'hiddenMax'" : null) ?? Scenarios.Scenario.NameProblem(People, "tag");

    public override double Score(NpcBrain brain) => brain.Agent.Body != null ? Priority : 0;

    public override void Enter(NpcBrain brain) => Vanish(brain);

    /// <summary>What it does next is not for something hidden to do: it is seen again.</summary>
    public override void Exit(NpcBrain brain) => brain.Sim.Spirits.Hide(brain.Agent, false);

    private void Vanish(NpcBrain brain)
    {
        _shown = false;
        _wait = HiddenMin + (HiddenMax - HiddenMin) * brain.RandomDouble();
        brain.Sim.Spirits.Hide(brain.Agent, true);
    }

    public override void Update(NpcBrain brain, double dt)
    {
        var agent = brain.Agent;
        _wait -= dt;
        if (_shown)
        {
            var near = brain.Nearest(People, int.MaxValue);
            if (near != null) brain.FaceTowards(near.X, near.Z);
            if (brain.WouldBeSeen(agent.Cell, People)) _seen += dt;
            if (_seen >= SeenSeconds || _wait <= 0 || near != null && brain.DistanceTo(near) < Shy) Vanish(brain);
            return;
        }
        if (_wait > 0 || brain.Nearest(People, int.MaxValue) is not { } whom) return;
        _wait = 1; // the next attempt, if this one finds no place
        for (int i = 0; i < 8; i++)
        {
            if (brain.RandomCellNear(whom.Cell, Far) is not { } c || !Nav.IsStandable(brain.World, c, wadeBonus: agent.WadeBonus, mover: agent)) continue;
            double x = c.X + 0.5 - whom.X, y = c.Y - whom.Y, z = c.Z + 0.5 - whom.Z, d = x * x + y * y + z * z;
            if (d < (double)Near * Near || d > (double)Far * Far || brain.Sim.TieKeepsFrom(agent, c) || !brain.CellInViewOf(whom, c)) continue;
            _shown = true;
            _seen = 0;
            _wait = UnseenSeconds;
            brain.Sim.Appear(agent, c);
            return;
        }
    }
}

/// <summary>
/// Is drawn by light, people and noises, or shies away from them. Looks about every so often and moves on to a place it likes better.
/// </summary>
public sealed class Drawn : Behaviour
{
    private Int3? _target;
    private double _rest;

    public Drawn() { Priority = 5; }

    /// <summary>How much it is drawn to light: 1 as much as can be, −1 it flees it, 0 it does not care.</summary>
    public double Light { get; init; }
    /// <summary>The same for the nearest of <see cref="Whom"/>.</summary>
    public double People { get; init; }
    /// <summary>The same for the noise or sight it has noticed last (<see cref="NpcBrain.Interest"/>).</summary>
    public double Sound { get; init; }
    public string Whom { get; init; } = "team:0";
    /// <summary>How far it looks for a better place, in cells. People and noises matter within twice that.</summary>
    public int Radius { get; init; } = 8;
    public double RestSeconds { get; init; } = 2;
    /// <summary>How much better a place has to be before it moves, so that it does not flutter about.</summary>
    public double Margin { get; init; } = 0.1;

    protected internal override string? Problem() => NotBelowZero(("radius", Radius), ("restSeconds", RestSeconds), ("margin", Margin)) ?? Scenarios.Scenario.NameProblem(Whom, "tag");

    public override double Score(NpcBrain brain) => Priority;
    public override void Enter(NpcBrain brain) => _target = null;
    public override void Relocated(NpcBrain brain) => _target = null;

    public override void Update(NpcBrain brain, double dt)
    {
        _rest -= dt;
        if (_target is { } going)
        {
            if (brain.MoveTo(going) is not (MoveStatus.Arrived or MoveStatus.Failed)) return;
            _target = null;
        }
        if (_rest > 0) return;
        _rest = RestSeconds;
        var near = People == 0 ? null : brain.Nearest(Whom, (int)Math.Min(2L * Radius, int.MaxValue));
        var here = brain.Agent.Cell;
        double best = Liking(brain, here, near) + Margin;
        for (int i = 0; i < 10; i++)
        {
            if (brain.RandomCellNear(here, Radius) is not { } c || c == here) continue;
            double liking = Liking(brain, c, near);
            if (liking <= best) continue;
            best = liking;
            _target = c;
        }
    }

    private double Liking(NpcBrain brain, Int3 cell, Agent? near)
    {
        double liking = 0;
        if (Light != 0) liking += Light * brain.Sim.LightSeenAt(cell) / 255.0;
        if (near != null) liking += People * Closeness(cell, near.Cell);
        if (Sound != 0 && brain.Interest is { } heard) liking += Sound * Closeness(cell, heard.Cell);
        return liking;
    }

    private double Closeness(Int3 a, Int3 b)
    {
        double x = (double)a.X - b.X, y = (double)a.Y - b.Y, z = (double)a.Z - b.Z;
        return Math.Max(0, 1 - Math.Sqrt(x * x + y * y + z * z) / Math.Max(1, 2.0 * Radius));
    }
}

public sealed partial class NpcBrain
{
    /// <summary>The nearest present agent with a tag of scenario logic within so many cells, itself left out; <see cref="NpcParameters.Subject"/> before all others, however far.</summary>
    public Agent? Nearest(string tag, int within)
    {
        if (Parameters.Subject is { Present: true } subject) return subject;
        Agent? nearest = null;
        double best = (double)within * within;
        foreach (var a in Sim.AgentList)
        {
            if (a == Agent || !a.Present || !Sim.HasTag(a, tag)) continue;
            double d = DistanceTo(a);
            if (d * d > best) continue;
            best = d * d;
            nearest = a;
        }
        return nearest;
    }

    /// <summary>Would anybody with a tag see this NPC if it were in the middle of that cell, as it is seen and with the light there?</summary>
    public bool WouldBeSeen(Int3 cell, string tag)
    {
        double y = Nav.FeetHeight(World, cell);
        foreach (var a in Sim.AgentList)
            if (a != Agent && a.Present && Sim.HasTag(a, tag) && Sim.SeenShare(a, Agent, cell) > 0
                && Sim.NoticeabilityAt(a, Sim.SensesOf(a), new Vec3d(cell.X + 0.5, y, cell.Z + 0.5), Agent, cell) > 0) return true;
        return false;
    }

    /// <summary>Has somebody a clear view of whoever stood there, light and all?</summary>
    internal bool CellInViewOf(Agent viewer, Int3 cell) =>
        Sim.NoticeabilityAt(viewer, Sim.SensesOf(viewer), new Vec3d(cell.X + 0.5, Nav.FeetHeight(World, cell), cell.Z + 0.5)) > 0;
}
