namespace Sim;

// Whether something can be built. The things of one order are looked at in the order they will be
// built in (structure from below, what stands and hangs, pipes), each as if those before it
// were there already (Along).
public sealed partial class Builder
{
    /// <summary>What an order will have put there by the time the next of its things comes, and what plans have taken.</summary>
    private sealed class Along
    {
        public readonly Dictionary<Piece, (ushort Mat, bool Full)> Pieces = new();
        public readonly HashSet<Int3> Bodies = new();
        public readonly HashSet<FaceRef> Openings = new();
        public readonly Dictionary<(Int3, ushort), NetworkSides> Pipes = new();
        public readonly HashSet<Int3> Belts = new();
        /// <summary>Whatever stands, also what one can walk through.</summary>
        public readonly Dictionary<Int3, EntityDef> Things = new();
        /// <summary>Where one climbs: steep stairs with their turn, ladders with -1. And ladders on faces.</summary>
        public readonly Dictionary<Int3, int> Climbs = new();
        public readonly HashSet<(FaceRef, FaceSide)> Rungs = new();
        /// <summary>An entity that is to be moved: its own place is free.</summary>
        public Entity? Ignore;
    }

    /// <summary>What would come of an order. Changes nothing.</summary>
    public BuildCheck Check(BuildOrder order) => Check(order, out _, null);

    /// <summary>Whether one thing could be built there by the player with number 0 from above.</summary>
    public BuildCheck Check(string def, Int3 cell, int rotation = 0) => Check(new BuildOrder(new BuildItem(def, cell, rotation)));

    private BuildCheck Check(BuildOrder order, out List<GoodsAmount>[] prices, Entity? moving)
    {
        var items = order.Items;
        if (items.Count > MostItems) throw new ArgumentException($"More than {MostItems} things in one order", nameof(order));
        var why = new Reason[items.Count];
        prices = new List<GoodsAmount>[items.Count];
        var check = new BuildCheck(items, why);

        _ = Nets; // pipes that came with a file count

        // What the game has to say about it comes first: from then on nothing can change under our hands.
        var priceOf = new Dictionary<string, (Reason Why, List<GoodsAmount> Price)>(StringComparer.Ordinal);
        for (int i = 0; i < items.Count; i++)
        {
            if (!_known.TryGetValue(items[i].Def, out var k))
            {
                why[i] = BuildReason.Unknown;
                continue;
            }
            if (!priceOf.TryGetValue(items[i].Def, out var about))
            {
                var locked = moving == null && !order.Quiet && Unlocked != null && !_world.Ask(Unlocked, order.Player, k.Def) ? BuildReason.NotUnlocked : Reason.None;
                priceOf.Add(items[i].Def, about = (locked, Price(order.Player, k.Def).ToList()));
            }
            (why[i], prices[i]) = about;
            if (LiesThere(order, items[i], out _)) prices[i] = new();
            if (why[i].IsNone && Rule != null && !order.Quiet) why[i] = _world.Ask(Rule, order.Player, items[i]);
        }

        var along = new Along { Ignore = moving };
        if (order.AsPlan)
            foreach (var site in _sites)
                if (!site.TakesDown && _known.TryGetValue(site.Item.Def, out var k)) Put(k, site.Item, along);
        var sequence = Sequence(items);
        // Structure holds itself up as a whole, so all of it is there before the first is asked for its support.
        foreach (int i in sequence)
        {
            if (!why[i].IsNone || !_known[items[i].Def].Def.IsPiece) continue;
            why[i] = WhyNot(_known[items[i].Def], items[i], order, along);
            if (why[i].IsNone) Put(_known[items[i].Def], items[i], along);
        }
        if (!order.AsPlan && _sim.Structure.Enabled)
            for (bool again = true; again;)
            {
                again = false;
                foreach (int i in sequence)
                {
                    var k = _known.GetValueOrDefault(items[i].Def);
                    if (!why[i].IsNone || !k!.Def.IsPiece || k.Def.Floats) continue;
                    var piece = PieceOf(k.Def.Form, items[i]);
                    if (_sim.Structure.WouldBeSupported(piece, k.Id, ShapeOf(k.Def.Form), along.Pieces)) continue;
                    why[i] = BuildReason.Unsupported;
                    along.Pieces.Remove(piece);
                    again = true; // it held others, maybe
                }
            }
        foreach (int i in sequence)
        {
            if (!why[i].IsNone || _known[items[i].Def].Def.IsPiece) continue;
            why[i] = WhyNot(_known[items[i].Def], items[i], order, along);
            if (why[i].IsNone) Put(_known[items[i].Def], items[i], along);
        }
        // A piece of a ladder may hang on one that comes after it.
        for (bool again = true; again;)
        {
            again = false;
            foreach (int i in sequence)
            {
                if (why[i] != BuildReason.Unsupported || _known[items[i].Def] is not { Entity.Climb: not null } k || !WhyNot(k, items[i], order, along).IsNone) continue;
                why[i] = Reason.None;
                Put(k, items[i], along);
                again = true;
            }
        }
        // Pipes come last, but a machine may insist on them.
        foreach (int i in sequence)
            if (why[i].IsNone && !order.AsPlan && _known[items[i].Def] is { } k && LacksConnection(k, items[i], along))
                why[i] = BuildReason.NotConnected;

        foreach (int i in sequence)
            if (why[i].IsNone && !order.AsPlan && _known[items[i].Def] is { Def.OnlyThere: true } k && !Sits(k, items[i], along))
                why[i] = BuildReason.NotOnItsPlace;

        for (int i = 0; i < why.Length && check.First.IsNone; i++) check.First = why[i];
        if (order.Partly && why.Any(w => w.IsNone)) check.First = Reason.None;
        if (moving != null) return check;
        Reckon(order, check, prices);
        return check;
    }

