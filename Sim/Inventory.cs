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
        while (ContainerOf(e) is { } outer) e = outer;
        return e;
    }

    /// <summary>Id of the agent carrying the entity, directly or inside containers; -1 if nobody does.</summary>
    public int CarrierOf(Entity e)
    {
        var outer = Outermost(e);
        return outer.Placement == EntityPlacement.Held ? outer.HolderId : -1;
    }

    /// <summary>Weight of an entity with everything inside it.</summary>
    public double WeightOf(Entity e)
    {
        double total = e.Def.Weight;
        foreach (var inner in ContentsOf(e)) total += WeightOf(inner);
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
    public double ContentWeight(Entity container) => WeightOf(container) - container.Def.Weight;

    /// <summary>Could the agent take the entity in hand: is it carriable, is a slot free, is it not too heavy?</summary>
    public bool CanCarry(Agent agent, Entity e)
    {
        if (e.Store != this || !e.Def.Carriable) return false;
        if (e.Placement == EntityPlacement.Held && e.HolderId == agent.Id) return true;
        if (HeldBy(agent).Count >= agent.CarrySlots) return false;
        // Taking something out of a bag one already carries adds no weight.
        double extra = CarrierOf(e) == agent.Id ? 0 : WeightOf(e);
        return CarriedWeight(agent) + extra <= agent.CarryCapacity + 1e-9;
    }

    /// <summary>Could the entity go into the container: slot free, not too heavy, and not into itself?</summary>
    public bool Fits(Entity container, Entity e)
    {
        if (e.Store != this || container.Store != this) return false;
        if (!container.Def.IsContainer || !e.Def.Carriable) return false;
        if (e.Placement == EntityPlacement.Contained && e.HolderId == container.Id) return true;
        for (Entity? c = container; c != null; c = ContainerOf(c))
            if (c == e) return false;
        if (ContentsOf(container).Count >= container.Def.Slots) return false;
        return ContentWeight(container) + WeightOf(e) <= container.Def.Capacity + 1e-9;
    }

    /// <summary>Puts an entity into an agent's hands, from wherever it was. False if <see cref="CanCarry"/> says no.</summary>
    public bool GiveTo(Agent agent, Entity e)
    {
        if (!CanCarry(agent, e)) return false;
        if (e.Placement == EntityPlacement.Held && e.HolderId == agent.Id) return true;
        Detach(e);
        e.Placement = EntityPlacement.Held;
        e.HolderId = agent.Id;
        Attach(e);
        Moved?.Invoke(e);
        return true;
    }

    /// <summary>Puts an entity into a container, from wherever it was. False if it does not <see cref="Fits"/>.</summary>
    public bool PutInto(Entity container, Entity e)
    {
        if (!Fits(container, e)) return false;
        if (e.Placement == EntityPlacement.Contained && e.HolderId == container.Id) return true;
        Detach(e);
        e.Placement = EntityPlacement.Contained;
        e.HolderId = container.Id;
        Attach(e);
        Moved?.Invoke(e);
        return true;
    }
}
