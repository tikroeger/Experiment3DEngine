using Sim;

namespace Brigade;

/// <summary>How an automatic player goes about a call. They differ in what is to be found out, not in how clever they are.</summary>
public sealed record BotStyle(string Name)
{
    public bool Hoses { get; init; } = true;
    public bool Fetches { get; init; } = true;
    /// <summary>Shuts doors behind, and does not leave a burning flat open.</summary>
    public bool ShutsDoors { get; init; } = true;
    /// <summary>Opens the hatch above the stairs before anything else.</summary>
    public bool Vents { get; init; } = true;

    public static readonly BotStyle Nothing = new("nothing") { Hoses = false, Fetches = false };
    public static readonly BotStyle Rush = new("rush") { ShutsDoors = false, Vents = false };
    public static readonly BotStyle Careful = new("careful");
    public static readonly BotStyle OnlySprays = new("only sprays") { Fetches = false };
    public static readonly BotStyle OnlyFetches = new("only fetches") { Hoses = false };
    public static readonly IReadOnlyList<BotStyle> All = [Nothing, Rush, Careful, OnlySprays, OnlyFetches];
}

/// <summary>
/// An automatic player: gives the four their orders through the same methods as the mouse does. It is used to
/// find out what is worth doing, to test, and to show the game without anybody at the mouse. It knows
/// what a player can know: what the neighbours say, who was found or heard, where it glows.
///
/// The bot is the player and not part of the game: what it means to do is not in a save.
/// </summary>
public sealed class BrigadeBot(BotStyle style)
{
    private const int Every = 12;
    /// <summary>Rooms given up: behind fire, or with no way to them. Tried again after a while.</summary>
    private readonly Dictionary<string, long> _notBefore = new();
    private readonly HashSet<int> _resting = new();
    private bool _said;

    public BotStyle Style { get; } = style;

    /// <summary>Call before every <see cref="BrigadeGame.Step"/>.</summary>
    public void Act(BrigadeGame game)
    {
        if (game.Over || game.Sim.Tick % Every != 0 || !Style.Hoses && !Style.Fetches) return;
        if (!_said)
        {
            _said = true;
            foreach (var p in game.Crew) game.SetShutsDoors(p, Style.ShutsDoors);
        }
        bool giveUp = game.Standing < BrigadeGame.LostBelow + 5;
        foreach (var p in game.Crew)
        {
            // Orders that are only written down are given one at a time: the next depends on what came of the last.
            if (game.WishTaken) return;
            if (!p.OnFeet) continue;
            if (Escape(game, p, giveUp)) continue;
            if (Style.Hoses && p.Id <= 1) { if (p.Id == 0) Hose(game, p); else Help(game, p); }
            else if (Style.Fetches) { if (p.Id != 2 || !Hatch(game, p)) Fetch(game, p); }
            else if (p.Id == 2) Hatch(game, p);
        }
        bool nothingLeft = Style.Fetches ? AllDone(game) : giveUp;
        if (game.CanEnd && (giveUp || nothingLeft && (!Style.Hoses || game.Seconds > 900))) game.EndCall();
    }

    /// <summary>Out for air, out for good, or out with somebody. True if that is all they do now.</summary>
    private bool Escape(BrigadeGame game, Person p, bool giveUp)
    {
        bool outside = game.Outside(p.Cell);
        if (_resting.Contains(p.Id))
        {
            if (outside && game.Breath(p) > 90 && (p.Profile!.Mask == 0 || game.Mask(p) > 60) && !giveUp) _resting.Remove(p.Id);
            else { if (p.Task.Kind == TaskKind.None && !BrigadeGame.Near(p.Cell, game.Pump, 2)) Leave(game, p); return true; }
        }
        bool badly = game.Breath(p) < 40 && game.Mask(p) == 0 || game.Health(p) < 45;
        if (badly && !outside || giveUp && !outside)
        {
            _resting.Add(p.Id);
            Leave(game, p);
            return true;
        }
        // Somebody at hand or over the shoulder: out with them.
        if (p.Carrying >= 0 || game.Residents.Any(r => r.Leader == p.Id))
        {
            if (p.Task.Kind == TaskKind.None && p.Path.Count == 0) Leave(game, p);
            return true;
        }
        return false;
    }

