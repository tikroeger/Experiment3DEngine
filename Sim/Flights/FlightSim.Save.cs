namespace Sim;

// The state block "flights" (see World.AttachOptionalState). Nothing in the air and nothing to
// tell: no block.
//
//   int count, flights by id of the thing: int thing, int by (-1), text cause ("" for none), body
//     body: 6 long place and speed, cell, int ticks, int rotation (-1), bool spent, bool waits
//           (if so: cell and byte part of the piece, cell beyond), int count and ids of those hit
//   int batch            how many of the following belong to what is being told
//   int count, due:      byte what, then
//     news:  byte kind, text type, int thing, by, agent, struck, strength, text cause, struck type, into, 3 long, cell
//     noise: int by, 3 long, double loudness
//     blow:  cell and byte part, int damage
public sealed partial class FlightSim
{
    internal const string StateKey = "flights";
    internal const int StateVersion = 1;

    private void SaveState(BinaryWriter w)
    {
        if (InAir.Count == 0 && _due.Count == 0) return;
        w.Write(_flights.Count);
        foreach (var (id, flight) in _flights)
        {
            ref var b = ref flight.Body;
            w.Write(id);
            w.Write(flight.ById);
            w.Write(flight.Cause ?? "");
            w.Write(b.X); w.Write(b.Y); w.Write(b.Z);
            w.Write(b.Vx); w.Write(b.Vy); w.Write(b.Vz);
            Write(w, b.Cell);
            w.Write(b.Ticks);
            w.Write(b.From);
            w.Write(b.Spent);
            w.Write(b.Waits);
            if (b.Waits)
            {
                Write(w, b.Wall);
                Write(w, b.Next);
            }
            w.Write(b.Hit?.Count ?? 0);
            if (b.Hit != null)
                foreach (int hit in b.Hit) w.Write(hit);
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
                    w.Write(d.Into ?? "");
                    w.Write(d.X); w.Write(d.Y); w.Write(d.Z);
                    Write(w, d.Cell);
                    break;
                case DueKind.Noise:
                    w.Write(d.By);
                    w.Write(d.X); w.Write(d.Y); w.Write(d.Z);
                    w.Write(d.Noise);
                    break;
                default:
                    Write(w, d.Piece);
                    w.Write(d.Strength);
                    break;
            }
        }
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    private static void Write(BinaryWriter w, Piece piece)
    {
        Write(w, piece.Cell);
        w.Write((byte)piece.Part);
    }

    /// <summary>Reads and checks a block for a simulation that has nobody to take it yet.</summary>
    internal static void Check(BinaryReader r) => Read(r);

    private Action PrepareState(BinaryReader r)
    {
        var (flights, due, batch) = Read(r);
        return () =>
        {
            _waiting = flights;
            foreach (var d in due) _due.Enqueue(d);
            _batch = batch;
        };
    }

    private List<(int Thing, int By, string? Cause, Body Body)>? _waiting;

    /// <summary>
    /// All flights by id. Those of a file are taken up by whoever asks first once all of it is in place: a
    /// view may look before this system has had its turn, and before that the things are not there yet.
    /// </summary>
    private SortedDictionary<int, Flight> InAir
    {
        get
        {
            if (_waiting != null && !_world.BeingLoaded) TakeUp(_waiting);
            return _flights;
        }
    }

    private void TakeUp(List<(int Thing, int By, string? Cause, Body Body)> waiting)
    {
        _waiting = null;
        foreach (var (id, by, cause, body) in waiting)
            if (_world.Entities.Get(id) is { Placement: EntityPlacement.None, Removing: false } thing)
                _flights[id] = new Flight(_sim, thing, by) { Body = body, Cause = cause };
        foreach (var flight in _flights.Values) _sim.RefreshFlying(flight.Thing);
    }

