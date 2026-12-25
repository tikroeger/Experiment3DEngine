namespace Sim;

// The state block "hazards" (see World.AttachOptionalState). Nobody exposed to anything, no
// kinds of their own and nothing to tell: no block.
//
//   int count, names of the gases used below
//   int count, kinds:   int agent, string kind; by agent
//   int count, agents:  int agent, int count, what each is exposed to: byte kind, int gas (index, -1 for none),
//                       int strength, cell, int steps, int steps below; by agent, then by kind and gas
//   int batch           how many of the following belong to what is being told
//   int count, due:     bool entity, int id, byte kind, byte phase, int gas, int strength, cell, int steps;
//                       of an impact also: int thing, string its type, int by (-1), string cause
// (Version 1 knew no impacts.)
public sealed partial class HazardSim
{
    internal const string StateKey = "hazards";
    internal const int StateVersion = 2;

    private void SaveState(BinaryWriter w)
    {
        if (_kinds.Count == 0 && _running.Count == 0 && _due.Count == 0) return;
        var ids = _running.Keys.Order().ToArray();
        var names = new List<string>();
        var index = new Dictionary<ushort, int> { [MaterialTable.Air] = -1 };
        foreach (int id in ids)
            foreach (var r in _running[id]) Name(r.Gas);
        foreach (var d in _due) Name(d.Gas);
        w.Write(names.Count);
        foreach (string name in names) w.Write(name);

        w.Write(_kinds.Count);
        foreach (var (id, kind) in _kinds)
        {
            w.Write(id);
            w.Write(kind);
        }
        w.Write(ids.Length);
        foreach (int id in ids)
        {
            var list = _running[id];
            w.Write(id);
            w.Write(list.Count);
            foreach (var r in list)
            {
                w.Write((byte)r.Kind);
                w.Write(index[r.Gas]);
                w.Write(r.Strength);
                Write(r.Source);
                w.Write(r.Steps);
                w.Write(r.Below);
            }
        }
        w.Write(_batch);
        w.Write(_due.Count);
        foreach (var d in _due)
        {
            w.Write(d.IsEntity);
            w.Write(d.Id);
            w.Write((byte)d.Kind);
            w.Write((byte)d.Phase);
            w.Write(index[d.Gas]);
            w.Write(d.Strength);
            Write(d.Source);
            w.Write(d.Steps);
            if (d.Kind != HazardKind.Impact) continue;
            w.Write(d.Thing);
            w.Write(d.Type);
            w.Write(d.By);
            w.Write(d.Cause);
        }

        void Name(ushort gas)
        {
            if (index.ContainsKey(gas)) return;
            index[gas] = names.Count;
            names.Add(_world.Materials[gas].Name);
        }

        void Write(Int3 c)
        {
            w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
        }
    }

    /// <summary>Reads and checks a block for a simulation that has nobody to take it yet.</summary>
    internal static void Check(World world, BinaryReader r, int version) => Read(world.Materials, r, version);

    private Action PrepareState(BinaryReader r, int version)
    {
        var (kinds, running, due, batch) = Read(_world.Materials, r, version);
        return () =>
        {
            foreach (var (id, kind) in kinds) _kinds[id] = kind;
            foreach (var (id, list) in running) _running[id] = list;
            foreach (var d in due) _due.Enqueue(d);
            _batch = batch;
        };
    }

    /// <summary>What is about a gas that is gone from the table is dropped.</summary>
    private static (List<(int, string)> Kinds, List<(int, List<Running>)> Running, List<Due> Due, int Batch) Read(MaterialTable materials, BinaryReader r, int version)
    {
        var names = new string[Count(1)];
        for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
        Require(names.Distinct().Count() == names.Length);

        var kinds = new List<(int, string)>();
        int last = -1;
        for (int n = Count(5); n > 0; n--)
        {
            int id = Id(ref last);
            string kind = r.ReadString();
            Require(kind.Length > 0);
            kinds.Add((id, kind));
        }

        var running = new List<(int, List<Running>)>();
        last = -1;
        for (int n = Count(37); n > 0; n--)
        {
            int id = Id(ref last);
            var list = new List<Running>();
            (byte, int) before = (0, int.MinValue);
            int count = Count(29);
            Require(count > 0);
            for (; count > 0; count--)
            {
                byte kind = r.ReadByte();
                bool known = Gas(kind, out ushort gas, out int name);
                Require(kind <= (byte)HazardKind.Gas);
                // (In order of the gas's place in the table, which may be another now: only the kinds are sure to ascend.)
                Require(kind > before.Item1 || before.Item2 == int.MinValue || (kind == (byte)HazardKind.Gas && name != before.Item2));
                before = (kind, name);
                var one = new Running { Kind = (HazardKind)kind, Gas = gas, Strength = r.ReadInt32(), Source = Cell(), Steps = r.ReadInt32(), Below = r.ReadInt32() };
                Require(one.Steps >= 0 && one.Below >= 0);
                if (known && !list.Exists(o => o.Kind == one.Kind && o.Gas == one.Gas)) list.Add(one);
            }
            list.Sort(static (a, b) => (a.Kind, a.Gas).CompareTo((b.Kind, b.Gas)));
            if (list.Count > 0) running.Add((id, list));
        }

        int batch = r.ReadInt32();
        var due = new List<Due>();
        int dues = Count(31), left = batch;
        Require(batch >= 0 && batch <= dues);
        for (int i = 0; i < dues; i++)
        {
            bool entity = Flag();
            int id = r.ReadInt32();
            byte kind = r.ReadByte(), phase = r.ReadByte();
            Require(id >= 0 && kind <= (byte)(version < 2 ? HazardKind.Debris : HazardKind.Impact) && phase <= (byte)HazardPhase.Struck);
            Require((phase == (byte)HazardPhase.Struck) == (kind >= (byte)HazardKind.Blast) && (!entity || kind == (byte)HazardKind.Blast));
            bool known = Gas(kind, out ushort gas, out _);
            var one = new Due { IsEntity = entity, Id = id, Kind = (HazardKind)kind, Phase = (HazardPhase)phase, Gas = gas, Strength = r.ReadInt32(), Source = Cell(), Steps = r.ReadInt32() };
            Require(one.Steps >= 0);
            if (one.Kind == HazardKind.Impact)
            {
                one.Thing = r.ReadInt32();
                one.Type = r.ReadString();
                one.By = r.ReadInt32();
                one.Cause = r.ReadString();
                Require(one.Thing >= 0 && one.Thing > 0 == one.Type.Length > 0 && one.By >= -1);
            }
            if (known) due.Add(one);
            else if (i < left) batch--;
        }
        return (kinds, running, due, batch);

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of hazards");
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

        int Id(ref int before)
        {
            int id = r.ReadInt32();
            Require(id > before);
            return before = id;
        }

        Int3 Cell() => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

        bool Gas(byte kind, out ushort gas, out int name)
        {
            gas = MaterialTable.Air;
            name = r.ReadInt32();
            Require((kind == (byte)HazardKind.Gas) == (name >= 0) && name >= -1 && name < names.Length);
            return name < 0 || materials.TryId(names[name], out gas) && materials[gas].Kind == MaterialKind.Gas;
        }
    }
}
