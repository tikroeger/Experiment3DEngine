using Sim;
using Sim.Rules;

namespace NoticeToQuit;

/// <summary>Something somebody could do to a thing, for a menu, a hint or a bot.</summary>
/// <param name="WhyNot">Null if it can be done; otherwise what is in the way, for the player.</param>
public sealed record HauntAction(string Label, Entity Target, string Verb, WorkCost Cost, string? WhyNot = null, string Note = "")
{
    public bool Possible => WhyNot == null;
}

// What the verbs do, who may do them, and what they are called.
public sealed partial class HauntGame
{
    private static readonly Reason NotNow = new("not now"), Afraid = new("afraid"), Unknown = new("unknown"), Missing = new("missing");
    /// <summary>What takes a calm person ten seconds takes a shaken one sixteen.</summary>
    public const double ShakenSlower = 1.6;

    private void RegisterVerbs()
    {
        var verbs = Sim.Verbs;
        verbs.Register(HauntVerbs.Hold, (_, agent, e, _) => TakeInHand(agent, e));
        verbs.Register(HauntVerbs.PutDown, (_, agent, e, _) => PutDown(agent, e));
        verbs.Register(HauntVerbs.Pack, (_, agent, e, _) =>
        {
            bool first = e.Def.Name == HauntDefs.Dresser || OnTable(e) == Table.China;
            if (e.Def.Name == HauntDefs.Dresser) e.Set(HauntKeys.Empty, true);
            else e.Set(HauntKeys.OnTable, Table.Bare);
            if (!first) return true; // what was laid there out of nothing leaves nothing to carry
            var crate = World.Entities.Create(HauntDefs.Crate);
            crate.Set(HauntKeys.Label, "crate of china");
            TakeInHand(agent, crate);
            Story.Raise(e.Def.Name == HauntDefs.Dresser ? "packed_dresser" : "packed_table", agent);
            return true;
        });
        verbs.Register(HauntVerbs.Stack, (_, agent, pile, _) =>
        {
            if (InHand(agent) is not { } crate || crate.Def.Name != HauntDefs.Crate) return false;
            World.Entities.Remove(crate);
            pile.Set(HauntKeys.Crates, pile.Get(HauntKeys.Crates).AsNumber + 1);
            Story.Raise("stacked", agent);
            return true;
        });
        verbs.Register(HauntVerbs.Relight, (_, _, lamp, _) =>
        {
            Light(lamp);
            return true;
        });
        verbs.Register(HauntVerbs.LookThrough, (_, agent, stand, _) =>
        {
            if (stand.Get(HauntKeys.Coats).AsNumber >= 4) Story.Raise("coat", agent);
            else Say(agent, "Your coat, my coat, his coat. That is all of us."
                + (!Story.State.Flag("book_read") ? "" : OnlookerAt(stand, agent) is { } other ? $" And it will stay that way while {other.Name} and I stare at it." : " And it will stay that way while I stare at it."));
            return true;
        });
        verbs.Register(HauntVerbs.Play, (_, agent, piano, _) =>
        {
            piano.Set("played", true);
            Sim.EmitNoise(Vec3d.CentreOf(piano.Cell), 5, agent);
            Say(agent, Story.State.Flag("book_read")
                ? "That is as far as this page goes. " + (OnlookerAt(piano, agent) is { } other ? $"He will not turn it while {other.Name} looks. Everybody out of here." : "I will go out now, and not look round.") : "Out of tune. The page is worn where she turned it. Or where somebody did.");
            return true;
        });
        verbs.Register(HauntVerbs.Read, (_, agent, e, _) =>
        {
            Story.Raise(e.Def.Name == HauntDefs.Piano ? "page" : "card", agent);
            return true;
        });
        verbs.Register(HauntVerbs.Settle, (_, agent, _, _) =>
        {
            if (World.Entities.HeldBy(agent).FirstOrDefault(e => e.Def.Name == HauntDefs.RoomKey) is not { } key) return false;
            World.Entities.Remove(key);
            Story.Raise("settled", agent);
            return true;
        });
        verbs.Register(HauntVerbs.Burn, (_, _, _, _) => false);
        verbs.Register(HauntVerbs.Leave, (_, _, _, _) => false);
    }

