using Sim.Scenarios;

namespace Sim;

// What plates and wires feel, and which entities the signs of traps speak of. All of it but what
// has crossed a wire and which traps are still to be looked at is found again after a load.
public sealed partial class TrapSim
{
    private sealed class Sensor(Entity entity)
    {
        public readonly Entity Entity = entity;
        public readonly SenseRules Rules = entity.Def.Senses!;
        /// <summary>Where what it feels is.</summary>
        public readonly List<Int3> Spots = new();
        /// <summary>What lies there, and whether anything does.</summary>
        public double ThingWeight;
        public bool Things;
        /// <summary>Who is there in this tick.</summary>
        public double Bodies;
        public bool People;
        public int Who;
    }

    /// <summary>By id.</summary>
    private readonly List<Sensor> _sensors = new();
    private readonly Dictionary<Int3, List<Sensor>> _bySpot = new();
    private bool _sensorsStale = true, _thingsStale = true;
    /// <summary>What flew through a wire since the last step, and whose doing that was.</summary>
    private readonly SortedDictionary<int, int> _crossed = new();

    // The traps that wait for a state of the entities with a name, and those entities.
    private readonly Dictionary<string, List<Trap>> _watched = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedDictionary<int, Entity>> _named = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _handles = new();
    private bool _watchStale = true;
    /// <summary>Traps whose signs may have changed, and who changed them (-1 for nobody).</summary>
    private readonly SortedDictionary<string, int> _dirty = new(StringComparer.Ordinal);

    // ---- what changes ----

    /// <summary>Something about an entity has changed, this moment.</summary>
    private void Noticed(World.Event what, Entity e, string? key)
    {
        if (_world.BeingLoaded) return;
        if (what != World.Event.State)
        {
            if (e.Def.Senses != null) _sensorsStale = _dangerStale = true;
            _thingsStale = true;
        }
        if (_traps.Count == 0) return;
        bool stale = _watchStale;
        Watch();
        int by = _world.Acting?.Id ?? (what == World.Event.Moved && e.Placement == EntityPlacement.Held ? e.HolderId : -1);
        string? before = _handles.GetValueOrDefault(e.Id) ?? (what == World.Event.Removed ? Scenario.HandleOf(e) : null), now = what == World.Event.Removed ? null : Scenario.HandleOf(e);
        if (now != null && !_watched.ContainsKey(now)) now = null;
        if (before != null && !_watched.ContainsKey(before)) before = null;
        if (stale && what == World.Event.State && key == Scenario.EntityNameKey)
            foreach (var trap in _list) _dirty.TryAdd(trap.Name, by); // whose it was is not known any more
        if (before != now)
        {
            if (before != null)
            {
                _named.GetValueOrDefault(before)?.Remove(e.Id);
                _handles.Remove(e.Id);
                Dirty(before, by);
            }
            if (now != null) Name(e, now);
            _dangerStale = true;
        }
        if (now != null) Dirty(now, by);
    }

    private void Name(Entity e, string handle)
    {
        if (!_named.TryGetValue(handle, out var list)) _named[handle] = list = new SortedDictionary<int, Entity>();
        list[e.Id] = e;
        _handles[e.Id] = handle;
    }

    private void Dirty(string handle, int by)
    {
        foreach (var trap in _watched[handle])
            if (!_dirty.TryGetValue(trap.Name, out int who) || who < 0) _dirty[trap.Name] = by;
    }

    private void Watch()
    {
        if (!_watchStale) return;
        _watchStale = false;
        _watched.Clear();
        _named.Clear();
        _handles.Clear();
        foreach (var trap in _traps.Values)
        foreach (var sign in trap.Def.When)
        {
            if (!_watched.TryGetValue(sign.Handle, out var list)) _watched[sign.Handle] = list = new List<Trap>();
            if (!list.Contains(trap)) list.Add(trap);
        }
        if (_watched.Count == 0) return;
        foreach (var e in _world.Entities.All)
            if (Scenario.HandleOf(e) is var handle && _watched.ContainsKey(handle)) Name(e, handle);
    }

    /// <summary>Do as many of its signs hold as it needs? One without signs is always in its rhythm, or never goes off by itself.</summary>
    private bool SignsHold(TrapDef def)
    {
        if (def.When.Count == 0) return def.Every > 0;
        Watch();
        int hold = 0;
        foreach (var sign in def.When)
            if (IsSo(sign) != sign.Not) hold++;
        return hold >= (def.Need == 0 ? def.When.Count : def.Need);
    }

