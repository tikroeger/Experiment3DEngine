namespace Sim;

// Building, moving, taking down and undoing. Everything is checked first and then done in one
// change; what there is to tell is told when all of it is done.
public sealed partial class Builder
{
    // ---- one change ----

    /// <summary>What is to be told about a change once it is whole.</summary>
    private sealed class News
    {
        public readonly List<Action> Say = new();
        public readonly List<EntityUnseatedEvent> Unseated = new();
    }

    private void Change(Action<News> change)
    {
        var news = new News();
        _world.ChangeAndTell(() => change(news), () =>
        {
            int loads = _world.LoadCount;
            List<Exception>? errors = null;
            foreach (var one in news.Unseated) Tell(() => _sim.Structure.TellUnseated(one));
            foreach (var one in news.Say) Tell(one);
            World.Throw(errors);

            void Tell(Action say)
            {
                if (_world.LoadCount != loads) return;
                try { say(); }
                catch (Exception e) { World.Note(e, ref errors); }
            }
        });
    }

    /// <summary>Puts a thing there that was found possible. Null if it did not work out all the same.</summary>
    private BuiltThing? PlaceOne(Known k, BuildItem item, News news)
    {
        var def = k.Def;
        Entity? made = null;
        if (def.IsPiece)
        {
            var piece = PieceOf(def.Form, item);
            _sim.Structure.PlaceQuietly(piece, k.Id, ShapeOf(def.Form));
            news.Say.Add(() => _sim.Structure.TellPlaced(new BuiltEvent(piece, k.Id, ShapeOf(def.Form))));
        }
        else if (def.Form == BuildForm.Pipe)
        {
            if (!_sim.Networks.AddSegment(item.Cell, k.Id, Turning.Sides(def.Sides, item.Rotation))) return null;
        }
        else if (def.Form == BuildForm.Belt)
        {
            if (!_sim.Belts.Add(item.Cell, def.Thing, item.Rotation, def.Way, def.Splits)) return null;
            foreach (var (key, value) in item.State)
                foreach (var (name, turn) in FilterKeys)
                    if (key == name && _world.EntityDefs.TryGet(value.AsText, out var good) && good.Carriable) _sim.Belts.SetFilter(item.Cell, turn, good);
        }
        else
        {
            var store = _world.Entities;
            if (def.Form == BuildForm.Stands) made = store.Spawn(def.Thing, item.Cell, item.Rotation);
            else
            {
                var face = def.Form == BuildForm.InFloor ? new FaceRef(item.Cell, Axis.Y) : FaceOf(item);
                made = store.SpawnOnFace(def.Thing, face.Cell, face.Axis, def.Form == BuildForm.OnWall ? SideOf(item) : FaceSide.Both);
            }
            if (made == null) return null;
            foreach (var (key, value) in item.State) made.Set(key, value);
        }
        return new BuiltThing(def, item, made);
    }

    private void Count(BuildDef def, int player, BuiltThing thing, News news)
    {
        long ever = _built[def.Name] = _built.GetValueOrDefault(def.Name) + 1;
        news.Say.Add(() =>
        {
            _sim.NoteBuilt(def.Name, ever);
            Built?.Invoke(player, thing);
        });
    }

    private void RemoveOne(BuiltThing thing, int player, News news)
    {
        var def = thing.Def;
        if (thing.Entity is { } e)
        {
            var store = _world.Entities;
            var cells = store.CellsOf(e);
            var spot = thing.Item.Cell;
            // What is inside does not go with it.
            foreach (var inside in store.ContentsOf(e).ToArray())
                if (!store.PlaceInCells(inside, spot)) store.PlaceInCells(inside, store.FreeCell(inside.Def, spot));
            store.Remove(e);
            foreach (var c in cells) _sim.Structure.SettleQuietly(c, news.Unseated);
        }
        else if (def.Form == BuildForm.Pipe) _sim.Networks.RemoveSegment(thing.Item.Cell, _known[def.Name].Id);
        else if (def.Form == BuildForm.Belt)
        {
            _sim.Belts.TakeOut(thing.Item.Cell);
            _sim.Belts.LayDown();
            _sim.Structure.SettleQuietly(thing.Item.Cell, news.Unseated);
        }
        else
        {
            var gone = _sim.Structure.RemoveQuietly(PieceOf(def.Form, thing.Item), news.Unseated);
            news.Say.Add(() => _sim.Structure.TellRemoved(gone));
        }
        news.Say.Add(() => TakenDown?.Invoke(player, thing));
    }

