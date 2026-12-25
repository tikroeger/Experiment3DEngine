namespace Sim;

// Plans that people carry out. A site asks for what the thing costs, then for units of work; then the thing is built if
// nothing is in the way, or as soon as nothing is. For structure there is a blueprint of
// StructureSim underneath, so that whoever draws or counts blueprints sees all of them; its progress
// follows what is brought. If somebody else completes or cancels that, the site ends with it.
public sealed partial class Builder
{
    private readonly List<BuildSite> _sites = new(); // ascending id
    private readonly SortedDictionary<string, long> _built = new(StringComparer.Ordinal);
    private int _nextSite = 1;

    /// <summary>All plans not carried out yet, oldest first.</summary>
    public IReadOnlyList<BuildSite> Sites => _sites;
    public BuildSite? SiteById(int id) => _sites.Find(s => s.Id == id);

    /// <summary>How many of a thing were built with the builder since the world began, undone or not.</summary>
    public long BuiltEver(string def) => _built.GetValueOrDefault(def);

    /// <summary>What a site still needs brought.</summary>
    public IReadOnlyList<GoodsAmount> MissingAt(BuildSite site)
    {
        var list = new List<GoodsAmount>();
        for (int i = 0; i < site.Needs.Kinds; i++)
            if (site.MissingOf(site.Needs[i].Good) is > 0 and var n) list.Add(new(_world.EntityDefs.All[site.Needs[i].Good].Name, n));
        return list;
    }

    /// <summary>What has been brought to a site.</summary>
    public IReadOnlyList<GoodsAmount> BroughtTo(BuildSite site) =>
        Enumerable.Range(0, site.Brought.Kinds).Select(i => new GoodsAmount(_world.EntityDefs.All[site.Brought[i].Good].Name, site.Brought[i].Count)).ToList();

    private bool SameThing(BuildSite site, BuiltThing thing) =>
        thing.Entity is { } e ? site.EntityId == e.Id : site.EntityId == 0 && site.Item.Def == thing.Item.Def && site.Item.Cell == thing.Item.Cell && site.Item.Rotation == thing.Item.Rotation;

    private BuildSite PlanOne(Known k, BuildItem item, BuildOrder order, List<GoodsAmount> price, News news)
    {
        var site = new BuildSite(_nextSite++, item, order.Player) { Priority = order.Priority, Units = k.Def.Units };
        foreach (var c in price)
            if (IsGoods(c.Good)) site.Needs.Add(_world.EntityDefs.IndexOf(c.Good), c.Count);
            else if (Funds != null && !order.Quiet) site.Paid.Add(c);
        if (k.Def.IsPiece && _sim.Structure.Plan(PieceOf(k.Def.Form, item), k.Id, out var blueprint, ShapeOf(k.Def.Form)) == BuildResult.Ok) site.Blueprint = blueprint!.Id;
        AddSite(site, news);
        return site;
    }

    private void AddSite(BuildSite site, News news)
    {
        _sites.Add(site);
        news.Say.Add(() => SiteChanged?.Invoke(site));
    }

    /// <summary>Brings goods to a site out of nowhere, or out of somewhere the caller takes them from. Returns how many it needed.</summary>
    public int Bring(BuildSite site, EntityDef good, int count)
    {
        int g = _world.EntityDefs.IndexOf(good.Name);
        if (!_sites.Contains(site) || g < 0) return 0;
        int n = Math.Clamp(count, 0, site.MissingOf(g));
        if (n > 0) Change(news => Bring(site, g, n, news));
        return n;
    }

    /// <summary>Takes what a site needs off a stack, and returns how many that were.</summary>
    /// <param name="counted">Told how many while the change is made, before anybody hears of it.</param>
    internal void BringFrom(BuildSite site, Entity stack, Action<int> counted)
    {
        int good = _world.EntityDefs.IndexOf(stack.Def.Name), n = Math.Min(site.MissingOf(good), _world.Entities.CountOf(stack));
        if (n > 0)
            Change(news =>
            {
                _world.Entities.RemoveGoods(stack, n);
                Bring(site, good, n, news);
                counted(n);
            });
    }

