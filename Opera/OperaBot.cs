using Sim;

namespace Opera;

/// <summary>How a bot spends its mornings. In the evening they all do the same (<see cref="OperaBot.Act"/>), so that what differs is the house.</summary>
public enum BotStyle : byte
{
    /// <summary>Builds nothing.</summary>
    Nothing,
    /// <summary>Only seats, the best first.</summary>
    Seats,
    /// <summary>Seats, a lamp by everything, and the hall kept lit.</summary>
    Lights,
    /// <summary>Seats as wanted, and ushers and lamps where the forecast shows that nobody will look.</summary>
    Ushers,
    /// <summary>The same with mirrors, lamps and gaps in the walls, so that the guests see it themselves. No ushers.</summary>
    Mirrors,
    /// <summary>Whatever covers most for its price.</summary>
    Clever,
}

/// <summary>Plays the game by its public orders, for finding out what pays. Not random: the same game played twice goes the same.</summary>
public sealed class OperaBot(BotStyle style)
{
    public BotStyle Style { get; } = style;
    /// <summary>How long it takes to notice a sign and give an order, in ticks. A person who looks about needs about this long.</summary>
    public int Reaction { get; init; } = 100;
    /// <summary>Whether it sends anybody about in the evening.</summary>
    public bool Tends { get; init; } = true;
    /// <summary>Whether it points the lime light, for what cannot be got at otherwise and at the gala.</summary>
    public bool Points { get; init; } = true;

    private string? _sign;
    private int _since, _loomSince;

    /// <summary>One whole season. Returns how it ended.</summary>
    public Ending Play(OperaGame game, Action<OperaGame>? eachEvening = null)
    {
        while (!game.Over)
        {
            switch (game.Phase)
            {
                case Phase.Building:
                    Morning(game);
                    game.StartShow();
                    break;
                case Phase.Show:
                    Act(game);
                    game.Step();
                    break;
                default:
                    eachEvening?.Invoke(game);
                    game.NextMorning();
                    break;
            }
        }
        eachEvening?.Invoke(game);
        return game.Ending;
    }

    // ---- the morning ----

    public void Morning(OperaGame game)
    {
        switch (Style)
        {
            case BotStyle.Nothing: return;
            case BotStyle.Seats: Seat(game, game.Money - 5, 200); return;
            case BotStyle.Lights:
                game.SetHouseLight(HouseLight.Lit);
                foreach (string key in game.InPlay.Where(k => k != Weak.Singer))
                    if (game.Forecast.LightAt(2, game.PlaceOf(key)) < OperaGame.StaffEyes.MinLight) Place(game, OperaDefs.Lamp, game.PlaceOf(key));
                Seat(game, game.Money - 5, game.Demand);
                return;
        }
        // What an evening costs has to stay in the purse, less what it is sure to bring.
        Seat(game, game.Money / 2, Math.Min(game.Demand, game.Expected().Count + 8));
        for (int i = 0; i < 12 && CoverOne(game); i++) { }
        Seat(game, game.Money - Reserve(game), game.Demand);
    }

    /// <summary>So much stays in hand for a bad evening.</summary>
    private static int Reserve(OperaGame game) => 10 + 8 * game.EveningIndex;

    private static void Seat(OperaGame game, int pounds, int most)
    {
        int free = most - game.Seats().Count(), can = Math.Min(free, pounds / 8);
        if (can <= 0) return;
        var places = new List<Int3>();
        for (int z = OperaGame.FirstRow; z <= 21; z++)
            for (int x = 9; x <= 22; x++)
                if (!OperaGame.IsAisle(x) && game.World.Entities.At(new Int3(x, 1, z)).Count == 0) places.Add(new Int3(x, 1, z));
        var best = places.OrderByDescending(game.QualityOf).ThenBy(OperaGame.FloorIndex).Take(can).Select(c => new BuildItem(OperaDefs.Seat, c)).ToArray();
        if (best.Length > 0) game.Build(best);
    }

