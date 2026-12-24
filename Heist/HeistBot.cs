using Sim;

namespace Heist;

/// <summary>
/// An automatic player: every party member follows a list of steps of its own — go there,
/// wait for that, do this to that — in real time and, a turn at a time, in turn-based
/// mode. Used to test that the level can be won and to show the game without input.
///
/// The bot is the player, not part of the game: its place in the plans is not in a save.
/// It plays through the same orders a UI would give, and like a player looking down on the
/// museum it knows where the guards are.
/// </summary>
public sealed class HeistBot
{
    private enum Outcome
    {
        /// <summary>The step is behind us; on to the next.</summary>
        Done,
        /// <summary>An order was given, or nothing can be done but wait.</summary>
        Pending,
    }

    private delegate Outcome Step(HeistGame game, Character who);

    private readonly List<Step>[] _plans;
    private readonly int[] _at;
    private readonly long[] _notBefore;

    private HeistBot(params List<Step>[] plans)
    {
        _plans = plans;
        _at = new int[plans.Length];
        _notBefore = new long[plans.Length];
    }

    /// <summary>How far each party member has got in its plan.</summary>
    public IReadOnlyList<int> Progress => _at;

    /// <summary>Gives orders to whoever has nothing to do. Call once per tick before <see cref="HeistGame.Step"/>.</summary>
    public void Act(HeistGame game)
    {
        if (game.Over) return;
        var sim = game.Sim;
        foreach (var who in game.Party)
        {
            if (who.Captured) continue;
            var agent = who.Agent;
            bool turns = sim.Mode == TimeMode.TurnBased;
            if (turns && sim.ActiveAgent != agent) continue;
            if (Busy(agent)) continue;
            // An order that was refused will be refused again a tick later: look four times a second.
            if (!turns && sim.Tick < _notBefore[who.Index]) continue;

            var plan = _plans[who.Index];
            while (_at[who.Index] < plan.Count && plan[_at[who.Index]](game, who) == Outcome.Done) _at[who.Index]++;

            if (Busy(agent)) continue;
            _notBefore[who.Index] = sim.Tick + 15;
            // Nothing more this character can do with its turn.
            if (sim.Mode == TimeMode.TurnBased && sim.ActiveAgent == agent) sim.EndTurn();
        }
    }

    private static bool Busy(Agent agent) => agent.Moving || agent.InteractTarget != null;

    // ---- steps ----

    private static Step Go(Int3 cell) => (game, who) =>
    {
        var agent = who.Agent;
        if (agent.Cell == cell) return Outcome.Done;
        game.Sim.OrderMove(agent, cell);
        return Outcome.Pending;
    };

    private static Step Wait(Func<HeistGame, bool> until) => (game, _) => until(game) ? Outcome.Done : Outcome.Pending;

    private static Step Sneak(bool on) => (game, who) =>
    {
        game.SetSneaking(who, on);
        return Outcome.Done;
    };

    /// <summary>
    /// Does something to a tagged entity until <paramref name="done"/> holds. If the entity
    /// cannot be reached with the action points left, walks towards <paramref name="from"/>,
    /// a cell it can be worked from.
    /// </summary>
    private static Step Do(string tag, string verb, Int3 from, Func<HeistGame, Character, Entity, bool> done) => (game, who) =>
    {
        var target = game.Find(tag);
        if (done(game, who, target)) return Outcome.Done;
        if (!game.Sim.OrderInteract(who.Agent, target, verb)) game.Sim.OrderMove(who.Agent, from);
        return Outcome.Pending;
    };

    private static Step Take(string tag, Int3 from) =>
        Do(tag, VerbNames.Take, from, (game, who, e) => game.Sim.Entities.CarrierOf(e) == who.Agent.Id);

    private static Step Coin(Int3 target)
    {
        int had = -1;
        return (game, who) =>
        {
            int has = game.Sim.Entities.HeldBy(who.Agent).Count(e => e.Def.Name == HeistLevel.CoinDef);
            if (had < 0) had = has;
            if (has < had || has == 0) return Outcome.Done;
            game.ThrowCoin(who, target);
            return Outcome.Pending;
        };
    }

    // ---- what the bots look at ----

    private static Agent Rounds(HeistGame game) => game.Sim.Agents[HeistGame.Roster.Length];

    /// <summary>The guard on his rounds is inside the east gallery, away from the hall and the guard room.</summary>
    private static bool RoundsInGallery(HeistGame game)
    {
        var c = Rounds(game).Cell;
        return c.X > HeistLevel.HallX1 && c.Z >= HeistLevel.CrossZ;
    }

    private static bool Unlocked(HeistGame game, string tag) => !game.Find(tag).IsLocked;
    private static bool Taken(HeistGame game) => game.Carrier != null;