    private void Pay(int player, IEnumerable<GoodsAmount> what)
    {
        if (Funds == null) return;
        foreach (var (good, count) in what) Funds.Take(player, good, count);
    }

    /// <summary>To the player's funds, and what they do not take on the ground.</summary>
    private void GiveBack(int player, IEnumerable<GoodsAmount> what, Int3 at, News news)
    {
        if (Funds == null) return;
        foreach (var (good, count) in what)
        {
            int left = count - Funds.Give(player, good, count);
            if (left > 0 && IsGoods(good)) LayDown(_world.EntityDefs[good], left, at, news);
        }
    }

    /// <summary>Lays goods down at a cell or as near it as there is room, so that none are lost.</summary>
    private void LayDown(EntityDef good, int count, Int3 at, News news)
    {
        var cells = new List<Int3>();
        _world.Entities.LayDown(good, count, at, cells);
        foreach (var cell in cells) _sim.Structure.SettleQuietly(cell, news.Unseated);
    }

    // ---- building ----

    /// <summary>
    /// Builds what is ordered, all of it or nothing (or <see cref="BuildOrder.Partly"/>), at once or as plans. The answer
    /// is that of <see cref="Check(BuildOrder)"/>, with what was built.
    /// </summary>
    public BuildCheck Build(BuildOrder order)
    {
        order = Rename(order);
        var check = Check(order, out var prices, null);
        if (!check.Ok) return check;
        long points = 0;
        if (order is { By: { } by, AsPlan: false })
        {
            // On one's turn it is paid in action points, as work would be.
            for (int i = 0; i < order.Items.Count; i++)
                if (check.Why[i].IsNone) points += PointsFor(_known[order.Items[i].Def].Def);
            if (_sim.WhyNotPay(by, points) is { IsNone: false } not)
            {
                check.First = not;
                return check;
            }
        }
        var built = new List<BuiltThing>();
        var sites = new List<BuildSite>();
        Change(news =>
        {
            if (!order.Quiet) Pay(order.Player, check.Cost.Where(c => !order.AsPlan || !IsGoods(c.Good)));
            if (points > 0) _sim.PayPoints(order.By!, points);
            var steps = new List<Deed>();
            foreach (int i in Sequence(order.Items))
            {
                if (!check.Why[i].IsNone) continue;
                var k = _known[order.Items[i].Def];
                var item = Plain(k, order.Items[i]);
                if (LiesThere(order, order.Items[i], out var belt))
                {
                    if (belt is not { Way: BeltWay.Ahead, Splits: false } || belt.Rotation == (item.Rotation & 3) || _sim.Belts.TryGet(item.Cell + Turning.Ahead(belt.Rotation), out _)) continue;
                    _sim.Belts.Turn(item.Cell, item.Rotation);
                    steps.Add(new Deed(DeedKind.Moved, item) { From = item with { Rotation = belt.Rotation } });
                    continue;
                }
                if (order.AsPlan)
                {
                    var site = PlanOne(k, item, order, prices[i], news);
                    sites.Add(site);
                    steps.Add(new Deed(DeedKind.Planned, item) { Id = site.Id });
                    continue;
                }
                if (PlaceOne(k, item, news) is not { } thing)
                {
                    if (!order.Quiet) GiveBack(order.Player, prices[i], item.Cell, news);
                    continue;
                }
                built.Add(thing);
                Count(k.Def, order.Player, thing, news);
                steps.Add(new Deed(DeedKind.Built, item) { Id = thing.Entity?.Id ?? 0, Goods = Funds == null ? new() : prices[i] });
            }
            if (!order.Quiet) Remember(order.Player, steps);
        });
        check.Built = built;
        check.Sites = sites;
        return check;
    }

