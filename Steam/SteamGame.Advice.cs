using Sim;

namespace Steam;

/// <summary>What is worth doing next.</summary>
/// <param name="How">How to do it, or why.</param>
/// <param name="Do">Does it for the player; null if there is nothing to do but to wait or to choose.</param>
/// <param name="Urgent">Something breaks if nobody does it.</param>
/// <param name="Act">What the button says that does it; null for "Do it for me".</param>
/// <param name="Holds">Whether it still makes sense, for one that somebody may have followed in another way; null for always.</param>
/// <param name="Or">There is more than one way, and it is the player who chooses. <paramref name="Do"/> is the first of them, for whoever plays by the card alone.</param>
/// <param name="Buys">It would spend money on this: a player is only shown the places, and pays piece by piece.</param>
public sealed record Advice(string Title, string How, Int3? Where = null, Func<Reason>? Do = null, bool Urgent = false, string? Act = null, SetDef? Buys = null, Func<bool>? Holds = null, IReadOnlyList<Choice>? Or = null, bool Choose = false)
{
    /// <summary>Does it want something of the player? Only a card that does stops the pace that runs on through quiet hours.</summary>
    public bool Wants => Do != null || Or != null || Urgent || Choose;
}

/// <summary>One of several answers to a card that only the player can give.</summary>
public sealed record Choice(string Label, Func<Reason> Do);

/// <summary>
/// The advice as a person can read it. What is most worth doing may change ten times a second when a needle trembles; a card that does so is no use. One stands for some
/// seconds, unless it has been done, something breaks, or it can no longer be done.
/// </summary>
public sealed class AdviceCard
{
    /// <summary>Seconds of play for which an advice stands at least, and those a long one stands before it gives way to one about something else.</summary>
    public const int Stands = 4, Reads = 8;
    private Advice? _shown;
    private long _since;
    private string _chosen = "";

    public Advice Now(SteamGame game, SetDef? chosen = null)
    {
        var next = game.Advise(chosen);
        bool other = _shown == null || next.Title != _shown.Title;
        if (other && _shown is { Urgent: false } && _shown.Holds?.Invoke() != false && !next.Urgent && _chosen == (chosen?.Name ?? "") && game.Phase == SteamPhase.Day && game.Sim.Tick - _since is >= 0 and var stood && stood < 60 * SecondsFor(_shown, next)) return _shown;
        if (other) _since = game.Sim.Tick;
        _chosen = chosen?.Name ?? "";
        return _shown = next;
    }

    /// <summary>As long as it takes to read: three words and a half a second. But what is to be done now with the same thing takes the place of what is no longer true.</summary>
    private static int SecondsFor(Advice shown, Advice next) =>
        shown.Where == next.Where ? Stands : Math.Clamp((int)(shown.How.Split(' ').Length / 3.5), Stands, Reads);

    /// <summary>The player has done something: whatever comes next may be shown at once.</summary>
    public void Done() => _shown = null;
}

public sealed partial class SteamGame
{
    /// <summary>From here on the needle is high enough to do something about it; the valve blows a little above 4 bar.</summary>
    private const int HighNeedle = 330;
    /// <summary>A glass under this is an emergency; a damper at this keeps the fire alive and no more.</summary>
    private const int Dry = 120, Embers = 100;
    /// <summary>Under the first the engines get slow; from the second on there is little to say.</summary>
    private const int SinkingNeedle = 150;
    /// <summary>Under this the card calls the needle low, and the gauge is not green.</summary>
    public const int GoodNeedle = 180;
    /// <summary>From here on a line shaft has speed enough to take on one more: threads want much to spare, others only a little over their full speed.</summary>
    private static int WellUp(Customer c) => c.Def.Thread > 0 ? 260 : c.Def.From * 4 / 3 + 20;
    /// <summary>The governors let the shaft make 299 turns and no more.</summary>
    private const int FullSpeed = 290;
    /// <summary>So far below zero, in cents, the advice would let an evening end.</summary>
    private const int Overdraft = 1000;
    /// <summary>For how long a scuttle lasts by the clock, about.</summary>
    private const int BurnsFor = 1500;
    /// <summary>And so far for a machine that somebody waits for. The bank allows 60 crowns.</summary>
    private const int Debt = 3500;

    /// <summary>What the gauges on the boiler show: hundredths of a bar, and thousandths of full.</summary>
    public int Pressure => Sim.Networks.FindGauge("boiler")?.Value ?? 0;
    public int WaterLevel => Sim.Networks.FindGauge("glass")?.Value ?? 0;
    /// <summary>Scuttles in a firebox, any that is begun counted whole: those waiting, and the loose coal on the grate.</summary>
    public int CoalOn(Entity fire)
    {
        int loose = Sim.Machines.Of(fire)?.Node?.Level(0) ?? 0;
        // It lies in one corner of the firebox; which one depends on how that is turned.
        foreach (var cell in World.Entities.CellsOf(fire))
            if (World.GetFill(cell) is var fill && World.Materials[fill.Mat].Name == "coal") loose += fill.Amt;
        return Sim.Machines.CountOf(fire, World.EntityDefs["coal"]) + (loose + SteamDefs.Scuttle - 1) / SteamDefs.Scuttle;
    }

    /// <summary>What mending costs: a third of a new one, and at least two crowns, and one for each pipe that burst with it. The town's fitter does it at once, also for a firm in debt.</summary>
    public int MendCost(Entity thing) => (TornPipes(thing) > 0 && Sim.Machines.Of(thing) is { Broken: false, Damage: 0 } ? 1 : Math.Max(2, (Things.TryGetValue(thing.Def.Name, out var def) ? def.Cost : 12) / 3)) + TornPipes(thing);

    public Reason Mend(Entity thing)
    {
        if (Phase == SteamPhase.Lost || Sim.Machines.Of(thing) is not { Def: { } def } m || !m.Broken && m.Damage == 0 && TornPipes(thing) == 0) return NotNow;
        bool burst = m.Broken;
        Purse.Book(Entry.Built, -100L * MendCost(thing));
        _townMends = true;
        try { Sim.Machines.Mend(thing, def.HitPoints); }
        finally { _townMends = false; }
        if (thing.Def.Name == "boiler") MendAround(thing, burst);
        return Reason.None;
    }

    /// <summary>Does one of these fires burn under a boiler that is nearly empty? One that has only been built, and never been filled, is no danger.</summary>
    private bool RunsDry(IEnumerable<Entity> burning) => burning.Any(f => (Sim.Networks.FindGauge(IsUp(f.Cell) ? "glass_2" : "glass")?.Value ?? 1000) < Dry);

    private Func<Reason> Opens(string name, int to) => () => Find(name) is { } e ? SetOpening(e, to) : NotNow;
    private int OpeningOf(string name) => Find(name) is { } e ? OpeningAsked(e) : 0;
    private bool IsHeldAt(Entity e) => Sim.Machines.Of(e) is { } m && HolderOf(m) != null;
    private bool IsHeld(string name) => Find(name) is { } e && Sim.Machines.Of(e) is { } m && HolderOf(m) != null;