    /// <summary>What it costs and whether it can be paid. In an order for as much as possible the things that are too expensive are left out, from the first on that is.</summary>
    private void Reckon(BuildOrder order, BuildCheck check, List<GoodsAmount>[] prices)
    {
        var why = (Reason[])check.Why;
        var sum = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var missing = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var has = new Dictionary<string, long>(StringComparer.Ordinal);
        for (int i = 0; i < why.Length; i++)
        {
            if (!why[i].IsNone) continue;
            bool short_ = false;
            foreach (var (good, count) in prices[i])
            {
                if (Funds == null || order.Quiet || (order.AsPlan && IsGoods(good))) continue;
                if (!has.TryGetValue(good, out long had)) has[good] = had = Has(order.Player, good);
                long needs = sum.GetValueOrDefault(good) + count;
                if (needs <= had) continue;
                short_ = true;
                missing[good] = Math.Max(missing.GetValueOrDefault(good), needs - had);
            }
            if (short_ && order.Partly)
            {
                why[i] = BuildReason.TooExpensive;
                continue;
            }
            foreach (var (good, count) in prices[i]) sum[good] = sum.GetValueOrDefault(good) + count;
        }
        check.Cost = Amounts(sum);
        check.Missing = Amounts(missing);
        if (missing.Count > 0 && check.First.IsNone && (!order.Partly || !why.Any(w => w.IsNone))) check.First = BuildReason.TooExpensive;

        static GoodsAmount[] Amounts(SortedDictionary<string, long> of) => of.Select(p => new GoodsAmount(p.Key, (int)Math.Min(p.Value, int.MaxValue))).ToArray();
    }

    /// <summary>Is it something people can carry to a site?</summary>
    private bool IsGoods(string name) => _world.EntityDefs.TryGet(name, out var def) && def.Carriable;

    /// <summary>The order things are built in: structure, lowest first, then what stands and hangs, then pipes.</summary>
    private int[] Sequence(IReadOnlyList<BuildItem> items) =>
        Enumerable.Range(0, items.Count).OrderBy(i => _known.TryGetValue(items[i].Def, out var k) ? k.Def.IsPiece ? 0 : k.Def.IsEntity ? 1 : 2 : 3)
            .ThenBy(i => items[i].Cell.Y).ThenBy(i => i).ToArray();

    private static CellShape ShapeOf(BuildForm form) => form == BuildForm.Slab ? CellShape.Slab : CellShape.Full;

