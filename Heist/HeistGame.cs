using Sim;
using Sim.Ai;

namespace Heist;

/// <summary>A member of the party as data: the numbers that make one different from another.</summary>
public sealed record CharacterDef(string Name)
{
    public float WalkSpeed { get; init; } = 3;
    public float SneakSpeed { get; init; } = 1.6f;
    /// <summary>How far footsteps carry, in metres, walking and sneaking.</summary>
    public double WalkLoudness { get; init; } = 4;
    public double SneakLoudness { get; init; } = 1.5;
    public int ActionPoints { get; init; } = 12;
    public int CarrySlots { get; init; } = 6;
    public double CarryCapacity { get; init; } = 14;
    public int Initiative { get; init; } = 1;
    public bool PicksLocks { get; init; }
    public int Coins { get; init; }
}

/// <summary>One member of the party in a running game.</summary>
public sealed class Character
{
    private readonly HeistGame _game;

    internal Character(HeistGame game, int index, CharacterDef def)
    {
        _game = game;
        Index = index;
        Def = def;
    }

    /// <summary>Position in the party, which is also the agent's id.</summary>
    public int Index { get; }
    public CharacterDef Def { get; }
    public string Name => Def.Name;
    /// <summary>Looked up each time: loading a save may replace the agent objects.</summary>
    public Agent Agent => _game.Sim.Agents[Index];

    /// <summary>Caught by a guard and out of the game.</summary>
    public bool Captured { get; internal set; }
    public bool Sneaking { get; internal set; }
    /// <summary>Where the coin being thrown is going to land.</summary>
    public Int3? CoinTarget { get; internal set; }

    public bool AtExit => !Captured && HeistLevel.IsExit(Agent.Cell);
}

public enum HeistEventKind
{
    Suspicion,
    Detection,
    NoiseHeard,
    Caught,
    TurnsBegan,
    TurnsEnded,
    Lockdown,
    Finished,
}

/// <summary>Something that happened, for a log or a UI. Kept since the game object was made; not part of a save.</summary>
public readonly record struct HeistEvent(long Tick, HeistEventKind Kind, string Who, string What);

/// <param name="ArtefactSecured">The artefact left the grounds with somebody.</param>
/// <param name="Seconds">Game time the heist took; time spent thinking in turn-based mode does not count.</param>
/// <param name="Detections">How often a guard recognised a party member by sight.</param>
/// <param name="Suspicions">How often a calm guard became suspicious.</param>
public readonly record struct HeistSummary(
    bool ArtefactSecured, int Escaped, int Caught, double Seconds, int Detections, int Suspicions, int PeakAlert, bool Lockdown, int Score);

public sealed class HeistOptions
{
    /// <summary>False leaves the museum unguarded, for tests that place their own guards.</summary>
    public bool Guards { get; init; } = true;
    public ulong Seed { get; init; } = 7;
    /// <summary>The heist is over at dawn, this many seconds in.</summary>
    public double TimeLimit { get; init; } = 600;
}

/// <summary>
/// Rules of the heist, independent of any engine. A party of three breaks into a museum at
/// night, takes the artefact out of its case and leaves by the van. Time runs continuously
/// while nobody is seen; as soon as a guard who has recognised a party member has one in
/// view the game goes turn-based, and back to real time once the party has stayed out of
/// sight for <see cref="QuietRounds"/> rounds. Whoever a guard reaches is caught and out of the game.
/// </summary>
public sealed class HeistGame
{
    public const string StateKey = "heist";
    private const int StateVersion = 1;

    public static readonly CharacterDef[] Roster =
    {
        new("Sneak") { WalkSpeed = 3.4f, SneakSpeed = 1.8f, WalkLoudness = 3, SneakLoudness = 1, ActionPoints = 14, CarrySlots = 4, CarryCapacity = 8, Initiative = 3, PicksLocks = true, Coins = 2 },
        new("Lookout") { WalkSpeed = 3.0f, SneakSpeed = 1.6f, WalkLoudness = 4, SneakLoudness = 1.5, ActionPoints = 12, CarrySlots = 6, CarryCapacity = 14, Initiative = 2, Coins = 2 },
        new("Porter") { WalkSpeed = 2.6f, SneakSpeed = 1.4f, WalkLoudness = 6, SneakLoudness = 3, ActionPoints = 10, CarrySlots = 8, CarryCapacity = 30, Initiative = 1 },
    };

