using Sim;
using Sim.Ai;
using Sim.Levels;
using Sim.Scenarios;

namespace Tomb;

/// <summary>
/// An afternoon at the tomb of the Weighing Queen: two explorers, one light and one strong, and a tomb in which every plate,
/// shelf and pedestal is a scale. The rules of the game, without anything that draws or listens to a mouse.
///
/// What is where stands in <c>Levels/tomb.level</c>, traps included, what follows from what in <c>Levels/tomb.json</c> (both
/// embedded in this library). This class sets the engine up with them and does the parts that are neither: what a load does
/// to somebody, who notices what, what a blow costs. The verbs are in TombGame.Actions.cs, the end in TombGame.Story.cs.
/// </summary>
public sealed partial class TombGame
{
    /// <summary>With as much as they can carry they are this much slower.</summary>
    private const float SlowedByLoad = 0.45f;
    private const float RunFactor = 1.5f;
    private const int GraceTicks = 60, HealTicks = 20 * 60, ChokeTicks = 4 * 60;
    /// <summary>Of 255 in the cell the head is in: from here on it is under the sand.</summary>
    private const int OverTheHead = 110;

    private readonly List<Explorer> _party = new();

    public TombGame()
    {
        var level = LevelReader.Read(Resource("tomb.level"), new LevelReadOptions
        {
            SourceName = "tomb.level",
            NewWorld = materials => new World(materials, TombDefs.Create()),
        });
        Sim = new Simulation(level.World);
        if (LevelEntities.Spawn(level) is { Count: > 0 } left) throw new InvalidDataException($"tomb.level: nobody knows what a {left[0].Type} is");
        LevelTraps.Set(level, Sim);
        RegisterVerbs();
        SetTerms();
        SetUpParty();
        SetUpDangers();
        SetUpStory();
        SetUpSaving();
    }

