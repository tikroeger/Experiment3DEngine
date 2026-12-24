namespace Sim;

// The state block "ice" (see World.AttachOptionalState). A world whose material table has
// nothing that freezes gets none.
//
//   long tick; bool seen, and if so int ambient, bool acts; long frozen, thawed, destroyed
//   int count, names of the liquids that freeze
//   int count, lids:   long cell, int liquid (index), byte units
//   int count, sheets: the same
//   int count, active cells: long
//   int count, cracks: long cell, int steps held
//   int count, still to be told: long cell, byte units that broke (0: it cracks), int agent on it (-1 for broken ice)
//
// Cells are packed and in strictly ascending order, except in the last list. Preparing checks all of this. Whether a
// lid fits the liquid in its cell can only be seen once the cells of the file are in place:
// then a lid without its liquid is dropped and one that is too thick is cut down.
public sealed partial class IceSim
{
    internal const string StateKey = "ice";
    internal const int StateVersion = 1;

    private void OnReloaded()
    {
        _generation++;
        _lids.Clear();
        _sheets.Clear();
        _active.Clear();
        _cracks.Clear();
        _due.Clear();
        _tick = 0;
        _seen = null;
        UnitsFrozen = UnitsThawed = UnitsDestroyed = 0;
        AllBooksChanged();
        FindLiquids();
        _lookedWith = _knownTable;
    }

    private void SaveState(BinaryWriter w)
    {
        // Without a look at the weather yet nothing has happened, and the first step takes it from there.
        // After a change of the table everything is to be looked at again, as after no look at all.
        var seenNow = _lookedWith == _world.Materials.Version ? _seen : null;
        if (!_any && AwakeCount == 0 || (seenNow == null && AwakeCount == 0 && _lids.Count == 0 && _sheets.Count == 0 && (UnitsFrozen | UnitsThawed | UnitsDestroyed) == 0)) return;
        w.Write(_tick);
        w.Write(seenNow != null);
        if (seenNow is { } seen)
        {
            w.Write(seen.Ambient);
            w.Write(seen.Acts);
        }
        w.Write(UnitsFrozen);
        w.Write(UnitsThawed);
        w.Write(UnitsDestroyed);

        // All that freeze, so that a table with more of them is noticed; and those that did until now.
        var liquids = Enumerable.Range(0, _iceOf.Length).Where(id => _iceOf[id] != 0).Select(id => (ushort)id)
            .Concat(_lids.Values.Select(l => l.Liquid)).Concat(_sheets.Values.Select(l => l.Liquid)).Distinct().Order().ToList();
        w.Write(liquids.Count);
        foreach (ushort id in liquids) w.Write(_world.Materials[id].Name);
        Write(_lids);
        Write(_sheets);
        ActiveFront.Write(w, _active.Order().ToArray());
        w.Write(_cracks.Count);
        foreach (var (key, held) in _cracks)
        {
            w.Write(key);
            w.Write(held);
        }
        w.Write(_due.Count);
        foreach (var (key, units, agent, _) in _due)
        {
            w.Write(key);
            w.Write((byte)units);
            w.Write(agent);
        }

        void Write(Dictionary<long, (ushort Liquid, byte Units)> cells)
        {
            w.Write(cells.Count);
            foreach (var (key, c) in cells.OrderBy(p => p.Key))
            {
                w.Write(key);
                w.Write(liquids.IndexOf(c.Liquid));
                w.Write(c.Units);
            }
        }
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        FindLiquids();
        long tick = r.ReadInt64();
        Require(tick >= 0);
        (int, bool)? seen = Flag() ? (r.ReadInt32(), Flag()) : null;
        long frozen = r.ReadInt64(), thawed = r.ReadInt64(), destroyed = r.ReadInt64();
        Require(frozen >= 0 && thawed >= 0 && destroyed >= 0);

        var names = new string[Count(1)];
        for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
        Require(names.Distinct().Count() == names.Length);
        var lids = Read(255);
        var sheets = Read(MaxSheet);

        long[] active = ActiveFront.Read(r);
        for (int i = 0; i < active.Length; i++) Require(Valid(active[i]) && (i == 0 || active[i] > active[i - 1]));
        var cracks = new List<(long, int)>();
        for (int n = Count(12); n > 0; n--)
        {
            long key = r.ReadInt64();
            int held = r.ReadInt32();
            Require(Valid(key) && (cracks.Count == 0 || key > cracks[^1].Item1) && held is > 0 and < CrackSteps);
            cracks.Add((key, held));
        }
        var due = new List<(long, int, int, int)>();
        for (int n = Count(13); n > 0; n--)
        {
            long key = r.ReadInt64();
            int units = r.ReadByte(), agent = r.ReadInt32();
            Require(Valid(key) && (units > 0 ? agent == -1 : agent >= 0));
            due.Add((key, units, agent, 1));
        }
        for (ushort id = 1; id < _iceOf.Length; id++)
            if (_iceOf[id] != 0 && !names.Contains(_world.Materials[id].Name)) seen = null; // did not freeze when this was saved

        return () =>
        {
            _tick = tick;
            _seen = seen;
            UnitsFrozen = frozen;
            UnitsThawed = thawed;
            UnitsDestroyed = destroyed;
            foreach (var (key, liquid, units) in lids)
            {
                var (mat, amt) = _world.GetFill(CellKey.Unpack(key));
                if (mat == liquid && amt > 0) _lids[key] = (liquid, Math.Min(units, amt));
            }
            foreach (var (key, liquid, units) in sheets)
                if (!_world.IsFullSolid(CellKey.Unpack(key))) _sheets[key] = (liquid, units);
            AllBooksChanged();
            if (!_any) return; // nothing here freezes
            foreach (long key in active) _active.Add(key);
            foreach (var (key, held) in cracks) _cracks[key] = held;
            foreach (var d in due) _due.Enqueue(d);
        };

        List<(long Key, ushort Liquid, byte Units)> Read(int most)
        {
            var cells = new List<(long, ushort, byte)>();
            long last = long.MinValue;
            for (int n = Count(13); n > 0; n--)
            {
                long key = r.ReadInt64();
                int name = r.ReadInt32();
                byte units = r.ReadByte();
                Require(Valid(key) && key > last && name >= 0 && name < names.Length && units > 0 && units <= most);
                last = key;
                // A liquid that this table does not let freeze: its lids are liquid again, its sheets are gone.
                if (_world.Materials.TryId(names[name], out ushort liquid) && IceOf(liquid) != 0) cells.Add((key, liquid, units));
            }
            return cells;
        }

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of ice");
        }

        static bool Valid(long key) => CellKey.Pack(CellKey.Unpack(key)) == key;

        bool Flag()
        {
            byte b = r.ReadByte();
            Require(b <= 1);
            return b == 1;
        }

        int Count(int size)
        {
            int count = r.ReadInt32();
            Require(count >= 0 && count <= (r.BaseStream.Length - r.BaseStream.Position) / size);
            return count;
        }
    }
}
