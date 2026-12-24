namespace Sim;

// The step, with every step of the world. For each machine, in order of id:
//   1. a hopper counts loose material into goods, a chute turns goods into loose material,
//   2. between runs: is there a recipe, will there be room for what it makes, is everything there?
//      Then the ingredients are taken and the run begins, in the same step,
//   3. in a run: the drive is taken and what the run gives off is given, or the run stands still,
//   4. after its last step what it makes is there.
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
            for (int i = 0; i < _all.Count; i++) StepOne(_all[i]);
            for (int i = _homeless.Count - 1; i >= 0; i--)
                if (Spill(_homeless[i])) Forget(_homeless[i]);
        }
        finally
        {
            try { _world.EndChange(); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        if (_world.LoadCount == loads)
            try { TellNews(); }
            catch (Exception e) { World.Note(e, ref errors); }
        if (_madeNow.Count > 0 && _world.LoadCount == loads) TellMade(loads, ref errors);
        World.Throw(errors);
    }

    private void TellMade(int loads, ref List<Exception>? errors)
    {
        var made = _madeNow.Select(p => (Good: _world.EntityDefs.All[p.Key], p.Value, Ever: _ledger[p.Key][0])).ToArray();
        _madeNow.Clear();
        if (MadeNoted != null)
            foreach (var (good, _, ever) in made) MadeNoted(good, ever);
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

        bool moved = false;
        if (type.IntakeGood >= 0) moved |= TakeIn(m, type);
        if (type.OutletGood >= 0) moved |= PourOut(m, type);
        if (type.OwnCycle) { ReadNode(m); return; }
        if (type.Recipes.Length == 0)
        {
            SetStatus(m, moved ? MachineStatus.Runs : MachineStatus.Idle);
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

    /// <summary>How a machine does whose node has a recipe of its own.</summary>
    private void ReadNode(Machine m)
    {
        var node = m.NodeFound!;
        if (node.LastCycles > 0) { SetStatus(m, MachineStatus.Runs); return; }
        if (node.Def.MaxCycles == 0 || node.Throttle == 0) { SetStatus(m, MachineStatus.Idle); return; }
        if (node.TooCold) { SetStatus(m, MachineStatus.Waits, "heat"); return; }
        var ports = node.Def.Ports;
        for (int p = 0; p < ports.Count; p++)
            if (ports[p].Role == NetworkPortRole.Output && node.Capacity(p) - node.Level(p) < ports[p].Amount) { SetStatus(m, MachineStatus.Blocked, ports[p].Medium); return; }
        for (int p = 0; p < ports.Count; p++)
            if (ports[p].Role == NetworkPortRole.Input && node.Level(p) < ports[p].Amount) { SetStatus(m, MachineStatus.Waits, ports[p].Medium); return; }
        SetStatus(m, MachineStatus.Idle);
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
        if (m.LooseOut < most && m.Out.Of(good) > 0)
        {
            int open = Math.Min(m.Out.Of(good), (most - m.LooseOut + def.BulkUnits - 1) / def.BulkUnits);
            m.Out.Add(good, -open);
            m.LooseOut += open * def.BulkUnits;
            Book(good, 3, open);
        }
        if (m.LooseOut == 0) return false;
        var cell = m.Cell + Turning.Cell(type.Def.Outlet.Cell, type.Entity.Size, m.Rotation);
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
