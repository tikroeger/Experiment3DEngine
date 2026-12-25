using Sim;

namespace Heist;

/// <summary>Something somebody of the crew could do to a thing, for a menu, a hint or a bot: what the engine says of a verb by the terms below.</summary>
/// <param name="Cost">What it takes this one, apart from the way there.</param>
/// <param name="WhyNot">Null if it can be done; otherwise what is in the way, for the player.</param>
/// <param name="Note">What to know before doing it ("LOUD").</param>
public sealed record HeistAction(string Label, Entity Target, string Verb, WorkCost Cost, string? WhyNot = null, string Note = "")
{
    public bool Possible => WhyNot == null;
}

// Who may do what, what it is called, and what it costs whom. The verbs themselves are in
// HeistGame.Actions.cs; the engine asks here before an order is given and again before it is carried out.
//
// A refusal is shown to the player, in the words given here. What is not up for discussion
// (shutting what is shut, picking locks without having learnt it) is hidden, and not listed.
public sealed partial class HeistGame
{
    private static readonly Reason NotLearnt = new("not learnt"), BrokenOpen = new("broken"), NoTarget = new("no target"), NoCrown = new("no crown");

    /// <summary>What it takes to break a lock or a pane; picking the lock takes what the type of the thing says.</summary>
    private static readonly WorkCost ByForce = new(1.2, 4);

    private void SetTerms()
    {
        var verbs = Sim.Verbs;
        foreach (string type in new[] { HeistDefs.Door, HeistDefs.SteelDoor, HeistDefs.Case })
        {
            verbs.SetTerms(type, VerbNames.Open, new()
            {
                Label = (_, use) => $"Open the {Label(use.Target)}",
                Refusal = (_, use) => use.Target.IsOpen ? Reason.AlreadyDone.Hiding() : use.Target.IsLocked ? WhyLocked(use) : Reason.None,
            });
            verbs.SetTerms(type, VerbNames.Close, new()
            {
                Label = (_, use) => $"Close the {Label(use.Target)}",
                Note = (_, use) => use.Target.Def.PassableWhenOpen ? "guards notice open doors"
                    : World.Entities.ContentsOf(use.Target).Count > 0 ? "guards notice open cases" : "guards notice empty cases, open or shut",
                Refusal = (_, use) => !use.Target.IsOpen ? Reason.AlreadyDone.Hiding() : use.Target.Get(HeistKeys.Broken).AsBool ? BrokenOpen.Hiding() : Reason.None,
            });
            verbs.SetTerms(type, VerbNames.Unlock, new()
            {
                Label = (_, use) => $"Unlock the {Label(use.Target)}",
                Note = (_, _) => "with the key",
                Refusal = (_, use) => !use.Target.IsLocked ? Reason.AlreadyDone.Hiding() : World.Entities.CanUnlock(use.Agent, use.Target) ? Reason.None : Reason.NoKey.Hiding(),
            });
        }
        verbs.SetTerms(HeistVerbs.BreakIn, new()
        {
            Label = (_, use) => Picks(use.Agent) ? $"Pick the lock of the {Label(use.Target)}"
                : use.Target.Def.Name == HeistDefs.Case ? $"Smash the {Label(use.Target)}" : $"Break the {Label(use.Target)} open",
            Note = (_, use) => Picks(use.Agent) ? "quiet" : "LOUD",
            Refusal = (_, use) => !use.Target.IsLocked ? Reason.AlreadyDone.Hiding() : CanBreakIn(use.Agent) ? Reason.None : NotLearnt.Hiding(),
            Cost = (_, use, picking) => Picks(use.Agent) ? picking : ByForce,
        });
        // The first saves do not say what an order costs that was given before; the types of things no longer know these verbs.
        verbs.SetTerms(HeistVerbs.OldPick, new() { Cost = (_, _, _) => HeistDefs.Picking });
        verbs.SetTerms(HeistVerbs.OldForce, new() { Cost = (_, _, _) => ByForce });
        verbs.SetTerms(VerbNames.Take, new()
        {
            Label = (_, use) => $"Take the {Label(use.Target)}",
            Note = (_, use) => Weight(use.Target),
            Refusal = (_, use) => use.Target.Placement == EntityPlacement.Held ? Reason.HeldBySomebody.Hiding()
                : !World.Entities.ContentsAccessible(use.Target) ? Reason.Shut.Hiding()
                : MemberOf(use.Agent) is not { } who || World.Entities.CanCarry(use.Agent, use.Target) ? Reason.None
                : use.Target.Def.Weight > who.Profile.Carries ? Reason.TooHeavy.Saying($"too heavy for {who.Name}: {Weight(use.Target)}, Bram can")
                : Reason.HandsFull.Saying($"{who.Name} carries too much already"),
        });
        verbs.SetTerms(VerbNames.Toggle, new()
        {
            Label = (_, use) => use.Target.IsOn ? "Switch the light off" : "Switch the light on",
            Note = (_, _) => World.Entities.Get(_fuseBox)!.IsOn ? "" : "the power is cut",
        });
        verbs.SetTerms(HeistVerbs.Wire, new()
        {
            Label = (_, use) => use.Target.IsOn ? "Cut the power" : "Put the power back on",
            Note = (_, use) => use.Target.IsOn ? "the whole museum goes dark, and that warns the guards" : "",
            Refusal = (_, use) => use.Agent.Team == GuardTeam || Can(use.Agent, "locks") ? Reason.None : NotLearnt.Saying("that is a job for Odile"),
        });
        verbs.SetTerms(HeistVerbs.DriveOff, new()
        {
            Label = (_, _) => "Drive off",
            Note = (_, use) =>
            {
                // Whoever drives gets there by driving.
                string missing = string.Join(" and ", Free.Where(c => c.Agent != use.Agent && !AtVan(c)).Select(c => c.Name));
                return missing.Length > 0 ? $"LEAVES {missing} BEHIND" : "everybody is here";
            },
            Refusal = (_, use) => MemberOf(use.Agent) is not { } who ? NotLearnt.Hiding()
                : LootOf(who).Any(l => l.Def.Name == HeistDefs.Crown) || Aboard(Find("crown")) ? Reason.None : NoCrown.Saying("not without the Comet Crown"),
        });
        // Only by way of OrderThrow, which says where to.
        verbs.SetTerms(HeistVerbs.Throw, new() { Refusal = (_, use) => MemberOf(use.Agent)?.CoinTarget == null ? NoTarget.Hiding() : Reason.None });
    }

