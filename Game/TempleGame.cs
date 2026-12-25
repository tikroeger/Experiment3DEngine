using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sim;
using Sim.Levels;

namespace Temple;

/// <summary>One of the two who go through the temple.</summary>
/// <param name="Eye">From how many metres they find a trap when they search.</param>
/// <param name="Hands">What they can disarm: a trap is as hard as its "disarm" value says.</param>
/// <param name="Leaps">Can they leap over a gap?</param>
public sealed record Explorer(string Name, int Eye, int Hands, bool Leaps, float Speed)
{
    public const int MaxHearts = 4;
    /// <summary>Position in the party.</summary>
    public int Index { get; init; }
    public Agent Agent { get; internal set; } = null!;
    public int Hearts { get; internal set; } = MaxHearts;
    /// <summary>While they are out of it: the tick in which they come round.</summary>
    public long Until { get; internal set; }
    public bool Down => Agent.TakenOut;
}

/// <summary>
/// The rules of the showcase for traps: two people, a temple (Levels/trap-temple.level), an idol to carry out. Nothing here draws
/// or listens to a mouse. The temple itself, with all its traps, is data in the level file; this class only says what a
/// blow does to somebody, who finds and disarms what, and when it is over.
/// </summary>
public sealed class TempleGame
{
    /// <summary>What to try next, and the thing or the marker of the level it is about, if there is one.</summary>
    public readonly record struct Hint(string Text, string? Place = null)
    {
        public static implicit operator Hint(string text) => new(text);
        public static implicit operator string(Hint hint) => hint.Text;
    }

    public const string LevelName = "trap-temple.level", Plate = "plate", Wire = "wire", Dart = "dart", Stone = "stone", Boulder = "boulder",
        Idol = "idol", Pedestal = "pedestal", Spikes = "spikes", Jar = "jar", Gate = "gate";
    private const int SecondsDown = 4;
    private const string SaveKey = "temple";

    public Simulation Sim { get; }
    public World World => Sim.World;
    public IReadOnlyList<Explorer> Party { get; }
    /// <summary>The idol is outside, and so are both.</summary>
    public bool Won { get; private set; }
    /// <summary>In which tick that was.</summary>
    public long WonAt { get; private set; }

    /// <summary>Something to tell the player.</summary>
    public event Action<string>? Said;

