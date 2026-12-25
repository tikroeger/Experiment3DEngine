namespace Sim;

public enum ForceAct : byte { Lift, Carry, Shake, Drop, Throw, Use }

/// <summary>
/// What a rule tells a force to do, by names: things by theirs, somebody by a tag, places by a marker. Carried out by <see cref="ForceSim.Do"/>.
/// To lift, shake, drop and use are done to every thing of the name that can be reached; one is thrown or carried, the first that can be.
/// </summary>
public sealed record ForceOrder(string Force, ForceAct Act, string Thing)
{
    /// <summary>From whom the force comes: whoever of those with this tag can do it, the first by id. Left out, with <see cref="From"/>: from where the thing is.</summary>
    public string? By { get; init; }
    /// <summary>Or the marker of the place it comes from.</summary>
    public string? From { get; init; }
    /// <summary>At whom it is thrown: the nearest of those with this tag.</summary>
    public string? At { get; init; }
    /// <summary>The marker it is carried to, or thrown at.</summary>
    public string? To { get; init; }
    /// <summary>What <see cref="ForceAct.Use"/> does: "open", "close", "toggle" or what the game has taught the forces.</summary>
    public string? Verb { get; init; }
    /// <summary>With a bang.</summary>
    public bool Hard { get; init; }
    /// <summary>How many cells it is lifted.</summary>
    public int Height { get; init; } = 1;
    /// <summary>How long it shakes.</summary>
    public long Ticks { get; init; } = 120;

    /// <summary>What does not belong together in it, or null.</summary>
    internal string? Problem() =>
        string.IsNullOrEmpty(Force) ? "the force needs a name"
        : string.IsNullOrEmpty(Thing) ? "the thing needs a name"
        : By != null && From != null ? "a force comes 'by' somebody or 'from' a place, not both"
        : Act == ForceAct.Carry && To == null ? "'to' is missing: carry it to which marker?"
        : Act == ForceAct.Throw && (At == null) == (To == null) ? "throw it either 'at' those with a tag or 'to' a marker"
        : Act == ForceAct.Use && string.IsNullOrEmpty(Verb) ? "'verb' is missing: what should it do to the thing?"
        : Height is < 1 or > 1000 ? "'height' must be from 1 to 1000 cells"
        : Ticks is < 1 or > ForceSim.MaxShakes ? "it shakes for up to an hour"
        : new[] { By, At }.Any(t => t != null && Scenarios.Scenario.NameProblem(t, "tag") != null) ? "a tag needs a proper name" : null;
}

public sealed partial class ForceSim
{
    /// <summary>
    /// Carries out what a rule says. Returns to how many things it was done; 0 if there is none of that name, nothing is within reach, it is too
    /// heavy … Throws <see cref="ArgumentException"/> for an unknown force.
    /// </summary>
    public int Do(ForceOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Problem() is { } problem) throw new ArgumentException(problem, nameof(order));
        Known(order.Force);
        var things = new List<Entity>();
        foreach (var e in World.Entities.All)
            if (Scenarios.Scenario.HandleOf(e) == order.Thing) things.Add(e);
        if (order.Act is ForceAct.Throw or ForceAct.Carry)
        {
            int loads = World.LoadCount;
            foreach (var e in things)
            {
                if (To(order, e)) return 1;
                if (World.LoadCount != loads) return 0;
            }
            return 0;
        }
        // Told when all of it is done, so that a save made on being told of the first has the whole of it.
        int done = 0;
        World.InOneGo(() =>
        {
            foreach (var e in things)
                if (To(order, e)) done++;
        });
        Tell();
        return done;
    }

    private bool To(ForceOrder order, Entity e)
    {
        if (order.Act == ForceAct.Drop) return Of(e)?.Force == order.Force && Drop(e);
        if (order.By == null)
        {
            Int3 from = _sim.PlaceOf(e);
            if (order.From != null)
            {
                if (!World.Markers.TryGet(order.From, out var marker)) return false;
                from = marker.Cell;
            }
            return Try(order, from, e).IsNone;
        }
        int loads = World.LoadCount;
        foreach (var a in _sim.AgentList.ToArray())
        {
            if (!a.Present || !_sim.HasTag(a, order.By)) continue;
            if (Try(order, a, e).IsNone) return true;
            if (World.LoadCount != loads) return false;
        }
        return false;
    }

    private Reason Try(ForceOrder order, ForceSource source, Entity e)
    {
        Marker? to = null;
        if (order.To != null && !World.Markers.TryGet(order.To, out to)) return Reason.TargetGone;
        switch (order.Act)
        {
            case ForceAct.Lift: return Lift(order.Force, source, e, order.Height);
            case ForceAct.Shake: return Shake(order.Force, source, e, (int)order.Ticks);
            case ForceAct.Use: return Use(order.Force, source, e, order.Verb!, order.Hard);
            case ForceAct.Carry: return Carry(order.Force, source, e, to!.Cell);
            default:
                if (to != null) return Throw(order.Force, source, e, Vec3d.CentreOf(to.Cell));
                Agent? nearest = null;
                double least = double.PositiveInfinity;
                foreach (var a in _sim.AgentList)
                {
                    if (!a.Present || a == source.Agent || !_sim.HasTag(a, order.At!)) continue;
                    double far = _sim.FeetOf(a).DistanceTo(Middle(e));
                    if (far < least) (nearest, least) = (a, far);
                }
                return nearest == null ? Reason.AgentAway : Throw(order.Force, source, e, nearest);
        }
    }

    /// <summary>Does <see cref="Use"/> know what to do for this verb?</summary>
    public bool Knows(string verb) => _verbs.ContainsKey(verb);
}