    private static string Weight(Entity e) => e.Def.Weight >= 1 ? $"{e.Def.Weight:0} kg" : "";

    private bool Can(Agent agent, string skill) => MemberOf(agent) is { } who && Has(who, skill);
    /// <summary>Does this one open locks without a sound? Whoever can does not break them.</summary>
    private bool Picks(Agent agent) => Can(agent, "locks");
    private bool CanBreakIn(Agent agent) => Picks(agent) || Can(agent, "strength");

    /// <summary>A locked thing is not opened just so. Whoever has another way to do it need not be told who else has one.</summary>
    private Reason WhyLocked(in VerbUse use)
    {
        bool weak = use.Target.Def.Verb(HeistVerbs.BreakIn) != null;
        if (MemberOf(use.Agent) == null || World.Entities.HasKeyFor(use.Agent, use.Target) || (weak && CanBreakIn(use.Agent))) return Reason.Locked.Hiding();
        return Reason.Locked.Saying(weak ? "locked: Odile can pick it, Bram can break it" : "locked, and too strong to break: find the key");
    }

    /// <summary>
    /// Everything somebody could do to a thing now, what a click does first. Things that would be
    /// possible for another of the crew, or with a key, are listed with the reason why not.
    /// </summary>
    public List<HeistAction> ActionsFor(CrewMember who, Entity e)
    {
        var list = new List<HeistAction>();
        if (!e.Alive || who.Caught) return list;
        // What lies in it first. The van gives nothing back.
        if (e.Def.IsContainer && e.Def.Name != HeistDefs.Van && (!e.Def.Openable || e.IsOpen))
            foreach (var item in World.Entities.ContentsOf(e)) Add(Sim.ActionOn(who.Agent, item, VerbNames.Take));
        foreach (var action in Sim.ActionsOn(who.Agent, e)) Add(action);
        return list;

        void Add(VerbAction a)
        {
            if (!a.Refusal.Hidden) list.Add(new(a.Label, a.Target, a.Verb, a.Cost, a.Possible ? null : a.Refusal.Text ?? a.Refusal.ToString(), a.Note));
        }
    }

    /// <summary>Walks there and does it. False if that is not possible (now).</summary>
    public bool Order(CrewMember who, HeistAction action) => action.Possible && Sim.OrderInteract(who.Agent, action.Target, action.Verb);
}
