using Sim.Levels;
using Sim.Scenarios;

namespace Sim;

// What traps do.
public sealed partial class TrapSim
{
    /// <summary>Something that goes on for a time: blades that are out, sand that runs in.</summary>
    private sealed class Lasting
    {
        public string Trap = "";
        public bool Back;
        public int Index, Left, Beat;
        /// <summary>For blades: who is in them and has been hit.</summary>
        public readonly SortedSet<int> Struck = new();
    }

    private readonly List<Lasting> _lasting = new();

    /// <summary>What traps are doing at the moment that lasts, for views: blades that are out, gas that streams. The effect says where, the ticks how long still.</summary>
    public IEnumerable<(Trap Trap, TrapEffect Effect, int TicksLeft)> Active
    {
        get
        {
            foreach (var l in _lasting)
                if (EffectOf(l) is { } effect) yield return (_traps[l.Trap], effect, l.Left);
        }
    }

    private TrapEffect? EffectOf(Lasting l)
    {
        if (!_traps.TryGetValue(l.Trap, out var trap)) return null;
        var doing = l.Back ? trap.Def.Back : trap.Def.Do;
        return l.Index < doing.Count ? doing[l.Index] : null;
    }

    /// <summary>A tick of what lasts.</summary>
    private void Last()
    {
        for (int i = 0; i < _lasting.Count; i++)
        {
            var l = _lasting[i];
            if (EffectOf(l) is { } effect)
            {
                if (effect.Kind == TrapEffectKind.Strike) StrikePeople(l.Trap, effect, l.Struck);
                else if (l.Beat++ % Simulation.MaterialInterval == 0) Flow(effect);
            }
            else l.Left = 1;
            if (--l.Left <= 0) _lasting.RemoveAt(i--);
        }
    }

    /// <summary>Everything is in place: does one thing, or one cell of it.</summary>
    private void Do(Trap trap, TrapEffect effect, in Due due)
    {
        var by = _sim.AgentById(due.Agent);
        if (effect.Ticks > 0 && effect.Kind is TrapEffectKind.Strike or TrapEffectKind.Pour or TrapEffectKind.Gas)
        {
            // It begins with the next tick; what breaks breaks at once.
            _lasting.Add(new Lasting { Trap = trap.Name, Back = due.Back, Index = due.Index, Left = effect.Ticks });
            if (effect.Kind == TrapEffectKind.Strike) StrikeThings(effect);
            return;
        }
        switch (effect.Kind)
        {
            case TrapEffectKind.Shoot or TrapEffectKind.Drop: Launch(trap, effect, CellAt(effect, due.Part)); break;
            case TrapEffectKind.Roll:
                foreach (var e in Named(effect.Name))
                    if (e.Alive) _sim.Rolling.Release(e, effect.Facing is { } way ? Way(way) : null, effect.Speed, null, trap.Name);
                break;
            case TrapEffectKind.Set or TrapEffectKind.Toggle:
                _world.BeginChange();
                try
                {
                    using (_world.As(by))
                        foreach (var e in Named(effect.Name))
                        foreach (var (key, value) in effect.State) e.Set(key, effect.Kind == TrapEffectKind.Toggle ? !e.Get(key).AsBool : value);
                }
                finally { _world.EndChange(); }
                break;
            case TrapEffectKind.Strike:
                StrikePeople(trap.Name, effect, null);
                StrikeThings(effect);
                break;
            case TrapEffectKind.Pour or TrapEffectKind.Gas:
                _world.BeginChange();
                try { Flow(effect); }
                finally { _world.EndChange(); }
                break;
            case TrapEffectKind.Ignite: _sim.Fire.Ignite(CellAt(effect, due.Part)); break;
            case TrapEffectKind.Break: Break(effect, due.Part); break;
            case TrapEffectKind.Explode: _sim.Structure.QueueExplosion(CellAt(effect, due.Part), effect.Radius, effect.Amount); break;
            case TrapEffectKind.Slide: Slide(effect); break;
            case TrapEffectKind.Move: Move(effect); break;
            case TrapEffectKind.Noise: _sim.EmitNoise(Vec3d.CentreOf(CellAt(effect, due.Part)), effect.Amount); break;
            case TrapEffectKind.Trap:
                if (Find(effect.Name) is not { } other) break;
                if (effect.Order == "setoff") SetOff(other, by);
                else if (effect.Order == "arm") Arm(other, by);
                else if (effect.Order == "disarm") Disarm(other, by);
                else Jam(other, by);
                break;
        }
    }

    /// <summary>
    /// How many items an effect is done in. What is done cell by cell has one for each, as each tells its own news: a handler may
    /// then save between two of them, and the loaded game does the rest. (Breaking takes two for a cell, the block and the floor.)
    /// </summary>
    private static int PartsOf(TrapEffect effect) => effect.Kind switch
    {
        TrapEffectKind.Shoot or TrapEffectKind.Drop or TrapEffectKind.Ignite or TrapEffectKind.Explode or TrapEffectKind.Noise => CellCount(effect),
        TrapEffectKind.Break => effect.Side == null ? 2 * CellCount(effect) : CellCount(effect),
        _ => 1,
    };