    /// <summary>What is copied gets names of its own, and what in the same order spoke of the originals speaks of the copies.</summary>
    private BuildOrder Rename(BuildOrder order)
    {
        if (!order.Items.Any(i => i.Copied && i.State.Count > 0)) return order;
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach (var site in _sites) foreach (var (key, value) in site.Item.State) if (key == InstrumentKeys.Name) given.Add(value.AsText);
        foreach (var item in order.Items)
            foreach (var (key, value) in item.State)
                if (item.Copied && key == InstrumentKeys.Name && value.AsText is { Length: > 0 } old && !names.ContainsKey(old))
                {
                    bool taken = given.Contains(old) || _world.Entities.All.Any(e => e.Get(InstrumentKeys.Name).AsText == old);
                    given.Add(names[old] = taken ? _sim.Machines.FreeName(old, given) : old);
                }
        if (names.Count == 0) return order;
        return order with
        {
            Items = order.Items.Select(i => !i.Copied || i.State.Count == 0 ? i : i with
            {
                State = i.State.Select(s => s.Key is InstrumentKeys.Name or InstrumentKeys.Gauge or InstrumentKeys.Sets && names.TryGetValue(s.Value.AsText, out var now) ? (s.Key, (EntityValue)now) : s).ToArray(),
            }).ToArray(),
        };
    }

    private static long PointsFor(BuildDef def) => (long)def.Work.Bounded.ActionPoints * def.Units;

    // ---- moving ----

    /// <summary>Whether an entity could stand elsewhere, or turned. What it costs is nothing.</summary>
    public BuildCheck CheckMove(Entity entity, Int3 cell, int rotation, int player = 0, Agent? by = null)
    {
        if (!entity.Alive || ThingOf(entity) is not { } thing)
            return new BuildCheck(Array.Empty<BuildItem>(), Array.Empty<Reason>()) { First = BuildReason.NothingThere };
        var order = new BuildOrder(thing.Item with { Cell = cell, Rotation = rotation & 3 }) { Player = player, By = by };
        var check = Check(order, out _, entity);
        if (check.Ok && entity.Def.Climb != null && _sim.AnybodyOn(entity)) check.First = BuildReason.AgentInTheWay;
        if (check.Ok && by != null && _sim.WhyNotPay(by, PointsFor(thing.Def)) is { IsNone: false } not) check.First = not;
        return check;
    }

    /// <summary>Moves or turns an entity with all that is in it; a machine takes its connections along and goes on where it was.</summary>
    public BuildCheck Move(Entity entity, Int3 cell, int rotation, int player = 0, Agent? by = null)
    {
        var check = CheckMove(entity, cell, rotation, player, by);
        if (!check.Ok) return check;
        var before = ThingOf(entity)!;
        var to = check.Items[0];
        Change(news =>
        {
            if (by != null) _sim.PayPoints(by, PointsFor(before.Def));
            Shift(entity, to, news);
            Remember(player, new() { new Deed(DeedKind.Moved, to) { Id = entity.Id, From = before.Item } });
        });
        check.Built = new[] { before with { Item = to } };
        return check;
    }

    private void Shift(Entity e, BuildItem to, News news)
    {
        var store = _world.Entities;
        var left = store.CellsOf(e);
        var form = _known[to.Def].Def.Form;
        if (form == BuildForm.Stands) store.PlaceInCells(e, to.Cell, to.Rotation);
        else
        {
            var face = form == BuildForm.InFloor ? new FaceRef(to.Cell, Axis.Y) : FaceOf(to);
            store.PlaceOnFace(e, face.Cell, face.Axis, form == BuildForm.OnWall ? SideOf(to) : FaceSide.Both);
        }
        // Where it still is nothing has lost its hold, and least of all itself: what hangs in a pipe would fall if it is only turned.
        foreach (var c in left) if (!store.At(c).Contains(e)) _sim.Structure.SettleQuietly(c, news.Unseated);
    }

