using Sim;
using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;

namespace NoticeToQuit;

/// <summary>How to set up a night; the defaults are the game as it is played.</summary>
public sealed record HauntOptions
{
    public ulong Seed { get; init; } = 3;
}

/// <summary>
/// "Notice to Quit": three people clear the house of old Mrs Tonks in one night, and find that she had a lodger.
/// The rules of the game, without anything that draws or listens to a mouse.
///
/// What is where stands in <c>Levels/haunt-first-night.level</c>, what follows from what in <c>haunt-first-night.json</c>
/// (both embedded in this library), the people, their nerves and the lodger among it. This class sets the engine up with them.
/// What the verbs do is in HauntGame.Verbs.cs, the words the rules use in HauntGame.Story.cs, what can be read in Papers.cs.
/// </summary>
public sealed partial class HauntGame
{
    public const string Visitor = "visitors", LodgerTag = "lodger";
    public const string Shaken = "shaken", Panicked = "panicked";

    private const string LevelName = "haunt-first-night";

    public HauntGame(HauntOptions? options = null)
    {
        options ??= new();
        var level = LevelReader.Read(Resource(LevelName + ".level"), new LevelReadOptions
        {
            SourceName = LevelName + ".level",
            NewWorld = materials => new World(materials, HauntDefs.Create()),
        });
        Sim = new Simulation(level.World);
        Sim.Lights.Ambient = (byte)level.Settings.Int("light");
        // A lamp that goes out as if somebody turned it down, and is out.
        Sim.LightPlays.Register(new LightPlay(Guttering, new LightPhase(150, 256, 90) { Beat = 7, Low = 40, Steady = 170 }, new LightPhase(40, 60, 0), new LightPhase(1, 0, 0)));
        LevelEntities.Spawn(level);
        Sim.Rooms.Define(level);
        RefreshShown();
        World.Entities.Moved += _ => RefreshShown();
        RegisterVerbs();
        SetTerms();

        Npcs = Sim.EnableNpcs(options.Seed);
        Rules = new RulesKit(Sim, options.Seed);
        Nerves = new Nerves(Sim, Rules);
        var rounds = level.Routes["lodger_round"];
        var waits = rounds.Data.List("wait");
        var habits = rounds.Points.Select((p, i) => new Waypoint(p.Cell, double.Parse(waits[i], System.Globalization.CultureInfo.InvariantCulture), p.FacingRadians)).ToArray();
        Sim.Kinds.RegisterBehaviour("habits", () => new Patrol { Waypoints = habits });
        SetUpStory();
        Sim.Kinds.Spawn(level);
        GiveLamps();
        Sim.AddSystem("haunt.house", StepPhase.AfterAgents, 60, Tend);
        SetUpSaving();
    }

