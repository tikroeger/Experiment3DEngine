namespace Sim;

/// <summary>
/// Carries out a verb on an entity for an agent that is already in reach. Returns false if
/// it cannot be done (nothing must have changed then), best with
/// <c>return sim.Refuse(why)</c>, which says why. <paramref name="with"/> is a second
/// entity the agent carries and uses for it: the item to put in, the tool, the key.
/// </summary>
public delegate bool VerbHandler(Simulation sim, Agent agent, Entity target, Entity? with);

/// <summary>
/// What each verb does. The foundation registers open, close, lock, unlock, take, put and
/// toggle; a game registers its own verbs, or replaces one for a single entity type,
/// without the foundation knowing the game. A verb an entity type lists but nobody has
/// registered simply succeeds: the game then acts on <see cref="Simulation.Interacted"/>.
/// </summary>
public sealed class VerbRegistry
{
    private readonly Dictionary<string, VerbHandler> _byVerb = new();
    private readonly Dictionary<(string Def, string Verb), VerbHandler> _byDef = new();

    /// <summary>Sets what a verb does for every entity type that has no handler of its own.</summary>
    public void Register(string verb, VerbHandler handler) => _byVerb[verb] = handler;

    /// <summary>Sets what a verb does for one entity type.</summary>
    public void Register(string defName, string verb, VerbHandler handler) => _byDef[(defName, verb)] = handler;

    public VerbHandler? Find(EntityDef def, string verb)
    {
        if (_byDef.TryGetValue((def.Name, verb), out var handler)) return handler;
        return _byVerb.GetValueOrDefault(verb);
    }
}

public enum InteractResult
{
    Done,
    /// <summary>The entity is gone, or its type does not offer the verb.</summary>
    UnknownVerb,
    OutOfReach,
    /// <summary><see cref="Agent.CanWork"/> is off.</summary>
    CannotWork,
    /// <summary>Turn-based mode, and it is somebody else's turn.</summary>
    NotYourTurn,
    NotEnoughPoints,
    /// <summary>The verb's handler said no: locked, full, no key, already open. <see cref="Simulation.Interact(Agent, Entity, string, Entity, out Reason)"/> says which.</summary>
    Refused,
}

// Interaction: one way for agents to do things to entities.
//
// - An entity type lists its verbs, each with a duration and an action-point price.
// - Interact() does it on the spot if the agent is in reach; OrderInteract() walks the
//   agent to a spot in reach first and then spends the duration on it (the job "interact",
//   see Jobs.cs). In turn-based mode both charge the verb's action points.
// - Reach: beside the entity (orthogonally, at most one level up or down, nothing solid
//   in between: no thin wall, no closed door, no window), on it if it does not block
//   movement, beside its face for face entities (on its side only, for one mounted on one
//   side of a wall), or holding it. Something in a container is in reach when the container is.
public sealed partial class Simulation
{
    /// <summary>The entities of the world; shorthand for <c>World.Entities</c>.</summary>
    public EntityStore Entities => World.Entities;

    /// <summary>What each verb does. See <see cref="VerbRegistry"/>.</summary>
    public VerbRegistry Verbs { get; } = BuiltInVerbs();

    /// <summary>Action points dropping or handing over an item costs in turn-based mode.</summary>
    public int HandlingActionPoints { get; set; } = 1;

    /// <summary>Raised after an agent did something to an entity, with the verb.</summary>
    public event Action<Agent, Entity, string>? Interacted;

