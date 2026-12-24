using Sim;
using Sim.Ai;

namespace Heist;

/// <summary>
/// An automatic player: everybody of the crew follows a list of steps — go there, wait for
/// that, do this to that — through the same orders the mouse gives. Used to test that the level
/// can be won, lost and saved at any moment, and to show the game without input. Like a player
/// looking down on the museum it knows where the guards are. When a guard sees somebody it
/// drops the plan and gets out of sight, turn by turn, and goes on once they are lost.
///
/// The bot is the player and not part of the game: how far it has got is not in a save.
/// </summary>
public sealed class HeistBot
{
    /// <summary>True when the step is behind us; otherwise an order was given or there is something to wait for.</summary>
    public delegate bool Step(HeistGame game, CrewMember who);

    private readonly List<Step>[] _plans;
    private readonly int[] _at;
    private readonly long[] _notBefore;

    public HeistBot(params List<Step>[] plans)
    {
        _plans = plans;
        _at = new int[plans.Length];
        _notBefore = new long[plans.Length];
    }

    public IReadOnlyList<int> Progress => _at;
    /// <summary>Run from guards, or carry on as if they were not there?</summary>
    public bool Careful { get; init; } = true;

    /// <summary>Another bot at the same place in the same plan, to go on from a save.</summary>
    public HeistBot Copy()
    {
        var copy = new HeistBot(_plans) { Careful = Careful };
        _at.CopyTo(copy._at, 0);
        _notBefore.CopyTo(copy._notBefore, 0);
        return copy;
    }

    /// <summary>Gives orders to whoever has nothing to do. Call before every <see cref="HeistGame.Step"/>.</summary>
    public void Act(HeistGame game)
    {
        if (game.Over) return;
        var sim = game.Sim;
        if (sim.Mode == TimeMode.TurnBased)
        {
            if (sim.ActiveAgent is { } active && game.MemberOf(active) is { Caught: false } mine && !Busy(active)) TakeTurn(game, mine);
            return;
        }
        // All plans at their end, all at the van, the crown in it: off.
        if (game.Free.All(c => game.AtVan(c) && _at[c.Index] >= _plans[c.Index].Count - 1) && game.Aboard(game.Find("crown"))
            && game.Free.FirstOrDefault(c => !Busy(c.Agent)) is { } driver && game.Sim.OrderInteract(driver.Agent, game.Find("van"), HeistVerbs.DriveOff)) return;
        foreach (var who in game.Free)
        {
            if (Busy(who.Agent) || sim.Tick < _notBefore[who.Index]) continue;
            Follow(game, who);
            if (!Busy(who.Agent)) _notBefore[who.Index] = sim.Tick + 10;
        }
    }

    private void Follow(HeistGame game, CrewMember who)
    {
        var plan = _plans[who.Index];
        ref int at = ref _at[who.Index];
        while (at < plan.Count && plan[at](game, who)) at++;
    }

    private void TakeTurn(HeistGame game, CrewMember who)
    {
        var agent = who.Agent;
        int before = agent.ActionPoints;
        if (!Careful) Follow(game, who);
        else if (Threatened(game, agent) && Refuge(game, agent) is { } safe && safe != agent.Cell) game.Sim.OrderMove(agent, safe);
        if (!Busy(agent) && game.Sim.ActiveAgent == agent && agent.ActionPoints == before) game.Sim.EndTurn();
    }

    private static bool Busy(Agent agent) => agent.Moving || agent.InteractTarget != null;

    /// <summary>Is a guard near enough to matter? The others wait where they are.</summary>
    private static bool Threatened(HeistGame game, Agent agent) => game.Npcs.Brains.Any(b => b.DistanceTo(agent) < 15);

