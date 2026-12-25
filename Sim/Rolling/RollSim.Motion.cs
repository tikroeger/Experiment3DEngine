namespace Sim;

public sealed partial class RollSim
{
    private readonly List<Piece> _pieces = new();
    private readonly List<Entity> _things = new();

    // ---- one tick ----

    private void Advance(Roll roll)
    {
        ref var b = ref roll.Body;
        var rules = roll.Thing.Def.Rolls!;
        if (b.Ticks < int.MaxValue) b.Ticks++;
        if (b.Falling)
        {
            Fall(roll, rules);
            return;
        }
        if (!b.Between)
        {
            b.P = 0;
            if (!Begin(roll, rules)) return;
        }
        b.V = Math.Clamp(b.V + b.A, Creep, rules.TopSpeed * 60L);
        b.P += b.V;
        Turned(ref b, b.V);
        if (b.P >= Half && roll.Thing.Cell != b.NextCell) Enter(roll, rules);
        RunOver(roll, b.V);
        if (b.Ticks % NoiseTicks == 1) Sound(roll, rules.Noise * Math.Min(b.V, rules.TopSpeed * 60L) / (rules.TopSpeed * 60.0));
        if (b.P < U) return;
        long left = b.P - U;
        (b.At, b.Level, b.Between, b.P) = (new Int3(b.At.X + b.Dir.X, 0, b.At.Z + b.Dir.Z), b.NextLevel, false, left);
        Begin(roll, rules);
    }

    private static void Turned(ref Body b, long way)
    {
        b.RolledX += b.Dir.X * way;
        b.RolledZ += b.Dir.Z * way;
    }

    /// <summary>In whole cells: what now? False if it does not set out for the next cell.</summary>
    private bool Begin(Roll roll, RollRules rules)
    {
        ref var b = ref roll.Body;
        var e = roll.Thing;
        b.NextLevel = b.Level;
        if (Ground(e, b.At, b.Level) < b.Level)
        {
            (b.Falling, b.Waits, b.Fallen, b.Vy, b.P) = (true, false, 0, 0, 0);
            return false;
        }
        if (b.Dir == Int3.Zero || b.V <= 0)
        {
            Rest(roll);
            return false;
        }
        bool struck = b.Waits;
        b.Waits = false;
        _pieces.Clear();
        _things.Clear();
        if (!Look(e, b.At, b.Dir, b.Level, _pieces, _things, out int next))
        {
            b.P = 0;
            if (!struck)
            {
                // First the blow; what it does to the building is known when the step is complete.
                Strike(roll, rules);
                b.Waits = true;
                return false;
            }
            if (!Deflect(ref b, e, rules, out next))
            {
                Rest(roll);
                return false;
            }
        }

        long a = -(rules.Friction + Drag(e, b.At, b.Level, rules)) + (next < b.Level ? SlopePull : next > b.Level ? -SlopePull : 0);
        if (a < 0)
        {
            // It rests in whole cells only: a step it cannot finish it does not begin, and the last one ends slowly.
            long need = -2 * a * U, have = b.V * b.V;
            if (have < need)
            {
                Rest(roll);
                return false;
            }
            if (next == b.Level && have - need < need) a = -(have / (2 * U));
        }
        (b.NextLevel, b.Between, b.A) = (next, true, a);
        return true;
    }

    /// <summary>Barred: round the one corner there is, or back. False if neither.</summary>
    private bool Deflect(ref Body b, Entity e, RollRules rules, out int next)
    {
        next = b.Level;
        if (!rules.Log)
        {
            Int3 left = new(b.Dir.Z, 0, b.Dir.X), right = Int3.Zero - left;
            bool one = Look(e, b.At, left, b.Level, null, null, out int nextLeft) && nextLeft <= b.Level;
            bool other = Look(e, b.At, right, b.Level, null, null, out int nextRight) && nextRight <= b.Level;
            if (one && other && nextLeft != nextRight) (one, other) = (nextLeft < nextRight, nextRight < nextLeft);
            if (one != other)
            {
                b.Dir = one ? left : right;
                next = one ? nextLeft : nextRight;
                b.V = b.V * 4 / 5;
                return true;
            }
        }
        b.Dir = Int3.Zero - b.Dir;
        b.V = b.V * rules.Bounce / 100;
        return Look(e, b.At, b.Dir, b.Level, null, null, out next);
    }

