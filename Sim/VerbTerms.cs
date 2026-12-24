namespace Sim;

/// <summary>Somebody doing something to an entity, or thinking of it: what the functions of <see cref="VerbTerms"/> are asked about.</summary>
/// <param name="With">The item to use for it, if one was named. It may not be in the agent's hands.</param>
public readonly record struct VerbUse(Agent Agent, Entity Target, string Verb, Entity? With);

/// <summary>
/// The game's terms for a verb: what it is called, what one should know, who may do it, and what
/// it costs whom. Set with <see cref="VerbRegistry.SetTerms(string, VerbTerms)"/> for a verb or for a
/// verb on one type of entity; what is left out there comes from the terms for the verb, and
/// what those leave out is as if there were none. What the verb does is its handler's affair.
///
/// The functions depend on the state of the game only and should change nothing, except that they
/// may do whatever a handler may. If one throws, the order is not given (or nothing is done), and an
/// agent already at it drops the job; the exception reaches the caller either way. Terms are
/// code and not saved: a game sets the same ones when it is started again, before the first step.
/// </summary>
public sealed class VerbTerms
{
    /// <summary>What to call it in a menu ("Take the crown"). Null, or no function: the name of the verb.</summary>
    public Func<Simulation, VerbUse, string?>? Label { get; init; }

    /// <summary>What to know before doing it ("loud").</summary>
    public Func<Simulation, VerbUse, string?>? Note { get; init; }

    /// <summary>
    /// Why the agent may not do it; <see cref="Reason.None"/> if it may. In the game's own words with
    /// <c>Reason.TooHeavy.Saying("too heavy for her")</c>. It comes before the verb's own conditions and
    /// can only add to them. It is asked when an order is given, when the agent has got there, and when
    /// its time is over and it would happen, and whatever it refuses is not done, by anybody.
    ///
    /// A verb that is not even to be offered to this agent is refused with <see cref="Reason.Hiding"/>:
    /// <c>new Reason("no medic").Hiding()</c>. <see cref="Simulation.ActionsOn"/> leaves it out; in
    /// everything else it is a refusal like any other.
    ///
    /// For <see cref="VerbNames.Open"/> and <see cref="VerbNames.Unlock"/> it also holds for agents
    /// that walk through a door: one that may not open it finds no way there. Of a locked door only
    /// <see cref="VerbNames.Unlock"/> is asked in advance, and opening it once it is unlocked.
    /// While a way is being looked for no file can be loaded from here.
    /// </summary>
    public Func<Simulation, VerbUse, Reason>? Refusal { get; init; }

    /// <summary>
    /// What it costs this agent, given what the entity's type says (<see cref="VerbDef"/>). Settled when
    /// the order is accepted: that number is spent and paid, whatever changes on the way, and is
    /// saved with the order. In walking through a door the points of <see cref="VerbNames.Open"/> and
    /// <see cref="VerbNames.Unlock"/> are part of the price of the step, settled with the route.
    /// </summary>
    public Func<Simulation, VerbUse, WorkCost, WorkCost>? Cost { get; init; }
}

/// <summary>Something an agent could do to an entity, for a menu, a hint or an AI: see <see cref="Simulation.ActionsOn"/>.</summary>
/// <param name="Cost">What an order given now would cost, apart from the way there. Action points are to be compared with the agent's: too few are no <paramref name="Refusal"/>.</param>
/// <param name="Refusal">Why it cannot be done now; <see cref="Reason.None"/> if it can. <see cref="Reason.Text"/> has the game's words for it, if it gave any.</param>
public sealed record VerbAction(Entity Target, string Verb, Entity? With, string Label, string Note, WorkCost Cost, Reason Refusal)
{
    public bool Possible => Refusal.IsNone;
}

public sealed partial class VerbRegistry
{
    private readonly Dictionary<string, VerbTerms> _terms = new();
    private readonly Dictionary<(string Def, string Verb), VerbTerms> _termsByDef = new();
    /// <summary>The conditions of the built-in verbs, by handler, so that they can be looked at without doing anything.</summary>
    private readonly Dictionary<VerbHandler, Func<Simulation, Agent, Entity, Entity?, Reason>> _conditions = new();

    /// <summary>Called when there are terms for what agents do in walking through a door.</summary>
    internal Action? DoorTermsSet;

