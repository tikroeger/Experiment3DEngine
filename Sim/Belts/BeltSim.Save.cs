namespace Sim;

// The state block "belts", written only if there are belts or something just fell off one:
//
//   int count, names of the goods that occur; int count, names of the kinds, in order
//   int count, pieces in order (y, z, x): cell, int kind, byte rotation, byte way, bool splits,
//     int filter ahead, right, left (a place among the goods or −1), int turn in, int turn out, int let in or −1
//   int count, items run by run from the front: int piece, short offset, byte side, int good
//   int count, fallen: cell, int good
//
// Runs are worked out from the pieces. A kind the game does not know (yet) stands still.
public sealed partial class BeltSim
{
    internal const string StateKey = "belts";
    internal const int StateVersion = 1;

    private void Clear()
    {
        _pieces.Clear();
        _runs.Clear();
        _order.Clear();
        _fallen.Clear();
        _loose = new();
        Revision++;
    }

    private void Save(BinaryWriter w)
    {
        if (_pieces.Count == 0 && _fallen.Count == 0) return;
        Ravel();
        var goods = new GoodsNames(_world.EntityDefs);
        var items = new List<(int Piece, int Offset, int Side, int Good)>();
        foreach (var run in _runs) Walk(run, (piece, offset, side, good, _) => items.Add((piece.Index, offset, piece.IsNode ? Code(side) : 0, good)));
        foreach (var item in items) goods.Note(item.Good);
        foreach (var (_, good) in _fallen) goods.Note(good);
        var pieces = InOrder();
        foreach (var p in pieces) foreach (int f in p.Filters) if (f >= 0) goods.Note(f);
        goods.Write(w);
        var kinds = pieces.Select(p => p.Kind).Distinct().Order(StringComparer.Ordinal).ToList();
        w.Write(kinds.Count);
        foreach (string kind in kinds) w.Write(kind);
        w.Write(pieces.Count);
        foreach (var p in pieces)
        {
            Write(w, p.Cell);
            w.Write(kinds.IndexOf(p.Kind));
            w.Write((byte)p.Rotation);
            w.Write((byte)p.Way);
            w.Write(p.Splits);
            foreach (int f in p.Filters) w.Write(f < 0 ? -1 : goods.Place(f));
            w.Write(p.InTurn);
            w.Write(p.OutTurn);
            w.Write(p.Let);
        }
        w.Write(items.Count);
        foreach (var (piece, offset, side, good) in items)
        {
            w.Write(piece);
            w.Write((short)offset);
            w.Write((byte)side);
            w.Write(goods.Place(good));
        }
        w.Write(_fallen.Count);
        foreach (var (cell, good) in _fallen)
        {
            Write(w, cell);
            w.Write(goods.Place(good));
        }
    }

    private static void Write(BinaryWriter w, Int3 c) { w.Write(c.X); w.Write(c.Y); w.Write(c.Z); }
    private static Int3 ReadCell(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    internal static void Check(World world, BinaryReader r, int version) => Read(world, r);

    private Action Prepare(BinaryReader r, int version)
    {
        var (pieces, loose, fallen) = Read(_world, r);
        return () =>
        {
            Clear();
            foreach (var p in pieces) _pieces.Add(p.Cell, p);
            _loose = loose;
            _fallen.AddRange(fallen);
        };
    }

    private static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException($"World file has a damaged block of belts: {what}");
    }

    private static (List<Piece>, Dictionary<Int3, List<Placed>>, List<(Int3, int)>) Read(World world, BinaryReader r)
    {
        var goods = GoodsNames.Read(world.EntityDefs, r);
        var kinds = new string[SaveCheck.Count(r, 1)];
        for (int i = 0; i < kinds.Length; i++)
        {
            kinds[i] = r.ReadString();
            Require(kinds[i].Length > 0 && (i == 0 || StringComparer.Ordinal.Compare(kinds[i - 1], kinds[i]) < 0), "kinds");
        }
        var pieces = new List<Piece>();
        for (int n = SaveCheck.Count(r, 43); n > 0; n--)
        {
            var p = new Piece { Cell = ReadCell(r) };
            int kind = r.ReadInt32();
            Require(kind >= 0 && kind < kinds.Length && (pieces.Count == 0 || Compare(pieces[^1].Cell, p.Cell) < 0), "a piece");
            p.Kind = kinds[kind];
            p.Rotation = r.ReadByte();
            p.Way = (BeltWay)r.ReadByte();
            p.Splits = SaveCheck.Flag(r);
            Require(p.Rotation < 4 && p.Way <= BeltWay.Drop && !(p.Splits && p.Way != BeltWay.Ahead), "a piece");
            for (int i = 0; i < 3; i++)
            {
                int filter = r.ReadInt32();
                Require(filter >= -1 && filter < goods.Count && (filter < 0 || p.Splits), "a filter");
                p.Filters[i] = filter < 0 ? -1 : goods.Id(filter);
            }
            p.InTurn = r.ReadInt32();
            p.OutTurn = r.ReadInt32();
            p.Let = r.ReadInt32();
            Require(p.InTurn is >= 0 and < 32 && p.OutTurn is >= 0 and < 3 && p.Let is >= -1 and < 32, "a turn");
            pieces.Add(p);
        }
        var loose = new Dictionary<Int3, List<Placed>>();
        for (int n = SaveCheck.Count(r, 11); n > 0; n--)
        {
            int piece = r.ReadInt32(), offset = r.ReadInt16(), side = r.ReadByte();
            Require(piece >= 0 && piece < pieces.Count && offset is >= 0 and <= Cell && side <= 27, "an item");
            var cell = pieces[piece].Cell;
            if (!loose.TryGetValue(cell, out var here)) loose[cell] = here = new();
            here.Add(new Placed(cell, offset, side, goods.ReadGood(r)));
        }
        var fallen = new List<(Int3, int)>();
        for (int n = SaveCheck.Count(r, 16); n > 0; n--) fallen.Add((ReadCell(r), goods.ReadGood(r)));
        return (pieces, loose, fallen);
    }
}