    /// <summary>Halfway to the next cells it counts as being in them. If something has come in its way meanwhile it goes back.</summary>
    private void Enter(Roll roll, RollRules rules)
    {
        ref var b = ref roll.Body;
        if (Look(roll.Thing, b.At, b.Dir, b.Level, null, null, out int next) && next == b.NextLevel && Put(roll, b.NextCell)) return;
        (b.At, b.Level, b.NextLevel) = (new Int3(b.At.X + b.Dir.X, 0, b.At.Z + b.Dir.Z), b.NextLevel, b.Level);
        b.Dir = Int3.Zero - b.Dir;
        b.P = Math.Max(U - b.P, 0);
        b.V = Math.Max(b.V * rules.Bounce / 100, FirstSpeed);
        b.A = 0;
    }

    /// <summary>Puts the entity into other cells, over what lies there, which breaks if it is of that kind.</summary>
    private bool Put(Roll roll, Int3 cell)
    {
        var e = roll.Thing;
        var store = _world.Entities;
        _own = true;
        try { if (!store.PlaceInCells(e, cell, e.Rotation)) return false; }
        finally { _own = false; }
        int strength = StrengthOf(roll);
        var cells = store.CellsOf(e);
        foreach (var c in cells)
            foreach (var small in store.At(c).ToArray())
                if (small != e && !small.Def.BlocksMovement && small.Def.BreaksFrom is { } least && strength >= least) Break(roll, small, strength, c);
        foreach (var agent in _sim.Agents)
            if (agent.InTheWay && (cells.Contains(agent.Cell) || cells.Contains(agent.Cell + Int3.Up)))
                _due.Enqueue(new Due { What = DueKind.Aside, Type = "", Agent = agent.Id, Thing = e.Id });
        Entered?.Invoke(roll);
        return true;
    }

    private void Rest(Roll roll)
    {
        ref var b = ref roll.Body;
        var e = roll.Thing;
        var rules = e.Def.Rolls!;
        // At the edge of a slope it does not stay lying.
        if (!b.Between && !b.Falling && Downhill(e, rules, b.At, b.Level) is { } way && !e.Get(HeldKey).AsBool)
        {
            (b.Dir, b.V) = (way, FirstSpeed);
            return;
        }
        (b.V, b.Vy, b.A) = (0, 0, 0);
        Moving.Remove(e.Id);
        _look.Add(e.Id); // stopped in mid air by the game, it falls on
        Note(new Due { Kind = RollNewsKind.Stopped }, roll, 0);
        if (rules.Fills is { } name && _world.Materials.TryId(name, out ushort mat) && _world.Materials[mat].Kind == MaterialKind.Solid && InHole(e)) FillHole(roll, mat);
    }

    /// <summary>Does it lie between full blocks on all four sides, on its whole length?</summary>
    private bool InHole(Entity e)
    {
        var (at, size) = (e.Cell, e.Size);
        for (int x = -1; x <= size.X; x++)
        for (int z = -1; z <= size.Z; z++)
        {
            bool side = x < 0 || x == size.X, end = z < 0 || z == size.Z;
            if (side != end && !_world.IsFullSolid(at + new Int3(x, 0, z))) return false;
        }
        return true;
    }

    private void FillHole(Roll roll, ushort mat)
    {
        var e = roll.Thing;
        var cells = _world.Entities.CellsOf(e);
        foreach (var agent in _sim.Agents)
            if (agent.InTheWay && (cells.Contains(agent.Cell) || cells.Contains(agent.Cell + Int3.Up))) return; // not on top of somebody
        Note(new Due { Kind = RollNewsKind.Filled }, roll, 0);
        var above = e.Cell + new Int3(0, e.Size.Y, 0);
        foreach (var c in cells)
            foreach (var other in _world.Entities.At(c).ToArray())
                if (other != e) _sim.PutNear(other, above, other.Rotation);
        _world.Entities.Remove(e);
        foreach (var c in cells) _world.SetSolid(c, mat);
    }

    // ---- falling ----