    private void Put(Known k, BuildItem item, Along along)
    {
        var def = k.Def;
        if (def.IsPiece) along.Pieces[PieceOf(def.Form, item)] = (k.Id, def.Form != BuildForm.Slab);
        else if (def.Form == BuildForm.Pipe) along.Pipes[(item.Cell, _sim.Networks.Catalog.RootOf(k.Id))] = Turning.Sides(def.Sides, item.Rotation);
        else if (def.Form == BuildForm.Belt) along.Belts.Add(item.Cell);
        else if (def.Form == BuildForm.Stands)
        {
            foreach (var c in CellsOf(k, item))
            {
                along.Things[c] = k.Entity!;
                if (k.Entity!.Climb is { } climb) along.Climbs[c] = climb.Slopes ? item.Rotation & 3 : -1;
                if (k.Entity!.BlocksMovement) along.Bodies.Add(c);
            }
        }
        else
            foreach (var f in FacesOf(k, item))
            {
                along.Openings.Add(f);
                if (k.Entity!.Climb != null) along.Rungs.Add((f, SideOf(def.Form, item)));
            }
    }

    private static List<Int3> CellsOf(Known k, BuildItem item)
    {
        var cells = new List<Int3>();
        if (k.Def.Form == BuildForm.Stands)
        {
            EntityStore.Footprint(k.Entity!, item.Cell, item.Rotation, cells);
            return cells;
        }
        var size = SizeOf(k, item.Rotation);
        for (int y = 0; y < size.Y; y++)
        for (int z = 0; z < size.Z; z++)
        for (int x = 0; x < size.X; x++)
            cells.Add(item.Cell + new Int3(x, y, z));
        return cells;
    }

    private static List<FaceRef> FacesOf(Known k, BuildItem item)
    {
        var faces = new List<FaceRef>();
        var first = k.Def.Form == BuildForm.InFloor ? new FaceRef(item.Cell, Axis.Y) : FaceOf(item);
        EntityStore.Faces(k.Entity!, first.Cell, first.Axis, faces);
        return faces;
    }

    private Reason WhyNot(Known k, BuildItem item, BuildOrder order, Along along)
    {
        var def = k.Def;
        var cells = CellsOf(k, item);
        foreach (var c in cells)
            if (Outside(Bounds, c) || Outside(_sim.Structure.Bounds, c)) return BuildReason.OutOfBounds;
        if (order.By is { } by && !cells.Exists(c => Math.Max(Math.Max(Math.Abs(c.X - by.Cell.X), Math.Abs(c.Z - by.Cell.Z)), Math.Abs(c.Y - by.Cell.Y)) <= Reach))
            return Reason.OutOfReach;

        if (def.IsPiece)
        {
            var piece = PieceOf(def.Form, item);
            if (along.Pieces.ContainsKey(piece)) return order.AsPlan ? BuildReason.AlreadyPlanned : BuildReason.NoSpace;
            if (piece.IsFace ? along.Openings.Contains(new FaceRef(piece.Cell, piece.Axis)) : along.Bodies.Contains(piece.Cell)) return BuildReason.EntityInTheWay;
            var flags = BuildFlags.IgnoreSupport; // comes afterwards, for all together
            if (def.AllowsFill || order.AsPlan) flags |= BuildFlags.IgnoreFill;
            if (order.AsPlan) flags |= BuildFlags.IgnoreAgents;
            return BuildReason.Of(_sim.Structure.CanPlace(piece, k.Id, ShapeOf(def.Form), flags));
        }
        if (def.Form == BuildForm.Pipe)
        {
            if (along.Pipes.ContainsKey((item.Cell, _sim.Networks.Catalog.RootOf(k.Id)))) return order.AsPlan ? BuildReason.AlreadyPlanned : BuildReason.NoSpace;
            if (_sim.Networks.TryGetSegment(item.Cell, k.Id, out _)) return BuildReason.NoSpace;
            return !_sim.Networks.Catalog.Kinds[k.Id].Embedded && FullAt(item.Cell, along) ? BuildReason.NoSpace : Reason.None;
        }
        if (def.Form is BuildForm.Stands or BuildForm.Belt && !order.AsPlan && _sim.MoversIfAny is { } movers && cells.Exists(movers.Sweeps)) return BuildReason.MoverInTheWay;
        if (def.Form == BuildForm.Belt)
        {
            if (along.Belts.Contains(item.Cell)) return order.AsPlan ? BuildReason.AlreadyPlanned : BuildReason.NoSpace;
            if (LiesThere(order, item, out _)) return Reason.None;
            if (_sim.Belts.TryGet(item.Cell, out _) || FullAt(item.Cell, along)) return BuildReason.NoSpace;
            if (along.Bodies.Contains(item.Cell)) return BuildReason.EntityInTheWay;
            foreach (var e in _world.Entities.At(item.Cell)) if (e.Def.BlocksMovement && !e.Def.FaceMounted) return BuildReason.EntityInTheWay;
            return order.AsPlan || def.Floats || def.Way != BeltWay.Ahead || FloorIn(item.Cell, along) || FullAt(item.Cell + Int3.Down, along) ? Reason.None : BuildReason.Unsupported;
        }
        return def.Form == BuildForm.Stands ? WhyNotStand(k, item, cells, order, along) : WhyNotHang(k, item, order, along);
    }

