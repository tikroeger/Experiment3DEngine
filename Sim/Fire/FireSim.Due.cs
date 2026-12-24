namespace Sim;

// What a fire still owes. Anything fire does to the world raises events, and a handler may save
// or throw in the middle. So the state of the fires is brought up to date first, and what is
// still to be done is written down here, in one record, before the first event. Each part is
// crossed off as it is done: the save of a handler holds the rest, and what a handler that
// throws has cut short is finished at the start of the next step.
public sealed partial class FireSim
{
    private sealed class Due
    {
        /// <summary>The fire, as its event will tell it.</summary>
        public FireInfo Info;
        /// <summary>Why it went out; null if it has burnt out, or still burns.</summary>
        public FireEnd? Why;
        /// <summary>Gas made and not yet in the air.</summary>
        public (ushort Mat, int Left)[] Gas = Array.Empty<(ushort, int)>();
        /// <summary>The air around it is to be cooled.</summary>
        public bool Cool;
        /// <summary>The thing itself is to be taken from the world.</summary>
        public bool Take;
        /// <summary>What it held up is to be looked at.</summary>
        public bool Gone;
        public ushort AshMat;
        public int Ash;
        /// <summary><see cref="BurntOut"/> or <see cref="Extinguished"/> is to be raised.</summary>
        public bool Tell;
    }

    private readonly List<Due> _due = new();

    private bool IsBeingTaken(FireTarget t)
    {
        for (int i = 0; i < _due.Count; i++)
            if (_due[i].Take && _due[i].Info.Target == t) return true;
        return false;
    }

    /// <summary>Works off what a handler that threw, or a save in the middle, has left.</summary>
    private void FinishAll()
    {
        int generation = _generation;
        foreach (var due in _due.ToArray())
        {
            if (_due.Contains(due)) Finish(due, null);
            if (generation != _generation) return;
        }
    }

    /// <summary>
    /// Does all that is still due for one fire and crosses it off. <paramref name="air"/> is
    /// where its gas goes, if that is known already.
    /// </summary>
    private void Finish(Due due, List<Int3>? air)
    {
        int generation = _generation;
        var target = due.Info.Target;
        bool there = Resolve(target, out _, out ushort mat, out _, out var entity) && mat == due.Info.Material;

        if (due.Gas.Length > 0 || due.Cool)
        {
            var own = Rent();
            try
            {
                if (there) AirCells(target, entity, own);
                if (own.Count == 0) own.Add(due.Info.Cell);
                GiveOff(due, air ?? own);
                if (generation != _generation) return;
                if (due.Cool && there)
                    foreach (var c in own)
                    {
                        if (_world.GetTemperatureUnits(c) > Units(DousedC)) _world.SetTemperatureUnits(c, Units(DousedC));
                        if (generation != _generation) return;
                    }
                due.Cool = false;
            }
            finally { Return(own); }
        }
        if (due.Take) TakeAway(due);
        if (generation != _generation) return;
        if (due.Gone)
        {
            // Crossed off afterwards: looking twice does no harm.
            StructureGone?.Invoke(target.Cell);
            if (generation != _generation) return;
            due.Gone = false;
        }
        if (due.Ash > 0) LeaveAsh(due);
        // The game may have stepped on from a handler, and all this have been done meanwhile.
        if (generation != _generation || !_due.Remove(due) || !due.Tell) return;

        _nesting++;
        try
        {
            if (due.Why is { } why) Extinguished?.Invoke(due.Info, why);
            else BurntOut?.Invoke(due.Info);
        }
        finally { _nesting--; }
    }

