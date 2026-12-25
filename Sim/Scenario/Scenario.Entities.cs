namespace Sim.Scenarios;

// Entities (doors, levers, lamps, items) as part of scenario logic.
//
// Rules refer to an entity by a handle: the text in its "name" value (state or property)
// if it has one, otherwise the name of its type. So "vault_door" is one door a level
// named, and "lamp" is every lamp nobody named.
//
// What entities do becomes events of kind Entity, named "<handle>.<what>":
//   "<handle>.<key>"       a state value changed; Value is the new value as a number
//                          (true is 1), Text the new value if it is a text; Agent who did it, or
//                          if a rule did, the agent of the event the rule answers to
//   "<handle>.placement"   it was put somewhere else; Value is the EntityPlacement, Text its
//                          name in lower case ("held" for an item taken), Agent who holds it
//                          or, if nobody does, who put it there
//   "<handle>.status"      it is a machine and does something else than before; Value is 1 if it
//                          runs now, Text the status ("runs", "waits", "blocked", "broken", "off")
//   "<handle>.fault"       something wrong with a machine can be noticed more, or less, than before
//                          (MachineFaults); Text its name, Value the stage: 0 not at all,
//                          1 heard, 2 seen, 3 broken
//   "<handle>.removed"     it is gone for good; Agent who did it
//   "<handle>:<verb>"      an agent did something to it (Simulation.Interacted: a lever used,
//                          a chest opened by hand); Agent is who did it
// They are only raised while a trigger or an EventRaised handler could be listening.
// What machines make is told as an event of the game's kind, "made:<good>", once in a world step
// for each kind of goods, with the number made since the world began as its value; what is
// built with the builder likewise as "built:<name>", once for each.
public sealed partial class Scenario
{
    /// <summary>The state or property value that gives an entity the name rules know it by.</summary>
    public const string EntityNameKey = "name";

    /// <summary>The name rules know an entity by: its "name" value, or else the name of its type.</summary>
    public static string HandleOf(Entity entity)
    {
        string name = entity.Get(EntityNameKey).AsText;
        return name.Length > 0 ? name : entity.Def.Name;
    }

    private readonly List<Entity> _entityScratch = new();

    private void AttachEntities()
    {
        var entities = Sim.World.Entities;
        // Noted when it is done: who set it off, and whose allowance it draws on, is known only
        // then. Entity events are told once the whole change is made, when the rule that made it
        // may have ended. Rules run when it is told.
        // Which entity a handle means: noted at the moment of the change, not when it is told.
        entities.Noted += (what, _, key) =>
        {
            if (what is World.Event.Added or World.Event.Removed || (what == World.Event.State && key == EntityNameKey)) _entitiesStamp++;
        };
        entities.Noted += (what, e, key) =>
        {
            if (what == World.Event.State) OnEntityState(e, key!);
            else if (what == World.Event.Moved)
            {
                NoteOnWay(e);
                OnEntityMoved(e);
            }
            else if (what == World.Event.Removed) PostEntity(e, "removed", Acting ?? -1, 1, null);
        };
        entities.StateChanged += (_, _) => HandleNoted();
        entities.Moved += _ => HandleNoted();
        entities.Removed += _ => HandleNoted();
        // Taken out or brought back: the built-in tag "present" changes, told like any tag (lost: value 0).
        Sim.AgentTakenOut += (agent, taken) =>
            PostFromSim(new ScenarioEvent(ScenarioEventKind.Tag, PresentTag, agent.Id, taken ? 0 : 1, taken ? 1 : 0));
        // Leaving for good while present is losing the tag as well; who was taken out had lost it already.
        Sim.AgentLeft += agent =>
        {
            if (!agent.TakenOut) PostFromSim(new ScenarioEvent(ScenarioEventKind.Tag, PresentTag, agent.Id, 0, 1));
        };
        // And who comes into being gains it. That is noted and told with the next thing that happens,
        // not from inside Spawn: the game has not set the newcomer's team or tags yet.
        Sim.AgentSpawned += agent => Note(new ScenarioEvent(ScenarioEventKind.Tag, PresentTag, agent.Id, 1, 0));
        Sim.MachineStatusNoted += m => PostEntity(m.Entity!, "status", -1, m.Runs ? 1 : 0, StatusName(m.Status));
        Sim.FaultNoted += (m, fault, now) => PostEntity(m.Entity!, "fault", -1, (long)now, fault.Name);
        Sim.GoodsMadeNoted += (good, ever) => PostCount("made:" + good.Name, ever);
        Sim.BuiltNoted += (def, ever) => PostCount("built:" + def, ever);
        Sim.Interacted += (agent, e, verb) =>
        {
            // (With or without anybody who wants to hear of the verb: what was noted before it is told now.)
            if (!EntityEventsWanted)
            {
                HandleNoted();
                return;
            }
            _quietNext = EntityEventsForListenersOnly;
            PostFromSim(new ScenarioEvent(ScenarioEventKind.Entity, HandleOf(e) + ":" + verb, agent.Id));
        };
    }

