using Sim;
using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;

namespace Heist;

/// <summary>How to set up a game; the defaults are the game as it is played.</summary>
public sealed record HeistOptions
{
    /// <summary>What makes one evening different from the next: where on their rounds the guards begin, and every chance after that.</summary>
    public ulong Seed { get; init; } = 7;
    /// <summary>Tests of single things are easier without anybody walking about.</summary>
    public bool Guards { get; init; } = true;
}

/// <summary>
/// A museum heist at night: a crew of three, guards on their rounds, a crown to carry off.
/// The rules of the game, without anything that draws or listens to a mouse.
///
/// What is where stands in <c>Levels/heist-night.level</c>, what follows from what in
/// <c>Levels/heist-night.json</c> (both embedded in this library). This class sets the engine
/// up with them and does the parts that are neither: what the verbs do (HeistGame.Actions.cs),
/// how guards think (HeistGame.Guards.cs) and the words the rules use (HeistGame.Story.cs).
/// </summary>
public sealed partial class HeistGame
{
    /// <summary>The light level of the night, 0 to 255.</summary>
    public const byte NightLight = 16;

    private readonly HeistOptions _options;
    private readonly List<CrewMember> _crew = new();

    public HeistGame(HeistOptions? options = null)
    {
        _options = options ?? new();
        var level = LevelReader.Read(Resource("heist-night.level"), new LevelReadOptions
        {
            SourceName = "heist-night.level",
            NewWorld = materials => new World(materials, HeistDefs.Create()),
        });
        Sim = new Simulation(level.World);
        Sim.Lights.Ambient = NightLight;
        LevelEntities.Spawn(level);
        SetUpCircuits();
        RefreshShown();
        World.Entities.Moved += _ => RefreshShown();
        RegisterVerbs();

        Npcs = Sim.EnableNpcs(_options.Seed);
        Rules = new RulesKit(Sim, _options.Seed);
        GuardTeam = Sim.Factions.Define("guards");
        KeptTeam = Sim.Factions.Define("kept");
        Sim.Factions.Set(GuardTeam, Factions.Player, Relation.Hostile);
        Sim.Factions.Set(KeptTeam, Factions.Player, Relation.Neutral);
        Sim.Factions.Set(KeptTeam, GuardTeam, Relation.Neutral);
        World.Entities.UnlockRule = (agent, e) => agent.Team == GuardTeam || World.Entities.HasKeyFor(agent, e);

        SetUpCrew();
        SetUpGuards();
        SetUpStory();
        SetUpSaving();
    }