    private void Fall(Roll roll, RollRules rules)
    {
        ref var b = ref roll.Body;
        var e = roll.Thing;
        bool wet = _world.GetFill(b.Cell) is { Amt: >= 128 } fill && _world.Materials[fill.Mat].Kind == MaterialKind.Liquid;
        b.Vy = Math.Min(b.Vy + FlightSim.StandardGravity, wet ? 90_000 : MostFall);
        b.Fallen += b.Vy;
        while (true)
        {
            if (Ground(e, b.At, b.Level) >= b.Level) break;
            if (b.Fallen < Half)
            {
                RunOver(roll, b.Vy);
                return;
            }
            b.Fallen -= Half;
            b.Level--;
            b.NextLevel = b.Level;
            if (b.Level >> 1 < MaterialSim.KillY)
            {
                Note(new Due { Kind = RollNewsKind.Lost }, roll, StrengthOf(roll));
                Moving.Remove(e.Id);
                _world.Entities.Remove(e);
                return;
            }
            // (Nothing that blocks can be there: it would have been the ground.)
            if (e.Cell.Y != b.Level >> 1) Put(roll, b.Cell);
        }
        b.Fallen = 0;
        RunOver(roll, b.Vy);
        int strength = StrengthOf(roll);
        Note(new Due { Kind = RollNewsKind.Landed }, roll, strength);
        // Half a metre is a stair and harms nothing.
        if (b.Vy > 200_000)
        {
            Sound(roll, 2 * rules.Noise);
            _pieces.Clear();
            _things.Clear();
            Ground(e, b.At, b.Level, _pieces, _things);
            foreach (var thing in _things)
                if (thing.Def.BreaksFrom is { } least && strength >= least) Break(roll, thing, strength, b.Cell);
            Blows(rules, b.Vy);
        }
        (b.Falling, b.Vy, b.V) = (false, 0, b.V * 3 / 5);
    }

    private void Blows(RollRules rules, long speed)
    {
        if (_pieces.Count == 0) return;
        long each = rules.Damage * speed / (rules.TopSpeed * 60L) / _pieces.Count;
        if (each > 0)
            foreach (var piece in _pieces) _due.Enqueue(new Due { What = DueKind.Blow, Type = "", Piece = piece, Strength = (int)Math.Min(each, int.MaxValue) });
    }

    // ---- what it runs into ----

    private int StrengthOf(Roll roll) =>
        FlightSim.StrengthOf(_world.Entities.WeightOf(roll.Thing), Math.Max(roll.Body.V * (roll.Body.Falling ? 0 : 1), roll.Body.Vy) / 60_000.0);

    private long Grams(Entity e) => (long)Math.Round(Math.Clamp(_world.Entities.WeightOf(e), 0, 1e6) * 1000);

    private void Break(Roll roll, Entity thing, int strength, Int3 cell)
    {
        Note(new Due { Kind = RollNewsKind.BrokeThing, Struck = thing.Id, StruckType = thing.Def.Name }, roll, strength);
        _sim.Shatter(thing, cell);
    }

    /// <summary>The blow against all that bars its way (<see cref="_pieces"/>, <see cref="_things"/>).</summary>
    private void Strike(Roll roll, RollRules rules)
    {
        ref var b = ref roll.Body;
        int strength = StrengthOf(roll);
        Sound(roll, 2 * rules.Noise * Math.Min(1, b.V / (rules.TopSpeed * 60.0) + 0.25));
        if (_pieces.Count > 0) Note(new Due { Kind = RollNewsKind.HitWall }, roll, strength);
        Blows(rules, b.V);
        if (_pieces.Count > 0) b.V = b.V * 3 / 4;
        long own = Math.Max(Grams(roll.Thing), 1);
        foreach (var thing in _things)
        {
            if (!thing.Alive) continue;
            if (thing.Def.BreaksFrom is { } least && strength >= least)
            {
                var cell = thing.Placement == EntityPlacement.Cells ? thing.Cell : b.Cell;
                Break(roll, thing, strength, cell);
                continue;
            }
            Note(new Due { Kind = RollNewsKind.HitThing, Struck = thing.Id, StruckType = thing.Def.Name }, roll, strength);
            if (thing.Placement != EntityPlacement.Cells) continue;
            long other = Grams(thing);
            if (other == 0) continue; // of a type that says nothing of its weight: it is taken to be fixed
            if (thing.Def.Rolls != null && !thing.Get(HeldKey).AsBool)
            {
                // As two balls do: the push goes on into the other one.
                long given = b.V / 60 * 2 * own / (own + other);
                if (given > 0 && Push(thing, b.Dir, (int)Math.Min(given, int.MaxValue), roll.By, roll.Cause))
                    b.V = own > other ? b.V * (own - other) / (own + other) : 0;
            }
            else if (rules.Pushes && 2 * other <= own && Shove(thing, b.Dir)) b.V = b.V * own / (own + other);
        }
        b.V = Math.Max(b.V, Creep);
    }

    /// <summary>Pushes a thing on by a cell, if there is room and nobody there.</summary>
    private bool Shove(Entity thing, Int3 way)
    {
        var store = _world.Entities;
        var target = thing.Cell + way;
        if (!store.CanPlaceInCells(thing.Def, target, thing.Rotation, thing)) return false;
        var cells = store.CellsOf(thing);
        foreach (var c in cells)
        {
            var next = c + way;
            var face = FaceRef.Between(c, next);
            if (_world.GetFace(face.Cell, face.Axis) != MaterialTable.Air || store.FaceBlocksMovement(face)) return false;
            if (!cells.Contains(next) && (_sim.IsBodyIn(next) || _world.GetSolid(next) != MaterialTable.Air)) return false;
        }
        return store.PlaceInCells(thing, target, thing.Rotation);
    }