    /// <summary>Id of the agent whose doing it is what is being done to an entity right now; null for nobody.</summary>
    private int? Acting => Sim.World.Acting?.Id;

    // Also when a condition reads entities: stages and objectives are looked at again when something has happened.
    private bool EntityEventsWanted => !_loading && (EventRaised != null || _entityConditions || Triggers.ListensFor(ScenarioEventKind.Entity));

    // No rule and no condition follows entities: their events are made for whoever listens, and for nothing else.
    private bool EntityEventsForListenersOnly => !_entityConditions && !Triggers.ListensFor(ScenarioEventKind.Entity);

    private void PostEntity(Entity e, string what, int agent, long value, string? text)
    {
        if (!EntityEventsWanted) return;
        // Decided now, when the change is noted: it is told later, and must not reach another event in between.
        _quietNext = EntityEventsForListenersOnly;
        Note(new ScenarioEvent(ScenarioEventKind.Entity, HandleOf(e) + "." + what, agent, value, 0, text));
    }

    private void OnEntityState(Entity e, string key)
    {
        if (!EntityEventsWanted) return;
        var v = e.Get(key);
        bool text = v.Kind == EntityValueKind.Text;
        PostEntity(e, key, Acting ?? Current.Agent, text ? 0 : (long)Math.Round(v.AsNumber), text ? v.AsText : null);
    }

    private void OnEntityMoved(Entity e) =>
        PostEntity(e, "placement", e.Placement == EntityPlacement.Held ? e.HolderId : Acting ?? -1, (long)e.Placement, e.Placement.ToString().ToLowerInvariant());

    /// <summary>Something of which there is one more, or several, as an event of the game's kind.</summary>
    private void PostCount(string name, long ever)
    {
        if (_loading || (!Triggers.ListensFor(ScenarioEventKind.Game) && EventRaised == null)) return;
        var e = new ScenarioEvent(ScenarioEventKind.Game, name, -1, ever);
        if (!Triggers.AnyoneListensFor(e))
        {
            if (EventRaised == null) return;
            _quietNext = true;
        }
        PostFromSim(e);
    }

    /// <summary>The machine that the first entity with the handle is, or null.</summary>
    internal Machine? FindMachine(string handle) => FindEntity(handle) is { } e ? Sim.MachinesIfAny?.Of(e) : null;

    internal static string StatusName(MachineStatus status) => status switch
    {
        MachineStatus.Runs => "runs", MachineStatus.Waits => "waits", MachineStatus.Blocked => "blocked", MachineStatus.Off => "off",
        MachineStatus.Broken => "broken", MachineStatus.Away => "away", _ => "idle",
    };

    /// <summary>The first entity (by id) with the handle, or null.</summary>
    public Entity? FindEntity(string handle)
    {
        // Asked by conditions, a stage's among them, with every step: the answer is kept per handle,
        // also "nobody", for as long as no entity has come, gone or changed its name.
        // (A load counts by itself, so that nobody who hears of it before the rules do finds the old answer.)
        long stamp = _entitiesStamp + Sim.World.Entities.Replaced;
        if (_foundEntities.TryGetValue(handle, out var known) && known.Stamp == stamp)
        {
            if (known.Entity is not { } k) return null;
            // (Taken away without a word yet, as what an agent carried when it left: look again.)
            if (Sim.World.Entities.Get(k.Id) == k) return k;
        }
        Entity? found = null;
        foreach (var e in Sim.World.Entities.All)
            if (HandleOf(e) == handle)
            {
                found = e;
                break;
            }
        // (Handles come from rules and conditions, which are few; should a game ask for ever new ones, start over.)
        if (_foundEntities.Count >= 4096) _foundEntities.Clear();
        _foundEntities[handle] = (found, stamp);
        return found;
    }

