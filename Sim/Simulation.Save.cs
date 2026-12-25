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
// Orders and entities: a job is saved by the name of its definition (JobDef), which the game
// registers again; it may name an entity as its target and another as the item to use.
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
    /// what the others do meanwhile, what of a turn or round is still to come, how long one has waited for an ally; jobs by name in place of the two kinds there were.
    /// 3: what a job costs, where that is settled with the order. 4: how easily an agent is seen and heard.
    /// </summary>
    internal const int AgentStateVersion = 4;

    /// <summary>
    /// Raised after agents and turn state were replaced by loading a save, also when the save
    /// holds no agents and <see cref="Agents"/> is now empty.
    /// </summary>
    public event Action? AgentsRestored;

    /// <summary>Is there anything for the agent block to hold: an agent (or an id once used by one), a team relation, a turn, a rule for turns?</summary>
    private bool AgentStateUsed =>
        _nextAgentId > 0 || _bystanders != BystanderRule.StandStill || Mode != TimeMode.RealTime || Factions.Count > 1 || Factions.Default != Ai.Relation.Neutral;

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
        // Inside a handler of a turn ending: what is still to come of that is told by the same
        // fields as at any other time, for Step to go on with (PassOn).
        bool ending = _ending != null && ActiveAgent == _ending;
        bool over = ending && !_endingUntold;
        w.Write(over ? _turnIndex + 1 : _turnIndex);
        if (version >= 2)
        {
            w.Write(_vacant || over);
            w.Write(_turnOpen && !over);
            w.Write(_queuedEndTurns + (ending && !over ? 1 : 0));
            w.Write(_settleLeft);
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
                w.Write(a.Held);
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
            if (version >= 2) WriteJob(w, a.Work is { Completing: true } ? null : a.Work, version); // see JobDef.Complete
            else if (a.Work is { Name: JobNames.Shovel } shovel)
            {
                w.Write((byte)1);
                Write(w, shovel.Target.Cell);
            }
            else if (a.Work is { Name: JobNames.Interact } interact)
            {
                w.Write((byte)2);
                w.Write(interact.Target.Entity!.Id);
                w.Write(interact.Data.AsText);
                w.Write(interact.With?.Id ?? 0);
            }
            else w.Write((byte)0);
            if (version < 4) continue;
            w.Write(a.Visibility);
            w.Write(a.Loudness);
        }
    }

    private static void WriteJob(BinaryWriter w, WorkOrder? job, int version)
    {
        w.Write(job != null);
        if (job == null) return;
        w.Write(job.Name);
        w.Write((byte)job.Target.Kind);
        Write(w, job.Target.Cell);
        w.Write((byte)job.Target.Axis);
        w.Write(job.Target.Entity?.Id ?? 0);
        w.Write(job.With?.Id ?? 0);
        w.Write((byte)job.Data.Kind);
        if (job.Data.Kind == EntityValueKind.Text) w.Write(job.Data.AsText);
        else w.Write(job.Data.AsNumber);
        w.Write(job.Started);
        w.Write(job.UnitsDone);
        w.Write(job.Short);
        w.Write(job.EffectCell.HasValue);
        if (job.EffectCell is { } effect) Write(w, effect);
        if (version < 3) return;
        w.Write(job.Cost.HasValue);
        if (job.Cost is not { } cost) return;
        w.Write(cost.Seconds);
        w.Write(cost.ActionPoints);
    }

    /// <summary>A job as read: everything but the entities, which are looked up when it is put in place.</summary>
    private sealed class SavedJob
    {
        public string Name = "";
        public JobTargetKind Kind;
        public Int3 Cell;
        public Axis Axis;
        public int EntityId, WithId, UnitsDone;
        public EntityValue Data;
        public bool Started, Short;
        public Int3? EffectCell;
        public WorkCost? Cost;

        /// <summary>The job itself, or null if an entity it is about is not there: it is dropped whole then, as when the thing is removed in play.</summary>
        public WorkOrder? Restore(EntityStore entities)
        {
            JobTarget target = Cell;
            if (Kind == JobTargetKind.Face) target = new FaceRef(Cell, Axis);
            if (Kind == JobTargetKind.Entity)
            {
                if (entities.Get(EntityId) is not { } entity) return null;
                target = entity;
            }
            var with = WithId == 0 ? null : entities.Get(WithId);
            if (WithId != 0 && with == null) return null;
            return new WorkOrder(Name, target, with, Data) { Started = Started, UnitsDone = UnitsDone, Short = Short, EffectCell = EffectCell, Cost = Cost };
        }
    }

    private static SavedJob? ReadJob(BinaryReader r, int version)
    {
        if (version < 2)
            switch (r.ReadByte())
            {
                case 0: return null;
                // Begun or not was not written; taken as not, the start is told (again).
                case 1: return new SavedJob { Name = JobNames.Shovel, Cell = ReadInt3(r) };
                case 2: return new SavedJob { Name = JobNames.Interact, Kind = JobTargetKind.Entity, EntityId = r.ReadInt32(), Data = r.ReadString(), WithId = r.ReadInt32() };
                default: throw Damaged("order of an unknown kind");
            }
        if (!ReadFlag(r, "whether there is a job")) return null;
        var job = new SavedJob { Name = r.ReadString() };
        byte kind = r.ReadByte();
        if (job.Name.Length == 0 || kind > (byte)JobTargetKind.Entity) throw Damaged("a job of an unknown kind");
        job.Kind = (JobTargetKind)kind;
        job.Cell = ReadInt3(r);
        byte axis = r.ReadByte();
        if (axis > (byte)Axis.Z) throw Damaged("the face of a job");
        job.Axis = (Axis)axis;
        job.EntityId = r.ReadInt32();
        job.WithId = r.ReadInt32();
        job.Data = (EntityValueKind)r.ReadByte() switch
        {
            EntityValueKind.None => r.ReadDouble() == 0 ? default : throw Damaged("a job's data"),
            EntityValueKind.Bool => r.ReadDouble() != 0,
            EntityValueKind.Number => r.ReadDouble(),
            EntityValueKind.Text => r.ReadString(),
            _ => throw Damaged("a job's data"),
        };
        job.Started = ReadFlag(r, "whether a job has begun");
        job.UnitsDone = r.ReadInt32();
        job.Short = ReadFlag(r, "how far a job's way goes");
        if (ReadFlag(r, "where a job takes effect")) job.EffectCell = ReadInt3(r);
        // Without one, as before version 3, it is settled at the next step of the job.
        if (version >= 3 && ReadFlag(r, "whether a job's cost is settled"))
        {
            var cost = new WorkCost(r.ReadDouble(), r.ReadInt32());
            if (!cost.Equals(cost.Bounded)) throw Damaged("a job's cost");
            job.Cost = cost;
        }
        return job;
    }

    /// <summary>
    /// An order for an entity ends when the entity (its target, or the item to use on it)
    /// is removed from the world: the agent drops the job and stops after the step it is on.
    /// </summary>
    private void CancelOrdersFor(Entity removed)
    {
        var taken = TakeOrdersFor(removed);
        if (_endedJobs.Count > 0)
            foreach (var (agent, job) in TakeEndedJobs((_, job) => job.Concerns(removed))) taken.Add((agent, job, Reason.Cancelled));
        if (taken.Count > 0) _cancelled[removed] = taken;
    }

    private void TellCancelled(Entity removed)
    {
        if (_cancelled.Remove(removed, out var taken)) TellFailed(taken);
    }

    // Taken already, and told when the removal is.
    private readonly Dictionary<Entity, List<(Agent Agent, WorkOrder Job, Reason Why)>> _cancelled = new();

    /// <summary>Takes the jobs that name an entity from all agents that have one, without telling anybody yet.</summary>
    private List<(Agent Agent, WorkOrder Job, Reason Why)> TakeOrdersFor(Entity removed)
    {
        var taken = new List<(Agent, WorkOrder, Reason)>();
        foreach (var agent in _agents)
        {
            if (agent.Work is not { } job || !job.Concerns(removed)) continue;
            var why = job.Target.Entity == removed ? Reason.TargetGone : Reason.MissingItem;
            var told = TakeWork(agent, why);
            StopWalking(agent);
            if (told != null) taken.Add((agent, told, why));
        }
        return taken;
    }

    /// <summary>For several jobs that ended together. A handler that throws keeps nobody else's from being told; one that loads a file ends it.</summary>
    private void TellFailed(List<(Agent Agent, WorkOrder Job, Reason Why)> taken)
    {
        List<Exception>? errors = null;
        int loads = World.LoadCount;
        foreach (var (agent, job, why) in taken)
        {
            if (World.LoadCount != loads) break;
            try { TellFailed(agent, job, why); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        World.Throw(errors);
    }

    private sealed class SavedAgent
    {
        public int Id;
        public bool TakenOut, TakesTurns = true;
        public int LastTurnRound, Held;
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
        public SavedJob? Job;
        public double Visibility = 1, Loudness = 1;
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
        _settleLeft = 0;
        (_ending, _endingUntold) = (null, false);
        _order.Clear();
        _session++;
        _queuedEndTurns = 0;
        _agents.Clear();
        _nextAgentId = 0;
        _bystanders = BystanderRule.StandStill;
        foreach (var agent in gone) agent.Gone = true;
        Factions.Restore(new Ai.Factions().Capture());
        foreach (var agent in gone) _npcs?.Remove(agent);
        RefreshCarried();

        if (Mode != before) ModeChanged?.Invoke(Mode);
        AgentsRestored?.Invoke();
    }

    private static InvalidDataException Damaged(string what) => new($"World file has a damaged agent block: {what}");

    // What the file being checked says, for the one check that needs two blocks: the NPC
    // state names agents by id, and they are in the agent block. Null where a block is absent.
    private int? _fileNextAgentId, _fileNpcAgents, _fileSpirits;

    internal void NoteNpcAgentsInFile(int needed) => _fileNpcAgents = needed;

    private void WatchBlocksThatReferToEachOther()
    {
        World.StatePreparing += () => (_fileNextAgentId, _fileNpcAgents, _fileSpirits) = (null, null, null);
        World.StatePrepared += () =>
        {
            // Only where the file brings its own agents. One from before agents were saved leaves
            // them to the game, which may add them after the load; the NPC state waits for that.
            if (_fileNextAgentId is { } next && _fileNpcAgents is { } needed && needed > next)
                throw new InvalidDataException($"NPC state is damaged: it refers to {needed} agents but the file has ids below {next} only");
            if (_fileNextAgentId is { } below && _fileSpirits is { } most && most >= below) throw new InvalidDataException("The bodies of agents are damaged: they name somebody the file does not have");
        };
    }

    private static bool Beside(Int3 a, Int3 b) =>
        Math.Abs((long)a.X - b.X) <= 1 && Math.Abs((long)a.Y - b.Y) <= 1 && Math.Abs((long)a.Z - b.Z) <= 1;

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
        // In a file from before this was kept, a turn that is somebody's has begun, and after the last one a round is due.
        bool open = version >= 2 ? ReadFlag(r, "whether the turn has begun") : true;
        int queued = version >= 2 ? r.ReadInt32() : 0, settle = version >= 2 ? r.ReadInt32() : 0;
        if (queued < 0 || settle < 0 || settle > MaxRoundSettleSteps + 1) throw Damaged("what is left of a round");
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
                a.Held = r.ReadInt32();
                if (a.Held < 0) throw Damaged("how long an agent has waited");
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
            if (!(double.IsFinite(a.X) && double.IsFinite(a.Y) && double.IsFinite(a.Z) && double.IsFinite(a.Facing)))
                throw Damaged("position");
            if (!(float.IsFinite(a.Speed) && a.Speed >= 0)) throw Damaged("a speed that cannot be");
            // An agent is in its cell or on the step into or out of it, and a route goes from cell to
            // neighbouring cell: nothing the simulation does leaves it otherwise (StepAgent, Teleport).
            if (Math.Abs(a.X - (a.Cell.X + 0.5)) > 1.01 || Math.Abs(a.Z - (a.Cell.Z + 0.5)) > 1.01 || a.Y < a.Cell.Y - 1.01 || a.Y > a.Cell.Y + 1.51)
                throw Damaged("an agent away from its cell");
            if (a.Path != null)
            {
                if (!Beside(a.Cell, a.Path[a.Next]) && !Nav.IsLeap(a.Cell, a.Path[a.Next])) throw Damaged("a route that does not start where the agent is");
                for (int i = 1; i < a.Path.Count; i++)
                    if (!Beside(a.Path[i - 1], a.Path[i]) && !Nav.IsLeap(a.Path[i - 1], a.Path[i])) throw Damaged("a route that jumps"); // (whoever cannot leap looks for another way there)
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
            a.Job = ReadJob(r, version);
            if (version >= 4)
            {
                (a.Visibility, a.Loudness) = (r.ReadDouble(), r.ReadDouble());
                if (!Agent.IsFactor(a.Visibility) || !Agent.IsFactor(a.Loudness)) throw Damaged("how easily an agent is seen or heard");
            }
            saved.Add(a);
        }
        // See EndTurn: one for each agent in the order, or that will be in that of the first round.
        int most = mode != (byte)TimeMode.TurnBased ? 0 : round == 0 ? saved.Count(a => a.TakesTurns && !a.TakenOut) : orderIds.Length;
        if (queued > most) throw Damaged("more ended turns than agents");
        if (settle > 0 && mode != (byte)TimeMode.TurnBased) throw Damaged("a round in real time");
        if (version < 2) nextId = saved.Count;
        if (nextId < 0 || (saved.Count > 0 && nextId <= saved[^1].Id)) throw Damaged("the next free id is taken");
        _fileNextAgentId = nextId;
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
            _turnOpen = version >= 2 ? open : turnIndex < orderIds.Length;
            _settleLeft = version >= 2 ? settle : turnIndex > 0 && turnIndex == orderIds.Length ? 1 : 0;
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
                a.Held = from.Held;
                a.Team = from.Team;
                a.FootstepLoudness = from.FootstepLoudness;
                a.Speed = from.Speed;
                a.Cell = from.Cell;
                a.X = from.X; a.Y = from.Y; a.Z = from.Z;
                a.Facing = from.Facing;
                a.Goal = from.Goal;
                a.Walk(from.Path, from.Next, from.StepCosts);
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
                a.Work = from.Job?.Restore(World.Entities);
                a.Visibility = from.Visibility;
                a.Loudness = from.Loudness;
            }

            foreach (var gone in held.Values) gone.Gone = true;
            foreach (var gone in held.Values) _npcs?.AgentDropped(gone);
            RefreshCarried();

            _order.Clear();
            foreach (int id in orderIds) _order.Add(AgentById(id)!);
            // Not written then: whoever stands before the present turn in the order has had one.
            if (version < 2)
                for (int i = 0; i < _order.Count && i <= turnIndex; i++) _order[i].LastTurnRound = round;
            _session++; // whatever was going on in turn-based mode before the load is over
            _queuedEndTurns = queued;
            (_ending, _endingUntold) = (null, false); // a load inside its TurnEnded handler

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