    /// <summary>Who is touched at the exact place it is at, each once as long as it passes.</summary>
    private void RunOver(Roll roll, long speed)
    {
        ref var b = ref roll.Body;
        var size = roll.Thing.Size;
        var (x, y, z) = b.Corner;
        const long inset = U / 10, half = FlightSim.BodyHalfWidth;
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            bool near = a.InTheWay && Math.Abs((long)a.Cell.X - b.At.X) <= 5 && Math.Abs((long)a.Cell.Z - b.At.Z) <= 5;
            bool touched = false;
            if (near)
            {
                long ax = FlightSim.Units(a.X), ay = FlightSim.Units(a.Y), az = FlightSim.Units(a.Z);
                touched = ax + half > x + inset && ax - half < x + size.X * U - inset && az + half > z + inset && az - half < z + size.Z * U - inset
                    && ay < y + size.Y * U - inset && ay + FlightSim.BodyHeight > y;
            }
            if (!touched)
            {
                if (b.Under != null && b.Under.Remove(a.Id) && b.Under.Count == 0) b.Under = null;
                continue;
            }
            if (speed < HurtSpeed || b.Under != null && b.Under.Contains(a.Id)) continue;
            (b.Under ??= new List<int>()).Add(a.Id);
            int strength = FlightSim.StrengthOf(_world.Entities.WeightOf(roll.Thing), speed / 60_000.0);
            Note(new Due { Kind = RollNewsKind.HitAgent, Agent = a.Id }, roll, strength);
            _sim.StruckBy(a, strength, roll.Thing.Cell, roll.Thing, roll.By, roll.Cause);
            long own = Math.Max(Grams(roll.Thing), 1);
            if (!b.Falling) b.V = Math.Max(b.V * own / (own + PersonGrams), Creep);
        }
    }

    // ---- the ground ----

    /// <summary>
    /// The highest level at or below a limit on which a thing at a place would rest: a full block, half block, thin floor or
    /// solid thing under any of its cells, sand or snow packed to the top, and water for what floats. The least int if there is nothing down to the end of the world.
    /// </summary>
    /// <param name="pieces">Gets what bears it there, if not null.</param>
    private int Ground(Entity e, Int3 at, int limit, List<Piece>? pieces = null, List<Entity>? things = null)
    {
        var size = e.Size;
        int best = int.MinValue;
        for (int x = 0; x < size.X; x++)
        for (int z = 0; z < size.Z; z++)
            best = Math.Max(best, Bearing(e, at.X + x, at.Z + z, limit, best, null, null));
        if (pieces == null) return best;
        for (int x = 0; x < size.X; x++)
        for (int z = 0; z < size.Z; z++)
            Bearing(e, at.X + x, at.Z + z, best, best - 1, pieces, things);
        return best;
    }

    private int Bearing(Entity e, int x, int z, int limit, int enough, List<Piece>? pieces, List<Entity>? things)
    {
        bool floats = e.Def.Rolls!.Floats;
        for (int y = limit >> 1; y >= MaterialSim.KillY && 2 * y + 1 > enough; y--)
        {
            var c = new Int3(x, y, z);
            if (2 * y + 1 <= limit && _world.GetSolid(c) != MaterialTable.Air && _world.GetShape(c) == CellShape.Slab)
            {
                pieces?.Add(Piece.Block(c));
                return 2 * y + 1;
            }
            if (_world.GetFace(c, Axis.Y) != MaterialTable.Air)
            {
                pieces?.Add(Piece.Face(c, Axis.Y));
                return 2 * y;
            }
            var below = c + Int3.Down;
            if (_world.Claims != null) // it rests on what is moving there, or is carried by it
            {
                if (_world.ClaimedByMover(c)) return Math.Min(limit, 2 * y + 1);
                if (_world.ClaimedByMover(below)) return 2 * y;
            }
            if (_world.IsFullSolid(below))
            {
                pieces?.Add(Piece.Block(below));
                return 2 * y;
            }
            var (mat, amount) = _world.GetFill(below);
            if (amount >= 200 && _world.Materials[mat].Kind == MaterialKind.Granular) return 2 * y;
            if (floats && amount >= 128 && _world.Materials[mat].Kind == MaterialKind.Liquid) return 2 * y;
            foreach (var other in _world.Entities.At(below))
                if (other != e && other.Def.BlocksMovement && !other.Def.FaceMounted && other.Blocking)
                {
                    if (things != null && !things.Contains(other)) things.Add(other);
                    return 2 * y;
                }
        }
        return int.MinValue;
    }

    /// <summary>What fill in its lowest cells takes off its speed, in mm/s².</summary>
    private int Drag(Entity e, Int3 at, int level, RollRules rules)
    {
        var size = e.Size;
        int most = 0;
        for (int x = 0; x < size.X; x++)
        for (int z = 0; z < size.Z; z++)
        {
            var (mat, amount) = _world.GetFill(new Int3(at.X + x, level >> 1, at.Z + z));
            if (amount == 0 && rules.Floats && _world.GetFill(new Int3(at.X + x, (level >> 1) - 1, at.Z + z)) is { Amt: >= 128 } under
                && _world.Materials[under.Mat].Kind == MaterialKind.Liquid) amount = 40; // it swims
            most = Math.Max(most, FullDrag * amount / 255);
        }
        return most;
    }

    /// <summary>
    /// Is the way to the next cells free, and on which level does it go on there? One half cell up or down is a slope; where it is
    /// deeper it goes on level and falls then. If not free, lists all that is in the way.
    /// </summary>
    private bool Look(Entity e, Int3 at, Int3 way, int level, List<Piece>? pieces, List<Entity>? things, out int next)
    {
        var size = e.Size;
        var target = at + way;
        next = Ground(e, target, level);
        // Up: things do not count, one does not roll onto a crate.
        if (Ledge(target, size, level + 1)) next = level + 1;
        else if (next < level - 1) next = level;
        int top = Math.Max(level, next), low = top >> 1, high = (top + 2 * size.Y - 1) >> 1;
        bool free = true;
        int width = way.X != 0 ? size.Z : size.X;
        var across = way.X != 0 ? new Int3(0, 0, 1) : new Int3(1, 0, 0);
        var first = way.X != 0 ? new Int3(way.X > 0 ? at.X + size.X : at.X - 1, 0, at.Z) : new Int3(at.X, 0, way.Z > 0 ? at.Z + size.Z : at.Z - 1);
        for (int y = low; y <= high; y++)
        for (int i = 0; i < width; i++)
        {
            var c = new Int3(first.X + across.X * i, y, first.Z + across.Z * i);
            if (_world.GetSolid(c) != MaterialTable.Air && (_world.GetShape(c) == CellShape.Full || 2 * y + 1 > top)) Bar(Piece.Block(c));
            if (_world.ClaimedByMover(c)) Bar(Piece.Block(c));
            Through(FaceRef.Between(c - way, c));
            if (y > low && (_world.GetFace(c, Axis.Y) != MaterialTable.Air || Moving(new FaceRef(c, Axis.Y)))) Bar(Piece.Face(c, Axis.Y));
            if (i > 0) Through(FaceRef.Between(c - across, c));
            foreach (var other in _world.Entities.At(c))
                if (other != e && other.Def.BlocksMovement && !other.Def.FaceMounted && other.Blocking) BarBy(other);
            if (!free && pieces == null) return false;
        }
        return free;

        // A thin wall that moves along itself, such as a gate that rises, holds no cells, only its faces.
        bool Moving(FaceRef face) => _world.Claims is { } claims && claims.Face(face);

        void Through(FaceRef face)
        {
            if (_world.GetFace(face.Cell, face.Axis) != MaterialTable.Air || Moving(face)) Bar(Piece.Face(face.Cell, face.Axis));
            foreach (var other in _world.Entities.OnFace(face.Cell, face.Axis))
                if (other.Def.BlocksMovement && other.Blocking) BarBy(other);
        }

        void Bar(Piece piece)
        {
            free = false;
            pieces?.Add(piece);
        }

        void BarBy(Entity other)
        {
            free = false;
            if (things != null && !things.Contains(other)) things.Add(other);
        }
    }

    /// <summary>Is there a block or half block under any of the cells that ends exactly on a level?</summary>
    private bool Ledge(Int3 at, Int3 size, int level)
    {
        for (int x = 0; x < size.X; x++)
        for (int z = 0; z < size.Z; z++)
        {
            var c = new Int3(at.X + x, (level - 1) >> 1, at.Z + z);
            if (_world.GetSolid(c) != MaterialTable.Air && (_world.GetShape(c) == CellShape.Slab ? 2 * c.Y + 1 : 2 * c.Y + 2) == level) return true;
            if ((level & 1) == 0 && _world.GetFace(c + Int3.Up, Axis.Y) != MaterialTable.Air) return true;
        }
        return false;
    }
}
