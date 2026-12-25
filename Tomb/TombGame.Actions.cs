using Sim;

namespace Tomb;

// Who may do what, what it is called and what it does.
//
// A refusal is shown to the player in the words given here. What is not up for discussion (opening what is open) is
// hidden, and not listed.
public sealed partial class TombGame
{
    private static readonly Reason NotStrong = new("not strong enough"), NothingFits = new("nothing of that weight"), NoHeart = new("no heart"), NotAlone = new("not alone");

    private void RegisterVerbs()
    {
        Sim.Verbs.Register(TombVerbs.Swap, (sim, agent, scale, _) =>
        {
            if (Prize(scale) is not { } prize || Counterweight(agent, scale, prize) is not { } weight) return sim.Refuse(NothingFits);
            // In one and the same moment, as far as the scale is concerned: it is looked at when the tick is over.
            return World.Entities.PutInto(scale, weight) && World.Entities.GiveTo(agent, prize);
        });
        Sim.Verbs.Register(TombVerbs.Weigh, (sim, _, plate, item) => item != null && World.Entities.PlaceInCells(item, plate.Cell) || sim.Refuse(Reason.NoRoom));
        Sim.Verbs.Register(TombVerbs.Heave, (_, _, gate, _) =>
        {
            gate.Set(StateKeys.Locked, false);
            gate.Set(StateKeys.Open, true);
            Sim.EmitNoise(Vec3d.CentreOf(gate.Cell), 14, null);
            return true;
        });
        Sim.Verbs.Register(TombVerbs.Depart, (_, agent, _, _) =>
        {
            if (!Aboard(Find("heart"))) return false;
            Finish("The camel carries the Queen's Heart home.");
            return true;
        });
    }

    private void SetTerms()
    {
        var verbs = Sim.Verbs;
        verbs.SetTerms(VerbNames.Take, new()
        {
            Label = (_, use) => $"Take the {Label(use.Target)}",
            Note = (_, use) => Of(use.Agent) is { } who ? TakeNote(who, use.Target) : "",
            Refusal = (_, use) => use.Target.Placement == EntityPlacement.Held ? Reason.HeldBySomebody.Hiding()
                : !World.Entities.ContentsAccessible(use.Target) ? Reason.Shut.Hiding()
                : Of(use.Agent) is not { } who || World.Entities.CanCarry(use.Agent, use.Target) ? Reason.None
                : use.Target.Def.Weight > who.Profile.Carries ? Reason.TooHeavy.Saying($"{use.Target.Def.Weight:0} kg: too heavy for {who.Name}")
                : Reason.HandsFull.Saying($"{use.Target.Def.Weight:0} kg more is too much: {who.Name} carries {who.Load:0} of {who.Profile.Carries:0} kg"),
        });
        verbs.SetTerms(TombVerbs.Swap, new()
        {
            Label = (_, use) => Prize(use.Target) is { } prize && Counterweight(use.Agent, use.Target, prize) is { } weight
                ? $"Put the {Label(weight)} there and take the {Label(prize)}" : Prize(use.Target) is { } p ? $"Swap the {Label(p)} for something" : "Swap",
            Note = (_, _) => "the scale feels nothing",
            Refusal = (_, use) => Prize(use.Target) is not { } prize || Missing(use.Target, prize) <= 0 ? NothingFits.Hiding()
                : Counterweight(use.Agent, use.Target, prize) != null ? Reason.None
                : NothingFits.Saying($"the scale wants {Missing(use.Target, prize):0} kg in its place: bring a bag of sand"),
        });
        verbs.SetTerms(VerbNames.Put, new()
        {
            Label = (_, use) => use.With == null ? "Put something there" : $"Put the {Label(use.With)} there",
            Note = (_, use) => use.With == null ? "" : $"{World.Entities.WeightOf(use.With):0} kg",
            Refusal = (_, use) => use.With == null ? Reason.MissingItem.Hiding() : Reason.None,
        });
        verbs.SetTerms(TombVerbs.Weigh, new()
        {
            Label = (_, use) => use.With == null ? "Weigh it down" : $"Set the {Label(use.With)} on the plate",
            Note = (_, use) => use.With == null ? "" : $"{World.Entities.WeightOf(use.With):0} kg, the plate goes down at {LimitOf(use.Target):0}",
            Refusal = (_, use) => use.With == null ? Reason.MissingItem.Hiding() : Reason.None,
        });
        verbs.SetTerms(TombVerbs.Heave, new()
        {
            Label = (_, _) => "Lift the gate",
            Note = (_, _) => "takes ten seconds",
            Refusal = (_, use) => use.Target.IsOpen ? Reason.AlreadyDone.Hiding()
                : Of(use.Agent)?.Profile.Shoulders == true ? Reason.None : NotStrong.Saying("shut: Bo can lift it, or the lever in the hall"),
        });
        verbs.SetTerms(VerbNames.Toggle, new() { Label = (_, _) => "Pull the lever", Refusal = (_, use) => use.Target.IsOn ? Reason.AlreadyDone.Hiding() : Reason.None });
        verbs.SetTerms(VerbNames.Open, new()
        {
            Label = (_, use) => $"Open the {Label(use.Target)}",
            Refusal = (_, use) => use.Target.IsOpen ? Reason.AlreadyDone.Hiding() : Reason.None,
        });
        verbs.SetTerms(VerbNames.Disarm, new()
        {
            Label = (_, _) => "Wedge the slab",
            Note = (_, _) => "then it carries anybody",
            Refusal = (_, use) => !Sim.Traps.TrapsAt(use.Target).Any(t => t.Dangerous && Sim.Traps.Knows(use.Agent, t)) ? Reason.NothingToDo.Hiding()
                : Of(use.Agent)?.Profile.Fingers == true ? Reason.None : NotStrong.Saying("Nessa has the fingers for that"),
        });
        verbs.SetTerms(TombVerbs.Depart, new()
        {
            Label = (_, _) => "Ride home",
            Note = (_, _) => "that is the end of the day",
            // Nobody is left behind by a click: whoever is still up in there can still come out.
            Refusal = (_, _) => !Aboard(Find("heart")) ? NoHeart.Saying("not without the Queen's Heart")
                : Up.FirstOrDefault(IsInside) is { } late ? NotAlone.Saying($"not without {late.Name}, who is still in the tomb") : Reason.None,
        });
    }

