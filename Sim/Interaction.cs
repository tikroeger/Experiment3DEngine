namespace Sim;

/// <summary>
/// Carries out a verb on an entity for an agent that is already in reach. Returns false if
/// it cannot be done (nothing must have changed then). <paramref name="with"/> is a second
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
    /// <summary>The verb's handler said no: locked, full, no key, already open.</summary>
    Refused,
}

// Interaction: one way for agents to do things to entities.
//
// - An entity type lists its verbs, each with a duration and an action-point price.
// - Interact() does it on the spot if the agent is in reach; OrderInteract() walks the
//   agent to a spot in reach first and then spends the duration on it (a work order, like
//   shovelling). In turn-based mode both charge the verb's action points.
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
                var f = faces[i];
                if (e.Axis == Axis.Y)
                {
                    if (e.Side != FaceSide.Negative)
                    {
                        spots.Add(f.Cell);
                        foreach (var (dx, dz) in Around) spots.Add(new Int3(f.Cell.X + dx, f.Cell.Y, f.Cell.Z + dz));
                    }
                    // From below: standing with the head just under it.
                    if (e.Side != FaceSide.Positive) spots.Add(new Int3(f.Cell.X, f.Cell.Y - 2, f.Cell.Z));
                    continue;
                }
                foreach (int dy in stackalloc[] { 0, -1, 1 })
                {
                    var high = new Int3(f.Cell.X, f.Cell.Y + dy, f.Cell.Z);
                    var low = new Int3(f.Opposite.X, f.Opposite.Y + dy, f.Opposite.Z);
                    // From one level up one reaches down, but not through the floor one stands on.
                    if (e.Side != FaceSide.Negative && !(dy > 0 && World.HasFloorIn(high))) spots.Add(high);
                    if (e.Side != FaceSide.Positive && !(dy > 0 && World.HasFloorIn(low))) spots.Add(low);
                }
            }
        }
        return spots;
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
    public InteractResult Interact(Agent agent, Entity target, string verb, Entity? with = null)
    {
        if (!target.Alive || target.Def.Verb(verb) is not { } def) return InteractResult.UnknownVerb;
        bool turnBased = Mode == TimeMode.TurnBased;
        if (turnBased && agent != ActiveAgent) return InteractResult.NotYourTurn;
        if (!agent.CanWork || !agent.Present) return InteractResult.CannotWork;
        if (!CanReach(agent, target)) return InteractResult.OutOfReach;
        if (turnBased && agent.ActionPoints < def.ActionPoints) return InteractResult.NotEnoughPoints;
        // Paid first: a verb may end the turn, and the bill must not land in the next round.
        var bill = Charge(agent, turnBased ? def.ActionPoints : 0);
        if (!PerformVerb(agent, target, verb, with))
        {
            Refund(agent, bill);
            return InteractResult.Refused;
        }
        Interacted?.Invoke(agent, target, verb);
        return InteractResult.Done;
    }

    /// <summary>
    /// Tells an agent to go and do something to an entity: walk to the nearest spot within
    /// reach of it, then spend the verb's duration and do it. Returns false if the entity's
    /// type does not offer the verb or no such spot can be reached (in turn-based mode: with
    /// the action points left). Whether the verb then succeeds is seen from
    /// <see cref="Interacted"/> and the entity's state.
    /// </summary>
    public bool OrderInteract(Agent agent, Entity target, string verb, Entity? with = null)
    {
        if (!target.Alive || target.Def.Verb(verb) == null || !agent.CanWork || !agent.Present) return false;
        if (Mode == TimeMode.TurnBased && agent != ActiveAgent) return false;
        var work = new InteractWork(target, verb, with);
        if (World.Entities.Outermost(target).Placement == EntityPlacement.Held)
        {
            // Something the agent holds: no walking, it just takes the time.
            if (!CanReach(agent, target)) return false;
            if (Mode == TimeMode.TurnBased && agent.ActionPoints < work.Points(this, agent)) return false;
            Stop(agent);
            agent.Work = work;
            agent.WorkTimer = 0;
            return true;
        }
        return StartWork(agent, work);
    }

    private bool PerformVerb(Agent agent, Entity target, string verb, Entity? with)
    {
        if (with != null && (!with.Alive || World.Entities.CarrierOf(with) != agent.Id)) return false;
        var handler = Verbs.Find(target.Def, verb);
        return handler == null || handler(this, agent, target, with);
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
        Mode != TimeMode.TurnBased || (agent == ActiveAgent && agent.ActionPoints >= HandlingActionPoints);

    private void ChargeHandling(Agent agent)
    {
        if (Mode == TimeMode.TurnBased) agent.ActionPoints -= HandlingActionPoints;
    }

    /// <summary>An interaction as a work order: one unit, done from any spot in reach of the entity.</summary>
    internal sealed class InteractWork(Entity target, string verb, Entity? with) : Work
    {
        public Entity Target { get; } = target;
        public string Verb { get; } = verb;
        public Entity? With { get; } = with;

        public override void Spots(Simulation sim, Agent agent, List<Int3> into) => into.AddRange(sim.InteractionSpots(Target));

        public override bool InPosition(Simulation sim, Agent agent)
        {
            if (!sim.CanReach(agent, Target)) return false;
            if (Centre(sim.World.Entities.Outermost(Target)) is (var x, var z))
            {
                double dx = x - agent.X, dz = z - agent.Z;
                if (dx * dx + dz * dz > 1e-8) agent.Facing = Math.Atan2(dx, dz);
            }
            return true;
        }

        private static (double X, double Z)? Centre(Entity e)
        {
            if (e.Placement == EntityPlacement.Cells)
            {
                var size = e.Def.FaceMounted ? new Int3(1, 1, 1) : e.Size;
                return (e.Cell.X + size.X / 2.0, e.Cell.Z + size.Z / 2.0);
            }
            if (e.Placement != EntityPlacement.Face) return null;
            double half = e.Def.Size.X / 2.0;
            return e.Axis switch
            {
                Axis.X => (e.Cell.X, e.Cell.Z + half),
                Axis.Z => (e.Cell.X + half, e.Cell.Z),
                _ => (e.Cell.X + half, e.Cell.Z + e.Def.Size.Z / 2.0),
            };
        }

        public override double Seconds(Simulation sim, Agent agent) => Target.Def.Verb(Verb)?.Seconds ?? 0;

        public override int Points(Simulation sim, Agent agent) => Target.Def.Verb(Verb)?.ActionPoints ?? 0;

        public override WorkResult Perform(Simulation sim, Agent agent) =>
            Target.Alive && sim.PerformVerb(agent, Target, Verb, With) ? WorkResult.Finished : WorkResult.Failed;

        public override void Done(Simulation sim, Agent agent) => sim.Interacted?.Invoke(agent, Target, Verb);
    }

    // ---- the built-in verbs ----

    private static VerbRegistry BuiltInVerbs()
    {
        var verbs = new VerbRegistry();
        verbs.Register(VerbNames.Open, (_, _, t, _) =>
        {
            if (!t.Def.Openable || t.IsOpen || t.IsLocked) return false;
            t.Set(StateKeys.Open, true);
            return true;
        });
        verbs.Register(VerbNames.Close, (_, _, t, _) =>
        {
            if (!t.Def.Openable || !t.IsOpen) return false;
            t.Set(StateKeys.Open, false);
            return true;
        });
        verbs.Register(VerbNames.Lock, (sim, agent, t, _) =>
        {
            if (!t.Def.Openable || t.IsOpen || t.IsLocked || !sim.Entities.CanUnlock(agent, t)) return false;
            t.Set(StateKeys.Locked, true);
            return true;
        });
        verbs.Register(VerbNames.Unlock, (sim, agent, t, _) =>
        {
            if (!t.IsLocked || !sim.Entities.CanUnlock(agent, t)) return false;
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
            if (t.Placement is EntityPlacement.Held or EntityPlacement.None) return false;
            if (!store.ContentsAccessible(t)) return false;
            return store.GiveTo(agent, t);
        });
        verbs.Register(VerbNames.Put, (sim, _, t, with) =>
        {
            if (with == null || (t.Def.Openable && !t.IsOpen) || !sim.Entities.ContentsAccessible(t)) return false;
            return sim.Entities.PutInto(t, with);
        });
        return verbs;
    }
}
