using Sim;
using Sim.Ai;

namespace Tide;

/// <summary>How a <see cref="TideBot"/> plays.</summary>
public enum BotStyle
{
    /// <summary>Keeps a light in every group, shuts doors, lets whoever is best at it try, and names only what is certain.</summary>
    Careful,
    /// <summary>Everybody for themselves: no thought for oil or doors, and the first guess when few answers are left.</summary>
    Hasty,
    /// <summary>Reads three clues and then tries one answer after another.</summary>
    Guesser,
    /// <summary>Looks for nothing: up to the roof, and the flare as soon as a boat can come.</summary>
    Fleer,
}

/// <summary>
/// An automatic player, giving the orders a player gives. It is there to find out whether an evening can be won and lost,
/// to test saves at any moment, and to show the game without input. It knows the plan of the house, but a clue or one of
/// the four things only once somebody has been in its room. It thinks better than a player (it holds every clue against
/// all sixty-four answers) and plans worse.
///
/// The bot is the player and not part of the game: what it remembers is not in a save.
/// </summary>
public sealed partial class TideBot(BotStyle style)
{
    /// <summary>What somebody is about. The things and people in it may be those of another game (<see cref="Copy"/>): compare their ids.</summary>
    private sealed record Job(string Name, Int3 At, Entity? Thing, string Verb, Member? Other = null, Entity? Item = null);

    private readonly HashSet<string> _seenRooms = new(), _done = new();
    private const string NothingElse = "Nothing else is hidden in the ";
    private readonly Dictionary<string, long> _putOff = new();
    private readonly Job?[] _doing = new Job?[MemberProfile.All.Count];
    private readonly long[] _idleUntil = new long[MemberProfile.All.Count];
    private long _notBefore;
    private bool _hopeless;

    public BotStyle Style => style;
    /// <summary>Seconds each of them stands about after every order: a player looks, reads and thinks, and has three to look after.</summary>
    public double Dawdles { get; init; }
    /// <summary>All three go everywhere together and one of them does the work, as somebody plays who never splits the party.</summary>
    public bool Together { get; init; }
    /// <summary>What each of them is about, for looking on.</summary>
    public string Doing(Member who) => _doing[who.Index]?.Name ?? "";

    /// <summary>Another bot that remembers the same, to go on from a save.</summary>
    public TideBot Copy()
    {
        var copy = new TideBot(style) { _notBefore = _notBefore, _hopeless = _hopeless, Dawdles = Dawdles, Together = Together };
        _idleUntil.CopyTo(copy._idleUntil, 0);
        copy._seenRooms.UnionWith(_seenRooms);
        copy._done.UnionWith(_done);
        foreach (var (name, until) in _putOff) copy._putOff[name] = until;
        _doing.CopyTo(copy._doing, 0);
        return copy;
    }

    /// <summary>Gives orders to whoever has nothing to do. Call before every <see cref="TideGame.Step"/>.</summary>
    public void Act(TideGame game)
    {
        if (game.Over) return;
        foreach (var who in game.Party)
            if (who.Alive && game.RoomAt(who.Agent.Cell) is { Length: > 0 } room) _seenRooms.Add(room);
        // The game says so when a room holds nothing more.
        if (game.LastSaid.Text is { } said && said.IndexOf(NothingElse, StringComparison.Ordinal) is >= 0 and var at) _done.Add(said[(at + NothingElse.Length)..^1]);
        if (game.Sim.Mode == TimeMode.TurnBased)
        {
            if (game.MemberOf(game.Sim.ActiveAgent) is { Able: true } mine && !Busy(mine)) TakeTurn(game, mine);
            return;
        }
        if (game.Sim.Tick < _notBefore) return;
        _notBefore = game.Sim.Tick + 10;
        if (Together && !game.FlareFired)
        {
            ActTogether(game);
            return;
        }
        foreach (var who in game.Able.ToArray())
        {
            if (Busy(who))
            {
                _idleUntil[who.Index] = game.Sim.Tick + (long)(Dawdles * 60);
                continue;
            }
            _doing[who.Index] = null;
            // Danger wakes everybody up.
            if (game.Sim.Tick < _idleUntil[who.Index] && game.IsLit(who.Agent.Cell)) continue;
            Decide(game, who);
        }
    }

    private void ActTogether(TideGame game)
    {
        var able = game.Able.OrderByDescending(m => m.Profile.Learning).ToArray();
        if (able.Any(Busy))
        {
            _idleUntil[0] = game.Sim.Tick + (long)(Dawdles * 60);
            return;
        }
        Array.Clear(_doing);
        if (style != BotStyle.Hasty && able.Any(m => MindTheLight(game, m))) return;
        if (game.Sim.Tick < _idleUntil[0] && able.All(m => game.IsLit(m.Agent.Cell))) return;
        foreach (var who in able)
        {
            Decide(game, who);
            if (able.FirstOrDefault(Busy) is not { } sent) continue;
            game.GoWith(able, sent);
            return;
        }
    }

    private static bool Busy(Member who) => who.Agent.Moving || who.Agent.InteractTarget != null || who.Agent.Job != null;

