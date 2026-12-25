namespace Sim;

// The state block "machines", written only if there are machines or something was ever made:
//
//   int count, names of the goods that occur
//   int count, machines in order of id:
//     int id, string type, cell, byte rotation, byte flags (1 stands, 2 broken, 4 wrecked, from version 4 on 8 pieces have burst), int damage
//     int count of connections, a bool each: the piece of pipe is its own
//     if pieces have burst: int count, a bool each: it did, and stays away until the machine is mended
//     int node id or -1; int count, media kept while taken up: name, int units
//     string run under way or "", int progress, long runs done
//       (without a run the progress is how many steps it has stood still; in version 1 always 0)
//     ingredients, products, goods in the run: int count, then int name, int number each
//     int loose units taken in, int loose units to pour out
//     int goods in the grip of an arm or -1, int how many, int steps left of its way
//     byte status, string what for
//     from version 3 on: string name of its gauge or "", int id of its control or -1
//   int count, ledgers in order of the names: int name, 4 long
//
// Whether the entity of a record exists, stands where it did and still is of a type that is a
// machine is seen after the load (Bind): a save made before a change was told holds machines that
// have yet to follow it. So the block needs no catalog, and a machine whose definition is missing keeps all it has.
public sealed partial class MachineSim
{
    internal const string StateKey = "machines";
    internal const int StateVersion = 4;
    private const long MaxLedger = 1L << 60;

    private void Clear()
    {
        _all.Clear();
        _byId.Clear();
        _stale.Clear();
        _homeless.Clear();
        _ledger.Clear();
        _news.Clear();
        _madeNow.Clear();
        _torn.Clear();
        Faults.Clear();
        _unbound = true;
    }

    private void Save(BinaryWriter w)
    {
        if (_all.Count == 0 && _ledger.Count == 0) return;
        var goods = new GoodsNames(_world.EntityDefs);
        foreach (var m in _all)
        {
            foreach (var stock in new[] { m.In, m.Out, m.Taken })
                for (int i = 0; i < stock.Kinds; i++) goods.Note(stock[i].Good);
            if (m.ArmHas > 0) goods.Note(m.ArmGood);
        }
        foreach (int good in _ledger.Keys) goods.Note(good);
        goods.Write(w);

        w.Write(_all.Count);
        foreach (var m in _all)
        {
            w.Write(m.Id);
            w.Write(m.TypeName);
            w.Write(m.Cell.X); w.Write(m.Cell.Y); w.Write(m.Cell.Z);
            w.Write((byte)m.Rotation);
            w.Write((byte)((m.Joined ? 1 : 0) | (m.Broken ? 2 : 0) | (m.Wrecked ? 4 : 0) | (m.Lost.Length > 0 ? 8 : 0)));
            w.Write(m.Damage);
            w.Write(m.Own.Length);
            foreach (bool own in m.Own) w.Write(own);
            if (m.Lost.Length > 0) w.Write(m.Lost.Length);
            foreach (bool lost in m.Lost) w.Write(lost);
            w.Write(m.NodeId);
            w.Write(m.Kept.Count);
            foreach (var (medium, units) in m.Kept) { w.Write(medium); w.Write(units); }
            w.Write(m.RunName);
            w.Write(m.Progress);
            w.Write(m.RunsDone);
            goods.Write(w, m.In);
            goods.Write(w, m.Out);
            goods.Write(w, m.Taken);
            w.Write(m.LooseIn);
            w.Write(m.LooseOut);
            w.Write(m.ArmHas > 0 ? goods.Place(m.ArmGood) : -1);
            w.Write(m.ArmHas);
            w.Write(m.ArmSteps);
            w.Write((byte)m.Status);
            w.Write(m.For);
            w.Write(m.GaugeName);
            w.Write(m.ControlId);
        }
        var booked = _ledger.OrderBy(p => goods.Place(p.Key)).ToList();
        w.Write(booked.Count);
        foreach (var (good, l) in booked)
        {
            w.Write(goods.Place(good));
            foreach (long n in l) w.Write(n);
        }
    }

    internal static void Check(World world, BinaryReader r, int version) => Read(world, null!, r, version); // only looked at

