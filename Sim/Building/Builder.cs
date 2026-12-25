namespace Sim;

/// <summary>
/// Building as data and calls, without an interface: what can be built (<see cref="Add"/>), whether it can be
/// built there and if not why (<see cref="Check(BuildOrder)"/>), building at once or as plans that people carry
/// out (<see cref="Build"/>), lines and areas, copying, moving, taking down, undoing. Machines, furniture, doors, pipes,
/// walls and floors all go the same way, so an order may mix them; what is in one order counts as there for
/// the rest of it.
///
/// Reached through <see cref="Simulation.Building"/>; saved as the block "building" once anything was built or planned with it.
/// </summary>
public sealed partial class Builder
{
    private readonly Simulation _sim;
    private readonly World _world;
    private readonly Dictionary<string, Known> _known = new(StringComparer.Ordinal);
    private readonly List<BuildDef> _defs = new();

    /// <summary>A definition with its names looked up.</summary>
    private sealed record Known(BuildDef Def, EntityDef? Entity, ushort Id);

    internal Builder(Simulation sim)
    {
        (_sim, _world) = (sim, sim.World);
        _world.Reloaded += Clear;
        _world.AttachOptionalState(StateKey, StateVersion, Save, Prepare);
    }

    // ---- what a game decides ----
    //
    // (Its functions only answer a question, see World.Ask: no file is loaded meanwhile, that throws.)

    /// <summary>
    /// Who pays. Null: everything built at once is free, only plans need goods, and nothing comes back when something is taken down.
    /// (In a game that only plans, <see cref="BoxFunds"/> without a box makes the refund lie there.)
    /// </summary>
    public IBuildFunds? Funds { get; set; }
    /// <summary>May the player build this? Null: all of it.</summary>
    public Func<int, BuildDef, bool>? Unlocked { get; set; }
    /// <summary>Anything else that speaks against a thing at a place, for a player: a neighbour's ground, a rule of the game. Asked before the place itself is looked at.</summary>
    public Func<int, BuildItem, Reason>? Rule { get; set; }
    /// <summary>What speaks against a player taking something down: the game cannot do without it. Asked when the order is given, not for undoing or for a plan that is carried out.</summary>
    public Func<int, BuiltThing, Reason>? TakeDownRule { get; set; }
    /// <summary>Prices other than <see cref="BuildDef.Cost"/>, for a player. 0 of something: none of it is needed.</summary>
    public Func<int, BuildDef, IReadOnlyList<GoodsAmount>>? CostOf { get; set; }
    /// <summary>How many cells away the agent who builds may be, in each direction. Those who build without an agent reach everywhere.</summary>
    public int Reach { get; set; } = 5;
    /// <summary>Cells outside this box cannot be built in.</summary>
    public (Int3 Min, Int3 Max)? Bounds { get; set; }

    /// <summary>Something was built, at once or by finishing a plan: the player and the thing.</summary>
    public event Action<int, BuiltThing>? Built;
    /// <summary>Something was taken down. Its entity is gone.</summary>
    public event Action<int, BuiltThing>? TakenDown;
    /// <summary>A plan is new, got goods or work, or is blocked or no longer.</summary>
    public event Action<BuildSite>? SiteChanged;
    /// <summary>A plan is carried out (true) or was given up.</summary>
    public event Action<BuildSite, bool>? SiteEnded;

    // ---- definitions ----

    public IReadOnlyList<BuildDef> Defs => _defs;
    public BuildDef? DefOf(string name) => _known.GetValueOrDefault(name)?.Def;