    private static (List<(int, int, string?, Body)> Flights, List<Due> Due, int Batch) Read(BinaryReader r)
    {
        var flights = new List<(int, int, string?, Body)>();
        int last = 0;
        for (int n = Count(83); n > 0; n--)
        {
            int id = r.ReadInt32();
            Require(id > last);
            last = id;
            int by = Id();
            string? cause = Text();
            var b = new Body
            {
                X = Place(), Y = Place(), Z = Place(), Vx = Speed(), Vy = Speed(), Vz = Speed(),
                Cell = Cell(), Ticks = r.ReadInt32(), From = r.ReadInt32(), Spent = Flag(), Waits = Flag(),
            };
            Require(b.Ticks >= 0 && b.From is >= -1 and <= 3 && b.Cell.Y >= MaterialSim.KillY);
            var (x, y, z) = (b.X, b.Y, b.Z);
            b.KeepInCell();
            Require(x == b.X && y == b.Y && z == b.Z);
            if (b.Waits)
            {
                b.Wall = ReadPiece();
                b.Next = Cell();
                Require(Math.Abs((long)b.Next.X - b.Cell.X) + Math.Abs((long)b.Next.Y - b.Cell.Y) + Math.Abs((long)b.Next.Z - b.Cell.Z) == 1);
            }
            int hits = Count(4);
            if (hits > 0) b.Hit = new List<int>();
            for (; hits > 0; hits--)
            {
                int hit = r.ReadInt32();
                Require(hit >= 0 && !b.Hit!.Contains(hit));
                b.Hit!.Add(hit);
            }
            flights.Add((id, by, cause, b));
        }
        int batch = r.ReadInt32();
        int dues = Count(17);
        Require(batch >= 0 && batch <= dues);
        var due = new List<Due>();
        for (; dues > 0; dues--)
        {
            byte what = r.ReadByte();
            Require(what <= (byte)DueKind.Blow);
            var d = new Due { What = (DueKind)what, Type = "" };
            switch (d.What)
            {
                case DueKind.News:
                    byte kind = r.ReadByte();
                    Require(kind <= (byte)FlightNewsKind.Lost);
                    d.Kind = (FlightNewsKind)kind;
                    d.Type = r.ReadString();
                    Require(d.Type.Length > 0);
                    d.Thing = r.ReadInt32();
                    d.By = Id();
                    d.Agent = Id();
                    d.Struck = r.ReadInt32();
                    d.Strength = r.ReadInt32();
                    Require(d.Thing > 0 && d.Struck >= 0 && d.Strength >= 0);
                    d.Cause = Text();
                    d.StruckType = Text();
                    d.Into = Text();
                    (d.X, d.Y, d.Z) = (Place(), Place(), Place());
                    d.Cell = Cell();
                    break;
                case DueKind.Noise:
                    d.By = Id();
                    (d.X, d.Y, d.Z) = (Place(), Place(), Place());
                    d.Noise = r.ReadDouble();
                    Require(double.IsFinite(d.Noise) && d.Noise > 0);
                    break;
                default:
                    d.Piece = ReadPiece();
                    d.Strength = r.ReadInt32();
                    Require(d.Strength > 0);
                    break;
            }
            due.Add(d);
        }
        return (flights, due, batch);

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of flights");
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

        int Id()
        {
            int id = r.ReadInt32();
            Require(id >= -1);
            return id;
        }

        string? Text() => r.ReadString() is { Length: > 0 } text ? text : null;

        long Place()
        {
            long at = r.ReadInt64();
            Require(Math.Abs(at / UnitsPerCell) <= int.MaxValue);
            return at;
        }

        long Speed()
        {
            long speed = r.ReadInt64();
            Require(speed is >= -MaxSpeed * 60L and <= MaxSpeed * 60L);
            return speed;
        }

        Int3 Cell() => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

        Piece ReadPiece()
        {
            var cell = Cell();
            byte part = r.ReadByte();
            Require(part <= (byte)PiecePart.FaceZ);
            return new Piece(cell, (PiecePart)part);
        }
    }
}
