using Sim;
using Sim.Scenarios;

namespace NoticeToQuit;

/// <summary>
/// Plays a night with the orders a player has. It goes by what the three can know, and keeps nothing but
/// where each of them was last sent, so it can take over a night in the middle.
/// </summary>
public sealed class HauntBot
{
    private readonly Int3[] _sent = new Int3[3];

    /// <summary>One tick: gives an order to whoever has nothing to do, or ends their turn.</summary>
    public void Act(HauntGame game)
    {
        if (game.Over) return;
        var sim = game.Sim;
        if (sim.Mode == TimeMode.RealTime)
        {
            // A person needs a moment as well.
            if (sim.Time % 20 != 0) return;
            for (int i = 0; i < 3; i++) Think(game, game.Visitors[i], i);
        }
        else if (!sim.ActionInProgress && sim.ActiveAgent is { } who && game.IsVisitor(who))
        {
            var (points, cell) = (who.ActionPoints, who.Cell);
            Think(game, who, game.Visitors.ToList().IndexOf(who));
            if (sim.ActiveAgent == who && !sim.ActionInProgress && who.ActionPoints == points && who.Cell == cell) sim.EndTurn();
        }
    }

    private void Think(HauntGame game, Agent who, int index)
    {
        if (who.Moving || who.InteractTarget != null || game.IsPanicked(who)) return;
        // Warm up before it gets too much.
        if (game.Fear(who) > 60 || game.Fear(who) > 25 && game.World.Zones.Contains("fireside", who.Cell))
        {
            Go(game, who, index, new(22 + index, 1, 7));
            return;
        }
        if (Clear(game, who, index)) return;
        if (game.Story.State.Flag("seen_table")) Search(game, who, index);
    }

    /// <summary>The first job: the kitchen. One packs, the others go along.</summary>
    private bool Clear(HauntGame game, Agent who, int index)
    {
        if (game.InHand(who)?.Def.Name == HauntDefs.Crate) return Do(game, who, HauntDefs.Pile, HauntVerbs.Stack);
        bool cleared = game.Story.State.Flag("table_cleared"), empty = game.Find(HauntDefs.Dresser)!.Get(HauntKeys.Empty).AsBool;
        if (empty) return false;
        if (index == 0 && !cleared) return Do(game, who, HauntDefs.KitchenTable, HauntVerbs.Pack);
        if (index == 0 && game.Find(HauntDefs.Pile)!.Get(HauntKeys.Crates).AsNumber == 1) return Do(game, who, HauntDefs.Dresser, HauntVerbs.Pack);
        if (index != 0) Go(game, who, index, !cleared ? new(8, 1, 5 + index) : new(12 + index, 1, 8));
        return true;
    }

    private void Search(HauntGame game, Agent who, int index)
    {
        var story = game.Story;
        bool Knows(string flag) => story.State.Flag(flag);
        if (!Knows("book_read"))
        {
            if (index == 0) Do(game, who, HauntDefs.RentBook, VerbNames.Take);
            else Go(game, who, index, new(20 + index, 1, 11));
            return;
        }
        // Whoever has the key ends it; the others keep to the fire once their part is done.
        if (game.Has(who, HauntDefs.RoomKey) && game.PartsOfName == 3) { Settle(game, who, index); return; }
        var coats = game.Find(HauntDefs.CoatStand)!;
        var piano = game.Find(HauntDefs.Piano)!;
        switch (index)
        {
            case 0 when !Knows("coat_found"):
                if (coats.Get(HauntKeys.Coats).AsNumber >= 4) Do(game, who, HauntDefs.CoatStand, HauntVerbs.LookThrough);
                else Go(game, who, index, new(22, 1, 7));
                return;
            case 1 when !Knows("page_read"):
                if (piano.Get(HauntKeys.Turned).AsBool) Do(game, who, HauntDefs.Piano, HauntVerbs.Read);
                else if (!piano.Get("played").AsBool) Do(game, who, HauntDefs.Piano, HauntVerbs.Play);
                else Go(game, who, index, new(13, 1, 8)); // not looking round
                return;
            case 2:
                if (!game.Has(who, HauntDefs.HandMirror)) Do(game, who, HauntDefs.HandMirror, HauntVerbs.Hold);
                else if (!Knows("card_read")) Do(game, who, HauntDefs.KitchenTable, HauntVerbs.Read);
                else if (!Knows("key_left") && game.Lodger is { } he) Go(game, who, index, Near(game, he.Cell, who));
                else if (Knows("key_left") && game.Find(HauntDefs.RoomKey) is { Placement: not EntityPlacement.Held }) Do(game, who, HauntDefs.RoomKey, VerbNames.Take);
                else Go(game, who, index, new(24, 1, 7));
                return;
        }
        Go(game, who, index, new(22 + index, 1, 7));
    }

    /// <summary>To the fourth door, if it is there; else a look into the passage and away again.</summary>
    private void Settle(HauntGame game, Agent who, int index)
    {
        if (game.Sim.Rooms.Current("passage") == "let" && Do(game, who, HauntDefs.LodgerTable, HauntVerbs.Settle)) return;
        Int3 there = new(17, 1, 10), away = new(8, 1, 6);
        if (_sent[index] == there && who.Cell == there) _sent[index] = away;
        else if (_sent[index] == away && who.Cell == away) _sent[index] = there;
        else if (_sent[index] != there && _sent[index] != away) _sent[index] = away;
        game.Sim.OrderMove(who, _sent[index]);
    }

    private static Int3 Near(HauntGame game, Int3 at, Agent who)
    {
        // Three steps off, on the side one is on: near enough to see, far enough to have him in front.
        Int3 best = who.Cell;
        double least = double.MaxValue;
        for (int x = -4; x <= 4; x++)
        for (int z = -4; z <= 4; z++)
        {
            var cell = at + new Int3(x, 0, z);
            int off = Math.Abs(x) + Math.Abs(z);
            if (off is < 2 or > 4 || !Nav.IsStandable(game.World, cell) || game.World.Entities.BlocksCellMovement(cell) || !Perception.HasLineOfSight(game.World, Vec3d.CentreOf(cell), Vec3d.CentreOf(at))) continue;
            double far = Math.Abs(cell.X - who.X) + Math.Abs(cell.Z - who.Z);
            if (far < least) (best, least) = (cell, far);
        }
        return best;
    }

    private void Go(HauntGame game, Agent who, int index, Int3 to)
    {
        _sent[index] = to;
        if (who.Cell != to) game.Sim.OrderMove(who, to);
    }

    /// <summary>True if it was ordered, or is on the way to be.</summary>
    private static bool Do(HauntGame game, Agent who, string thing, string verb)
    {
        if (game.Find(thing) is not { } e) return false;
        var action = game.ActionsFor(who, game.World.Entities.Outermost(e)).FirstOrDefault(a => a.Verb == verb && a.Target == e);
        if (action is not { Possible: true }) return false;
        if (game.Order(who, action)) return true;
        if (game.Sim.Mode != TimeMode.TurnBased) return false;
        foreach (var spot in game.Sim.InteractionSpots(game.World.Entities.Outermost(e)))
            if (Nav.IsStandable(game.World, spot) && game.Sim.OrderMove(who, spot)) return true;
        return false;
    }
}
