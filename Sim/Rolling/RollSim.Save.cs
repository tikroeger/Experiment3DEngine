namespace Sim;

// The state block "rolls" (see World.AttachOptionalState). Nothing rolling, nothing to look at and nothing to tell: no block.
//
//   int count, rolls by id of the thing: int thing, int by (-1), text cause ("" for none), then the body
//   int count, things to be looked at in the next step: int thing, int by, text cause
//   int batch            how many of the following belong to what is being told
//   int count, due:      byte what, then
//     news:  byte kind, text type, int thing, by, agent, struck, strength, text cause, struck type, cell
//     noise: 3 double, double loudness
//     blow:  cell and byte part, int damage
//     aside: int agent, int thing
public sealed partial class RollSim
{
    internal const string StateKey = "rolls";
    internal const int StateVersion = 1;

    private List<(int Thing, int By, string? Cause, Body Body)>? _waiting;

    /// <summary>All that moves, by id. What a file holds is taken up by whoever asks first once all of it is in place (as in <see cref="FlightSim"/>).</summary>
    private SortedDictionary<int, Roll> Moving
    {
        get
        {
            if (_waiting is { } waiting && !_world.BeingLoaded)
            {
                _waiting = null;
                foreach (var (id, by, cause, body) in waiting)
                    if (_world.Entities.Get(id) is { } thing && thing.Def.Rolls != null && Rollable(thing))
                        _rolls[id] = new Roll(_sim, thing, by) { Body = body, Cause = cause };
            }
            return _rolls;
        }
    }

    private void SaveState(BinaryWriter w)
    {
        if (Moving.Count == 0 && _look.Count == 0 && _due.Count == 0) return;
        w.Write(_rolls.Count);
        foreach (var (id, roll) in _rolls)
        {
            ref var b = ref roll.Body;
            w.Write(id);
            w.Write(roll.ById);
            w.Write(roll.Cause ?? "");
            Write(b.At);
            w.Write(b.Level); w.Write(b.NextLevel);
            Write(b.Dir);
            w.Write(b.Between); w.Write(b.Falling); w.Write(b.Waits);
            w.Write(b.P); w.Write(b.V); w.Write(b.A); w.Write(b.Fallen); w.Write(b.Vy);
            w.Write(b.RolledX); w.Write(b.RolledZ);
            w.Write(b.Ticks);
            w.Write(b.Under?.Count ?? 0);
            if (b.Under != null)
                foreach (int agent in b.Under) w.Write(agent);
        }
        w.Write(_look.Count);
        foreach (int id in _look)
        {
            var (by, cause) = _releasedBy.TryGetValue(id, out var who) ? who : (-1, null);
            w.Write(id);
            w.Write(by);
            w.Write(cause ?? "");
        }
        w.Write(_batch);
        w.Write(_due.Count);
        foreach (var d in _due)
        {
            w.Write((byte)d.What);
            switch (d.What)
            {
                case DueKind.News:
                    w.Write((byte)d.Kind);
                    w.Write(d.Type);
                    w.Write(d.Thing); w.Write(d.By); w.Write(d.Agent); w.Write(d.Struck); w.Write(d.Strength);
                    w.Write(d.Cause ?? "");
                    w.Write(d.StruckType ?? "");
                    Write(d.Cell);
                    break;
                case DueKind.Noise:
                    w.Write(d.Point.X); w.Write(d.Point.Y); w.Write(d.Point.Z);
                    w.Write(d.Noise);
                    break;
                case DueKind.Blow:
                    Write(d.Piece.Cell);
                    w.Write((byte)d.Piece.Part);
                    w.Write(d.Strength);
                    break;
                default:
                    w.Write(d.Agent);
                    w.Write(d.Thing);
                    break;
            }
        }

        void Write(Int3 c)
        {
            w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
        }
    }

    /// <summary>Reads and checks a block for a simulation that has nobody to take it yet.</summary>
    internal static void Check(BinaryReader r) => Read(r);

    private Action PrepareState(BinaryReader r)
    {
        var (rolls, look, due, batch) = Read(r);
        return () =>
        {
            _waiting = rolls;
            foreach (var (id, by, cause) in look)
            {
                _look.Add(id);
                if (by >= 0 || cause != null) _releasedBy[id] = (by, cause);
            }
            foreach (var d in due) _due.Enqueue(d);
            _batch = batch;
        };
    }

