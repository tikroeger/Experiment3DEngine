namespace Sim;

// Construction: placing and removing pieces through one checked path, and blueprints.
public sealed partial class StructureSim
{
    /// <summary>
    /// Asked whether somebody's body is in a cell (feet or head). <see cref="Simulation.Structure"/>
    /// answers it from the agents; a world without agents leaves it null and nothing is in the way.
    /// </summary>
    public Func<Int3, bool>? CellOccupied { get; set; }

    /// <summary>Asked whether a mover on its way is in a cell or about to be, or what rides on it.</summary>
    internal Func<Int3, bool>? CellSwept { get; set; }

    /// <summary>Cells outside this inclusive box cannot be built in. Null (the default) allows everywhere.</summary>
    public (Int3 Min, Int3 Max)? Bounds { get; set; }

    private static bool Has(BuildFlags flags, BuildFlags flag) => (flags & flag) != 0;

    /// <summary>
    /// Whether a piece could be placed, and if not, why. In this order: the material must be
    /// a solid; only blocks may be half blocks; the cell must lie in <see cref="Bounds"/>; the
    /// place must be free; the cell not protected; no mover may be on its way through it, nor what
    /// it carries (no flag builds into one either); nobody may stand there (a block or half
    /// block in a cell somebody's feet or head is in, a thin floor through somebody's middle;
    /// thin walls are never refused for this); no entity may be in the cell of a block or in
    /// the opening a wall or floor would close; a block's cell must hold no fill; and, where
    /// support is on, the piece must have something to hold it up.
    /// </summary>
    public BuildResult CanPlace(Piece piece, ushort material, CellShape shape = CellShape.Full, BuildFlags flags = BuildFlags.None) =>
        CanPlace(piece, material, shape, flags, planning: false);

    private BuildResult CanPlace(Piece piece, ushort material, CellShape shape, BuildFlags flags, bool planning)
    {
        if (material == MaterialTable.Air || material >= _world.Materials.Count || _world.Materials[material].Kind != MaterialKind.Solid)
            return BuildResult.InvalidMaterial;
        if (piece.Part > PiecePart.FaceZ || shape > CellShape.Slab || (piece.IsFace && shape != CellShape.Full))
            return BuildResult.InvalidShape;
        var c = piece.Cell;
        if (Bounds is { } b && (c.X < b.Min.X || c.Y < b.Min.Y || c.Z < b.Min.Z || c.X > b.Max.X || c.Y > b.Max.Y || c.Z > b.Max.Z))
            return BuildResult.OutOfBounds;
        if (Read(piece).Mat != MaterialTable.Air) return BuildResult.Occupied;
        if (!Has(flags, BuildFlags.IgnoreProtection) && IsProtected(piece)) return BuildResult.Protected;
        // A wall is in a mover's way only if that is on both sides of it, going through.
        if (!planning && CellSwept is { } swept && swept(c) && (!piece.IsFace || swept(new FaceRef(c, piece.Axis).Opposite)))
            return BuildResult.MoverInTheWay;
        if (!Has(flags, BuildFlags.IgnoreAgents) && CellOccupied is { } occupied)
        {
            if (!piece.IsFace ? occupied(c) : piece.Part == PiecePart.FaceY && occupied(c) && occupied(c + Int3.Down))
                return BuildResult.AgentInTheWay;
        }
        // No flag builds through an entity: it would end up inside a block or cut by a wall.
        if (!planning && EntityInTheWay(piece)) return BuildResult.EntityInTheWay;
        if (!piece.IsFace && !Has(flags, BuildFlags.IgnoreFill) && _world.GetFill(c).Amt > 0) return BuildResult.FillInTheWay;
        if (Enabled && !Has(flags, BuildFlags.IgnoreSupport) && !WouldBeSupported(piece, material, shape))
            return BuildResult.Unsupported;
        return BuildResult.Ok;
    }

    /// <summary>
    /// Places a block, half block or thin wall or floor if <see cref="CanPlace"/> allows it,
    /// and raises <see cref="Placed"/>. Builder games and level scripts both build through
    /// here; scripts usually pass <see cref="BuildFlags.Force"/>. Gas in the cell of a full
    /// block is displaced without a trace, as by <see cref="World.SetSolid"/>.
    /// </summary>
    public BuildResult Place(Piece piece, ushort material, CellShape shape = CellShape.Full, BuildFlags flags = BuildFlags.None)
    {
        var result = CanPlace(piece, material, shape, flags);
        if (result == BuildResult.Ok) DoPlace(piece, material, shape);
        return result;
    }

    private void DoPlace(Piece piece, ushort material, CellShape shape, Blueprint? plan = null)
    {
        _world.ChangeAndTell(() => PlaceQuietly(piece, material, shape),
        () => Placed?.Invoke(new BuiltEvent(piece, material, shape)),
        () => { if (plan != null) BlueprintCompleted?.Invoke(plan); });
    }