    /// <summary>Is this the piece of belt that an order <see cref="BuildOrder.GoesOn"/> from?</summary>
    private bool LiesThere(BuildOrder order, BuildItem item, out BeltPiece belt)
    {
        belt = default;
        return order is { GoesOn: true, AsPlan: false } && ReferenceEquals(item, order.Items[0]) && _known[item.Def].Def is { Form: BuildForm.Belt, Way: BeltWay.Ahead, Splits: false } def
            && _sim.Belts.TryGet(item.Cell, out belt) && belt.Kind == def.Thing;
    }

    private static bool Outside((Int3 Min, Int3 Max)? bounds, Int3 c) =>
        bounds is { } b && (c.X < b.Min.X || c.Y < b.Min.Y || c.Z < b.Min.Z || c.X > b.Max.X || c.Y > b.Max.Y || c.Z > b.Max.Z);

    private bool FullAt(Int3 cell, Along along) => _world.IsFullSolid(cell) || (along.Pieces.TryGetValue(Piece.Block(cell), out var p) && p.Full);

    private bool FloorIn(Int3 cell, Along along) =>
        _world.HasFloorIn(cell) || along.Pieces.ContainsKey(Piece.Face(cell, Axis.Y)) || along.Pieces.ContainsKey(Piece.Block(cell));

    private Reason WhyNotStand(Known k, BuildItem item, List<Int3> cells, BuildOrder order, Along along)
    {
        var type = k.Entity!;
        var store = _world.Entities;
        if (!store.CanPlaceInCells(type, item.Cell, item.Rotation, along.Ignore)) return BuildReason.NoSpace;
        foreach (var c in cells)
        {
            if (FullAt(c, along)) return BuildReason.NoSpace;
            if (type.BlocksMovement && (along.Belts.Contains(c) || _sim.BeltsIfAny?.Has(c) == true)) return BuildReason.NoSpace;
            if (type.BlocksMovement && along.Bodies.Contains(c)) return order.AsPlan ? BuildReason.AlreadyPlanned : BuildReason.NoSpace;
            // No thin wall or floor may run through the middle of it.
            for (var axis = Axis.X; axis <= Axis.Z; axis++)
            {
                var other = new FaceRef(c, axis).Opposite;
                if (cells.Contains(other) && (_world.GetFace(c, axis) != MaterialTable.Air || along.Pieces.ContainsKey(Piece.Face(c, axis)) || store.OnFace(c, axis).Count > 0)) return BuildReason.NoSpace;
            }
        }
        // Not twice in one cell: it is in nobody's way, so nothing else would say so.
        if (type.Climb != null)
            foreach (var c in cells)
                if (along.Climbs.ContainsKey(c)) return order.AsPlan ? BuildReason.AlreadyPlanned : BuildReason.NoSpace;
                else foreach (var other in store.At(c)) if (other != along.Ignore && other.Def.Climb != null) return BuildReason.NoSpace;
        if (order.AsPlan) return Reason.None;
        if (type.BlocksMovement || type.Climb is { Slopes: true })
            foreach (var c in cells)
            {
                if (_sim.Structure.CellOccupied?.Invoke(c) == true) return BuildReason.AgentInTheWay;
                if (!k.Def.AllowsFill && _world.GetFill(c).Amt > 0) return BuildReason.FillInTheWay;
            }
        if (k.Def.Floats) return Reason.None;
        if (type.Climb != null && store.ClimbHolds(type, item.Cell, item.Rotation, along.Ignore, c => FloorIn(c, along) || FullAt(c + Int3.Down, along),
            (c, turn) => along.Climbs.TryGetValue(c, out int planned) && planned == turn)) return Reason.None;
        var feet = new List<Int3>();
        EntityStore.Feet(type, item.Cell, item.Rotation, feet);
        foreach (var c in feet)
        {
            if (FloorIn(c, along)) continue;
            var below = c + Int3.Down;
            if (FullAt(below, along) || along.Bodies.Contains(below)) continue;
            bool carried = false;
            foreach (var other in store.At(below)) carried |= other != along.Ignore && other.Def.BlocksMovement && !other.Def.FaceMounted;
            if (!carried) return BuildReason.Unsupported;
        }
        return Reason.None;
    }