    /// <summary>Sets the terms for a verb, in place of earlier ones, for every entity type as far as it has none of its own.</summary>
    public void SetTerms(string verb, VerbTerms terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        _terms[verb] = terms;
        if (verb is VerbNames.Open or VerbNames.Unlock) DoorTermsSet?.Invoke();
    }

    /// <summary>Sets the terms for a verb on one entity type.</summary>
    public void SetTerms(string defName, string verb, VerbTerms terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        _termsByDef[(defName, verb)] = terms;
        if (verb is VerbNames.Open or VerbNames.Unlock) DoorTermsSet?.Invoke();
    }

    internal bool HasTerms(EntityDef def, string verb) =>
        (_terms.Count > 0 && _terms.ContainsKey(verb)) || (_termsByDef.Count > 0 && _termsByDef.ContainsKey((def.Name, verb)));

    /// <summary>One of the functions: that of the entity type, or else that of the verb.</summary>
    internal T? Term<T>(in VerbUse use, Func<VerbTerms, T?> which) where T : class
    {
        if (_termsByDef.Count > 0 && _termsByDef.TryGetValue((use.Target.Def.Name, use.Verb), out var terms) && which(terms) is { } own) return own;
        return _terms.Count > 0 && _terms.TryGetValue(use.Verb, out terms) ? which(terms) : null;
    }

    /// <summary>A verb in two parts: what it requires, and what it does then.</summary>
    internal void BuiltIn(string verb, Func<Simulation, Agent, Entity, Entity?, Reason> whyNot, Action<Simulation, Agent, Entity, Entity?> effect)
    {
        VerbHandler handler = (sim, agent, target, with) =>
        {
            int loads = sim.World.LoadCount;
            var why = whyNot(sim, agent, target, with);
            if (sim.World.LoadCount != loads) return sim.Refuse(Reason.Cancelled); // by the game's lock rule
            if (!why.IsNone) return sim.Refuse(why);
            effect(sim, agent, target, with);
            return true;
        };
        Register(verb, handler);
        _conditions[handler] = whyNot;
    }

    /// <summary>What a built-in verb has against it; <see cref="Reason.None"/> also if only trying will tell, as with a game's handlers.</summary>
    internal Reason Condition(Simulation sim, in VerbUse use) =>
        Find(use.Target.Def, use.Verb) is { } handler && _conditions.TryGetValue(handler, out var whyNot)
            ? whyNot(sim, use.Agent, use.Target, use.With) : Reason.None;
}

public sealed partial class Simulation
{
    /// <summary>What the game has against it. (After a call, see whether a file was loaded in it.)</summary>
    private Reason RefusalOf(in VerbUse use)
    {
        if (Verbs.Term(use, static t => t.Refusal) is not { } refusal) return Reason.None;
        using (World.As(null)) return refusal(this, use);
    }

    private WorkCost CostOf(in VerbUse use)
    {
        var usual = use.Target.Def.Verb(use.Verb) is { } def ? new WorkCost(def.Seconds, def.ActionPoints) : default;
        if (Verbs.Term(use, static t => t.Cost) is not { } cost) return usual.Bounded;
        using (World.As(null)) return cost(this, use, usual).Bounded;
    }

    /// <summary>
    /// What an agent could do to an entity: one entry for each verb of its type, in that order,
    /// those that are refused included, except where the terms hide them (<see cref="Reason.Hiding"/>). What is in a container is asked about one by one.
    /// Whose turn it is and whether there is a way there are not looked at.
    /// </summary>
    public List<VerbAction> ActionsOn(Agent agent, Entity target, Entity? with = null)
    {
        var actions = new List<VerbAction>();
        if (!target.Alive) return actions;
        int loads = World.LoadCount;
        foreach (var verb in target.Def.Verbs)
        {
            var action = ActionOn(agent, target, verb.Name, with);
            if (!action.Refusal.Hidden) actions.Add(action);
            if (World.LoadCount == loads) continue;
            actions.Clear(); // a function of the game loaded a file: these things are gone
            break;
        }
        return actions;
    }