    private Action Prepare(BinaryReader r, int version)
    {
        var (machines, ledger) = Read(_world, this, r, version);
        return () =>
        {
            Clear();
            foreach (var m in machines)
            {
                _all.Add(m);
                _byId.Add(m.Id, m);
            }
            foreach (var (good, l) in ledger) _ledger.Add(good, l);
        };
    }

    private static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException($"World file has a damaged block of machines: {what}");
    }

    private static (List<Machine>, List<(int, long[])>) Read(World world, MachineSim owner, BinaryReader r, int version)
    {
        var goods = GoodsNames.Read(world.EntityDefs, r);
        var machines = new List<Machine>();
        for (int n = SaveCheck.Count(r, 60); n > 0; n--)
        {
            var m = new Machine(owner, r.ReadInt32()) { TypeName = r.ReadString(), Cell = new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()), Rotation = r.ReadByte() };
            Require(m.Id > 0 && (machines.Count == 0 || m.Id > machines[^1].Id) && m.Rotation < 4, "ids out of order");
            byte flags = r.ReadByte();
            Require(flags < (version > 3 ? 16 : 8), "flags");
            m.Joined = (flags & 1) != 0;
            m.Broken = (flags & 2) != 0;
            m.Wrecked = (flags & 4) != 0;
            m.Damage = r.ReadInt32();
            Require(m.Damage >= 0 && (!m.Broken || m.Damage > 0), "damage");
            m.Own = new bool[SaveCheck.Count(r, 1)];
            for (int i = 0; i < m.Own.Length; i++) m.Own[i] = SaveCheck.Flag(r);
            if ((flags & 8) != 0)
            {
                m.Lost = new bool[SaveCheck.Count(r, 1)];
                Require(m.Broken && m.Lost.Length > 0 && (!m.Joined || m.Lost.Length == m.Own.Length), "pieces that burst");
                for (int i = 0; i < m.Lost.Length; i++)
                {
                    m.Lost[i] = SaveCheck.Flag(r);
                    Require(!m.Lost[i] || !m.Joined || !m.Own[i], "a piece that is there and burst");
                }
            }
            m.NodeId = r.ReadInt32();
            Require(m.NodeId >= -1 && (m.Joined || (m.NodeId < 0 && m.Own.Length == 0)), "connections of one that does not stand");
            for (int k = SaveCheck.Count(r, 5); k > 0; k--)
            {
                m.Kept.Add((r.ReadString(), r.ReadInt32()));
                Require(m.Kept[^1].Units > 0 && !m.Joined, "a medium kept");
            }
            m.RunName = r.ReadString();
            m.Progress = r.ReadInt32();
            m.RunsDone = r.ReadInt64();
            goods.Read(r, m.In);
            goods.Read(r, m.Out);
            goods.Read(r, m.Taken);
            Require(m.Progress >= 0 && m.RunsDone is >= 0 and <= MaxLedger && (m.RunName.Length > 0 || (m.Progress <= (version == 1 ? 0 : Machine.Rests) && m.Taken.Kinds == 0)), "a run");
            m.LooseIn = r.ReadInt32();
            m.LooseOut = r.ReadInt32();
            Require(m.LooseIn >= 0 && m.LooseOut >= 0, "loose material");
            int held = r.ReadInt32();
            Require(held >= -1 && held < goods.Count, "the grip of an arm");
            m.ArmGood = held < 0 ? -1 : goods.Id(held);
            m.ArmHas = r.ReadInt32();
            m.ArmSteps = r.ReadInt32();
            Require(m.ArmHas is >= 0 and <= EntityStore.MaxCount && (m.ArmHas > 0) == (held >= 0) && m.ArmSteps >= 0, "the grip of an arm");
            byte status = r.ReadByte();
            Require(status <= (byte)MachineStatus.Away, "a status");
            m.Status = (MachineStatus)status;
            m.For = r.ReadString();
            if (version > 2)
            {
                m.GaugeName = r.ReadString();
                m.ControlId = r.ReadInt32();
                Require(m.ControlId >= -1 && (m.ControlId < 0 || m.GaugeName.Length == 0), "a gauge or regulator");
            }
            machines.Add(m);
        }
        var ledger = new List<(int, long[])>();
        int last = -1;
        for (int n = SaveCheck.Count(r, 36); n > 0; n--)
        {
            int place = r.ReadInt32();
            Require(place > last && place < goods.Count, "a ledger");
            last = place;
            var l = new long[4];
            for (int i = 0; i < 4; i++)
            {
                l[i] = r.ReadInt64();
                Require(l[i] is >= 0 and <= MaxLedger, "a ledger");
            }
            ledger.Add((goods.Id(place), l));
        }
        return (machines, ledger);
    }
}