    private static (List<(int, int, string?, Body)> Rolls, List<(int, int, string?)> Look, List<Due> Due, int Batch) Read(BinaryReader r)
    {
        var rolls = new List<(int, int, string?, Body)>();
        int last = 0;
        for (int n = Count(108); n > 0; n--)
        {
            int id = Next(ref last), by = Id();
            string? cause = Text();
            var b = new Body
            {
                At = Cell(), Level = r.ReadInt32(), NextLevel = r.ReadInt32(), Dir = Cell(),
                Between = Flag(), Falling = Flag(), Waits = Flag(),
                P = r.ReadInt64(), V = r.ReadInt64(), A = r.ReadInt64(), Fallen = r.ReadInt64(), Vy = r.ReadInt64(),
                RolledX = r.ReadInt64(), RolledZ = r.ReadInt64(), Ticks = r.ReadInt32(),
            };
            Require(b.Dir == Int3.Zero || Array.IndexOf(Around, b.Dir) >= 0);
            Require(b.Level >= 2 * MaterialSim.KillY && Math.Abs((long)b.NextLevel - b.Level) <= 1 && Math.Abs((long)b.Level) < int.MaxValue);
            Require(!(b.Between && (b.Falling || b.Waits || b.Dir == Int3.Zero)) && !(b.Falling && b.Waits) && (b.Between || b.NextLevel == b.Level));
            Require(b.P is >= 0 and <= U && b.V is >= 0 and <= 1_800_000 && b.A is >= -200_000 and <= 200_000);
            Require(b.Fallen is >= 0 and <= Half && b.Vy is >= 0 and <= MostFall && b.Ticks >= 0);
            int under = Count(4);
            if (under > 0) b.Under = new List<int>();
            for (; under > 0; under--)
            {
                int agent = r.ReadInt32();
                Require(agent >= 0 && !b.Under!.Contains(agent));
                b.Under!.Add(agent);
            }
            rolls.Add((id, by, cause, b));
        }
        var look = new List<(int, int, string?)>();
        last = 0;
        for (int n = Count(9); n > 0; n--) look.Add((Next(ref last), Id(), Text()));

        int batch = r.ReadInt32();
        int dues = Count(9);
        Require(batch >= 0 && batch <= dues);
        var due = new List<Due>();
        for (; dues > 0; dues--)
        {
            byte what = r.ReadByte();
            Require(what <= (byte)DueKind.Aside);
            var d = new Due { What = (DueKind)what, Type = "" };
            switch (d.What)
            {
                case DueKind.News:
                    byte kind = r.ReadByte();
                    Require(kind <= (byte)RollNewsKind.Lost);
                    d.Kind = (RollNewsKind)kind;
                    d.Type = r.ReadString();
                    d.Thing = r.ReadInt32();
                    d.By = Id();
                    d.Agent = Id();
                    d.Struck = r.ReadInt32();
                    d.Strength = r.ReadInt32();
                    Require(d.Type.Length > 0 && d.Thing > 0 && d.Struck >= 0 && d.Strength >= 0);
                    d.Cause = Text();
                    d.StruckType = Text();
                    d.Cell = Cell();
                    break;
                case DueKind.Noise:
                    d.Point = new Vec3d(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
                    d.Noise = r.ReadDouble();
                    Require(double.IsFinite(d.Point.X) && double.IsFinite(d.Point.Y) && double.IsFinite(d.Point.Z) && double.IsFinite(d.Noise) && d.Noise > 0);
                    break;
                case DueKind.Blow:
                    var cell = Cell();
                    byte part = r.ReadByte();
                    d.Strength = r.ReadInt32();
                    Require(part <= (byte)PiecePart.FaceZ && d.Strength > 0);
                    d.Piece = new Piece(cell, (PiecePart)part);
                    break;
                default:
                    d.Agent = r.ReadInt32();
                    d.Thing = r.ReadInt32();
                    Require(d.Agent >= 0 && d.Thing > 0);
                    break;
            }
            due.Add(d);
        }
        return (rolls, look, due, batch);

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of rolling things");
        }

        int Count(int size)
        {
            int count = r.ReadInt32();
            Require(count >= 0 && count <= (r.BaseStream.Length - r.BaseStream.Position) / size);
            return count;
        }

        bool Flag()
        {
            byte b = r.ReadByte();
            Require(b <= 1);
            return b == 1;
        }

        int Next(ref int before)
        {
            int id = r.ReadInt32();
            Require(id > before);
            return before = id;
        }

        int Id()
        {
            int id = r.ReadInt32();
            Require(id >= -1);
            return id;
        }

        string? Text() => r.ReadString() is { Length: > 0 } text ? text : null;

        Int3 Cell() => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
    }
}
