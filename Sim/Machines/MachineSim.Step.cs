namespace Sim;

// The step, with every step of the world. For each machine, in order of id:
//   1. a hopper counts loose material into goods, a chute turns goods into loose material,
//   2. between runs: is there a recipe, will there be room for what it makes, is everything there?
//      Then the ingredients are taken and the run begins, in the same step,
//   3. in a run: the drive is taken and what the run gives off is given, or the run stands still,
//   4. after its last step what it makes is there.
// An arm swings between two cells and takes only what will be wanted at the other one.
// A machine with a node of its own (a boiler) is run by the networks; here is only read how it does.
// What has changed is told when all of them are done.
public sealed partial class MachineSim
{
    internal void Step()
    {
        int loads = _world.LoadCount;
        Refresh();
        if (_world.LoadCount != loads || _all.Count == 0) return;
        List<Exception>? errors = null;
        _world.BeginChange();
        try
        {
            // A file saved in the news of the networks or of a fire goes on after their share of the step: they may not have read their part of it yet.
            if (_all.Exists(static m => m.Own.Length > 0 || m.NodeId >= 0 || IsInstrument(m))) _networks().LoadPendingState();
            // Only after something was laid, taken away or burst has anybody to see whether its own pieces are there.
            bool relaid = false;
            if (_all.Exists(static m => m.Own.Length > 0 || IsInstrument(m)) && _networks() is { HasPendingState: false } nets && nets.TopologyRevision != _topology)
                (relaid, _topology) = (true, nets.TopologyRevision);
            // A pipe that a gauge was waiting for, or a name that the game's own gauge had.
            if (relaid || _all.Exists(static m => IsInstrument(m)) && _networks() is { HasPendingState: false } read && read.GaugeRevision != _gaugesSeen)
            {
                _unwired = true;
                Wire();
            }
            List<Entity>? apart = null;
            for (int i = 0; i < _all.Count; i++)
            {
                var m = _all[i];
                if (relaid && m.Joined && m.Type != null) LookForLost(m);
                // One of these that is broken all the same has lost a piece, here or before it was moved.
                if (m is { Broken: true, Def.FallsApart: true, Entity: { } e }) (apart ??= new()).Add(e);
                else StepOne(m);
                if (m.Ails.Length > 0) Faults.Step(m);
            }
            if (apart != null) foreach (var e in apart) Destroy(e);
            for (int i = _homeless.Count - 1; i >= 0; i--)
                if (Spill(_homeless[i])) Forget(_homeless[i]);
            // The rules of a scenario know it before anybody is told anything, and so could save.
            if (_madeNow.Count > 0 && MadeNoted != null)
                foreach (var (good, _) in _madeNow) MadeNoted(_world.EntityDefs.All[good], _ledger[good][0]);
        }
        finally
        {
            try { _world.EndChange(); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        if (_world.LoadCount == loads)
            try { TellNews(); }
            catch (Exception e) { World.Note(e, ref errors); }
        if (_world.LoadCount == loads)
            try { Faults.Tell(); }
            catch (Exception e) { World.Note(e, ref errors); }
        if (_madeNow.Count > 0 && _world.LoadCount == loads) TellMade(loads, ref errors);
        World.Throw(errors);
    }

    private void TellMade(int loads, ref List<Exception>? errors)
    {
        var made = _madeNow.Select(p => (Good: _world.EntityDefs.All[p.Key], p.Value, Ever: _ledger[p.Key][0])).ToArray();
        _madeNow.Clear();
        if (Made == null) return;
        using var nobody = _world.As(null);
        foreach (var (good, count, ever) in made)
        {
            if (_world.LoadCount != loads) return;
            try { Made?.Invoke(good, count, ever); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
    }

    private void StepOne(Machine m)
    {
        if (m.Type is not { } type || !m.Joined || m.Entity == null) return;
        if (m.NodeId >= 0 && m.NodeFound == null)
        {
            FindNode(m); // the networks have read their part of the file by now
            if (m.NodeFound == null) // and had to drop it
            {
                Leave(m, gone: false);
                Join(m, m.Entity);
            }
        }
        if (m.Broken) { SetStatus(m, MachineStatus.Broken); return; }
        if (!m.SwitchedOn) { SetStatus(m, MachineStatus.Off); return; }

        if (type.ArmThere > 0) { StepArm(m, type); return; }
        if (IsInstrument(m)) { ReadInstrument(m); return; }
        bool moved = false;
        if (type.Def.FromBelts) moved |= TakeFromBelts(m, type);
        if (type.IntakeGood >= 0) moved |= TakeIn(m, type);
        if (type.OutletGood >= 0) moved |= PourOut(m, type);
        if (type.OwnCycle)
        {
            if (type.Def.VesselCells != null && _networks().Lacks(PartCell(m, type.Parts.Length - 1), type.Parts[^1].Kind) is { } dry) { SetStatus(m, MachineStatus.Waits, dry); return; }
            ReadNode(m);
            return;
        }
        if (type.Recipes.Length == 0)
        {
            // An empty boiler asks for water before anybody lights a fire under it.
            if (type.Def.Vessel != null && _networks().Lacks(PartCell(m, type.Parts.Length - 1), type.Parts[^1].Kind) is { } liquid) { SetStatus(m, MachineStatus.Waits, liquid); return; }
            SetStatus(m, StillRuns(m, moved) ? MachineStatus.Runs : MachineStatus.Idle);
            return;
        }

        if (m.Run == null)
        {
            if (m.Wanted is not { } next) { SetStatus(m, MachineStatus.Idle); return; }
            if (!CanBegin(m, next)) return;
            foreach (var (good, count) in next.In)
            {
                m.In.Add(good, -count);
                m.Taken.Add(good, count);
            }
            foreach (var (port, units) in next.MediaIn) m.NodeFound!.Remove(port, units);
            m.Run = next;
            m.RunName = next.Def.Name;
            m.Progress = 0;
        }
        var run = m.Run;
        if (run.Drive.Length + run.Gives.Length > 0)
        {
            // All or nothing, so that no drive is spent on a step that does not happen.
            if (Lacks(m, run.Drive) is { } lacking) { SetStatus(m, MachineStatus.Waits, lacking); return; }
            if (NoRoomFor(m, run.Gives) is { } full) { SetStatus(m, MachineStatus.Blocked, full); return; }
            foreach (var (port, units) in run.Drive) m.NodeFound!.Remove(port, units);
            foreach (var (port, units) in run.Gives) m.NodeFound!.Add(port, units);
        }
        m.Progress++;
        SetStatus(m, MachineStatus.Runs);
        if (m.Progress < run.Steps) return;

        for (int i = 0; i < m.Taken.Kinds; i++) Book(m.Taken[i].Good, 1, m.Taken[i].Count);
        m.Taken.Clear();
        m.RunsDone++;
        foreach (var (good, count, every) in run.Out)
        {
            if (m.RunsDone % every != 0) continue;
            m.Out.Add(good, count);
            Book(good, 0, count);
            _madeNow[good] = _madeNow.GetValueOrDefault(good) + count;
        }
        foreach (var (port, units) in run.MediaOut) m.NodeFound!.Add(port, units);
        m.Run = null;
        m.RunName = "";
        m.Progress = 0;
    }

    /// <summary>Is there all a run needs, and will there be room for all it makes? Says what is in the way otherwise.</summary>
    private bool CanBegin(Machine m, ResolvedRecipe r)
    {
        foreach (var (good, count, _) in r.Out)
            if (m.Out.Of(good) > (long)(m.Type!.Def.KeepsRuns - 1) * count)
            {
                SetStatus(m, MachineStatus.Blocked, _world.EntityDefs.All[good].Name);
                return false;
            }
        if (NoRoomFor(m, r.MediaOut) is { } full)
        {
            SetStatus(m, MachineStatus.Blocked, full);
            return false;
        }
        foreach (var (good, count) in r.In)
            if (m.In.Of(good) < count)
            {
                SetStatus(m, MachineStatus.Waits, _world.EntityDefs.All[good].Name);
                return false;
            }
        if (Lacks(m, r.MediaIn) is not { } lacking) return true;
        SetStatus(m, MachineStatus.Waits, lacking);
        return false;
    }

    private static string? Lacks(Machine m, (int Port, int Units)[] media)
    {
        foreach (var (port, units) in media)
            if (m.NodeFound!.Level(port) < units) return m.NodeFound.Def.Ports[port].Medium;
        return null;
    }

    private static string? NoRoomFor(Machine m, (int Port, int Units)[] media)
    {
        foreach (var (port, units) in media)
            if (m.NodeFound!.Capacity(port) - m.NodeFound.Level(port) < units) return m.NodeFound.Def.Ports[port].Medium;
        return null;
    }

    /// <summary>The networks' <see cref="NetworkSim.TopologyRevision"/> when the pieces of the machines were last looked at.</summary>
    private int _topology = -1;

    /// <summary>What works in fits and starts, like a pump behind a condenser or an ash pan, runs until it has stood still for a while; otherwise it would tell of itself several times a second.</summary>
    private static bool StillRuns(Machine m, bool ran)
    {
        if (!ran && m.Status == MachineStatus.Runs && m.Progress + 1 < Machine.Rests)
        {
            m.Progress++;
            return true;
        }
        m.Progress = 0;
        return ran;
    }

    /// <summary>How a machine does whose node has a recipe of its own.</summary>
    private void ReadNode(Machine m)
    {
        var node = m.NodeFound!;
        // A fire has a cycle now and then, and a turbine runs down slowly: as long as they do they run.
        bool ran = node.LastCycles > 0 || (node.Speed > 0 && (node.Def.Period > 1 || node.Def.Falls > 0)) || (node.Def.Link != null && (node.Flow(0) != 0 || node.Flow(1) != 0));
        if (StillRuns(m, ran)) { SetStatus(m, MachineStatus.Runs); return; }
        if (node.Def.Link != null) { SetStatus(m, MachineStatus.Idle); return; }
        if (node.Def.MaxCycles == 0 || node.Throttle == 0 || node.Opening == 0) { SetStatus(m, MachineStatus.Idle); return; }
        if (node.TooCold) { SetStatus(m, MachineStatus.Waits, "heat"); return; }
        var ports = node.Def.Ports;
        for (int p = 0; p < ports.Count; p++)
            if (ports[p].Role == NetworkPortRole.Output && node.Capacity(p) - node.Level(p) < ports[p].Amount) { SetStatus(m, MachineStatus.Blocked, ports[p].Medium); return; }
        for (int p = 0; p < ports.Count; p++)
            if (ports[p].Role == NetworkPortRole.Input && node.Def.Ram?.In != p && node.Level(p) < ports[p].Amount) { SetStatus(m, MachineStatus.Waits, ports[p].Medium); return; }
        SetStatus(m, MachineStatus.Idle);
    }

    private void StepArm(Machine m, MachineType type)
    {
        var arm = type.Def.Arm!;
        if (m.ArmHas == 0 && m.ArmSteps == 0)
        {
            var from = m.Cell + Turning.Cell(arm.From, type.Entity.Size, m.Rotation);
            var to = m.Cell + Turning.Cell(arm.To, type.Entity.Size, m.Rotation);
            if (Lacks(m, type.ArmDrive) is { } still) { SetStatus(m, MachineStatus.Waits, still); return; } // it takes nothing it cannot move
            if (!Grab(m, from, to, arm.Count))
            {
                SetStatus(m, MachineStatus.Waits, m.Filter >= 0 ? _world.EntityDefs.All[m.Filter].Name : "");
                return;
            }
            m.ArmSteps = type.ArmThere;
        }
        if (m.ArmSteps > 0)
        {
            if (Lacks(m, type.ArmDrive) is { } lacking) { SetStatus(m, MachineStatus.Waits, lacking); return; }
            foreach (var (port, units) in type.ArmDrive) m.NodeFound!.Remove(port, units);
            m.ArmSteps--;
            SetStatus(m, MachineStatus.Runs);
            if (m.ArmSteps > 0 || m.ArmHas == 0) return;
        }
        int had = m.ArmHas;
        m.ArmHas -= PutAt(m.Cell + Turning.Cell(arm.To, type.Entity.Size, m.Rotation), m.ArmGood, m.ArmHas);
        if (m.ArmHas > 0 && had > m.ArmHas) { SetStatus(m, MachineStatus.Runs); return; } // one after the other onto a belt
        if (m.ArmHas > 0) { SetStatus(m, MachineStatus.Blocked, _world.EntityDefs.All[m.ArmGood].Name); return; }
        m.ArmGood = -1;
        m.ArmSteps = type.ArmBack;
        SetStatus(m, MachineStatus.Runs);
    }

    /// <summary>Takes the first goods at a cell that are wanted at the other.</summary>
    private bool Grab(Machine arm, Int3 from, Int3 to, int most)
    {
        if (MachineAt(from) is { } source)
        {
            for (int i = 0; i < source.Out.Kinds; i++)
            {
                var (good, count) = source.Out[i];
                int n = Math.Min(Math.Min(count, most), Wanted(arm, to, good));
                if (n <= 0) continue;
                source.Out.Add(good, -n);
                (arm.ArmGood, arm.ArmHas) = (good, n);
                return true;
            }
            return false;
        }
        if (_belts() is { } belts && belts.Has(from)) return GrabOffBelt(arm, belts, from, to);
        var lying = _world.Entities.At(from);
        for (int i = 0; i < lying.Count; i++)
        {
            var e = lying[i];
            if (!e.Def.Carriable || !_world.Entities.IsPlainGoods(e)) continue;
            int good = _world.EntityDefs.IndexOf(e.Def.Name), n = Math.Min(Math.Min(_world.Entities.CountOf(e), most), Wanted(arm, to, good));
            if (n <= 0) continue;
            _world.Entities.RemoveGoods(e, n);
            (arm.ArmGood, arm.ArmHas) = (good, n);
            return true;
        }
        return false;
    }

    private bool GrabOffBelt(Machine arm, BeltSim belts, Int3 from, Int3 to)
    {
        int good = belts.Take(from, g => Wanted(arm, to, g) > 0);
        if (good >= 0) (arm.ArmGood, arm.ArmHas) = (good, 1);
        return good >= 0;
    }

    private int Wanted(Machine arm, Int3 to, int good) =>
        arm.Filter != -1 && arm.Filter != good ? 0 : MachineAt(to) is { } m ? RoomFor(m, good)
        : _belts()?.Has(to) == true ? int.MaxValue : 0;

    private int PutAt(Int3 to, int good, int count) => MachineAt(to) is { } m ? Put(m, good, count)
        : _belts()?.Put(to, good) == true ? 1 : 0;

    private Machine? MachineAt(Int3 cell)
    {
        var there = _world.Entities.At(cell);
        for (int i = 0; i < there.Count; i++)
            if (_byId.TryGetValue(there[i].Id, out var m) && m is { Joined: true, Type: { ArmThere: 0 } }) return m;
        return null;
    }

    /// <summary>At most one from each belt in a step.</summary>
    private bool TakeFromBelts(Machine m, MachineType type)
    {
        if (_belts() is not { } belts) return false;
        bool any = false;
        var size = EntityStore.Turned(type.Entity, m.Rotation);
        for (int y = 0; y < size.Y; y++)
            for (int z = -1; z <= size.Z; z++)
                for (int x = -1; x <= size.X; x++)
                    if ((x < 0 || x == size.X) != (z < 0 || z == size.Z)) any |= From(m.Cell + new Int3(x, y, z), BeltWay.Ahead);
        for (int z = 0; z < size.Z; z++)
            for (int x = 0; x < size.X; x++) any |= From(m.Cell + new Int3(x, size.Y, z), BeltWay.Drop);
        return any;

        bool From(Int3 cell, BeltWay way)
        {
            if (!belts.TryGet(cell, out var piece) || piece.Splits || piece.Way != way) return false;
            if (way == BeltWay.Ahead)
            {
                var into = cell + Turning.Ahead(piece.Rotation) - m.Cell;
                if (into.X < 0 || into.Z < 0 || into.X >= size.X || into.Z >= size.Z) return false;
                if (type.Entity.Shape != null && !_world.Entities.At(cell + Turning.Ahead(piece.Rotation)).Contains(m.Entity!)) return false;
            }
            int good = belts.Take(cell, g => RoomFor(m, g) > 0);
            return good >= 0 && Put(m, good, 1) == 1;
        }
    }

    private bool TakeIn(Machine m, MachineType type)
    {
        int good = type.IntakeGood;
        var def = _world.EntityDefs.All[good];
        long room = (long)RoomFor(m, good) * def.BulkUnits - m.LooseIn;
        if (room <= 0) return false;
        var cell = m.Cell + Turning.Cell(type.Def.Intake!.Cell, type.Entity.Size, m.Rotation);
        var (mat, amount) = _world.GetFill(cell);
        if (amount == 0 || _world.Materials[mat].Name != def.Bulk) return false;
        int n = (int)Math.Min(Math.Min(amount, type.Def.Intake.UnitsPerStep), room);
        _world.SetFill(cell, mat, (byte)(amount - n));
        m.LooseIn += n;
        int whole = m.LooseIn / def.BulkUnits;
        if (whole == 0) return true;
        m.LooseIn -= whole * def.BulkUnits;
        Put(m, good, whole);
        Book(good, 2, whole);
        return true;
    }

    private bool PourOut(Machine m, MachineType type)
    {
        int good = type.OutletGood;
        var def = _world.EntityDefs.All[good];
        int most = type.Def.Outlet!.UnitsPerStep;
        var cell = m.Cell + Turning.Cell(type.Def.Outlet.Cell, type.Entity.Size, m.Rotation);
        if (type.Def.Outlet.UpTo is > 0 and var full)
        {
            most = Math.Min(most, full - _world.GetFill(cell).Amt);
            if (most <= 0) return false;
        }
        if (m.LooseOut < most && m.Out.Of(good) > 0)
        {
            int open = Math.Min(m.Out.Of(good), (most - m.LooseOut + def.BulkUnits - 1) / def.BulkUnits);
            m.Out.Add(good, -open);
            m.LooseOut += open * def.BulkUnits;
            Book(good, 3, open);
        }
        if (m.LooseOut == 0) return false;
        ushort mat = _world.Materials.Id(def.Bulk!);
        for (int n = Math.Min(most, m.LooseOut); n > 0; n /= 2)
            if (_materials.Deposit(cell.X, cell.Z, cell.Y, mat, n))
            {
                m.LooseOut -= n;
                return true;
            }
        return false;
    }
}