    /// <summary>Adds something people can build. The entity type, kind of pipe or material has to be known already.</summary>
    public BuildDef Add(BuildDef def)
    {
        if (_known.ContainsKey(def.Name)) throw new ArgumentException($"There is a building '{def.Name}' already");
        if (def.Name.Length == 0 || def.Units < 1 || def.Refund is < 0 or > 100) throw new ArgumentException($"Building '{def.Name}' has a number out of range");
        foreach (var c in def.Cost)
            if (c.Count < 1 || c.Count > EntityStore.MaxCount || def.Cost.Count(o => o.Good == c.Good) > 1) throw new ArgumentException($"Building '{def.Name}' has an impossible cost of '{c.Good}'");
        if (def.SitsOn.Count > 0 && def.Form != BuildForm.Stands || def.OnlyThere && def.SitsOn.Count == 0) throw new ArgumentException($"Building '{def.Name}' cannot sit on anything, or does not say on what");
        EntityDef? entity = null;
        ushort id = 0;
        if (def.IsEntity)
        {
            if (!_world.EntityDefs.TryGet(def.Thing, out entity)) throw new ArgumentException($"Building '{def.Name}': there is no entity type '{def.Thing}'");
            if (entity.FaceMounted != (def.Form != BuildForm.Stands)) throw new ArgumentException($"Building '{def.Name}': '{def.Thing}' cannot be put up as {def.Form}");
        }
        else if (def.Form == BuildForm.Pipe)
        {
            if (!_sim.Networks.Catalog.TryKindId(def.Thing, out id)) throw new ArgumentException($"Building '{def.Name}': the networks know no kind '{def.Thing}'");
        }
        else if (def.Form == BuildForm.Belt)
        {
            if (_sim.Belts.KindOf(def.Thing) == null) throw new ArgumentException($"Building '{def.Name}': there is no belt '{def.Thing}'");
            if (def.Splits && def.Way != BeltWay.Ahead) throw new ArgumentException($"Building '{def.Name}': only a flat belt can split");
        }
        else if (!_world.Materials.TryId(def.Thing, out id) || _world.Materials[id].Kind != MaterialKind.Solid) throw new ArgumentException($"Building '{def.Name}': there is no solid material '{def.Thing}'");
        _known.Add(def.Name, new Known(def, entity, id));
        _defs.Add(def);
        return def;
    }

    /// <summary>What a thing costs a player now, without what the game says costs 0. A price nobody could pay or save is refused here, before anything is done.</summary>
    private IReadOnlyList<GoodsAmount> Price(int player, BuildDef def)
    {
        if ((CostOf == null ? null : _world.Ask(CostOf, player, def)) is not { } cost) return def.Cost;
        var price = new List<GoodsAmount>(cost.Count);
        foreach (var c in cost)
        {
            if (string.IsNullOrEmpty(c.Good) || c.Count is < 0 or > EntityStore.MaxCount || price.Exists(o => o.Good == c.Good))
                throw new InvalidOperationException($"CostOf gives building '{def.Name}' an impossible cost of {c.Count} of '{c.Good}'");
            if (c.Count > 0) price.Add(c);
        }
        return price;
    }

    /// <summary>How much of something a player has, by the game's word.</summary>
    private long Has(int player, string good) => _world.Ask(Funds!.Has, player, good);

    /// <summary>What comes back of a thing, of a damaged machine less. Without funds nobody has paid for it, so nothing does.</summary>
    private List<GoodsAmount> Refund(int player, BuiltThing thing) => Funds == null ? new() : Worth(Price(player, thing.Def), thing.Def.Refund, thing.Entity);

    /// <summary>So many percent of a price, and of a damaged machine only for the hit points it has left: otherwise tearing it down and building it anew would mend it for nothing.</summary>
    private List<GoodsAmount> Worth(IEnumerable<GoodsAmount> price, int percent, Entity? of)
    {
        long whole = 100, left = percent;
        if (of != null && _sim.MachinesIfAny?.WearOf(of) is { } wear && _sim.Machines.DefOf(of.Def.Name) is { } def) (whole, left) = (100L * def.HitPoints, (long)percent * Math.Max(0, def.HitPoints - wear.Damage));
        return price.Select(c => new GoodsAmount(c.Good, (int)((Int128)c.Count * left / whole))).Where(c => c.Count > 0).ToList();
    }

    // ---- things to put into an order ----

