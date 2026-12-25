using Sim;

namespace Steam;

/// <summary>
/// Somebody who plays the wash-house after a plan, only by what a player can do too. The plans differ in what they buy, whom they sign and how well they look after the fire,
/// so that a test can tell whether there is more than one way through the level.
/// </summary>
public sealed class SteamBot(SteamBot.Plan plan)
{
    /// <param name="Signs">Whom it signs, as soon as they offer.</param>
    /// <param name="Buys">What it buys, one after the other, each as soon as there is money for the whole of it.</param>
    /// <param name="Every">It looks at the gauges every so many seconds; 0: never.</param>
    /// <param name="Hires">It lets somebody else do the shovelling.</param>
    /// <param name="Forgets">On the first day, after so many seconds, it goes away until the next morning and leaves the fire to burn out.</param>
    /// <param name="LastDay">After this day it does nothing any more but turn the page.</param>
    public sealed record Plan(string Name, string[] Signs, Purchase[] Buys, int Every = 4, bool Hires = true, int LastDay = int.MaxValue, int Forgets = 0);

    /// <summary>Something that is bought as a whole.</summary>
    public sealed record Purchase(string Name, string? Drawing, Piece[] Pieces, Action<SteamGame>? Then = null);

    /// <summary>One order: a thing, or a line of pipe round corners.</summary>
    public sealed record Piece(string Def, int Turn, params Int3[] Corners);

    public static readonly Purchase
        Engine = new("engine", null,
        [
            new("small_engine", 0, new Int3(15, 1, 15)), new("shaft", 0, new(17, 1, 15), new(18, 1, 15)),
            new("steam_pipe", 0, new(17, 2, 13), new(14, 2, 13), new(14, 2, 15), new(14, 1, 15)),
        ]),
        Regulators = new("regulators", null, [new("regulator", 0, new Int3(6, 1, 11)), new("regulator", 0, new Int3(6, 1, 12))], g =>
        {
            Regulate(g, new(6, 1, 11), "boiler", "fire", 300, 60);
            Regulate(g, new(6, 1, 12), "glass", "pump", 600, 100);
        }),
        SecondBoiler = new("second boiler", null,
            [new("firebox", 0, new Int3(5, 1, 7)), new("boiler", 0, new Int3(5, 2, 7)), new("ash_pan", 0, new Int3(5, 1, 6)), new("safety_valve", 0, new Int3(5, 3, 8))]),
        Heater = new("heater", "exhaust_heater",
            [new("exhaust_heater", 0, new Int3(15, 2, 15)), new("water_pipe", 0, new(8, 1, 12), new(15, 1, 12), new(15, 1, 14), new(15, 2, 14))]);

    public static readonly Plan
        Greedy = new("greedy", ["copper_2", "mangles", "baths"], [Engine, SecondBoiler, Regulators]),
        Thrifty = new("thrifty", ["copper_2", "mangles"], [Engine, Heater, Regulators]),
        Cautious = new("cautious", ["copper_2", "mangles", "baths"], [Regulators, Engine, SecondBoiler]),
        Careless = new("careless", ["copper_2", "mangles", "baths"], [Engine, SecondBoiler, Regulators], Every: 25, Hires: false),
        Forgetful = new("forgetful", ["copper_2", "mangles"], [Engine, Heater, Regulators], Hires: false, Forgets: 200),
        Idle = new("idle", ["copper_2"], [], LastDay: 1);

    private int _bought;
    private long _second = -1;

    public int Bought => _bought;

    /// <summary>Call before every <see cref="SteamGame.Step"/>.</summary>
    public void Act(SteamGame game)
    {
        if (game.Phase == SteamPhase.Night) { Decide(game); game.NextMorning(); return; }
        long second = game.Sim.Tick / 60;
        if (game.Phase != SteamPhase.Day || second == _second) return;
        _second = second;
        if (game.Day > plan.LastDay || plan.Forgets > 0 && game.Day == 1 && second > plan.Forgets) return;
        if (plan.Every > 0 && second % plan.Every == 0) Look(game);
        Decide(game);
    }