    private static readonly Int3 AtHallSwitch = new(17, 1, 7), AtDesk = new(29, 1, 9), AtVaultSwitch = new(17, 4, 23);
    private static readonly Int3 InVault = new(16, 4, 22), AtCase = new(10, 4, 19), CaseSide = new(11, 4, 18), VaultCorner = new(14, 4, 17);

    /// <summary>
    /// The careful way. Wait outside until the guard on his rounds has gone into the far
    /// gallery; put out the hall lights; fetch the key from the guard room while he is away;
    /// put out the strongroom light before its door is opened; unlock the case, take the
    /// artefact, and leave while he is in the gallery again, kept there by a thrown coin.
    /// </summary>
    public static HeistBot Stealth()
    {
        var sneak = new List<Step>
        {
            Go(new(19, 1, 5)),
            Wait(RoundsInGallery),
            Do(HeistLevel.HallSwitch, HeistVerbs.Switch, AtHallSwitch, (g, _, _) => !g.CircuitOn(HeistLevel.HallCircuit)),
            Go(HeistLevel.StairTop),
            Sneak(true),
            Do(HeistLevel.VaultSwitch, HeistVerbs.Switch, AtVaultSwitch, (g, _, _) => !g.CircuitOn(HeistLevel.VaultCircuit)),
            Wait(g => Unlocked(g, HeistLevel.VaultDoor)),
            Go(VaultCorner),
            Wait(Taken),
            Wait(g => !RoundsInGallery(g)),
            Wait(RoundsInGallery),
            Sneak(false),
            Go(new(21, 1, 18)),
            Coin(new(31, 1, 21)),
            Go(HeistLevel.Exit[0]),
        };
        var lookout = new List<Step>
        {
            Go(new(20, 1, 4)),
            Wait(g => !g.CircuitOn(HeistLevel.HallCircuit)),
            Take(HeistLevel.VaultKey, AtDesk),
            Go(HeistLevel.StairTop),
            Sneak(true),
            Wait(g => !g.CircuitOn(HeistLevel.VaultCircuit)),
            Go(InVault),
            Do(HeistLevel.Case, VerbNames.Unlock, AtCase, (g, _, e) => !e.IsLocked),
            Do(HeistLevel.Case, VerbNames.Open, AtCase, (g, _, e) => e.IsOpen),
            Wait(Taken),
            Wait(g => !RoundsInGallery(g)),
            Wait(RoundsInGallery),
            Sneak(false),
            Go(HeistLevel.Exit[1]),
        };
        var porter = new List<Step>
        {
            Go(new(18, 1, 4)),
            Wait(g => !g.CircuitOn(HeistLevel.HallCircuit)),
            Go(HeistLevel.StairTop),
            Sneak(true),
            Wait(g => Unlocked(g, HeistLevel.VaultDoor)),
            Go(CaseSide),
            Wait(g => g.Find(HeistLevel.Case).IsOpen),
            Take(HeistLevel.Artefact, CaseSide),
            Wait(g => !RoundsInGallery(g)),
            Wait(RoundsInGallery),
            Sneak(false),
            Go(HeistLevel.Exit[2]),
        };
        return new HeistBot(sneak, lookout, porter);
    }

    /// <summary>
    /// The careless way: everybody walks straight in under the lights and up the stairs, the
    /// locks are picked, and then it is a run for the van with whoever is still free.
    /// </summary>
    public static HeistBot Clumsy()
    {
        var sneak = new List<Step>
        {
            Go(HeistLevel.StairTop),
            Do(HeistLevel.VaultDoor, HeistVerbs.Pick, HeistLevel.StairTop, (g, _, e) => !e.IsLocked),
            Do(HeistLevel.Case, HeistVerbs.Pick, AtCase, (g, _, e) => !e.IsLocked),
            Do(HeistLevel.Case, VerbNames.Open, AtCase, (g, _, e) => e.IsOpen),
            Wait(Taken),
            Go(HeistLevel.Exit[0]),
        };
        var lookout = new List<Step>
        {
            Go(new(18, 4, 21)),
            Wait(g => Unlocked(g, HeistLevel.VaultDoor)),
            Go(VaultCorner),
            Wait(Taken),
            Go(HeistLevel.Exit[1]),
        };
        var porter = new List<Step>
        {
            Go(new(18, 4, 22)),
            Wait(g => Unlocked(g, HeistLevel.VaultDoor)),
            Go(CaseSide),
            Wait(g => g.Find(HeistLevel.Case).IsOpen),
            Take(HeistLevel.Artefact, CaseSide),
            Go(HeistLevel.Exit[2]),
        };
        return new HeistBot(sneak, lookout, porter);
    }
}