    private void Bring(BuildSite site, int good, int n, News news)
    {
        site.Brought.Add(good, n);
        if (site.Blueprint != 0 && _sim.Structure.GetBlueprint(site.Blueprint) is { } plan)
        {
            // Never quite full: the piece is placed when the work is done.
            long needs = 0, has = 0;
            for (int i = 0; i < site.Needs.Kinds; i++) (needs, has) = (needs + site.Needs[i].Count, has + site.Brought.Of(site.Needs[i].Good));
            plan.Progress = Math.Max(plan.Progress, (int)Math.Min(plan.Required - 1, plan.Required * has / needs));
            news.Say.Add(() => _sim.Structure.TellBlueprint(plan, completed: false));
        }
        news.Say.Add(() => SiteChanged?.Invoke(site));
    }

    /// <summary>What stands in the way of working at a site.</summary>
    public Reason WhyNotWork(BuildSite site) =>
        !_sites.Contains(site) ? Reason.TargetGone : !_known.ContainsKey(site.Item.Def) ? BuildReason.Unknown : !site.Supplied ? BuildReason.NotSupplied
        : site.Done >= site.Units ? (site.Blocked.IsNone ? Reason.AlreadyDone : site.Blocked) : Reason.None;

    /// <summary>Does one unit of work at a site; with the last the thing stands, or is gone, unless something is in the way.</summary>
    public Reason WorkAt(BuildSite site)
    {
        if (WhyNotWork(site) is { IsNone: false } why) return why;
        Change(news =>
        {
            site.Done++;
            if (site.Done < site.Units || !Finish(site, news)) news.Say.Add(() => SiteChanged?.Invoke(site));
        });
        return Reason.None;
    }

    /// <summary>Gives a plan up. What was brought lies there.</summary>
    public bool Cancel(BuildSite site)
    {
        if (!_sites.Contains(site)) return false;
        Change(news => GiveUp(site, news));
        return true;
    }

    private void GiveUp(BuildSite site, News news)
    {
        if (site.Blueprint != 0 && _sim.Structure.GetBlueprint(site.Blueprint) is { } plan)
        {
            _sim.Structure.TakeBlueprint(plan);
            news.Say.Add(() => _sim.Structure.TellCancelled(plan));
        }
        LayDownBrought(site, news);
        if (!site.TakesDown) GiveBack(site.Player, site.Paid, site.Item.Cell, news);
        End(site, done: false, news);
    }

    private void LayDownBrought(BuildSite site, News news)
    {
        for (int i = site.Brought.Kinds - 1; i >= 0; i--)
        {
            var (good, count) = site.Brought[i];
            site.Brought.Add(good, -count);
            LayDown(_world.EntityDefs.All[good], count, site.Item.Cell, news);
        }
    }

    private void End(BuildSite site, bool done, News news)
    {
        _sites.Remove(site);
        news.Say.Add(() => SiteEnded?.Invoke(site, done));
    }

    /// <summary>All is brought and done: builds it or takes it down. False if something is in the way.</summary>
    private bool Finish(BuildSite site, News news)
    {
        if (!_known.TryGetValue(site.Item.Def, out var k)) return false;
        _ = Nets; // somebody may finish a plan before the networks have had their first step after a load
        Reason why;
        if (site.TakesDown)
        {
            var thing = site.EntityId != 0 ? _world.Entities.Get(site.EntityId) is { } e ? ThingOf(e) : null
                : Stands(k, site.Item) ? new BuiltThing(k.Def, site.Item, null) : null;
            why = thing == null ? Reason.None : WhyNotTakeDown(thing, null, false);
            if (why.IsNone)
            {
                if (thing != null)
                {
                    var back = Refund(site.Player, thing with { Def = k.Def }); // the game's answer first: it may fail
                    RemoveOne(thing, site.Player, news);
                    foreach (var (good, count) in back)
                        if (IsGoods(good)) LayDown(_world.EntityDefs[good], count, thing.Item.Cell, news);
                        else Funds?.Give(site.Player, good, count);
                }
                End(site, thing != null, news);
                return true;
            }
        }
        else
        {
            why = WhyNot(k, site.Item, Now, new Along());
            if (why.IsNone && k.Def.IsPiece && !k.Def.Floats && _sim.Structure.Enabled && !_sim.Structure.WouldBeSupported(PieceOf(k.Def.Form, site.Item), k.Id, ShapeOf(k.Def.Form)))
                why = BuildReason.Unsupported;
            if (why.IsNone && LacksConnection(k, site.Item, new Along()))
                why = BuildReason.NotConnected;
            if (why.IsNone && k.Def.OnlyThere && !Sits(k, site.Item, new Along()))
                why = BuildReason.NotOnItsPlace;
            if (why.IsNone && PlaceOne(k, site.Item, news) is { } thing)
            {
                if (site.Blueprint != 0 && _sim.Structure.GetBlueprint(site.Blueprint) is { } plan)
                {
                    _sim.Structure.TakeBlueprint(plan);
                    plan.Progress = plan.Required;
                    news.Say.Add(() => _sim.Structure.TellBlueprint(plan, completed: true));
                }
                site.Brought.Clear();
                Count(k.Def, site.Player, thing, news);
                End(site, done: true, news);
                return true;
            }
        }
        if (site.Blocked != why)
        {
            site.Blocked = why;
            news.Say.Add(() => SiteChanged?.Invoke(site));
        }
        return false;
    }