    private static void Place(OperaGame game, string what, Int3 at)
    {
        foreach (var d in new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) })
            if (game.Build(what, at + d).Ok) return;
    }

    /// <summary>In how many acts a thing will be seen, counted so that the first pair of eyes matters most and what a noise would turn away counts less.</summary>
    private static double Cover(OperaGame game, string key)
    {
        double sum = 0;
        var cell = game.PlaceOf(key);
        for (int act = 0; act < 3; act++)
        {
            int n = game.Forecast.CountAt(act, cell);
            sum += n == 0 ? 0 : 1 + Math.Min(n - 1, 4) * 0.05;
        }
        return sum;
    }

    /// <summary>What It may be out for goes through as long as three of its things are open; so what counts is how many are not.</summary>
    private static double Worth(OperaGame game)
    {
        double sum = 0;
        foreach (string plot in game.Suspected)
        {
            var covers = Plot.Of(plot).Things.Select(k => k == Weak.Singer ? 0.5 : Cover(game, k)).OrderByDescending(c => c).ToArray();
            // Three of the five watched is safe; a fourth is a comfort.
            for (int i = 0; i < covers.Length; i++) sum += covers[i] * (i < 3 ? 1 : 0.25);
        }
        return sum;
    }

    /// <summary>Tries what could be built, one thing after the other, and keeps what covers most for its price. False if nothing is worth it.</summary>
    private bool CoverOne(OperaGame game)
    {
        double now = Worth(game), best = 0.004;
        BuildItem? take = null;
        int spare = game.Money - Reserve(game);
        foreach (var item in Ideas(game))
        {
            var def = OperaDefs.Buildings.First(d => d.Name == item.Def);
            // An usher is paid again every evening.
            double price = def.Cost[0].Count + OperaDefs.Upkeep(item.Def) * 1.5;
            if (def.Cost[0].Count + OperaDefs.Upkeep(item.Def) > spare || !game.Check([item]).Ok) continue;
            game.Build([item]);
            double gain = (Worth(game) - now) / price;
            game.Undo();
            if (gain > best) (best, take) = (gain, item);
        }
        foreach (var gap in Style == BotStyle.Ushers ? [] : game.World.Entities.All.Where(e => e.Def.Name == OperaDefs.Panel).ToArray())
        {
            if (!game.TakeAway(gap).IsNone) continue;
            double gain = (Worth(game) - now) / 30;
            game.Undo();
            if (gain <= best) continue;
            (best, take) = (gain, null);
            _gap = (gap.Cell, gap.Axis);
        }
        if (take != null)
        {
            _gap = null;
            return game.Build([take]).Ok;
        }
        if (_gap is not { } at) return false;
        _gap = null;
        return game.World.Entities.All.FirstOrDefault(e => e.Def.Name == OperaDefs.Panel && (e.Cell, e.Axis) == at) is { } panel && game.TakeAway(panel).IsNone;
    }

    private (Int3, Axis)? _gap;

    private IEnumerable<BuildItem> Ideas(OperaGame game)
    {
        var things = game.InPlay.Where(k => k != Weak.Singer && Cover(game, k) < 3).Select(game.PlaceOf).ToArray();
        for (int i = 0; i < OperaGame.FloorCells; i++)
        {
            var cell = OperaGame.FloorCell(i);
            if (!game.IsInside(cell)) continue;
            int near = things.Length == 0 ? 99 : things.Min(t => Math.Abs(t.X - cell.X) + Math.Abs(t.Z - cell.Z));
            if (near <= 3 && (cell.X + cell.Z) % 2 == 0) yield return new(OperaDefs.Lamp, cell);
            if (Style != BotStyle.Mirrors && near <= 8 && (cell.X + 2 * cell.Z) % 5 == 0)
                for (int r = 0; r < 4; r++) yield return new(OperaDefs.Post, cell, r);
            if (Style != BotStyle.Ushers && near <= 6 && (cell.X + cell.Z) % 2 == 0)
                for (int r = 0; r < 4; r++) yield return new(OperaDefs.Mirror, cell, r);
        }
    }

    // ---- the evening ----

    /// <summary>
    /// Called before every step. Sees what a player sees: signs, what has been done, lamps that are out. Whoever is free and nearest goes.
    /// </summary>
    public void Act(OperaGame game)
    {
        if (!Tends || game.Phase != Phase.Show) return;
        if (Points) PointAt(game);
        string? sign = game.Sign ?? (game.SignLamp is { } l ? $"lamp{l.Id}" : null);
        _since = sign != null && sign == _sign ? _since + 1 : 0;
        _sign = sign;
        if (_since == Reaction && Free(game, sign!.StartsWith("lamp") ? game.SignLamp!.Cell : game.PlaceOf(sign)) is { } goes)
        {
            if (game.SignLamp is { } lamp) game.SendToLamp(goes, lamp);
            else game.SendToThing(goes, sign);
            return;
        }
        if (game.Sim.Time % 60 != 0) return;
        _loomSince = game.Looming != null ? _loomSince + 1 : 0;
        if (_loomSince == 2)
        {
            // Whatever they are at: one of the things has to be put right now.
            var pairs = game.Hands.SelectMany(h => game.Purpose.Things.Where(game.IsBroken).Select(k => (h, k)));
            var (hand, key) = pairs.OrderBy(p => Far(game, p.h, game.PlaceOf(p.k))).First();
            game.SendToThing(hand, key);
            return;
        }
        foreach (var weak in Weak.All)
            if (game.IsBroken(weak.Key) && !game.Hands.Any(h => h.Task == HandTask.Tend && h.Thing == weak.Key) && Free(game, game.PlaceOf(weak.Key)) is { } free)
            {
                game.SendToThing(free, weak.Key);
                return;
            }
        foreach (var e in game.World.Entities.All)
            if (e.Def.Name == OperaDefs.Lamp && !e.IsOn && game.InPlay.Any(k => Near(game.PlaceOf(k), e.Cell)) && !game.Hands.Any(h => h.Task == HandTask.Relight && h.LampId == e.Id) && Free(game, e.Cell) is { } lights)
            {
                game.SendToLamp(lights, e);
                return;
            }
    }

    private static bool Near(Int3 a, Int3 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) <= 6;
    private static int Far(OperaGame game, Hand h, Int3 cell) => Math.Abs(game.AgentOf(h).Cell.X - cell.X) + Math.Abs(game.AgentOf(h).Cell.Z - cell.Z);

    private static Hand? Free(OperaGame game, Int3 cell) =>
        game.Hands.Where(h => h.Task == HandTask.Idle
                || h.Task == HandTask.Tend && !game.AgentOf(h).Moving && !game.IsBroken(h.Thing)
                || h.Task == HandTask.Relight && !game.AgentOf(h).Moving && game.World.Entities.Get(h.LampId) is { IsOn: true })
            .OrderBy(h => Far(game, h, cell)).FirstOrDefault();

    private void PointAt(OperaGame game)
    {
        if (!game.WhyNotLime().IsNone) return;
        // At the gala: two things stir. The one that is not ruled out is it.
        if (game.EveningIndex == Evening.All.Count - 1 && game.Stirring is { Count: 2 } stirring && game.PartTicks % 60 == 0)
        {
            var open = stirring.Where(k => !game.RuledOut.Contains(k)).ToArray();
            if (open.Length == 1) game.PointLime(game.RelicOf(open[0]).Cell);
        }
    }
}
