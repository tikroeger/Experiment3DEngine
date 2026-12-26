using Sim;

namespace Steam;

/// <summary>What is bought as a whole: a few pieces with the place the fitter has chalked on the ground for each. Anything else can be built freely as well.</summary>
public sealed partial class SteamGame
{
    private readonly Dictionary<PieceDef, IReadOnlyList<BuildItem>> _items = new();

    /// <summary>A set whose places have been moved on the plan keeps the earlier ones in a works where one of its pieces already stands there: nobody's house is torn down by a new drawing.</summary>
    public IReadOnlyList<SetDef> Sets
    {
        get
        {
            if (_sets.List is { } known && _sets.At == Sim.Tick) return known;
            var list = Level.Sets.Any(s => s.Was != null) ? Level.Sets.Select(AsItStands).ToArray() : Level.Sets;
            _sets = (list, Sim.Tick);
            return list;
        }
    }
    /// <summary>Asked for many times in a step, so it is worked out once; and anew when something is built or taken down.</summary>
    private (IReadOnlyList<SetDef>? List, long At) _sets;
    private SetDef AsItStands(SetDef set) => set.Was?.FirstOrDefault(was => was.Any(p => !set.Pieces.Any(n => (n.Thing, n.At, n.Turn) == (p.Thing, p.At, p.Turn)) && Missing(p).Count == 0)) is { } old ? set with { Pieces = old } : set;
    public SetDef Set(string name) => Sets.FirstOrDefault(s => s.Name == name) ?? throw new KeyNotFoundException($"There is no set '{name}'");

    /// <summary>All that a piece is made of: one thing, or a line round corners.</summary>
    public IReadOnlyList<BuildItem> ItemsOf(PieceDef piece)
    {
        if (_items.TryGetValue(piece, out var known)) return known;
        var items = new List<BuildItem>();
        var corners = piece.Corners;
        for (int i = Math.Min(1, corners.Count - 1); i < corners.Count; i++)
            foreach (var item in Sim.Building.Line(piece.Thing, corners[Math.Max(0, i - 1)], corners[i], piece.Turn))
                if (!items.Any(o => o.Cell == item.Cell)) items.Add(piece.Name == null ? item : item with { State = [(InstrumentKeys.Name, piece.Name)] });
        return _items[piece] = items;
    }

    /// <summary>What of a piece is not there yet. A pipe that carries the same is as good as the one that is meant.</summary>
    public IReadOnlyList<BuildItem> Missing(PieceDef piece)
    {
        var def = Sim.Building.DefOf(piece.Thing)!;
        return ItemsOf(piece).Where(i => !Sim.Building.At(Own(i)).Any(t => t.Def == def ? t.Entity == null || t.Item.Cell == i.Cell : def.Form == BuildForm.Pipe && t.Def.Form == BuildForm.Pipe && Root(t.Def) == Root(def))).ToList();
        // The lowest corner of a machine with a shape of its own may be empty.
        Int3 Own(BuildItem i) => World.EntityDefs.TryGet(def.Thing, out var type) && type.Shape is { } shape ? i.Cell + Turning.Cell(shape[0], type.Size, i.Rotation) : i.Cell;
        ushort Root(BuildDef d) => Sim.Networks.Catalog.RootOf(Sim.Networks.Catalog.KindId(d.Thing));
    }

    /// <summary>The piece that comes next, or null if all of it stands.</summary>
    public PieceDef? NextOf(SetDef set) => set.Pieces.FirstOrDefault(p => Missing(p).Count > 0);
    public bool IsBuilt(SetDef set) => NextOf(set) == null;
    /// <summary>Is a part of it there, but not all? A pipe or a shaft alone may have been built for something else.</summary>
    public bool IsBegun(SetDef set) => !IsBuilt(set) && set.Pieces.Any(p => Sim.Building.DefOf(p.Thing)!.Form != BuildForm.Pipe && Missing(p).Count < ItemsOf(p).Count);