    private static void Light(Entity lamp)
    {
        lamp.Set(StateKeys.Play, "");
        if (!lamp.IsOn) lamp.Set(StateKeys.On, true);
    }

    private static string OnTable(Entity table) => table.Get(HauntKeys.OnTable).AsText;

    private bool TakeInHand(Agent agent, Entity e)
    {
        if (InHand(agent) is { } before && before != e && !PutDown(agent, before)) return false;
        // What is in the hand comes first, so that a view shows that and not what is in the pocket.
        var pockets = World.Entities.HeldBy(agent).ToArray();
        if (!World.Entities.GiveTo(agent, e)) return false;
        foreach (var small in pockets)
        {
            World.Entities.Unplace(small);
            World.Entities.GiveTo(agent, small);
        }
        return true;
    }

    /// <summary>Puts something at one's feet, or beside them.</summary>
    private bool PutDown(Agent agent, Entity e)
    {
        if (e.Def.Name == HauntDefs.OilLamp) e.Set(StateKeys.Play, "");
        var at = agent.Cell;
        foreach (var d in new[] { default, new Int3(1, 0, 0), new Int3(-1, 0, 0), new Int3(0, 0, 1), new Int3(0, 0, -1) })
        {
            var cell = at + d;
            if (d != default && (!Nav.IsStandable(World, cell) || World.Entities.BlocksCellMovement(cell) || !Perception.HasLineOfSight(World, Vec3d.CentreOf(at), Vec3d.CentreOf(cell)))) continue;
            if (World.Entities.At(cell).Count == 0 && World.Entities.PlaceInCells(e, cell)) return true;
        }
        return World.Entities.PlaceInCells(e, at);
    }