    /// <summary>The cell within reach that the guards are least likely to look at: out of their sight first, then far from them.</summary>
    private static Int3? Refuge(HeistGame game, Agent agent)
    {
        Int3? best = null;
        double most = double.MinValue;
        var guards = game.Guards.Select(g => (g.Cell, Eye: Perception.EyePosition(g))).ToArray();
        foreach (var (cell, cost) in game.Sim.ReachableCells(agent).OrderBy(c => (c.Key.Y, c.Key.Z, c.Key.X)))
        {
            var head = new Vec3d(cell.X + 0.5, cell.Y + 1.2, cell.Z + 0.5);
            double score = -0.05 * cost;
            foreach (var (at, eye) in guards)
            {
                double off = eye.DistanceTo(head);
                score += Math.Min(off, 20) * 0.6;
                bool dark = game.Sim.Lights.LightAt(head.Cell) < HeistGame.HiddenBelow;
                if (off < (dark ? 3 : 14) && Perception.HasLineOfSight(game.World, eye, head)) score -= 12;
            }
            if (score > most) (best, most) = (cell, score);
        }
        return best;
    }

    // ---- steps ----

    public static Step Go(int x, int y, int z) => (game, who) =>
    {
        var goal = new Int3(x, y, z);
        var at = who.Agent.Cell;
        // Two may be sent to one place: beside it will do.
        if (at == goal || (at.Y == y && Math.Abs(at.X - x) + Math.Abs(at.Z - z) == 1 && game.Sim.OccupantOf(goal) is { } other && other != who.Agent)) return true;
        GoTowards(game, who.Agent, goal);
        return false;
    };

    private static void GoTowards(HeistGame game, Agent agent, Int3 goal)
    {
        var sim = game.Sim;
        if (sim.OrderMove(agent, goal) || sim.Mode != TimeMode.TurnBased) return;
        // Farther than one turn: as far along the way as the points last.
        if (Nav.FindPath(game.World, agent.Cell, goal, mover: agent) is not { } path) return;
        var reach = sim.ReachableCells(agent);
        for (int i = path.Count - 1; i > 0; i--)
            if (reach.ContainsKey(path[i]) && sim.OrderMove(agent, path[i])) return;
    }

    public static Step Wait(Func<HeistGame, bool> until) => (game, _) => until(game);

    public static Step Sneak(bool on) => (game, who) =>
    {
        game.SetSneaking(who, on);
        return true;
    };

    /// <summary>Does something to a named thing, until it is as wanted.</summary>
    public static Step Do(string name, string verb, Func<HeistGame, Entity, bool> done) => (game, who) =>
    {
        var thing = game.Find(name);
        if (done(game, thing)) return true;
        if (!game.Sim.OrderInteract(who.Agent, thing, verb) && game.Sim.Mode == TimeMode.TurnBased)
            foreach (var spot in game.Sim.InteractionSpots(thing))
                if (Nav.IsStandable(game.World, spot)) { GoTowards(game, who.Agent, spot); break; }
        return false;
    };

    /// <summary>Picks the lock or breaks it, as this one does.</summary>
    public static Step BreakIn(string name) => Do(name, HeistVerbs.BreakIn, (_, e) => !e.IsLocked);
    public static Step Close(string name) => Do(name, VerbNames.Close, (_, e) => !e.IsOpen);
    public static Step Unlock(string name) => Do(name, VerbNames.Unlock, (_, e) => !e.IsLocked);
    public static Step Open(string name) => Do(name, VerbNames.Open, (_, e) => e.IsOpen);
    public static Step Take(string name) => Do(name, VerbNames.Take, (game, e) => e.Placement == EntityPlacement.Held || game.Aboard(e));
    public static Step CutPower() => Do("fuse_box", HeistVerbs.Wire, (_, e) => !e.IsOn);

    public static Step Throw(int x, int y, int z)
    {
        var target = new Int3(x, y, z);
        return (game, who) => game.CoinsOf(who).All(c => c.Placement != EntityPlacement.Held) || game.OrderThrow(who, target)
            || !game.CanThrowTo(who, target);
    }

    // ---- where the guards are ----

    private static Agent Guard(HeistGame game, int index) => game.Guards.ElementAt(index);

    private static bool GroundGuardIn(HeistGame game, params string[] rooms) => rooms.Any(r => game.World.Zones.Contains(r, Guard(game, 0).Cell));
    private static bool UpperGuardIn(HeistGame game, params string[] rooms) => rooms.Any(r => game.World.Zones.Contains(r, Guard(game, 1).Cell));

    /// <summary>Back to the van, and stays there: the last step of every plan.</summary>
    private static Step Home => (game, who) =>
    {
        if (!game.AtVan(who)) GoTowards(game, who.Agent, new Int3(8, 1, 4 + who.Index));
        return false;
    };