    /// <summary>Guards stroll on their rounds, hurry to look at something and run after somebody.</summary>
    public const float PatrolSpeed = 1.6f, InvestigateSpeed = 2.2f, ChaseSpeed = 3.2f;
    /// <summary>How far the noises of the party's tools carry, in metres.</summary>
    public const double PickLoudness = 14, ScrapeLoudness = 11, CoinLoudness = 9;
    /// <summary>Ticks between two scraping noises while a lock is being picked.</summary>
    public const int ScrapeEvery = 30;
    /// <summary>How far a coin can be thrown, in metres.</summary>
    public const double CoinRange = 11;
    /// <summary>Rounds without any guard seeing anybody after which real time resumes.</summary>
    public const int QuietRounds = 2;

    /// <summary>What each event adds to the alert meter, which runs from 0 to 100.</summary>
    public const double SuspicionAlert = 8, DetectionAlert = 35, NoiseAlert = 4, CaughtAlert = 20;
    /// <summary>What the meter loses per second of real time while no guard knows of an intruder.</summary>
    public const double AlertDecay = 0.5;

    private static readonly SenseConfig GuardSenses = new() { ViewRange = 10, HearingThreshold = 0.5 };

    /// <summary>The three guards, as data. Routes are part of a kind, so every guard is a kind of its own.</summary>
    public static readonly (string Name, Int3 Start, NpcArchetype Kind)[] GuardPosts =
    {
        ("Rounds", new(28, 1, 10), new NpcArchetype
        {
            Name = "heist.guard.rounds", Senses = GuardSenses, ShoutLoudness = 22,
            Behaviours = new Behaviour[]
            {
                new Patrol { Waypoints = new[] { new Waypoint(new(28, 1, 10), 8, Math.PI / 2), new Waypoint(new(30, 1, 21), 8, 0) } },
                new Investigate(), new Pursue(),
            },
        }),
        ("Landing", new(20, 4, 8), new NpcArchetype
        {
            Name = "heist.guard.landing", Senses = GuardSenses, ShoutLoudness = 22,
            Behaviours = new Behaviour[]
            {
                new Patrol { Waypoints = new[] { new Waypoint(new(20, 4, 8), 5, Math.PI), new Waypoint(new(20, 4, 14), 5, Math.PI / 2) } },
                new Investigate(), new Pursue(),
            },
        }),
        ("Office", new(29, 4, 18), new NpcArchetype
        {
            Name = "heist.guard.office", Senses = GuardSenses, ShoutLoudness = 22,
            Behaviours = new Behaviour[] { new Idle { Post = new Int3(29, 4, 18), Facing = Math.PI / 2 }, new Investigate(), new Pursue() },
        }),
    };

    private readonly Character[] _party;
    private readonly List<HeistEvent> _events = new();
    private readonly Dictionary<string, int> _tags = new();
    private readonly double _timeLimit;
    private int _guardTeam, _capturedTeam;

    private double _alert;
    private int _quietRounds;
    private bool _seenThisRound, _leavePending;

    public HeistGame(HeistOptions? options = null) : this(options ?? new HeistOptions(), HeistLevel.Create(), fresh: true) { }

    private HeistGame(HeistOptions options, World world, bool fresh)
    {
        _timeLimit = options.TimeLimit;
        World = world;
        Sim = new Simulation(world);
        Sim.Lights.Ambient = HeistLevel.NightLight;
        Npcs = Sim.EnableNpcs(options.Seed);
        foreach (var post in GuardPosts) Npcs.Register(post.Kind);
        _party = Roster.Select((def, i) => new Character(this, i, def)).ToArray();

        Sim.Verbs.Register(HeistVerbs.Pick, PickLock);
        Sim.Verbs.Register(HeistVerbs.Switch, FlipSwitch);
        Sim.Verbs.Register(HeistLevel.CoinDef, HeistVerbs.Throw, LandCoin);

        Npcs.TargetSpotted += OnSpotted;
        Npcs.AlertChanged += OnAlertChanged;
        Npcs.NoiseHeard += OnNoiseHeard;
        Npcs.Caught += OnCaught;
        Npcs.BehaviourChanged += OnBehaviourChanged;
        Sim.TurnStarted += OnTurnStarted;
        Sim.RoundStarted += OnRoundStarted;
        Sim.ModeChanged += mode => Log(mode == TimeMode.TurnBased ? HeistEventKind.TurnsBegan : HeistEventKind.TurnsEnded, "", "");
        world.AttachState(StateKey, SaveState, LoadState);

        if (fresh) Populate(options);
    }

