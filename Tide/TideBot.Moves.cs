using Sim;

namespace Tide;

/// <summary>The parts of the bot that every style shares: light, helping, the answer, and getting away.</summary>
public sealed partial class TideBot
{
    private static bool MindTheLight(TideGame game, Member who)
    {
        if (game.LampOf(who) is not { } lamp) return false;
        if (lamp.IsOn) return TideGame.OilIn(lamp) < 12 && Try(game, who, lamp, TideVerbs.Fill);
        // Where a lamp hangs already one's own is saved.
        if (game.IsLit(who.Agent.Cell)) return false;
        return MakeLight(game, who, lamp);
    }

    private bool Help(TideGame game, Member who)
    {
        // Out of the water first, then up to where it is dry.
        if (who.Carrying is { } carried)
        {
            if (game.DepthAt(who.Agent.Cell) < 0.05 && (who.Agent.Cell.Y >= 7 || game.SeaLevel < who.Agent.Cell.Y - 0.5) && !(style == BotStyle.Fleer || TooLate(game)))
                return game.Order(who, game.ActionsFor(who, who).First(a => a.Verb == TideGame.LayDown));
            if (game.World.Zones.Contains("roof", who.Agent.Cell)) return false;
            _doing[who.Index] = new($"carry {carried.First} up", RoofSpot, null, "");
            return GoTowards(game, who, RoofSpot);
        }
        foreach (var other in game.Party)
        {
            if (other == who || other.State is not (MemberState.Down or MemberState.Frightened) && other.Wounds >= 2.5 || !other.Alive || other.State == MemberState.Away) continue;
            if (other.State == MemberState.Frightened && !Near(who, other, 4)) continue;
            if (_doing.Any(d => d?.Other?.Index == other.Index)) continue;
            var can = game.ActionsFor(who, other).Where(a => a.Possible).ToList();
            string[] wanted = other.State switch
            {
                MemberState.Frightened => [TideGame.Steady],
                MemberState.Down when game.DepthAt(other.Agent.Cell) > 0.3 => [TideGame.Carry, TideGame.Dress],
                MemberState.Down => [TideGame.Dress, TideGame.Rouse],
                _ => [TideGame.Dress],
            };
            foreach (string verb in wanted)
                if (can.FirstOrDefault(a => a.Verb == verb) is { } action && game.Order(who, action))
                {
                    _doing[who.Index] = new($"{verb} {other.First}", other.Agent.Cell, null, verb, other);
                    return true;
                }
        }
        return false;
    }

    private static bool Near(Member a, Member b, int cells) => Math.Abs(a.Agent.X - b.Agent.X) + Math.Abs(a.Agent.Z - b.Agent.Z) <= cells && Math.Abs(a.Agent.Y - b.Agent.Y) < 2;

    // ---- the answer ----

    private bool Conclude(TideGame game, Member who)
    {
        var left = game.StillPossible().ToList();
        // With the sea in the hall a party that has come slowly to the last two answers tries one.
        int enough = style switch { BotStyle.Careful => Together && game.SeaLevel > 4.5 ? 2 : 1, BotStyle.Hasty => 3, _ => game.Known.Count() >= 3 ? 64 : 0 };
        if (left.Count == 0 || left.Count > enough) return false;
        // The same guess for everybody, and one after the other; for the guesser what is at hand comes first.
        var answer = left[(int)(game.Seed % (ulong)left.Count)];
        if (game.Party.Select(m => m.Able ? game.RelicOf(m.Agent) : null).FirstOrDefault(r => r != null) is { } held && left.Where(a => a.What == TideGame.WhichOf(held)).ToList() is { Count: > 0 } fits) answer = fits[0];
        var relic = game.Find($"relic_{answer.What}");
        var place = game.Find($"place_{answer.Where}");
        // The sea was quicker: that leaves the boat.
        _hopeless = left.Count == 1 && (game.DepthAt(place.Cell) > 1.2 || relic.Placement == EntityPlacement.Cells && game.DepthAt(relic.Cell) > 1.2);
        if (relic.Placement == EntityPlacement.Held)
        {
            if (relic.HolderId != who.Agent.Id) return Escort(game, who, game.Party[relic.HolderId]);
            Start(game, who, new("name the one who called", place.Cell, place, TideVerbs.NameOne + answer.Who));
            return _doing[who.Index] != null;
        }
        if (game.Able.MinBy(m => Way(m, relic)) != who || _doing.Any(d => d?.Thing?.Id == relic.Id)) return false;
        if (game.RelicOf(who.Agent) is { } wrong) Try(game, who, wrong, TideVerbs.SetDown);
        if (relic.Placement != EntityPlacement.Cells) return false;
        Start(game, who, new($"fetch {game.Label(relic)}", relic.Cell, relic, VerbNames.Take));
        return _doing[who.Index] != null;
    }

    private static double Way(Member who, Entity e) => Math.Abs(who.Agent.X - e.Cell.X) + Math.Abs(who.Agent.Z - e.Cell.Z) + 8 * Math.Abs(who.Agent.Cell.Y - e.Cell.Y);

    /// <summary>With a light beside whoever carries the thing.</summary>
    private bool Escort(TideGame game, Member who, Member bearer)
    {
        if (style == BotStyle.Hasty || Near(who, bearer, 3)) return false;
        return Nav.NearbyStandable(game.World, bearer.Agent.Cell, 6, who.Agent.WadeBonus, who.Agent) is { Count: > 1 } cells && GoTowards(game, who, cells[^1]);
    }

    private void GoToLight(TideGame game, Member who)
    {
        var lit = Nav.NearbyStandable(game.World, who.Agent.Cell, 300, who.Agent.WadeBonus, who.Agent).Where(c => game.IsLit(c) && game.DepthAt(c) < 0.3);
        foreach (var c in lit.Take(1)) GoTowards(game, who, c);
    }

    // ---- away ----

    private static readonly Int3 RoofSpot = new(25, 10, 14);

    /// <summary>Is it time to give up on the riddle? A guesser never does.</summary>
    private bool TooLate(TideGame game) => game.FlareFired || _hopeless || game.SeaLevel > (style switch { BotStyle.Careful => 7.3, BotStyle.Hasty => 8.2, _ => 8.6 });

    private void Flee(TideGame game, Member who)
    {
        var flare = game.Find("flare");
        if (!game.World.Zones.Contains("roof", who.Agent.Cell))
        {
            _doing[who.Index] = new("up to the roof", RoofSpot, null, "");
            foreach (var spot in new[] { RoofSpot, new(24, 10, 14), new(25, 10, 15), new(24, 10, 15) })
                if (GoTowards(game, who, spot)) return;
        }
        else if (!game.FlareFired && game.SeaLevel >= TideGame.BoatFrom) Try(game, who, flare, TideVerbs.Flare);
    }
}
