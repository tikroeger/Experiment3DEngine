namespace Sim;

// The state block "crew", version 2, written only if there are workers or ever was a haul. Version 1 is the same, but nothing in it is avoided for more than 50 steps.
//
//   int count, names of the goods that occur; int number of the next haul
//   int count, hauls by number: int id, player, good, count, bool keeps, place from, place to, int priority, long brought
//   int count, workers by agent: int agent, player, byte task, int task id, bool delivers, int count, place source,
//     int good or −1, int in hand or −1, bool ordered, int pause, int count, avoided: byte kind, int id, place, int steps
//   a place: int entity, bool has cell, cell
public sealed partial class Crew
{
    internal const string StateKey = "crew";
    internal const int StateVersion = 2;

    private void Clear()
    {
        _hauls.Clear();
        _workers.Clear();
        _nextHaul = 1;
        _look = null;
    }

    private void Save(BinaryWriter w)
    {
        if (_hauls.Count == 0 && _workers.Count == 0 && _nextHaul == 1) return;
        var goods = new GoodsNames(_world.EntityDefs);
        foreach (var h in _hauls) goods.Note(h.GoodId);
        foreach (var o in _workers)
        {
            if (o.Good >= 0) goods.Note(o.Good);
            if (o.InHand >= 0) goods.Note(o.InHand);
        }
        goods.Write(w);
        w.Write(_nextHaul);
        w.Write(_hauls.Count);
        foreach (var h in _hauls)
        {
            w.Write(h.Id);
            w.Write(h.Player);
            w.Write(goods.Place(h.GoodId));
            w.Write(h.Count);
            w.Write(h.Keeps);
            Write(w, h.From);
            Write(w, h.To);
            w.Write(h.Priority);
            w.Write(h.Brought);
        }
        w.Write(_workers.Count);
        foreach (var o in _workers)
        {
            w.Write(o.AgentId);
            w.Write(o.Player);
            w.Write((byte)o.Task);
            w.Write(o.TaskId);
            w.Write(o.Delivers);
            w.Write(o.Count);
            Write(w, o.Source);
            w.Write(o.Good < 0 ? -1 : goods.Place(o.Good));
            w.Write(o.InHand < 0 ? -1 : goods.Place(o.InHand));
            w.Write(o.Ordered);
            w.Write(o.Pause);
            w.Write(o.Avoid.Count);
            foreach (var (kind, id, source, steps) in o.Avoid)
            {
                w.Write((byte)kind);
                w.Write(id);
                Write(w, source);
                w.Write(steps);
            }
        }
    }

    private static void Write(BinaryWriter w, HaulPlace p)
    {
        var c = p.Cell ?? default;
        w.Write(p.EntityId);
        w.Write(p.Cell != null);
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    private static HaulPlace ReadPlace(BinaryReader r, bool anywhere)
    {
        int entity = r.ReadInt32();
        bool has = SaveCheck.Flag(r);
        var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        Require(entity >= 0 && !(entity != 0 && has) && (has || cell == default) && (anywhere || has || entity != 0), "a place");
        return HaulPlace.Of(entity, has ? cell : null);
    }

    private static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException($"World file has a damaged block of hauling: {what}");
    }

    internal static void Check(World world, BinaryReader r, int version) => Read(world, r, version);

    private Action Prepare(BinaryReader r, int version)
    {
        var (next, hauls, workers) = Read(_world, r, version);
        return () =>
        {
            Clear();
            _nextHaul = next;
            _hauls.AddRange(hauls);
            _workers.AddRange(workers);
        };
    }

    private static (int, List<Haul>, List<CrewWorker>) Read(World world, BinaryReader r, int version)
    {
        var goods = GoodsNames.Read(world.EntityDefs, r);
        int next = r.ReadInt32();
        Require(next >= 1, "the next number");
        var hauls = new List<Haul>();
        for (int n = SaveCheck.Count(r, 63); n > 0; n--)
        {
            int id = r.ReadInt32(), player = r.ReadInt32(), good = goods.ReadGood(r), count = r.ReadInt32();
            bool keeps = SaveCheck.Flag(r);
            var (from, to) = (ReadPlace(r, anywhere: true), ReadPlace(r, anywhere: false));
            var haul = new Haul(id, player, good, world.EntityDefs.All[good].Name, count, keeps, from, to) { Priority = r.ReadInt32(), Brought = r.ReadInt64() };
            Require(id >= 1 && id < next && (hauls.Count == 0 || hauls[^1].Id < id) && count >= (keeps ? 0 : 1) && haul.Brought >= 0 && (keeps || haul.Brought < count) && from != to, "a haul");
            hauls.Add(haul);
        }
        var workers = new List<CrewWorker>();
        for (int n = SaveCheck.Count(r, 52); n > 0; n--)
        {
            var o = new CrewWorker(r.ReadInt32(), r.ReadInt32())
            {
                Task = (CrewTask)r.ReadByte(), TaskId = r.ReadInt32(), Delivers = SaveCheck.Flag(r), Count = r.ReadInt32(), Source = ReadPlace(r, anywhere: true),
            };
            (o.Good, o.InHand) = (Good(), Good());
            o.Ordered = SaveCheck.Flag(r);
            o.Pause = r.ReadInt32();
            bool carries = o.Task is CrewTask.Haul or CrewTask.Supply;
            Require(workers.Count == 0 || workers[^1].AgentId < o.AgentId, "a worker");
            Require(o.Task <= CrewTask.Build && o.Count >= 0 && o.Pause is >= 0 and <= LookEvery && (o.Task != CrewTask.None || !o.Ordered) && carries == (o.Good >= 0) && (carries || !o.Delivers)
                && (!carries || o.Delivers || !o.Source.IsAnywhere) && (o.Task != CrewTask.Haul || hauls.Exists(h => h.Id == o.TaskId)), "what a worker does");
            for (int k = SaveCheck.Count(r, 26); k > 0; k--)
            {
                var kind = (CrewTask)r.ReadByte();
                int id = r.ReadInt32();
                var source = ReadPlace(r, anywhere: true);
                int steps = r.ReadInt32();
                Require(kind <= CrewTask.Build && steps >= 1 && steps <= (version < 2 ? AvoidFor : AvoidForLongest), "what a worker avoids");
                o.Avoid.Add((kind, id, source, steps));
            }
            workers.Add(o);
        }
        return (next, hauls, workers);

        int Good()
        {
            int place = r.ReadInt32();
            Require(place >= -1 && place < goods.Count, "goods");
            return place < 0 ? -1 : goods.Id(place);
        }
    }
}