    /// <param name="levelText">The text of the level file.</param>
    public TempleGame(string levelText)
    {
        var level = LevelReader.Read(levelText, new LevelReadOptions { SourceName = LevelName, NewWorld = materials => new World(materials, Defs()) });
        Sim = new Simulation(level.World);
        if (LevelEntities.Spawn(level) is { Count: > 0 } left) throw new InvalidDataException($"{LevelName}: nobody knows what a {left[0].Type} is");
        LevelTraps.Set(level, Sim);
        Sim.Falls.Enabled = true;

        Party = new Explorer[]
        {
            new("Ilka", Eye: 7, Hands: 1, Leaps: true, Speed: 3.4f) { Index = 0 },
            new("Oren", Eye: 3, Hands: 2, Leaps: false, Speed: 3.0f) { Index = 1 },
        };
        foreach (var who in Party)
        {
            var agent = who.Agent = Sim.Spawn(who.Name, World.Markers[$"start.{who.Index + 1}"].Cell);
            agent.Speed = who.Speed;
            agent.Initiative = 10 - who.Index;
            if (who.Leaps) agent.Leap = new LeapRules();
            for (int i = 0; i < 3; i++) World.Entities.GiveTo(agent, World.Entities.Create(Stone));
        }

        Sim.Traps.Disarming = (agent, trap) => Skill(agent) >= Difficulty(trap) ? DisarmResult.Disarmed : DisarmResult.SetOff;
        Sim.Verbs.SetTerms(VerbNames.Disarm, new()
        {
            Label = (_, use) => "Disarm " + string.Join(", ", KnownAt(use.Agent, use.Target).Select(LabelOf)),
            Note = (_, use) => KnownAt(use.Agent, use.Target).All(t => Skill(use.Agent) >= Difficulty(t)) ? "sure hands" : "it will go off!",
            Refusal = (_, use) => KnownAt(use.Agent, use.Target).Any() ? Reason.None : Reason.NothingToDo.Hiding(),
        });

        Sim.Hazards.Define("person", new HazardLimits());
        Sim.Hazards.Everyone = "person";
        Sim.Hazards.Exposed += e =>
        {
            if (e.Kind != HazardKind.Impact) return;
            string what = e.ThingType ?? e.Cause ?? "";
            Hurt(e.Agent, what switch { Boulder => 4, Spikes => 2, _ => 1 }, what switch
            {
                Boulder => "is run over by the boulder", Dart => "is hit by a dart", Spikes => "runs into the spikes", _ => $"is hit by a {what}",
            });
        };
        Sim.Falls.Landed += fall =>
        {
            if (fall.Agent is { } agent && fall.Millimetres >= 1500) Hurt(agent, 1, "falls");
        };
        Sim.Movers.Crushed += (mover, block) =>
        {
            if (Sim.AgentById(block.AgentId) is { } agent)
            {
                // Told once for each closing: nobody gets out from between two walls by themselves.
                if (mover.Name == "slab") Hurt(agent, 1, "is under the slab");
                else Hurt(agent, Explorer.MaxHearts, "is caught between the walls");
            }
            // What stands in the way of a wall does not last. The idol is not lost with it, see Step.
            else if (World.Entities.Get(block.EntityId) is { } thing)
            {
                foreach (var inside in World.Entities.ContentsOf(thing).ToArray()) World.Entities.Unplace(inside);
                if (thing.Def.Name == Idol) World.Entities.Unplace(thing);
                else World.Entities.Remove(thing);
            }
        };
        Sim.Traps.Happened += Tell;
        Sim.Rolling.Happened += n =>
        {
            if (n.Kind == RollNewsKind.Filled) Said?.Invoke("The boulder fills the hole. One can walk over it.");
        };
        SetUpSaving();
    }

    /// <summary>The types of things in the temple.</summary>
    public static EntityDefTable Defs()
    {
        var t = EntityDefTable.CreateDefault();
        VerbDef[] take = { new(VerbNames.Take, 0.4, 2) }, disarm = { new(VerbNames.Disarm, 1.6, 4) };

        t.Add(new EntityDef(Plate) { Senses = new SenseRules { Weight = 30 }, Verbs = disarm });
        t.Add(new EntityDef(Wire) { Size = new(2, 1, 1), Senses = new SenseRules { Crossed = true, Stays = true } });
        t.Add(new EntityDef(Pedestal) { BlocksMovement = true, Slots = 1, Senses = new SenseRules { Weight = 3, People = false } });
        t.Add(new EntityDef(Dart)
        {
            FaceMounted = true, Carriable = true, Weight = 0.2, // They stay in the wall: hands full of darts would have no room for the idol.
            Flies = new FlightRules { Gravity = 0, Bounce = 0, SticksFrom = 10, Noise = 5 },
        });
        t.Add(new EntityDef(Stone) { Carriable = true, Weight = 0.8, Verbs = take, Flies = new FlightRules { Bounce = 25, Noise = 10 } });
        t.Add(new EntityDef(Idol) { Carriable = true, Weight = 6, Verbs = take });
        t.Add(new EntityDef(Boulder) { Size = new(2, 2, 2), BlocksMovement = true, BlocksSight = true, Weight = 9000, Rolls = new RollRules { Friction = 150, TopSpeed = 5200, Fills = "sandstone" } });
        t.Add(new EntityDef(Jar) { BlocksMovement = true, Weight = 4, BreaksFrom = 40 });
        t.Add(new EntityDef(Gate) { FaceMounted = true, Size = new(1, 2, 1), BlocksMovement = true, Openable = true, PassableWhenOpen = true, StopsThrown = false });
        t.Add(new EntityDef("brazier") { BlocksMovement = true, LightRadius = 8 });
        t.Add(new EntityDef("pillar") { Size = new(1, 3, 1), BlocksMovement = true, BlocksSight = true });
        t.Add(new EntityDef("planks") { Size = new(1, 1, 2) });
        t.Add(new EntityDef("guardian") { Size = new(1, 2, 2), BlocksMovement = true });
        return t;
    }