    private static void Leave(BrigadeGame game, Person p)
    {
        if (p.Task.Kind is TaskKind.Jump or TaskKind.Force || game.GoOut(p).IsNone) return;
        // No way out any more: through the window.
        var windows = game.World.Entities.All.Where(e => game.IsWindow(e) && Math.Abs(e.Cell.Y - 1 - p.Cell.Y) <= 1).ToList();
        foreach (var w in windows) if (w.IsOpen && game.Jump(p, w).IsNone) return;
        foreach (var w in windows) if (!w.IsOpen && game.Force(p, w).IsNone) return;
    }

    // ---- fetching ----

    private void Fetch(BrigadeGame game, Person p)
    {
        if (p.Task.Kind != TaskKind.None || p.Path.Count > 0) return;
        foreach (var r in game.People.Where(r => r != p && !r.Out && r.State != PersonState.Carried && r.Leader < 0 && (r.IsCrew ? r.State == PersonState.Down && !game.Outside(r.Cell) : r.Found || r.Reported))
            .OrderBy(r => Far(p.Cell, r.Cell)))
        {
            if (game.Crew.Any(c => c.Task.Kind == TaskKind.Take && c.Task.Target == r.Id)) continue;
            if (Try(game, p, "person " + r.Id, () => game.Take(p, r))) return;
        }
        foreach (var room in Rooms(game))
            if (!(Style.ShutsDoors && BehindHotDoor(game, room)) && Try(game, p, room.Name, () => game.Search(p, room))) return;
        if (!game.Outside(p.Cell)) Leave(game, p);
    }

    /// <summary>Gives an order; if it is refused because of a lock, forces the door, otherwise leaves it for a while.</summary>
    private bool Try(BrigadeGame game, Person p, string what, Func<Sim.Reason> order)
    {
        if (_notBefore.GetValueOrDefault(what) > game.Sim.Tick) return false;
        if (order().IsNone) { _notBefore[what] = game.Sim.Tick + 600; return true; }
        string flat = what.Contains('_') ? what[..what.IndexOf('_')] : "";
        if (flat.Length > 0 && game.Find(flat + "_door") is { IsLocked: true } door && game.Crew.All(c => c.Task.Target != door.Id) && game.Force(p, door).IsNone) return true;
        _notBefore[what] = game.Sim.Tick + 300;
        return false;
    }

    /// <summary>Rooms still to be searched: first where somebody is said to be, and from the top down.</summary>
    private static IEnumerable<Zone> Rooms(BrigadeGame game) => game.World.Zones.All
        .Where(z => z.HasTag("room") && !game.Searched.Contains(z.Name) && game.Crew.All(c => c.Task.Zone != z.Name))
        .OrderByDescending(z => game.Setup.Words.Any(w => w.Count > 0 && z.Name.StartsWith(w.Flat, StringComparison.Ordinal)))
        .ThenByDescending(z => z.Bounds.Min.Y).ThenBy(z => z.Name, StringComparer.Ordinal);

    /// <summary>Whoever is careful stays out of a flat for a while whose door was hot.</summary>
    private static bool BehindHotDoor(BrigadeGame game, Zone room)
    {
        string flat = room.Name[..room.Name.IndexOf('_')];
        return Hot(game.Find(flat + "_door")) || Hot(game.Find(room.Name + "_door"));

        bool Hot(Entity? door) => door != null && door.Get(BrigadeKeys.Felt).AsText == "hot" && game.Sim.Tick - door.Get(BrigadeKeys.FeltAt).AsNumber < 45 * 60;
    }

    private bool AllDone(BrigadeGame game) =>
        game.Residents.All(r => r.Out || !r.Found && !r.Reported) && !Rooms(game).Any() && game.Crew.All(c => c.Task.Zone.Length == 0);

    private bool Hatch(BrigadeGame game, Person p)
    {
        if (!Style.Vents || game.Find("skylight") is not { IsOpen: false }) return false;
        if (p.Task.Kind == TaskKind.Hatch) return true;
        return Try(game, p, "hatch", () => game.OpenHatch(p));
    }

    // ---- the hose ----

    private void Help(BrigadeGame game, Person p)
    {
        if (p.Task.Kind != TaskKind.None || p.Path.Count > 0) return;
        if (!game.OnHydrant && game.Connect(p).IsNone) return;
        game.HelpWithHose(p);
    }