    private static readonly BuildOrder Now = new(Array.Empty<BuildItem>());
    private readonly List<BuildSite> _look = new();

    /// <summary>With every step of the world: what was in the way of a finished plan may be gone.</summary>
    internal void Step()
    {
        if (_sites.Count == 0) return;
        int loads = _world.LoadCount;
        _look.Clear();
        foreach (var site in _sites)
            if ((site.Done >= site.Units && site.Supplied) || (site.Blueprint != 0 && _sim.Structure.GetBlueprint(site.Blueprint) == null) || (site.EntityId != 0 && _world.Entities.Get(site.EntityId) == null))
                _look.Add(site);
        List<Exception>? errors = null;
        foreach (var site in _look.ToArray())
        {
            if (_world.LoadCount != loads) break;
            if (!_sites.Contains(site)) continue;
            try
            {
                Change(news =>
                {
                    if (site.TakesDown || site.Blueprint == 0 || _sim.Structure.GetBlueprint(site.Blueprint) != null) Finish(site, news);
                    else
                    {
                        // Somebody else has completed or cancelled the piece.
                        LayDownBrought(site, news);
                        End(site, _known.TryGetValue(site.Item.Def, out var k) && Stands(k, site.Item), news);
                    }
                });
            }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        World.Throw(errors);
    }

    /// <summary>Where one stands to work at a site or bring something there, whether or not one can.</summary>
    internal void SpotsAt(BuildSite site, List<Int3> into)
    {
        if (!_known.TryGetValue(site.Item.Def, out var k)) return;
        if (site.EntityId != 0 && _world.Entities.Get(site.EntityId) is { } e)
        {
            into.AddRange(_sim.InteractionSpots(e));
            return;
        }
        var cells = CellsOf(k, site.Item);
        // In the way of itself: a block, a machine. One stands in the cell of a pipe or beside a wall.
        bool fills = k.Def.Form is BuildForm.Block or BuildForm.Slab || (k.Def.Form == BuildForm.Stands && k.Entity!.BlocksMovement);
        if (!fills) into.AddRange(cells);
        var feet = k.Entity?.Foundation == null ? null : new List<Int3>();
        if (feet != null) EntityStore.Feet(k.Entity!, site.Item.Cell, site.Item.Rotation, feet);
        foreach (var c in feet ?? cells)
        {
            if (feet == null && c.Y != site.Item.Cell.Y) continue;
            for (int d = 0; d < 4; d++)
                for (int dy = 0; dy < 4; dy++)
                {
                    // On the same level, one down, one up, or with what is worked on above one's head.
                    var spot = c + Turning.Ahead(d) + new Int3(0, dy switch { 0 => 0, 1 => -1, 2 => 1, _ => -2 }, 0);
                    if (!cells.Contains(spot) && !into.Contains(spot)) into.Add(spot);
                }
        }
        if (k.Def.Form == BuildForm.Wall && !into.Contains(FaceOf(site.Item).Opposite)) into.Add(FaceOf(site.Item).Opposite);
    }
}