    // ---- a turn, with one of them near ----

    private void TakeTurn(TideGame game, Member who)
    {
        var agent = who.Agent;
        int before = agent.ActionPoints;
        if (style == BotStyle.Hasty) Decide(game, who);
        else
        {
            // Light first, if there is any to be had; else away from them.
            if (!game.IsLit(agent.Cell) && !(game.LampOf(who) is { } lamp && MakeLight(game, who, lamp))
                && Refuge(game, who) is { } safe && safe != agent.Cell) game.OrderMove(who, safe);
            if (game.IsLit(agent.Cell) && !Busy(who)) Decide(game, who);
        }
        if (!Busy(who) && game.Sim.ActiveAgent == agent && agent.ActionPoints == before) game.Sim.EndTurn();
    }

    private static Int3? Refuge(TideGame game, Member who)
    {
        Int3? best = null;
        double most = double.MinValue;
        foreach (var (cell, cost) in game.Sim.ReachableCells(who.Agent).OrderBy(c => (c.Key.Y, c.Key.Z, c.Key.X)))
        {
            double score = (game.IsLit(cell) ? 25 : 0) - 0.05 * cost - 8 * game.DepthAt(cell);
            foreach (var d in game.Drowned) score += Math.Min(12, Math.Abs(d.X - cell.X - 0.5) + Math.Abs(d.Z - cell.Z - 0.5));
            if (score > most) (best, most) = (cell, score);
        }
        return best;
    }

    private static bool MakeLight(TideGame game, Member who, Entity lamp) => Try(game, who, lamp, TideVerbs.Light) || Try(game, who, lamp, TideVerbs.Fill);

    private static bool Try(TideGame game, Member who, Entity thing, string verb) =>
        game.ActionsFor(who, thing).FirstOrDefault(a => a.Verb == verb) is { Possible: true } action && game.Order(who, action);

    // ---- what to do next ----

    private void Decide(TideGame game, Member who)
    {
        if (style is BotStyle.Careful or BotStyle.Guesser or BotStyle.Fleer && MindTheLight(game, who)) return;
        if (style != BotStyle.Hasty && Help(game, who)) return;
        if (game.Ebbing) return;
        if (style == BotStyle.Fleer || TooLate(game))
        {
            Flee(game, who);
            return;
        }
        if (Conclude(game, who)) return;
        var job = Jobs(game, who).Where(j => !(_putOff.TryGetValue(j.Name, out long until) && until > game.Sim.Tick))
            .Where(j => !_doing.Any(d => d != null && d.Name == j.Name && _doing[who.Index] != d))
            .OrderBy(j => Effort(game, who, j)).FirstOrDefault();
        if (job != null) Start(game, who, job);
        else if (style is BotStyle.Careful or BotStyle.Guesser && !game.IsLit(who.Agent.Cell)) GoToLight(game, who);
    }

    private void Start(TideGame game, Member who, Job job)
    {
        _doing[who.Index] = job;
        if (job.Thing != null && Try(game, who, job.Thing, job.Verb)) return;
        if (job.Thing == null && GoTowards(game, who, job.At)) return;
        if (job.Thing != null && game.Sim.Mode == TimeMode.TurnBased)
            foreach (var spot in game.Sim.InteractionSpots(job.Thing))
                if (GoTowards(game, who, spot)) return;
        _putOff[job.Name] = game.Sim.Tick + 15 * 60;
        _doing[who.Index] = null;
        // No way there: perhaps because of a door.
        if (job.Verb != TideVerbs.Force && DoorOf(game, job.At) is { IsOpen: false } door && (door.Get(TideKeys.Jammed).AsBool || job.Verb.StartsWith(TideVerbs.NameOne, StringComparison.Ordinal) && game.Pressed(door)))
            Start(game, Together ? game.Able.MaxBy(m => m.Profile.Strength)! : who, new($"force {door.Get(TideKeys.Name).AsText}", door.Cell, door, TideVerbs.Force));
    }

    private static Entity? DoorOf(TideGame game, Int3 cell) => game.RoomAt(cell) switch
    {
        "chapel" => game.Find("chapel_door"), "winter garden" => game.Find("garden_door"), "library" => game.Find("library_door"), "kitchen" => game.Find("kitchen_door"),
        "nursery" => game.Find("nursery_door"), "lamp room" => game.Find("lamp_door"), "studio" => game.Find("studio_door"), "study" => game.Find("study_door"), _ => null,
    };

    private static bool GoTowards(TideGame game, Member who, Int3 goal)
    {
        var agent = who.Agent;
        if (agent.Cell == goal) return false;
        if (game.OrderMove(who, goal)) return true;
        if (game.Sim.Mode != TimeMode.TurnBased || Nav.FindPath(game.World, agent.Cell, goal, wadeBonus: agent.WadeBonus, mover: agent) is not { } path) return false;
        var reach = game.Sim.ReachableCells(agent);
        for (int i = path.Count - 1; i > 0; i--)
            if (reach.ContainsKey(path[i]) && game.OrderMove(who, path[i])) return true;
        return false;
    }

