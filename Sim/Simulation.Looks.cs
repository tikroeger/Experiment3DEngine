namespace Sim;

/// <summary>What somebody looks at: a cell, a thing or another agent. Any of them can be given where one is asked for.</summary>
public readonly record struct LookTarget
{
    internal enum What : byte { Cell, Entity, Agent }

    internal LookTarget(What kind, Int3 cell, int id) => (Kind, Cell, Id) = (kind, cell, id);

    internal What Kind { get; }
    internal int Id { get; }
    /// <summary>The cell looked at; not used for a thing or an agent, which may move.</summary>
    public Int3 Cell { get; }
    /// <summary>The id of the thing looked at; null if it is something else.</summary>
    public int? EntityId => Kind == What.Entity ? Id : null;
    /// <summary>The id of the agent looked at; null if it is something else.</summary>
    public int? AgentId => Kind == What.Agent ? Id : null;

    public static implicit operator LookTarget(Int3 cell) => new(What.Cell, cell, 0);
    public static implicit operator LookTarget(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new(What.Entity, default, entity.Id);
    }
    public static implicit operator LookTarget(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return new(What.Agent, default, agent.Id);
    }
}

public sealed partial class Simulation
{
    /// <summary>Perhaps somebody looks at something: false costs nothing.</summary>
    private bool _anyLooks;

    /// <summary>
    /// Turns somebody to a cell, a thing or another agent, at once and without moving them, also while they work:
    /// <see cref="Agent.Facing"/> goes there, and with it what they see and notice. They follow what moves.
    /// Costs nothing, neither time nor action points, and does not touch their other orders.
    ///
    /// It lasts until they set out for somewhere or are pushed along; given to somebody who is walking, it begins when they have arrived.
    /// With <paramref name="hold"/> it lasts, also while they walk (backwards, if need be), until <see cref="LookAhead"/>.
    /// Either way it is over when what they look at is gone for good. While what they look at is nowhere, or right above them, they keep the direction they had.
    /// </summary>
    public OrderResult OrderLook(Agent agent, LookTarget at, bool hold = false)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (!agent.Present) return Reason.AgentAway;
        if (IsGone(at)) return Reason.TargetGone;
        if (at.AgentId == agent.Id) return Reason.Refused;
        agent.Look = at;
        agent.HoldsLook = hold;
        agent.LookBegun = !agent.Moving;
        _anyLooks = true;
        if (hold || agent.LookBegun) TurnTo(agent, at);
        return OrderResult.Ok;
    }

    /// <summary>Ends <see cref="OrderLook"/>: they keep the direction they have until walking or work turns them.</summary>
    public void LookAhead(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        agent.Look = null;
    }

    /// <summary>When all have walked and worked, and before anybody looks.</summary>
    private void TurnToLooks()
    {
        _anyLooks = false;
        foreach (var agent in _agents)
        {
            if (agent.Look is not { } at) continue;
            if (IsGone(at))
            {
                agent.Look = null;
                continue;
            }
            if (!agent.HoldsLook && agent.Moving)
            {
                if (agent.LookBegun) agent.Look = null;
                else _anyLooks = true;
                continue;
            }
            _anyLooks = true;
            if (!agent.Moving) agent.LookBegun = true;
            if (agent.Present) TurnTo(agent, at);
        }
    }

    private bool IsGone(LookTarget at) => at.Kind switch
    {
        LookTarget.What.Entity => World.Entities.Get(at.Id) == null,
        LookTarget.What.Agent => AgentById(at.Id) == null,
        _ => false,
    };

    private void TurnTo(Agent agent, LookTarget at)
    {
        if (PlaceOf(at) is not (var x, var z)) return;
        double dx = x - agent.X, dz = z - agent.Z;
        if (dx * dx + dz * dz > 1e-8) agent.Facing = Math.Atan2(dx, dz);
    }

    /// <summary>Where it is, seen from above; null if it is nowhere.</summary>
    private (double X, double Z)? PlaceOf(LookTarget at)
    {
        if (at.Kind == LookTarget.What.Cell) return (at.Cell.X + 0.5, at.Cell.Z + 0.5);
        if (at.Kind == LookTarget.What.Agent) return OfAgent(at.Id);
        if (World.Entities.Get(at.Id) is not { } thing) return null;
        var e = World.Entities.Outermost(thing);
        return e.Placement switch
        {
            EntityPlacement.Held => OfAgent(e.HolderId),
            EntityPlacement.None => _flights?.Of(e) is { } flight ? (flight.Position.X, flight.Position.Z) : null,
            _ => CentreOf(e),
        };

        (double, double)? OfAgent(int id) => AgentById(id) is { Present: true } who ? (who.X, who.Z) : null;
    }

    private const string LooksKey = "simulation.looks";

    private void AttachLooks()
    {
        World.Reloaded += () =>
        {
            _anyLooks = false;
            foreach (var a in _agents) a.Look = null;
        };
        World.AttachOptionalState(LooksKey, 1,
            w =>
            {
                int count = 0;
                foreach (var a in _agents) if (a.Look != null) count++;
                if (count == 0) return;
                w.Write(count);
                foreach (var a in _agents)
                {
                    if (a.Look is not { } at) continue;
                    w.Write(a.Id);
                    w.Write((byte)at.Kind);
                    if (at.Kind == LookTarget.What.Cell) { w.Write(at.Cell.X); w.Write(at.Cell.Y); w.Write(at.Cell.Z); }
                    else w.Write(at.Id);
                    w.Write((byte)((a.HoldsLook ? 1 : 0) | (a.LookBegun ? 2 : 0)));
                }
            },
            (r, _) =>
            {
                var looks = new List<(int Agent, LookTarget At, int Flags)>();
                for (int n = ReadCount(r, 1); n > 0; n--)
                {
                    int agent = r.ReadInt32();
                    var kind = (LookTarget.What)r.ReadByte();
                    if (agent < 0 || looks.Count > 0 && agent <= looks[^1].Agent || kind > LookTarget.What.Agent) throw Damaged("what somebody looks at");
                    var at = kind == LookTarget.What.Cell ? new LookTarget(kind, new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()), 0) : new LookTarget(kind, default, r.ReadInt32());
                    int flags = r.ReadByte();
                    if (at.Id < 0 || flags > 3) throw Damaged("what somebody looks at");
                    looks.Add((agent, at, flags));
                }
                // The agents are in place by now: their key comes first.
                return () =>
                {
                    foreach (var (id, at, flags) in looks)
                        if (AgentById(id) is { } agent) (agent.Look, agent.HoldsLook, agent.LookBegun, _anyLooks) = (at, (flags & 1) != 0, (flags & 2) != 0, true);
                };
            });
    }
}