/// <summary>Small checks every block needs.</summary>
internal static class SaveCheck
{
    /// <summary>A count that the bytes left can hold, each entry taking at least so many, so that a damaged one reserves no memory.</summary>
    public static int Count(BinaryReader r, int bytesEach)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / bytesEach) throw new InvalidDataException("World file has a list longer than the data that holds it");
        return count;
    }

    public static bool Flag(BinaryReader r) => r.ReadByte() switch { 0 => false, 1 => true, _ => throw new InvalidDataException("World file has a damaged flag") };

    public static void Write(BinaryWriter w, EntityValue value)
    {
        w.Write((byte)value.Kind);
        if (value.Kind == EntityValueKind.Bool) w.Write(value.AsBool);
        else if (value.Kind == EntityValueKind.Number) w.Write(value.AsNumber);
        else if (value.Kind == EntityValueKind.Text) w.Write(value.AsText);
    }

    public static EntityValue Value(BinaryReader r) => (EntityValueKind)r.ReadByte() switch
    {
        EntityValueKind.None => default,
        EntityValueKind.Bool => Flag(r),
        EntityValueKind.Number => r.ReadDouble(),
        EntityValueKind.Text => r.ReadString(),
        _ => throw new InvalidDataException("World file has a damaged value"),
    };
}

/// <summary>The kinds of goods in a block, by name, in alphabetical order; everything after refers to their places.</summary>
internal sealed class GoodsNames(EntityDefTable defs)
{
    private readonly SortedSet<string> _names = new(StringComparer.Ordinal);
    private List<string>? _list;
    private int[] _ids = Array.Empty<int>();

    public int Count => _ids.Length;
    public void Note(int good) => _names.Add(defs.All[good].Name);
    public int Place(int good) => (_list ??= _names.ToList()).BinarySearch(defs.All[good].Name, StringComparer.Ordinal);
    public int Id(int place) => _ids[place];

    public void Write(BinaryWriter w)
    {
        w.Write(_names.Count);
        foreach (string name in _names) w.Write(name);
    }

    /// <summary>In order of the names, so that the bytes do not depend on the order of the game's table.</summary>
    public void Write(BinaryWriter w, Stock stock)
    {
        w.Write(stock.Kinds);
        foreach (var (place, count) in Enumerable.Range(0, stock.Kinds).Select(i => (Place(stock[i].Good), stock[i].Count)).OrderBy(p => p.Item1))
        {
            w.Write(place);
            w.Write(count);
        }
    }

    public static GoodsNames Read(EntityDefTable defs, BinaryReader r)
    {
        var goods = new GoodsNames(defs);
        var ids = new int[SaveCheck.Count(r, 1)];
        string? last = null;
        for (int i = 0; i < ids.Length; i++)
        {
            string name = r.ReadString();
            if (last != null && StringComparer.Ordinal.Compare(last, name) >= 0) throw new InvalidDataException("World file has goods out of order");
            last = name;
            ids[i] = defs.IndexOf(name);
            if (ids[i] < 0 || !defs.All[ids[i]].Carriable) throw new InvalidDataException($"World file has goods of the unknown kind '{name}'");
        }
        goods._ids = ids;
        return goods;
    }

    /// <summary>One kind of goods, by its place.</summary>
    public int ReadGood(BinaryReader r)
    {
        int place = r.ReadInt32();
        if (place < 0 || place >= _ids.Length) throw new InvalidDataException("World file has goods that are not in its list");
        return _ids[place];
    }

    public void Read(BinaryReader r, Stock into)
    {
        int last = -1;
        for (int n = SaveCheck.Count(r, 8); n > 0; n--)
        {
            int place = r.ReadInt32(), count = r.ReadInt32();
            if (place <= last || place >= _ids.Length || count < 1) throw new InvalidDataException("World file has a damaged list of goods");
            last = place;
            into.Add(_ids[place], count);
        }
    }
}