    private static string Resource(string name)
    {
        using var stream = typeof(HauntGame).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public Simulation Sim { get; }
    public World World => Sim.World;
    public NpcDirector Npcs { get; }
    public RulesKit Rules { get; }
    public Nerves Nerves { get; }
    public Scenario Story => Sim.Scenario;

    /// <summary>The three who clear the house, in the order of the level.</summary>
    public IReadOnlyList<Agent> Visitors
    {
        get
        {
            // After a load they are other agents, so they are looked up and not kept.
            if (_visitors.Count == 0 || !ReferenceEquals(Sim.AgentById(_visitors[0].Id), _visitors[0]))
                _visitors = Sim.Agents.Where(a => a.Team == Factions.Player).ToList();
            return _visitors;
        }
    }
    private List<Agent> _visitors = new();

    public Agent? Lodger => Sim.Agents.FirstOrDefault(a => a.Team != Factions.Player);
    public bool IsVisitor(Agent? agent) => agent != null && agent.Team == Factions.Player;

    public bool Over => Story.Outcome != ScenarioOutcome.None;
    /// <summary>Seconds played; while somebody thinks about a turn none pass.</summary>
    public double Seconds => Sim.Time * Simulation.TickSeconds;

    /// <summary>One tick, 1/60 s. Nothing moves any more once the night is over.</summary>
    public void Step()
    {
        if (!Over) Sim.Step();
    }

    /// <summary>A thing by the name the level gave it, or null: what stands in a shape of a room that is not there is not found.</summary>
    public Entity? Find(string name) => Story.FindEntity(name);

    public static string Label(Entity e)
    {
        string label = e.Get(HauntKeys.Label).AsText;
        return label.Length > 0 ? label : e.Def.Name.Replace('_', ' ');
    }

    /// <summary>The name of the room somebody is in, "" outside.</summary>
    /// <remarks>Where his room is when it is there, there is the garden when it is not.</remarks>
    public string RoomAt(Int3 cell) => World.Zones.All.FirstOrDefault(z => z.Contains(cell) && (z.Name != "lodging" || Sim.Rooms.Current("passage") == "let") && z.Data.Text(HauntKeys.Label) is { Length: > 0 })?.Data.Text(HauntKeys.Label) ?? "";

    // ---- hands ----

    /// <summary>What somebody has in the one hand they work with: a lamp, the mirror, a crate, or null.</summary>
    public Entity? InHand(Agent agent) => World.Entities.HeldBy(agent).FirstOrDefault(HauntDefs.NeedsHand);
    public bool Has(Agent agent, string type) => World.Entities.HeldBy(agent).Any(e => e.Def.Name == type);

    private void GiveLamps()
    {
        // Two lamps for three people: somebody has a hand free.
        foreach (var who in Visitors.Take(2))
        {
            var lamp = World.Entities.Create(HauntDefs.OilLamp);
            lamp.Set(HauntKeys.Label, "oil lamp");
            World.Entities.GiveTo(who, lamp);
        }
    }

    // ---- nerves ----

    public double Fear(Agent agent) => Nerves.FearOf(agent) / (double)Fixed.One;
    public bool IsShaken(Agent agent) => Nerves.IsIn(agent, Shaken);
    /// <summary>
    /// Why somebody grows more afraid where they are, or what calms them there, in a few words for the player; "" if nothing does either.
    /// Both can be so: then it is what counts for more.
    /// </summary>
    public (string Words, bool Worse) Mood(Agent who)
    {
        var all = Nerves.WorkingOn(who);
        bool worse = all.Sum(s => s.PerSecond) > 0;
        return (string.Join(", ", all.Where(s => worse ? s.PerSecond > 0 : s.PerSecond < 0).OrderByDescending(s => Math.Abs(s.PerSecond)).Take(2).Select(s => s.Cause switch
        {
            NerveCause.Dark => "in the dark",
            NerveCause.Alone => "alone",
            NerveCause.Sees => "sees him",
            NerveCause.Panic => "beside somebody in panic",
            NerveCause.Near => "by the fire",
            NerveCause.Company => "in company",
            _ => "",
        }).Where(w => w.Length > 0)), worse);
    }

    /// <summary>Takes no orders and runs to the fire.</summary>
    public bool IsPanicked(Agent agent) => Nerves.IsIn(agent, Panicked);

    // ---- what goes on by itself ----

    private const string Guttering = "guttering";
    /// <summary>How near he has to be for a lamp in somebody's hand to tremble.</summary>
    public const double Felt = 4.5;

    private void Tend(StepInfo step)
    {
        if (step.Tick % 15 != 0 || Over) return;
        foreach (var who in Visitors)
        {
            if (step.TimeAdvances && InHand(who) is { } lamp && lamp.Def.Name == HauntDefs.OilLamp) Tremble(who, lamp);
            if (IsPanicked(who)) RunToTheFire(who);
        }
        // A lamp that has gone out is out: the play only says how it looks on the way.
        foreach (var lamp in _wallLamps ??= World.Entities.All.Where(e => e.Def.Name == "lamp").ToArray())
            if (lamp.IsOn && lamp.Get(StateKeys.Play).AsText == Guttering && Sim.LightPlays.ShareOf(lamp) == 0)
            {
                lamp.Set(StateKeys.On, false);
                if (Sim.Sight.WhoSees(Three, lamp) is { } witness) Story.Raise("lamp_out", witness);
            }
    }

    private Entity[]? _wallLamps;

    private void Tremble(Agent who, Entity lamp)
    {
        string play = Lodger is { } he && Math.Abs(he.Y - who.Y) < 2 && Math.Max(Math.Abs(he.X - who.X), Math.Abs(he.Z - who.Z)) <= Felt ? "failing" : "";
        if (lamp.Get(StateKeys.Play).AsText == play) return;
        lamp.Set(StateKeys.Play, play);
        if (play != "") Story.Raise("trembles", who);
    }

    private void RunToTheFire(Agent who)
    {
        if (Sim.Mode == TimeMode.TurnBased && Sim.ActiveAgent != who || Sim.ActionInProgress && Sim.Mode == TimeMode.TurnBased) return;
        if (who.Moving) return;
        if (who.InteractTarget != null) Sim.Stop(who);
        if (!AtTheFire(who.Cell) && FiresideFor(who) is { } spot && Sim.OrderMove(who, spot)) return;
        if (Sim.Mode == TimeMode.TurnBased) Sim.EndTurn();
    }

    private bool AtTheFire(Int3 cell) => World.Zones.Contains("fireside", cell);

    private Int3? FiresideFor(Agent who)
    {
        Int3? best = null;
        double least = double.MaxValue;
        var fire = Find(HauntDefs.Hearth)!.Cell;
        foreach (var box in World.Zones["fireside"].Boxes)
        foreach (var cell in box.Cells())
        {
            if (!Nav.IsStandable(World, cell) || Sim.OccupantOf(cell) is { } other && other != who || World.Entities.BlocksCellMovement(cell)) continue;
            double far = Math.Abs(cell.X - fire.X) + Math.Abs(cell.Z - fire.Z);
            if (far < least) (best, least) = (cell, far);
        }
        return best;
    }

    // ---- tables show what is on them ----

    private void RefreshShown()
    {
        foreach (var e in World.Entities.All)
        {
            if (e.Def.Name is not (HauntDefs.Desk or HauntDefs.SideTable)) continue;
            var inside = World.Entities.ContentsOf(e);
            string shows = inside.Count > 0 ? inside[0].Def.Name : "";
            if (e.Get(HauntKeys.Shows).AsText != shows || !e.State.ContainsKey(HauntKeys.Shows)) e.Set(HauntKeys.Shows, shows);
        }
    }

    // ---- saving ----

    private static readonly string[] Needed = [HauntDefs.KitchenTable, HauntDefs.Dresser, HauntDefs.Pile, HauntDefs.CoatStand, HauntDefs.Piano, HauntDefs.Hearth, HauntDefs.RentBook];

    /// <summary>The engine saves all of it: the game keeps nothing of its own.</summary>
    private void SetUpSaving()
    {
        World.Loaded += () => (_visitors, _wallLamps) = (new(), null);
        Sim.Rooms.Exchanged += (_, _) => _wallLamps = null;
    }

    public void Save(Stream stream) => WorldSerializer.Save(World, stream);

    /// <summary>
    /// Goes on from a save. If it is no good this throws an <see cref="InvalidDataException"/> or another
    /// <see cref="IOException"/>, whatever is wrong with it, and the game goes on as it was.
    /// </summary>
    public void Load(Stream stream)
    {
        using var before = new MemoryStream();
        Save(before);
        try
        {
            WorldSerializer.LoadInto(World, stream);
        }
        catch (AggregateException e)
        {
            throw GoneBack(e);
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e);
        }
        string? missing = Visitors.Count == 3 ? Needed.FirstOrDefault(name => Find(name) == null) : "third visitor";
        if (missing != null) throw GoneBack(new KeyNotFoundException($"There is no '{missing}' in it"));

        InvalidDataException GoneBack(Exception why)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            return new InvalidDataException("The save could not be gone on from", why);
        }
    }
}