    /// <summary>
    /// The one thing that is most worth doing: first what breaks, then what a customer goes without, then what earns more.
    /// Whoever does only this gets through the level (a test does).
    /// </summary>
    /// <param name="chosen">The set whose places the player has had chalked on the ground.</param>
    public Advice Advise(SetDef? chosen = null)
    {
        if (Phase == SteamPhase.Night) return new("Turn the page", "Read what the day brought, then go on to the next one.", Holds: () => Phase == SteamPhase.Night);
        var fires = Of("firebox").Select(m => m.Entity!).Where(f => !IsUnfed(f)).ToList();
        int pressure = Pressure, level = WaterLevel;
        bool open = _customers.Any(c => c.Open && !c.Away), started = !Clock.Paused;
        Int3? At(string name) => Find(name)?.Cell;

        // ---- what breaks ----
        if (MendWhatBroke() is { } mend) return mend;
        if (Sim.Networks.Tick == 0) return new("Coal on the fire", "Click the firebox, then \"Shovel coal\".", At("fire"), () => Stoke(Find("fire")!)); // the gauges have not moved yet
        var below = fires.Where(f => !IsUp(f.Cell)).ToList();
        if (level < 200 && pressure < 25 && OpeningOf("cock") == 0)
        {
            var burning = level >= Dry ? [] : below.Where(f => OpeningAsked(f) > Embers && CoalOn(f) > 0).ToList(); // it would boil what trickles in, and no town main fills a boiler under steam
            return new("Fill the boiler by hand", "There is no steam to drive the pump. Open the filling cock: the town main fills a boiler that has no pressure." + (burning.Count > 0 ? " And shut the damper: a fire under an empty boiler bursts it." : ""), At("cock"), () =>
            {
                foreach (var fire in burning)
                    if (Shut(fire, Embers) is { IsNone: false } no) return no;
                return Opens("cock", 1000)();
            }, true, Act: burning.Count > 0 ? "Do both" : null);
        }
        if (OpeningOf("cock") > 0 && (level > 550 || pressure > 150)) return new("Shut the filling cock", "The pump can do it again.", At("cock"), Opens("cock", 0));
        // The moment the whole level was for: only a boiler that is nearly empty, or something broken, talks over it.
        if (!Done && OrderIsKept && !RunsDry(fires.Where(f => CoalOn(f) > 0)) && Sim.Tick - _keptAt is >= 0 and < 12 * 60) return new("The great order is kept!", $"{Level.Order!.Who} has what was promised, and the level is won. Bring the day home, and let those on again who did without.");
        if (WaterFor("glass", "pump", below, pressure) is { } water) return water.Do == null && OpenUpper(true) is { } wayOut ? wayOut : water;
        if (WaterFor("glass_2", "pump_2", fires.Except(below).ToList(), UpperPressure) is { } above) return above;
        // Whoever takes their time on the first morning is not to lose the thread over coal and needle: nothing goes on before this valve is open.
        if (!started && OpeningOf("main") == 0 && pressure >= 120) return OpenMain(started)!;
        // As long as nobody stokes, a fire that is out is the reason for everything else that goes wrong, and it is said before all of that; one that is nearly out, before anything that can wait.
        var hungry = _workers.Count > 0 ? null : fires.FirstOrDefault(f => CoalOn(f) == 0) ?? fires.FirstOrDefault(f => CoalOn(f) < 2);
        Advice Coal() => CoalOn(hungry!) == 0
            ? new("Coal on the fire", "The fire is out. Click the firebox, then \"Shovel coal\".", hungry!.Cell, () => Stoke(hungry!), true)
            : new("Coal on the fire", "Click the firebox, then \"Shovel coal\".", hungry!.Cell, () => Stoke(hungry!));
        if (hungry != null && CoalOn(hungry) == 0) return Coal();
        // Seconds count here, and N must not mean something else every other moment: it stands above everything that can wait, and until the strain is over.
        if (Straining() is { } strain) return strain;
        if (FirstStart() is { Urgent: true } tooFar) return tooFar;
        // A needle that hangs while a boiler full of steam stands behind a shut valve: no waiting, no coal and no damper helps as much as that valve.
        if (started && pressure < GoodNeedle && UpperPressure > pressure + 20 && OpenUpper(true) is { } joins) return joins with { Urgent = true };
        bool near = RushIsNear;
        var fresh = near ? null : _wishes.FirstOrDefault(w => w.State == RushState.Asked && Clock.TimeOfDay < w.Since + 2400);
        // While there is somebody to take on or to sign, a needle or a glass that is only a little high waits: the one is a decision, the other sees to itself for a while.
        bool decides = fresh != null || !near && started && pressure >= SinkingNeedle && (CanHire || _customers.Any(c => IsOffered(c) && HasRoom(c)));
        if (hungry != null && pressure <= 400) return Coal(); // and not "shut the damper" for a needle that falls by itself in a moment
        foreach (var fire in fires)
            if (pressure > 400 && OpeningAsked(fire) > 100 && Sim.Machines.Of(fire) is { Node: not null } m && HolderOf(m) == null)
                return new("Too much steam", "The safety valve blows, and that is coal thrown away. Shut the damper of the firebox.", fire.Cell, () => SetOpening(fire, 100));
            else if (IsHigh() && started && !near && !decides && // it can wait for a yes or a no: from 4 bar on it is another card; the first steam has only just been let into a cold pipe: that needle falls by itself
                OpeningAsked(fire) > 500 && Sim.Machines.Of(fire) is { Node: not null } wide && HolderOf(wide) == null)
                return new("The needle is high", "The fire makes more than they take just now. Shut the damper to a half, before the valve blows.", fire.Cell, () => SetOpening(fire, 500));

        if (level < 350 && !IsHeld("pump") && OpeningOf("pump") < 1000 && pressure >= 25)
            return new("More water", "The glass is low. Open the pump all the way.", At("pump"), Opens("pump", 1000));
        foreach (var (glass, pump) in new[] { ("glass", "pump"), ("glass_2", "pump_2") })
            if (Sim.Networks.FindGauge(glass)?.Value > (decides ? 900 : 750) && OpeningOf(pump) > 500 && !IsHeld(pump))
                return new("Less water", "The glass fills up, and every bucket of cold water costs heat. Shut the pump to a half.", At(pump), Opens(pump, 500));
        // One press, and it gives the power that every offer asks about.
        if (FirstStart() is { Title: "The tall engine is warm" } warm) return warm;
        // And before anything that is only care: the question the level is won with.
        if (!Done && _wishes.FirstOrDefault(w => w.State == RushState.Asked && w.Def.Wins) is { } great) return Asks(great);
        // What has only just been wished for goes before all care that can wait: Yes and No stand in the row already, and here is what it brings.
        if (fresh != null) return Asks(fresh);
        // Not before, whatever the needle says: it would boil away what has just come in. And also if the damper has been opened by hand meanwhile.
        if (fires.Where(f => LentBy(f) != null && (below.Contains(f) ? level : Sim.Networks.FindGauge("glass_2")?.Value ?? 0) >= 400).Select(f => LentBy(f)!).ToList() is { Count: > 0 } lent)
        {
            // Shortly before a promise and while it runs, what keeps it comes first: a regulator that is off can wait, an engine that sleeps cannot.
            if (near && (WakeIt(fires) ?? StockRunsOut() ?? PromiseInDanger()) is { } sooner) return sooner;
            // All of them with one press: a second card with the same words looks as if the first had not been heard.
            return new(lent.Count > 1 ? "Switch the regulators on" : "Switch the regulator on", lent.Count > 1 ? $"{(lent.Count == 2 ? "Both" : $"All {lent.Count}")} were off while the boilers filled up. Now they can have their dampers again." : "It was off while the boiler filled up. Now it can have its damper again.", lent[0].Cell,
                () => { foreach (var one in lent) { Sim.Machines.Switch(one, true); one.Set(Lent, false); } return Reason.None; }, Act: lent.Count > 1 ? "Switch them on" : "Switch it on");
        }
        // While a promise runs, or just before, a fire at half is the first thing to mend.
        if (near && pressure < GoodNeedle + 20 && WideOpen(fires, level) is { } hurry) return hurry with { Urgent = true };
        if (LetOnAgain() is { } again) return again;
        // One pair of hands cannot feed two fires on two floors, and nothing else that could be said helps as long as that is so: not even oil.
        if (CanHireAnother && FireUpstairs is { } high)
            return new($"Take on {Helper}", $"A fire burns upstairs now, and {Stoker} cannot feed two on two floors: one goes out while the other is fed. {Helper} takes the upper one and oils what stands there, for {Level.Wage:0.#} crowns a day.", high.Cell, () => Hire(), Act: $"Take on {Helper}", Holds: () => CanHireAnother);
        // The engines of a house want oil once a day, and whoever goes up to them is away from the fire for half an hour. Said in the morning, as long as there is time to choose.
        if (CanHireAnother && Day > 1 && Level.SecondIsUp && Clock.TimeOfDay < 9 * 3600 && _wishes.FirstOrDefault(w => w.State == RushState.Agreed) is { } today && EngineUpstairs is { } oils)
            return new($"Take on {Helper}", $"The engines upstairs run dry about once a day, and while {Stoker} climbs up with the oil can nobody stokes. You have promised the {Customer(today.Def.Customer).Def.Title.ToLowerInvariant()} more from {today.Def.From} on. {Helper} sees to the engines, for {Level.Wage:0.#} crowns a day. Without {Helper} it can be done as well, only closer: {Stoker} stokes first and then climbs.", oils.Cell, () => Hire(), Act: $"Take on {Helper}", Holds: () => CanHireAnother);
        // Somebody at work on it is nothing to do for the player, and does not cover a glass that is sinking.
        if ((level < 300 || GreatThirst) && LetRest() is { } thirsty) return thirsty; // before oil and needle: it drinks what the pump brings
        if (AboutFaults() is { } care && (care.Do != null || level >= 300)) return care;

        // ---- fire, water, steam ----
        // A damper that was shut because the needle stood high is to be opened again in time: before a promise, and when more is wanted than the fires boil as they stand.
        int enough = near ? HighNeedle : _customers.Where(c => c.Open && !c.Away && !c.CutOff).Sum(WantsNow) * 1000 > FireBoils * fires.Sum(OpeningAsked) ? 280 : 250;
        var wide1 = (open || near) && pressure < enough + (_wide ? 25 : 0) ? WideOpen(fires, level) : null;
        _wide = wide1 != null;
        if (wide1 != null) return wide1;
        // After coal and damper: whoever does not want anybody still has to hear what the fire needs.
        if (CanHire) return new("Take on a stoker", "Ada stokes, carries ashes and sets the valves from now on, one after the other. Today is a trial and costs nothing, then it is 6 crowns a day.", World.Markers["stoker"].Cell, Hire, Act: "Hire Ada");
        if (Mains.Any(v => OpeningAsked(v) < 1000) && pressure >= 120 && OpenMain(started) is { } opens) return opens;
        if (!IsHeld("pump"))
        {
            if (level < 500 && OpeningOf("pump") < 750) return new("More water", "The glass sinks. Open the pump to three quarters.", At("pump"), Opens("pump", 750));
        }
        if (!started) return new("Wait for the needle", $"The water has to boil first. At 1.2 bar there is steam to give; now it is {pressure / 100.0:0.0}. The clock starts when the shaft first turns.", At("boiler"));

        // A promise made in the morning and a shaft that has sagged since: said while there is still time to bring it up. After all that has a cure of its own, for a dry bearing or a narrow damper may be the reason.
        if (_wishes.FirstOrDefault(w => w.State == RushState.Agreed && Clock.TimeOfDay > w.Def.BeginsAt - 2700) is { } soon && open && ShaftTurns < WellUp(Customer(soon.Def.Customer)))
            return new($"Not fast enough for {soon.Def.From}", $"You have promised the {Customer(soon.Def.Customer).Def.Title.ToLowerInvariant()} more from {soon.Def.From} on, and the shaft makes only {ShaftTurns} turns. It should have {WellUp(Customer(soon.Def.Customer))} by then: less load until it has, or more steam.{TallIsCold}", Customer(soon.Def.Customer).Def.Cell, Choose: true);

        // Before anything that can be bought or signed: a promise that runs does not wait until a piece is built.
        if (WakeIt(fires) is { } wake) return wake;
        if ((StockRunsOut() ?? PromiseInDanger()) is { } danger) return danger;
        if (Sagging() is { } sags) return sags;

        // ---- what earns more ----
        // What is wished for later today stands on their card all the time; here only when it is new, and once more when it is time to say something.
        // Also on a low needle, about which there is nothing to press: works with one boiler stand at 1.4 bar for hours, and a question that nobody sees is over before it was one.
        if (_wishes.FirstOrDefault(w => w.State == RushState.Asked && (Clock.TimeOfDay < w.Since + 3600 || Clock.TimeOfDay > w.Def.BeginsAt - 3600)) is { } wish)
        {
            return Asks(wish);
        }
        if (chosen != null && IsOpen(chosen) && !IsBuilt(chosen) && NextOf(chosen) is { } first && CostOf(first) <= Purse.Free)
            return new($"{chosen.Title}: build it", $"Click the outline that glows. {(chosen.Pieces.Length > 1 ? $"There are {chosen.Pieces.Length} pieces, {CostOf(chosen)} crowns in all; n" : "N")}ext is the {SteamDefs.Title(first.Thing)}.{Drags(first)}{(TakesTheLastPlaceOf(chosen) is { Length: > 0 } gone ? $" With it there is no place left for a {gone}." : "")}", first.Corners[0], () => Place(chosen), Act: "Show the place", Buys: chosen, Holds: () => !IsBuilt(chosen));
        if ((!open || pressure >= SinkingNeedle) && _customers.FirstOrDefault(c => IsOffered(c) && HasRoom(c)) is { } next) // nobody more on a needle that sinks
            return new($"Sign: {next.Def.Title}", $"They pay up to {next.CrownsAnHour:0.0} crowns an hour. Click \"Sign\" on their card.", next.Def.Cell, () => Accept(next), Act: "Sign", Holds: () => IsOffered(next));
        if (Sets.FirstOrDefault(s => IsOpen(s) && IsBegun(s)) is { } begun)
            return CanPay(begun, NextOf(begun)!)
                ? new($"{begun.Title}: go on building", $"Next is the {SteamDefs.Title(NextOf(begun)!.Thing)}, chalked on the ground.{Drags(NextOf(begun)!)}{(CostOf(NextOf(begun)!) > Purse.Free ? " What is begun may be finished on credit." : "")}", NextOf(begun)!.Corners[0], () => Place(begun), Act: "Show the place", Buys: begun, Holds: () => !IsBuilt(begun))
                : new($"{begun.Title}: save up", $"The next piece costs {CrownsOf(CostOf(NextOf(begun)!))}{(Purse.Cents < 0 ? $", and you owe {CrownsOf((int)((99 - Purse.Cents) / 100))}: first that has to be earned" : "")}.", NextOf(begun)!.Corners[0]);
        if (FirstStart() is { Wants: true } start) return start;
        if (_customers.FirstOrDefault(c => ComingUp(c) != null) is { } turns && ComingUp(turns) is var (runs, needs))
            return new("The engine comes up to speed", $"{runs} turns a minute, and the {turns.Def.Title.ToLowerInvariant()} wants {needs}. The wheel is heavy: give it half a minute, and good pressure.", turns.Def.Cell);
        // Before the needle and those who go short: an engine that drinks and does not help is often the reason why it is low.
        if (LetRest() is { } rest) return rest;
        if (GoShort is { Count: > 0 } less) return Short(less);
        if (FirstStart() is { } warms) return warms; // and before a needle about which there is nothing to press either
        if (open && pressure < SinkingNeedle && !AllContent) return Asked is { } waits ? Asks(waits) : LowNeedle();
        if (Find("main_2") is { } shut && OpeningAsked(shut) == 0 && !UpperIsReady && Pressure >= 120)
            return new("The upper boiler gets up steam", $"It has {UpperPressure / 100.0:0.0} bar so far, and the one in the cellar {Pressure / 100.0:0.0}. Leave its valve shut until it has about as much as the other: a cold boiler would swallow all the steam in the house.", shut.Cell);
        var shop = Shop.ToList();
        long due = DueTonight, spare = (Purse.Cents - due + Overdraft) / 100;
        var pays = shop.Where(s => CostOf(s) <= Math.Min(Purse.Free, spare)).OrderBy(s => TakesTheLastPlaceOf(s) != "").ToList(); // first what leaves room for the rest
        static bool Helps(SetDef s) => s.Name.Split('_')[0] is "engine" or "boiler";
        // Somebody waits whom the works cannot carry, and there is money for what would: then it is worth a morning that begins in debt. Said with the bill, for that is the question.
        if (!pays.Any(Helps) && _customers.Any(c => IsOffered(c) && !HasRoom(c)) && shop.Where(s => Helps(s) && WouldMake(s) >= Peak(_customers.First(c => IsOffered(c) && !HasRoom(c))) && CostOf(s) <= Purse.Free && Purse.Cents - due - 100L * CostOf(s) >= -Debt).MinBy(s => (s.Name.StartsWith("engine", StringComparison.Ordinal) != Fires > 1, TakesTheLastPlaceOf(s) != "", CostOf(s))) is { } brave)
        {
            string other = string.Concat(shop.Where(s => s != brave && s.Name.Split('_')[0] == brave.Name.Split('_')[0] && CostOf(s) <= Purse.Free).Take(1).Select(s => $" Or for {s.Said}, {CostOf(s)}."));
            return new($"{brave.Title}: buy it now?", $"There is money for {brave.Said}, {CostOf(brave)} crowns.{other} But {due / 100} are owed tonight, and you would begin tomorrow with {(Purse.Cents - due) / 100 - CostOf(brave)}. With it the works make {WouldMake(brave)} units instead of {Makes}, and there is power for {_customers.First(c => IsOffered(c) && !HasRoom(c)).Def.Title.ToLowerInvariant()} as well.",
                brave.Pieces[0].Corners[0], () => Place(brave), Act: "Show the places", Buys: brave);
        }
        // What brings the works nearer to the great order comes before whatever does not: with the only place taken a small thing for ten crowns must not hide the way out.
        if (Level.Order != null && !Done && !RushIsNear && CouldMake < OrderWants && !shop.Any(GivesPower) && InTheWay() is { Length: > 0 } taken)
            return new("No room for what is missing", $"The great order wants {OrderWants} units, and you make {CouldMake}.{taken} Until the new one runs the works make less, so do it while the floors are shut.");
        if (pays.Count > 0)
        {
            // Both ways are good ones, so what is a little too dear is named as well.
            var dear = shop.Where(s => CostOf(s) > Purse.Free).OrderByDescending(s => CouldMake < OrderWants && GivesPower(s)).FirstOrDefault();
            string now = $"You can pay for {Words(pays.Select(s => s.Said))}{(pays.Any(a => pays.Any(b => b != a && Excludes(a, b))) ? ": one or the other, for they need the same place" : pays.Sum(CostOf) > Math.Min(Purse.Free, spare) ? ", one at a time" : "")}.";
            // The shop offers whatever the purse can pay for; the card names only what tonight's bill leaves room for. What is orange there is explained there, one by one.
            if (shop.Any(s => CostOf(s) <= Purse.Free && !pays.Contains(s) && !pays.Any(p => KindOf(p) == KindOf(s))))
            {
                dear = null; // one thing to weigh is enough
                now += " What is orange in the shop would be paid with the money that is owed tonight.";
            }
            return new("What to buy first?", now + (dear == null ? "" : $" {Capital(dear.Said)} needs {CostOf(dear) - Purse.Free} crowns more: is it worth waiting for?") + " On the right you read what each is good for; a click there only shows its place.",
                pays[0].Pieces[0].Corners[0], () => Place(pays[0]), Act: "Show the places", Buys: pays[0]);
        }
        // From here on there is nothing to press: so rather what still waits for an answer.
        if (Asked is { } still) return Asks(still);
        if (_customers.FirstOrDefault(IsOffered) is { } eager)
            return new($"{eager.Def.Title}: too much for now", $"They would like {eager.Def.Wants} units of power. That makes {Peak(eager)} at the busiest hour, and the works make about {Makes}. {(NoPlace() is { Length: > 0 } full ? full : "Buy something first, or sign and see who goes short.")}", eager.Def.Cell);
        if (open && pressure < GoodNeedle && !AllContent) return LowNeedle();
        if (shop.FirstOrDefault(s => CostOf(s) <= Purse.Free) is { } hasty)
            return new("Keep it steady", $"There is money for {hasty.Said}, but {due / 100.0:0} crowns of it are owed tonight.{Affords(hasty)}");
        if (shop.Count > 0) return new("Keep it steady", $"Next thing to save for: {shop[0].Title.ToLowerInvariant()}, {CostOf(shop[0])} crowns.{Affords(shop[0])}");
        if (!Done && Coming() is { Length: > 0 } later) return new("Keep it steady", later);
        return new("Keep it steady", Done ? Level.Won + InTheWay() : Level.Order != null ? Aim() + (CouldMake < OrderWants && !RushIsNear ? InTheWay() + RoomForMore() : InTheWay()) : $"Serve {(Level.Goal == _customers.Count ? $"all {Level.Goal}" : $"any {Level.Goal}")} customers well for one whole day.");
    }

