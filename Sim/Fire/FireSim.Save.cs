namespace Sim;

// The state block "fire" (see World.AttachOptionalState). A world in which nothing burns, is
// charred or was set differs in nothing from the default and gets no block at all.
//
//   int steps, maxBurning, maxLights; long units burnt, gas made, gas lost, ash made, ash lost
//   int count, boxes: six ints each
//   int count, names of the materials used below
//   int count, fires:    target, int material (index, -1 for an entity), cell, age, burnt, sub, starved, bool choked
//   int count, scorched: target, int material, int burnt
//   int count, damp:     target, int steps left
//   int count, doused:   target
//   int count, hot cells: long key, ascending
//   int count, due:      target, int material, cell, age, burnt, fuel, bool choked, byte event (0 lit, 1 burnt out, 2 + FireEnd), bool to be cleared away
//
// A target is its part and then an entity id or a packed cell; lists are in strictly ascending
// order, except what is due, which is in the order in which it came about. Preparing checks all of it; what this program's tables no longer let burn is dropped.
public sealed partial class FireSim
{
    internal const string StateKey = "fire";
    internal const int StateVersion = 1;

    private bool HasState =>
        AwakeCount > 0 || _scorched.Count > 0 || _fireproof.Count > 0 || _maxBurning != DefaultMaxBurning || _maxLights != DefaultMaxLights
        || (UnitsBurnt | GasMade | GasLost | AshMade | AshLost) != 0;

    private void OnReloaded()
    {
        _generation++;
        _flames.Clear();
        _nearStale = true;
        _scorched.Clear();
        _damp.Clear();
        _doused.Clear();
        _hot.Clear();
        _due.Clear();
        _sidesInFile = null;
        _fireproof.Clear();
        _maxBurning = DefaultMaxBurning;
        _maxLights = DefaultMaxLights;
        _steps = 0;
        UnitsBurnt = GasMade = GasLost = AshMade = AshLost = 0;
        _cursor.Forget();
        FlamesChanged();
        FindFuels();
        _noticedFrom = _thermal.HotUnits; // the file says what is hot
    }

    private void SaveState(BinaryWriter w)
    {
        // What a new entry in the tables has just made worth noticing goes in as noticed.
        FindFuels();
        var hot = new HashSet<long>(_hot);
        if (_thermal.HotUnits < _noticedFrom) FindHotCells(hot);
        if (!HasState && hot.Count == 0) return;
        w.Write(_steps);
        w.Write(_maxBurning);
        w.Write(_maxLights);
        w.Write(UnitsBurnt);
        w.Write(GasMade);
        w.Write(GasLost);
        w.Write(AshMade);
        w.Write(AshLost);

        w.Write(_fireproof.Count);
        foreach (var b in _fireproof)
        {
            w.Write(b.Min.X); w.Write(b.Min.Y); w.Write(b.Min.Z);
            w.Write(b.Max.X); w.Write(b.Max.Y); w.Write(b.Max.Z);
        }

        var names = new List<string>();
        var index = new Dictionary<ushort, int>();
        foreach (var f in _flames.Values) Name(f.Mat);
        foreach (var s in _scorched.Values) Name(s.Mat);
        foreach (var d in _due) Name(d.Info.Material);
        w.Write(names.Count);
        foreach (string name in names) w.Write(name);

        w.Write(_flames.Count);
        foreach (var (t, f) in _flames)
        {
            Write(w, t);
            w.Write(f.Mat == 0 ? -1 : index[f.Mat]);
            w.Write(CellKey.Pack(f.Cell));
            w.Write(f.Age);
            w.Write(f.Burnt);
            w.Write((byte)f.Sub);
            w.Write((byte)f.Starved);
            w.Write(f.Choked);
        }
        w.Write(_scorched.Count);
        foreach (var (t, s) in _scorched)
        {
            Write(w, t);
            w.Write(s.Mat == 0 ? -1 : index[s.Mat]);
            w.Write(s.Burnt);
        }
        w.Write(_damp.Count);
        foreach (var (t, left) in _damp)
        {
            Write(w, t);
            w.Write(left);
        }
        w.Write(_doused.Count);
        foreach (var t in _doused) Write(w, t);
        ActiveFront.Write(w, hot.Order().ToArray());
        w.Write(_due.Count);
        foreach (var d in _due)
        {
            Write(w, d.Info.Target);
            w.Write(d.Info.Material == 0 ? -1 : index[d.Info.Material]);
            w.Write(CellKey.Pack(d.Info.Cell));
            w.Write(d.Info.Age);
            w.Write(d.Info.Burnt);
            w.Write(d.Info.Fuel);
            w.Write(d.Info.Choked);
            w.Write((byte)(d.Tell == Tell.Extinguished ? 2 + (int)d.Why : (int)d.Tell));
            w.Write(d.Clear);
        }

        void Name(ushort mat)
        {
            if (mat == 0 || index.ContainsKey(mat)) return;
            index[mat] = names.Count;
            names.Add(_world.Materials[mat].Name);
        }
    }

