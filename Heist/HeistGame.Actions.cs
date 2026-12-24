using Sim;
using Sim.Ai;

namespace Heist;

/// <summary>Something somebody of the crew could do to a thing, for a menu, a hint or a bot.</summary>
/// <param name="WhyNot">Null if it can be done; otherwise what is in the way, for the player.</param>
/// <param name="Note">What to know before doing it ("loud").</param>
public sealed record HeistAction(string Label, Entity Target, string Verb, string? WhyNot = null, string Note = "")
{
    public bool Possible => WhyNot == null;
    public VerbDef Cost => Target.Def.Verb(Verb)!;
}

public sealed partial class HeistGame
{
    public const double PickLoudness = 4, BangLoudness = 16, GlassLoudness = 18, CoinLoudness = 11, BellLoudness = 24;
    public const double ThrowRange = 11;

    /// <summary>A coin landed, a pane broke: something that is heard and worth showing.</summary>
    private void MakeNoise(Int3 at, double loudness, Agent? by = null) => Sim.EmitNoise(Vec3d.CentreOf(at), loudness, by);

    private void RegisterVerbs()
    {
        bool Can(Agent agent, string skill) => MemberOf(agent) is { } who && Has(who, skill);

        foreach (string type in new[] { HeistDefs.Door, HeistDefs.Case })
        {
            Sim.Verbs.Register(type, HeistVerbs.Pick, (_, agent, e, _) =>
            {
                if (!e.IsLocked || !Can(agent, "locks")) return false;
                e.Set(StateKeys.Locked, false);
                if (e.Def.Name == HeistDefs.Case) e.Set(StateKeys.Open, true);
                return true;
            });
            Sim.Verbs.Register(type, HeistVerbs.Force, (_, agent, e, _) =>
            {
                if (!e.IsLocked || !Can(agent, "strength")) return false;
                e.Set(HeistKeys.Broken, true);
                e.Set(StateKeys.Locked, false);
                e.Set(StateKeys.Open, true);
                MakeNoise(agent.Cell, type == HeistDefs.Case ? GlassLoudness : BangLoudness, agent);
                return true;
            });
            Sim.Verbs.Register(type, VerbNames.Close, (_, _, e, _) =>
            {
                if (!e.IsOpen || e.Get(HeistKeys.Broken).AsBool) return false;
                e.Set(StateKeys.Open, false);
                return true;
            });
        }
        Sim.Verbs.Register(HeistVerbs.Wire, (_, agent, e, _) =>
        {
            if (agent.Team != GuardTeam && !Can(agent, "locks")) return false;
            e.Set(StateKeys.On, !e.IsOn);
            return true;
        });
        Sim.Verbs.Register(HeistVerbs.DriveOff, (_, agent, _, _) =>
        {
            if (MemberOf(agent) is not { Caught: false }) return false;
            foreach (var who in Free.Where(AtVan).ToArray()) Stow(who.Agent); // nobody drives off with it on their knees
            if (!Aboard(Find("crown"))) return false;
            Story.Raise("drive_off", agent);
            return true;
        });
        Sim.Verbs.Register(HeistVerbs.Throw, (_, agent, coin, _) =>
        {
            if (MemberOf(agent) is not { CoinTarget: { } target } who) return false;
            who.CoinTarget = null;
            if (!CanThrowTo(who, target) || !World.Entities.PlaceInCells(coin, target)) return false;
            MakeNoise(target, CoinLoudness); // nobody's: the guards hear a sound, not a person
            return true;
        });
    }

    /// <summary>While somebody works on a lock it scratches, once a second.</summary>
    private void ScratchAtLocks(StepInfo step)
    {
        if (!step.TimeAdvances || step.Tick % 60 != 0) return;
        foreach (var who in _crew)
            if (who.Agent is { InteractVerb: HeistVerbs.Pick, Moving: false } agent) MakeNoise(agent.Cell, PickLoudness, agent);
    }

    // ---- throwing ----

    /// <summary>Can a coin be thrown so that it lands in a cell? It must be near enough, in view, and have a floor to land on.</summary>
    public bool CanThrowTo(CrewMember who, Int3 cell)
    {
        var agent = who.Agent;
        var eye = Perception.EyePosition(agent);
        var spot = new Vec3d(cell.X + 0.5, cell.Y + 0.4, cell.Z + 0.5);
        return eye.DistanceTo(spot) <= ThrowRange && Nav.IsStandable(World, cell, ignoreFill: true) && Perception.HasLineOfSight(World, eye, spot);
    }