    /// <summary>
    /// The one place where fire removes something from the world. Blocks and thin walls are then
    /// reported to <see cref="StructureGone"/>, so that what they carried comes down and what
    /// hung on them falls. They do not leave debris as when broken; the ash is ours. (Fill is
    /// taken away as it burns.)
    /// </summary>
    private void TakeAway(Due due)
    {
        var t = due.Info.Target;
        if (t.Part == FirePart.Entity)
        {
            // What it holds goes first and has events of its own: until the end it is still due.
            if (_world.Entities.Get(t.EntityId) is { } entity) _world.Entities.Remove(entity);
            due.Take = false;
            return;
        }
        ushort mat = due.Info.Material, becomes = MaterialTable.Air;
        if (mat < _fuels.Length && _fuels[mat]?.Becomes is { } name && _world.Materials.TryId(name, out ushort id) && _world.Materials[id].Kind == MaterialKind.Solid)
            becomes = id;
        due.Take = false;
        if (t.Part == FirePart.Block && _world.GetSolid(t.Cell) == mat)
        {
            due.Gone = becomes == MaterialTable.Air;
            _world.SetSolid(t.Cell, becomes, _world.GetShape(t.Cell));
        }
        else if (t.IsFace && _world.GetFace(t.Cell, t.Axis) == mat)
        {
            due.Gone = becomes == MaterialTable.Air;
            _world.SetFace(t.Cell, t.Axis, becomes);
        }
    }

    /// <summary>What so many units of fuel give off, on the books.</summary>
    private (ushort, int)[] GasOf(Flammability burn, int used)
    {
        if (used == 0 || burn.Gives.Count == 0) return Array.Empty<(ushort, int)>();
        var gas = new List<(ushort, int)>(burn.Gives.Count);
        foreach (var give in burn.Gives)
        {
            if (give.PerUnit <= 0 || !_world.Materials.TryId(give.Gas, out ushort id) || _world.Materials[id].Kind != MaterialKind.Gas) continue;
            long made = (long)used * give.PerUnit;
            int left = (int)Math.Min(made, int.MaxValue);
            GasMade = Sum(GasMade, made);
            GasLost = Sum(GasLost, made - left);
            gas.Add((id, left));
        }
        return gas.ToArray();
    }

    /// <summary>Smoke goes into the cells of air at the fire, the one highest up first, as far as there is room.</summary>
    private void GiveOff(Due due, List<Int3> air)
    {
        int generation = _generation;
        for (int i = 0; i < due.Gas.Length; i++)
        {
            ushort gas = due.Gas[i].Mat;
            foreach (var c in air)
            {
                int fits = Math.Min(due.Gas[i].Left, (World.GasMax - _world.GetGasFine(c, gas)) / World.GasScale);
                if (fits <= 0) continue;
                due.Gas[i].Left -= fits;
                int placed = _world.AddGas(c, gas, fits);
                if (generation != _generation) return;
                due.Gas[i].Left += fits - placed;
            }
            GasLost = Sum(GasLost, due.Gas[i].Left);
            due.Gas[i].Left = 0;
        }
    }

    /// <summary>The ash that so many units burnt leave, on the books.</summary>
    private void OweAsh(Due due, Flammability burn, int burnt)
    {
        if (burn.Ash is not { } name || !_world.Materials.TryId(name, out ushort ash)) return;
        if (_world.Materials[ash].Kind is not (MaterialKind.Granular or MaterialKind.Liquid)) return;
        due.AshMat = ash;
        due.Ash = burnt / burn.UnitsPerAsh;
        AshMade = Sum(AshMade, due.Ash);
    }

    /// <summary>Puts down ash: in the cell, or in the first above it with room.</summary>
    private void LeaveAsh(Due due)
    {
        int generation = _generation;
        var cell = due.Info.Cell;
        for (int up = 0; up <= 3 && due.Ash > 0; up++)
        {
            var c = new Int3(cell.X, cell.Y + up, cell.Z);
            if (_world.IsFullSolid(c) || (up > 0 && _world.HasFloorIn(c))) break;
            var (mat, amt) = _world.GetFill(c);
            if (amt != 0 && mat != due.AshMat) continue;
            int fits = Math.Min(due.Ash, 255 - amt);
            if (fits == 0) continue;
            due.Ash -= fits;
            _world.SetFill(c, due.AshMat, (byte)(amt + fits));
            if (generation != _generation) return;
        }
        AshLost = Sum(AshLost, due.Ash);
        due.Ash = 0;
    }
}
