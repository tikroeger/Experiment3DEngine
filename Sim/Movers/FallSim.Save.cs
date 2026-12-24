namespace Sim;

// Saved as the state block "simulation.falling", present in a file only while falling is
// switched on: who is falling from where and how fast, and the cells still to be looked at.
public sealed partial class FallSim
{
    internal const string StateKey = "simulation.falling";
    internal const int StateVersion = 1;

    internal void Save(BinaryWriter w)
    {
        Write(_agents);
        Write(_entities);
        w.Write(_look.Count);
        foreach (var c in _look) Cell(c);

        void Write(SortedDictionary<int, Faller> list)
        {
            w.Write(list.Count);
            foreach (var f in list.Values)
            {
                w.Write(f.Id);
                Cell(f.From);
                Cell(f.Cell);
                w.Write(f.FromY); w.Write(f.Y); w.Write(f.Speed);
                w.Write(f.Lost);
            }
        }
        void Cell(Int3 c) { w.Write(c.X); w.Write(c.Y); w.Write(c.Z); }
    }

    internal static Action Prepare(Simulation sim, BinaryReader r)
    {
        var agents = Read(0);
        var entities = Read(1);
        var look = new List<Int3>();
        for (int n = Count(); n > 0; n--)
        {
            var c = Cell();
            if (look.Count > 0 && MoverSim.Compare(look[^1], c) >= 0) throw Damaged("cells out of order");
            look.Add(c);
        }
        return () => sim.Falls.Restore(agents, entities, look);

        List<Faller> Read(int least)
        {
            var list = new List<Faller>();
            for (int n = Count(); n > 0; n--)
            {
                var f = new Faller { Id = r.ReadInt32(), From = Cell(), Cell = Cell(), FromY = r.ReadInt64(), Y = r.ReadInt64(), Speed = r.ReadInt64() };
                byte lost = r.ReadByte();
                f.Lost = lost == 1;
                if (lost > 1 || (f.Lost && least == 1)) throw Damaged("a flag");
                if (f.Id < least || (list.Count > 0 && f.Id <= list[^1].Id)) throw Damaged("ids out of order");
                if (f.Speed is < 0 or > TopSpeed) throw Damaged("speed");
                list.Add(f);
            }
            return list;
        }
        int Count()
        {
            int n = r.ReadInt32();
            return n >= 0 && n <= r.BaseStream.Length - r.BaseStream.Position ? n : throw Damaged("a count");
        }
        Int3 Cell() => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        static InvalidDataException Damaged(string what) => new($"World file has a damaged block of falling things: {what}");
    }

    private void Restore(List<Faller> agents, List<Faller> entities, List<Int3> look)
    {
        Reset();
        _enabled = true;
        foreach (var f in agents) _agents.Add(f.Id, f);
        foreach (var f in entities) _entities.Add(f.Id, f);
        foreach (var c in look) _look.Add(c);
    }
}