    /// <summary>
    /// Whether a piece could be taken away whole: something must be there, the cell must not
    /// be protected, and nobody may be standing on it (on a block or half block, or on a thin
    /// floor).
    /// </summary>
    public BuildResult CanRemove(Piece piece, BuildFlags flags = BuildFlags.None)
    {
        if (Read(piece).Mat == MaterialTable.Air) return BuildResult.NothingThere;
        if (!Has(flags, BuildFlags.IgnoreProtection) && IsProtected(piece)) return BuildResult.Protected;
        if (!Has(flags, BuildFlags.IgnoreAgents) && CellOccupied is { } occupied)
        {
            var c = piece.Cell;
            if (!piece.IsFace ? occupied(c) || occupied(c + Int3.Up) : piece.Part == PiecePart.FaceY && occupied(c))
                return BuildResult.AgentInTheWay;
        }
        return BuildResult.Ok;
    }

    /// <summary>
    /// Takes a piece away whole if <see cref="CanRemove"/> allows it: no debris, any damage on
    /// it forgotten, and <see cref="Removed"/> raised with what it was, so that a builder game
    /// can hand the material back. Where support is on, what rested on it is checked.
    /// </summary>
    public BuildResult Remove(Piece piece, BuildFlags flags = BuildFlags.None)
    {
        var result = CanRemove(piece, flags);
        if (result != BuildResult.Ok) return result;
        var (mat, shape) = Read(piece);
        var unseated = new List<EntityUnseatedEvent>();
        int resets = _resets;
        _world.ChangeAndTell(() => RemoveQuietly(piece, unseated),
        () => Announce(unseated, resets),
        () => Removed?.Invoke(new BuiltEvent(piece, mat, shape)));
        return BuildResult.Ok;
    }

    // ---- as part of a larger change (Builder) ----
    // Nobody is told here; whoever makes the change does so when it is whole, with the Tell calls.

    internal void PlaceQuietly(Piece piece, ushort material, CellShape shape)
    {
        _damage.Remove(piece);
        if (piece.IsFace) _world.SetFace(piece.Cell, piece.Axis, material);
        else
        {
            if (shape == CellShape.Full) FillDestroyed += _world.GetFill(piece.Cell).Amt;
            _world.SetSolid(piece.Cell, material, shape);
        }
        Touched(piece);
    }

    internal BuiltEvent RemoveQuietly(Piece piece, List<EntityUnseatedEvent> unseated)
    {
        var (mat, shape) = Read(piece);
        _damage.Remove(piece);
        _unstable.Remove(piece);
        Clear(piece);
        Touched(piece);
        SettleEntitiesAfter(piece, unseated);
        return new BuiltEvent(piece, mat, shape);
    }

    /// <summary>Lets go of what stood on something that is gone or has moved away from a cell.</summary>
    internal void SettleQuietly(Int3 cell, List<EntityUnseatedEvent> unseated)
    {
        var work = new List<Entity>(_world.Entities.At(cell));
        work.AddRange(_world.Entities.At(cell + Int3.Up));
        if (work.Count > 0) Settle(work, unseated);
    }

    internal void TellPlaced(BuiltEvent what) => Placed?.Invoke(what);
    internal void TellRemoved(BuiltEvent what) => Removed?.Invoke(what);
    internal void TellUnseated(EntityUnseatedEvent what) => EntityUnseated?.Invoke(what);
    internal void TellBlueprint(Blueprint plan, bool completed)
    {
        if (completed) BlueprintCompleted?.Invoke(plan);
        else BlueprintChanged?.Invoke(plan);
    }

    internal void TellCancelled(Blueprint plan) => BlueprintCancelled?.Invoke(plan);

    /// <summary>Takes a blueprint out whose piece the caller places.</summary>
    internal void TakeBlueprint(Blueprint plan)
    {
        _blueprints.Remove(plan.Id);
        _planned.Remove(plan.Piece);
        _blocked.Remove(plan.Id);
    }

    // ---- blueprints ----

    private readonly SortedDictionary<int, Blueprint> _blueprints = new();
    private readonly Dictionary<Piece, int> _planned = new();
    private readonly SortedSet<int> _blocked = new();
    private readonly List<int> _retry = new();
    private int _nextBlueprint = 1;

    /// <summary>A blueprint was planned, received material, or became blocked or unblocked.</summary>
    public event Action<Blueprint>? BlueprintChanged;
    /// <summary>A blueprint's piece was placed (after <see cref="Placed"/>); the blueprint is gone.</summary>
    public event Action<Blueprint>? BlueprintCompleted;
    /// <summary>A blueprint was cancelled; its <see cref="Blueprint.Progress"/> is what to hand back.</summary>
    public event Action<Blueprint>? BlueprintCancelled;