    private void Hose(BrigadeGame game, Person p)
    {
        if (game.Holder != p) { if (p.Task.Kind == TaskKind.None) game.TakeNozzle(p); return; }
        // Whoever is careful first holds the stairs: water on the door of the burning flat, until those above are out.
        bool hold = Style.ShutsDoors && game.Seconds < 240 && (game.Find("skylight") is { IsOpen: false } || game.Residents.Any(r => !r.Out && (r.Found || r.Reported)) || game.Crew.Any(c => c.Id > 1 && c.OnFeet && !game.Outside(c.Cell)));
        var burning = game.Sim.Fire.Fires.Where(f => !f.Choked && (hold || !(game.World.Entities.Get(f.Target.EntityId) is { IsOpen: false } e && game.IsDoor(e)))).Select(f => f.Cell).ToList();
        if (burning.Count == 0) { game.Spray(null); return; }
        int reach = game.SprayReach - 1;
        var here = game.DangerAt(p.Cell);
        var seen = burning.Where(f => Within(p.Cell, f, reach) && game.Stream(p.Cell, f, game.SprayReach).Arrives).OrderBy(f => Far(p.Cell, f)).ToList();
        bool bearable = here.Hot < 135 && here.Flames < 2 && (!game.Outside(p.Cell) || _notBefore.GetValueOrDefault("inside") > game.Sim.Tick);
        if (seen.Count > 0 && bearable)
        {
            if (p.Path.Count > 0 || p.Task.Kind != TaskKind.None) game.Halt(p);
            game.Spray(seen[0]);
            return;
        }
        if (seen.Count > 0) game.Spray(seen[0]);
        if (p.Path.Count > 0 || p.Task.Kind != TaskKind.None) return;
        if (_notBefore.GetValueOrDefault("hose") > game.Sim.Tick) return;
        _notBefore["hose"] = game.Sim.Tick + 60;
        // To where one can see something burn, without standing in it. A hot door on the way is opened: that is what the water is for.
        if (game.Outside(p.Cell))
        {
            // Better from inside, near to it, than through a window from the street.
            if (game.FindWay(p, c => !game.Outside(c) && game.DangerAt(c) is { Hot: < 125, Flames: 0 } && burning.Any(f => Within(c, f, 5) && game.Stream(c, f, 5).Arrives) && game.WhoStandsAt(p, c) == null) is { Count: > 0 } inside && game.Go(p, inside[^1]).IsNone) return;
            _notBefore["inside"] = game.Sim.Tick + 900;
        }
        if (game.FindWay(p, c => game.DangerAt(c) is { Hot: < 115, Flames: 0 } && burning.Any(f => Within(c, f, reach) && game.Stream(c, f, game.SprayReach).Arrives) && game.WhoStandsAt(p, c) == null) is { Count: > 0 } way) { game.Go(p, way[^1]); return; }
        var from = p.Cell;
        foreach (var door in game.World.Entities.All.Where(e => game.IsDoor(e) && !e.IsOpen && e.Get(BrigadeKeys.Felt).AsText != "cold").OrderBy(e => Far(from, e.Cell)).ToList())
        {
            if (hold || !burning.Any(f => Within(door.Cell, f, 6))) continue;
            if (door.IsLocked ? game.Holder != p && game.Force(p, door).IsNone : game.Open(p, door).IsNone) return;
        }
        if (seen.Count == 0) game.Spray(null);
    }

    private static int Far(Int3 a, Int3 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) + 3 * Math.Abs(a.Y - b.Y);
    private static bool Within(Int3 a, Int3 b, int reach) => Math.Abs(a.X - b.X) <= reach && Math.Abs(a.Z - b.Z) <= reach && Math.Abs(a.Y - b.Y) <= 2;
}

/// <summary>Lets a bot play a call to its end.</summary>
public static class BrigadeTrials
{
    public const int LongestSeconds = 1200;

    public static CallResult Run(string call, ulong seed, BotStyle style, out BrigadeGame game)
    {
        game = new BrigadeGame(new BrigadeOptions { Call = call, Seed = seed });
        var bot = new BrigadeBot(style);
        for (int tick = 0; tick < LongestSeconds * 60 && !game.Over; tick++)
        {
            bot.Act(game);
            game.Step();
        }
        return game.Result ?? new("", "It went on too long.", game.Residents.Count(r => r.State == PersonState.Safe), game.Residents.Count(),
            game.Crew.Count(c => c.State == PersonState.Dead), game.Standing, game.Soaked, 0, 0, LongestSeconds);
    }
}