    /// <summary>Can it be had, apart from the money? A drawing it needs is bought with it.</summary>
    public bool IsOpen(SetDef set) => set.Pieces.All(p => Has(Things[p.Thing].After)) && (set.Needs ?? []).All(n => IsBuilt(Set(n)))
        && set.Pieces.All(p => p.Sets == null || Find(p.Sets) != null || set.Pieces.Any(o => o.Name == p.Sets)) // no regulator for what is not there
        && !Sets.Any(o => o != set && Excludes(o, set) && Stands(o));

    /// <summary>What there is to buy now. A heater warms with the exhaust of the old engine: once that one rests for good it is worth nothing, and nobody is sold it.</summary>
    public IEnumerable<SetDef> Shop
    {
        get
        {
            bool rests = Modern.Any(m => !m.Broken) && Of(SteamDefs.SmallEngine).All(m => OpeningAsked(m.Entity!) == 0);
            return Sets.Where(s => IsOpen(s) && !IsBuilt(s) && !(rests && s.Pieces.Any(p => p.Thing == SteamDefs.Heater))).DistinctBy(s => s.Title); // two ways to the same machine may both be open once it has been taken down; the list in the game relies on each title being there once
        }
    }

    private static bool Excludes(SetDef a, SetDef b) => (a.Instead ?? []).Contains(b.Name) || (b.Instead ?? []).Contains(a.Name);
    /// <summary>Is its machine there, the first of its pieces? A pipe or a valve that was left standing is in nobody's way.</summary>
    private bool Stands(SetDef set) => Missing(set.Pieces[0]).Count == 0;

    private static string KindOf(SetDef set) => set.Name.Split('_')[0];
    /// <summary>What "boiler" or "engine" is called of which every place is taken, though none stands yet; "" if there is one, or room for one.</summary>
    private string Crowded(SetDef? with = null)
    {
        bool There(SetDef s) => s == with || Stands(s);
        return Sets.GroupBy(KindOf).Where(k => k.Key is "boiler" or "engine" && !k.Any(There) && k.All(s => Sets.Any(o => There(o) && Excludes(o, s)))).Select(k => k.Key == "boiler" ? "second boiler" : "new engine").FirstOrDefault() ?? "";
    }
    /// <summary>What there would be no place left for with this set, in the game's words: "second boiler". "" if it leaves room for everything.</summary>
    public string TakesTheLastPlaceOf(SetDef set) => Crowded() == "" ? Crowded(set) : "";
    /// <summary>An engine or a boiler, or both in one.</summary>
    private static bool GivesPower(SetDef set) => KindOf(set) is "engine" or "boiler" or "tall";

    /// <summary>What the works would make with it: said before one pays, for a boiler alone gives next to nothing as long as the old engine can use no more.</summary>
    private string Gives(SetDef set)
    {
        if (KindOf(set) is not ("engine" or "boiler" or "tall" or "heater") || Stands(set) || WouldMake(set) is var with && with <= 0) return "";
        int now = CouldMake, drink = Modern.Where(Runs).Sum(Drinks);
        // Are all the engines together too few for the steam there would be? Then it is an engine that is missing next.
        bool full = KindOf(set) is "boiler" or "heater" && with >= drink * 5 / 3 + SteamDefs.OldDrinks;
        if (with <= now) return $" The works would still make about {now} units: {(KindOf(set) == "engine" ? "there is no more steam for it" : "the engines can use no more")}.";
        return $" The works would make about {with} units instead of {now}{(!full ? "" : drink == 0 ? ": the old engine can use no more" : ": the engines can use no more")}.";
    }

    /// <summary>What a machine is good for wherever it stands: for the shop, before one looks at its places.</summary>
    public string Kinds(IReadOnlyList<SetDef> places) => (KindOf(places[0]) switch
    {
        "boiler" => "Twice the steam for up to twice the coal, and it holds the needle through a rush. It comes cold.",
        "engine" => "Two thirds more power from the same steam. With it the old one can rest. While its pipe fills the needle drops for a moment.",
        _ => "",
    } + places.Select(Gives).MaxBy(g => g.Length) + " Click to see where it could stand.").Trim();