    /// <summary>
    /// How it would be to do a verb to an entity now: its label, note and cost by the game's
    /// <see cref="VerbTerms"/>, and why it is refused, if it is. An order given in this state costs
    /// exactly this, and is refused for this. For a verb with a handler of the game's own only
    /// the terms can tell; the handler is not tried.
    /// </summary>
    public VerbAction ActionOn(Agent agent, Entity target, string verb, Entity? with = null)
    {
        if (!target.Alive || target.Def.Verb(verb) == null)
            return new VerbAction(target, verb, with, verb, "", default, target.Alive ? Reason.UnknownVerb : Reason.TargetGone);

        int loads = World.LoadCount;
        var use = new VerbUse(agent, target, verb, with);
        string label = Verbs.Term(use, static t => t.Label)?.Invoke(this, use) ?? verb;
        string note = StillThere() ? Verbs.Term(use, static t => t.Note)?.Invoke(this, use) ?? "" : "";
        var cost = StillThere() ? CostOf(use) : default;
        var refusal = StillThere() && !agent.Gone && with is not { Alive: false } ? RefusalOf(use) : Reason.None;
        // (After the game's functions, which may have come with changes.)
        var why = !agent.Present ? Reason.AgentAway : !agent.CanWork ? Reason.CannotWork : with is { Alive: false } ? Reason.MissingItem : refusal;
        if (refusal.Hidden) why = why.Hiding(); // whatever else there is to say
        if (why.IsNone && StillThere() && with != null && World.Entities.CarrierOf(with) != agent.Id) why = Reason.MissingItem;
        if (why.IsNone && StillThere()) why = Verbs.Condition(this, use);
        if (!StillThere()) why = Reason.TargetGone;
        else if (!agent.Present && why != Reason.AgentAway) why = Reason.AgentAway; // (as it is, it may be hidden)
        return new VerbAction(target, verb, with, label, note, cost, why);

        bool StillThere() => World.LoadCount == loads && target.Alive;
    }

    // While a way is looked for the game is asked about the doors on it, and its functions may do
    // what handlers may: send the agent elsewhere or away, end its turn, take its points. The way
    // found is then one for an agent that is no more. So whoever looks for one notes how the
    // agent stands before, and does not go on if that has changed: what the game did holds.

    /// <summary>All about an agent that a way found for it, and its price, depend on.</summary>
    internal readonly record struct Standing(
        bool Present, Int3 Start, List<Int3>? Path, int Next, Int3? Goal, WorkOrder? Work, int WadeBonus,
        bool InTurns, bool Active, int Session, int Round, int Points, long Trip);

    internal Standing StandingOf(Agent agent) => new(
        agent.Present, RouteStart(agent), agent.Path, agent.Next, agent.Goal, agent.Work, agent.WadeBonus,
        InTurns(agent), agent == ActiveAgent, _session, Round, agent.ActionPoints, _movers?.TripNumber(agent) ?? -1);

    /// <summary>What an order comes to for which a way has been looked for: <paramref name="why"/>, unless the agent does not stand as before.</summary>
    internal Reason After(Agent agent, in Standing before, Reason why) =>
        !agent.Present ? Reason.AgentAway : StandingOf(agent) != before ? Reason.Cancelled : why;

    /// <summary>One of the game's functions failed while an agent was looking for its way, or about to open a door on it.</summary>
    private bool _doorTermsFailed;

    /// <summary>Terms that order somebody about are asked again from the search for that order, and so on. More than this never ends.</summary>
    private const int MostNested = 16;

    /// <summary>See <see cref="EntityStore.PassageTerms"/>.</summary>
    private int? PassagePoints(Agent mover, Entity door, string verb)
    {
        if (World.LookingForWay >= MostNested)
        {
            _doorTermsFailed = true;
            throw new InvalidOperationException("The terms for a door give orders that ask for the terms for a door again, without end.");
        }
        var use = new VerbUse(mover, door, verb, null);
        World.LookingForWay++; // the search cannot go on in another world
        try
        {
            // That it is locked is no reason here: it will be unlocked by then.
            if (!(verb == VerbNames.Open && door.IsLocked) && !RefusalOf(use).IsNone) return null;
            return door.Def.Verb(verb) == null ? 0 : CostOf(use).ActionPoints;
        }
        catch
        {
            _doorTermsFailed = true;
            throw;
        }
        finally { World.LookingForWay--; }
    }
}
