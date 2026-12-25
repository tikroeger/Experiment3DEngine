using Sim.Levels;

namespace Sim;

// Slabs that fall, walls that close, floors that slide away: a trap takes blocks out of the building and makes a
// mover of them (section 24 of DESIGN.md), which knows how to push, press and carry.
public sealed partial class TrapSim
{
    /// <summary>The two stops of what a trap slides: where it was built, and where the trap sends it.</summary>
    public const string Home = "home", Out = "out";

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
        foreach (var c in effect.Cells.SelectMany(b => b.Cells()).Distinct())
        {
            if (effect.Side is { } side)
            {
                var (at, axis) = Sides.FaceOf(c, side);
                if (_world.GetFace(at, axis) is var mat and not MaterialTable.Air && !faces.Exists(f => f.Offset == at - origin && f.Axis == axis)) faces.Add(new MoverFace(at - origin, axis, mat));
            }
            else if (_world.GetSolid(c) is var mat and not MaterialTable.Air) cells.Add(new MoverCell(c - origin, mat, _world.GetShape(c)));
        }
        if (cells.Count + faces.Count == 0) return; // it has been broken before

        // A trap waits for nobody: neither for who is walking on it nor for who stands in the way.
        var spec = new MoverSpec(effect.Name, new MoverBody(cells, faces), new[] { new MoverPoint(origin, Home, 0), new MoverPoint(origin + effect.By, Out, 0) })
        {
            Speed = effect.Speed, Carries = !effect.Drops, Rideable = false, MaxHoldTicks = 0, OnAgent = MoverRule.PushOrCrush, OnEntity = MoverRule.PushOrCrush,
        };
        Mover? mover = null;
        _world.BeginChange();
        try
        {
            foreach (var c in cells) _world.SetSolid(origin + c.Offset, MaterialTable.Air);
            foreach (var f in faces) _world.SetFace(origin + f.Offset, f.Axis, MaterialTable.Air);
            mover = _sim.Movers.Add(spec);
            if (mover != null) _sim.Movers.GoTo(mover, Out); // before anybody hears of it, who may throw or load a file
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
