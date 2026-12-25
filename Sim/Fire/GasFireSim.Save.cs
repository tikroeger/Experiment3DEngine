namespace Sim;

// The state block "gas fire" (see World.AttachOptionalState). None where there is no gas that
// burns and never was one.
//
//   int steps, maxBurning; long units burnt, gas made, gas lost
//   int count, names of the gases used below
//   int count, burning: long cell, int gas (index), int age; by cell, then by gas
//   int count, sparks:  long cell, ascending
//   int count, due:     bool exploded, cell, int gas, int cells, units, radius, power
//
// What this program's table no longer lets burn is dropped.
public sealed partial class GasFireSim
{
    internal const string StateKey = "gas fire";
    internal const int StateVersion = 1;

    private void OnReloaded()
    {
        _generation++;
        _burning.Clear();
        _sparks.Clear();
        _due.Clear();
        _maxBurning = DefaultMaxBurning;
        _steps = 0;
        UnitsBurnt = GasMade = GasLost = 0;
        Version++;
    }

    private void SaveState(BinaryWriter w)
    {
        if (_steps == 0 && _burning.Count == 0 && _sparks.Count == 0 && _due.Count == 0 && _maxBurning == DefaultMaxBurning && (UnitsBurnt | GasMade | GasLost) == 0) return;
        w.Write(_steps);
        w.Write(_maxBurning);
        w.Write(UnitsBurnt);
        w.Write(GasMade);
        w.Write(GasLost);
        var names = new List<string>();
        var index = new Dictionary<ushort, int>();
        foreach (var (_, gas) in _burning.Keys) Name(gas);
        foreach (var due in _due) Name(due.What.Gas);
        w.Write(names.Count);
        foreach (string name in names) w.Write(name);
        w.Write(_burning.Count);
        foreach (var ((cell, gas), age) in _burning)
        {
            w.Write(cell);
            w.Write(index[gas]);
            w.Write(age);
        }
        ActiveFront.Write(w, _sparks.ToArray());
        w.Write(_due.Count);
        foreach (var (exploded, what) in _due)
        {
            w.Write(exploded);
            w.Write(CellKey.Pack(what.Centre));
            w.Write(index[what.Gas]);
            w.Write(what.Cells);
            w.Write(what.Units);
            w.Write(what.Radius);
            w.Write(what.Power);
        }

        void Name(ushort gas)
        {
            if (index.ContainsKey(gas)) return;
            index[gas] = names.Count;
            names.Add(_world.Materials[gas].Name);
        }
    }

    private Action PrepareState(BinaryReader r)
    {
        FindGases();
        int steps = r.ReadInt32(), maxBurning = r.ReadInt32();
        long burnt = r.ReadInt64(), made = r.ReadInt64(), lost = r.ReadInt64();
        Require(steps >= 0 && maxBurning >= 0 && burnt >= 0 && lost >= 0 && lost <= made);
        var names = new string[Count(1)];
        for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
        Require(names.Distinct().Count() == names.Length);

        var burning = new List<((long, ushort), int)>();
        var seen = new HashSet<(long, int)>();
        long last = long.MinValue;
        for (int n = Count(16); n > 0; n--)
        {
            long cell = Cell();
            bool known = Gas(out ushort gas, out int name);
            int age = r.ReadInt32();
            Require(cell >= last && age >= 0 && seen.Add((cell, name)));
            last = cell;
            if (known) burning.Add(((cell, gas), age));
        }
        long[] sparks = ActiveFront.Read(r);
        for (int i = 0; i < sparks.Length; i++) Require((i == 0 || sparks[i] > sparks[i - 1]) && CellKey.Pack(CellKey.Unpack(sparks[i])) == sparks[i]);
        var due = new List<Due>();
        for (int n = Count(29); n > 0; n--)
        {
            byte exploded = r.ReadByte();
            long centre = Cell();
            bool known = Gas(out ushort gas, out _);
            var what = new GasExplosion(CellKey.Unpack(centre), gas, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            Require(exploded <= 1 && what.Cells >= 0 && what.Units >= 0 && what.Radius >= 0 && what.Power >= 0);
            if (known) due.Add(new Due(exploded == 1, what));
        }

        return () =>
        {
            _steps = steps;
            _maxBurning = maxBurning;
            UnitsBurnt = burnt;
            GasMade = made;
            GasLost = lost;
            foreach (var (key, age) in burning) _burning[key] = age;
            foreach (long key in sparks) _sparks.Add(key);
            foreach (var d in due) _due.Enqueue(d);
        };

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of burning gas");
        }

        int Count(int size)
        {
            int count = r.ReadInt32();
            Require(count >= 0 && count <= (r.BaseStream.Length - r.BaseStream.Position) / size);
            return count;
        }

        long Cell()
        {
            long key = r.ReadInt64();
            Require(CellKey.Pack(CellKey.Unpack(key)) == key);
            return key;
        }

        bool Gas(out ushort gas, out int name)
        {
            name = r.ReadInt32();
            Require(name >= 0 && name < names.Length);
            return _world.Materials.TryId(names[name], out gas) && FuelOf(gas) != null;
        }
    }
}