    private Reason WhyNotHang(Known k, BuildItem item, BuildOrder order, Along along)
    {
        var faces = FacesOf(k, item);
        var side = SideOf(k.Def.Form, item);
        if (!_world.Entities.CanPlaceOnFace(k.Entity!, faces[0].Cell, faces[0].Axis, side, along.Ignore)) return BuildReason.NoSpace;
        foreach (var f in faces)
        {
            if (along.Openings.Contains(f)) return order.AsPlan ? BuildReason.AlreadyPlanned : BuildReason.NoSpace;
            // A door needs a gap; a lamp needs room on its side of the wall.
            if (side == FaceSide.Both ? _world.GetFace(f.Cell, f.Axis) != MaterialTable.Air || along.Pieces.ContainsKey(Piece.Face(f.Cell, f.Axis)) || (FullAt(f.Cell, along) && FullAt(f.Opposite, along))
                : FullAt(side == FaceSide.Positive ? f.Cell : f.Opposite, along)) return BuildReason.NoSpace;
        }
        return order.AsPlan || k.Def.Floats || _sim.Structure.WouldHold(faces, side, StructureSim.Under(k.Entity!, item.Cell.Y), along.Pieces)
            || k.Entity!.Climb != null && _world.Entities.ClimbHangs(faces, side, along.Ignore, on => _sim.Structure.WouldHold(on, side, item.Cell.Y, along.Pieces), f => along.Rungs.Contains((f, side)))
            ? Reason.None : BuildReason.Unsupported;
    }

    private static FaceSide SideOf(BuildForm form, BuildItem item) => form == BuildForm.OnWall ? SideOf(item) : FaceSide.Both;

    // ---- what it belongs on ----

    /// <summary>
    /// Whether something would stand on what it belongs on (<see cref="BuildDef.SitsOn"/>) with all of its footprint. Not whether there is room for it. False for what belongs
    /// on nothing in particular.
    /// </summary>
    public bool Sits(string def, Int3 cell, int rotation = 0) => _known.TryGetValue(def, out var k) && Sits(k, new BuildItem(def, cell, rotation), new Along());

    private bool Sits(Known k, BuildItem item, Along along)
    {
        if (k.Def.SitsOn.Count == 0) return false;
        var feet = new List<Int3>();
        EntityStore.Feet(k.Entity!, item.Cell, item.Rotation, feet);
        foreach (var c in feet)
        {
            bool on = false;
            foreach (string name in k.Def.SitsOn) on = on || IsBelow(name, c, along);
            if (!on) return false;
        }
        return true;
    }