    private static void Write(BinaryWriter w, FireTarget t)
    {
        w.Write((byte)t.Part);
        if (t.Part == FirePart.Entity) w.Write(t.EntityId);
        else w.Write(CellKey.Pack(t.Cell));
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        FindFuels();
        int steps = r.ReadInt32(), maxBurning = r.ReadInt32(), maxLights = r.ReadInt32();
        long burnt = r.ReadInt64(), gasMade = r.ReadInt64(), gasLost = r.ReadInt64(), ashMade = r.ReadInt64(), ashLost = r.ReadInt64();
        Require(steps >= 0 && maxBurning >= 0 && maxLights >= 0 && burnt >= 0
            && gasLost >= 0 && gasLost <= gasMade && ashLost >= 0 && ashLost <= ashMade);

        var boxes = new List<Box3>();
        for (int n = Count(24); n > 0; n--)
        {
            var box = new Box3(new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()), new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
            Require(box.IsValid && !boxes.Contains(box));
            boxes.Add(box);
        }

        var names = new string[Count(1)];
        for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
        Require(names.Distinct().Count() == names.Length);

        var flames = new List<(FireTarget, Flame)>();
        FireTarget? last = null;
        for (int n = Count(28); n > 0; n--)
        {
            var t = Target();
            bool known = Fuel(t, r.ReadInt32(), out ushort mat);
            var f = new Flame
            {
                Mat = mat, Cell = Cell(r.ReadInt64()), Age = r.ReadInt32(), Burnt = r.ReadInt32(),
                Sub = r.ReadByte(), Starved = r.ReadByte(), Choked = Flag(),
            };
            Require(f.Age is >= 0 and <= MaxAge && f.Burnt is >= 0 and <= MaxBurnt && f.Sub < 16 && f.Starved < StarveSteps);
            if (known) flames.Add((t, f));
        }

        var scorched = new List<(FireTarget, ushort, int)>();
        last = null;
        for (int n = Count(13); n > 0; n--)
        {
            var t = Target();
            Require(t.Part != FirePart.Fill);
            bool known = Fuel(t, r.ReadInt32(), out ushort mat);
            int gone = r.ReadInt32();
            Require(gone is > 0 and <= MaxBurnt);
            if (known) scorched.Add((t, mat, gone));
        }

        var damp = new List<(FireTarget, int)>();
        last = null;
        for (int n = Count(9); n > 0; n--)
        {
            var t = Target();
            int left = r.ReadInt32();
            Require(left is > 0 and <= DampSteps);
            damp.Add((t, left));
        }

        var doused = new List<FireTarget>();
        last = null;
        for (int n = Count(5); n > 0; n--) doused.Add(Target());

        long[] hot = ActiveFront.Read(r);
        for (int i = 0; i < hot.Length; i++)
        {
            Cell(hot[i]);
            Require(i == 0 || hot[i] > hot[i - 1]);
        }

        var due = new List<Due>();
        int inFile = -1;
        for (int n = Count(32); n > 0; n--)
        {
            last = null;
            var t = Target();
            int name = r.ReadInt32();
            var place = Cell(r.ReadInt64());
            int age = r.ReadInt32(), gone = r.ReadInt32(), fuel = r.ReadInt32();
            bool choked = Flag();
            byte what = r.ReadByte();
            bool clear = Flag();
            inFile++;
            Require((t.Part == FirePart.Entity) == (name == -1) && name >= -1 && name < names.Length);
            Require(age is >= 0 and <= MaxAge && gone is >= 0 and <= MaxBurnt && fuel >= 0 && what <= 2 + (int)FireEnd.Command);
            Require(!clear || what == (byte)Tell.BurntOut && t.Part != FirePart.Fill);
            ushort mat = 0;
            if (name >= 0 && !_world.Materials.TryId(names[name], out mat)) continue; // gone from the table
            due.Add(new Due
            {
                Info = new FireInfo(t, place, mat, age, gone, fuel, choked), Clear = clear, Depth = 1, InFile = inFile,
                Tell = (Tell)Math.Min(what, (byte)Tell.Extinguished), Why = what < 2 ? default : (FireEnd)(what - 2),
            });
        }

        return () =>
        {
            _steps = steps;
            _maxBurning = maxBurning;
            _maxLights = maxLights;
            UnitsBurnt = burnt;
            GasMade = gasMade;
            GasLost = gasLost;
            AshMade = ashMade;
            AshLost = ashLost;
            _fireproof.AddRange(boxes);
            foreach (var (t, f) in flames) _flames[t] = f;
            _nearStale = true;
            foreach (var (t, mat, gone) in scorched) _scorched[t] = (mat, gone, FaceSide.Both);
            PutSides();
            FlamesChanged();
            if (!_anyFuel) return; // nothing here burns: nothing to wait for either
            foreach (var (t, left) in damp) _damp[t] = left;
            foreach (var t in doused) _doused.Add(t);
            foreach (long key in hot) _hot.Add(key);
            foreach (var d in due) _due.Enqueue(d);
            PutSides();
        };

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of fires");
        }

        // A list of things of at least so many bytes each cannot be longer than what is left of the block.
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

        static Int3 Cell(long key)
        {
            var c = CellKey.Unpack(key);
            Require(CellKey.Pack(c) == key);
            return c;
        }

        FireTarget Target()
        {
            byte part = r.ReadByte();
            Require(part <= (byte)FirePart.Entity);
            FireTarget t;
            if (part == (byte)FirePart.Entity)
            {
                int id = r.ReadInt32();
                Require(id > 0);
                t = FireTarget.Make(FirePart.Entity, default, id);
            }
            else
            {
                var cell = Cell(r.ReadInt64());
                Require(InRange(cell));
                t = FireTarget.Make((FirePart)part, cell, 0);
            }
            Require(last is not { } before || before.CompareTo(t) < 0);
            last = t;
            return t;
        }

        // False for a material that is gone from the table or no longer burns.
        bool Fuel(FireTarget t, int name, out ushort mat)
        {
            mat = 0;
            if (t.Part == FirePart.Entity)
            {
                Require(name == -1);
                return true;
            }
            Require(name >= 0 && name < names.Length);
            return _world.Materials.TryId(names[name], out mat) && mat < _fuels.Length && _fuels[mat] != null;
        }
    }
}