    public Explorer? Of(Agent? agent) => agent == null ? null : Party.FirstOrDefault(w => w.Agent.Id == agent.Id);

    public Entity? Find(string name) => World.Entities.All.FirstOrDefault(e => e.Get("name").AsText == name);

    // ---- one step ----

    /// <summary>One tick, 1/60 s.</summary>
    public void Step()
    {
        Sim.Step();
        if (Won) return;
        foreach (var who in Party)
            if (who.Down && Sim.Tick >= who.Until) ComeRound(who);
        if (Sim.Tick % 30 != 0) return;
        // The wall would push the pedestal into the open gate, and nobody would get through there ever again.
        if (Find(Pedestal) is { } pedestal && WallIsOut && pedestal.Cell != World.Markers["pedestal"].Cell)
        {
            foreach (var inside in World.Entities.ContentsOf(pedestal).ToArray()) World.Entities.Unplace(inside);
            World.Entities.Remove(pedestal);
            Said?.Invoke("The pedestal breaks to pieces in front of the wall.");
        }
        // Sand that came in under the slab is swept into the corners, and there it would hold the wall for good. The wall grinds it to dust.
        if (Sim.Movers.Find("press") is { BlockedBy.Kind: MoverObstacle.Fill })
            for (int x = 22; x <= 33; x++)
            for (int z = 7; z <= 12; z++)
            for (int y = 3; y <= 5; y++)
                if (World.GetFill(new(x, y, z)).Amt > 0) World.SetFill(new(x, y, z), MaterialTable.Air, 0);
        // Wherever it was lost, without it there would be no end.
        var middle = World.Markers["camp.5"].Cell;
        if (Find(Idol) is { Placement: EntityPlacement.None } idol && Sim.Flights.Of(idol) == null && !WallIsOut && Nav.IsStandable(World, middle, ignoreFill: true))
        {
            World.Entities.PlaceInCells(idol, middle);
            Said?.Invoke("The wall is back in its place. The idol lies on the floor of its room.");
        }
        if (Party.All(w => !w.Down && IsOutside(w.Agent.Cell)) && Party.Any(w => World.Entities.HeldBy(w.Agent).Any(e => e.Def.Name == Idol)))
        {
            Won = true;
            WonAt = Sim.Tick;
            Said?.Invoke("Both are out, and the idol with them.");
        }
    }

    /// <summary>The wall of the last room has left its place, or is on its way.</summary>
    public bool WallIsOut => Sim.Movers.Find("press") is { CurrentStop: not "home" };

    private bool IsOutside(Int3 cell) => World.Zones.FirstAt(cell, "goal") != null;

    private void Hurt(Agent agent, int hearts, string how)
    {
        if (Of(agent) is not { Down: false } who) return;
        who.Hearts = Math.Max(0, who.Hearts - hearts);
        Said?.Invoke(who.Hearts > 0 ? $"{who.Name} {how}." : $"{who.Name} {how} and is out of it for a moment.");
        if (who.Hearts > 0) return;
        who.Until = Sim.Tick + SecondsDown * 60;
        Sim.TakeOut(agent);
    }

    /// <summary>At the camp of the part of the temple in which they went down.</summary>
    private void ComeRound(Explorer who)
    {
        string camp = World.Zones.FirstAt(who.Agent.Cell, "part")?.Data.Ref("camp") ?? "camp.1";
        var place = World.Markers[camp].Cell;
        // In front of the wall, or where it will come back to, nobody would last: outside the room then.
        if (camp == "camp.5" && WallIsOut) place = World.Markers["camp.4"].Cell;
        if (!Nav.IsStandable(World, place, ignoreFill: true)) return;
        var free = new[] { place, place + new Int3(0, 0, -1), place + new Int3(1, 0, 0), place + new Int3(-1, 0, 0) }
            .FirstOrDefault(c => Nav.IsStandable(World, c) && Sim.OccupantOf(c) == null, place);
        who.Hearts = Explorer.MaxHearts;
        Sim.BringBack(who.Agent, free);
        Said?.Invoke($"{who.Name} comes round.");
    }

