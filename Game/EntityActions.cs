using System.Collections.Generic;
using Sim;

/// <summary>Something a character can do with an entity right now, ready to be offered in a menu and ordered.</summary>
/// <param name="Target">Usually the entity asked about; what is to be taken out if it is a container.</param>
/// <param name="With">What the character uses for it, such as the thing to put in.</param>
public sealed record EntityAction(string Label, Entity Target, string Verb, Entity? With = null)
{
    /// <summary>Walks there and does it. False if there is no way.</summary>
    public bool Order(Simulation sim, Agent agent) => sim.OrderInteract(agent, Target, Verb, With);
}

/// <summary>
/// Which of the verbs of an entity make sense at the moment. The ones the foundation carries out itself are left out while
/// they would fail (opening what is open); verbs of a game are always listed.
/// </summary>
public static class EntityActions
{
    public static List<EntityAction> For(Simulation sim, Agent agent, Entity e)
    {
        var store = sim.Entities;
        var actions = new List<EntityAction>();
        if (!e.Alive) return actions;
        foreach (var verb in e.Def.Verbs)
        {
            switch (verb.Name)
            {
                case VerbNames.Open when !e.Def.Openable || e.IsOpen || e.IsLocked:
                case VerbNames.Close when !e.Def.Openable || !e.IsOpen:
                case VerbNames.Lock when !e.Def.Openable || e.IsOpen || e.IsLocked || !store.CanUnlock(agent, e):
                case VerbNames.Unlock when !e.IsLocked || !store.CanUnlock(agent, e):
                case VerbNames.Take when !store.CanCarry(agent, e) || !store.ContentsAccessible(e) || store.CarrierOf(e) >= 0:
                    break;
                case VerbNames.Put:
                    if (e.Def.Openable && !e.IsOpen) break;
                    foreach (var item in store.HeldBy(agent))
                        if (store.Fits(e, item)) actions.Add(new($"put {Name(item)} in", e, verb.Name, item));
                    break;
                case VerbNames.Toggle:
                    actions.Add(new(e.IsOn ? "switch off" : "switch on", e, verb.Name));
                    break;
                default:
                    actions.Add(new(verb.Name, e, verb.Name));
                    break;
            }
        }
        // What lies in an open box is taken by way of the box.
        if (e.Def.IsContainer && (!e.Def.Openable || e.IsOpen))
            foreach (var item in store.ContentsOf(e))
                if (item.Def.Verb(VerbNames.Take) != null && store.CanCarry(agent, item) && store.ContentsAccessible(item))
                    actions.Add(new($"take {Name(item)}", item, VerbNames.Take));
        return actions;
    }

    /// <summary>What to call an entity: its "name" value or that of its type.</summary>
    public static string Name(Entity e) => e.Get("name") is { Kind: EntityValueKind.Text } name ? name.AsText : e.Def.Name;

    /// <summary>A few words on its state, for a hint under the mouse.</summary>
    public static string Describe(Entity e)
    {
        var words = new List<string>();
        if (e.Def.Openable) words.Add(e.IsLocked ? "locked" : e.IsOpen ? "open" : "shut");
        if (e.State.ContainsKey(StateKeys.On)) words.Add(e.IsOn ? "on" : "off");
        return words.Count == 0 ? Name(e) : $"{Name(e)} ({string.Join(", ", words)})";
    }
}