    /// <summary>When there will be money for it beside tonight's bill, if everybody goes on getting what they have got so far today and the fires go on burning: something to look forward to while nobody asks. To the full hour, and looked at anew once an hour, for the purse trembles.</summary>
    private string Affords(SetDef set)
    {
        var now = (set.Name, CostOf(set), Day, Clock.TimeOfDay / 3600);
        if (_affords.When != now) _affords = (now, WhenItIsEnough(set));
        return _affords.Said;
    }
    private ((string Set, int Cost, int Day, long Hour) When, string Said) _affords;

    private string WhenItIsEnough(SetDef set)
    {
        const int Step = 300;
        var pay = _customers.Where(c => c.Signed && !c.Away && !c.CutOff).ToList();
        if (Phase != SteamPhase.Day || pay.Count == 0) return "";
        double coal = Fires * 3600.0 / BurnsFor * ScuttleCosts, lacks = CostOf(set) - (Purse.Cents - DueTonight + Overdraft) / 100.0;
        for (long t = Clock.TimeOfDay; t < pay.Max(c => c.Def.Hours[^1].To); t += Step)
        {
            if (lacks <= 0) return $" At this pace there is enough at about {ScenarioTime(Math.Max((t + 1800) / 3600, Clock.TimeOfDay / 3600 + 1) * 3600)}.";
            lacks -= (pay.Where(c => c.Def.OpenAt(t)).Sum(c => c.CrownsAnHour * (c.WantedToday > 0 ? (double)c.GotToday / c.WantedToday : 1)) - coal) * Step / 3600;
        }
        return " At this pace that will not be today.";
    }

    /// <summary>With nothing to buy today: what the dealer brings next, and when. It comes once somebody has been served well for long enough, and that can be reckoned to the quarter of an hour. "" if nothing more comes today.</summary>
    private string Coming()
    {
        if (Phase != SteamPhase.Day) return "";
        var waits = Sets.Where(s => !IsBuilt(s) && !IsOpen(s) && (s.Needs ?? []).Length == 0 && !Sets.Any(o => o != s && Excludes(o, s) && Stands(o)))
            .Select(s => (Set: s, Lacks: s.Pieces.SelectMany(p => Things[p.Thing].After ?? []).Where(a => Customer(a.Key).Served < a.Value).Distinct().ToList())).Where(s => s.Lacks.Count == 1 && Customer(s.Lacks[0].Key).Signed).ToList();
        if (waits.Count == 0) return "";
        var (whom, enough) = waits.Select(w => w.Lacks[0]).MinBy(l => l.Value - Customer(l.Key).Served);
        var c = Customer(whom);
        int left = enough - c.Served;
        for (long t = Clock.TimeOfDay; t < c.Def.Hours[^1].To; t += ClockRate)
            if (c.Def.OpenAt(t) && --left <= 0)
            {
                var brings = waits.Where(w => w.Lacks[0].Key == whom && w.Lacks[0].Value == enough).Select(w => (Said: KindOf(w.Set) switch { "boiler" => "a second boiler", "engine" => "a new engine", "store" => "a coal store", _ => w.Set.Said }, Cost: CostOf(w.Set)))
                    .GroupBy(b => b.Said).Select(b => $"{b.Key} ({(b.Min(x => x.Cost) < b.Max(x => x.Cost) ? "from " : "")}{b.Min(x => x.Cost)})").ToList();
                return $"From about {ScenarioTime((t + 899) / 900 * 900)} on there will be {Words(brings).Replace(" or ", " and ")} to buy, if the {c.Def.Title.ToLowerInvariant()} is served well until then. The purse has {CrownsOf((int)Purse.Free)}.";
            }
        return "";
    }

