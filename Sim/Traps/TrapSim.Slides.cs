using Sim.Levels;

namespace Sim;

// Slabs that fall, walls that close, floors that slide away: a trap takes blocks out of the building and makes a
// mover of them (section 24 of DESIGN.md), which knows how to push, press and carry.
public sealed partial class TrapSim
{
    /// <summary>The two stops of what a trap slides: where it was built, and where the trap sends it.</summary>
    public const string Home = "home", Out = "out";

    /// <summary>The movers that traps have made, by id, and whom each has pressed on since it last set out: that is told once.</summary>
    private readonly SortedDictionary<int, SortedSet<(bool Agent, int Id)>> _pressed = new();

    /// <summary>Called by the movers: does this one press on somebody or something for the first time since it set out? Always true for those no trap has made.</summary>
    internal bool PressesFirst(Mover mover, in MoverBlock on) =>
        !_pressed.TryGetValue(mover.Id, out var told) || told.Add(on.AgentId >= 0 ? (true, on.AgentId) : (false, Math.Max(on.EntityId, 0)));

    /// <summary>Called by the movers: this one sets out, arrives or turns round.</summary>
    internal void ClosesAnew(Mover mover)
    {
        if (_pressed.TryGetValue(mover.Id, out var told)) told.Clear();
    }

    private void Slide(TrapEffect effect)
    {
        if (_sim.Movers.Find(effect.Name) is { } there)
        {
            _sim.Movers.GoTo(there, Out);
            return;
        }
        var cells = new List<MoverCell>();
        var faces = new List<MoverFace>();
        var origin = effect.Cells[0].Min;
        // What a mover is made of stays with it: of that there would be one too many as soon as either sets out.
        foreach (var c in effect.Cells.SelectMany(b => b.Cells()).Distinct())
        {
            if (effect.Side is { } side)
            {
                var (at, axis) = Sides.FaceOf(c, side);
                if (_world.GetFace(at, axis) is var mat and not MaterialTable.Air && _sim.Movers.OwnerOfFace(new FaceRef(at, axis)) == null && !faces.Exists(f => f.Offset == at - origin && f.Axis == axis)) faces.Add(new MoverFace(at - origin, axis, mat));
            }
            else if (_world.GetSolid(c) is var mat and not MaterialTable.Air && _sim.Movers.OwnerOfBlock(c) == null) cells.Add(new MoverCell(c - origin, mat, _world.GetShape(c)));
        }
        if (cells.Count + faces.Count == 0) return; // it has been broken before, or slides already under another name

        // A trap waits for nobody: neither for who is walking on it nor for who stands in the way.
        var spec = new MoverSpec(effect.Name, new MoverBody(cells, faces), new[] { new MoverPoint(origin, Home, 0), new MoverPoint(origin + effect.By, Out, 0) })
        {
            Speed = effect.Speed, Carries = !effect.Drops, Rideable = false, MaxHoldTicks = 0, OnAgent = MoverRule.PushOrCrush, OnEntity = MoverRule.PushOrCrush,
        };
        Mover? mover = null;
        var pieces = cells.ConvertAll(c => Piece.Block(origin + c.Offset));
        pieces.AddRange(faces.ConvertAll(f => Piece.Face(origin + f.Offset, f.Axis)));
        _world.BeginChange();
        try
        {
            var hanging = _world.Entities.Count == 0 ? [] : _sim.Structure.HangingOn(pieces);
            foreach (var c in cells) _world.SetSolid(origin + c.Offset, MaterialTable.Air);
            foreach (var f in faces) _world.SetFace(origin + f.Offset, f.Axis, MaterialTable.Air);
            hanging.RemoveAll(_sim.Structure.IsHeld);
            mover = _sim.Movers.Add(spec);
            if (mover != null)
            {
                _pressed[mover.Id] = new();
                foreach (var e in hanging)
                    if ((IsAhead(e, effect.By) && !LiesFlat(e, mover, effect.By)) || !_sim.Movers.Attach(mover, e)) _sim.Structure.LetGo(e);
                _sim.Movers.GoTo(mover, Out); // before anybody hears of it, who may throw or load a file
            }
        }
        finally
        {
            if (mover == null) // no room, such as for a wall with water in it: it stays what it was
            {
                foreach (var c in cells) _world.SetSolid(origin + c.Offset, c.Material, c.Shape);
                foreach (var f in faces) _world.SetFace(origin + f.Offset, f.Axis, f.Material);
            }
            _world.EndChange();
        }
    }

    /// <summary>
    /// What is wrong with a trap that slides cells where a part of a mover stands now, a cabin or a lift; null if none does. Not
    /// what traps slide: of two that slide the same place under two names the first has it.
    /// </summary>
    internal static string? TakesFromMover(Simulation sim, TrapDef def)
    {
        if (sim.MoversIfAny is not { } movers) return null;
        foreach (var e in TrapText.SlideLines(def))
        {
            if (movers.Find(e.Name) != null) continue; // there already, and is only sent
            foreach (var c in e.Cells.SelectMany(b => b.Cells()))
            {
                Mover? owner;
                if (e.Side is { } side)
                {
                    var (at, axis) = Sides.FaceOf(c, side);
                    owner = movers.OwnerOfFace(new FaceRef(at, axis));
                }
                else owner = movers.OwnerOfBlock(c);
                if (owner != null && sim.TrapsIfAny?._pressed.ContainsKey(owner.Id) != true)
                    return $"'{TrapText.Write(e)}' would take a part of the mover '{owner.Name}' with it, at {c.X},{c.Y},{c.Z}. A slide moves parts of the building only: leave that out, or send the mover itself with 'move {owner.Name} <stop>'";
            }
        }
        return null;
    }

    /// <summary>Is a thing on the side of a wall that goes first?</summary>
    private static bool IsAhead(Entity e, Int3 way) => e.Side != FaceSide.Both
        && (e.Axis switch { Axis.X => way.X, Axis.Y => way.Y, _ => way.Z }) is var along and not 0 && along > 0 == (e.Side == FaceSide.Positive);

    /// <summary>
    /// Has a thing ahead of a mover the body behind all of it? Then it is as flat as that, and has room wherever the
    /// body has, also between it and what it closes against. What juts out would run into things the body passes.
    /// </summary>
    private bool LiesFlat(Entity e, Mover mover, Int3 way)
    {
        bool up = way.X + way.Y + way.Z > 0;
        foreach (var f in _world.Entities.FacesOf(e))
            if (!mover.FaceAt.ContainsKey(new FaceRef(f.Cell - mover.Origin, f.Axis)) && !mover.SolidAt.ContainsKey((up ? f.Opposite : f.Cell) - mover.Origin)) return false;
        return true;
    }

    private void Move(TrapEffect effect)
    {
        if (_sim.MoversIfAny?.Find(effect.Name) is not { } mover) return;
        switch (effect.Order)
        {
            case "start": _sim.Movers.Start(mover); break;
            case "stop": _sim.Movers.Stop(mover); break;
            case "reverse": _sim.Movers.Reverse(mover); break;
            default: _sim.Movers.GoTo(mover, effect.Order); break;
        }
    }
}
