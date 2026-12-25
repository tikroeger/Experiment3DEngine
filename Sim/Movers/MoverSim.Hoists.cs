namespace Sim;

// Movers that hang on a rope (HoistSim). They do what StepMover does, with the same parts, but both ends in one go: both
// look first whether they can take the next step from cell to cell, and only then either takes it. So they
// are always equally far along, and if something is in the way of one, both stand.
public sealed partial class MoverSim
{
    private void StepHoist(Hoist h, ref List<Exception>? errors)
    {
        var (a, b) = (h.Mover, h.Other);
        _insisted = Math.Max(a.Insists, b?.Insists ?? 0);
        a.Insists = 0;
        if (b != null) b.Insists = 0;
        if (!h.AtRest)
        {
            StepRope(h, a, b, ref errors);
            if (!a.InGrid) Carry(a);
            if (b is { InGrid: false }) Carry(b);
        }
        Note(a);
        if (b != null) Note(b);

        void Note(Mover m)
        {
            if (m.Insists > 0) _anyInsists = true;
            else KeepNothingClear(m);
        }
    }

    private void StepRope(Hoist h, Mover a, Mover? b, ref List<Exception>? errors)
    {
        if (Arrives(a) | (b != null && Arrives(b))) return;
        int way = 0;
        long top = 0, lift = 0;
        try { way = _sim.Hoists.Drive(h, out top, out lift); }
        catch (Exception e) { World.Note(e, ref errors); } // the game's function for what people weigh: it stands
        if (way == 0 || top <= 0)
        {
            StandStill(a, h, way);
            if (b != null) StandStill(b, h, -way);
            return;
        }
        Turn(a, way);
        if (b != null) Turn(b, -way);
        if (a.Retry > 0 || b is { Retry: > 0 })
        {
            if (a.Retry > 0) a.Retry--;
            if (b is { Retry: > 0 }) b.Retry--;
            Halt(blocked: false);
            return;
        }
        if (a.BetweenCells && !(StillClear(a) & (b == null || StillClear(b)))) { Halt(blocked: true); return; }
        if ((a.InGrid && WaitsForSteps(a)) | (b is { InGrid: true } && WaitsForSteps(b))) { Halt(blocked: false); return; }

        long left = NextVelocity(a, top);
        if (b != null) b.Velocity = left;
        while (left > 0)
        {
            if (!a.BetweenCells)
            {
                var result = b == null ? BeginStep(a) : BeginBoth(a, b);
                if (result != StepResult.Done) { Halt(result == StepResult.Blocked); return; }
                LookPast(a);
                if (b != null) LookPast(b);
                if (a.Offset == 0) h.AgreeOnCalls();
                _insisted = 0;
            }
            long take = Math.Min(left, Unit - a.Offset % Unit);
            Advance(a, take);
            if (b != null) Advance(b, take);
            h.Paid -= lift * take;
            left -= take;
            if (a.BetweenCells) continue;

            EndCell(a);
            if (b != null) EndCell(b);
            if (a.Offset == 0 && a.StopsAt(a.At))
            {
                Dock(a);
                if (b != null) Dock(b); // its stops go with those of the other
                return;
            }
            Turn(a, way);
            if (b != null) Turn(b, -way);
        }

        void Halt(bool blocked)
        {
            a.Velocity = 0;
            if (blocked) a.Retry = RetryTicks;
            if (b == null) return;
            b.Velocity = 0;
            if (blocked) b.Retry = RetryTicks;
        }
    }

    /// <summary>What comes before anything else in a tick. True if the hoist has to wait for this mover: it stays at its stop for a while, or something is where its body belongs there.</summary>
    private bool Arrives(Mover m)
    {
        if (m.CrushWait > 0) m.CrushWait--;
        if (m.InGrid)
        {
            if (m.Wait == 0) return false;
            m.Wait--;
            return true;
        }
        CheckCargo(m);
        if (!m.Docking) return false;
        if (m.Retry > 0) m.Retry--;
        else TryDock(m);
        return true;
    }

    private void Dock(Mover m)
    {
        m.Velocity = 0;
        m.Docking = true;
        TryDock(m);
    }

    /// <summary>It is not to move. If it is exactly at a stop, it is there: people can get off.</summary>
    /// <param name="way">Where it would go, up (1) or down (-1), if there were the power for it; 0 if it wants nowhere.</param>
    private void StandStill(Mover m, Hoist h, int way)
    {
        m.Velocity = 0;
        if (!m.InGrid && m.Offset == 0 && m.Points[m.At].IsStop && (h.Braked || h.Loose)) Dock(m); // (one that was stopped stays as it is: see Stop)
        // Power that comes and goes makes nothing new of what is in its way. If it wants nowhere, nothing is.
        else if (way == 0 || way * Hoist.UpIn(m) != m.Heading || !StillInTheWay(m)) LookPast(m);
    }

    /// <summary>Is what held it up still there? Only looks: nothing is pushed or shoved aside.</summary>
    private bool StillInTheWay(Mover m)
    {
        if (m.BlockedBy is not { } block) return false;
        var (o, d) = (m.BaseCell, m.Direction);
        _front.Clear();
        _frontList.Clear();
        _sliding.Clear();
        if ((Structure(m, o, d) ?? Riders(m, o, d)) is { } hit) return Same(hit, block);
        if (!m.InGrid)
            foreach (var c in m.Body.Cells)
                if (m.SolidAt.ContainsKey(c.Offset)) Ahead(o + c.Offset);
        var store = World.Entities;
        switch (block.Kind)
        {
            case MoverObstacle.Solid: // put into the body itself; see StillClear
                return m.BuiltInto.Contains(block.Cell) && World.GetSolid(block.Cell) != MaterialTable.Air;
            case MoverObstacle.Agent:
                if (_sim.MoverAgent(block.AgentId) is not { InTheWay: true } a) return false;
                var body = BodyOf(a);
                return body.Meets(_front, Int3.Zero) || body.CutBy(_sliding) != null;
            case MoverObstacle.Entity:
                return store.Get(block.EntityId) is { } e && (store.At(block.Cell).Contains(e) || store.CellsOf(e).Exists(_front.Contains));
            case MoverObstacle.Fill:
                return World.GetFill(block.Cell).Amt > 0;
            default:
                return false;
        }
    }

