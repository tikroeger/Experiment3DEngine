namespace Sim;

// Saved as the state block "simulation.falling", present in a file only while falling is
// switched on (or there is still something to tell): who is falling from where and how fast,
// the cells still to be looked at, and what has happened and not been told yet.
public sealed partial class FallSim
{
    internal const string StateKey = "simulation.falling";
    internal const int StateVersion = 2;

    private void Save(BinaryWriter w)
    {
        w.Write(_enabled);
        Write(_agents);
        Write(_entities);
        w.Write(_look.Count);
        foreach (var c in _look) MoverSim.Write(w, c);
        w.Write(_events.Count);
        foreach (var e in _events)
        {
            w.Write((byte)e.Kind);
            w.Write(e.AgentId); w.Write(e.EntityId);
            MoverSim.Write(w, e.From); MoverSim.Write(w, e.To);
            w.Write(e.Millimetres);
            w.Write(e.Into ?? ""); w.Write(e.Depth);
            w.Write(e.MoverId); w.Write(e.StruckId);
        }

        void Write(SortedDictionary<int, Faller> list)
        {
            w.Write(list.Count);
            foreach (var f in list.Values)
            {
                w.Write(f.Id);
                MoverSim.Write(w, f.From);
                MoverSim.Write(w, f.Cell);
                w.Write(f.FromY); w.Write(f.Y); w.Write(f.Speed);
                w.Write(f.Lost);
            }
        }
    }

    private sealed record Saved(bool Enabled, List<Faller> Agents, List<Faller> Entities, List<Int3> Look, List<Told> Events);

    private static InvalidDataException Damaged(string what) => new($"World file has a damaged block of falling things: {what}");

    /// <summary>For a file that comes before anybody has used falling.</summary>
    internal static void Check(BinaryReader r, int version) => Read(r, version);

    private Action Prepare(BinaryReader r, int version)
    {
        var state = Read(r, version);
        return () => Restore(state);
    }

    private static bool Flag(BinaryReader r) => r.ReadByte() switch { 0 => false, 1 => true, _ => throw Damaged("a flag") };

    private static Saved Read(BinaryReader r, int version)
    {
        bool enabled = Flag(r);
        var agents = Fallers();
        var entities = Fallers();
        var look = new List<Int3>();
        for (int n = MoverSim.ReadCount(r); n > 0; n--)
        {
            var c = MoverSim.ReadInt3(r);
            if (look.Count > 0 && MoverSim.Compare(look[^1], c) >= 0) throw Damaged("cells out of order");
            look.Add(c);
        }
        if (!enabled && agents.Count + entities.Count + look.Count > 0) throw Damaged("falling while it is switched off");
        if (version < 2) MoverSim.SkipOldNews(r);
        var events = new List<Told>();
        for (int n = MoverSim.ReadCount(r); n > 0; n--)
        {
            byte kind = r.ReadByte();
            if (kind > (byte)Kind.Struck) throw Damaged("news of an unknown kind");
            int agent = r.ReadInt32(), entity = r.ReadInt32();
            var from = MoverSim.ReadInt3(r);
            var to = MoverSim.ReadInt3(r);
            int millimetres = r.ReadInt32();
            string into = r.ReadString();
            var e = new Told((Kind)kind, agent, entity, from, to, millimetres, into.Length > 0 ? into : null, r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (e.AgentId < -1 || e.EntityId < -1 || e.AgentId >= 0 == e.EntityId >= 0) throw Damaged("news of nobody");
            if (e.Depth < 0 || e.MoverId < -1 || e.StruckId < -1 || (e.Kind == Kind.Struck) != (e.StruckId >= 0)) throw Damaged("news");
            events.Add(e);
        }
        return new Saved(enabled, agents, entities, look, events);

        List<Faller> Fallers()
        {
            var list = new List<Faller>();
            for (int n = MoverSim.ReadCount(r); n > 0; n--)
            {
                var f = new Faller
                {
                    Id = r.ReadInt32(), From = MoverSim.ReadInt3(r), Cell = MoverSim.ReadInt3(r),
                    FromY = r.ReadInt64(), Y = r.ReadInt64(), Speed = r.ReadInt64(), Lost = Flag(r),
                };
                if (f.Id < 0 || (list.Count > 0 && f.Id <= list[^1].Id)) throw Damaged("ids out of order");
                if (f.Speed is < 0 or > TopSpeed) throw Damaged("speed");
                // The exact height goes with the cell; between two steps of a stair they are up to a cell apart.
                if (!Fits(f.FromY, f.From) || !Fits(f.Y, f.Cell)) throw Damaged("height");
                list.Add(f);
            }
            return list;
        }
        static bool Fits(long y, Int3 cell) => y >= (cell.Y - 2L) * Unit && y <= (cell.Y + 2L) * Unit;
    }

    private void Restore(Saved state)
    {
        Reset();
        _enabled = state.Enabled;
        foreach (var f in state.Agents) _agents.Add(f.Id, f);
        foreach (var f in state.Entities) _entities.Add(f.Id, f);
        _entityIdsStale = true;
        foreach (var c in state.Look) _look.Add(c);
        foreach (var e in state.Events) _events.Enqueue(e);
    }
}