    public World World { get; }
    public Simulation Sim { get; }
    public NpcDirector Npcs { get; }
    public IReadOnlyList<Character> Party => _party;
    /// <summary>The guards' agents, in order of id.</summary>
    public IEnumerable<Agent> Guards => Sim.Agents.Where(a => a.Team == _guardTeam);

    public bool Over { get; private set; }
    public HeistSummary? Summary { get; private set; }
    /// <summary>Ticks of game time so far: all of them in real time, those during which somebody acted in turn-based mode.</summary>
    public long Ticks { get; private set; }
    public double Seconds => Ticks * Simulation.TickSeconds;

    /// <summary>How worked up the museum is, 0 to 100. At 100 the alarm goes off: see <see cref="Lockdown"/>.</summary>
    public int Alert => (int)Math.Round(_alert);
    public int PeakAlert { get; private set; }
    /// <summary>The alarm has gone off: every guard has been told where every intruder is.</summary>
    public bool Lockdown { get; private set; }
    public int Detections { get; private set; }
    public int Suspicions { get; private set; }
    /// <summary>How often the game went turn-based.</summary>
    public int Alarms { get; private set; }
    public IReadOnlyList<HeistEvent> Events => _events;

    /// <summary>The artefact, wherever it is.</summary>
    public Entity Artefact => Find(HeistLevel.Artefact);
    /// <summary>The party member carrying the artefact, if any.</summary>
    public Character? Carrier
    {
        get
        {
            int id = Sim.Entities.CarrierOf(Artefact);
            return id >= 0 && id < _party.Length ? _party[id] : null;
        }
    }

    // ---- setting up ----

    private void Populate(HeistOptions options)
    {
        DefineTeams();
        for (int i = 0; i < _party.Length; i++)
        {
            var def = _party[i].Def;
            var agent = Sim.Spawn(def.Name, HeistLevel.Entry[i]);
            agent.MaxActionPoints = def.ActionPoints;
            agent.CarrySlots = def.CarrySlots;
            agent.CarryCapacity = def.CarryCapacity;
            agent.Initiative = def.Initiative;
            ApplyGait(_party[i]);
            for (int c = 0; c < def.Coins; c++)
                Sim.Entities.GiveTo(agent, Sim.Entities.Create(HeistLevel.CoinDef));
        }
        if (!options.Guards) return;
        foreach (var post in GuardPosts) AddGuard(post.Name, post.Start, post.Kind);
    }

    private void DefineTeams()
    {
        _guardTeam = Sim.Factions.Define("guards");
        _capturedTeam = Sim.Factions.Define("captured");
        Sim.Factions.Set(_guardTeam, Factions.Player, Relation.Hostile);
    }

    /// <summary>Puts a guard of a kind into the museum.</summary>
    public Agent AddGuard(string name, Int3 cell, NpcArchetype kind)
    {
        var guard = Sim.Spawn(name, cell);
        guard.Team = _guardTeam;
        guard.Speed = PatrolSpeed;
        Npcs.Add(guard, kind);
        return guard;
    }

    /// <summary>The level's entity with a tag (see <see cref="HeistLevel"/>). Throws if there is none.</summary>
    public Entity Find(string tag)
    {
        if (_tags.TryGetValue(tag, out int id) && Sim.Entities.Get(id) is { } known && known.Get(HeistLevel.Tag).AsText == tag) return known;
        foreach (var e in Sim.Entities.All)
        {
            string t = e.Get(HeistLevel.Tag).AsText;
            if (t.Length > 0) _tags[t] = e.Id;
        }
        return _tags.TryGetValue(tag, out id) && Sim.Entities.Get(id) is { } found
            ? found : throw new KeyNotFoundException($"The level has nothing tagged '{tag}'");
    }

    /// <summary>Are the lamps of a circuit lit?</summary>
    public bool CircuitOn(string circuit)
    {
        foreach (var e in Sim.Entities.All)
            if (e.Def.Name == HeistLevel.LampDef && e.Get(HeistLevel.Circuit).AsText == circuit) return e.IsOn;
        return false;
    }