    private void Decide(SteamGame game)
    {
        if (game.Day > plan.LastDay) return;
        if ((plan.Hires || plan.Forgets > 0 && game.Day > 1) && game.CanHire) game.Hire();
        foreach (string name in plan.Signs)
        {
            var c = game.Customer(name);
            // Nobody signs the mangles without an engine to turn them.
            if (game.IsOffered(c) && (c.Def.Sold != "power" || game.Of(SteamDefs.SmallEngine).Any())) game.Accept(c);
        }
        if (_bought < plan.Buys.Length && Buy(game, plan.Buys[_bought])) _bought++;
    }

    /// <summary>What somebody does who watches needle and glass: coal, damper, main valve, pump.</summary>
    private void Look(SteamGame game)
    {
        int pressure = game.Sim.Networks.FindGauge("boiler")?.Value ?? 0, level = game.Sim.Networks.FindGauge("glass")?.Value ?? 0;
        foreach (var fire in game.Of("firebox").ToList())
        {
            if (game.Workers.Count == 0) game.Stoke(fire.Entity!);
            if (!Held(game, fire)) game.SetOpening(fire.Entity!, Math.Clamp((340 - pressure) * 10, 0, 1000));
        }
        if (pressure > 120 && game.Find("main") is { } main) game.SetOpening(main, 1000);
        if (game.Find("pump") is { } pump && !Held(game, game.Sim.Machines.Of(pump)!)) game.SetOpening(pump, Math.Clamp((680 - level) * 5, 50, 1000));
        if (game.Find("cock") is { } cock) game.SetOpening(cock, level < 350 && pressure < 100 ? 1000 : 0);
    }

    private static bool Held(SteamGame game, Machine machine) => game.Sim.Machines.All.Any(m => m.Control is { Enabled: true } c && c.Node == machine.Node);

    /// <summary>Buys the whole of it at once, or nothing.</summary>
    public static bool Buy(SteamGame game, Purchase what)
    {
        if (what.Pieces.Any(p => !game.IsUnlocked(p.Def) && p.Def != what.Drawing)) return false;
        int cost = what.Pieces.Sum(p => Items(game, p).Count * game.Things[p.Def].Cost);
        bool drawing = what.Drawing != null && !game.IsUnlocked(what.Drawing);
        if (drawing) cost += game.Things[what.Drawing!].Drawing;
        if (game.Purse.Free < cost) return false;
        // Somebody may stand in the way for a moment; everything else that is wrong is a fault of the plan and is said below.
        if (what.Pieces.Any(p => game.Sim.Building.Check(new BuildOrder(Items(game, p))).First == BuildReason.AgentInTheWay)) return false;
        if (drawing) game.BuyDrawing(what.Drawing!);
        foreach (var piece in what.Pieces)
            if (game.Sim.Building.Build(new BuildOrder(Items(game, piece))) is { Ok: false } check) throw new InvalidOperationException($"{what.Name}: {piece.Def} at {piece.Corners[0]}: {check.First}");
        what.Then?.Invoke(game);
        return true;
    }

    private static List<BuildItem> Items(SteamGame game, Piece piece)
    {
        var items = new List<BuildItem>();
        for (int i = Math.Min(1, piece.Corners.Length - 1); i < piece.Corners.Length; i++)
            foreach (var item in game.Sim.Building.Line(piece.Def, piece.Corners[Math.Max(0, i - 1)], piece.Corners[i], piece.Turn))
                if (!items.Any(o => o.Cell == item.Cell)) items.Add(item);
        return items;
    }

    private static void Regulate(SteamGame game, Int3 at, string gauge, string sets, int target, int band)
    {
        var regulator = game.Of(PlantMachines.Regulator).First(m => m.Entity!.Cell == at).Entity!;
        foreach (string name in new[] { gauge, sets })
            if (game.Sim.Machines.Point(regulator, game.Find(name)!) is { IsNone: false } not) throw new InvalidOperationException($"{regulator} to {name}: {not}");
        game.Sim.Machines.Regulate(regulator, target, band);
    }
}
