namespace Sim;

// The state block "building", written once something was built or planned with the builder:
//
//   int count, names of the goods that occur
//   int count, things built ever: name, long
//   int next site; int count, sites in order of id:
//     int id, item, int player, bool takes down, int priority, int units, int done, string blocked or ""
//     int blueprint or 0, int entity or 0
//     needs, brought: int count, then int name, int number each
//     int count, paid: name, int number
//   int count, players in order: int player, int count, orders oldest first: int count, deeds:
//     byte kind (from version 2 on +16: a machine that was damaged), item, int id, bool moved from, that item, int count, goods: name, int number
//     if it was damaged: int damage, bool broken, int count, a bool each: this piece had burst
//
//   item: string definition, int x, y, z, byte rotation, int count, state: key, value
//
// Definitions are looked up by name whenever they are needed: a plan for something the game does
// not know (yet) waits.
public sealed partial class Builder
{
    internal const string StateKey = "building";
    internal const int StateVersion = 2;

    private const byte Worn = 16;

    private void Clear()
    {
        _sites.Clear();
        _built.Clear();
        _done.Clear();
        _nextSite = 1;
    }

    private void Save(BinaryWriter w)
    {
        if (_nextSite == 1 && _built.Count == 0 && _done.Count == 0) return;
        var goods = new GoodsNames(_world.EntityDefs);
        foreach (var site in _sites)
            foreach (var stock in new[] { site.Needs, site.Brought })
                for (int i = 0; i < stock.Kinds; i++) goods.Note(stock[i].Good);
        goods.Write(w);
        w.Write(_built.Count);
        foreach (var (name, count) in _built) { w.Write(name); w.Write(count); }
        w.Write(_nextSite);
        w.Write(_sites.Count);
        foreach (var site in _sites)
        {
            w.Write(site.Id);
            Write(w, site.Item);
            w.Write(site.Player);
            w.Write(site.TakesDown);
            w.Write(site.Priority);
            w.Write(site.Units);
            w.Write(site.Done);
            w.Write(site.Blocked.Name ?? "");
            w.Write(site.Blueprint);
            w.Write(site.EntityId);
            goods.Write(w, site.Needs);
            goods.Write(w, site.Brought);
            Write(w, site.Paid);
        }
        w.Write(_done.Count);
        foreach (var (player, list) in _done)
        {
            w.Write(player);
            w.Write(list.Count);
            foreach (var steps in list)
            {
                w.Write(steps.Count);
                foreach (var d in steps)
                {
                    w.Write((byte)((byte)d.Kind | (d.Wear != null ? Worn : 0)));
                    Write(w, d.Item);
                    w.Write(d.Id);
                    w.Write(d.From != null);
                    if (d.From != null) Write(w, d.From);
                    Write(w, d.Goods);
                    if (d.Wear is not { } wear) continue;
                    w.Write(wear.Damage);
                    w.Write(wear.Broken);
                    w.Write(wear.Lost.Length);
                    foreach (bool lost in wear.Lost) w.Write(lost);
                }
            }
        }
    }

    private static void Write(BinaryWriter w, List<GoodsAmount> goods)
    {
        w.Write(goods.Count);
        foreach (var (good, count) in goods) { w.Write(good); w.Write(count); }
    }

    private static void Write(BinaryWriter w, BuildItem item)
    {
        w.Write(item.Def);
        w.Write(item.Cell.X); w.Write(item.Cell.Y); w.Write(item.Cell.Z);
        w.Write((byte)item.Rotation);
        w.Write(item.State.Count);
        foreach (var (key, value) in item.State)
        {
            w.Write(key);
            SaveCheck.Write(w, value);
        }
    }

    internal static void Check(World world, BinaryReader r, int version) => Read(world, r, version);

    private Action Prepare(BinaryReader r, int version)
    {
        var read = Read(_world, r, version);
        return () =>
        {
            Clear();
            _sites.AddRange(read.Sites);
            foreach (var (name, count) in read.Built) _built.Add(name, count);
            foreach (var (player, list) in read.Done) _done.Add(player, list);
            _nextSite = read.Next;
        };
    }