    /// <summary>What it is good for; and what it stands in the way of, as long as that is still to be built.</summary>
    public string AboutOf(SetDef set) => set.About + Gives(set) + (set.Place != null && !Sets.Any(o => KindOf(o) == set.Instead![0].Split('_')[0] && Stands(o)) ? set.Place : "")
        + (BringsDebt(set) ? $" {DueTonight / 100} crowns are owed tonight: with this you begin tomorrow in debt, unless more comes in by then." : "");
    /// <summary>There is money for it now, but not for it and tonight's bill.</summary>
    public bool BringsDebt(SetDef set) => CostOf(set) <= Purse.Free && Purse.Cents - DueTonight < 100L * CostOf(set);

    /// <summary>
    /// A machine that stands but lacks its last pipe or shaft earns nothing, and may be finished also with an empty purse: if no more than a quarter of its price is missing, and half of what one may owe is enough for it.
    /// Nobody gets a machine for nothing that way, but nobody has seventy crowns standing idle for one either.
    /// </summary>
    public bool OnCredit(SetDef set) => IsBegun(set) && Stands(set) && CostOf(set) is var rest && rest * 4 <= set.Pieces.Sum(p => ItemsOf(p).Count * Things[p.Thing].Cost) && Purse.Cents - 100L * rest >= -Purse.Limit / 2;
    /// <summary>Is there money for this piece of it, or credit?</summary>
    public bool CanPay(SetDef set, PieceDef piece) => CostOf(piece) <= Purse.Free || OnCredit(set);

    /// <summary>One sentence for whoever has built the house so full that the machine they need finds no place, and the way out.</summary>
    private string NoPlace()
    {
        if (Crowded() is not { Length: > 0 } what) return "";
        string kind = what.Split(' ')[1];
        var inTheWay = Sets.Where(o => Stands(o) && Sets.Any(s => KindOf(s) == kind && Excludes(o, s))).Select(o => $"the {(KindOf(o) == "store" ? "coal store" : KindOf(o) == "engine" ? "new engine" : "second boiler")}").Distinct();
        return $"There is no place left for a {what}: take down {Words(inTheWay)}, {(Level.Refund < 100 ? $"and {(Level.Refund == 50 ? "half" : $"{Level.Refund} %")} of its price comes back" : "and its price comes back")}.";
    }

    /// <summary>"new engine in the cellar" for "New engine: cellar", in the middle of a sentence.</summary>
    private static string Plain(SetDef set) => set.Title.ToLowerInvariant().Replace(": cellar", " in the cellar").Replace(": ", " on the ");

    /// <summary>What could still be bought if something else were not standing in its place: said when there is nothing else to save for. "" if there is no such thing.</summary>
    private string InTheWay()
    {
        if (Sets.FirstOrDefault(s => s.Place == null && s.Pieces.All(p => Has(Things[p.Thing].After)) && s.Needs is { Length: > 0 } needs && needs.All(n => IsBuilt(Set(n))) && !IsBuilt(s) && !IsOpen(s)) is not { } set) return "";
        var stands = Sets.Where(o => Excludes(o, set) && Stands(o)).Select(o => "the " + Plain(o)).Distinct().ToList();
        return stands.Count == 0 ? "" : $" There would be {set.Said} for {CostOf(set)} crowns, if {string.Join(" and ", stands)} did not stand in its place. Taking down gives back {(Level.Refund == 50 ? "half" : $"{Level.Refund} %")}.";
    }

    private int DrawingFor(PieceDef piece) => IsUnlocked(piece.Thing) ? 0 : Things[piece.Thing].Drawing;
    /// <summary>Crowns for all of it that is not there yet, with the drawing.</summary>
    public int CostOf(SetDef set) => set.Pieces.Sum(p => Missing(p).Count * Things[p.Thing].Cost) + set.Pieces.Select(p => (p.Thing, Cost: DrawingFor(p))).Distinct().Sum(d => d.Cost);
    /// <summary>Crowns for one piece of it.</summary>
    public int CostOf(PieceDef piece) => Missing(piece).Count * Things[piece.Thing].Cost + DrawingFor(piece);