    /// <summary>
    /// Puts the first entity with the handle into the cell of a marker, turned as the marker says if
    /// it says so. False if there is no such entity or marker, no room, or if it is no thing for a cell.
    /// </summary>
    public bool MoveEntity(string handle, string marker)
    {
        if (FindEntity(handle) is not { } e || e.Def.FaceMounted || !Sim.World.Markers.TryGet(marker, out var place)) return false;
        int rotation = place.Facing is { } degrees ? QuarterTurns(degrees) : e.Rotation;
        return Sim.World.Entities.PlaceInCells(e, place.Cell, rotation);
    }

    /// <summary>Takes everybody with a tag out of the game for good (<see cref="Simulation.Despawn"/>); what they carry is put down. Says how many. What a listener throws comes when all are gone.</summary>
    public int TakeAway(string tag)
    {
        using var telling = Sim.World.Telling();
        int gone = 0, loads = Sim.World.LoadCount;
        List<Exception>? errors = null;
        foreach (var a in Sim.Agents.Where(a => HasTag(a, tag)).ToArray())
        {
            try { if (Sim.Despawn(a)) gone++; }
            catch (Exception x) { World.Note(x, ref errors); }
            if (Sim.World.LoadCount != loads) break;
        }
        World.Throw(errors);
        return gone;
    }

    /// <summary>
    /// Puts the first entity with the handle a stretch further along a route: to the point after the one it is at, or to the first if it is
    /// at none. At the end it stays, unless the route has <c>loop=true</c>. Where there is no room it stays as well. On a route that comes
    /// by a cell several times it is remembered, also in a save, which time this is; whatever was put there otherwise is at the first.
    /// </summary>
    public bool MoveEntityAlong(string handle, string route)
    {
        if (FindEntity(handle) is not { } e || e.Def.FaceMounted || !Sim.World.Routes.TryGet(route, out var way)) return false;
        var points = way.Points;
        int next = 0;
        if (e.Placement == EntityPlacement.Cells)
        {
            if (_onWay.TryGetValue(e.Id, out var known) && known.Route == route && known.Point < points.Count && points[known.Point].Cell == e.Cell) next = known.Point + 1;
            else
                for (int i = 0; i < points.Count; i++)
                    if (points[i].Cell == e.Cell) { next = i + 1; break; }
        }
        if (next == points.Count)
        {
            if (!way.Data.Flag("loop") || next == 1) return false;
            next = points[0].Cell == e.Cell ? 1 : 0; // (a route that ends where it begins)
        }
        var place = points[next];
        int times = 0;
        foreach (var p in points) if (p.Cell == place.Cell) times++;
        // Kept as soon as it is there, before anybody is told: who saves then has it in the file.
        _goingAlong = times > 1 ? (e.Id, route, next) : null;
        int epoch = Epoch;
        try
        {
            if (!Sim.World.Entities.PlaceInCells(e, place.Cell, place.Facing is { } degrees ? QuarterTurns(degrees) : e.Rotation)) return false;
            if (epoch == Epoch && _goingAlong != null) NoteOnWay(e); // two points in one cell: nothing moved
            return true;
        }
        finally { _goingAlong = null; }
    }

    // At which point of a route a thing is, by its id: only where the route comes by that cell several times.
    private readonly SortedDictionary<int, (string Route, int Point)> _onWay = new();
    private (int Id, string Route, int Point)? _goingAlong;

    /// <summary>A thing is in another place: at a point of its way, or taken off it.</summary>
    private void NoteOnWay(Entity e)
    {
        if (_goingAlong is { } going && going.Id == e.Id)
        {
            _onWay[e.Id] = (going.Route, going.Point);
            _goingAlong = null;
        }
        else if (_onWay.Count > 0) _onWay.Remove(e.Id);
    }

    internal const string WaysKey = "scenario-ways";