    /// <summary>The cells from which an entity can be interacted with, whether standable or not. Empty if it is carried.</summary>
    public List<Int3> InteractionSpots(Entity target)
    {
        var spots = new List<Int3>();
        var store = World.Entities;
        if (!target.Alive) return spots;
        var e = store.Outermost(target);

        if (e.Placement == EntityPlacement.Cells)
        {
            var cells = new List<Int3>();
            EntityStore.Footprint(e.Def, e.Cell, e.Rotation, cells);
            cells.RemoveAll(c => c.Y != e.Cell.Y); // worked on from floor level
            if (!(e.Def.BlocksMovement && !e.Def.FaceMounted)) spots.AddRange(cells);
            foreach (var c in cells)
            foreach (var (dx, dz) in Around)
            {
                var beside = new Int3(c.X + dx, c.Y, c.Z + dz);
                if (cells.Contains(beside)) continue;
                if (World.WallBetween(beside, c) || store.FaceBlocksMovement(FaceRef.Between(beside, c))) continue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    var spot = new Int3(beside.X, c.Y + dy, beside.Z);
                    if (dy > 0 && World.HasFloorIn(spot)) continue; // not through the floor one stands on
                    if (!spots.Contains(spot)) spots.Add(spot);
                }
            }
        }
        else if (e.Placement == EntityPlacement.Face)
        {
            var faces = store.FacesOf(e);
            for (int i = 0; i < e.Def.Size.X && i < faces.Count; i++) // the bottom row
            {
                AddFaceSpots(faces[i], e.Side, spots);
            }
        }
        return spots;
    }

    /// <summary>The cells from which one reaches a face that is on a given side of a wall, or in an opening.</summary>
    private void AddFaceSpots(FaceRef f, FaceSide side, List<Int3> spots)
    {
        if (f.Axis == Axis.Y)
        {
            if (side != FaceSide.Negative)
            {
                spots.Add(f.Cell);
                foreach (var (dx, dz) in Around) spots.Add(new Int3(f.Cell.X + dx, f.Cell.Y, f.Cell.Z + dz));
            }
            // From below: standing with the head just under it.
            if (side != FaceSide.Positive) spots.Add(new Int3(f.Cell.X, f.Cell.Y - 2, f.Cell.Z));
            return;
        }
        foreach (int dy in stackalloc[] { 0, -1, 1 })
        {
            var high = new Int3(f.Cell.X, f.Cell.Y + dy, f.Cell.Z);
            var low = new Int3(f.Opposite.X, f.Opposite.Y + dy, f.Opposite.Z);
            // From one level up one reaches down, but not through the floor one stands on.
            if (side != FaceSide.Negative && !(dy > 0 && World.HasFloorIn(high))) spots.Add(high);
            if (side != FaceSide.Positive && !(dy > 0 && World.HasFloorIn(low))) spots.Add(low);
        }
    }

    /// <summary>Is the entity within the agent's reach from where it stands?</summary>
    public bool CanReach(Agent agent, Entity target)
    {
        if (!target.Alive) return false;
        var outer = World.Entities.Outermost(target);
        if (outer.Placement == EntityPlacement.Held) return outer.HolderId == agent.Id;
        return InteractionSpots(target).Contains(agent.Cell);
    }

    /// <summary>
    /// Has the agent do something to an entity right now, without walking and without
    /// spending the verb's duration. In turn-based mode it costs the verb's action points.
    /// </summary>
    public InteractResult Interact(Agent agent, Entity target, string verb, Entity? with = null) =>
        Interact(agent, target, verb, with, out _);

    /// <summary>As the short form, and says why nothing was done; <see cref="Reason.None"/> if it was.</summary>
    public InteractResult Interact(Agent agent, Entity target, string verb, Entity? with, out Reason why)
    {
        var result = InteractNow(agent, target, verb, with, out why);
        if (result == InteractResult.Done) Interacted?.Invoke(agent, target, verb);
        else if (why.IsNone)
            why = result switch
            {
                InteractResult.UnknownVerb => target.Alive ? Reason.UnknownVerb : Reason.TargetGone,
                InteractResult.OutOfReach => Reason.OutOfReach,
                InteractResult.CannotWork => agent.Present ? Reason.CannotWork : Reason.AgentAway,
                InteractResult.NotYourTurn => Reason.NotYourTurn,
                InteractResult.NotEnoughPoints => Reason.NotEnoughPoints,
                _ => Reason.Refused,
            };
        return result;
    }

    private InteractResult InteractNow(Agent agent, Entity target, string verb, Entity? with, out Reason why)
    {
        why = Reason.None;
        if (!target.Alive || target.Def.Verb(verb) is not { } def) return InteractResult.UnknownVerb;
        bool turnBased = InTurns(agent);
        if (turnBased && agent != ActiveAgent) return InteractResult.NotYourTurn;
        if (!agent.CanWork || !agent.Present) return InteractResult.CannotWork;
        if (!CanReach(agent, target)) return InteractResult.OutOfReach;
        if (turnBased && agent.ActionPoints < def.ActionPoints) return InteractResult.NotEnoughPoints;
        // Paid first: a verb may end the turn, and the bill must not land in the next round.
        var bill = Charge(agent, turnBased ? def.ActionPoints : 0);
        why = PerformVerb(agent, target, verb, with);
        if (why.IsNone) return InteractResult.Done;
        Refund(agent, bill);
        return InteractResult.Refused;
    }

    /// <summary>
    /// Tells an agent to go and do something to an entity: walk to the nearest spot within
    /// reach of it, then spend the verb's duration and do it. Refused if the entity's
    /// type does not offer the verb or there is no way to such a spot. In turn-based mode the
    /// agent goes as far as its action points allow, see <see cref="OrderWork"/>. Whether the verb can be done is only seen when it is tried:
    /// then <see cref="Interacted"/> is raised, or <see cref="WorkFailed"/> with the reason.
    /// </summary>
    public OrderResult OrderInteract(Agent agent, Entity target, string verb, Entity? with = null) =>
        OrderWork(agent, JobNames.Interact, target, with, verb);

    private Reason _refusal;

    /// <summary>
    /// For a <see cref="VerbHandler"/> that cannot do what it is asked: <c>return sim.Refuse(Reason.Locked);</c>.
    /// Notes the reason for whoever gave the order and returns false.
    /// </summary>
    public bool Refuse(Reason why)
    {
        _refusal = why;
        return false;
    }

    /// <summary>Carries out a verb; <see cref="Reason.None"/> if that worked.</summary>
    private Reason PerformVerb(Agent agent, Entity target, string verb, Entity? with)
    {
        if (with != null && (!with.Alive || World.Entities.CarrierOf(with) != agent.Id)) return Reason.MissingItem;
        if (Verbs.Find(target.Def, verb) is not { } handler) return Reason.None;
        var outer = _refusal; // a handler may have the agent do something else first
        _refusal = Reason.None;
        bool done = handler(this, agent, target, with);
        var why = done ? Reason.None : _refusal.IsNone ? Reason.Refused : _refusal;
        _refusal = outer;
        return why;
    }

    /// <summary>Puts something the agent carries down on the cell it stands in.</summary>
    /// <remarks>
    /// Something that blocks movement once it stands (a crate) is not put down under the
    /// agent's own feet, where it would wall the agent in, but into the first free cell beside
    /// it (east, west, south, north); if there is none the drop is refused.
    /// </remarks>
    public bool Drop(Agent agent, Entity item)
    {
        if (!item.Alive || !agent.Present || World.Entities.CarrierOf(item) != agent.Id) return false;
        if (!PayForHandling(agent)) return false;
        Int3 where = agent.Cell;
        if (item.Def.BlocksMovement && !item.Def.FaceMounted)
        {
            if (BulkySpot(agent, item) is not { } beside) return false;
            where = beside;
        }
        if (!World.Entities.PlaceInCells(item, where)) return false;
        ChargeHandling(agent);
        return true;
    }

    private Int3? BulkySpot(Agent agent, Entity item)
    {
        var store = World.Entities;
        var cells = new List<Int3>();
        foreach (var (dx, dz) in Around)
        {
            var spot = new Int3(agent.Cell.X + dx, agent.Cell.Y, agent.Cell.Z + dz);
            // Somewhere the agent could have stepped, so that the thing ends up within reach.
            if (!Nav.CanStep(World, agent.Cell, spot, ignoreFill: true) || !Nav.Unobstructed(World, agent.Cell, spot)) continue;
            if (!store.CanPlaceInCells(item.Def, spot, 0, item)) continue;
            cells.Clear();
            EntityStore.Footprint(item.Def, spot, 0, cells);
            bool free = true;
            foreach (var a in _agents) free &= !StandsIn(a, cells);
            if (free) return spot;
        }
        return null;
    }

    /// <summary>Is an agent in one of the cells, or stepping into one? Not counting those taken out, who are in nobody's way.</summary>
    private static bool StandsIn(Agent a, List<Int3> cells) =>
        !a.TakenOut && (cells.Contains(a.Cell) || (a.Path != null && cells.Contains(a.Path[a.Next])));

    /// <summary>
    /// Hands something one agent carries to another standing on the same cell or right beside
    /// it (not through a wall, a closed door or a window), if the other can carry it.
    /// </summary>
    public bool Give(Agent from, Agent to, Entity item)
    {
        if (from == to || !item.Alive || !from.Present || World.Entities.CarrierOf(item) != from.Id) return false;
        int dx = Math.Abs(to.Cell.X - from.Cell.X), dz = Math.Abs(to.Cell.Z - from.Cell.Z);
        if (dx + dz > 1 || Math.Abs(to.Cell.Y - from.Cell.Y) > 1) return false;
        if (dx + dz == 1)
        {
            var beside = new Int3(to.Cell.X, from.Cell.Y, to.Cell.Z);
            if (World.WallBetween(from.Cell, beside) || World.Entities.FaceBlocksMovement(FaceRef.Between(from.Cell, beside))) return false;
        }
        if (!PayForHandling(from)) return false;
        if (!World.Entities.GiveTo(to, item)) return false;
        ChargeHandling(from);
        return true;
    }

    private bool PayForHandling(Agent agent) =>
        !InTurns(agent) || (agent == ActiveAgent && agent.ActionPoints >= HandlingActionPoints);

    private void ChargeHandling(Agent agent)
    {
        if (InTurns(agent)) agent.ActionPoints -= HandlingActionPoints;
    }

    /// <summary>An interaction as a job: one unit, done from any spot in reach of the entity. Its data is the verb.</summary>
    private static readonly JobDef InteractJob = new(JobNames.Interact)
    {
        OwnItemRules = true,
        Seconds = (_, _, job) => VerbOf(job)?.Seconds ?? 0,
        ActionPoints = (_, _, job) => VerbOf(job)?.ActionPoints ?? 0,
        Check = (_, _, job, phase) => phase != JobPhase.Order || VerbOf(job) != null ? Reason.None : Reason.UnknownVerb,
        Complete = (sim, agent, job) =>
            sim.PerformVerb(agent, job.Target.Entity!, job.Data.AsText, job.With) is { IsNone: false } why ? JobResult.Failed(why) : JobResult.Finished,
        Done = (sim, agent, job) => sim.Interacted?.Invoke(agent, job.Target.Entity!, job.Data.AsText),
    };

    private static VerbDef? VerbOf(WorkOrder job) => job.Target.Entity?.Def.Verb(job.Data.AsText);

    // ---- the built-in verbs ----

    private static VerbRegistry BuiltInVerbs()
    {
        var verbs = new VerbRegistry();
        verbs.Register(VerbNames.Open, (sim, _, t, _) =>
        {
            if (!t.Def.Openable) return false;
            if (t.IsOpen) return sim.Refuse(Reason.AlreadyDone);
            if (t.IsLocked) return sim.Refuse(Reason.Locked);
            t.Set(StateKeys.Open, true);
            return true;
        });
        verbs.Register(VerbNames.Close, (sim, _, t, _) =>
        {
            if (!t.Def.Openable) return false;
            if (!t.IsOpen) return sim.Refuse(Reason.AlreadyDone);
            t.Set(StateKeys.Open, false);
            return true;
        });
        verbs.Register(VerbNames.Lock, (sim, agent, t, _) =>
        {
            if (!t.Def.Openable) return false;
            if (t.IsOpen) return sim.Refuse(Reason.StandsOpen);
            if (t.IsLocked) return sim.Refuse(Reason.AlreadyDone);
            if (!sim.Entities.CanUnlock(agent, t)) return sim.Refuse(Reason.NoKey);
            t.Set(StateKeys.Locked, true);
            return true;
        });
        verbs.Register(VerbNames.Unlock, (sim, agent, t, _) =>
        {
            if (!t.IsLocked) return sim.Refuse(Reason.AlreadyDone);
            if (!sim.Entities.CanUnlock(agent, t)) return sim.Refuse(Reason.NoKey);
            t.Set(StateKeys.Locked, false);
            return true;
        });
        verbs.Register(VerbNames.Toggle, (_, _, t, _) =>
        {
            t.Set(StateKeys.On, !t.IsOn);
            return true;
        });
        verbs.Register(VerbNames.Take, (sim, agent, t, _) =>
        {
            var store = sim.Entities;
            // Not out of somebody's hands, and not out of a closed box.
            if (t.Placement == EntityPlacement.Held) return sim.Refuse(Reason.HeldBySomebody);
            if (t.Placement == EntityPlacement.None) return false;
            if (!store.ContentsAccessible(t)) return sim.Refuse(store.ShutAround(t));
            return sim.Refuse(store.WhyNotCarry(agent, t)) || store.GiveTo(agent, t);
        });
        verbs.Register(VerbNames.Put, (sim, _, t, with) =>
        {
            var store = sim.Entities;
            if (with == null) return sim.Refuse(Reason.MissingItem);
            if (t.Def.Openable && !t.IsOpen) return sim.Refuse(t.IsLocked ? Reason.Locked : Reason.Shut);
            if (!store.ContentsAccessible(t)) return sim.Refuse(store.ShutAround(t));
            return store.PutInto(t, with) || sim.Refuse(t.Def.IsContainer && !store.IsInside(t, with) && t != with ? Reason.NoRoom : Reason.Refused);
        });
        return verbs;
    }
}
