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
/// What a verb is called, costs and who may do it is said apart from that: <see cref="VerbTerms"/>.
/// </summary>
public sealed partial class VerbRegistry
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
            EntityStore.Feet(e.Def, e.Cell, e.Rotation, cells); // worked on from floor level
            if (!(e.Def.BlocksMovement && !e.Def.FaceMounted)) spots.AddRange(cells);
            foreach (var c in cells)
            foreach (var (dx, dz) in Around)
            {
                var beside = new Int3(c.X + dx, c.Y, c.Z + dz);
                if (cells.Contains(beside) || e.Def.Shape != null && store.At(beside).Contains(e)) continue;
                if (World.WallBetween(beside, c) || store.FaceShuts(FaceRef.Between(beside, c))) continue;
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
    /// What the game's <see cref="VerbTerms"/> refuse is refused here too.
    /// </summary>
    public InteractResult Interact(Agent agent, Entity target, string verb, Entity? with = null) =>
        Interact(agent, target, verb, with, out _);

    /// <summary>As the short form, and says why nothing was done; <see cref="Reason.None"/> if it was.</summary>
    public InteractResult Interact(Agent agent, Entity target, string verb, Entity? with, out Reason why)
    {
        int loads = World.LoadCount;
        var result = InteractNow(agent, target, verb, with, out why);
        if (World.LoadCount != loads) return result;
        if (result == InteractResult.Done) RaiseInteracted(agent, target, verb);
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

    private void RaiseInteracted(Agent agent, Entity target, string verb)
    {
        using (World.As(null)) Interacted?.Invoke(agent, target, verb);
    }

    private InteractResult InteractNow(Agent agent, Entity target, string verb, Entity? with, out Reason why)
    {
        why = Reason.None;
        if (NotNow(agent, target, verb) is { } not) return not;
        int points = 0;
        if (InTurns(agent) || Verbs.HasTerms(target.Def, verb))
        {
            int loads = World.LoadCount;
            var use = new VerbUse(agent, target, verb, with);
            why = with is { Alive: false } ? Reason.MissingItem : RefusalOf(use);
            if (why.IsNone && World.LoadCount == loads && InTurns(agent)) points = CostOf(use).ActionPoints;
            if (World.LoadCount != loads) why = Reason.Cancelled; // by the game's own function: nothing here is about the loaded world
            if (!why.IsNone) return InteractResult.Refused;
            if (NotNow(agent, target, verb) is { } anyMore) return anyMore;
        }
        if (agent.ActionPoints < points) return InteractResult.NotEnoughPoints;
        // Paid first: a verb may end the turn, and the bill must not land in the next round.
        var bill = Charge(agent, points);
        why = PerformVerb(agent, target, verb, with);
        if (why.IsNone) return InteractResult.Done;
        Refund(agent, bill);
        return InteractResult.Refused;
    }

    /// <summary>What keeps an agent from doing anything of the kind at this moment; null if nothing does.</summary>
    private InteractResult? NotNow(Agent agent, Entity target, string verb)
    {
        if (!target.Alive || target.Def.Verb(verb) == null) return InteractResult.UnknownVerb;
        if (InTurns(agent) && agent != ActiveAgent) return InteractResult.NotYourTurn;
        if (!agent.CanWork || !agent.Present) return InteractResult.CannotWork;
        return CanReach(agent, target, verb) ? null : InteractResult.OutOfReach;
    }

    /// <summary>
    /// Tells an agent to go and do something to an entity: walk to the nearest spot within
    /// reach of it, then spend the verb's duration and do it. Refused if the entity's
    /// type does not offer the verb, the game's <see cref="VerbTerms"/> refuse it, or there is no
    /// way to such a spot. In turn-based mode the
    /// agent goes as far as its action points allow, see <see cref="OrderWork"/>. What it costs is
    /// settled now (<see cref="WorkOrder.Cost"/>). Whether the verb's handler can do it is only seen when it is tried:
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

    private bool _goesOn;

    /// <summary>
    /// For a <see cref="VerbHandler"/> whose verb is not done with one go, such as turning a crank: <c>return sim.GoOn();</c>. Notes that and returns true.
    /// Somebody ordered to do it (<see cref="OrderInteract"/>) then goes on, each go taking the time and points of the verb and raising
    /// <see cref="Interacted"/>, until a go ends without this, or the order does. <see cref="Interact(Agent, Entity, string, Entity)"/> is one go.
    /// </summary>
    public bool GoOn() => _goesOn = true;

    /// <summary>Carries out a verb; <see cref="Reason.None"/> if that worked.</summary>
    private Reason PerformVerb(Agent agent, Entity target, string verb, Entity? with) => PerformVerb(agent, target, verb, with, out _);

    private Reason PerformVerb(Agent agent, Entity target, string verb, Entity? with, out bool goesOn)
    {
        goesOn = false;
        if (with != null && (!with.Alive || World.Entities.CarrierOf(with) != agent.Id)) return Reason.MissingItem;
        if (Verbs.Find(target.Def, verb) is not { } handler) return Reason.None;
        var (outer, outerOn) = (_refusal, _goesOn); // a handler may have the agent do something else first
        (_refusal, _goesOn) = (Reason.None, false);
        bool done;
        using (World.As(agent)) done = handler(this, agent, target, with);
        var why = done ? Reason.None : _refusal.IsNone ? Reason.Refused : _refusal;
        goesOn = done && _goesOn;
        (_refusal, _goesOn) = (outer, outerOn);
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
        Int3 where = LetGoAt(agent);
        if (item.Def.BlocksMovement && !item.Def.FaceMounted)
        {
            if (BulkySpot(agent, item) is not { } beside) return false;
            where = beside;
        }
        var bill = ChargeHandling(agent);
        using (World.As(agent))
            if (World.Entities.PlaceInCells(item, where)) return true;
        Refund(agent, bill);
        return false;
    }

    private Int3? BulkySpot(Agent agent, Entity item)
    {
        var store = World.Entities;
        var cells = new List<Int3>();
        foreach (var (dx, dz) in Around)
        {
            var spot = new Int3(agent.Cell.X + dx, agent.Cell.Y, agent.Cell.Z + dz);
            // Somewhere the agent could have stepped, so that the thing ends up within reach.
            if (!Nav.CanStep(World, agent.Cell, spot, ignoreFill: true) || !Nav.Unobstructed(World, agent.Cell, spot) || Nav.IsPerch(World, spot)) continue;
            if (!store.CanPlaceInCells(item.Def, spot, 0, item)) continue;
            cells.Clear();
            EntityStore.Footprint(item.Def, spot, 0, cells);
            if (!cells.Exists(BodyIn)) return spot;
        }
        return null;
    }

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
        var bill = ChargeHandling(from);
        using (World.As(from))
            if (World.Entities.GiveTo(to, item)) return true;
        Refund(from, bill);
        return false;
    }

    private bool PayForHandling(Agent agent) =>
        !InTurns(agent) || (agent == ActiveAgent && agent.ActionPoints >= HandlingActionPoints);

    private (int, int, int) ChargeHandling(Agent agent) => Charge(agent, InTurns(agent) ? HandlingActionPoints : 0);

    /// <summary>An interaction as a job: one unit, or as many as the verb goes on for (<see cref="GoOn"/>), done from any spot in reach of the entity. Its data is the verb.</summary>
    private static readonly JobDef InteractJob = new(JobNames.Interact)
    {
        OwnItemRules = true,
        Cost = (sim, agent, job) => sim.CostOf(UseOf(agent, job)),
        // The game's terms hold at every phase, so also for an order given before they came to forbid it.
        Check = (sim, agent, job, phase) =>
            phase == JobPhase.Order && job.Target.Entity!.Def.Verb(job.Data.AsText) == null ? Reason.UnknownVerb : sim.RefusalOf(UseOf(agent, job)),
        Complete = (sim, agent, job) =>
            sim.PerformVerb(agent, job.Target.Entity!, job.Data.AsText, job.With, out bool goesOn) is { IsNone: false } why ? JobResult.Failed(why)
            : goesOn ? JobResult.Continue : JobResult.Finished,
        Done = (sim, agent, job) => sim.RaiseInteracted(agent, job.Target.Entity!, job.Data.AsText),
    };

    private static VerbUse UseOf(Agent agent, WorkOrder job) => new(agent, job.Target.Entity!, job.Data.AsText, job.With);

    // ---- the built-in verbs ----

    private static VerbRegistry BuiltInVerbs()
    {
        var verbs = new VerbRegistry();
        verbs.BuiltIn(VerbNames.Open,
            (_, _, t, _) => !t.Def.Openable ? Reason.Refused : t.IsOpen ? Reason.AlreadyDone : t.IsLocked ? Reason.Locked : Reason.None,
            (_, _, t, _) => t.Set(StateKeys.Open, true));
        verbs.BuiltIn(VerbNames.Close,
            (_, _, t, _) => !t.Def.Openable ? Reason.Refused : !t.IsOpen ? Reason.AlreadyDone : Reason.None,
            (_, _, t, _) => t.Set(StateKeys.Open, false));
        verbs.BuiltIn(VerbNames.Lock,
            (sim, agent, t, _) => !t.Def.Openable ? Reason.Refused : t.IsOpen ? Reason.StandsOpen : t.IsLocked ? Reason.AlreadyDone
                : !sim.Entities.CanUnlock(agent, t) ? Reason.NoKey : Reason.None,
            (_, _, t, _) => t.Set(StateKeys.Locked, true));
        verbs.BuiltIn(VerbNames.Unlock,
            (sim, agent, t, _) => !t.IsLocked ? Reason.AlreadyDone : !sim.Entities.CanUnlock(agent, t) ? Reason.NoKey : Reason.None,
            (_, _, t, _) => t.Set(StateKeys.Locked, false));
        verbs.BuiltIn(VerbNames.Toggle, (_, _, _, _) => Reason.None, (_, _, t, _) => t.Set(StateKeys.On, !t.IsOn));
        verbs.BuiltIn(VerbNames.Take,
            (sim, agent, t, _) =>
            {
                var store = sim.Entities;
                // Not out of somebody's hands, and not out of a closed box.
                if (t.Placement == EntityPlacement.Held) return Reason.HeldBySomebody;
                if (t.Placement == EntityPlacement.None) return Reason.Refused;
                return store.ContentsAccessible(t) ? store.WhyNotCarry(agent, t) : store.ShutAround(t);
            },
            (sim, agent, t, _) => sim.Entities.GiveTo(agent, t));
        verbs.BuiltIn(VerbNames.Put,
            (sim, _, t, with) =>
            {
                var store = sim.Entities;
                if (with == null) return Reason.MissingItem;
                if (t.Def.Openable && !t.IsOpen) return t.IsLocked ? Reason.Locked : Reason.Shut;
                if (!store.ContentsAccessible(t)) return store.ShutAround(t);
                if (store.Fits(t, with)) return Reason.None;
                return t.Def.IsContainer && !store.IsInside(t, with) && t != with ? Reason.NoRoom : Reason.Refused;
            },
            (sim, _, t, with) => sim.Entities.PutInto(t, with!));
        verbs.BuiltIn(VerbNames.Load, (sim, _, t, with) => sim.WhyNotLoad(t, with), (sim, agent, t, with) => sim.LoadGoods(agent, t, with!));
        verbs.BuiltIn(VerbNames.Unload, (sim, agent, t, _) => sim.WhyNotUnload(agent, t, ""), (sim, agent, t, _) => sim.UnloadGoods(agent, t, ""));
        verbs.BuiltIn(VerbNames.Push, (sim, agent, t, _) => sim.WhyNotPush(agent, t), (sim, agent, t, _) => sim.PushAway(agent, t));
        verbs.BuiltIn(VerbNames.Disarm, (sim, agent, t, _) => sim._traps?.WhyNotDisarm(agent, t) ?? Reason.Refused, (sim, agent, t, _) => sim._traps?.DisarmAt(agent, t));
        return verbs;
    }
}