    // ---- finding and disarming ----

    private int Skill(Agent agent) => Of(agent)?.Hands ?? 0;
    private static int Difficulty(Trap trap) => int.TryParse(trap.Def.Data.GetValueOrDefault("disarm"), out int hard) ? hard : 1;
    public static string LabelOf(Trap trap) => trap.Def.Data.GetValueOrDefault("label") ?? trap.Name;

    /// <summary>Traps at a thing that somebody knows and that have a way of being disarmed.</summary>
    private IEnumerable<Trap> KnownAt(Agent agent, Entity thing) =>
        Sim.Traps.TrapsAt(thing).Where(t => t.Dangerous && t.Def.Data.ContainsKey("disarm") && Sim.Traps.Knows(agent, t));

    /// <summary>What a search costs in turn mode.</summary>
    public const int SearchPoints = 2;

    /// <summary>Somebody looks round for traps; what they find both know. False if they cannot now.</summary>
    public bool Search(Explorer who)
    {
        var agent = who.Agent;
        if (who.Down || agent.InLeap != null) return false;
        if (Sim.Mode == TimeMode.TurnBased && !Sim.SpendActionPoints(agent, SearchPoints)) return false;
        var found = Sim.Traps.Unnoticed(agent, who.Eye);
        foreach (var trap in found)
        {
            Sim.Traps.RevealTo(trap, agent.Team);
            Said?.Invoke($"{who.Name} finds {LabelOf(trap)}.");
        }
        if (found.Count == 0) Said?.Invoke($"{who.Name} looks round: nothing within {who.Eye} metres.");
        return true;
    }

    private void Tell(TrapNews news)
    {
        if (news is { Kind: TrapNewsKind.SetOff, Trap.Name: "curse" })
        {
            Said?.Invoke("Under the idol a spring snaps. Something heavy begins to move!");
            return;
        }
        string label = LabelOf(news.Trap);
        if (news is { Kind: TrapNewsKind.SetOff, Trap.Def.Hidden: true }) Said?.Invoke($"{news.Agent?.Name ?? "Something"} sets off {label}!");
        else if (news.Kind == TrapNewsKind.Disarmed) Said?.Invoke($"{news.Agent?.Name} has disarmed {label}.");
        // What one has learnt the other sees soon enough.
        if (news is { Kind: TrapNewsKind.Found, Agent: { } finder }) Sim.Traps.RevealTo(news.Trap, finder.Team);
    }

    // ---- what to try next ----

    /// <summary>The parts of the temple in the order one comes through them.</summary>
    private enum Part { Before, Hall, Spikes, Corridor, Pit, Behind, Idol, Out }

    private Part PartOf(Int3 c) => IsOutside(c) ? Part.Out
        : c.X < 6 ? Part.Before
        : c.X < 14 ? Part.Hall
        : c.X < 18 && c.Z < 7 ? Part.Spikes
        : c.Z < 16 && c.X < 21 ? Part.Corridor
        : c.Z < 13 ? Part.Idol
        : c.X < 26 ? Part.Pit
        : Part.Behind;

    private bool IsOn(string name) => Find(name)?.IsOn == true;