    /// <summary>
    /// A careful first evening: Odile opens the service door, Wren fetches the key while the guard is among
    /// the antiquities, and then the crown while the other one is among the portraits. Bram minds the van.
    /// </summary>
    public static HeistBot Quiet() => new(
        [
            Go(8, 1, 13), Wait(g => !g.Find("service_door").IsLocked), Go(19, 1, 13),
            Wait(g => GroundGuardIn(g, "antiquities")), Take("strongroom_key"),
            Wait(g => UpperGuardIn(g, "portraits", "office")), Unlock("strongroom_door"), Go(20, 4, 25), Close("strongroom_door"),
            Unlock("crown_case"), Open("crown_case"), Take("crown"),
            Wait(g => UpperGuardIn(g, "portraits", "office") && !GroundGuardIn(g, "hall")), Go(23, 1, 13), Go(12, 1, 12), Home,
        ],
        [Home],
        [BreakIn("service_door"), Go(8, 1, 12), Home]);

    /// <summary>
    /// A greedy evening: when the crown is in the van, Bram fetches the bronze and Odile the opal while the guard sits in
    /// the guard room, and Odile the idol while the other one is in the office. They shut the doors behind them: with a
    /// guard who comes to look at every open one there would be no evening long enough. Nothing is left behind.
    /// </summary>
    public static HeistBot Everything()
    {
        static bool CrownAboard(HeistGame g) => g.Aboard(g.Find("crown"));
        var there = Quiet()._plans[0].GetRange(0, 13); // as far as the crown and a quiet moment to leave
        List<Step> wren = [.. there, Go(22, 4, 24), Close("strongroom_door"), Go(20, 1, 13), Close("workshop_door"), Go(12, 1, 12), Home];
        return new(
            wren,
            [
                Wait(CrownAboard), Go(19, 1, 13), Wait(g => GroundGuardIn(g, "guardroom") && Settled(Guard(g, 0))), Take("bust"),
                Go(14, 1, 12), Home,
            ],
            [
                BreakIn("service_door"), Go(8, 1, 12), Wait(CrownAboard), Go(17, 1, 12), Wait(g => GroundGuardIn(g, "guardroom") && Settled(Guard(g, 0))),
                Go(22, 1, 14), Close("workshop_door"), BreakIn("opal_case"), Take("opal"), Go(14, 1, 12),
                Wait(g => UpperGuardIn(g, "office") && !GroundGuardIn(g, "hall", "antiquities")), BreakIn("idol_case"), Take("idol"),
                Go(12, 1, 12), Home,
            ]);
    }

    /// <summary>A newcomer: knows the way and runs when seen, but neither watches the guards nor shuts a door.</summary>
    public static HeistBot Hasty() => new(
        [
            Wait(g => !g.Find("service_door").IsLocked), Take("strongroom_key"), Unlock("strongroom_door"),
            Unlock("crown_case"), Open("crown_case"), Take("crown"), Go(12, 1, 12), Home,
        ],
        [Home],
        [BreakIn("service_door"), Go(8, 1, 12), Home]);

    /// <summary>For an evening taken over in the middle, with the crown in somebody's hands: everybody to the van, and off.</summary>
    public static HeistBot HomeAndAway() => new([Home], [Home], [Home]);

    /// <summary>How not to do it: all three through the lit hall, whatever the guards say.</summary>
    public static HeistBot Reckless() => new(
        [Wait(g => !g.Find("service_door").IsLocked), Go(24, 1, 20), Go(24, 1, 12), Go(24, 1, 20), Go(24, 1, 12), Go(24, 1, 18)],
        [BreakIn("service_door"), Go(23, 1, 18), Go(25, 1, 12), Go(23, 1, 18), Go(25, 1, 12), Go(23, 1, 16)],
        [Wait(g => !g.Find("service_door").IsLocked), Go(25, 1, 18), Go(23, 1, 12), Go(25, 1, 18), Go(23, 1, 12), Go(25, 1, 16)])
    {
        Careful = false,
    };

    private static bool Settled(Agent guard) => !guard.Moving;
}
