using System.Text;

namespace Sim;

// The state block "traps" (see World.AttachOptionalState). No traps, nothing crossed and nothing to tell: no block.
//
//   int count, traps by name: text definition (as TrapText writes it), byte mode, byte run, byte flags (holds, fresh, by signs, owes, marked),
//     int step, wait, rest, next, fired, by; int count, agents that know it; int count, teams that do
//   int count, signs to look at: text trap, int by
//   int count, wires flown through: int entity, int by
//   int count, agents to think again: int id
//   int count, lasting: text trap, byte back, int index, left, beat; int count, agents struck
//   int count, movers that traps have made: int mover; int count, whom they have pressed on since they set out: byte agent (or thing), int id
//   int batch            how many of the following belong to what is being told
//   int count, due: byte what, byte kind (news) or back (effect), text trap, int agent, int index, int part
public sealed partial class TrapSim
{
    internal const string StateKey = "traps";
    internal const int StateVersion = 1;

    private void SaveState(BinaryWriter w)
    {
        if (_traps.Count == 0 && _crossed.Count == 0 && _due.Count == 0) return;
        w.Write(_traps.Count);
        foreach (var t in _traps.Values)
        {
            w.Write(TrapText.Write(t.Def));
            w.Write((byte)t.Mode);
            w.Write((byte)t.Run);
            w.Write((byte)((t.Holds ? 1 : 0) | (t.Fresh ? 2 : 0) | (t.BySigns ? 4 : 0) | (t.Owes ? 8 : 0) | (t.Marked ? 16 : 0)));
            w.Write(t.Step); w.Write(t.Wait); w.Write(t.Rest); w.Write(t.Next); w.Write(t.Fired); w.Write(t.By);
            Ids(t.KnownBy);
            Ids(t.KnownTo);
        }
        w.Write(_dirty.Count);
        foreach (var (trap, by) in _dirty) { w.Write(trap); w.Write(by); }
        w.Write(_crossed.Count);
        foreach (var (id, by) in _crossed) { w.Write(id); w.Write(by); }
        Ids(_rethink);
        w.Write(_lasting.Count);
        foreach (var l in _lasting)
        {
            w.Write(l.Trap);
            w.Write(l.Back);
            w.Write(l.Index); w.Write(l.Left); w.Write(l.Beat);
            Ids(l.Struck);
        }
        w.Write(_pressed.Count);
        foreach (var (mover, told) in _pressed)
        {
            w.Write(mover);
            w.Write(told.Count);
            foreach (var (agent, id) in told) { w.Write(agent); w.Write(id); }
        }
        w.Write(_batch);
        w.Write(_due.Count);
        foreach (var d in _due)
        {
            w.Write((byte)d.What);
            w.Write(d.What == DueKind.News ? (byte)d.Kind : (byte)(d.Back ? 1 : 0));
            w.Write(d.Trap);
            w.Write(d.Agent);
            w.Write(d.Index);
            w.Write(d.Part);
        }

        void Ids(SortedSet<int> ids)
        {
            w.Write(ids.Count);
            foreach (int id in ids) w.Write(id);
        }
    }

    /// <summary>Reads and checks a block for a simulation that has nobody to take it yet.</summary>
    internal static void Check(BinaryReader r) => Read(r);

    private sealed class Saved
    {
        public readonly List<(TrapDef Def, Action<Trap> Fill)> Traps = new();
        public readonly List<(string Trap, int By)> Dirty = new();
        public readonly List<(int Id, int By)> Crossed = new();
        public List<int> Rethink = new();
        public readonly List<Lasting> Lasting = new();
        public readonly List<(int Mover, SortedSet<(bool Agent, int Id)> Told)> Pressed = new();
        public readonly List<Due> Due = new();
        public int Batch;
    }

    private Action PrepareState(BinaryReader r)
    {
        var s = Read(r);
        return () =>
        {
            foreach (var (def, fill) in s.Traps)
            {
                var trap = new Trap(this, def);
                fill(trap);
                Enlist(trap);
            }
            foreach (var (trap, by) in s.Dirty) _dirty[trap] = by;
            foreach (var (id, by) in s.Crossed) _crossed[id] = by;
            _rethink.UnionWith(s.Rethink);
            _lasting.AddRange(s.Lasting);
            foreach (var (mover, told) in s.Pressed) _pressed[mover] = told;
            foreach (var d in s.Due) _due.Enqueue(d);
            _batch = s.Batch;
        };
    }