    /// <summary>
    /// What the player could try now, in a sentence or two. It follows from where things stand alone, so it is right after a load as
    /// well, and there is one at every moment until it is won.
    /// </summary>
    public Hint Advice()
    {
        if (Won) return "";
        var up = Party.Where(w => !w.Down).OrderBy(w => PartOf(w.Agent.Cell)).ToArray();
        if (up.Length == 0) return "Both are out of it. In a moment they come round.";
        Part first = PartOf(up[^1].Agent.Cell), last = PartOf(up[0].Agent.Cell);
        Trap Named(string name) => Sim.Traps.Find(name)!;
        bool Known(Trap trap) => Sim.Traps.Knows(Party[0].Agent, trap) || Sim.Traps.Knows(Party[1].Agent, trap);
        bool OnMyWay(Trap trap) => trap.State is not (TrapState.Disarmed or TrapState.Spent);

        // With the idol gone from its place there is only one thing left.
        if (Named("curse").Fired > 0)
        {
            bool gate = Find("east_gate")?.IsOpen == true;
            bool carried = Party.Any(w => World.Entities.HeldBy(w.Agent).Any(e => e.Def.Name == Idol));
            if (last == Part.Out && up.Length == 2 && !carried) return new("Both are out, but the idol is not. Somebody has to go back for it.", Idol);
            var inRoom = up.Where(w => PartOf(w.Agent.Cell) == Part.Idol).ToArray();
            if (WallIsOut || Named("curse").State == TrapState.Acting)
            {
                if (inRoom.Length == 0) return "The wall has closed on the room of the idol. It goes back by itself: wait until it has.";
                return gate ? new("The gate is open. Out, before the wall is there!", "hint.out") : new("The wall is closing in! Pull the lever beside the gate, under the arrow, then out.", "gate_lever");
            }
            // The slab came down when the spring snapped: whoever is behind it needs somebody on the plate, or at the lever inside.
            var shut = up.Where(w => PartOf(w.Agent.Cell) < Part.Idol).ToArray();
            if (shut.Length > 0 && !IsOn("slab_lever"))
            {
                if (shut.Length == 2) return new("The wall has gone back, but the slab is down again. One steps on the plate, the other goes under it and pulls the lever beside the doorway.", "slab_plate");
                string alone = shut[0].Name;
                if (up.FirstOrDefault(w => w != shut[0]) is not { } other) return "The wall has gone back. In a moment there are two of them again.";
                if (inRoom.Length > 0 || gate) return new($"The stone slab came down in front of {alone}. {other.Name} can pull the lever beside the doorway in the room of the idol: that lifts it.", "slab_lever");
                return new($"{other.Name} is outside, and the gate is shut. Once round the temple outside and in again between the jackals: it takes two to get past the slab.", "hint.way_in");
            }
            if (!carried) return new("The wall has gone back. Fetch the idol, then out through the gate; the lever beside it opens it.", Idol);
            if (gate) return new(first == Part.Out && last < Part.Out ? $"{up[0].Name} is still in there. Out through the gate!" : "The gate is open. Out with both of them, and with the idol!", "hint.out");
            return new("The lever beside the gate, under the arrow, opens the way out.", "gate_lever");
        }
        var (darts, boulder) = (Named("darts"), Named("boulder"));
        if (first > Part.Corridor && last <= Part.Corridor && Find(Boulder) != null)
            return $"{up[0].Name} does not get over the hole in the corridor. The boulder at the top of the stairs would fill it: "
                + (Known(boulder) ? "a stone thrown at the wire sets it rolling (T)." : "look for what sets it rolling (F).");
        switch (first)
        {
            case Part.Before:
                return new("The way in is between the two stone jackals. Click on the ground there, and Ilka walks to it.", "hint.way_in");
            case Part.Hall when OnMyWay(darts) && !Known(darts):
                return "The hall looks too empty. Before anybody walks on: choose Ilka (1) and let her look for traps (F).";
            case Part.Hall when OnMyWay(darts) && up.Any(w => w.Agent.Cell.X <= 10):
                return new("Whoever steps on a plate is shot at from the walls. Go round along the wall, or let Oren disarm them: choose Oren (2) and click on a plate.", "hall_plate");
            case Part.Hall or Part.Spikes:
                return new("The spikes come up every three seconds. Wait in front of them and go when they have just sunk.", up[^1].Agent.Cell.X < 15 ? "hint.spikes" : "hint.corridor");
            case Part.Corridor when boulder.Fired > 0 && Find(Boulder) != null:
                return new("The boulder is loose! Into one of the niches at the side!", "niche.north");
            case Part.Corridor when Find(Boulder) == null:
                return new("The boulder has filled the hole at the end of the corridor. Walk over it and round the corner.", "hint.corner");
            case Part.Corridor when !Known(boulder):
                return "A boulder at the top of the stairs, a hole at the bottom of the corridor. What would set it rolling? Look for traps (F).";
            case Part.Corridor when boulder.Fired == 0:
                return up.Count(w => PartOf(w.Agent.Cell) == Part.Corridor) > 1
                    ? new Hint("The boulder will come down here, and the niche beside the wire holds only one. Send the other back to the spikes first.", "hint.spikes")
                    : up[^1].Agent.Cell == World.Markers["niche.north"].Cell ? new Hint("A stone can do what a foot should not: press T, and click on the ground at the wire.", "corridor_wire")
                    : new Hint("A stone can do what a foot should not, and each of the two carries three. First into the niche beside the wire, out of the way of the boulder; the throw comes from there.", "niche.north");
            case Part.Corridor or Part.Pit:
                return new("The gap is too wide for Oren. Ilka can leap: choose Ilka (1) and click on the ground on the far side.", "hint.far");
            case Part.Behind when !IsOn("bridge_lever") && last < Part.Behind:
                return new("The lever at the wall raises a bridge out of the pit, for whoever cannot leap.", "bridge_lever");
            case Part.Behind when last < Part.Behind:
                return new($"The bridge is up. Bring {up[0].Name} along.", "hint.far");
            case Part.Behind when !IsOn("slab_lever"):
                return new("The plate lifts the stone slab, but only while somebody stands on it. One stays there, the other goes under the slab.", "slab_plate");
            case Part.Idol when !IsOn("slab_lever") && last < Part.Idol:
                return new("Pull the lever beside the doorway, and the slab stays up without anybody on the plate.", "slab_lever");
            case Part.Behind or Part.Idol when last < Part.Idol:
                return new($"The slab stays up now. Bring {up[0].Name} along.", "camp.5");
            default:
                return new("The pedestal feels the weight of the idol, and the gate is shut. One waits at the lever beside the gate; the other takes the idol. Then be quick.",
                    up.Any(w => w.Agent.Cell.X >= 32) ? Pedestal : "gate_lever");
        }
    }