    /// <summary>
    /// A shaft from which as much is wanted as it is given loses a turn a second, at the best of needles, and for a minute nothing else tells of it. Said while there is still time to choose
    /// who goes without, and not only when the threads strain.
    /// </summary>
    private Advice? Sagging()
    {
        var takes = _customers.Where(c => c.Signed && c.Open && !c.Away && !c.Idles).ToList();
        if (takes.Where(c => c.Spins && c.Breaks > 0).MaxBy(c => c.Breaks) is not { } first || !Sags()) return null;
        int wants = takes.Sum(WantsNow);
        long shuts = takes.SelectMany(c => c.Def.Hours).Select(h => (long)h.To).Where(t => t > Clock.TimeOfDay).DefaultIfEmpty(0).Min();
        return new("The shaft slows down", $"{ShaftTurns} turns, and under {first.Breaks} threads strain. All together want {wants} units, and at {Pressure / 100.0:0.0} bar the works make about {MakesNow}{(wants <= MakesNow ? ": nothing is left for the shaft" : "")}. "
            + (shuts > 0 && shuts - Clock.TimeOfDay < 3600 ? $"At {ScenarioTime(shuts)} somebody shuts: it may hold until then. If not, click on somebody's row and cut them off." : "Click on somebody's row and cut them off for a while.") + TallIsCold
            // An open question beside it must not look like something else: a yes comes on top of this.
            + (Asked is { } asks && PeakWith(asks) > MakesNow ? $" The {Customer(asks.Def.Customer).Def.Title.ToLowerInvariant()} still asks: a yes makes it {PeakWith(asks)} units from {asks.Def.From} on." : ""), first.Def.Cell, Holds: Sags, Choose: true);

        bool Sags() => ShaftTurns >= first.Breaks && ShaftTurns < first.Breaks + 35 && _customers.Where(c => c.Signed && c.Open && !c.Away && !c.Idles).Sum(WantsNow) * 20 >= MakesNow * 19;
    }