    private bool IsSo(TrapSign sign)
    {
        bool taken = sign.Key == TrapSign.Taken;
        if (!_named.TryGetValue(sign.Handle, out var entities) || entities.Count == 0) return taken;
        foreach (var e in entities.Values)
            if (taken ? e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) : e.Get(sign.Key).AsBool) return true;
        return false;
    }

    // ---- plates and wires ----

    private void Sensors()
    {
        if (!_sensorsStale) return;
        _sensorsStale = false;
        _thingsStale = true;
        _sensors.Clear();
        _bySpot.Clear();
        if (!_world.EntityDefs.AnySenses) return;
        foreach (var e in _world.Entities.All)
        {
            if (e.Def.Senses == null || e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) continue;
            var sensor = new Sensor(e);
            _sensors.Add(sensor);
            Spots(e, sensor.Spots);
            foreach (var c in sensor.Spots)
            {
                if (!_bySpot.TryGetValue(c, out var list)) _bySpot[c] = list = new List<Sensor>();
                list.Add(sensor);
            }
        }
    }

    private void Spots(Entity e, List<Int3> into)
    {
        if (e.Placement == EntityPlacement.Face)
        {
            foreach (var f in _world.Entities.FacesOf(e))
            {
                if (e.Side != FaceSide.Negative) into.Add(f.Cell);
                if (e.Side != FaceSide.Positive && (f.Axis != Axis.Y || e.Side == FaceSide.Negative)) into.Add(f.Opposite);
            }
            return;
        }
        var cells = _world.Entities.CellsOf(e);
        if (!e.Def.BlocksMovement) into.AddRange(cells);
        else
            foreach (var c in cells)
                if (e.Def.Shape == null ? c.Y == e.Cell.Y + e.Size.Y - 1 : !cells.Contains(c + Int3.Up)) into.Add(c + Int3.Up);
    }

    /// <summary>For flights: a thing has come into a cell.</summary>
    internal void FlewInto(Int3 cell, int by)
    {
        if (!_world.EntityDefs.AnySenses) return;
        Sensors();
        if (!_bySpot.TryGetValue(cell, out var list)) return;
        foreach (var sensor in list)
            if (sensor.Rules is { Crossed: true, Things: true }) _crossed[sensor.Entity.Id] = by;
    }

    private void Weigh()
    {
        if (!_thingsStale) return;
        _thingsStale = false;
        var store = _world.Entities;
        var seen = new HashSet<int>();
        foreach (var sensor in _sensors)
        {
            sensor.ThingWeight = 0;
            sensor.Things = false;
            if (!sensor.Rules.Things) continue;
            seen.Clear();
            foreach (var c in sensor.Spots)
            foreach (var e in store.At(c))
            {
                if (e == sensor.Entity || e.Def.Senses != null || e.Placement != EntityPlacement.Cells || !seen.Add(e.Id)) continue;
                double weight = store.WeightOf(e);
                sensor.ThingWeight += weight;
                sensor.Things |= weight > 0;
            }
            foreach (var inner in store.ContentsOf(sensor.Entity)) sensor.ThingWeight += store.WeightOf(inner);
        }
    }

    private void Sense(bool beat)
    {
        Sensors();
        if (_sensors.Count > 0)
        {
            Weigh();
            foreach (var sensor in _sensors) (sensor.Bodies, sensor.People, sensor.Who) = (0, false, -1);
            var agents = _sim.Agents;
            for (int i = 0; i < agents.Count; i++)
            {
                var agent = agents[i];
                if (!agent.Present || !agent.LeavesTraces) continue;
                Feel(agent, agent.Cell, head: false);
                if (_sim.HeadOf(agent) is var above && above != agent.Cell) Feel(agent, above, head: true);
            }
            foreach (var sensor in _sensors)
            {
                var (e, rules) = (sensor.Entity, sensor.Rules);
                bool was = e.IsOn;
                if (rules.Stays && was) continue;
                double own = e.Get(SensesKey).AsNumber;
                int who = sensor.Who;
                bool on = false;
                if (rules.Weight is { } least) on = sensor.Bodies + sensor.ThingWeight >= (own > 0 ? own : least) - 1e-9;
                if (rules.Crossed && !on)
                {
                    on = sensor.People || sensor.Things;
                    if (!on && _crossed.TryGetValue(e.Id, out int by)) (on, who) = (true, by);
                }
                if (rules.Light is { } level && !on) on = beat ? IsLit(sensor, own > 0 ? own : level) : was && rules is { Weight: null, Crossed: false };
                if (on != was)
                    using (_world.As(who >= 0 ? _sim.AgentById(who) : null)) e.Set(StateKeys.On, on);
            }
        }
        _crossed.Clear();
        if (beat) Look();
    }

    private bool IsLit(Sensor sensor, double level)
    {
        foreach (var c in sensor.Spots)
            if (_sim.Lights.LightAt(c) >= level) return true;
        return false;
    }

    private void Feel(Agent agent, Int3 cell, bool head)
    {
        if (!_bySpot.TryGetValue(cell, out var list)) return;
        foreach (var sensor in list)
        {
            if (!sensor.Rules.People || head && !sensor.Rules.Crossed || sensor.Who == agent.Id || StepsOver != null && _world.Ask(StepsOver, agent, sensor.Entity)) continue;
            sensor.People = true;
            if (!head && sensor.Rules.Weight != null) sensor.Bodies += Math.Max(0, BodyWeight != null ? _world.Ask(BodyWeight, agent) : PersonWeight + _world.Entities.CarriedWeight(agent));
            if (sensor.Who < 0) sensor.Who = agent.Id;
        }
    }
}