    // ---- throwing ----

    public Entity? StoneOf(Explorer who) => World.Entities.HeldBy(who.Agent).FirstOrDefault(e => e.Def.Name == Stone);
    public int StonesOf(Explorer who) => World.Entities.HeldBy(who.Agent).Count(e => e.Def.Name == Stone);

    // ---- saving ----

    private void SetUpSaving() => World.AttachState(SaveKey, 1,
        w =>
        {
            w.Write(Won);
            w.Write(WonAt);
            foreach (var who in Party)
            {
                w.Write(who.Hearts);
                w.Write(who.Until);
            }
        },
        (r, _) =>
        {
            bool won = r.ReadBoolean();
            long wonAt = r.ReadInt64();
            var read = Party.Select(_ => (Hearts: r.ReadInt32(), Until: r.ReadInt64())).ToArray();
            if (read.Any(p => p.Hearts is < 0 or > Explorer.MaxHearts)) throw new InvalidDataException("The save is damaged: hearts");
            return () =>
            {
                (Won, WonAt) = (won, wonAt);
                foreach (var who in Party) (who.Hearts, who.Until) = read[who.Index];
            };
        });

    public void Save(Stream stream) => WorldSerializer.Save(World, stream);

    /// <summary>Goes on from a save. If it is no good this throws an <see cref="InvalidDataException"/> or another <see cref="IOException"/>, and the game goes on as it was.</summary>
    public void Load(Stream stream)
    {
        using var before = new MemoryStream();
        Save(before);
        try { WorldSerializer.LoadInto(World, stream); }
        catch (AggregateException e) { throw GoneBack(e); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e);
        }
        if (Party.Any(who => Sim.AgentById(who.Index)?.Name != who.Name)) throw GoneBack(new InvalidDataException("It is of another party"));
        TakeAgents();

        InvalidDataException GoneBack(Exception why)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            TakeAgents();
            return new InvalidDataException("The save could not be gone on from", why);
        }

        // A load makes the agents anew.
        void TakeAgents()
        {
            foreach (var who in Party) who.Agent = Sim.AgentById(who.Index)!;
        }
    }
}