    private static string Resource(string name)
    {
        using var stream = typeof(HeistGame).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public Simulation Sim { get; }
    public World World => Sim.World;
    public NpcDirector Npcs { get; }
    public RulesKit Rules { get; }
    /// <summary>The seed of this evening; that of the save after loading one.</summary>
    public ulong Seed => Rules.Seed;
    public Scenario Story => Sim.Scenario;
    public int GuardTeam { get; }
    /// <summary>The team of those who were caught: nobody's enemy.</summary>
    public int KeptTeam { get; }

    /// <summary>The three of the crew, caught or not.</summary>
    public IReadOnlyList<CrewMember> Crew => _crew;
    public IEnumerable<CrewMember> Free => _crew.Where(c => !c.Caught);
    public IEnumerable<Agent> Guards => Sim.Agents.Where(a => a.Team == GuardTeam);

    public CrewMember? MemberOf(Agent? agent) => agent != null && agent.Id < _crew.Count ? _crew[agent.Id] : null;

    public bool Over => Story.Outcome != ScenarioOutcome.None;

    /// <summary>One tick, 1/60 s. Nothing moves any more once the game is over.</summary>
    public void Step()
    {
        if (!Over) Sim.Step();
    }

    /// <summary>A thing by the name the level gave it.</summary>
    public Entity Find(string name) => Story.FindEntity(name) ?? throw new KeyNotFoundException($"There is no '{name}' in the museum");

    /// <summary>The name of the room somebody is in, "" outside.</summary>
    public string RoomAt(Int3 cell) => World.Zones.FirstAt(cell, "room")?.Data.Text(HeistKeys.Label) ?? "";

    // ---- the crew ----

    private void SetUpCrew()
    {
        var start = World.Routes["crew"].Points;
        foreach (var profile in CrewProfile.All)
        {
            var member = new CrewMember(this, _crew.Count, profile);
            _crew.Add(member);
            var agent = Sim.Spawn(profile.Name, start[member.Index].Cell);
            agent.MaxActionPoints = profile.ActionPoints;
            agent.CarryCapacity = profile.Carries;
            agent.CarrySlots = 10;
            agent.Initiative = 10 - member.Index; // whoever was seen moves before the guards do
            SetTread(member);
            var owner = RuleOwner.Of(agent);
            Rules.Stats.Define(owner, "locks", Fixed.Of(profile.Locks));
            Rules.Stats.Define(owner, "strength", Fixed.Of(profile.Strength));
            Rules.Stats.DefinePool(owner, "slips", Fixed.Of(profile.Slips));
            for (int i = 0; i < profile.Coins; i++) World.Entities.GiveTo(agent, World.Entities.Create(HeistDefs.Coin));
            Story.State.Tag(agent, "crew");
        }
    }

    /// <summary>Steps of somebody with something really heavy in their arms are heard this much farther.</summary>
    public const double HeavyTread = 1.5;
    private const double Heavy = 10;

    /// <summary>How fast and how loudly somebody walks and sneaks: as they are, and louder under a heavy load.</summary>
    private void SetTread(CrewMember who)
    {
        float speed = who.Profile.Speed;
        double loud = who.Profile.Loudness * (World.Entities.HeldBy(who.Agent).Any(e => e.Def.Weight >= Heavy) ? HeavyTread : 1);
        Npcs.SetGaitProfile(who.Agent, new GaitProfile(speed, loud, speed * 1.5f, loud * 1.8, speed * 0.55f, loud * 0.2));
    }

    public bool Has(CrewMember who, string skill) => Rules.Stats.Get(RuleOwner.Of(who.Agent), skill).Value > 0;

    public int SlipsLeft(CrewMember who) => (int)Fixed.Whole(Rules.Stats.Get(RuleOwner.Of(who.Agent), "slips").Current);

    public void SetSneaking(CrewMember who, bool on)
    {
        if (!who.Caught) Npcs.SetGait(who.Agent, on ? Gait.Sneak : Gait.Walk);
    }

    public IEnumerable<Entity> CoinsOf(CrewMember who) => World.Entities.HeldBy(who.Agent).Where(e => e.Def.Name == HeistDefs.Coin);

    public static bool IsLoot(Entity e) => e.Get(HeistKeys.Worth).AsNumber > 0;

    public IEnumerable<Entity> LootOf(CrewMember who) => World.Entities.HeldBy(who.Agent).Where(IsLoot);

    /// <summary>What a thing is called on the screen.</summary>
    public static string Label(Entity e)
    {
        string label = e.Get(HeistKeys.Label).AsText;
        return label.Length > 0 ? label : e.Def.Name.Replace('_', ' ');
    }

    /// <summary>
    /// Takes somebody who was caught out of the game. THE ONE WORKAROUND FOR AGENTS THAT CANNOT
    /// LEAVE THE WORLD: until the engine can remove an agent (PR #58) they are put into a gap in
    /// the garden hedge that nobody can walk into, on a team nobody minds, and
    /// <see cref="PassKeptTurn"/> passes their turns; the scene does not draw them. To be replaced
    /// by the agent leaving, here and there.
    /// </summary>
    private void TakeAway(CrewMember who)
    {
        var agent = who.Agent;
        who.Caught = true;
        who.CoinTarget = null;
        // What was carried stays on the floor, where the others can pick it up.
        foreach (var item in World.Entities.HeldBy(agent).ToArray())
        {
            if (item.Def.Name == HeistDefs.Coin) World.Entities.Remove(item);
            else World.Entities.PlaceInCells(item, agent.Cell);
        }
        bool itsTurn = Sim.ActiveAgent == agent;
        Npcs.SetGait(agent, Gait.Walk);
        Sim.Stop(agent);
        agent.Team = KeptTeam;
        agent.CanWork = false;
        foreach (var brain in Npcs.Brains) brain.Forget(agent);
        Sim.Teleport(agent, World.Routes["kept"].Points[who.Index].Cell);
        if (itsTurn) Sim.EndTurn();
    }

    /// <summary>The other half of <see cref="TakeAway"/>.</summary>
    private void PassKeptTurn(Agent agent)
    {
        if (MemberOf(agent) is { Caught: true }) Sim.EndTurn();
    }

    // ---- lamps on circuits ----

    private sealed record Circuit(string Name, Zone Room, int Switch, IReadOnlyList<int> Lamps, bool UsuallyOn);

    private readonly List<Circuit> _circuits = new();
    private int _fuseBox;

    private void SetUpCircuits()
    {
        var all = World.Entities.All.ToList();
        _fuseBox = all.Single(e => e.Def.Name == HeistDefs.FuseBox).Id;
        foreach (var zone in World.Zones.All)
        {
            if (zone.Data.Text(HeistKeys.Circuit) is not { } name) continue;
            var on = all.Where(e => e.Get(HeistKeys.Circuit).AsText == name).ToList();
            var lever = on.Single(e => e.Def.Name == "switch");
            _circuits.Add(new(name, zone, lever.Id, on.Where(e => e != lever).Select(e => e.Id).ToArray(), lever.IsOn));
        }
        World.Entities.StateChanged += (e, key) =>
        {
            if (key == StateKeys.On && (e.Id == _fuseBox || e.Def.Name == "switch")) RefreshLamps();
            // Put right: the next time is news again. (An empty case is not put right by shutting it.)
            if (e.Get(HeistKeys.Noted).AsBool && e.Def.Name != HeistDefs.Case && (key == StateKeys.On ? e.IsOn : key == StateKeys.Open && !e.IsOpen)) e.Set(HeistKeys.Noted, false);
            if (key == StateKeys.Open && e.IsOpen && e.Def.PassableWhenOpen) NoteWhoOpened(e);
        };
    }

    /// <summary>A lamp burns while its switch is on and the fuses are in.</summary>
    private void RefreshLamps()
    {
        bool power = World.Entities.Get(_fuseBox)!.IsOn;
        foreach (var c in _circuits)
        {
            bool on = power && World.Entities.Get(c.Switch)!.IsOn;
            foreach (int id in c.Lamps)
                if (World.Entities.Get(id) is { } lamp && lamp.IsOn != on) lamp.Set(StateKeys.On, on);
        }
    }

    /// <summary>Is a room dark that is usually lit? Then what would put that right: the fuse box or the switch.</summary>
    internal Entity? WhatDarkens(Int3 cell)
    {
        foreach (var c in _circuits)
        {
            if (!c.UsuallyOn || !c.Room.Contains(cell)) continue;
            var fuses = World.Entities.Get(_fuseBox)!;
            if (!fuses.IsOn) return fuses;
            var lever = World.Entities.Get(c.Switch)!;
            return lever.IsOn ? null : lever;
        }
        return null;
    }

    // ---- cases show what is in them ----

    /// <summary>Notes on every case and plinth what stands in it, so that whoever draws it need not look inside.</summary>
    private void RefreshShown()
    {
        foreach (var e in World.Entities.All)
        {
            if (e.Def.Name is not (HeistDefs.Case or HeistDefs.Plinth)) continue;
            var inside = World.Entities.ContentsOf(e);
            string shows = inside.Count > 0 ? inside[0].Def.Name : "";
            if (e.Get(HeistKeys.Shows).AsText != shows || !e.State.ContainsKey(HeistKeys.Shows)) e.Set(HeistKeys.Shows, shows);
        }
    }
}
