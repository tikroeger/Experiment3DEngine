namespace Sim;

// Agents, the factions and the turn-based state are saved with the world as the state block
// "simulation.agents" (see World.AttachState), so that a loaded save carries on exactly:
// an agent in mid-step finishes the step, one half-way through opening a chest finishes
// opening it, and the turn order stands where it stood.
//
// The key sorts after "entities" and blocks are delivered in order of key, so the
// entities an agent's order refers to are there when the agents are read.
//
// Loading keeps the Agent objects a game already holds: agents are matched by id and take on
// everything in the file, the name included; missing ones are created, and those the file does
// not know are dropped (Agent.Gone). A file that holds no agents (one from before they
// were saved, or one written by a simulation without any) leaves none: a file says completely
// what state the world is in. Per-game settings of the simulation itself (weather
// area, action point prices) are not saved.
//
// Loading is in two phases (World.AttachState): ReadAgents reads and checks the whole
// block and changes nothing; the action it returns puts it in place and cannot fail.
//
// Orders and entities: an interaction order names its target and, perhaps, an item to use.
// When either is removed from the world the order is cancelled at that moment
// (CancelOrdersFor), so a save never holds an order for something that is gone, and a
// loaded game cannot differ from the one that went on. Should a file name an entity that
// is not in it all the same, the order is dropped in the same way.
public sealed partial class Simulation
{
    internal const string AgentStateKey = "simulation.agents";
    /// <summary>
    /// Layout of the block. 1: agents could not leave, so an agent's id was its position in the
    /// list and is not written. 2: ids, the next free id, who is taken out, who takes turns and
    /// what the others do meanwhile.
    /// </summary>
    internal const int AgentStateVersion = 2;

    /// <summary>
    /// Raised after agents and turn state were replaced by loading a save, also when the save
    /// holds no agents and <see cref="Agents"/> is now empty.
    /// </summary>
    public event Action? AgentsRestored;

    /// <summary>Is there anything for the agent block to hold: an agent (or an id once used by one), a team relation, a turn?</summary>
    private bool AgentStateUsed =>
        _nextAgentId > 0 || Mode != TimeMode.RealTime || Factions.Count > 1 || Factions.Default != Ai.Relation.Neutral;

    private void SaveAgents(BinaryWriter w) => WriteAgents(w, AgentStateVersion);

