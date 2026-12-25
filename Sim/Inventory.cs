namespace Sim;

// Inventories. An inventory is not an object of its own: a carried entity simply has the
// placement Held (by an agent) or Contained (in a container entity), and the store keeps a
// list per holder. Limits are slots (number of items directly inside) and weight (items
// and everything inside them): Agent.CarrySlots / CarryCapacity, EntityDef.Slots / Capacity.
//
// These are the bare moves, without any rule about reach or time; Simulation.Interact,
// Drop and Give put the rules on top.
public sealed partial class EntityStore
{
    private readonly Dictionary<int, List<Entity>> _heldBy = new();
    private readonly Dictionary<int, List<Entity>> _inside = new();

    /// <summary>What an agent carries in hand, in order of id. Things inside carried containers are not listed.</summary>
    public IReadOnlyList<Entity> HeldBy(Agent agent) => HeldBy(agent.Id);

    public IReadOnlyList<Entity> HeldBy(int agentId) => _heldBy.TryGetValue(agentId, out var list) ? list : None;

    /// <summary>What is directly inside a container, in order of id.</summary>
    public IReadOnlyList<Entity> ContentsOf(Entity container) =>
        _inside.TryGetValue(container.Id, out var list) ? list : None;

    /// <summary>The container an entity is in, or null.</summary>
    public Entity? ContainerOf(Entity e) => e.Placement == EntityPlacement.Contained ? Get(e.HolderId) : null;

    /// <summary>The outermost entity around this one: itself unless it is in a container.</summary>
    public Entity Outermost(Entity e)
    {
        // Containment has no cycles (Fits and loading both refuse them); the count is a last
        // line of defence so that a broken invariant cannot hang the game.
        for (int depth = 0; depth < MaxNesting && ContainerOf(e) is { } outer; depth++) e = outer;
        return e;
    }

    /// <summary>More containers inside each other than this are taken for a cycle.</summary>
    internal const int MaxNesting = 64;

    /// <summary>Id of the agent carrying the entity, directly or inside containers; -1 if nobody does.</summary>
    public int CarrierOf(Entity e)
    {
        var outer = Outermost(e);
        return outer.Placement == EntityPlacement.Held ? outer.HolderId : -1;
    }

    /// <summary>Weight of an entity with everything inside it.</summary>
    public double WeightOf(Entity e) => WeightOf(e, 0);

    private double WeightOf(Entity e, int depth)
    {
        double total = e.Def.Weight * CountOf(e);
        if (depth < MaxNesting)
            foreach (var inner in ContentsOf(e)) total += WeightOf(inner, depth + 1);
        return total;
    }

    /// <summary>Total weight an agent carries.</summary>
    public double CarriedWeight(Agent agent)
    {
        double total = 0;
        foreach (var e in HeldBy(agent)) total += WeightOf(e);
        return total;
    }

    /// <summary>Total weight of what is inside a container.</summary>
    public double ContentWeight(Entity container) => WeightOf(container) - container.Def.Weight * CountOf(container);

    /// <summary>Could the agent take the entity in hand: is it carriable, is a slot free, is it not too heavy?</summary>
    public bool CanCarry(Agent agent, Entity e) => WhyNotCarry(agent, e).IsNone;

    /// <summary>What keeps an agent from taking an entity in hand; <see cref="Reason.None"/> if nothing does.</summary>
    public Reason WhyNotCarry(Agent agent, Entity e)
    {
        if (e.Store != this) return Reason.TargetGone;
        if (agent.Gone) return Reason.AgentAway;
        if (!e.Def.Carriable) return Reason.NotCarriable;
        if (e.Placement == EntityPlacement.Held && e.HolderId == agent.Id) return Reason.None;
        if (HeldBy(agent).Count >= agent.CarrySlots) return Reason.HandsFull;
        // Taking something out of a bag one already carries adds no weight.
        double extra = CarrierOf(e) == agent.Id ? 0 : WeightOf(e);
        return CarriedWeight(agent) + extra <= agent.CarryCapacity + 1e-9 ? Reason.None : Reason.TooHeavy;
    }

    /// <summary>Could the entity go into the container: slot free, not too heavy, and not into itself?</summary>
    public bool Fits(Entity container, Entity e)
    {
        if (e.Store != this || container.Store != this) return false;
        if (!container.Def.IsContainer || !e.Def.Carriable || container.Removing || e.Removing) return false;
        if (e.Placement == EntityPlacement.Contained && e.HolderId == container.Id) return true;
        int depth = 0;
        for (Entity? c = container; c != null; c = ContainerOf(c))
            if (c == e || ++depth > MaxNesting) return false;
        if (ContentsOf(container).Count >= container.Def.Slots) return false;
        // Every container around it gets heavier inside by what is new to it: something that
        // only moves from a bag in the chest to the chest itself adds nothing to the chest.
        double weight = WeightOf(e);
        for (Entity? c = container; c != null; c = ContainerOf(c))
        {
            if (IsInside(e, c)) break; // already counted in this one and in all around it
            if (ContentWeight(c) + weight > c.Def.Capacity + 1e-9) return false;
        }
        return true;
    }

    /// <summary>
    /// Can one get at an entity where it is: is every container around it, all the way out,
    /// open (or of a kind that does not close)? A coin in a bag in a shut chest is out of reach.
    /// </summary>
    public bool ContentsAccessible(Entity e)
    {
        int depth = 0;
        for (var box = ContainerOf(e); box != null && depth++ < MaxNesting; box = ContainerOf(box))
            if (box.Def.Openable && !box.IsOpen) return false;
        return true;
    }

    /// <summary>What keeps one from getting at an entity in containers: the innermost that is shut is locked, or merely shut.</summary>
    internal Reason ShutAround(Entity e)
    {
        int depth = 0;
        for (var box = ContainerOf(e); box != null && depth++ < MaxNesting; box = ContainerOf(box))
            if (box.Def.Openable && !box.IsOpen) return box.IsLocked ? Reason.Locked : Reason.Shut;
        return Reason.None;
    }

    /// <summary>Is an entity somewhere inside a container, however deep?</summary>
    public bool IsInside(Entity e, Entity container)
    {
        int depth = 0;
        for (var c = ContainerOf(e); c != null && depth++ < MaxNesting; c = ContainerOf(c))
            if (c == container) return true;
        return false;
    }

    /// <summary>Puts an entity into an agent's hands, from wherever it was. False if <see cref="CanCarry"/> says no.</summary>
    public bool GiveTo(Agent agent, Entity e)
    {
        if (!CanCarry(agent, e)) return false;
        if (e.Placement == EntityPlacement.Held && e.HolderId == agent.Id) return true;
        _world.BeginChange();
        try
        {
            Detach(e);
            e.Placement = EntityPlacement.Held;
            e.HolderId = agent.Id;
            Attach(e);
            _world.Tell(World.Event.Moved, e);
        }
        finally { _world.EndChange(); }
        return true;
    }

    /// <summary>Puts an entity into a container, from wherever it was. False if it does not <see cref="Fits"/>.</summary>
    public bool PutInto(Entity container, Entity e)
    {
        if (!Fits(container, e)) return false;
        if (e.Placement == EntityPlacement.Contained && e.HolderId == container.Id) return true;
        _world.BeginChange();
        try
        {
            Detach(e);
            e.Placement = EntityPlacement.Contained;
            e.HolderId = container.Id;
            Attach(e);
            _world.Tell(World.Event.Moved, e);
        }
        finally { _world.EndChange(); }
        return true;
    }
}