    /// <summary>
    /// A line of a thing from one cell to another: along the longer of the two ways on the ground, then along the other,
    /// then up or down; each cell once. Things larger than a cell stand side by side. Nothing is checked yet.
    /// </summary>
    public IReadOnlyList<BuildItem> Line(string def, Int3 from, Int3 to, int rotation = 0)
    {
        var size = SizeOf(def, rotation);
        var items = new List<BuildItem>();
        var at = from;
        var way = to - from;
        bool xFirst = Math.Abs(way.X) >= Math.Abs(way.Z);
        items.Add(new BuildItem(def, at, rotation));
        foreach (int axis in xFirst ? new[] { 0, 2, 1 } : new[] { 2, 0, 1 })
        {
            int step = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z, goal = axis == 0 ? to.X : axis == 1 ? to.Y : to.Z;
            while (true)
            {
                int here = axis == 0 ? at.X : axis == 1 ? at.Y : at.Z;
                if (Math.Abs(goal - here) < step) break;
                int d = Math.Sign(goal - here) * step;
                at += axis == 0 ? new Int3(d, 0, 0) : axis == 1 ? new Int3(0, d, 0) : new Int3(0, 0, d);
                Limit(items.Count);
                items.Add(new BuildItem(def, at, rotation));
            }
        }
        return items;
    }

    /// <summary>
    /// A belt from one cell to another, each piece running to the next, along the longer way first. If the other end is higher or lower the
    /// last pieces before it are slopes, of the definition <paramref name="slope"/>. A single piece has no way to go by: it gets <paramref name="rotation"/>.
    /// </summary>
    public IReadOnlyList<BuildItem> BeltLine(string def, Int3 from, Int3 to, string? slope = null, int rotation = 0)
    {
        var flat = Line(def, from, new(to.X, from.Y, to.Z));
        int rise = to.Y - from.Y, steps = Math.Abs(rise);
        if (steps > 0 && (steps >= flat.Count || slope == null || DefOf(slope) is not { Form: BuildForm.Belt } s || s.Way != (rise > 0 ? BeltWay.Up : BeltWay.Down)))
            throw new ArgumentException($"A belt from {from} to {to} needs {steps} slopes that go {(rise > 0 ? "up" : "down")}, and one cell more", nameof(slope));
        var items = new BuildItem[flat.Count];
        int y = from.Y;
        for (int i = 0; i < items.Length; i++)
        {
            if (i + 1 < items.Length)
                for (int r = 0; r < 4; r++)
                    if (Turning.Ahead(r) == flat[i + 1].Cell - flat[i].Cell) rotation = r;
            bool slopes = i < items.Length - 1 && i >= items.Length - 1 - steps;
            items[i] = new BuildItem(slopes ? slope! : def, flat[i].Cell with { Y = y }, rotation);
            if (slopes) y += Math.Sign(rise);
        }
        return items;
    }