    private bool IsBelow(string name, Int3 cell, Along along)
    {
        var below = cell + Int3.Down;
        foreach (var e in _world.Entities.At(below)) if (e != along.Ignore && e.Def.Name == name) return true;
        bool there = along.Things.TryGetValue(below, out var thing);
        if (there && thing!.Name == name) return true;
        if (Nets is { } nets && nets.Catalog.TryKindId(name, out ushort kind))
        {
            if (nets.TryGetSegment(below, kind, out _) || along.Pipes.ContainsKey((below, nets.Catalog.RootOf(kind)))) return true;
            // A vessel of the same order is filled only once it stands.
            if (there && _sim.MachinesIfAny?.DefOf(thing!.Name)?.Vessel is { } vessel && nets.Catalog.TryKindId(vessel, out ushort holds) && nets.Catalog.RootOf(holds) == nets.Catalog.RootOf(kind)) return true;
        }
        if (!_world.Materials.TryId(name, out ushort material)) return false;
        if (_world.GetSolid(below) == material || along.Pieces.TryGetValue(Piece.Block(below), out var piece) && piece.Mat == material) return true;
        // On water is where it ends: with a little of it around the feet, but not down in it.
        return _world.GetFill(below) is { Amt: > 0 } fill && fill.Mat == material && !(_world.GetFill(cell) is { Amt: > 127 } over && over.Mat == material);
    }

    // ---- connections ----

    /// <summary>
    /// Everything a machine would take in or give out if it stood there, side by side: what, which way, through which cell, and whether something
    /// is there for it already. For the picture of what is about to be built. A gauge says what it would read.
    /// </summary>
    public IReadOnlyList<BuildConnection> Connections(string def, Int3 cell, int rotation = 0)
    {
        _ = Nets; // pipes that came with a file count
        return _known.TryGetValue(def, out var k) ? Connections(k.Entity, new BuildItem(def, cell, rotation), new Along()) : Array.Empty<BuildConnection>();
    }

    /// <summary>The same for a machine that stands there, also for one that nobody can build. Nothing for what is no machine or is carried.</summary>
    public IReadOnlyList<BuildConnection> Connections(Entity e)
    {
        _ = Nets;
        return e.Placement == EntityPlacement.Cells ? Connections(e.Def, new BuildItem(e.Def.Name, e.Cell, e.Rotation), new Along()) : Array.Empty<BuildConnection>();
    }

    private static readonly (NetworkSides Side, Int3 Way, NetworkSides Back)[] Ways =
    {
        (NetworkSides.XNeg, new(-1, 0, 0), NetworkSides.XPos), (NetworkSides.XPos, new(1, 0, 0), NetworkSides.XNeg),
        (NetworkSides.YNeg, new(0, -1, 0), NetworkSides.YPos), (NetworkSides.YPos, new(0, 1, 0), NetworkSides.YNeg),
        (NetworkSides.ZNeg, new(0, 0, -1), NetworkSides.ZPos), (NetworkSides.ZPos, new(0, 0, 1), NetworkSides.ZNeg),
    };