    public Character? CharacterOf(Agent agent) => agent.Id < _party.Length && agent.Team != _guardTeam ? _party[agent.Id] : null;

    // ---- what the player can do, besides the simulation's own orders ----

    /// <summary>Walking on tiptoe: slower and quieter.</summary>
    public void SetSneaking(Character who, bool sneaking)
    {
        who.Sneaking = sneaking;
        ApplyGait(who);
    }

    private static void ApplyGait(Character who)
    {
        var agent = who.Agent;
        agent.Speed = who.Sneaking ? who.Def.SneakSpeed : who.Def.WalkSpeed;
        agent.FootstepLoudness = who.Sneaking ? who.Def.SneakLoudness : who.Def.WalkLoudness;
    }

    /// <summary>Can the character throw a coin to the cell from where it stands: near enough, and with a clear line to it?</summary>
    public bool CanThrowTo(Character who, Int3 target)
    {
        var agent = who.Agent;
        var eye = Perception.EyePosition(agent);
        var spot = Vec3d.CentreOf(target);
        return !World.IsFullSolid(target) && eye.DistanceTo(spot) <= CoinRange && Perception.HasLineOfSight(World, eye, spot);
    }

    /// <summary>
    /// Throws one of the character's coins at a cell, where it lands with a noise that guards
    /// come to look at. Takes the time (and, in turn-based mode, the action points) of the
    /// coin's "throw" verb. False if there is no coin, no clear throw, or it is not the character's turn.
    /// </summary>
    public bool ThrowCoin(Character who, Int3 target)
    {
        if (Over || who.Captured || !CanThrowTo(who, target)) return false;
        var agent = who.Agent;
        Entity? coin = null;
        foreach (var e in Sim.Entities.HeldBy(agent))
            if (e.Def.Name == HeistLevel.CoinDef) { coin = e; break; }
        if (coin == null) return false;
        var before = who.CoinTarget;
        who.CoinTarget = target;
        if (Sim.OrderInteract(agent, coin, HeistVerbs.Throw)) return true;
        who.CoinTarget = before;
        return false;
    }

    // ---- verbs ----

    private bool PickLock(Simulation sim, Agent agent, Entity target, Entity? with)
    {
        if (CharacterOf(agent) is not { Def.PicksLocks: true } || !target.IsLocked) return false;
        target.Set(StateKeys.Locked, false);
        sim.EmitNoise(new Vec3d(agent.X, agent.Y + 1, agent.Z), PickLoudness, agent);
        return true;
    }

    private bool FlipSwitch(Simulation sim, Agent agent, Entity target, Entity? with)
    {
        string circuit = target.Get(HeistLevel.Circuit).AsText;
        bool on = !target.IsOn;
        target.Set(StateKeys.On, on);
        foreach (var e in sim.Entities.All)
            if (e.Def.Name == HeistLevel.LampDef && e.Get(HeistLevel.Circuit).AsText == circuit) e.Set(StateKeys.On, on);
        return true;
    }

    private bool LandCoin(Simulation sim, Agent agent, Entity coin, Entity? with)
    {
        if (CharacterOf(agent) is not { CoinTarget: { } target } who) return false;
        who.CoinTarget = null;
        if (!sim.Entities.PlaceInCells(coin, target)) return false;
        sim.EmitNoise(Vec3d.CentreOf(target), CoinLoudness, agent);
        return true;
    }

    // ---- what the guards make happen ----

    private void OnSpotted(Agent guard, Agent target)
    {
        if (CharacterOf(target) is not { Captured: false } who) return;
        Detections++;
        Raise(DetectionAlert);
        Log(HeistEventKind.Detection, guard.Name, who.Name);
        // At once, before the guard thinks again: whoever was recognised gets a turn to run
        // before a guard standing next to them can lay hands on them.
        RaiseAlarm();
    }

    /// <summary>Somebody is in a guard's sight: the game goes turn-based.</summary>
    private void RaiseAlarm()
    {
        _seenThisRound = true;
        if (Sim.Mode != TimeMode.RealTime) return;
        Alarms++;
        _quietRounds = 0;
        Sim.EnterTurnMode();
    }

    private void OnAlertChanged(Agent guard, AlertLevel old, AlertLevel now)
    {
        if (old != AlertLevel.Calm || now != AlertLevel.Suspicious) return;
        Suspicions++;
        Raise(SuspicionAlert);
        Log(HeistEventKind.Suspicion, guard.Name, "");
    }