    private static Saved Read(BinaryReader r)
    {
        var s = new Saved();
        var names = new HashSet<string>(StringComparer.Ordinal);
        string? last = null;
        for (int n = Count(40); n > 0; n--)
        {
            TrapDef def;
            string text = r.ReadString();
            try { def = TrapText.ReadTrap(text, default); }
            catch (FormatException) { throw Damaged(); }
            Require(last == null || string.CompareOrdinal(def.Name, last) > 0);
            names.Add(last = def.Name);
            byte mode = r.ReadByte(), run = r.ReadByte(), flags = r.ReadByte();
            int step = r.ReadInt32(), wait = r.ReadInt32(), rest = r.ReadInt32(), next = r.ReadInt32(), fired = r.ReadInt32(), by = Id();
            Require(mode <= (byte)Trap.ModeKind.Jammed && run <= (byte)Trap.RunKind.Back && flags < 32);
            Require(step >= 0 && wait >= 0 && rest >= 0 && next >= 0 && fired >= 0);
            Require(step <= (run == (byte)Trap.RunKind.Back ? def.Back : def.Do).Count);
            var knownBy = Ids(0);
            var knownTo = Ids(int.MinValue);
            s.Traps.Add((def, t =>
            {
                (t.Mode, t.Run) = ((Trap.ModeKind)mode, (Trap.RunKind)run);
                (t.Holds, t.Fresh, t.BySigns, t.Owes, t.Marked) = ((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0);
                (t.Step, t.Wait, t.Rest, t.Next, t.Fired, t.By) = (step, wait, rest, next, fired, by);
                t.KnownBy.UnionWith(knownBy);
                t.KnownTo.UnionWith(knownTo);
            }));
        }
        last = null;
        for (int n = Count(5); n > 0; n--)
        {
            string trap = r.ReadString();
            Require(names.Contains(trap) && (last == null || string.CompareOrdinal(trap, last) > 0));
            s.Dirty.Add((last = trap, Id()));
        }
        int before = 0;
        for (int n = Count(8); n > 0; n--)
        {
            int id = r.ReadInt32();
            Require(id > before);
            s.Crossed.Add((before = id, Id()));
        }
        s.Rethink = Ids(0);
        for (int n = Count(18); n > 0; n--)
        {
            var l = new Lasting { Trap = r.ReadString(), Back = Flag(), Index = r.ReadInt32(), Left = r.ReadInt32(), Beat = r.ReadInt32() };
            Require(names.Contains(l.Trap) && l.Index >= 0 && l.Left > 0 && l.Beat >= 0);
            l.Struck.UnionWith(Ids(0));
            s.Lasting.Add(l);
        }
        before = 0;
        for (int n = Count(8); n > 0; n--)
        {
            int mover = r.ReadInt32();
            Require(mover > before);
            before = mover;
            var told = new SortedSet<(bool Agent, int Id)>();
            for (int k = Count(5); k > 0; k--)
            {
                var one = (Flag(), r.ReadInt32());
                Require(one.Item2 >= 0 && (told.Count == 0 || told.Max.CompareTo(one) < 0));
                told.Add(one);
            }
            s.Pressed.Add((mover, told));
        }
        s.Batch = r.ReadInt32();
        int dues = Count(15);
        Require(s.Batch >= 0 && s.Batch <= dues);
        for (; dues > 0; dues--)
        {
            byte what = r.ReadByte(), kind = r.ReadByte();
            Require(what <= (byte)DueKind.Effect && kind <= (what == (byte)DueKind.News ? (byte)TrapNewsKind.Found : 1));
            var d = new Due { What = (DueKind)what, Trap = r.ReadString(), Agent = Id(), Index = r.ReadInt32(), Part = r.ReadInt32() };
            if (d.What == DueKind.News) d.Kind = (TrapNewsKind)kind;
            else d.Back = kind == 1;
            Require(names.Contains(d.Trap) && d.Index >= 0 && d.Part >= 0);
            s.Due.Add(d);
        }
        return s;

        static InvalidDataException Damaged() => new("World file has a damaged block of traps");

        static void Require(bool ok)
        {
            if (!ok) throw Damaged();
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

        List<int> Ids(int least)
        {
            var ids = new List<int>();
            for (int n = Count(4); n > 0; n--)
            {
                int id = r.ReadInt32();
                Require(id >= least && (ids.Count == 0 || id > ids[^1]));
                ids.Add(id);
            }
            return ids;
        }
    }
}