    private string TakeNote(Explorer who, Entity e)
    {
        string note = $"{World.Entities.WeightOf(e):0} kg";
        return World.Entities.ContainerOf(e) is { Def.Senses: not null } scale && WouldFeel(scale, e) ? note + ", AND THE SCALE WILL FEEL IT" : note;
    }

    // ---- scales ----

    /// <summary>From how many kg on a plate goes down, and under how many a scale comes up.</summary>
    public static double LimitOf(Entity e) => e.Get(TrapSim.SensesKey) is { Kind: EntityValueKind.Number } own ? own.AsNumber : e.Def.Senses?.Weight ?? 0;

    /// <summary>What lies on it that one would want to have.</summary>
    private Entity? Prize(Entity scale) => World.Entities.ContentsOf(scale).Where(IsLoot).MaxBy(e => e.Get(TombKeys.Worth).AsNumber);

    /// <summary>Would a scale that is down come up if this were taken off it?</summary>
    public bool WouldFeel(Entity scale, Entity item) =>
        World.Entities.ContentWeight(scale) >= LimitOf(scale) && Missing(scale, item) > 0;

    /// <summary>How many kg have to lie there in the place of something for the scale to stay down.</summary>
    public double Missing(Entity scale, Entity item) => Math.Max(0, LimitOf(scale) - (World.Entities.ContentWeight(scale) - World.Entities.WeightOf(item)));

    /// <summary>
    /// What somebody carries that could take the place of a thing on a scale: heavy enough, of the least worth, and such
    /// that they can carry the thing once they are rid of it. Null if nothing, or if the scale would not feel it anyway.
    /// </summary>
    private Entity? Counterweight(Agent agent, Entity scale, Entity prize)
    {
        double missing = Missing(scale, prize), free = agent.CarryCapacity - World.Entities.CarriedWeight(agent) - World.Entities.WeightOf(prize);
        if (missing <= 0) return null;
        return World.Entities.HeldBy(agent)
            .Where(e => World.Entities.WeightOf(e) >= missing && free + World.Entities.WeightOf(e) >= 0 && World.Entities.Fits(scale, e))
            .OrderBy(e => e.Get(TombKeys.Worth).AsNumber).ThenBy(World.Entities.WeightOf).ThenBy(e => e.Id).FirstOrDefault();
    }