    private List<BuildConnection> Connections(EntityDef? entity, BuildItem item, Along along)
    {
        var list = new List<BuildConnection>();
        if (entity == null || _sim.MachinesIfAny?.DefOf(entity.Name) is not { } machine) return list;
        var size = entity.Size;
        if (machine.Reads is { } quantity)
        {
            var found = _sim.Machines.Watched(item.Cell, item.Rotation, quantity);
            var cell = found?.Cell ?? item.Cell + Turning.Ahead(item.Rotation);
            string what = MachineSim.NameOf(quantity);
            list.Add(new BuildConnection(found is { } f ? _sim.Networks.Catalog.Kinds[f.Kind].Name : what, item.Cell, SideTo(cell - item.Cell), found != null, NetworkPortRole.Input, what, cell));
            return list;
        }
        foreach (var c in machine.Connections)
        {
            ushort kind = _sim.Networks.Catalog.KindId(c.Kind);
            var cell = item.Cell + Turning.Cell(c.Cell, size, item.Rotation);
            var role = machine.Node == null ? c.Role : RoleOf(machine.Node, c.Port);
            string medium = _sim.Networks.Catalog.Kinds[kind].Medium;
            var sides = Turning.Sides(c.Sides, item.Rotation);
            foreach (var (side, way, back) in Ways)
            {
                if ((sides & side) == 0) continue;
                if (machine.Connections.Any(o => o.Kind == c.Kind && item.Cell + Turning.Cell(o.Cell, size, item.Rotation) == cell + way)) continue; // its own next piece
                bool joined = _sim.Networks.TryGetSegment(cell + way, kind, out var pipe) ? !pipe.Closed && (pipe.Sides & back) != 0
                    : along.Pipes.TryGetValue((cell + way, _sim.Networks.Catalog.RootOf(kind)), out var planned) && (planned & back) != 0;
                list.Add(new BuildConnection(c.Kind, cell, side, joined, role, medium, cell + way));
            }
        }
        if (machine.Intake is { } takes) Open(takes.Good, takes.Cell, NetworkPortRole.Input, _world.EntityDefs[takes.Good].Bulk);
        if (machine.Outlet is { } gives) Open(gives.Good, gives.Cell, NetworkPortRole.Output, null);
        if (machine.Arm is { } arm)
        {
            Open("", arm.From, NetworkPortRole.Input, null);
            Open("", arm.To, NetworkPortRole.Output, null);
        }
        if (machine.Node == null) return list;
        // Ports of its own node that are not laid by a connection reach out of it, into pipes and vessels alike.
        for (int p = 0; p < machine.Node.Ports.Count; p++)
        {
            var port = machine.Node.Ports[p];
            if (port.World)
            {
                Open(port.Medium, port.Offset, RoleOf(machine.Node, p), _sim.Networks.Catalog.HasMedium(port.Medium) ? _sim.Networks.Catalog.Mediums[_sim.Networks.Catalog.MediumId(port.Medium)].Material : null);
                continue;
            }
            if (machine.Connections.Any(c => c.Port == p)) continue;
            var inside = new Int3(Math.Clamp(port.Offset.X, 0, size.X - 1), Math.Clamp(port.Offset.Y, 0, size.Y - 1), Math.Clamp(port.Offset.Z, 0, size.Z - 1));
            var there = item.Cell + Turning.Cell(port.Offset, size, item.Rotation);
            bool joined = false;
            for (ushort kind = 0; kind < _sim.Networks.Catalog.Kinds.Count && !joined; kind++)
                joined = _sim.Networks.Plugs(port, kind) && (_sim.Networks.TryGetSegment(there, kind, out _) || along.Pipes.ContainsKey((there, _sim.Networks.Catalog.RootOf(kind))));
            var from = item.Cell + Turning.Cell(inside, size, item.Rotation);
            list.Add(new BuildConnection(port.Kind ?? port.Medium, from, SideTo(there - from), joined, RoleOf(machine.Node, p), port.Medium, there));
        }
        return list;

        // What goes into or comes out of the open world.
        void Open(string what, Int3 offset, NetworkPortRole role, string? material)
        {
            var inside = new Int3(Math.Clamp(offset.X, 0, size.X - 1), Math.Clamp(offset.Y, 0, size.Y - 1), Math.Clamp(offset.Z, 0, size.Z - 1));
            var from = item.Cell + Turning.Cell(inside, size, item.Rotation);
            var there = item.Cell + Turning.Cell(offset, size, item.Rotation);
            bool ready = role == NetworkPortRole.Input && material != null ? _world.GetFill(there) is var (mat, amount) && amount > 0 && _world.Materials[mat].Name == material : !FullAt(there, along);
            list.Add(new BuildConnection(what, from, SideTo(there - from), ready, role, what, there, World: true));
        }
    }

    /// <summary>Is there no pipe yet at an end that needs one? What comes from the open world or goes there does not count.</summary>
    private bool LacksConnection(Known k, BuildItem item, Along along) =>
        k.Def.NeedsConnection && Connections(k.Entity, item, along).Where(c => !c.World).GroupBy(c => (c.Kind, c.Cell)).Any(c => !c.Any(side => side.Joined));

    private static NetworkSides SideTo(Int3 way)
    {
        foreach (var w in Ways) if (w.Way == way) return w.Side;
        return NetworkSides.None;
    }

    /// <summary>Which way a port goes. Of the two ends of a passage that lets nothing back the first is the way in.</summary>
    private static NetworkPortRole RoleOf(NetworkNodeDef node, int port) => node.Ports[port].Role != NetworkPortRole.Through ? node.Ports[port].Role
        : node.Link!.OneWay || node.Ports[1].World ? port == 0 ? NetworkPortRole.Input : NetworkPortRole.Output : NetworkPortRole.Through;
}