    /// <summary>All blueprints, in the order they were planned.</summary>
    public IReadOnlyCollection<Blueprint> Blueprints => _blueprints.Values;

    public Blueprint? GetBlueprint(int id) => _blueprints.GetValueOrDefault(id);

    public Blueprint? BlueprintAt(Piece piece) => _planned.TryGetValue(piece, out int id) ? _blueprints[id] : null;

    /// <summary>Units of material a blueprint asks for unless told otherwise: 255 for a block, 127 for a half block, 63 for a thin wall or floor.</summary>
    public static int DefaultCost(Piece piece, CellShape shape) => piece.IsFace ? 63 : shape == CellShape.Slab ? 127 : 255;

    /// <summary>
    /// Plans a piece: a blueprint that asks for <paramref name="required"/> units of material
    /// (0 takes <see cref="DefaultCost"/>) and is built when they have been brought. Refused
    /// if the piece could never be placed there (wrong material or shape, out of bounds,
    /// occupied, protected) or is planned already. Agents, entities, fill and support are only checked
    /// when it comes to placing.
    ///
    /// A blueprint is data only. Nothing in the engine works on it: whatever carries material
    /// to the site (a work order of an agent, a game's own rule) calls <see cref="Contribute"/>.
    /// </summary>
    public BuildResult Plan(Piece piece, ushort material, out Blueprint? blueprint, CellShape shape = CellShape.Full, int required = 0)
    {
        blueprint = null;
        if (required < 0) throw new ArgumentOutOfRangeException(nameof(required));
        var result = CanPlace(piece, material, shape, BuildFlags.IgnoreAgents | BuildFlags.IgnoreFill | BuildFlags.IgnoreSupport, planning: true);
        if (result != BuildResult.Ok) return result;
        if (_planned.ContainsKey(piece)) return BuildResult.AlreadyPlanned;
        blueprint = new Blueprint(_nextBlueprint++, piece, material, shape, required == 0 ? DefaultCost(piece, shape) : required);
        _blueprints[blueprint.Id] = blueprint;
        _planned[piece] = blueprint.Id;
        using (_world.Telling()) BlueprintChanged?.Invoke(blueprint);
        return BuildResult.Ok;
    }

    /// <summary>
    /// Brings material to a blueprint. Returns how much of <paramref name="amount"/> was taken:
    /// never more than is still missing, and 0 for an unknown blueprint. When nothing is
    /// missing any more the piece is placed through <see cref="Place"/>; if that is refused for
    /// now (somebody in the way, fill, no support) the blueprint stays, says why in
    /// <see cref="Blueprint.Blocked"/>, and is tried again on every step.
    /// </summary>
    public int Contribute(int blueprintId, int amount)
    {
        if (!_blueprints.TryGetValue(blueprintId, out var bp)) return 0;
        int taken = Math.Clamp(amount, 0, bp.Missing);
        if (taken == 0 && bp.Missing > 0) return 0;
        bp.Progress += taken;
        if (bp.Missing == 0) TryComplete(bp, announce: taken > 0);
        else using (_world.Telling()) BlueprintChanged?.Invoke(bp);
        return taken;
    }

    /// <summary>Drops a blueprint. Returns the material brought so far, for the game to hand back; 0 if there was none.</summary>
    public int Cancel(int blueprintId)
    {
        if (!_blueprints.Remove(blueprintId, out var bp)) return 0;
        _planned.Remove(bp.Piece);
        _blocked.Remove(blueprintId);
        using (_world.Telling()) BlueprintCancelled?.Invoke(bp);
        return bp.Progress;
    }

    private void TryComplete(Blueprint bp, bool announce)
    {
        var result = CanPlace(bp.Piece, bp.Material, bp.Shape);
        if (result != BuildResult.Ok)
        {
            bool changed = bp.Blocked != result;
            bp.Blocked = result;
            _blocked.Add(bp.Id);
            using (_world.Telling()) if (changed || announce) BlueprintChanged?.Invoke(bp);
            return;
        }
        _blueprints.Remove(bp.Id);
        _planned.Remove(bp.Piece);
        _blocked.Remove(bp.Id);
        bp.Blocked = BuildResult.Ok;
        DoPlace(bp.Piece, bp.Material, bp.Shape, bp);
    }

    private void RetryBlocked()
    {
        _retry.Clear();
        _retry.AddRange(_blocked);
        int resets = _resets;
        foreach (int id in _retry)
        {
            if (_blueprints.TryGetValue(id, out var bp)) TryComplete(bp, announce: false);
            if (resets != _resets) return; // a handler loaded another state
        }
    }
}