    private static int CellCount(TrapEffect effect)
    {
        int count = 0;
        foreach (var box in effect.Cells) count += (box.Max.X - box.Min.X + 1) * (box.Max.Y - box.Min.Y + 1) * (box.Max.Z - box.Min.Z + 1);
        return count;
    }

    /// <summary>The cell of a number, in the order of <see cref="Box3.Cells"/>.</summary>
    private static Int3 CellAt(TrapEffect effect, int number)
    {
        foreach (var box in effect.Cells)
        {
            int x = box.Max.X - box.Min.X + 1, z = box.Max.Z - box.Min.Z + 1, count = x * z * (box.Max.Y - box.Min.Y + 1);
            if (number < count) return new Int3(box.Min.X + number % x, box.Min.Y + number / (x * z), box.Min.Z + number / x % z);
            number -= count;
        }
        throw new ArgumentOutOfRangeException(nameof(number));
    }

    private List<Entity> Named(string handle)
    {
        var list = new List<Entity>();
        foreach (var e in _world.Entities.All)
            if (Scenario.HandleOf(e) == handle) list.Add(e);
        return list;
    }

    private static Int3 Way(int facing) => Facing.Normalize(facing) switch { 0 => new(0, 0, -1), 90 => new(1, 0, 0), 180 => new(0, 0, 1), _ => new(-1, 0, 0) };

    private void Launch(Trap trap, TrapEffect effect, Int3 cell)
    {
        if (!_world.EntityDefs.TryGet(effect.Name, out var def)) return; // a file from a game that had it
        var from = Vec3d.CentreOf(cell);
        var velocity = Int3.Zero;
        if (effect.Facing is { } facing)
        {
            if (facing % 90 == 0) velocity = Way(facing) is var way ? new Int3(way.X * effect.Speed, 0, way.Z * effect.Speed) : default;
            else
            {
                double a = facing * Math.PI / 180;
                velocity = new Int3((int)Math.Round(Math.Sin(a) * effect.Speed), 0, (int)Math.Round(-Math.Cos(a) * effect.Speed));
            }
        }
        else if (effect.To is { } to)
        {
            int gravity = def.Flies?.Gravity ?? FlightSim.StandardGravity;
            var aim = Vec3d.CentreOf(to);
            // Out of reach it goes as far as it gets.
            velocity = FlightSim.Aim(from, aim, effect.Speed, gravity) ?? FlightSim.Aim(from, aim, effect.Speed, gravity: 0) ?? Int3.Zero;
        }
        _sim.Flights.Launch(effect.Name, from, velocity, by: null, trap.Name);
    }

    private void StrikePeople(string trap, TrapEffect effect, SortedSet<int>? struck)
    {
        foreach (var agent in _sim.Agents)
        {
            Int3? at = null;
            if (agent.InTheWay)
                foreach (var box in effect.Cells)
                    if (box.Contains(agent.Cell)) at = agent.Cell;
                    else if (_sim.HeadOf(agent) is var head && box.Contains(head)) at ??= head;
            if (at is not { } cell) struck?.Remove(agent.Id);
            else if (struck == null || struck.Add(agent.Id)) _sim.StruckBy(agent, effect.Amount, cell, null, null, trap);
        }
    }

    private void StrikeThings(TrapEffect effect)
    {
        var hit = new SortedDictionary<int, (Entity Thing, Int3 Cell)>();
        foreach (var box in effect.Cells)
        foreach (var c in box.Cells())
        foreach (var e in _world.Entities.At(c))
            if (e.Def.BreaksFrom <= effect.Amount) hit.TryAdd(e.Id, (e, c));
        if (hit.Count == 0) return;
        _world.BeginChange();
        try
        {
            foreach (var (thing, cell) in hit.Values)
                if (thing.Alive) _sim.Shatter(thing, cell);
        }
        finally { _world.EndChange(); }
    }

    private void Flow(TrapEffect effect)
    {
        if (!_world.Materials.TryId(effect.Name, out ushort mat)) return;
        bool gas = _world.Materials[mat].Kind == MaterialKind.Gas;
        foreach (var box in effect.Cells)
        foreach (var c in box.Cells())
        {
            if (gas) _world.AddGas(c, mat, effect.Amount);
            else if (!_world.IsFullSolid(c) && _world.GetFill(c) is var (there, amount) && (amount == 0 || there == mat) && amount < 255)
                _world.SetFill(c, mat, (byte)Math.Min(255, amount + effect.Amount));
        }
    }

    private void Break(TrapEffect effect, int part)
    {
        Piece piece;
        if (effect.Side is { } side)
        {
            var (at, axis) = Sides.FaceOf(CellAt(effect, part), side);
            piece = Piece.Face(at, axis);
        }
        else piece = CellAt(effect, part / 2) is var cell && part % 2 == 0 ? Piece.Block(cell) : Piece.Face(cell, Axis.Y);
        if (effect.Amount > 0) _sim.Structure.Damage(piece, effect.Amount, DamageKind.Blunt);
        else _sim.Structure.Break(piece);
    }
}