    // ---- taking down ----

    /// <summary>Whether things can be taken down, and what would come back (as <see cref="BuildCheck.Cost"/>).</summary>
    public BuildCheck CheckTakeDown(IReadOnlyList<BuiltThing> things, int player = 0, Agent? by = null, bool asPlan = false)
    {
        var why = new Reason[things.Count];
        var check = new BuildCheck(things.Select(t => t.Item).ToArray(), why);
        var back = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < why.Length; i++)
        {
            why[i] = WhyNotTakeDown(things[i], by, asPlan);
            if (why[i].IsNone && TakeDownRule != null) why[i] = _world.Ask(TakeDownRule, player, things[i]);
            if (why[i].IsNone && asPlan && _sites.Exists(s => s.TakesDown && SameThing(s, things[i]))) why[i] = BuildReason.AlreadyPlanned;
            if (why[i].IsNone && Funds != null)
                foreach (var (good, count) in Refund(player, things[i])) back[good] = (int)Math.Min((long)back.GetValueOrDefault(good) + count, int.MaxValue);
        }
        for (int i = 0; i < why.Length && check.First.IsNone; i++) check.First = why[i];
        check.Cost = back.Select(p => new GoodsAmount(p.Key, p.Value)).ToArray();
        if (check.Ok && by != null && !asPlan && _sim.WhyNotPay(by, things.Sum(t => PointsFor(t.Def))) is { IsNone: false } not) check.First = not;
        return check;
    }

    private Reason WhyNotTakeDown(BuiltThing thing, Agent? by, bool asPlan)
    {
        if (!StillThere(thing)) return BuildReason.NothingThere;
        var k = _known[thing.Def.Name];
        if (by != null && !CellsOf(k, thing.Item).Exists(c => Math.Max(Math.Max(Math.Abs(c.X - by.Cell.X), Math.Abs(c.Z - by.Cell.Z)), Math.Abs(c.Y - by.Cell.Y)) <= Reach)) return Reason.OutOfReach;
        return k.Def.IsPiece ? BuildReason.Of(_sim.Structure.CanRemove(PieceOf(k.Def.Form, thing.Item), asPlan ? BuildFlags.IgnoreAgents : BuildFlags.None))
            : !asPlan && thing.Entity is { } e && (e.Def.Climb != null && _sim.AnybodyOn(e) || _sim.AnybodyStandsOn(e)) ? BuildReason.AgentInTheWay : Reason.None;
    }

    private bool StillThere(BuiltThing thing) =>
        _known.TryGetValue(thing.Def.Name, out var k) && k.Def == thing.Def
        && (thing.Entity is { } e ? e.Alive && e.Store == _world.Entities && ThingOf(e) != null : !k.Def.IsEntity && Stands(k, thing.Item));

    /// <summary>
    /// Takes things down, all or none: at once, or as plans for people to work at. Of the cost the
    /// <see cref="BuildDef.Refund"/> comes back to the player's funds (from a plan it lies there), of a damaged machine only for the hit points it has left. What was inside lies there too, and what stood on it comes down.
    /// </summary>
    public BuildCheck TakeDown(IReadOnlyList<BuiltThing> things, int player = 0, Agent? by = null, bool asPlan = false, int priority = 0)
    {
        var check = CheckTakeDown(things, player, by, asPlan);
        if (!check.Ok) return check;
        var prices = things.Select(t => Refund(player, t)).ToArray();
        var wear = things.Select(WearOf).ToArray();
        var sites = new List<BuildSite>();
        Change(news =>
        {
            var steps = new List<Deed>();
            if (by != null && !asPlan) _sim.PayPoints(by, things.Sum(t => PointsFor(t.Def)));
            // Pipes first, then what stands and hangs, then structure from above.
            foreach (int i in Sequence(check.Items).Reverse())
            {
                var thing = things[i];
                if (thing.Entity is { Alive: false }) continue; // fell out of the world with what it stood on, or is listed twice
                if (asPlan)
                {
                    var site = new BuildSite(_nextSite++, thing.Item, player) { TakesDown = true, Priority = priority, Units = thing.Def.Units, EntityId = thing.Entity?.Id ?? 0 };
                    AddSite(site, news);
                    sites.Add(site);
                    steps.Add(new Deed(DeedKind.Planned, thing.Item) { Id = site.Id });
                    continue;
                }
                if (thing.Entity == null && !Stands(_known[thing.Def.Name], thing.Item)) continue;
                RemoveOne(thing, player, news);
                GiveBack(player, prices[i], thing.Item.Cell, news);
                steps.Add(new Deed(DeedKind.TookDown, thing.Item) { Id = thing.Entity?.Id ?? 0, Goods = Funds == null ? new() : prices[i], Wear = wear[i] });
            }
            Remember(player, steps);
        });
        check.Sites = sites;
        return check;
    }

    // ---- undoing ----

    private enum DeedKind : byte { Built, TookDown, Moved, Planned }

    /// <summary>One thing done, as far as it takes to undo it.</summary>
    private sealed class Deed(DeedKind kind, BuildItem item)
    {
        public readonly DeedKind Kind = kind;
        public readonly BuildItem Item = item;
        /// <summary>Of the entity, or for a plan of the site; 0 for a pipe or piece.</summary>
        public int Id;
        public BuildItem? From;
        /// <summary>What was paid, or given back.</summary>
        public List<GoodsAmount> Goods = new();
        /// <summary>What a machine that was taken down had suffered.</summary>
        public MachineWear? Wear;
    }

    /// <summary>How many orders of each player can be undone.</summary>
    public const int MostUndo = 64;

    private readonly SortedDictionary<int, List<List<Deed>>> _done = new();

    private void Remember(int player, List<Deed> steps)
    {
        if (steps.Count == 0) return;
        if (!_done.TryGetValue(player, out var list)) _done[player] = list = new();
        list.Add(steps);
        if (list.Count > MostUndo) list.RemoveAt(0);
    }

    /// <summary>How many orders of a player can be undone, last first.</summary>
    public int UndoCount(int player) => _done.GetValueOrDefault(player)?.Count ?? 0;

    /// <summary>
    /// Undoes the last order of a player, as a whole: what was built goes for its full price (a machine damaged since only for the hit points it has left), what was
    /// taken down stands again for what it brought, as damaged as it was (what was in it stays where it fell), what was moved goes back, a plan is given up if it is not carried out yet.
    /// What is no longer there is passed over. If something is in the way nothing is done, and the answer says what; the order can be tried again.
    /// </summary>
    public Reason Undo(int player = 0)
    {
        if (!_done.TryGetValue(player, out var list) || list.Count == 0) return Reason.NothingToDo;
        var steps = list[^1];
        _ = Nets;

        // First whether it can be done.
        var again = steps.Where(d => d.Kind == DeedKind.TookDown && _known.ContainsKey(d.Item.Def)).ToList();
        var along = new Along();
        var free = new BuildOrder(Array.Empty<BuildItem>()) { Player = player };
        var left = Sequence(again.Select(d => d.Item).ToArray()).ToList();
        while (left.Count > 0)
        {
            // A piece of a ladder may hang on one that comes after it: those that nothing holds yet are looked at once more.
            int before = left.Count;
            Reason not = Reason.None, unheld = Reason.None;
            left.RemoveAll(i =>
            {
                var k = _known[again[i].Item.Def];
                var why = WhyNot(k, again[i].Item, free, along);
                if (why.IsNone) Put(k, again[i].Item, along);
                else if (k.Entity?.Climb != null && why == BuildReason.Unsupported) unheld = why;
                else if (not.IsNone) not = why;
                return why.IsNone;
            });
            if (!not.IsNone) return not;
            if (left.Count == before) return unheld;
        }
        if (_sim.Structure.Enabled)
            foreach (var d in again)
                if (_known[d.Item.Def] is { Def: { IsPiece: true, Floats: false } } k && !_sim.Structure.WouldBeSupported(PieceOf(k.Def.Form, d.Item), k.Id, ShapeOf(k.Def.Form), along.Pieces)) return BuildReason.Unsupported;
        if (Funds != null)
            foreach (var good in again.SelectMany(d => d.Goods).GroupBy(g => g.Good))
                if (Has(player, good.Key) < good.Sum(g => (long)g.Count)) return BuildReason.TooExpensive;
        foreach (var d in steps)
        {
            if (d.Kind == DeedKind.Built && Find(d) is { } thing && WhyNotTakeDown(thing, null, false) is { IsNone: false } why) return why;
            if (d.Kind == DeedKind.Moved && Find(d) is { Entity: { } e } && WhyNot(_known[d.From!.Def], d.From, free, new Along { Ignore = e }) is { IsNone: false } not) return not;
        }

        var worth = steps.Select(d => d.Kind == DeedKind.Built && Funds != null ? Worth(d.Goods, 100, Find(d)?.Entity) : d.Goods).ToArray(); // as it is before anything is changed
        Change(news =>
        {
            list.Remove(steps);
            Pay(player, again.SelectMany(d => d.Goods));
            foreach (int i in Sequence(again.Select(d => d.Item).ToArray()))
            {
                if (PlaceOne(_known[again[i].Item.Def], again[i].Item, news) is not { } thing) GiveBack(player, again[i].Goods, again[i].Item.Cell, news);
                else if (thing.Entity is { } back)
                {
                    if (again[i].Id != 0)
                    {
                        Rename(again[i].Id, back.Id);
                        _sim.MachinesIfAny?.Faults.Return(again[i].Id, back);
                    }
                    if (again[i].Wear is { } wear) _sim.Machines.Wear(back, wear);
                }
            }
            foreach (int i in Sequence(steps.Select(d => d.Item).ToArray()).Reverse())
            {
                var d = steps[i];
                if (d.Kind == DeedKind.Planned && _sites.Find(s => s.Id == d.Id) is { } site) GiveUp(site, news);
                if (d.Kind is not (DeedKind.Built or DeedKind.Moved) || Find(d) is not { } thing) continue;
                if (d.Kind == DeedKind.Moved && thing.Entity == null) _sim.Belts.Turn(d.From!.Cell, d.From.Rotation);
                else if (d.Kind == DeedKind.Moved) Shift(thing.Entity!, d.From!, news);
                else
                {
                    RemoveOne(thing, player, news);
                    GiveBack(player, worth[i], d.Item.Cell, news);
                }
            }
        });
        return Reason.None;
    }

    private MachineWear? WearOf(BuiltThing thing) => thing.Entity is { } e ? _sim.MachinesIfAny?.WearOf(e) : null;

    /// <summary>What a deed left there, if it still is.</summary>
    private BuiltThing? Find(Deed d)
    {
        if (!_known.TryGetValue(d.Item.Def, out var k)) return null;
        if (!k.Def.IsEntity) return Stands(k, d.Item) ? new BuiltThing(k.Def, d.Item, null) : null;
        return _world.Entities.Get(d.Id) is { } e && ThingOf(e) is { } thing ? thing with { Def = k.Def, Item = thing.Item with { Def = k.Def.Name } } : null;
    }

    /// <summary>A thing that stands again is a new entity; what was done to the old one earlier was done to it.</summary>
    private void Rename(int old, int now)
    {
        foreach (var list in _done.Values)
            foreach (var steps in list)
                foreach (var d in steps)
                    if (d.Id == old && d.Kind != DeedKind.Planned) d.Id = now;
    }
}