    private void SetTerms()
    {
        var verbs = Sim.Verbs;
        WorkCost Slower(Agent who, WorkCost cost) => IsVisitor(who) && Nerves.IsIn(who, Shaken) ? new(cost.Seconds * ShakenSlower, cost.ActionPoints + 1) : cost;
        void Terms(string verb, Func<VerbUse, string> label, Func<VerbUse, Reason> refusal, Func<VerbUse, string>? note = null) => verbs.SetTerms(verb, new()
        {
            Label = (_, use) => label(use),
            Note = (_, use) => note?.Invoke(use) ?? "",
            // Whoever runs for the fire does nothing else; that is for the player to know, and for doors not to ask.
            Refusal = (_, use) => verb is not (VerbNames.Open or VerbNames.Close) && IsVisitor(use.Agent) && IsPanicked(use.Agent) ? Afraid.Saying($"{use.Agent.Name} is too frightened") : refusal(use),
            Cost = (_, use, cost) => Slower(use.Agent, cost),
        });
        static Reason If(bool possible, Reason why) => possible ? Reason.None : why;
        string PutsDown(VerbUse use) => InHand(use.Agent) is { } e && e != use.Target ? $"puts the {Label(e)} down" : "";

        Terms(VerbNames.Open, use => $"Open the {Label(use.Target)}", use => If(!use.Target.IsOpen, Reason.AlreadyDone.Hiding()));
        Terms(VerbNames.Close, use => $"Close the {Label(use.Target)}", use => If(use.Target.IsOpen, Reason.AlreadyDone.Hiding()));
        Terms(VerbNames.Take, use => $"Take the {Label(use.Target)}", use => If(use.Target.Placement != EntityPlacement.Held, Reason.HeldBySomebody.Hiding()));
        Terms(HauntVerbs.Hold, use => $"Take the {Label(use.Target)}", use => If(use.Target.Placement != EntityPlacement.Held, Reason.HeldBySomebody.Hiding()), PutsDown);
        Terms(HauntVerbs.PutDown, use => $"Put the {Label(use.Target)} down", use => If(use.Target.Placement == EntityPlacement.Held && use.Target.HolderId == use.Agent.Id, Missing.Hiding()));
        Terms(HauntVerbs.Pack, use => use.Target.Def.Name == HauntDefs.Dresser ? "Pack what is in the dresser" : OnTable(use.Target) == Table.Laid ? "Clear the table again" : "Pack the china from the table",
            use => use.Target.Def.Name == HauntDefs.Dresser
                ? use.Target.Get(HauntKeys.Empty).AsBool ? NotNow.Hiding() : If(OnTable(Find(HauntDefs.KitchenTable)!) != Table.China, NotNow.Saying("first the china on the table"))
                : If(OnTable(use.Target) != Table.Bare, NotNow.Hiding()), PutsDown);
        Terms(HauntVerbs.Stack, _ => "Put the crate with the others", use => InHand(use.Agent)?.Def.Name == HauntDefs.Crate ? Reason.None : Missing.Saying("this is where everything for the van goes"));
        Terms(HauntVerbs.Relight, _ => "Light the lamp again", use => If(!use.Target.IsOn, NotNow.Hiding()));
        Terms(HauntVerbs.LookThrough, _ => "Look through the coats", _ => If(!Story.State.Flag("coat_found"), NotNow.Hiding()));
        Terms(HauntVerbs.Play, _ => "Play what is on the piano", use => If(!use.Target.Get(HauntKeys.Turned).AsBool, NotNow.Hiding()));
        Terms(HauntVerbs.Read, use => use.Target.Def.Name == HauntDefs.Piano ? "Read the last page" : "Read the card at the fourth place",
            use => use.Target.Def.Name == HauntDefs.Piano
                ? If(use.Target.Get(HauntKeys.Turned).AsBool && !Story.State.Flag("page_read"), NotNow.Hiding())
                : OnTable(use.Target) != Table.Laid || Story.State.Flag("card_read") ? NotNow.Hiding()
                : If(Has(use.Agent, HauntDefs.HandMirror), Missing.Saying(Visitors.FirstOrDefault(v => Has(v, HauntDefs.HandMirror)) is { } holder ? $"a card stands at the fourth place. It is blank. {holder.Name} has the mirror" : "a card stands at the fourth place. It is blank")));
        Terms(HauntVerbs.Settle, _ => "Call him by his name and give back the key",
            use => PartsOfName < 3 ? Unknown.Saying($"his whole name is needed: {HisName}")
                : Has(use.Agent, HauntDefs.RoomKey) ? Reason.None : Missing.Saying(Visitors.FirstOrDefault(v => Has(v, HauntDefs.RoomKey)) is { } who ? $"{who.Name} has his key" : "his key is needed"));
        Terms(HauntVerbs.Burn, _ => "", _ => NotNow.Hiding());
        Terms(HauntVerbs.Leave, _ => "", _ => NotNow.Hiding());
    }

    /// <summary>Everything somebody could do to a thing now, what a click does first.</summary>
    public List<HauntAction> ActionsFor(Agent who, Entity e)
    {
        var list = new List<HauntAction>();
        if (!e.Alive || !IsVisitor(who)) return list;
        if (e.Def.IsContainer)
            foreach (var item in World.Entities.ContentsOf(e)) Add(Sim.ActionOn(who, item, HauntDefs.NeedsHand(item) ? HauntVerbs.Hold : VerbNames.Take));
        foreach (var action in Sim.ActionsOn(who, e)) Add(action);
        return list;

        void Add(VerbAction a)
        {
            if (!a.Refusal.Hidden) list.Add(new(a.Label, a.Target, a.Verb, a.Cost, a.Possible ? null : a.Refusal.Text ?? a.Refusal.ToString(), a.Note));
        }
    }

    /// <summary>Walks there and does it. False if that is not possible (now).</summary>
    public bool Order(Agent who, HauntAction action) => action.Possible && !IsPanicked(who) && Sim.OrderInteract(who, action.Target, action.Verb);

    /// <summary>Puts down what somebody has in the hand.</summary>
    public bool OrderPutDown(Agent who) => InHand(who) is { } e && !IsPanicked(who) && Sim.OrderInteract(who, e, HauntVerbs.PutDown);
}