    /// <summary>A box filled with a thing, both corners included, from below: a floor, a wall of blocks.</summary>
    public IReadOnlyList<BuildItem> Area(string def, Int3 a, Int3 b, int rotation = 0)
    {
        var size = SizeOf(def, rotation);
        var (min, max) = (new Int3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)), new Int3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));
        var items = new List<BuildItem>();
        for (int y = min.Y; y + size.Y - 1 <= max.Y; y += size.Y)
        for (int z = min.Z; z + size.Z - 1 <= max.Z; z += size.Z)
        for (int x = min.X; x + size.X - 1 <= max.X; x += size.X)
        {
            Limit(items.Count);
            items.Add(new BuildItem(def, new(x, y, z), rotation));
        }
        return items;
    }

    /// <summary>The most things in one order.</summary>
    public const int MostItems = 16384;

    private static void Limit(int count)
    {
        if (count >= MostItems) throw new ArgumentException($"More than {MostItems} things in one order");
    }

    /// <summary>The box a thing takes up as it stands turned.</summary>
    public Int3 SizeOf(string def, int rotation = 0) => _known.TryGetValue(def, out var k) ? SizeOf(k, rotation) : new(1, 1, 1);

    private static Int3 SizeOf(Known k, int rotation) => k.Def.Form switch
    {
        BuildForm.Stands => EntityStore.Turned(k.Entity!, rotation),
        BuildForm.InWall or BuildForm.OnWall => (rotation & 1) == 0 ? new(k.Entity!.Size.X, k.Entity.Size.Y, 1) : new(1, k.Entity!.Size.Y, k.Entity.Size.X),
        BuildForm.InFloor => new(k.Entity!.Size.X, 1, k.Entity.Size.Z),
        _ => new(1, 1, 1),
    };

    /// <summary>
    /// The work places a thing would have if it stood there (<see cref="EntityDef.WorkPlaces"/>), and which of them this agent, or anybody at all, could get to as the world is now.
    /// For the picture of what is about to be built: nothing is refused for it, the platform can come afterwards. For what stands there see <see cref="Simulation.WorkPlacesOf"/>.
    /// </summary>
    public IReadOnlyList<WorkPlaceView> WorkPlaces(string def, Int3 cell, int rotation = 0, Agent? by = null) =>
        _known.TryGetValue(def, out var k) && k.Def.Form == BuildForm.Stands ? _sim.WorkPlacesAt(k.Entity!, cell, rotation, by) : Array.Empty<WorkPlaceView>();

    // ---- what stands there ----

    /// <summary>The things at a cell that can be taken down, copied or (if they are entities) moved: what stands in it, its pipes, its block, and what is on its own side of its north, west and lower faces.</summary>
    public IReadOnlyList<BuiltThing> At(Int3 cell)
    {
        var found = new List<BuiltThing>();
        Collect(cell, found);
        return found;
    }

    private void Collect(Int3 cell, List<BuiltThing> into)
    {
        foreach (var e in _world.Entities.At(cell))
            if (ThingOf(e) is { } thing && !into.Exists(t => t.Entity == e)) into.Add(thing);
        for (var axis = Axis.X; axis <= Axis.Z; axis++)
        {
            foreach (var e in _world.Entities.OnFace(cell, axis))
                if (e.Side != FaceSide.Negative && ThingOf(e) is { } thing && !into.Exists(t => t.Entity == e)) into.Add(thing);
            var far = cell + (axis == Axis.X ? new Int3(1, 0, 0) : axis == Axis.Y ? Int3.Up : new Int3(0, 0, 1));
            foreach (var e in _world.Entities.OnFace(far, axis))
                if (e.Side == FaceSide.Negative && ThingOf(e) is { } thing && !into.Exists(t => t.Entity == e)) into.Add(thing);
        }
        foreach (var def in _defs)
        {
            if (def.IsEntity) continue;
            // Of a wall the two sides that are the cell's own; of a pipe the turn it was laid with.
            for (int r = def.Form == BuildForm.Wall ? 3 : def.Form == BuildForm.Pipe ? TurnOf(_known[def.Name], cell)
                : def.Form == BuildForm.Belt && _sim.BeltsIfAny?.TryGet(cell, out var belt) == true ? belt.Rotation : 0; r >= 0; r -= def.Form == BuildForm.Wall ? 3 : 4)
            {
                var item = new BuildItem(def.Name, cell, r);
                if (Stands(_known[def.Name], item) && !into.Exists(t => t.Entity == null && Same(t, def, item))) into.Add(new BuiltThing(def, def.Splits ? item with { State = FiltersAt(cell) } : item, null));
            }
        }

        // Two definitions may build the same thing at different prices: the first counts.
        static bool Same(BuiltThing t, BuildDef def, BuildItem item) => t.Def.Form == def.Form && t.Def.Thing == def.Thing && t.Item.Cell == item.Cell && t.Item.Rotation == item.Rotation;
    }

    /// <summary>The turn of the pipe in a cell, by the sides it joins on; 0 if this definition lays none like it.</summary>
    private int TurnOf(Known k, Int3 cell)
    {
        if (Nets is { } nets && nets.TryGetSegment(cell, k.Id, out var pipe))
            for (int r = 1; r < 4; r++)
                if (Turning.Sides(k.Def.Sides, r) == pipe.Sides && pipe.Sides != k.Def.Sides) return r;
        return 0;
    }

    /// <summary>The networks, if there are any, with what came in a file.</summary>
    private NetworkSim? Nets
    {
        get
        {
            var nets = _sim.NetworksIfAny;
            if (nets is { HasPendingState: true }) nets.LoadPendingState();
            return nets;
        }
    }

    /// <summary>The same thing with the least turn that comes to the same: a block has none.</summary>
    private BuildItem Plain(Known k, BuildItem item)
    {
        int r = item.Rotation & 3;
        if (k.Def.Form is BuildForm.Block or BuildForm.Slab or BuildForm.Floor or BuildForm.InFloor) r = 0;
        else if (k.Def.Form == BuildForm.Pipe)
            for (int less = 0; less < r; less++)
                if (Turning.Sides(k.Def.Sides, less) == Turning.Sides(k.Def.Sides, r)) r = less;
        return r == item.Rotation ? item : item with { Rotation = r };
    }

    /// <summary>An entity as something that was, or could have been, built; null if no definition makes such a one.</summary>
    public BuiltThing? ThingOf(Entity e)
    {
        if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return null;
        foreach (var def in _defs)
        {
            if (!def.IsEntity || def.Thing != e.Def.Name) continue;
            BuildItem? item = null;
            if (e.Placement == EntityPlacement.Cells)
            {
                if (def.Form == BuildForm.Stands) item = new BuildItem(def.Name, e.Cell, e.Rotation);
            }
            else if (e.Axis == Axis.Y)
            {
                if (def.Form == BuildForm.InFloor && e.Side == FaceSide.Both) item = new BuildItem(def.Name, e.Cell);
            }
            else if (e.Side == FaceSide.Both ? def.Form == BuildForm.InWall : def.Form == BuildForm.OnWall)
            {
                bool x = e.Axis == Axis.X;
                item = e.Side == FaceSide.Negative ? new BuildItem(def.Name, new FaceRef(e.Cell, e.Axis).Opposite, x ? 1 : 2) : new BuildItem(def.Name, e.Cell, x ? 3 : 0);
            }
            if (item != null) return new BuiltThing(def, item with { State = StateOf(def, e) }, e);
        }
        return null;
    }

    private static readonly (string Key, int Turn)[] FilterKeys = { ("filter", 0), ("filter.right", 1), ("filter.left", 3) };

    /// <summary>The filters of a splitter as state values: "filter" ahead, "filter.right" and "filter.left".</summary>
    private (string, EntityValue)[] FiltersAt(Int3 cell) =>
        FilterKeys.Where(f => _sim.Belts.FilterOf(cell, f.Turn) != null).Select(f => (f.Key, (EntityValue)_sim.Belts.FilterOf(cell, f.Turn)!.Name)).ToArray();

    private static (string, EntityValue)[] StateOf(BuildDef def, Entity e) =>
        def.Keeps.Where(k => e.StateBag.ContainsKey(k)).Select(k => (k, e.Get(k))).ToArray();

    private static Piece PieceOf(BuildForm form, BuildItem item) => form switch
    {
        BuildForm.Wall => Piece.Face(FaceOf(item).Cell, FaceOf(item).Axis),
        BuildForm.Floor => Piece.Face(item.Cell, Axis.Y),
        _ => Piece.Block(item.Cell),
    };

    /// <summary>The face on the side of the cell that the turn says.</summary>
    private static FaceRef FaceOf(BuildItem item) => (item.Rotation & 3) switch
    {
        0 => new(item.Cell, Axis.Z),
        1 => new(item.Cell + new Int3(1, 0, 0), Axis.X),
        2 => new(item.Cell + new Int3(0, 0, 1), Axis.Z),
        _ => new(item.Cell, Axis.X),
    };

    private static FaceSide SideOf(BuildItem item) => (item.Rotation & 3) is 0 or 3 ? FaceSide.Positive : FaceSide.Negative;

    /// <summary>Is a pipe or piece of structure there as the item says?</summary>
    private bool Stands(Known k, BuildItem item)
    {
        if (k.Def.IsEntity) return false;
        if (k.Def.Form == BuildForm.Pipe) return Nets is { } nets && nets.TryGetSegment(item.Cell, k.Id, out var pipe) && pipe.Kind == k.Id
            && _sim.MachinesIfAny?.IsConnection(item.Cell, k.Id) != true;
        if (k.Def.Form == BuildForm.Belt)
            return _sim.BeltsIfAny is { } belts && belts.TryGet(item.Cell, out var belt)
                && belt.Kind == k.Def.Thing && belt.Way == k.Def.Way && belt.Splits == k.Def.Splits && belt.Rotation == (item.Rotation & 3);
        var piece = PieceOf(k.Def.Form, item);
        if (_sim.Structure.MaterialAt(piece) != k.Id) return false;
        return piece.IsFace || _world.GetShape(item.Cell) == (k.Def.Form == BuildForm.Slab ? CellShape.Slab : CellShape.Full);
    }

    /// <summary>
    /// Everything in a box that a definition can build, as a print to put down elsewhere, with the state values the
    /// definitions keep. What stands only partly in the box is left out, and so is what lies in machines and boxes.
    /// </summary>
    public BuildPrint Copy(Int3 a, Int3 b)
    {
        var (min, max) = (new Int3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)), new Int3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));
        var things = new List<BuiltThing>();
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
            Collect(new(x, y, z), things);
        // The walls on the far sides, and doors in them, belong to cells outside.
        for (int y = min.Y; y <= max.Y; y++)
        {
            for (int z = min.Z; z <= max.Z; z++) FarDoors(new(max.X, y, z), 1);
            for (int x = min.X; x <= max.X; x++) FarDoors(new(x, y, max.Z), 2);
        }
        foreach (var def in _defs)
        {
            if (def.Form != BuildForm.Wall) continue;
            for (int y = min.Y; y <= max.Y; y++)
            {
                for (int z = min.Z; z <= max.Z; z++) Far(def, new(max.X, y, z), 1);
                for (int x = min.X; x <= max.X; x++) Far(def, new(x, y, max.Z), 2);
            }
        }
        var items = new List<(BuildItem, Int3)>();
        foreach (var t in things)
        {
            var size = SizeOf(t.Def.Name, t.Item.Rotation);
            var (low, high) = (t.Item.Cell, t.Item.Cell + size - new Int3(1, 1, 1));
            if (low.X < min.X || low.Y < min.Y || low.Z < min.Z || high.X > max.X || high.Y > max.Y || high.Z > max.Z) continue;
            Limit(items.Count);
            items.Add((t.Item with { Cell = low - min }, size));
        }
        return new BuildPrint(items.ToArray(), max - min + new Int3(1, 1, 1));

        void FarDoors(Int3 cell, int rotation)
        {
            var face = FaceOf(new BuildItem("", cell, rotation));
            foreach (var e in _world.Entities.OnFace(face.Cell, face.Axis))
                if (e.Side == FaceSide.Both && e.Cell == face.Cell && ThingOf(e) is { } thing && !things.Exists(t => t.Entity == e))
                    things.Add(thing with { Item = thing.Item with { Cell = cell, Rotation = rotation } });
        }

        void Far(BuildDef def, Int3 cell, int rotation)
        {
            var item = new BuildItem(def.Name, cell, rotation);
            if (Stands(_known[def.Name], item) && !things.Exists(t => t.Def.Form == def.Form && t.Def.Thing == def.Thing && t.Item.Cell == cell && t.Item.Rotation == rotation))
                things.Add(new BuiltThing(def, item, null));
        }
    }
}