    /// <summary>The set of which a piece is to be put down as soon as whoever stands there has stepped aside.</summary>
    private string? _waiting;
    public bool IsWaiting(SetDef set) => _waiting == set.Name;

    private void PlaceWaiting()
    {
        var set = Set(_waiting!);
        _waiting = null;
        if (IsBuilt(set) || Place(set) is not { IsNone: false } not) return;
        Say($"{set.Title}: {(not == NoMoney ? "the money has gone for something else" : "it could not be put there")}.", null, true);
    }

    /// <summary>Water from the street, in °C.</summary>
    private const int Cold = 12;

    /// <summary>Builds the next piece of a set where it belongs, pays for it and joins it to what it goes by. If somebody stands there it follows by itself once they are gone.</summary>
    public Reason Place(SetDef set)
    {
        if (Phase == SteamPhase.Lost || !IsOpen(set) || NextOf(set) is not { } piece) return NotNow;
        if (!CanPay(set, piece)) return NoMoney;
        if (DrawingFor(piece) > 0 && BuyDrawing(piece.Thing) is { IsNone: false } not) return not;
        Purse.Credit = OnCredit(set) ? Purse.Limit / 2 : 0;
        BuildCheck done;
        try { done = Sim.Building.Build(new BuildOrder(Missing(piece))); }
        finally { Purse.Credit = 0; }
        if (done.First == BuildReason.AgentInTheWay)
        {
            _waiting = set.Name;
            foreach (var item in Missing(piece))
            {
                var size = Sim.Building.SizeOf(item.Def, item.Rotation);
                foreach (var agent in Sim.Agents)
                    if (agent.Cell.X >= item.Cell.X && agent.Cell.X < item.Cell.X + size.X && agent.Cell.Z >= item.Cell.Z && agent.Cell.Z < item.Cell.Z + size.Z && !agent.Moving)
                        Sim.OrderMove(agent, World.Markers["fitter"].Cell);
            }
            return Reason.None;
        }
        if (!done.Ok) return done.First;
        if (piece.Gauge != null && piece.Sets != null && Sim.Building.At(piece.Corners[0]).Select(t => t.Entity).FirstOrDefault(e => e?.Def.Name == piece.Thing) is { } regulator)
        {
            foreach (string name in new[] { piece.Gauge, piece.Sets })
                if (Find(name) is { } to) Sim.Machines.Point(regulator, to);
            Sim.Machines.Regulate(regulator, piece.Target, piece.Band);
        }
        var built = piece.Open == null && piece.Water == 0 ? null : Sim.Building.At(piece.Corners[0]).Select(t => t.Entity).FirstOrDefault(e => e?.Def.Name == piece.Thing);
        if (piece.Open is { } open && built != null && Sim.Machines.Of(built)?.Node is { } node) node.Opening = open;
        if (piece.Water > 0) Sim.Networks.Put(piece.Corners[0], Sim.Networks.Catalog.KindId(piece.Thing), PlantKit.Water, piece.Water, Cold);
        if (piece.Thing == SteamDefs.SmallEngine && Of(piece.Thing).LastOrDefault() is { Entity: { } engine }) Sim.Machines.Faults.Set(engine, Bearing, DryAtFirst);
        if (IsBuilt(set)) Record(set.Pieces.Any(p => p.Thing == LargeMachines.Upright) ? $"{set.Title}: all of it stands. The tall engine is cold, and waits for you to start it." : $"{set.Title}: ready for work.", piece.Corners[0]);
        return Reason.None;
    }

    /// <summary>Does a regulator hold this machine?</summary>
    public Machine? HolderOf(Machine machine) => machine.Node is not { } node ? null : Sim.Machines.All.FirstOrDefault(m => m.Control is { Enabled: true } c && c.Node == node);
}