    // ---- orders ----

    /// <summary>
    /// Everything one of the two could do to a thing now, what a click does first. What would be possible for the other, or with
    /// something in hand, is listed with the reason why not.
    /// </summary>
    public List<VerbAction> ActionsFor(Explorer who, Entity e)
    {
        var list = new List<VerbAction>();
        if (!e.Alive || who.Down || Over) return list;
        void Add(VerbAction a)
        {
            if (!a.Refusal.Hidden) list.Add(a);
        }
        bool scale = e.Def.Verb(TombVerbs.Swap) != null;
        if (scale) Add(Sim.ActionOn(who.Agent, e, TombVerbs.Swap));
        if (e.Def.IsContainer && e.Def.Name != TombDefs.Camel && (!e.Def.Openable || e.IsOpen))
            foreach (var item in World.Entities.ContentsOf(e)) Add(Sim.ActionOn(who.Agent, item, VerbNames.Take));
        foreach (var a in Sim.ActionsOn(who.Agent, e))
            if (a.Verb != TombVerbs.Swap) Add(a);
        foreach (string verb in new[] { VerbNames.Put, TombVerbs.Weigh })
            if (e.Def.Verb(verb) != null)
                foreach (var item in Carried(who).DistinctBy(i => i.Def.Name)) Add(Sim.ActionOn(who.Agent, e, verb, item));
        // What can be done comes before what cannot, and a swap that is not possible is no reason to wake the tomb by a click.
        var sorted = list.OrderBy(a => a.Possible ? Wakes(a) ? 1 : 0 : Refused(a)).ToList();
        return sorted;

        bool Wakes(VerbAction a) => a.Verb == VerbNames.Take && World.Entities.ContainerOf(a.Target) is { Def.Senses: not null } on && WouldFeel(on, a.Target);
        static int Refused(VerbAction a) => a.Verb == TombVerbs.Swap ? 0 : 2;
    }

    /// <summary>Walks there and does it. False if that is not possible (now).</summary>
    public bool Order(Explorer who, VerbAction action)
    {
        if (who.Down || Over || !action.Possible) return false;
        who.Then = null;
        var agent = who.Agent;
        // Nobody sets a block down on the plate they stand on themselves.
        if (action.Verb == TombVerbs.Weigh && agent.Cell == action.Target.Cell && action.With?.Def.BlocksMovement == true)
        {
            var beside = Sim.InteractionSpots(action.Target).FirstOrDefault(c => c != agent.Cell && Nav.IsStandable(World, c) && Sim.OccupantOf(c) == null, agent.Cell);
            if (beside == agent.Cell || !Sim.OrderMove(agent, beside)) return false;
            who.Then = () => Sim.OrderInteract(agent, action.Target, action.Verb, action.With);
            return true;
        }
        return Sim.OrderInteract(agent, action.Target, action.Verb, action.With);
    }

    public bool Go(Explorer who, Int3 cell)
    {
        if (who.Down || Over) return false;
        who.Then = null;
        return Sim.OrderMove(who.Agent, cell);
    }

    /// <summary>Sends all who are up to one place, side by side. How many of them found a way.</summary>
    public int GoTogether(Int3 cell)
    {
        if (Over) return 0;
        foreach (var who in Up) who.Then = null;
        return Sim.OrderGroupMove(Up.Select(w => w.Agent).ToList(), cell);
    }

    public bool Drop(Explorer who, Entity item) => !who.Down && !Over && Sim.Drop(who.Agent, item);

    /// <summary>Hands something to the other, who has to stand beside.</summary>
    public bool Give(Explorer from, Explorer to, Entity item) => !from.Down && !to.Down && !Over && Sim.Give(from.Agent, to.Agent, item);

    public static bool Beside(Explorer a, Explorer b) =>
        Math.Abs(a.Agent.Cell.X - b.Agent.Cell.X) + Math.Abs(a.Agent.Cell.Z - b.Agent.Cell.Z) <= 1 && Math.Abs(a.Agent.Cell.Y - b.Agent.Cell.Y) <= 1;
}