    private static string Resource(string name)
    {
        using var stream = typeof(TombGame).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public Simulation Sim { get; }
    public World World => Sim.World;
    public Scenario Story => Sim.Scenario;
    public IReadOnlyList<Explorer> Party => _party;
    /// <summary>Those who are still up.</summary>
    public IEnumerable<Explorer> Up => _party.Where(w => !w.Down);
    public Explorer? Of(Agent? agent) => agent != null && agent.Id < _party.Count ? _party[agent.Id] : null;
    public bool Over => Story.Outcome != ScenarioOutcome.None;

    /// <summary>A thing by the name the level gave it.</summary>
    public Entity Find(string name) => Story.FindEntity(name) ?? throw new KeyNotFoundException($"There is no '{name}' in the tomb");

    /// <summary>The name of the room somebody is in, "" outside.</summary>
    public string RoomAt(Int3 cell) => World.Zones.FirstAt(cell, "room")?.Data.Text(TombKeys.Label) ?? "";
    public bool IsInside(Explorer who) => World.Zones.Contains("tomb", who.Agent.Cell);
    public bool AtCamp(Explorer who) => World.Zones.Contains("camp", who.Agent.Cell);

    /// <summary>What a thing is called on the screen.</summary>
    public static string Label(Entity e)
    {
        string label = e.Get(TombKeys.Label).AsText;
        return label.Length > 0 ? label : e.Def.Name.Replace('_', ' ');
    }

    public static bool IsLoot(Entity e) => e.Get(TombKeys.Worth).AsNumber > 0;
    public IEnumerable<Entity> Carried(Explorer who) => World.Entities.HeldBy(who.Agent);

    private void SetUpParty()
    {
        var start = World.Routes["party"].Points;
        foreach (var profile in ExplorerProfile.All)
        {
            var who = new Explorer(this, _party.Count, profile);
            _party.Add(who);
            var agent = Sim.Spawn(profile.Name, start[who.Index].Cell);
            agent.CarryCapacity = profile.Carries;
            agent.CarrySlots = 10;
            agent.Speed = SpeedOf(who);
        }
    }

    /// <summary>How fast somebody is now: what they carry slows them down, evenly, up to the most they can carry.</summary>
    public float SpeedOf(Explorer who) =>
        who.Profile.Speed * (who.Running ? RunFactor : 1) * (1 - SlowedByLoad * (float)Math.Min(1, who.Load / who.Profile.Carries));

    public void SetRunning(Explorer who, bool on) => who.Running = on;

    // ---- one step ----

    /// <summary>One tick, 1/60 s. Nothing moves any more once the day is over.</summary>
    public void Step()
    {
        if (Over) return;
        Sim.Step();
        foreach (var who in _party)
        {
            if (who.Down) continue;
            var agent = who.Agent;
            float speed = SpeedOf(who);
            if (agent.Speed != speed) agent.Speed = speed;
            if (who.Then is { } then && !agent.Moving)
            {
                who.Then = null;
                then();
            }
            if (Sim.Tick % 6 == who.Index) LookOut(who);
            Breathe(who);
            Rest(who);
        }
        if (!Over && _party.All(w => w.Down)) Story.Resolve(ScenarioOutcome.Lost, "Nobody is left to tell of it.");
    }

    /// <summary>Whoever walks sees in time what is wrong with a floor; whoever runs hardly does. What one sees both know.</summary>
    private void LookOut(Explorer who)
    {
        foreach (var trap in Sim.Traps.Unnoticed(who.Agent, who.Running ? who.Profile.NoticesRunning : who.Profile.Notices))
        {
            Sim.Traps.RevealTo(trap, who.Agent.Team);
            Say($"{who.Name}: \"{(trap.Name == "darts1" ? "Loose slabs, and a hole in the wall beside them. The third stone is sound." : "Loose slabs again. Keep to the sound one.")}\"");
        }
    }

    /// <summary>Under the sand there is no air.</summary>
    private void Breathe(Explorer who)
    {
        var c = who.Agent.Cell;
        // The feet stand on the sand as long as there is room above it: what counts is how much of the head is in it.
        int over = World.GetFill(c).Amt >= 250 ? World.GetFill(c + new Int3(0, 1, 0)).Amt : 0;
        if (over < OverTheHead)
        {
            who.ChokesSince = 0;
            return;
        }
        if (who.ChokesSince == 0) who.ChokesSince = Sim.Tick;
        else if (Sim.Tick - who.ChokesSince >= ChokeTicks)
        {
            who.ChokesSince = Sim.Tick;
            Hurt(who, 1, "gets no air under the sand");
        }
    }

    private void Rest(Explorer who)
    {
        if (who.Hearts == Explorer.MaxHearts || !AtCamp(who)) who.RestsSince = 0;
        else if (who.RestsSince == 0) who.RestsSince = Sim.Tick;
        else if (Sim.Tick - who.RestsSince >= HealTicks)
        {
            who.RestsSince = Sim.Tick;
            who.Hearts++;
            Say($"{who.Name} has had some tea and feels better.");
        }
    }

    // ---- what hurts ----

    private void SetUpDangers()
    {
        Sim.Traps.BodyWeight = agent => Of(agent)?.Weight ?? 75;
        Sim.Traps.Disarming = (agent, _) => Of(agent)?.Profile.Fingers == true ? DisarmResult.Disarmed : DisarmResult.SetOff;
        Sim.Hazards.Define("person", new HazardLimits());
        Sim.Hazards.Everyone = "person";
        Sim.Hazards.Exposed += e =>
        {
            if (e.Kind != HazardKind.Impact || Of(e.Agent) is not { Down: false } who) return;
            if (e.ThingType == TombDefs.Boulder) Hurt(who, 2, "is run over by the boulder");
            else if (e.ThingType == TombDefs.Dart) Hurt(who, 1, "is hit by a dart");
            else if (e.Cause == "spikes") Hurt(who, 1, $"is too heavy for the plate ({who.Weight:0} kg) and gets the spikes");
            else if (e.Cause?.StartsWith("thorns") == true) Hurt(who, 1, "walks into the thorns");
            else Hurt(who, 1, "is hit");
        };
        Sim.Traps.Happened += news =>
        {
            if (news.Kind == TrapNewsKind.Found && news.Agent is { } finder) Sim.Traps.RevealTo(news.Trap, finder.Team);
            if (news.Kind == TrapNewsKind.SetOff && news.Trap.Def.Hidden) Sim.Traps.RevealTo(news.Trap, Factions.Player); // both hear it
            if (news.Kind == TrapNewsKind.Disarmed) Say($"{news.Agent?.Name} has wedged the slab. It carries anybody now.");
        };
    }

    private void Hurt(Explorer who, int hearts, string how)
    {
        if (who.Down || Sim.Tick < who.SafeUntil) return;
        who.SafeUntil = Sim.Tick + GraceTicks;
        who.Hearts = Math.Max(0, who.Hearts - hearts);
        _wounds += hearts;
        Say($"{who.Name} {how}{(who.Hearts > 0 ? "!" : " and does not get up again.")}");
        if (who.Hearts == 0) Lose(who);
    }

    /// <summary>Out for good. What was carried lies where it happened, and the other can fetch it.</summary>
    private void Lose(Explorer who)
    {
        (who.Then, who.Running, who.ChokesSince) = (null, false, 0);
        Sim.PutDownEverything(who.Agent);
        Sim.TakeOut(who.Agent);
    }
}