    /// <summary>The block as an earlier layout wrote it, for tests of loading old saves. Only for what that layout could say.</summary>
    internal byte[] AgentBlockInLayout(int version)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) WriteAgents(w, version);
        return ms.ToArray();
    }

    private void WriteAgents(BinaryWriter w, int version)
    {
        // Nothing to hold: the block says so in its first byte and ends there. Loading it
        // clears the agents, teams and turns, as loading a file without the block does.
        w.Write(AgentStateUsed);
        if (!AgentStateUsed) return;
        w.Write((byte)Mode);
        w.Write(Round);
        w.Write(_turnIndex);
        if (version >= 2)
        {
            w.Write(_vacant);
            w.Write((byte)_bystanders);
            w.Write(_nextAgentId);
        }
        w.Write(_order.Count);
        foreach (var a in _order) w.Write(a.Id);

        // The factions are here so that a game with teams but no NPCs keeps them. The "npcs"
        // block (Sim/Ai/NpcState.cs) holds them too, as it did before agents were saved; in a
        // file with both, this block is put in place second and says the same.
        Factions.Capture().Write(w);

        w.Write(_agents.Count);
        foreach (var a in _agents)
        {
            if (version >= 2)
            {
                w.Write(a.Id);
                w.Write(a.TakenOut);
                w.Write(a.TakesTurns);
                w.Write(a.LastTurnRound);
            }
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

    /// <summary>
    /// An order for an entity ends when the entity (its target, or the item to use on it)
    /// is removed from the world: the agent drops the job and stops after the step it is on.
    /// </summary>
    private void CancelOrdersFor(Entity removed)
    {
        for (int i = 0; i < _agents.Count; i++)
        {
            var agent = _agents[i];
            if (agent.Work is InteractWork order && (order.Target == removed || order.With == removed)) Stop(agent);
        }
    }

    private sealed class SavedAgent
    {
        public int Id;
        public bool TakenOut, TakesTurns = true;
        public int LastTurnRound;
        public string Name = "";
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
            throw Damaged("a count");
        return n;
    }

    /// <summary>No agents, no teams but the player's, real time: how a simulation starts out.</summary>
    private void ClearAgents()
    {
        var before = Mode;
        var gone = _agents.ToArray();
        Mode = TimeMode.RealTime;
        Round = 0;
        _turnIndex = 0;
        _turnOpen = _vacant = false;
        _order.Clear();
        _session++;
        _queuedEndTurns = 0;
        _agents.Clear();
        _nextAgentId = 0;
        _bystanders = BystanderRule.StandStill;
        foreach (var agent in gone) agent.Gone = true;
        Factions.Restore(new Ai.Factions().Capture());
        foreach (var agent in gone) _npcs?.Remove(agent);

        if (Mode != before) ModeChanged?.Invoke(Mode);
        AgentsRestored?.Invoke();
    }

    private static InvalidDataException Damaged(string what) => new($"World file has a damaged agent block: {what}");

    private Action ReadAgents(BinaryReader r, int version)
    {
        byte used = r.ReadByte();
        if (used > 1) throw Damaged("first byte");
        if (used == 0) return ClearAgents; // written by a simulation with nothing to save, see SaveAgents
        byte mode = r.ReadByte();
        if (mode > (byte)TimeMode.TurnBased) throw Damaged("time mode");
        int round = r.ReadInt32();
        int turnIndex = r.ReadInt32();
        bool vacant = version >= 2 && ReadFlag(r, "whose turn it is");
        byte bystanders = version >= 2 ? r.ReadByte() : (byte)0;
        if (bystanders > (byte)BystanderRule.CarryOn) throw Damaged("what bystanders do");
        int nextId = version >= 2 ? r.ReadInt32() : 0;
        var orderIds = new int[ReadCount(r)];
        for (int i = 0; i < orderIds.Length; i++) orderIds[i] = r.ReadInt32();
        if (round < 0 || turnIndex < 0 || turnIndex > orderIds.Length) throw Damaged("turn out of range");

        var factions = Ai.Factions.Data.Read(r);

        var saved = new List<SavedAgent>();
        for (int n = ReadCount(r); n > 0; n--)
        {
            // Before ids were written they were the positions in the list.
            var a = new SavedAgent { Id = version >= 2 ? r.ReadInt32() : saved.Count };
            if (a.Id <= (saved.Count > 0 ? saved[^1].Id : -1)) throw Damaged("agents are not in order of id");
            if (version >= 2)
            {
                a.TakenOut = ReadFlag(r, "taken out");
                a.TakesTurns = ReadFlag(r, "takes turns");
                a.LastTurnRound = r.ReadInt32();
            }
            a.Name = r.ReadString();
            a.Team = r.ReadInt32();
            a.FootstepLoudness = r.ReadDouble();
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
            // The agent is on its way to Path[Next], and pays StepCosts[Next] on arriving.
            if (a.Path != null && (a.Next < 0 || a.Next >= a.Path.Count)) throw Damaged("path position out of range");
            if (a.Path != null && a.StepCosts != null && a.StepCosts.Count != a.Path.Count) throw Damaged("path and its costs differ in length");
            if (!(double.IsFinite(a.X) && double.IsFinite(a.Y) && double.IsFinite(a.Z) && double.IsFinite(a.Facing) && float.IsFinite(a.Speed)))
                throw Damaged("position");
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
                    throw Damaged("order of an unknown kind");
            }
            saved.Add(a);
        }
        if (version < 2) nextId = saved.Count;
        if (nextId < 0 || (saved.Count > 0 && nextId <= saved[^1].Id)) throw Damaged("the next free id is taken");
        var ids = new HashSet<int>();
        foreach (var a in saved) ids.Add(a.Id);
        foreach (int id in orderIds) // each once, and only those there are
            if (!ids.Remove(id)) throw Damaged("turn order names an agent that is not there");

        return () =>
        {
            var before = Mode;
            Mode = (TimeMode)mode;
            Round = round;
            _turnIndex = turnIndex;
            _vacant = vacant;
            _bystanders = (BystanderRule)bystanders;
            _turnOpen = !vacant;
            _nextAgentId = nextId;
            Factions.Restore(factions);

            // An agent the game already holds stays the same object.
            var held = new Dictionary<int, Agent>();
            foreach (var a in _agents) held[a.Id] = a;
            _agents.Clear();
            foreach (var from in saved)
            {
                if (!held.Remove(from.Id, out var a)) a = new Agent { Id = from.Id, Name = from.Name };
                _agents.Add(a);
                a._name = from.Name;
                a.TakenOut = from.TakenOut;
                a.TakesTurns = from.TakesTurns;
                a.LastTurnRound = from.LastTurnRound;
                a.Team = from.Team;
                a.FootstepLoudness = from.FootstepLoudness;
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
                else if (from.WorkKind == 2 && World.Entities.Get(from.TargetId) is { } target)
                {
                    // An order for something that is not there is dropped whole, as it is when
                    // the thing is removed in play: never carried out without its item.
                    var with = from.WithId == 0 ? null : World.Entities.Get(from.WithId);
                    if (from.WithId == 0 || with != null) a.Work = new InteractWork(target, from.Verb, with);
                }
            }

            foreach (var gone in held.Values) gone.Gone = true;
            foreach (var gone in held.Values) _npcs?.AgentDropped(gone);

            _order.Clear();
            foreach (int id in orderIds) _order.Add(AgentById(id)!);
            // Not written then: whoever stands before the present turn in the order has had one.
            if (version < 2)
                for (int i = 0; i < _order.Count && i <= turnIndex; i++) _order[i].LastTurnRound = round;
            _session++; // whatever was going on in turn-based mode before the load is over
            _queuedEndTurns = 0;

            if (Mode != before) ModeChanged?.Invoke(Mode);
            AgentsRestored?.Invoke();
        };
    }

    private static bool ReadFlag(BinaryReader r, string what)
    {
        byte b = r.ReadByte();
        return b <= 1 ? b == 1 : throw Damaged(what);
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    private static Int3 ReadInt3(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
}