    private void OnNoiseHeard(Agent guard, Noise noise, double loudness)
    {
        if (noise.Kind != NoiseKind.Other || noise.Source is not { } source || CharacterOf(source) == null) return;
        Raise(NoiseAlert);
        Log(HeistEventKind.NoiseHeard, guard.Name, source.Name);
    }

    private void OnCaught(Agent guard, Agent target)
    {
        if (CharacterOf(target) is not { Captured: false } who) return;
        Capture(who);
        Raise(CaughtAlert);
        Log(HeistEventKind.Caught, guard.Name, who.Name);
    }

    private void OnBehaviourChanged(Agent guard, Behaviour? old, Behaviour? now) =>
        guard.Speed = now switch { Pursue => ChaseSpeed, Investigate => InvestigateSpeed, _ => PatrolSpeed };

    /// <summary>
    /// Takes a character out of the game. The foundation cannot remove an agent, so it is
    /// made harmless instead: what it carried stays on the floor where it stood, it joins a
    /// team nobody cares about, the guards forget it, and it is put into a pen outside the
    /// building where it can do nothing; its turns are passed for it.
    /// </summary>
    private void Capture(Character who)
    {
        var agent = who.Agent;
        who.Captured = true;
        who.CoinTarget = null;
        foreach (var item in Sim.Entities.HeldBy(agent).ToArray())
            Sim.Entities.PlaceInCells(item, agent.Cell);
        bool itsTurn = Sim.ActiveAgent == agent;
        Sim.Teleport(agent, HeistLevel.Pens[who.Index]);
        agent.Team = _capturedTeam;
        agent.CanWork = false;
        agent.FootstepLoudness = 0;
        foreach (var brain in Npcs.Brains) brain.Forget(agent);
        if (itsTurn) Sim.EndTurn();
    }

    private void OnTurnStarted(Agent agent)
    {
        if (CharacterOf(agent) is { Captured: true }) Sim.EndTurn();
    }

    private void OnRoundStarted(int round)
    {
        if (round > 1)
        {
            _quietRounds = _seenThisRound ? 0 : _quietRounds + 1;
            if (_quietRounds >= QuietRounds) _leavePending = true;
        }
        _seenThisRound = false;
    }

    private void Raise(double amount)
    {
        _alert = Math.Min(100, _alert + amount);
        PeakAlert = Math.Max(PeakAlert, Alert);
    }

    /// <summary>Does a guard who has recognised a party member have one in view right now?</summary>
    public bool PartyInSight()
    {
        foreach (var brain in Npcs.Brains)
        foreach (var p in brain.Percepts)
            if (p.Detected && p.Visible && CharacterOf(p.Target) is { Captured: false }) return true;
        return false;
    }

    // ---- the tick ----

    /// <summary>Advances the game by one simulation tick.</summary>
    public void Step()
    {
        if (Over) return;
        if (_leavePending)
        {
            _leavePending = false;
            Sim.LeaveTurnMode();
        }

        // Picking a lock is heard while it goes on, not only when the lock gives.
        if (Sim.Tick % ScrapeEvery == 0)
            foreach (var who in _party)
            {
                var agent = who.Agent;
                if (!who.Captured && agent.Working && agent.InteractVerb == HeistVerbs.Pick)
                    Sim.EmitNoise(new Vec3d(agent.X, agent.Y + 1, agent.Z), ScrapeLoudness, agent);
            }

        bool realTime = Sim.Mode == TimeMode.RealTime;
        if (realTime || Sim.ActionInProgress) Ticks++;
        Sim.Step();

        // Also when a guard who was only told of an intruder (a shout, the alarm) gets to see one:
        // the foundation raises no event for that.
        if (PartyInSight()) RaiseAlarm();
        else if (realTime && !Npcs.Brains.Any(b => b.Alert == AlertLevel.Alert))
            _alert = Math.Max(0, _alert - AlertDecay * Simulation.TickSeconds);

        if (_alert >= 100 && !Lockdown)
        {
            Lockdown = true;
            Log(HeistEventKind.Lockdown, "", "");
            foreach (var brain in Npcs.Brains)
            foreach (var who in _party)
                if (!who.Captured) brain.Reveal(who.Agent, who.Agent.Cell);
        }

        if (_party.All(c => c.Captured) || _party.All(c => c.Captured || c.AtExit) || Seconds >= _timeLimit) Finish();
    }