    private static void LookPast(Mover m) => (m.BlockedBy, m.CrushWait) = (null, 0);

    /// <summary>Up (1) or down (-1) from here.</summary>
    private void Turn(Mover m, int way)
    {
        int heading = way * Hoist.UpIn(m);
        if (m.Offset == 0)
        {
            m.Heading = heading;
            m.Toward = m.Next(m.At, heading);
        }
        else if (m.Heading != heading) TurnRound(m);
    }

    /// <summary>Both are exactly on cells and want to go one on. Neither has if one cannot.</summary>
    private StepResult BeginBoth(Mover a, Mover b)
    {
        var result = Examine(a);
        if (result == StepResult.Done) LookPast(a);
        else if (result == StepResult.Blocked) LookPast(b); // nobody has looked whether that still holds
        LetGoOfPushed(a);
        if (a.InGrid) a.Entities.Clear();
        if (result != StepResult.Done || (result = BeginStep(b)) != StepResult.Done || (result = BeginStep(a)) == StepResult.Done) return result;
        // The other has cleared its way into that of the first, with snow that it shoved aside say, and is back where it was.
        if (b.Offset == 0 && b.Points[b.At].IsStop) Dock(b);
        else Reclaim(b);
        return result;
    }

    // ---- weight ----

    /// <summary>
    /// The weight of all that is on a mover, in grams, at a stop as on the way: people as they weigh on a pressure plate (<see cref="TrapSim.BodyWeight"/>) with what
    /// they carry, things with what is in them, and loose material by <see cref="GramsPerUnit"/>. Not of the mover itself; for what goes with it on the rope of a hoist see <see cref="HoistSpec.Weight"/>.
    /// </summary>
    public long LoadOf(Mover m)
    {
        if (!Holds(m)) return 0;
        long sum = 0;
        var store = World.Entities;
        if (!m.InGrid)
        {
            foreach (var t in m.Agents)
                if (!t.Pushed && _sim.MoverAgent(t.Id) is { LeavesTraces: true } a) sum += GramsOf(a);
            foreach (var t in m.Entities)
                if (!t.Pushed && store.Get(t.Id) is { } e) sum += Grams(store.WeightOf(e));
            foreach (var (_, material, amount) in m.Fill) sum += (long)GramsPerUnit(material) * amount;
            return sum;
        }
        // At a stop all of it is in the world. What would leave with the mover counts.
        var o = m.Origin;
        // Lent out while in use: the game's function for what somebody weighs may ask for a load itself.
        var with = _weighed ?? new HashSet<int>();
        _weighed = null;
        with.Clear();
        foreach (int id in m.Attached)
            if (store.Get(id) is { Placement: EntityPlacement.Cells or EntityPlacement.Face } e && with.Add(id)) sum += Grams(store.WeightOf(e));
        if (!m.Spec.Carries)
        {
            _weighed = with;
            return sum;
        }
        foreach (var a in _sim.Agents)
            if (!a.TakenOut && !a.OffTheGround && a.LeavesTraces && m.DeckSet.Contains(a.Cell - o) && (MoverAtStop(a.Cell) ?? m) == m && _sim.FallingIfAny?.IsFalling(a) != true) sum += GramsOf(a);
        if (store.Count > 0)
        {
            ListStanding(m, o, with, _standing);
            foreach (var e in _standing) sum += Grams(store.WeightOf(e));
            _standing.Clear();
        }
        _weighed = with;
        bool any = false;
        foreach (var k in m.Deck) any |= World.GetFill(o + k).Amt > 0;
        if (!any) return sum;
        SetDeck(m, false); // where another deck is as well, what lies there is that one's
        foreach (var (_, material, amount) in OnDeck(m)) sum += (long)GramsPerUnit(material) * amount;
        SetDeck(m, true);
        return sum;
    }

    private HashSet<int>? _weighed = new();

    internal long GramsOf(Agent agent) => Grams(_sim.WeightOf(agent));

    /// <summary>Weights of things are in kg and need not be whole. Each is rounded by itself, so that no sum depends on the order.</summary>
    private static long Grams(double kg) => double.IsFinite(kg) ? (long)Math.Round(Math.Clamp(kg, 0, 1e6) * 1000) : 0;

    /// <summary>
    /// What one of the 255 units in a cell weighs, in grams: as much as the goods that are a measure of the material (<see cref="EntityDef.Bulk"/>, the first of
    /// them that weighs anything), so that a heap weighs what the lumps do; without any, as the material says (<see cref="MaterialDef.UnitWeight"/>).
    /// </summary>
    public int GramsPerUnit(ushort material)
    {
        var def = World.Materials[material];
        foreach (var goods in World.EntityDefs.All)
            if (goods.Bulk == def.Name && goods.Weight > 0) return (int)Math.Min(Grams(goods.Weight) / goods.BulkUnits, MaterialDef.MaxUnitWeight);
        return def.UnitWeight;
    }
}