    /// <summary>Throws one of the carried coins at a cell. False if there is none, or it cannot be.</summary>
    public bool OrderThrow(CrewMember who, Int3 cell)
    {
        if (who.Caught || CoinsOf(who).FirstOrDefault() is not { } coin || !CanThrowTo(who, cell)) return false;
        who.CoinTarget = cell;
        if (Sim.OrderInteract(who.Agent, coin, HeistVerbs.Throw)) return true;
        who.CoinTarget = null;
        return false;
    }

    // ---- what can be done to a thing ----

    /// <summary>
    /// Everything somebody could do to a thing now, what a click does first. Things that would be
    /// possible for another of the crew, or with a key, are listed with the reason why not.
    /// </summary>
    public List<HeistAction> ActionsFor(CrewMember who, Entity e)
    {
        var list = new List<HeistAction>();
        if (!e.Alive || who.Caught) return list;
        var store = World.Entities;
        var agent = who.Agent;
        bool broken = e.Get(HeistKeys.Broken).AsBool;

        if (store.ContentsAccessible(e) || e.Placement != EntityPlacement.None)
            if (e.Def.Verb(VerbNames.Take) != null && e.Placement is not EntityPlacement.Held) list.Add(Take(e));
        if (e.Def.IsContainer && e.Def.Name != HeistDefs.Van && (!e.Def.Openable || e.IsOpen))
            foreach (var item in store.ContentsOf(e)) list.Add(Take(item));

        if (e.Def.Openable)
        {
            string what = Label(e);
            if (e.IsLocked)
            {
                if (store.HasKeyFor(agent, e)) list.Add(new($"Unlock the {what}", e, VerbNames.Unlock, Note: "with the key"));
                if (e.Def.Verb(HeistVerbs.Pick) != null)
                {
                    if (Has(who, "locks")) list.Add(new($"Pick the lock of the {what}", e, HeistVerbs.Pick, Note: "quiet"));
                    if (Has(who, "strength")) list.Add(new(e.Def.Name == HeistDefs.Case ? $"Smash the {what}" : $"Break the {what} open", e, HeistVerbs.Force, Note: "LOUD"));
                    if (list.Count == 0) list.Add(new($"Open the {what}", e, VerbNames.Open, "locked: Odile can pick it, Bram can break it"));
                }
                else if (list.Count == 0) list.Add(new($"Open the {what}", e, VerbNames.Open, "locked, and too strong to break: find the key"));
            }
            else if (!e.IsOpen) list.Add(new($"Open the {what}", e, VerbNames.Open));
            else if (!broken) list.Add(new($"Close the {what}", e, VerbNames.Close, Note: e.Def.PassableWhenOpen ? "guards notice open doors" : World.Entities.ContentsOf(e).Count > 0 ? "guards notice open cases" : "guards notice empty cases, open or shut"));
        }
        if (e.Def.Verb(VerbNames.Toggle) != null)
        {
            bool power = store.Get(_fuseBox)!.IsOn;
            list.Add(new(e.IsOn ? "Switch the light off" : "Switch the light on", e, VerbNames.Toggle, Note: power ? "" : "the power is cut"));
        }
        if (e.Id == _fuseBox)
            list.Add(new(e.IsOn ? "Cut the power" : "Put the power back on", e, HeistVerbs.Wire,
                Has(who, "locks") ? null : "that is a job for Odile", e.IsOn ? "the whole museum goes dark, and that warns the guards" : ""));
        if (e.Def.Name == HeistDefs.Van)
        {
            // Whoever drives gets there by driving.
            string missing = string.Join(" and ", Free.Where(c => c != who && !AtVan(c)).Select(c => c.Name));
            string? why = LootOf(who).Any(l => l.Def.Name == HeistDefs.Crown) || Aboard(Find("crown")) ? null : "not without the Comet Crown";
            list.Add(new("Drive off", e, HeistVerbs.DriveOff, why, missing.Length > 0 ? $"LEAVES {missing} BEHIND" : "everybody is here"));
        }
        return list;

        HeistAction Take(Entity item)
        {
            string weight = item.Def.Weight >= 1 ? $"{item.Def.Weight:0} kg" : "";
            string? why = store.CanCarry(agent, item) ? null
                : item.Def.Weight > who.Profile.Carries ? $"too heavy for {who.Name}: {weight}, Bram can" : $"{who.Name} carries too much already";
            return new($"Take the {Label(item)}", item, VerbNames.Take, why, weight);
        }
    }

    /// <summary>Is somebody back at the van?</summary>
    public bool AtVan(CrewMember who) => World.Zones.Contains("van", who.Agent.Cell);

    /// <summary>Walks there and does it. False if that is not possible (now).</summary>
    public bool Order(CrewMember who, HeistAction action) => action.Possible && Sim.OrderInteract(who.Agent, action.Target, action.Verb);
}
