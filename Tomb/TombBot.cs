using Sim;

namespace Tomb;

/// <summary>
/// An automatic player: both follow a list of steps (go there, wait for that, do this to that) through the same orders the
/// mouse gives. Used to test that the day can be won, lost and saved at any moment, and to show the game without input.
/// </summary>
public sealed class TombBot
{
    /// <summary>True when the step is behind us; otherwise an order was given or there is something to wait for.</summary>
    public delegate bool Step(TombGame game, Explorer who);

    private readonly List<Step>[] _plans;
    private readonly int[] _at;
    private readonly long[] _notBefore;

    public TombBot(params List<Step>[] plans) => (_plans, _at, _notBefore) = (plans, new int[plans.Length], new long[plans.Length]);

    public IReadOnlyList<int> Progress => _at;

    /// <summary>Another bot at the same place in the same plan, to go on from a save.</summary>
    public TombBot Copy()
    {
        var copy = new TombBot(_plans);
        _at.CopyTo(copy._at, 0);
        _notBefore.CopyTo(copy._notBefore, 0);
        return copy;
    }

    /// <summary>Gives orders to whoever has nothing to do. Call before every <see cref="TombGame.Step"/>.</summary>
    public void Act(TombGame game)
    {
        if (game.Over) return;
        foreach (var who in game.Up.ToArray())
        {
            var agent = who.Agent;
            if (who.Busy || game.Sim.Tick < _notBefore[who.Index]) continue;
            ref int at = ref _at[who.Index];
            var plan = _plans[who.Index];
            while (at < plan.Count && !game.Over && plan[at](game, who)) at++;
            if (!agent.Moving) _notBefore[who.Index] = game.Sim.Tick + 6;
        }
    }

    // ---- steps ----

    public static Step Go(int x, int z) => (game, who) =>
    {
        var at = who.Agent.Cell;
        if (at.X == x && at.Z == z) return true;
        game.Go(who, new Int3(x, 1, z));
        return false;
    };

    public static Step Wait(Func<TombGame, bool> until) => (game, _) => until(game);

    public static Step Run(bool on) => (game, who) =>
    {
        game.SetRunning(who, on);
        return true;
    };

    /// <summary>Does to a named thing what the menu calls so, until it is as wanted.</summary>
    public static Step Do(string name, string verb, Func<TombGame, Explorer, bool> done, string? with = null) => (game, who) =>
    {
        if (done(game, who)) return true;
        var thing = game.Find(name);
        if (game.ActionsFor(who, thing).FirstOrDefault(a => a.Verb == verb && a.Possible && (with == null || a.With?.Def.Name == with)) is { } action) game.Order(who, action);
        return false;
    };

    public static Step Take(string name) => (game, who) =>
    {
        var item = game.Find(name);
        if (item.Placement == EntityPlacement.Held || game.Aboard(item)) return true;
        game.Order(who, game.Sim.ActionOn(who.Agent, item, VerbNames.Take));
        return false;
    };

    /// <summary>Through the thorns one by one: each is passed right after it has gone back.</summary>
    private static IEnumerable<Step> PastThorns(bool south)
    {
        (string Name, int Z)[] thorns = [("thorns1", 24), ("thorns2", 27), ("thorns3", 30)];
        foreach (var (name, z) in south ? thorns : thorns.Reverse())
        {
            yield return Go(35, south ? z - 1 : z + 1);
            yield return (game, who) => JustBack(game, name) && game.Go(who, new Int3(35, 1, south ? z + 1 : z - 1));
        }
    }

    /// <summary>Have these thorns just gone back, so that there is time to pass?</summary>
    public static bool JustBack(TombGame game, string name) =>
        game.Sim.Traps.All.First(t => t.Name == name) is { Fired: > 0 } trap && game.Sim.Traps.Active.All(a => a.Trap != trap)
        && (game.Sim.Tick - 54 - PhaseOf(name)) % 180 is >= 0 and < 45;

    private static int PhaseOf(string name) => (name[^1] - '1') * 60;

    private static bool GateOpen(TombGame g) => g.Find("inner_gate").IsOpen;
    private static bool HeartHome(TombGame g) => g.Aboard(g.Find("heart"));
    private static Step Depart => Do("camel", TombVerbs.Depart, (g, _) => g.Over);

    private static List<Step> BlockOnPlate() => [Take("block"), Do("hall_plate", TombVerbs.Weigh, (g, _) => g.Find("block").Placement == EntityPlacement.Cells && g.Find("hall_plate").IsOn, "block")];

    /// <summary>As it should be: the block on the plate, a bag of sand in the place of the Heart, and home the way one came.</summary>
    public static TombBot Careful() => new(
        [
            Take("bag1"), Wait(GateOpen), Go(5, 21), Go(5, 37), Do("heart_stand", TombVerbs.Swap, (g, _) => g.Find("heart").Placement == EntityPlacement.Held || HeartHome(g)),
            Go(5, 37), Go(5, 21), Go(21, 6), Wait(HeartHome), Depart,
        ],
        [.. BlockOnPlate(), Go(23, 6)]);

    /// <summary>Everything that can be had: the mask for two bags of sand, one bar of gold, and what stands about.</summary>
    public static TombBot Everything() => new(
        [
            Take("bag1"), Wait(GateOpen), Go(5, 21), Go(5, 37), Do("heart_stand", TombVerbs.Swap, (g, _) => g.Find("heart").Placement == EntityPlacement.Held || HeartHome(g)),
            Go(5, 37), Go(5, 21), Go(21, 6), Wait(HeartHome),
            Take("jar1"), Go(21, 6), Go(5, 21), Go(5, 37), Go(12, 28), Take("sistrum"), Do("coffer", VerbNames.Open, (g, _) => g.Find("coffer").IsOpen), Take("amulet"), Take("jar2"), Take("cat"),
            Go(5, 37), Go(5, 21), Go(21, 6), Wait(g => g.Aboard(g.Find("gold1"))), Depart,
        ],
        [
            .. BlockOnPlate(), Take("bag2"), Take("bag3"),
            Do("mask_stand", VerbNames.Put, (g, _) => g.World.Entities.ContentWeight(g.Find("mask_stand")) > 25, "sandbag"),
            Do("mask_stand", VerbNames.Put, (g, _) => g.World.Entities.ContentWeight(g.Find("mask_stand")) > 40, "sandbag"),
            Take("mask"), Go(23, 6), .. PastThorns(south: true), Take("gold1"), Go(35, 33), .. PastThorns(south: false), Go(23, 6),
        ]);

    /// <summary>Grabs the Heart as it is, and runs.</summary>
    public static TombBot Greedy() => new(
        [
            Wait(GateOpen), Go(5, 21), Go(5, 37), Take("heart"), Run(true), .. PastThorns(south: false).Prepend(Go(35, 33)), Go(21, 6), Wait(HeartHome), Depart,
        ],
        [.. BlockOnPlate(), Go(23, 6)]);

    /// <summary>How not to do it: takes the Heart as it is and strolls home the way of the boulder.</summary>
    public static TombBot Careless() => new(
        [Wait(GateOpen), Run(true), Go(5, 21), Go(5, 37), Take("heart"), Go(18, 37), Wait(_ => false)],
        [.. BlockOnPlate(), Go(5, 30), Wait(_ => false)]);
}