    /// <summary>Everything worth doing in the house, as far as it has been seen.</summary>
    private IEnumerable<Job> Jobs(TideGame game, Member who)
    {
        foreach (var zone in game.World.Zones.All)
        {
            string room = zone.Data.Text(TideKeys.Label) ?? "";
            if (room is "" or "roof" || _seenRooms.Contains(room)) continue;
            var box = zone.Boxes[0];
            var middle = new Int3((box.Min.X + box.Max.X) / 2, box.Min.Y, (box.Min.Z + box.Max.Z) / 2);
            if (Nav.SnapToStandable(game.World, middle, 2, who.Agent.WadeBonus) is { } spot && Bearable(game, who, spot)) yield return new($"look into the {room}", spot, null, "");
        }
        foreach (var e in game.World.Entities.All)
        {
            if (e.Get(TideKeys.Jammed).AsBool && !e.IsOpen && _seenRooms.Contains(e.Cell.Y < 7 ? "hall" : "landing") && (who.Profile.Strength > 3 || !game.Able.Any(m => m.Profile.Strength > 3)))
                yield return new($"force {e.Get(TideKeys.Name).AsText}", e.Cell, e, TideVerbs.Force);
            if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || !Bearable(game, who, e.Cell) || !_seenRooms.Contains(game.RoomAt(e.Cell))) continue;
            if (e.Get(TideKeys.Search).AsBool && !e.Get(TideKeys.Searched).AsBool && !(style == BotStyle.Guesser && game.Known.Count() >= 3) && !_done.Contains(game.RoomAt(e.Cell)))
                yield return new($"search {game.Label(e)} {e.Id}", e.Cell, e, TideVerbs.Search);
            if (e.Def.Name == TideDefs.OilCan) yield return new($"take {e.Get(TideKeys.Name).AsText}", e.Cell, e, VerbNames.Take);
            if (e.Def.Name == TideDefs.Clue && !e.Get(TideKeys.Known).AsBool && !(style == BotStyle.Guesser && game.Known.Count() >= 3) && BestAt(game, who, e))
                yield return new($"study {e.Get(TideKeys.Name).AsText}", e.Cell, e, TideVerbs.Study);
            // Whoever has no light takes one that stands about.
            if (e.Def.Name == TideDefs.Lantern && game.LampOf(who) == null) yield return new($"take {e.Get(TideKeys.Name).AsText}", e.Cell, e, VerbNames.Take);
        }
        // The way of the water: once nobody is below any more the doors are shut.
        if (style != BotStyle.Careful) yield break;
        foreach (string name in new[] { "front_door", "cellar_door", "glass_door", "garden_door" })
        {
            var door = game.Find(name);
            bool below = name == "cellar_door" && (game.Party.Any(m => m.Alive && m.Agent.Cell.Y < 4) || game.SeaLevel < 1.6 && !(_seenRooms.Contains("cellar store") && _seenRooms.Contains("boat cellar")));
            if (door.IsOpen && !door.Get(TideKeys.Broken).AsBool && !below && (name == "cellar_door" || game.SeaLevel is > 3.2 and < 4.4)) yield return new($"shut {name}", door.Cell, door, VerbNames.Close);
        }
    }

    /// <summary>Not into water one cannot come back from.</summary>
    private static bool Bearable(TideGame game, Member who, Int3 cell)
    {
        double depth = game.DepthAt(cell);
        return depth < (who.Profile.Wades > 100 ? 0.8 : 0.5) && !(cell.Y < 4 && game.SeaLevel > (who.Profile.Wades > 100 ? 1.75 : 1.45));
    }

    /// <summary>Is this one as good at it as anybody who could come?</summary>
    private bool BestAt(TideGame game, Member who, Entity e) =>
        style != BotStyle.Careful || game.Odds(who, e) >= 60 || game.Able.All(m => game.Odds(m, e) <= game.Odds(who, e)) || game.Sim.Time > 6 * 3600;

    private double Effort(TideGame game, Member who, Job job)
    {
        double way = Math.Abs(job.At.X - who.Agent.X) + Math.Abs(job.At.Z - who.Agent.Z) + 8 * Math.Abs(job.At.Y - who.Agent.Cell.Y);
        // The cellar first: it goes first. And there is no harm in shutting a door in passing.
        if (job.At.Y < 4 && game.Sim.Time < 2 * 3600) way -= 40;
        if (job.Verb == VerbNames.Close) way = way / 2 - 4;
        // In the dark one hurries to where a light is, or has company.
        if (game.LampOf(who) == null && style != BotStyle.Hasty)
        {
            if (job.Thing?.Def.Name == TideDefs.Lantern) way -= 30;
            else if (!game.IsLit(job.At) && !game.Able.Any(m => m != who && game.LampOf(m) is { IsOn: true } && (_doing[m.Index]?.At ?? m.Agent.Cell) is var at && Math.Abs(at.X - job.At.X) + Math.Abs(at.Z - job.At.Z) + 8 * Math.Abs(at.Y - job.At.Y) < 8)) way += job.At.Y < 4 ? 50 : 15;
        }
        return way;
    }
}