    /// <summary>
    /// Threads that strain hold for some seconds more: that is when cutting one floor off saves the others. It is the smallest one that is enough. As soon as the works can
    /// do it again, whoever was cut off is let on again: nobody should have to remember that.
    /// </summary>
    private Advice? Straining()
    {
        var takes = _customers.Where(c => c.Signed && c.Open && !c.Away && !c.Idles).ToList();
        int wants = takes.Sum(WantsNow);
        if (ThreadsStrain && Sim.Tick - _cutAt is >= 0 and < 6 * 60 && takes.Where(c => c.Spins).Min(c => c.HoldsFor) > 6)
            return new("The threads strain", $"Cut off: now the shaft needs a moment. It makes {ShaftTurns} turns, and has to come back to {takes.Max(c => c.Breaks)}.", takes[0].Def.Cell, Urgent: true);
        if (ThreadsStrain)
        {
            // A shaft that has sagged climbs only if something is left over: so all that can stay on stays, but not more than the works make at this pressure, less a quarter.
            // And it has to be back in time: for each of power that is left over it gains some three turns in ten seconds.
            int left = Math.Max(1, takes.Where(c => c.Spins).Min(c => c.HoldsFor) - 2), lacks = takes.Max(c => c.Breaks) - ShaftTurns;
            int bears = Math.Min(MakesNow * 3 / 4, MakesNow - lacks * 10 / (3 * left));
            // Whoever has a promise, now or within the hour, stays on as long as there is anybody else to cut off: a broken thread costs two crowns, a broken promise fifty.
            var held = takes.Where(IsDue).ToList();
            if (held.Count == takes.Count)
            {
                if (OverSoon(takes, wants) is { } over)
                    return new("The threads strain", $"Hold on! {ShaftTurns} turns are too slow, but the threads last until {over.Def.To}, and then {(takes.Count(c => WishOf(c)!.Def.EndsAt == over.Def.EndsAt) > 1 ? "your promises are" : $"the {Customer(over.Def.Customer).Def.Title.ToLowerInvariant()}'s promise is")} over. Cut nobody off before: that would cost a promise.", Customer(over.Def.Customer).Def.Cell, Urgent: true);
                held.Clear();
            }
            var stay = Enumerable.Range(0, 1 << takes.Count).Select(some => takes.Where((c, i) => (some >> i & 1) != 0 || held.Contains(c)).ToList()).Where(some => some.Count == held.Count || some.Sum(WantsNow) <= bears)
                .MaxBy(some => some.Sum(Worth) + some.Sum(WantsNow))!; // first whoever has a promise, then whoever can still have a good day
            var off = stay.Count < takes.Count ? takes.Except(stay).ToList() : [takes.Except(held).MinBy(c => (Worth(c), WantsNow(c)))!]; // strong enough, and yet it has sagged: one less helps it up
            string who = Words(off.Select(c => "the " + c.Def.Title.ToLowerInvariant())).Replace(" or ", " and ");
            return new("The threads strain", $"{ShaftTurns} turns: under {takes.Max(c => c.Breaks)} the threads hold for {Steam.Customer.Holds} seconds, then they break, and the floor stands for half an hour. {(Pressure < 100 ? "There is hardly any steam. " : wants > MakesNow ? $"At this pressure the works make about {MakesNow} units of power, and they want {wants}. " : "")}"
                + (off.Count == takes.Count && off.Count > 1 ? "There is no time left to try it with fewer. " : "") + $"Cut off {who} until the shaft is fast again.{(off.FirstOrDefault(IsDue) is { } lost ? $" But you have promised the {lost.Def.Title.ToLowerInvariant()} more until {WishOf(lost)!.Def.To}: let them on again as soon as it is." : "")}", off[0].Def.Cell, () => { foreach (var c in off) CutOff(c, true); return Reason.None; }, true, Act: off.Count == 1 ? "Cut it off" : "Cut them off", Holds: () => ThreadsStrain);
        }
        // Just over the red line it may sag again at once, and the card would jump to and fro.
        if (Sim.Tick - _strainedAt is >= 0 and < 5 * 60 && takes.Any(c => c.Spins) && ShaftTurns < takes.Max(c => c.Breaks) + 15)
            return new("The threads strain", $"Just saved: the shaft makes {ShaftTurns} turns, and the threads need {takes.Max(c => c.Breaks)}. Wait a moment.", takes[0].Def.Cell);
        return null;
    }

    /// <summary>
    /// All who still run have a promise: the first of these that is over before the threads break, so that nobody has to be cut off for it. Under its slowest speed a floor's threads go four times as fast,
    /// and the shaft may sink that far on the way: some three turns in ten seconds for each of power that is missing. A few seconds have to be left, for then somebody can be cut off for nothing.
    /// </summary>
    private Wish? OverSoon(List<Customer> takes, int wants)
    {
        if (takes.Select(WishOf).Where(w => w is { State: RushState.On }).MinBy(w => w!.Def.EndsAt) is not { } first) return null;
        double left = (first.Def.EndsAt - Clock.TimeOfDay) / (double)ClockRate, sinks = Math.Max(0, wants - MakesNow) * 0.3;
        return takes.Where(c => c.Spins).All(c => HoldOut(left, ShaftTurns, c.Def.From, c.HoldsFor, sinks)) ? first : null;
    }

    /// <summary>Do threads that hold for so many seconds more hold out for these, on a shaft that is too slow and loses so many turns a second?</summary>
    internal static bool HoldOut(double seconds, int turns, int from, int holds, double sinks)
    {
        double above = turns < from ? 0 : sinks > 0 ? (turns - from) / sinks : seconds;
        return Math.Min(seconds, above) + 4 * Math.Max(0, seconds - above) <= holds - 3;
    }

    /// <summary>Has their day gone on for an hour? Before that "5 % today" reads like a fault, and is only the shaft that comes up to speed.</summary>
    public bool TodaySaysMuch(Customer c) => c.WantedToday > 3600 / ClockRate * StepsASecond * c.Def.Wants;

    /// <summary>What it would cost to cut them off: a promise more than a good day, and a good day more than any power.</summary>
    private int Worth(Customer c) => (IsDue(c) ? 1500 : 0) + (CanBeGood(c) ? 1000 : 0);

    /// <summary>A promise for which the new engine alone is too weak, and the old one still sleeps.</summary>
    private Advice? WakeIt(List<Entity> fires)
    {
        if (WakesFor is { } wakes && Of(SteamDefs.SmallEngine).FirstOrDefault(m => !m.Broken && OpeningAsked(m.Entity!) == 0)?.Entity is { } sleeps && Engines() is var (one1, both))
        {
            // Whoever goes there is away from the fires for a while, and that is just when they have to be full: the player's own shovel helps, at once and in the same breath.
            var low = Alone ? fires.Where(f => CoalOn(f) < 2 && !IsUnfed(f)).ToList() : [];
            return new("Wake the old engine", $"For the {Customer(wakes.Def.Customer).Def.Title.ToLowerInvariant()} the new engine alone is too weak: it makes about {one1} units, and both together {both}. The old one drinks a lot for it, so watch the glass, and let it rest again afterwards."
                + (low.Count > 0 ? $" {Stoker} has to go there, and there is hardly any coal on the {(low.Count > 1 ? "fires" : "fire")}: shovel some in yourself." : ""), sleeps.Cell,
                () => { foreach (var fire in low) Stoke(fire); return SetOpening(sleeps, 1000); }, Act: low.Count > 0 ? "Do both" : "Open its throttle");
        }
        return null;
    }

    /// <summary>What promises that begin within the hour will want on top of now.</summary>
    private int SoonMore => _wishes.Where(w => w.State == RushState.Agreed && Clock.TimeOfDay > w.Def.BeginsAt - 3600).Sum(w => w.Def.Extra);

    /// <summary>Joined now they would soon stand for want of work, for the floor before them stands as well.</summary>
    private bool HasNoWork(Customer c) => LivesOn(c) is { Open: true, Away: false, Idles: true };
    /// <summary>
    /// Is it worth sending for them today? Not for a quarter of an hour before they shut; and not if they stand without work as long as whoever brings it stands as well, or has gone home.
    /// </summary>
    private bool HelpsNow(Customer c) => c.Def.Hours.Any(h => h.From <= Clock.TimeOfDay && h.To - Clock.TimeOfDay > 1200) && !(c.Bare && LivesOn(c) is not { Open: true, Idles: false });
    /// <summary>Does this one live on that one, or on somebody who does?</summary>
    private bool LivesOnToo(Customer c, Customer from) => LivesOn(c) is { } o && (o == from || LivesOnToo(o, from));

    private Advice? LetOnAgain()
    {
        // By hand one may cut off whoever has a promise as well, or forget them. It is said twenty minutes ahead: whoever looks only now and then would otherwise lose the first of the hour.
        if (_customers.FirstOrDefault(c => c.CutOff && c.Open && !c.Away && WishOf(c) is { } w && (w.State == RushState.On || w.State == RushState.Agreed && Clock.TimeOfDay >= w.Def.BeginsAt - 1200) && ShaftTurns >= WellUp(c)) is { } promised)
            return new($"{promised.Def.Title}: cut off, and promised", $"You have promised them more {(WishOf(promised)!.State == RushState.On ? "until" : $"from {WishOf(promised)!.Def.From} to")} {WishOf(promised)!.Def.To}, and they get nothing. The shaft makes {ShaftTurns} turns.", promised.Def.Cell, () => { CutOff(promised, false); return Reason.None; }, Act: "Let them on", Holds: () => promised.CutOff);
        // Over noon nobody pulls at the shaft: whoever was cut off before can be joined again, if the works can carry all of them afterwards.
        if (!_customers.Any(c => c.Open && !c.Away) && _customers.Where(c => c.Signed && !c.Away && c.CutOff && c.Def.Hours.Any(h => h.From > Clock.TimeOfDay)).MinBy(c => (!CanBeGood(c), WantsNow(c))) is { } noon
            && _customers.Where(c => c.Signed && !c.Away && (!c.CutOff || c == noon) && c.Def.Hours.Any(h => h.From > Clock.TimeOfDay)).Sum(WantsNow) <= Makes)
            return new($"Let them on again: {noon.Def.Title}", "It is noon and nobody pulls at the shaft. Joined now, they begin with the others.", noon.Def.Cell, () => { CutOff(noon, false); return Reason.None; }, Act: "Let them on", Holds: () => noon.CutOff);
        // Whoever stands for want of work takes nothing. But with a promise still to come today the works keep what that leaves: letting in others for it broke more promises than it helped.
        bool free = _wishes.All(w => w.State is not (RushState.Agreed or RushState.On));
        int wants = _customers.Where(c => c.Signed && c.Open && !c.Away && !c.CutOff && !(free && c.Bare)).Sum(WantsNow);
        // Nor just before a promise for which they would have to go again.
        int soon = SoonMore;
        if (_customers.Where(c => HelpsNow(c) && (soon == 0 || wants + soon + WantsNow(c) <= Makes) && ShaftTurns >= WellUp(c) && c.Signed && c.Open && !c.Away && c.CutOff && wants + WantsNow(c) <= MakesNow).MinBy(c => (HasNoWork(c), !CanBeGood(c), WantsNow(c))) is not { } back) return null;
        // With work again they would pull as well: if that is too much they wait until there is power for them too.
        var waits = _customers.Where(c => free && c.Bare && !c.CutOff && c.Signed && c.Open && !c.Away && LivesOnToo(c, back) && wants + WantsNow(back) + WantsNow(c) > MakesNow).ToList();
        return new($"Let them on again: {back.Def.Title}", waits.Count == 0 ? $"The shaft makes {ShaftTurns} turns and has speed to spare. One after the other, and no more than it bears."
            : $"The {waits[0].Def.Title.ToLowerInvariant()} stands for want of {waits[0].Def.Stuff} and takes nothing. Let the {back.Def.Title.ToLowerInvariant()} work in its place; {(LivesOn(waits[0])!.Def.Hours.Any(h => h.From <= Clock.TimeOfDay && h.To - Clock.TimeOfDay > 2700) ? "it comes back when there is power for both" : $"no {waits[0].Def.Stuff} can reach it any more today, so it stays off until tomorrow")}.", back.Def.Cell,
            () => { CutOff(back, false); foreach (var c in waits) CutOff(c, true); return Reason.None; }, Act: waits.Count > 0 ? "Swap them" : "Let them on", Holds: () => back.CutOff);
    }

    /// <summary>Too little pressure to drive even the pump; and until there is clearly enough again, or the card would change with every breath of the needle.</summary>
    private bool IsFaint() => _faint = Pressure < (_faint ? 130 : 100);
    private bool IsHigh() => _high = Pressure > HighNeedle - (_high ? 25 : 0);
    private bool _faint, _high, _wide;

    /// <summary>A damper that nobody holds and that is not all the way open. While the pump gives all it has it waits for two fifths of a glass, or two cards would undo each other; but not on a needle that cannot drive the pump.</summary>
    private Advice? WideOpen(List<Entity> fires, int level) => (level >= 250 && (IsFaint() || OpeningOf("pump") < 1000 || fires.Count < 2) || level >= 400) && fires.FirstOrDefault(f => OpeningAsked(f) < 1000 && Sim.Machines.Of(f) is { Node: not null } m && HolderOf(m) == null) is { } fire
        ? new("Open the damper", $"{(RushIsNear ? "You have promised more power, and that takes a full fire. " : "More air, more fire. ")}Click the firebox{(IsUp(fire.Cell) ? " upstairs" : "")} and open it all the way.", fire.Cell, () => SetOpening(fire, 1000)) : null;

    /// <summary>The question with both answers on it: whoever has read it need not look for the buttons on another card, which slides down while this one grows.</summary>
    private Advice Asks(Wish wish) =>
        new($"Yes or no: {Customer(wish.Def.Customer).Def.Title.ToLowerInvariant()}", $"{Capital(Story(wish.Def))}\n{SumOf(wish, brief: Day > 1)}{(wish.Def.Wins && !Done ? " The level is won with this." : Day == 1 ? " A no costs nothing." : "")}", Customer(wish.Def.Customer).Def.Cell,
            Holds: () => wish.State == RushState.Asked, Or: [new("Yes", () => Answer(Customer(wish.Def.Customer), true)), new("No", () => Answer(Customer(wish.Def.Customer), false))]);

    /// <summary>What has happened, without the last sentence, which says how much they want and for what: the sum says that more exactly.</summary>
    private static string Story(RushDef rush) => rush.Why.LastIndexOf(". ", StringComparison.Ordinal) is > 0 and var end ? rush.Why[..(end + 1)] : rush.Why;

    /// <summary>What a wish comes to, together with all the others at that hour: when and for how much, who else has been promised something then, and whether it can be done.</summary>
    /// <param name="brief">Without what somebody knows after the first day.</param>
    public string SumOf(Wish wish, bool brief = false)
    {
        int all = PeakWith(wish), carried = Carries(wish);
        var (rush, usual) = Brings(wish);
        string able = all > CouldMake
            ? carried >= (wish.Def.EndsAt - wish.Def.BeginsAt) / 60 ? "full boilers carry the rest."
                : (OrBuy(wish, all), carried) switch
                {
                    ({ Length: > 0 } buy, 0) => $"too much.{buy}",
                    ({ Length: > 0 } buy, _) => $"full boilers last {Span(carried)}.{buy}",
                    (_, 0) => "somebody goes short.",
                    _ => $"full boilers last {Span(carried)}, then somebody goes short.",
                }
            : all * 10 > CouldMake * 9 ? "only just, with a fast shaft." : "that can be done.";
        return $"{wish.Def.From} to {wish.Def.To}: {wish.Def.Extra} units more, {rush:0} crowns, not the usual {usual:0}{(brief ? "" : ", if nine tenths of the power arrive")}.{SameHours(wish)}\nEverybody together: {all} units. You make {CouldMake}: {able}";
    }

    /// <summary>
    /// What would change it: by name, if the purse can pay for it. Bought half an hour before it begins, a boiler still helped as well as one bought an hour before, and ten minutes before no more;
    /// and who has begun to read of it does not see it vanish.
    /// </summary>
    private string OrBuy(Wish wish, int all)
    {
        var enough = Clock.TimeOfDay >= wish.Def.BeginsAt - 1800 ? null : Shop.Where(s => GivesPower(s) && CostOf(s) <= Purse.Free && WouldMake(s) >= all).MinBy(CostOf);
        return enough != null ? $" {Capital(enough.Said)} at once ({CostOf(enough)}) would be enough." : "";
    }

    /// <summary>Two promises for the same hours are more than two promises: said by name and with the hours they share, for the numbers alone do not tell it.</summary>
    private string SameHours(Wish wish) => string.Concat(_wishes
        .Where(w => w != wish && w.State is RushState.Agreed or RushState.On && w.Def.BeginsAt < wish.Def.EndsAt && w.Def.EndsAt > wish.Def.BeginsAt)
        .Select(w => (Late: w.Def.BeginsAt > wish.Def.BeginsAt, Early: w.Def.EndsAt < wish.Def.EndsAt, w.Def, Who: "the " + Customer(w.Def.Customer).Def.Title.ToLowerInvariant()))
        .Select(o => o switch
        {
            (true, true, _, _) => $"\nFrom {o.Def.From} to {o.Def.To} you have promised {o.Who} more too.",
            (true, false, _, _) => $"\nFrom {o.Def.From} on you have promised {o.Who} more too.",
            (false, true, _, _) => $"\nUntil {o.Def.To} you have promised {o.Who} more too.",
            _ => $"\nYou have promised {o.Who} more all that time.",
        }));

    /// <summary>"1 crown", "2 crowns".</summary>
    private static string CrownsOf(int crowns) => crowns == 1 ? "1 crown" : $"{crowns} crowns";

    /// <summary>What a wish is worth if it is kept, and what they would pay in that time anyway, in crowns.</summary>
    public (double Rush, double Usual) Brings(Wish wish)
    {
        var c = Customer(wish.Def.Customer);
        double usual = c.CrownsAnHour * (wish.Def.EndsAt - wish.Def.BeginsAt) / 3600;
        return (usual * (c.Def.Wants + wish.Def.Extra) / c.Def.Wants * wish.Def.Pays, usual);
    }

    /// <summary>
    /// For how many minutes the works carry the load of a wish before the first customers get less than they want, or 0 if the shaft cannot be fast when it begins, for they want nearly all there is already in the hour before.
    /// </summary>
    public int Carries(Wish wish) => PeakWith(wish) * 10 > CouldMake * 9 && MostWanted(wish.Def.BeginsAt - 3600, wish.Def.BeginsAt, null) * 100 > CouldMake * 92 ? 0 : Lasts(PeakWith(wish));

    /// <summary>
    /// For how many minutes full boilers and fast wheels give so many units, although for good the works give only nine tenths of what they make at their best. Measured in works that were well kept until the order began: with one fire and 14 units 18 last 44 minutes and 22 last 26;
    /// with two and 32, 36 last 70, 42 last 40 and 50 last 24; with the tall engine, its wheel and 50 units, 56 last 156, 60 last 112 and 72 last 58.
    /// </summary>
    public int Lasts(int units)
    {
        int over = units * 10 - CouldMake * 9;
        return over <= 0 ? int.MaxValue : Held / over;
    }

    /// <summary>What full boilers and fast wheels hold, in tenths of a unit and minutes.</summary>
    private int Held => 2600 * Fires + (Of(LargeMachines.Upright).Any(Runs) ? 8200 : 0);

    private static string Span(int minutes) => minutes switch { < 25 => $"{Math.Max(5, minutes / 5 * 5)} minutes", < 40 => "half an hour", < 53 => "three quarters of an hour", < 75 => "an hour", _ => $"{(minutes + 15) / 30 * 0.5:0.#} hours" };

    /// <summary>Does today still count for them, and can it still become one of the good days that the level asks for?</summary>
    private static bool CanBeGood(Customer c) => !c.Late && (c.GoodDay || c.WantedToday == 0);

    /// <summary>A new engine's wheel stands still, and joined to a shaft that turns it takes the speed away: said before its shaft is put down.</summary>
    private string Drags(PieceDef next) => next.Thing == "shaft" && _customers.Any(c => c.Spins) ? $" Its wheel stands still and will drag the line shaft down: wait until {(Clock.TimeOfDay < 12 * 3600 ? "noon" : $"they shut at {_customers.Where(c => c.Spins).Max(c => c.Def.Hours[^1].To) / 3600}:00")}, or the threads break." : "";

    /// <summary>
    /// The valve of the boiler upstairs, once that has steam of its own: a cold one would take the steam of the other. A cold pipe strains its joint,
    /// so it waits until that is warm; but if the cellar has no steam left to pump with, it is opened a quarter all the same.
    /// </summary>
    private Advice? OpenUpper(bool needed)
    {
        if (!UpperIsReady || Mains.FirstOrDefault(v => v != Find("main") && OpeningAsked(v) < 1000) is not { } valve) return null;
        if (InCare(valve) || Ails().Any(a => a.Thing == valve && a.Fault.Name == Joint)) return null; // it is shut to be tightened
        bool warm = Sim.Machines.Faults.Warmth(valve) >= 1000;
        if (!warm && (!needed || OpeningAsked(valve) > 0)) return null;
        return new($"Open the {ValveName(valve)}", $"The boiler up there has {UpperPressure / 100.0:0.0} bar of its own, and its valve is {(OpeningAsked(valve) == 0 ? "still shut" : "only a little open")}. "
            + (warm ? "Open it, and both work together." : "All its steam blows away unused. The pipe is cold: a quarter first, and all the way when it is warm."), valve.Cell, () => SetOpening(valve, warm ? 1000 : 250));
    }

    private Advice? OpenMain(bool started)
    {
        if (Find("main") is not { } main) return null;
        // The boiler upstairs has a main valve of its own. It is shut only to tighten a joint, and is not to be forgotten then.
        if (started && OpeningOf("main") >= 1000 && OpenUpper(false) is { } upper) return upper;
        if (OpeningOf("main") >= 1000) return null;
        if (Sim.Machines.Faults.Warmth(main) >= 1000) return new(OpeningAsked(main) == 0 ? "Open the main valve" : "Main valve: all the way", "The pipe is warm: now it can have all the steam.", main.Cell, Opens("main", 1000));
        if (OpeningOf("main") == 0)
            return new("Open the main valve", (started ? "" : "There is steam enough, and behind the valve the engine is waiting. ") + "The pipe is cold: whoever is patient opens it a quarter first, and all the way when it is warm.", main.Cell, Opens("main", 250));
        return started ? null : new("The pipe warms", "The first steam is on its way to the engine. Its wheel is heavy: it takes a moment to turn.", main.Cell);
    }

    /// <summary>Everybody who works has all they want, and no promise is near. A needle that is enough for that is not worth a word, however low; before a promise it has to be higher, unless the shaft makes all its turns: that is where the steam is, then.</summary>
    private bool AllContent => (!RushIsNear || ShaftTurns >= FullSpeed) && Pressure >= 120 && _customers.Where(c => c.Signed && c.Open && !c.Away).All(c => c.Service == Service.Well);

    /// <summary>Everything is open and still the needle is low. There is not always something to click: then at least why, and what not to do.</summary>
    private Advice LowNeedle()
    {
        bool Low() => Pressure < GoodNeedle + 10 && !AllContent && _customers.Any(c => c.Open && !c.Away);
        const string title = "The needle is low";
        string bar = $"{Pressure / 100.0:0.0} bar, and the engines run best from two on. ";
        if (Of("firebox").FirstOrDefault(f => !f.Broken && !IsUnfed(f.Entity!) && CoalOn(f.Entity!) == 0) is { Entity: { } empty })
            return new(title, bar + $"There is no coal in {(Of("firebox").Skip(1).Any() ? "one of the fires" : "the fire")}: "
                + (Errands.Count > 0 ? "whoever stokes is on another errand. Give no other until the needle climbs." : "somebody is on the way with some."), empty.Cell, Holds: Low);
        int wants = _customers.Where(c => c.Open && !c.Away && !c.Idles).Sum(WantsNow);
        return wants > Makes
            ? new(title, bar + $"They want {wants} units of power, and the works make about {Makes}. {(_wishes.Where(w => w.State == RushState.On).MaxBy(w => w.Def.EndsAt) is { } runs && LastsUntil(null, runs.Def.EndsAt).Comes >= Nearly ? $"It will be close, but it can last until {runs.Def.To}: coal on the fires, and the dampers wide." : _customers.Any(c => c.Open && !c.Away && !c.Idles && WishOf(c) is not { State: RushState.On }) ? "The needle will go on falling until somebody shuts, or is cut off." : "Nobody is left who could do without, so it stays low until the promise is over: keep coal on the fires and the dampers wide.")}", Find("boiler")?.Cell, Holds: Low, Choose: _customers.Any(c => c.Open && !c.Away && !c.Idles && WishOf(c) is not { State: RushState.On }))
            : new(title, bar + $"The damper is open and the works can do it: now it needs time.{(_workers.Count == 1 ? $" Send {Stoker} nowhere else until the needle climbs." : "")}", Find("boiler")?.Cell, Holds: Low);
    }

    /// <summary>One pair of hands for everything.</summary>
    private bool Alone => _workers.Count == 1;

    /// <summary>Those who get too little just now, once their day has gone on for some seconds.</summary>
    private List<Customer> GoShort => _customers.Where(c => c is { Signed: true, Open: true, Away: false, Idles: false } && c.Share < Steam.Customer.Enough && c.WantedToday > 10 * StepsASecond * c.Def.Wants).ToList();

    /// <summary>Nine tenths of a promise are enough; a little more than that, in thousandths, is what may be said to last.</summary>
    private const int Nearly = 910;

    /// <summary>A promise runs, and more is wanted than the works make: who could do without so that it is kept.</summary>
    private Advice? PromiseInDanger()
    {
        if (!Rushes) return null;
        // Also what begins within the hour, while another promise runs already: at 15:00 it is the first of two that seems easy.
        var due = _wishes.Where(w => w.State == RushState.On || w.State == RushState.Agreed && Clock.TimeOfDay > w.Def.BeginsAt - 3600).ToList();
        var soon = due.Where(w => w.State == RushState.Agreed).MaxBy(w => w.Def.BeginsAt);
        var on = due.MaxBy(w => w.Def.EndsAt)!;
        int now = _customers.Where(c => c.Open && !c.Away && !c.Idles).Sum(WantsNow), wants = now + due.Where(w => w.State == RushState.Agreed).Sum(w => w.Def.Extra), makes = Makes;
        if (wants <= makes) return null;
        // Not only when somebody goes short already: by then boilers and wheels are empty, and it is too late for the choice. But not for nothing either: nine tenths are promised,
        // and a reserve that ends a while before the promise does may still be enough for that.
        long ends = on.Def.EndsAt;
        var (lasts, comes, _) = LastsUntil(null, ends);
        if (GoShort.Count == 0 && lasts >= ends - (ends - on.Def.BeginsAt) / 12) return null;
        // While a promise runs nothing can be built in time. One of the others does without: who, is not for the card to say. One whose own supply is cut off soon stands by itself,
        // and one who would have to come back at once, for yarn is short already, stays.
        bool Needed(Customer c) => StarvesIn(c) is var dry && dry <= 24 && dry < (ends - Clock.TimeOfDay) / ClockRate;
        var ways = _customers.Where(c => c.Signed && c.Open && !c.Away && !c.Idles && !due.Contains(WishOf(c)!) && LivesOn(c) is not { CutOff: true } && !Needed(c)).Select(c => (Who: c, Goes: LastsUntil(c, ends)))
            .OrderBy(w => (-Math.Min(w.Goes.Comes, 940), WantsNow(w.Who))).Take(3).ToList();
        if (ways.Count == 0) return null;
        // Where every answer takes a floor with a promise along, unless somebody comes back to it in time, it is asked only if it has to be; and one such answer alone is no question.
        if (ways.All(w => w.Goes.Starves) && (ways.Count == 1 || comes >= 950 || ways.All(w => LastsUntil(w.Who, ends, true).Comes <= comes + 10))) return null;
        bool only = ways.Count == 1; // one answer is no question: then the card says it
        string Till(long till) => till >= ends ? "to the end" : $"until {ScenarioTime(till)}";
        return new($"{Customer(on.Def.Customer).Def.Title}: your promise", $"{(soon != null ? $"From {soon.Def.From} to {on.Def.To}" : $"Until {on.Def.To}")} they want {wants} units, and the works make {makes}. {(GoShort.Count > 0 ? "Already it is not enough." : lasts <= Clock.TimeOfDay + 900 ? "Boilers and wheels hold next to nothing any more." : $"What the boilers hold lasts {Till(lasts)}.")} "
            + $"{(only ? $"Only the {ways[0].Who.Def.Title.ToLowerInvariant()} can do without now" : "Who does without")}{(ways.Any(w => CanBeGood(w.Who)) ? ", and loses their good day" : "")}{(only ? "." : "?")}{(ways.All(w => w.Goes.Sags <= Clock.TimeOfDay + 900) ? " The more units go, the sooner the needle climbs again." : "")}{string.Concat(ways.Select(w => $"\n{Short(w.Who)}, {WantsNow(w.Who)} units{(w.Goes.Sags <= Clock.TimeOfDay + 900 ? "" : $": {(w.Goes.Sags < ends && w.Goes.Comes >= Nearly ? $"{Till(w.Goes.Sags)}, then it will be close" : Till(w.Goes.Sags))}")}.{StarvesWhom(w.Who)}"))}",
            ways[0].Who.Def.Cell, Cut(ways[0].Who), only, "Cut them off", Holds: () => on.State == RushState.On && !ways.Any(w => w.Who.CutOff), Or: only ? null : ways.Select(w => new Choice(Short(w.Who), Cut(w.Who))).ToList());
        Func<Reason> Cut(Customer c) => () => { CutOff(c, true); return Reason.None; };
    }

    /// <summary>Somebody goes short: why, and what there is to do about it.</summary>
    private Advice Short(List<Customer> less)
    {
        int wants = _customers.Where(c => c.Open && !c.Away && !c.CutOff).Sum(WantsNow), makes = Makes;
        string who = less.Count == 1 ? less[0].Def.Title : $"{less.Count} customers", title = $"{who}: not enough";
        if (wants <= makes)
            return new(title, Pressure < 200 ? $"The works could do it, but the needle is too low: {Pressure / 100.0:0.0} bar. Coal, a wide damper, and patience." : "The works can do it, but the shaft has lost speed. It has to be brought up again.", less[0].Def.Cell);
        // Which of the two is it? A new engine for which one fire boils too little is helped by a boiler, not by another engine.
        bool steam = Modern.Where(Runs).Sum(Drinks) is > 0 and var drink && FireBoils * Fires < drink;
        var helps = Shop.Where(s => s.Name.Split('_')[0] is "engine" or "boiler" or "heater").OrderByDescending(s => steam && s.Name.StartsWith("boiler", StringComparison.Ordinal)).ToList();
        if (steam) title = "Too little steam for everybody";
        string why = $"They want {wants} units of power, and the works make about {makes}. " + (steam ? "The new engine could do more, but one fire boils too little for it. " : "The shaft loses speed for all of them. ");
        if (steam && NoPlace() is { Length: > 0 } full) return new(title, why + full + " Until then you can cut somebody off.", less[0].Def.Cell, Choose: true);
        if (helps.Count == 0) return new(title, why + "Cut one of them off for a while, or wait until somebody shuts.", less[0].Def.Cell, Choose: true);
        return helps.FirstOrDefault(s => CostOf(s) <= Purse.Free) is { } pays
            ? new(title, why + $"You can pay for {pays.Said}; or cut somebody off for a while.", pays.Pieces[0].Corners[0], () => Place(pays), Act: "Show the places", Buys: pays)
            : new(title, why + $"{Capital(helps[0].Said)} would help, for {CostOf(helps[0])} crowns. Until then you can cut somebody off.", less[0].Def.Cell, Choose: true);
    }

    /// <summary>What to think about for tomorrow, for the page of the day: what was short today, or what is new.</summary>
    public string Question()
    {
        // Half a machine earns nothing: whatever else there is to think about, this comes first.
        if (Sets.FirstOrDefault(s => IsOpen(s) && IsBegun(s)) is { } begun)
            return $"{begun.Title}: not finished. Still missing: {Words(begun.Pieces.Where(p => Missing(p).Count > 0).Select(p => $"the {SteamDefs.Title(p.Thing)}")).Replace(" or ", " and ")}, {CostOf(begun)} crowns."
                + (CostOf(begun) <= Purse.Free ? "" : OnCredit(begun) ? " That may be done on credit." : $" The purse has {Purse.Free}.");
        if (_workers.Count == 1 && FireUpstairs != null) return $"Two fires on two floors, and only {Stoker} to feed them: one goes out while the other is fed. {Helper} would take the upper one, for {Level.Wage:0.#} crowns a day.";
        if (_workers.Count == 1 && Level.SecondIsUp && Page.Notes.Any(n => n.Contains("A fire has burnt down") && n.Contains(WithTheOil))) return $"A fire went out today: {Stoker} was {WithTheOil}, and nobody stoked. {Helper} would see to the engines, for {Level.Wage:0.#} crowns a day.";
        if (_workers.Count == 1 && Page.Notes.Any(n => n.Contains("A fire has burnt down") && n.Contains(OnAnErrand))) return $"A fire went out today while {Stoker} was {OnAnErrand}. What could have waited until there was fresh coal on?";
        if (!Done && DaysToOrder > 0 && _customers.All(c => c.GoodDay))
            return "All of them are content, and that is how it should run. " + (OrderWants > CouldMake ? $"But the great order is still to come. What could give {OrderWants - CouldMake} units more?{WhatIsShort()}{InTheWay()}" : "Will it be enough for the great order?");
        if (Done && _customers.All(c => !c.Signed || c.GoodDay)) return "All of them are content. How long can you keep it so, and what is left over at the end of a day?";
        // Who has missed the great order once needs to know why more than anything else.
        if (!Done && Level.Order != null && Day >= OrderOn && OrderWants > CouldMake && WhatIsShort() + InTheWay() is { Length: > 0 } way) return $"The great order wants {OrderWants} units, and the works make about {CouldMake}.{way}";
        if (!Done && Level.Order != null && DayOfRushes(Day) == OrderOn && OrderWants > CouldMake && !Shop.Any(GivesPower))
            return $"The works make about {CouldMake}{(RoomForMore() is { Length: > 0 } room ? $".{room} Or who" : ", and more does not fit into the house. Who")} of the others could do without for those two hours, and when do you have to tell them?";
        if (_customers.Where(c => c.Signed && !c.Late && !c.GoodDay && c.WantedToday > 0).MinBy(c => c.GotToday * 1000 / c.WantedToday) is { } worst)
        {
            if (Done && OrderIsKept) return $"{worst.Def.Title}: only {worst.GotToday * 100 / worst.WantedToday} % today, and with that the great order was kept. Can the works do it next time without anybody going short?";
            return Peak() > Makes
                ? $"{worst.Def.Title}: only {worst.GotToday * 100 / worst.WantedToday} % of what they wanted. Together they want {Peak()} at the busiest hour, and the works make about {Makes}. More fire, or less waste?"
                : $"{worst.Def.Title}: {worst.GotToday * 100 / worst.WantedToday} %, and 95 make a good day. When did they go short, and was it worth it?";
        }
        if (_customers.FirstOrDefault(IsOffered) is { } next) return $"{next.Def.Title}: they would like to sign. Is there power enough for them?";
        return Shop.FirstOrDefault() is { } set ? $"{set.Title}, {CostOf(set)} crowns: is it worth it?" : "Can tomorrow do with less coal?";
    }

    /// <summary>An engine that runs on another floor than the first fire.</summary>
    private Entity? EngineUpstairs => Modern.Where(Runs).Concat(Of(SteamDefs.SmallEngine)).FirstOrDefault(m => !m.Broken && m.Entity!.Cell.Y >= Level.Storey)?.Entity;

    /// <summary>The fire under a boiler that stands on another floor than the first.</summary>
    private Entity? FireUpstairs => !Level.SecondIsUp ? null : Of("firebox").Select(f => (f.Broken, Entity: f.Entity!)).FirstOrDefault(f => !f.Broken && f.Entity.Cell.Y >= Level.Storey && !IsUnfed(f.Entity) && World.Entities.At(f.Entity.Cell + Int3.Up).Any(e => e.Def.Name == "boiler")).Entity;

    /// <summary>Units of steam that one fire boils in a step.</summary>
    private const int FireBoils = 10;

    /// <summary>Fires with a boiler on them; one that is still being built boils nothing.</summary>
    private int Fires => Of("firebox").Count(m => !m.Broken && !IsUnfed(m.Entity!) && World.Entities.At(m.Entity!.Cell + Int3.Up).Any(e => e.Def.Name == "boiler"));
    /// <summary>Units of steam that one of them takes in a step, at good pressure.</summary>
    private static int Drinks(Machine engine) => engine.Entity!.Def.Name == LargeMachines.Upright ? SteamDefs.TallDrinks : SteamDefs.NewDrinks;
    /// <summary>The engines that make five of power out of three of steam: the new one and the tall one.</summary>
    public IEnumerable<Machine> Modern => Of(SteamDefs.NewEngine).Concat(Of(LargeMachines.Upright));
    /// <summary>Has it turned under steam? One without pipe or shaft is no help yet, and nobody is to be signed for its sake.</summary>
    private static bool Runs(Machine engine) => !engine.Broken && (engine.Entity!.Get(Unproved) is { Kind: EntityValueKind.Bool } state ? !state.AsBool : engine.Node is { TotalCycles: > 300 });

    /// <summary>About how much power the works can give all day, in the units that customers want.</summary>
    public int Makes => MakesWith(Fires, Of(SteamDefs.Heater).Any(m => !m.Broken) && Of(SteamDefs.SmallEngine).Any(m => m is { Broken: false, Node.Opening: > 0 }), Modern.Where(Runs).Sum(Drinks));
    /// <summary>The same with every engine awake: for a great hour also one that rests is counted, or the goal would seem further away because somebody saves steam.</summary>
    public int CouldMake => MakesWith(Fires, Of(SteamDefs.Heater).Any(m => !m.Broken) && Of(SteamDefs.SmallEngine).Any(m => !m.Broken), Modern.Where(Runs).Sum(Drinks));
    /// <summary>And with a set of the shop built.</summary>
    public int WouldMake(SetDef set)
    {
        int More(string thing) => set.Pieces.Where(p => p.Thing == thing).Sum(p => Missing(p).Count);
        return MakesWith(Fires + More("firebox"), Of(SteamDefs.SmallEngine).Any(m => !m.Broken) && (More(SteamDefs.Heater) > 0 || Of(SteamDefs.Heater).Any(m => !m.Broken)),
            Modern.Where(Runs).Sum(Drinks) + More(SteamDefs.NewEngine) * SteamDefs.NewDrinks + More(LargeMachines.Upright) * SteamDefs.TallDrinks);
    }

    private int MakesWith(int fires, bool heater, int drinks)
    {
        int steam = FireBoils * fires * (heater ? 6 : 5) / 5, modern = Math.Min(steam, drinks);
        return modern * 5 / 3 + (Of(SteamDefs.SmallEngine).Any(m => !m.Broken) ? Math.Min(steam - modern, SteamDefs.OldDrinks) : 0);
    }

    /// <summary>
    /// The same as the needle stands now. Measured on whole sets of floors, as the shaft carried them or not: the old engine carries 9 at 1.5 bar, 11 at 1.8
    /// and all its 14 from 2.2 on, the new one 14, 18 and 24. (The gauge is on the boiler: some of it is lost in the pipe on the way.)
    /// </summary>
    public int MakesNow
    {
        get
        {
            int engines = Of(SteamDefs.SmallEngine).Where(m => m is { Broken: false, Node.Opening: > 0 }).Sum(_ => SteamDefs.OldDrinks) + Modern.Where(m => m.Node!.Opening > 0 && Runs(m)).Sum(m => Drinks(m) * 5 / 3);
            return Math.Min(Makes, engines * Math.Clamp(Pressure - 35, 0, 185) / 185);
        }
    }

    /// <summary>What those who have signed want at the busiest hour of the day, with one more if asked.</summary>
    public int Peak(Customer? more = null) => Enumerable.Range(0, 24).Max(hour => _customers.Where(c => (c.Signed || c == more) && c.Def.OpenAt(hour * 3600 + 1800)).Sum(c => c.Def.Wants));
    private bool HasRoom(Customer c) => Peak(c) <= Makes;

    /// <summary>What all want together at the worst moment of a wish, with what else has been promised for then.</summary>
    public int PeakWith(Wish wish) => MostWanted(wish.Def.BeginsAt, wish.Def.EndsAt, wish);

    private int MostWanted(long from, long to, Wish? wish)
    {
        int most = 0;
        for (long at = from; at < to; at += 900)
            most = Math.Max(most, _customers.Where(c => c.Signed && c.Def.OpenAt(at)).Sum(c => c.Def.Wants)
                + _wishes.Where(w => (w == wish || w.State is RushState.Agreed or RushState.On) && w.Def.BeginsAt <= at && at < w.Def.EndsAt).Sum(w => w.Def.Extra));
        return most;
    }

    /// <summary>What the modern engines give alone, and what all give together; the same where the modern ones can drink all the steam there is, for then the old one only takes it away from them.</summary>
    private (int Alone, int Together) Engines()
    {
        int steam = FireBoils * Fires, drink = Modern.Where(Runs).Sum(Drinks), alone = Math.Min(steam, drink) * 5 / 3;
        if (Of(SteamDefs.Heater).Any(m => !m.Broken)) steam = steam * 6 / 5;
        return (alone, alone + (drink > 0 && Of(SteamDefs.SmallEngine).Any(m => !m.Broken) ? Math.Clamp(steam - drink, 0, SteamDefs.OldDrinks) : 0));
    }

    /// <summary>A promise that runs or is about to, and for which the modern engines alone are too few: the one hour for which it pays to wake the old one.</summary>
    private Wish? WakesFor => Engines() is var (alone, together) && together > alone
        ? _wishes.FirstOrDefault(w => (w.State == RushState.On || w.State == RushState.Agreed && Clock.TimeOfDay > w.Def.BeginsAt - 2400) && PeakWith(w) > alone) : null;

    private Advice? LetRest() => Rests() is not { } old ? null
        : GreatThirst ? new("Let the old engine rest", $"The great order begins at {Level.Rushes.Where(r => r.Wins).MinBy(r => r.BeginsAt)!.From}, and the glass shows {WaterLevel / 10} %. Then both engines drink more than the pump brings, and live on what is in the boiler. Let the old one rest until then: the new one can do it alone.",
            old.Cell, () => SetOpening(old, 0), Act: "Shut its throttle")
        : new("Let the old engine rest", (WaterLevel < 300 ? $"The glass shows {WaterLevel / 10} %, and the old engine drinks the most for what it gives. The new one can do it alone now: shut the throttle of the old one."
                : "The new one turns the shaft alone, and makes two thirds more of the steam. Shut the throttle of the old one: that saves coal, and the glass stays full.")
            + (Engines() is var (few, all) && all > few && !Done && OrderWants > few ? $" For the great order you wake it again: {all} units with it, {few} without."
                : Of(SteamDefs.Heater).Any() ? " The heater on top of it then has nothing to warm with: take it down, and its price comes back." : ""), old.Cell, () => SetOpening(old, 0), Act: "Shut its throttle");

    /// <summary>The day on which the player has opened the old engine's throttle again: they have their reasons, and are not told to shut it until the next morning.</summary>
    private int _wokenOn = -1;

    /// <summary>The great order is still to come today, and the boiler is too empty for it. That is worth saying also to somebody who has opened the throttle on purpose.</summary>
    private bool GreatThirst => !Done && Level.Order != null && IsGreat(Day) && WaterLevel < 450 && Clock.TimeOfDay < Level.Rushes.Where(r => r.Wins).Min(r => r.BeginsAt) && Clock.TimeOfDay > 7 * 3600;

    /// <summary>An old engine that only drinks steam, because a new one can do it all alone.</summary>
    private Entity? Rests() => Modern.Any(Runs) && Peak() <= SteamDefs.NewDrinks * 5 / 3 && WakesFor == null && (_wokenOn != Day || GreatThirst)
        ? Of(SteamDefs.SmallEngine).FirstOrDefault(m => !m.Broken && OpeningAsked(m.Entity!) > 0)?.Entity : null;

    /// <summary>The first time a fault is to be heard it is taught: what to listen for, and where. Whoever has cured one is only told its name.</summary>
    private Advice? AboutFaults()
    {
        // It can no longer be heard long before it is done: steam let in by then would send whoever tightens it away, and it would hiss again within hours.
        if (Mains.FirstOrDefault(InCare) is { } mended) return new("The joint is being tightened", Alone ? "Nobody stokes meanwhile: keep an eye on the needle." : "Leave the valves shut until it is done.", mended.Cell);
        foreach (var (thing, fault) in Ails())
        {
            bool known = Cured(fault.Name) > 0, seen = fault.Stage >= FaultStage.Seen;
            if (IsHushed(fault.Name)) continue;
            if (InCare(thing)) return new(fault.Name == Joint ? "The joint is being tightened" : "The bearing is being oiled", StokesFirst(thing, fault.Name) ? $"First {Stoker} puts on fresh coal: the way up and down takes longer than what lies there burns." : Alone ? "Nobody stokes meanwhile: keep an eye on the needle." : "A moment.", thing.Cell);
            // Whoever is alone with two fires lets both burn down while they oil. It can wait for the next hour in which few want power, unless that hour never comes or it would smoke in three hours or less: later than that a promise may be running, and then nobody can leave at all.
            if (fault.Name == Bearing && fault.Value < fault.Def.SeenAt - 180 && Alone && Fires > 1 && !Quiet && _customers.Any(c => c.Open && !c.Away) && Clock.TimeOfDay < 17 * 3600) continue;
            // Nor shortly before a promise or while it runs: whoever oils does not stoke, and the fires would go out just when the needle has to be high.
            if (fault.Name == Bearing && !seen && NobodyCanLeave) continue;
            // Nor on a needle that hardly drives the pump any more: the fires cannot spare anybody.
            if (fault.Name == Bearing && !seen && Alone && Pressure < 120) continue;
            // Coal first: whoever goes up with the can while a fire is out comes back to two.
            if (fault.Name == Bearing && !seen && Alone && Of("firebox").Any(f => !f.Broken && !IsUnfed(f.Entity!) && f.Node!.Opening > Embers && CoalOn(f.Entity!) == 0)) continue;
            if (fault.Name == Bearing)
                return new(known ? $"The {SteamDefs.Title(thing.Def.Name)}'s bearing is dry again" : fault.Value < 450 ? "A chirp: do you hear it?" : "A squeal: do you hear it?", (known ? "" : $"A {(fault.Value < 450 ? "chirp, once in every turn" : "squeal without end")}: a bearing of the {SteamDefs.Title(thing.Def.Name)} has run dry. Click the engine to put your ear to it. ") + (seen ? "It smokes already, and will seize. Oil it now." : "It wants oil, and can be oiled while it turns." + (Alone ? $" {Stoker} has to go {(Level.SecondIsUp ? "up" : "down")} to it, and nobody stokes meanwhile{(Level.SecondIsUp ? ": first come two scuttles of coal" : "")}." : "")),
                        thing.Cell, () => Care(thing, Bearing), seen, Act: "Oil it");
            if (fault.Name != Joint) continue;
            bool idle = Quiet, bad = fault.Value > 800;
            string what = known ? $"The joint behind the {ValveName(thing)} leaks again." : $"A thin hiss that does not stop: the joint behind the {ValveName(thing)} leaks. It was strained by the cold start.";
            if (IsSent(thing) && OpeningAsked(thing) == 0) return new("The valve is being shut", "A moment.", thing.Cell);
            // With two boilers the pipe has steam from both sides, and with one valve shut it never empties.
            if (OpeningAsked(thing) == 0 && Mains.FirstOrDefault(v => v != thing && OpeningAsked(v) > 0) is { } second)
                return new($"Shut the {ValveName(second)} too", "The pipe has steam from both boilers. It is empty only when both valves are shut.", second.Cell, () => SetOpening(second, 0), Act: "Shut it");
            if (Mains.Any(v => v != thing && IsSent(v))) return new("The valve is being shut", "A moment.", thing.Cell);
            if (Sim.Machines.Of(thing)?.Node is { Opening: > 0 })
            {
                if (!idle && !bad) { if (Knows(Joint)) continue; return new("A hiss: do you hear it?", what + $" It costs a little steam, and more every hour. It can only be tightened with the valve shut and the pipe empty{(_workers.Count > 0 ? $", and that takes {SecondsToMend(fault)} seconds by now" : "")}: a good job for the noon break.", thing.Cell, () => Listen(thing), Act: "Put an ear to it"); }
                return new("Tighten the joint", (known ? "" : what + " ") + (!idle ? "It is so bad by now that it cannot wait. " : _customers.Any(c => c.Open && !c.Away) ? "Hardly anybody wants power just now. " : "Nobody wants power just now. ") + $"Shut the {ValveName(thing)}; the pipe is empty in a quarter of a minute.", thing.Cell, () => SetOpening(thing, 0), Act: "Shut the valve");
            }
            return WhyNotCare(thing, fault.Def) == NotEmpty ? new("The pipe empties", $"Still {Leaking(thing, fault.Def) / 100.0:0.0} bar in it. Under {(fault.Def.MendBelow + 10) / 100.0:0.0} the joint can be tightened.", thing.Cell)
                : new("Tighten the joint", "The pipe is empty. Now it can be done.", thing.Cell, () => Care(thing, Joint), Act: _workers.Count > 0 ? "Send somebody" : "Tighten it");
        }
        return null;
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Words(IEnumerable<string> list) => list.ToList() is var all && all.Count < 2 ? string.Concat(all) : string.Join(", ", all[..^1]) + " or " + all[^1];
}
