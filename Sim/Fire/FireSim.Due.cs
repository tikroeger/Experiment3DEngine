namespace Sim;

// What a fire still owes. A step of the fire, or putting one out, is one change of the world
// (World.BeginChange): no handler runs before all of it is done. What cannot be part of that,
// because it raises events other than those about cells, is written down here meanwhile and
// done afterwards, in order: a burnt entity goes, what stood on a burnt post is looked at, and
// the fire's own events are raised. The list is in the save, so a handler of a cell event finds
// it there, and what a handler that throws has cut short is finished at the start of the next step.
public sealed partial class FireSim
{
    private enum Tell : byte { Ignited, BurntOut, Extinguished }

    private sealed class Due
    {
        public Tell Tell;
        /// <summary>The fire, as its event tells it.</summary>
        public FireInfo Info;
        /// <summary>Why it went out.</summary>
        public FireEnd Why;
        /// <summary>Burnt out, and still to do: the entity is to be removed, or what the piece held up is to be looked at.</summary>
        public bool Clear;
        /// <summary>How many events of the fire it was raised inside of. Not saved: after a load it starts from the outside.</summary>
        public int Depth;
        /// <summary>Which of those in the file it was, while one is loaded; see FireSim.Sides.cs.</summary>
        public int InFile = -1;
    }

    private readonly Queue<Due> _due = new();
    private bool _telling;
    /// <summary>The <see cref="Due.Depth"/> of the event being raised, 0 if none is.</summary>
    private int _depth;

    private bool IsBeingTaken(FireTarget t)
    {
        if (t.Part != FirePart.Entity) return false;
        foreach (var due in _due)
            if (due.Clear && due.Info.Target == t) return true;
        return false;
    }

    private void Announce(Tell tell, in FireInfo info, FireEnd why = default, bool clear = false) =>
        _due.Enqueue(new Due { Tell = tell, Info = info, Why = why, Clear = clear, Depth = _depth + 1 });

    /// <summary>
    /// Does and tells all that is due. Not in the middle of a change of the world, nor inside
    /// itself: what a handler sets on fire or puts out is told after what was due before it.
    /// </summary>
    private void TellDue()
    {
        if (_telling || !_world.IsWhole) return;
        int generation = _generation;
        _telling = true;
        using var telling = _world.Telling();
        try
        {
            while (_due.TryPeek(out var due))
            {
                if (due.Clear)
                {
                    // Crossed off afterwards: doing it twice does no harm.
                    var t = due.Info.Target;
                    if (t.Part != FirePart.Entity) StructureGone?.Invoke(t.Cell);
                    else if (_world.Entities.Get(t.EntityId) is { } entity) _world.Entities.Remove(entity);
                    if (generation != _generation) return;
                    due.Clear = false;
                }
                _due.Dequeue();
                _depth = due.Depth;
                switch (due.Tell)
                {
                    case Tell.Ignited: Ignited?.Invoke(due.Info); break;
                    case Tell.BurntOut: BurntOut?.Invoke(due.Info); break;
                    default: Extinguished?.Invoke(due.Info, due.Why); break;
                }
                if (generation != _generation) return;
                _depth = 0;
            }
        }
        finally
        {
            _telling = false;
            _depth = 0;
        }
    }

    // ---- what a fire does to the world; only within a change ----

    /// <summary>
    /// The one place where fire removes a block or thin wall. It leaves no debris as when broken;
    /// the ash is ours. (Fill is taken away as it burns, an entity when <see cref="Due.Clear"/> is
    /// done.) True if there is something to do afterwards.
    /// </summary>
    private bool TakeAway(FireTarget t, Flammability burn)
    {
        if (t.Part == FirePart.Entity) return true;
        if (t.Part == FirePart.Fill) return false;
        ushort becomes = MaterialTable.Air;
        if (burn.Becomes is { } name && _world.Materials.TryId(name, out ushort id) && _world.Materials[id].Kind == MaterialKind.Solid)
            becomes = id;
        if (t.Part == FirePart.Block) _world.SetSolid(t.Cell, becomes, _world.GetShape(t.Cell));
        else _world.SetFace(t.Cell, t.Axis, becomes);
        return becomes == MaterialTable.Air;
    }

    /// <summary>What so many units of fuel give off goes into the cells of air at the fire, the one highest up first, as far as there is room.</summary>
    private void GiveOff(Flammability burn, int used, List<Int3> air)
    {
        if (used == 0) return;
        foreach (var give in burn.Gives)
        {
            if (give.PerUnit <= 0 || !_world.Materials.TryId(give.Gas, out ushort gas) || _world.Materials[gas].Kind != MaterialKind.Gas) continue;
            long left = (long)used * give.PerUnit;
            GasMade = Sum(GasMade, left);
            foreach (var c in air)
            {
                if (left == 0) break;
                left -= _world.AddGas(c, gas, (int)Math.Min(left, World.GasMax / World.GasScale));
            }
            GasLost = Sum(GasLost, left);
        }
    }

    /// <summary>Puts down the ash of so many units burnt: in the cell, or in the first above it with room.</summary>
    private void LeaveAsh(Int3 cell, Flammability burn, int burnt)
    {
        if (burn.Ash is not { } name || !_world.Materials.TryId(name, out ushort ash)) return;
        if (_world.Materials[ash].Kind is not (MaterialKind.Granular or MaterialKind.Liquid)) return;
        int left = burnt / burn.UnitsPerAsh;
        AshMade = Sum(AshMade, left);
        for (int up = 0; up <= 3 && left > 0; up++)
        {
            var c = new Int3(cell.X, cell.Y + up, cell.Z);
            if (_world.IsFullSolid(c) || (up > 0 && _world.HasFloorIn(c))) break;
            var (mat, amt) = _world.GetFill(c);
            if (amt != 0 && mat != ash) continue;
            int fits = Math.Min(left, 255 - amt);
            if (fits == 0) continue;
            _world.SetFill(c, ash, (byte)(amt + fits));
            left -= fits;
        }
        AshLost = Sum(AshLost, left);
    }
}