    private static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException($"World file has a damaged block of buildings: {what}");
    }

    private static (List<BuildSite> Sites, SortedDictionary<string, long> Built, SortedDictionary<int, List<List<Deed>>> Done, int Next) Read(World world, BinaryReader r, int version)
    {
        var goods = GoodsNames.Read(world.EntityDefs, r);
        var built = new SortedDictionary<string, long>(StringComparer.Ordinal);
        for (int n = SaveCheck.Count(r, 9); n > 0; n--)
        {
            string name = r.ReadString();
            long count = r.ReadInt64();
            Require(count > 0 && built.TryAdd(name, count), "what was built");
        }
        int next = r.ReadInt32();
        Require(next > 0, "the number of plans");
        var sites = new List<BuildSite>();
        for (int n = SaveCheck.Count(r, 50); n > 0; n--)
        {
            int id = r.ReadInt32();
            var item = ReadItem(r);
            var site = new BuildSite(id, item, r.ReadInt32()) { TakesDown = SaveCheck.Flag(r), Priority = r.ReadInt32(), Units = r.ReadInt32(), Done = r.ReadInt32() };
            string blocked = r.ReadString();
            if (blocked.Length > 0) site.Blocked = new Reason(blocked);
            site.Blueprint = r.ReadInt32();
            site.EntityId = r.ReadInt32();
            Require(id > 0 && id < next && (sites.Count == 0 || id > sites[^1].Id) && site.Units > 0 && site.Done >= 0 && site.Done <= site.Units && site.Blueprint >= 0 && site.EntityId >= 0, "a plan");
            goods.Read(r, site.Needs);
            goods.Read(r, site.Brought);
            for (int i = 0; i < site.Brought.Kinds; i++) Require(site.Brought[i].Count <= site.Needs.Of(site.Brought[i].Good), "more brought than needed");
            site.Paid = ReadGoods(r);
            sites.Add(site);
        }
        var done = new SortedDictionary<int, List<List<Deed>>>();
        for (int n = SaveCheck.Count(r, 8); n > 0; n--)
        {
            int player = r.ReadInt32();
            var list = new List<List<Deed>>();
            for (int k = SaveCheck.Count(r, 4); k > 0; k--)
            {
                var steps = new List<Deed>();
                for (int i = SaveCheck.Count(r, 27); i > 0; i--)
                {
                    byte kind = r.ReadByte();
                    bool worn = version > 1 && (kind & Worn) != 0;
                    if (worn) kind -= Worn;
                    Require(kind <= (byte)DeedKind.Planned, "something done");
                    var deed = new Deed((DeedKind)kind, ReadItem(r)) { Id = r.ReadInt32() };
                    if (SaveCheck.Flag(r)) deed.From = ReadItem(r);
                    deed.Goods = ReadGoods(r);
                    Require(deed.Id >= 0 && (deed.From != null) == (deed.Kind == DeedKind.Moved) && (deed.From == null || deed.From.Def == deed.Item.Def), "something done");
                    if (worn)
                    {
                        deed.Wear = new MachineWear(r.ReadInt32(), SaveCheck.Flag(r), new bool[SaveCheck.Count(r, 1)]);
                        var lost = deed.Wear.Lost;
                        for (int p = 0; p < lost.Length; p++) lost[p] = SaveCheck.Flag(r);
                        Require(deed.Kind == DeedKind.TookDown && deed.Id > 0 && deed.Wear.Damage > 0 && (deed.Wear.Broken || lost.Length == 0), "a damaged machine");
                    }
                    steps.Add(deed);
                }
                Require(steps.Count > 0, "an empty order");
                list.Add(steps);
            }
            Require(list.Count <= MostUndo && done.TryAdd(player, list), "the orders of a player");
        }
        return (sites, built, done, next);
    }

    private static List<GoodsAmount> ReadGoods(BinaryReader r)
    {
        var goods = new List<GoodsAmount>();
        for (int n = SaveCheck.Count(r, 5); n > 0; n--)
        {
            goods.Add(new(r.ReadString(), r.ReadInt32()));
            Require(goods[^1].Good.Length > 0 && goods[^1].Count is > 0 and <= EntityStore.MaxCount, "goods");
        }
        return goods;
    }

    private static BuildItem ReadItem(BinaryReader r)
    {
        string def = r.ReadString();
        var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        byte rotation = r.ReadByte();
        Require(rotation < 4, "a turn");
        var state = new (string, EntityValue)[SaveCheck.Count(r, 2)];
        for (int i = 0; i < state.Length; i++) state[i] = (r.ReadString(), SaveCheck.Value(r));
        return new BuildItem(def, cell, rotation) { State = state };
    }
}
