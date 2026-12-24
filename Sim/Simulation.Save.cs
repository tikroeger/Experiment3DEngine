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

    // Loading is in two parts, so that a bad block is found before anything was changed:
    // ReadAgents only reads (and throws on bad data), the action it returns only applies.
    private void LoadAgents(BinaryReader r) => ReadAgents(r)();

    private sealed class SavedAgent
    {
        public string Name = "";
        public bool HasTeam;
        public int Team;
        public double FootstepLoudness;
        public float Speed;
        public Int3 Cell;
        public double X, Y, Z, Facing;
        public Int3? Goal;
        public List<Int3>? Path;
        public int Next;
        public List<int>? StepCosts;
        public bool FreeMove, CanWork;
        public int ShovelSize, ThrowReach, MaxActionPoints, ActionPoints, Initiative, WadeBonus, CarrySlots;
        public double ShovelSeconds, CarryCapacity, WorkTimer;
        public byte WorkKind;
        public Int3 ShovelTarget;
        public int TargetId, WithId;
        public string Verb = "";
    }

    private static int ReadCount(BinaryReader r, int min = 0)
    {
        int n = r.ReadInt32();
        // No list in this block has an element of less than a byte: more than is left is nonsense.
        if (n < min || n > r.BaseStream.Length - r.BaseStream.Position)
            throw new InvalidDataException("World file has a corrupt agent block");
        return n;
    }

    private Action ReadAgents(BinaryReader r)
    {
        int version = r.ReadInt32();
        if (version is < 1 or > AgentStateVersion) throw new InvalidDataException("World file has an agent block of an unknown version");

        byte mode = r.ReadByte();
        if (mode > (byte)TimeMode.TurnBased) throw new InvalidDataException("World file has a corrupt agent block");
        int round = r.ReadInt32();
        int turnIndex = r.ReadInt32();
        var orderIds = new int[ReadCount(r)];
        for (int i = 0; i < orderIds.Length; i++) orderIds[i] = r.ReadInt32();

        Action? factions = version >= 2 ? Factions.Read(r) : null;

        var saved = new List<SavedAgent>();
        for (int n = ReadCount(r); n > 0; n--)
        {
            var a = new SavedAgent { Name = r.ReadString() };
            if (version >= 2)
            {
                a.HasTeam = true;
                a.Team = r.ReadInt32();
                a.FootstepLoudness = r.ReadDouble();
            }
            a.Speed = r.ReadSingle();
            a.Cell = ReadInt3(r);
            a.X = r.ReadDouble(); a.Y = r.ReadDouble(); a.Z = r.ReadDouble();
            a.Facing = r.ReadDouble();
            a.Goal = r.ReadBoolean() ? ReadInt3(r) : null;

            int pathCount = ReadCount(r, -1);
            if (pathCount >= 0)
            {
                a.Path = new List<Int3>(pathCount);
                for (int i = 0; i < pathCount; i++) a.Path.Add(ReadInt3(r));
                a.Next = r.ReadInt32();
            }
            int costCount = ReadCount(r, -1);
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
            a.WorkKind = r.ReadByte();
            switch (a.WorkKind)
            {
                case 0:
                    break;
                case 1:
                    a.ShovelTarget = ReadInt3(r);
                    break;
                case 2:
                    a.TargetId = r.ReadInt32();
                    a.Verb = r.ReadString();
                    a.WithId = r.ReadInt32();
                    break;
                default:
                    throw new InvalidDataException("World file has an agent order of an unknown kind");
            }
            saved.Add(a);
        }

        return () =>
        {
            var before = Mode;
            Mode = (TimeMode)mode;
            Round = round;
            _turnIndex = turnIndex;
            factions?.Invoke();

            if (_agents.Count > saved.Count) _agents.RemoveRange(saved.Count, _agents.Count - saved.Count);
            for (int id = 0; id < saved.Count; id++)
            {
                var from = saved[id];
                // An agent the game already holds stays the same object.
                if (id == _agents.Count) _agents.Add(new Agent { Id = id, Name = from.Name });
                var a = _agents[id];
                if (from.HasTeam)
                {
                    a.Team = from.Team;
                    a.FootstepLoudness = from.FootstepLoudness;
                }
                a.Speed = from.Speed;
                a.Cell = from.Cell;
                a.X = from.X; a.Y = from.Y; a.Z = from.Z;
                a.Facing = from.Facing;
                a.Goal = from.Goal;
                a.Path = from.Path;
                a.Next = from.Next;
                a.StepCosts = from.StepCosts;
                a.FreeMove = from.FreeMove;
                a.ShovelSize = from.ShovelSize;
                a.ShovelSeconds = from.ShovelSeconds;
                a.ThrowReach = from.ThrowReach;
                a.CanWork = from.CanWork;
                a.MaxActionPoints = from.MaxActionPoints;
                a.ActionPoints = from.ActionPoints;
                a.Initiative = from.Initiative;
                a.WadeBonus = from.WadeBonus;
                a.CarrySlots = from.CarrySlots;
                a.CarryCapacity = from.CarryCapacity;
                a.WorkTimer = from.WorkTimer;
                a.Work = null;
                if (from.WorkKind == 1) a.Work = new ShovelWork(from.ShovelTarget);
                // An order for something that is no longer there is simply dropped.
                else if (from.WorkKind == 2 && World.Entities.Get(from.TargetId) is { } target)
                    a.Work = new InteractWork(target, from.Verb, from.WithId == 0 ? null : World.Entities.Get(from.WithId));
            }

            _order.Clear();
            foreach (int id in orderIds)
                if (id >= 0 && id < _agents.Count) _order.Add(_agents[id]);
            _session++; // whatever was going on in turn-based mode before the load is over
            _queuedEndTurns = 0;

            if (Mode != before) ModeChanged?.Invoke(Mode);
            AgentsRestored?.Invoke();
        };
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    private static Int3 ReadInt3(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
}