    private void AttachWays()
    {
        Sim.World.Reloaded += _onWay.Clear;
        Sim.World.AttachOptionalState(WaysKey, 1, w =>
        {
            foreach (int id in _onWay.Keys.ToArray())
                if (Sim.World.Entities.Get(id) == null) _onWay.Remove(id);
            if (_onWay.Count == 0) return;
            w.Write(_onWay.Count);
            foreach (var (id, (route, point)) in _onWay)
            {
                w.Write(id);
                w.Write(route);
                w.Write(point);
            }
        }, (r, _) =>
        {
            var ways = ReadWays(r);
            return () =>
            {
                _onWay.Clear();
                foreach (var (id, route, point) in ways) _onWay.Add(id, (route, point));
            };
        });
    }

    internal static List<(int Id, string Route, int Point)> ReadWays(BinaryReader r)
    {
        int count = ReadCount(r, 10, "things on a route");
        var ways = new List<(int, string, int)>();
        for (int i = 0, last = -1; i < count; i++)
        {
            int id = r.ReadInt32();
            string route = ReadName(r, "a route");
            int point = r.ReadInt32();
            if (id <= last || point < 0) throw Bad("a thing on a route");
            last = id;
            ways.Add((id, route, point));
        }
        return ways;
    }

    private static int QuarterTurns(int degrees) => (int)Math.Round(degrees / 90.0, MidpointRounding.AwayFromZero) & 3;

    private readonly Dictionary<string, (Entity? Entity, long Stamp)> _foundEntities = new(StringComparer.Ordinal);
    // Counted up whenever which entity a handle means may have changed.
    private long _entitiesStamp;

    /// <summary>Sets a state value on every entity with the handle. Returns how many there were.</summary>
    public int SetEntityState(string handle, string key, EntityValue value) => ChangeEntities(handle, key, value, toggle: false, ofRule: false);

    /// <summary>Flips a yes-or-no state value on every entity with the handle.</summary>
    public int ToggleEntityState(string handle, string key) => ChangeEntities(handle, key, default, toggle: true, ofRule: false);

    /// <summary>The same as an action of a rule: a save made half way goes on with the entities still to do.</summary>
    internal void ChangeEntitiesByRule(string handle, string key, EntityValue value, bool toggle) => ChangeEntities(handle, key, value, toggle, ofRule: true);

    // The entities a rule's action is still to change: a stretch of the scratch list. (Kept
    // apart from what a listener switches through the scenario meanwhile.)
    private int _ruleNext, _ruleEnd;
    private int[]? _resumeIds;
    internal void ResumeWith(int[]? ids) => _resumeIds = ids;

    /// <summary>The ids of the entities the action at work is still to change, or null if no such action is at work.</summary>
    private int[]? EntitiesStillToDo()
    {
        if (_ruleEnd == 0) return null;
        var ids = new int[Math.Max(0, Math.Min(_ruleEnd, _entityScratch.Count) - _ruleNext)];
        for (int i = 0; i < ids.Length; i++) ids[i] = _entityScratch[_ruleNext + i].Id;
        return ids;
    }

    private int ChangeEntities(string handle, string key, EntityValue value, bool toggle, bool ofRule)
    {
        // Collected first: a handler of the change may add or remove entities.
        int start = _entityScratch.Count;
        if (ofRule && _resumeIds is { } ids)
        {
            // From a save made while this action was at work: exactly the ones it had still to do.
            _resumeIds = null;
            foreach (int id in ids)
                if (Sim.World.Entities.Get(id) is { } e) _entityScratch.Add(e);
        }
        else
        {
            foreach (var e in Sim.World.Entities.All)
                if (HandleOf(e) == handle) _entityScratch.Add(e);
        }
        int count = _entityScratch.Count - start;
        int epoch = Epoch;
        try
        {
            // (Others listen to entities too. One of them loading a file ends this; one that
            // saves finds what is still to do; one that throws does not cost the others their turn.)
            if (ofRule) _ruleEnd = start + count;
            for (int i = start; i < start + count && epoch == Epoch; i++)
            {
                var e = _entityScratch[i];
                if (ofRule) _ruleNext = i + 1;
                if (!e.Alive) continue;
                try { e.Set(key, toggle ? !e.Get(key).AsBool : value); }
                catch (Exception x) { Caught(x); }
            }
        }
        finally
        {
            if (ofRule) _ruleEnd = 0;
            _entityScratch.RemoveRange(start, Math.Min(count, _entityScratch.Count - start));
        }
        return count;
    }
}