    private void Finish()
    {
        Sim.LeaveTurnMode();
        _leavePending = false;
        Over = true;
        int caught = _party.Count(c => c.Captured), escaped = _party.Count(c => c.AtExit);
        bool secured = Carrier is { AtExit: true };
        int score = (secured ? 1000 : 0) + 150 * escaped - 250 * caught - 50 * Detections - 10 * Suspicions - (int)(Seconds / 2);
        Summary = new HeistSummary(secured, escaped, caught, Seconds, Detections, Suspicions, PeakAlert, Lockdown, score);
        Log(HeistEventKind.Finished, "", secured ? "secured" : "lost");
    }

    private void Log(HeistEventKind kind, string who, string what) => _events.Add(new HeistEvent(Sim.Tick, kind, who, what));

    // ---- saving ----

    /// <summary>Writes the heist as it stands: the world file, with the game's own state as one block of it.</summary>
    public void Save(Stream output) => WorldSerializer.Save(World, output);

    /// <summary>
    /// A game continued from a save. Everything that is not in the file — tables, guard
    /// kinds, verbs, the night — is set up as for a new game, with the same options.
    /// </summary>
    public static HeistGame Load(Stream input, HeistOptions? options = null)
    {
        var game = new HeistGame(options ?? new HeistOptions(), HeistLevel.CreateEmpty(), fresh: false);
        WorldSerializer.LoadInto(game.World, input);
        // The NPC service puts its brains back together only at first use, and throws away
        // any noise made before that. Looking at the brains now makes it do so before the
        // game's first tick, which may begin with the scrape of a lock being picked.
        _ = game.Npcs.Brains;
        return game;
    }

    private void SaveState(BinaryWriter w)
    {
        w.Write(StateVersion);
        w.Write(_guardTeam);
        w.Write(_capturedTeam);
        w.Write(Over);
        w.Write(Ticks);
        w.Write(_alert);
        w.Write(PeakAlert);
        w.Write(Lockdown);
        w.Write(Detections);
        w.Write(Suspicions);
        w.Write(Alarms);
        w.Write(_quietRounds);
        w.Write(_seenThisRound);
        w.Write(_leavePending);
        foreach (var c in _party)
        {
            w.Write(c.Captured);
            w.Write(c.Sneaking);
            w.Write(c.CoinTarget != null);
            if (c.CoinTarget is { } t)
            {
                w.Write(t.X); w.Write(t.Y); w.Write(t.Z);
            }
        }
        w.Write(Summary != null);
        if (Summary is { } s)
        {
            w.Write(s.ArtefactSecured); w.Write(s.Escaped); w.Write(s.Caught); w.Write(s.Seconds);
            w.Write(s.Detections); w.Write(s.Suspicions); w.Write(s.PeakAlert); w.Write(s.Lockdown); w.Write(s.Score);
        }
    }

    // Runs before the agents of the save are in place (blocks come in order of key), so it
    // only fills in the game's own fields and touches no agent.
    private void LoadState(BinaryReader r)
    {
        if (r.ReadInt32() != StateVersion) throw new InvalidDataException("Heist save has an unknown version");
        _guardTeam = r.ReadInt32();
        _capturedTeam = r.ReadInt32();
        Over = r.ReadBoolean();
        Ticks = r.ReadInt64();
        _alert = r.ReadDouble();
        PeakAlert = r.ReadInt32();
        Lockdown = r.ReadBoolean();
        Detections = r.ReadInt32();
        Suspicions = r.ReadInt32();
        Alarms = r.ReadInt32();
        _quietRounds = r.ReadInt32();
        _seenThisRound = r.ReadBoolean();
        _leavePending = r.ReadBoolean();
        foreach (var c in _party)
        {
            c.Captured = r.ReadBoolean();
            c.Sneaking = r.ReadBoolean();
            c.CoinTarget = r.ReadBoolean() ? new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()) : null;
        }
        Summary = r.ReadBoolean()
            ? new HeistSummary(r.ReadBoolean(), r.ReadInt32(), r.ReadInt32(), r.ReadDouble(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadInt32())
            : null;
        _tags.Clear();
        _events.Clear();
    }
}
