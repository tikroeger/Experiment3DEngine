namespace Sim;

// Agents, the factions and the turn-based state are saved with the world as the state block
// "simulation.agents" (see World.AttachState), so that a loaded save carries on exactly:
// an agent in mid-step finishes the step, one half-way through opening a chest finishes
// opening it, and the turn order stands where it stood.
//
// The key sorts after "entities" and blocks are delivered in order of key, so the
// entities an agent's order refers to are there when the agents are read.
//
// Loading keeps the Agent objects a game already holds: agents are matched by id (their
// position in the list), missing ones are created and surplus ones dropped. Per-game
// settings of the simulation itself (weather area, action point prices) are not saved.
public sealed partial class Simulation
{
    internal const string AgentStateKey = "simulation.agents";
    private const int AgentStateVersion = 2; // 2 adds the factions, and team and footstep loudness per agent

    /// <summary>Raised after agents and turn state were replaced by loading a save.</summary>
    public event Action? AgentsRestored;

    private void SaveAgents(BinaryWriter w)
    {
        w.Write(AgentStateVersion);

        w.Write((byte)Mode);
        w.Write(Round);
        w.Write(_turnIndex);
        w.Write(_order.Count);
        foreach (var a in _order) w.Write(a.Id);

        Factions.Save(w);

        w.Write(_agents.Count);
        foreach (var a in _agents)
        {
            w.Write(a.Name);
            w.Write(a.Team);
            w.Write(a.FootstepLoudness);
            w.Write(a.Speed);
            Write(w, a.Cell);
            w.Write(a.X); w.Write(a.Y); w.Write(a.Z);
            w.Write(a.Facing);
            w.Write(a.Goal != null);
            if (a.Goal is { } goal) Write(w, goal);

            w.Write(a.Path?.Count ?? -1);
            if (a.Path != null)
            {
                foreach (var c in a.Path) Write(w, c);
                w.Write(a.Next);
            }
            w.Write(a.StepCosts?.Count ?? -1);
            if (a.StepCosts != null)
                foreach (int cost in a.StepCosts) w.Write(cost);
            w.Write(a.FreeMove);

            w.Write(a.ShovelSize);
            w.Write(a.ShovelSeconds);
            w.Write(a.ThrowReach);
            w.Write(a.CanWork);
            w.Write(a.MaxActionPoints);
            w.Write(a.ActionPoints);
            w.Write(a.Initiative);
            w.Write(a.WadeBonus);
            w.Write(a.CarrySlots);
            w.Write(a.CarryCapacity);

            w.Write(a.WorkTimer);
            switch (a.Work)
            {
                case ShovelWork shovel:
                    w.Write((byte)1);
                    Write(w, shovel.Target);
                    break;
                case InteractWork interact:
                    w.Write((byte)2);
                    w.Write(interact.Target.Id);
                    w.Write(interact.Verb);
                    w.Write(interact.With?.Id ?? 0);
                    break;
                default:
                    w.Write((byte)0);
                    break;
            }
        }
    }

    private void LoadAgents(BinaryReader r)
    {
        int version = r.ReadInt32();
        if (version is < 1 or > AgentStateVersion) throw new InvalidDataException("World file has an agent block of an unknown version");
        var before = Mode;

        Mode = (TimeMode)r.ReadByte();
        Round = r.ReadInt32();
        _turnIndex = r.ReadInt32();
        var orderIds = new int[r.ReadInt32()];
        for (int i = 0; i < orderIds.Length; i++) orderIds[i] = r.ReadInt32();

        if (version >= 2) Factions.Load(r);

        int count = r.ReadInt32();
        if (count < 0) throw new InvalidDataException("World file has a corrupt agent block");
        if (_agents.Count > count) _agents.RemoveRange(count, _agents.Count - count);
        for (int id = 0; id < count; id++)
        {
            string name = r.ReadString();
            // An agent the game already holds stays the same object.
            if (id == _agents.Count) _agents.Add(new Agent { Id = id, Name = name });
            var a = _agents[id];
            if (version >= 2)
            {
                a.Team = r.ReadInt32();
                a.FootstepLoudness = r.ReadDouble();
            }

            a.Speed = r.ReadSingle();
            a.Cell = ReadInt3(r);
            a.X = r.ReadDouble(); a.Y = r.ReadDouble(); a.Z = r.ReadDouble();
            a.Facing = r.ReadDouble();
            a.Goal = r.ReadBoolean() ? ReadInt3(r) : null;

            int pathCount = r.ReadInt32();
            a.Path = null;
            a.Next = 0;
            if (pathCount >= 0)
            {
                a.Path = new List<Int3>(pathCount);
                for (int i = 0; i < pathCount; i++) a.Path.Add(ReadInt3(r));
                a.Next = r.ReadInt32();
            }
            int costCount = r.ReadInt32();
            a.StepCosts = null;
            if (costCount >= 0)
            {
                a.StepCosts = new List<int>(costCount);
                for (int i = 0; i < costCount; i++) a.StepCosts.Add(r.ReadInt32());
            }
            a.FreeMove = r.ReadBoolean();

            a.ShovelSize = r.ReadInt32();
            a.ShovelSeconds = r.ReadDouble();
            a.ThrowReach = r.ReadInt32();
            a.CanWork = r.ReadBoolean();
            a.MaxActionPoints = r.ReadInt32();
            a.ActionPoints = r.ReadInt32();
            a.Initiative = r.ReadInt32();
            a.WadeBonus = r.ReadInt32();
            a.CarrySlots = r.ReadInt32();
            a.CarryCapacity = r.ReadDouble();

            a.WorkTimer = r.ReadDouble();
            a.Work = null;
            switch (r.ReadByte())
            {
                case 1:
                    a.Work = new ShovelWork(ReadInt3(r));
                    break;
                case 2:
                    var target = World.Entities.Get(r.ReadInt32());
                    string verb = r.ReadString();
                    int with = r.ReadInt32();
                    // An order for something that is no longer there is simply dropped.
                    if (target != null) a.Work = new InteractWork(target, verb, with == 0 ? null : World.Entities.Get(with));
                    break;
            }
        }

        _order.Clear();
        foreach (int id in orderIds)
            if (id >= 0 && id < _agents.Count) _order.Add(_agents[id]);
        _session++; // whatever was going on in turn-based mode before the load is over
        _queuedEndTurns = 0;

        if (Mode != before) ModeChanged?.Invoke(Mode);
        AgentsRestored?.Invoke();
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    private static Int3 ReadInt3(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
}
