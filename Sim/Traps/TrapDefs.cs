using Sim.Levels;

namespace Sim;

/// <summary>
/// What a type of entity feels: a pressure plate, a tripwire, a pedestal that notices when its idol is
/// taken, an eye that sees light. While it feels it, its state "on" is true, like that of a lever:
/// traps, rules of a scenario and views read it there. Only placed entities feel anything.
///
/// What counts is what is in its cells, or, if it blocks movement itself (a pedestal), on top of it or put into it. On a
/// face it is the cells the face is seen from; of a plate in the floor, the one above.
/// </summary>
public sealed record SenseRules
{
    /// <summary>
    /// A weight in kg from which it is on: people (<see cref="TrapSim.BodyWeight"/>) with what they carry, and things, with what is in them.
    /// The state "senses" of a single entity replaces it (<see cref="TrapSim.SensesKey"/>).
    /// </summary>
    public double? Weight { get; init; }
    /// <summary>On when anybody, or anything that weighs something, is in its cells or flies through: a tripwire.</summary>
    public bool Crossed { get; init; }
    /// <summary>A light level (as <see cref="LightMap.LightAt"/>) from which it is on. Looked at once a world step.</summary>
    public int? Light { get; init; }
    /// <summary>Do people count? (For weight and crossing.)</summary>
    public bool People { get; init; } = true;
    /// <summary>Do things count? (For weight and crossing.)</summary>
    public bool Things { get; init; } = true;
    /// <summary>Once on it stays on, until something sets it back: a wire that has snapped.</summary>
    public bool Stays { get; init; }
}

/// <summary>
/// One thing a trap waits for: a state of the entities with a name (as <see cref="Scenarios.Scenario.HandleOf"/>), written
/// <c>plate</c> for "on", <c>chest:open</c> for another state, <c>idol:taken</c> for a thing that is no longer where
/// it stood but carried, in the air, in a box or gone, and with <c>!</c> before it for the opposite.
/// </summary>
public readonly record struct TrapSign(string Handle, string Key = StateKeys.On, bool Not = false)
{
    /// <summary>Not a state but a question of where it is.</summary>
    public const string Taken = "taken";

    public override string ToString() => (Not ? "!" : "") + Handle + (Key == StateKeys.On && !Handle.Contains(':') ? "" : ":" + Key);
}

public enum TrapEffectKind : byte
{
    /// <summary>shoot &lt;type&gt; &lt;cells&gt; dir=&lt;direction&gt;|to=&lt;cell&gt; [speed=&lt;m/s&gt;]: a new thing flies from the middle of each cell.</summary>
    Shoot,
    /// <summary>drop &lt;type&gt; &lt;cells&gt;: a new thing falls from each cell.</summary>
    Drop,
    /// <summary>roll &lt;entity&gt; [dir=n|e|s|w] [speed=&lt;m/s&gt;]: takes the wedge away from something that rolls, and pushes it if a direction is given.</summary>
    Roll,
    /// <summary>set &lt;entity&gt; &lt;key&gt;=&lt;value&gt; …: states of entities: a door, a lamp, a trapdoor.</summary>
    Set,
    /// <summary>toggle &lt;entity&gt; &lt;key&gt;</summary>
    Toggle,
    /// <summary>strike &lt;cells&gt; strength=&lt;n&gt; [for=&lt;time&gt;]: blades, spikes. Hits who is there, and with a time also who comes in; breaks things that are weaker.</summary>
    Strike,
    /// <summary>pour &lt;material&gt; &lt;cells&gt; amount=&lt;n&gt; [for=&lt;time&gt;]: units into each cell, once or every tenth of a second.</summary>
    Pour,
    /// <summary>gas &lt;gas&gt; &lt;cells&gt; amount=&lt;n&gt; [for=&lt;time&gt;]</summary>
    Gas,
    /// <summary>ignite &lt;cells&gt;</summary>
    Ignite,
    /// <summary>break &lt;cells&gt; [side=n|e|s|w|up|down] [damage=&lt;n&gt;]: the blocks in the cells and the thin floors one stands on there, or only what is on one side; wholly or as far as the damage goes.</summary>
    Break,
    /// <summary>explode &lt;cells&gt; radius=&lt;n&gt; power=&lt;n&gt;</summary>
    Explode,
    /// <summary>noise &lt;cells&gt; loudness=&lt;n&gt;</summary>
    Noise,
    /// <summary>trap &lt;name&gt; setoff|arm|disarm|jam: does it to another trap (or this one).</summary>
    Trap,
    /// <summary>wait &lt;time&gt;: what follows comes later.</summary>
    Wait,
    /// <summary>
    /// slide &lt;name&gt; &lt;cells&gt; by=&lt;x&gt;,&lt;y&gt;,&lt;z&gt; [side=n|e|s|w|up|down] [speed=&lt;m/s&gt;] [drops=true]: makes a mover of the blocks
    /// that stand in the cells, or of the thin walls or floors on one side of them, and sends it off. A slab that falls, a wall that closes, a trapdoor.
    /// Whom it presses is told in <see cref="MoverSim.Crushed"/>.
    /// </summary>
    Slide,
    /// <summary>move &lt;mover&gt; home|out|&lt;stop&gt;|start|stop|reverse: orders to a mover, also one that a trap has made.</summary>
    Move,
}

/// <summary>One thing a trap does, plain data; written as a line of text (see <see cref="TrapEffectKind"/> and <see cref="Read"/>).</summary>
public sealed record TrapEffect(TrapEffectKind Kind)
{
    /// <summary>The entity type, entity, material, gas or trap.</summary>
    public string Name { get; init; } = "";
    public IReadOnlyList<Box3> Cells { get; init; } = Array.Empty<Box3>();
    /// <summary>For shoot: the cell aimed at.</summary>
    public Int3? To { get; init; }
    /// <summary>Degrees as in <see cref="Levels.Facing"/>.</summary>
    public int? Facing { get; init; }
    /// <summary>In mm/s.</summary>
    public int Speed { get; init; }
    /// <summary>Strength, amount, damage, power or loudness.</summary>
    public int Amount { get; init; }
    public int Radius { get; init; }
    /// <summary>How long it lasts or waits.</summary>
    public int Ticks { get; init; }
    /// <summary>For set: the states. For toggle: one key.</summary>
    public IReadOnlyList<(string Key, EntityValue Value)> State { get; init; } = Array.Empty<(string, EntityValue)>();
    /// <summary>For break: only the wall or floor on this side of each cell.</summary>
    public Side? Side { get; init; }
    /// <summary>For slide: how far, along one axis.</summary>
    public Int3 By { get; init; }
    /// <summary>For slide: a trapdoor. What stands on it is left behind, and falls.</summary>
    public bool Drops { get; init; }
    /// <summary>For trap: what to do with it; for move: where to.</summary>
    public string Order { get; init; } = "";

    /// <summary>
    /// Reads lines as they stand in a level file. With a world, names of markers and zones (<c>@name</c>) can stand for cells, and types and materials are checked.
    /// Throws <see cref="FormatException"/> saying what is wrong.
    /// </summary>
    public static TrapEffect[] Read(World? world, params string[] lines) => Array.ConvertAll(lines, line => TrapText.ReadEffect(line, new TrapPlaces(world)));

    /// <summary>The line of text.</summary>
    public override string ToString() => TrapText.Write(this);
}

/// <summary>
/// A trap: what sets it off, what then happens, when it is ready again, and who knows of it.
/// Plain data, the same whether it was written in a level file, in a scenario or in code.
/// It has no body of its own: plates, wires, levers and doors are entities it knows by name.
/// </summary>
public sealed record TrapDef(string Name)
{
    /// <summary>What sets it off. When the signs come to hold it goes off, once until they have ceased and come again. Without any it goes off only by <see cref="TrapSim.SetOff"/>, or in its rhythm.</summary>
    public IReadOnlyList<TrapSign> When { get; init; } = Array.Empty<TrapSign>();
    /// <summary>How many of the signs have to hold: 1, the default, for any of them, 0 for all.</summary>
    public int Need { get; init; } = 1;
    /// <summary>Ticks between going off and the first thing it does.</summary>
    public int Delay { get; init; }
    /// <summary>Ticks after the last thing it does until it can go off again.</summary>
    public int Reset { get; init; }
    /// <summary>A rhythm: it goes off every so many ticks for as long as its signs hold, or always if it has none. 0 for no rhythm.</summary>
    public int Every { get; init; }
    /// <summary>Ticks until a rhythm begins, so that several can run one after the other.</summary>
    public int Phase { get; init; }
    /// <summary>How often it can go off; 0 for any number of times, 1 for once.</summary>
    public int Uses { get; init; }
    /// <summary>False: it has to be armed first.</summary>
    public bool Armed { get; init; } = true;

    /// <summary>Nobody knows of it but those who have found it out. What is not hidden everybody knows.</summary>
    public bool Hidden { get; init; }
    /// <summary>Whoever sees one of its cells from this many metres or less finds it. 0: only what the game does finds it.</summary>
    public int Notice { get; init; }
    /// <summary>Teams that know it from the start.</summary>
    public IReadOnlyList<int> Known { get; init; } = Array.Empty<int>();

    /// <summary>Where it is dangerous, besides the cells of what sets it off.</summary>
    public IReadOnlyList<Box3> Area { get; init; } = Array.Empty<Box3>();
    /// <summary>What the danger is worth to those who know it: a way round is taken if it is no more than this many cells longer for each dangerous cell. 0: nobody minds. <see cref="Never"/>: they do not walk in, except to a place in it they are sent to.</summary>
    public int Avoid { get; init; } = 50;
    /// <summary>As <see cref="Avoid"/>: nobody who knows it walks in.</summary>
    public const int Never = int.MaxValue;

    /// <summary>Entities (by name) at which it can be disarmed, besides those that set it off.</summary>
    public IReadOnlyList<string> At { get; init; } = Array.Empty<string>();
    /// <summary>What it does, in order.</summary>
    public IReadOnlyList<TrapEffect> Do { get; init; } = Array.Empty<TrapEffect>();
    /// <summary>What it does when the signs that set it off have ceased: the door closes when the plate is free again.</summary>
    public IReadOnlyList<TrapEffect> Back { get; init; } = Array.Empty<TrapEffect>();
    /// <summary>For the game, which gives it its meaning: how hard to find, how hard to disarm.</summary>
    public IReadOnlyDictionary<string, string> Data { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);
    /// <summary>The line of the level file it was read from; 0 if it was not. Not saved.</summary>
    public int Line { get; init; }

    /// <summary>All of it as text, as in a level file.</summary>
    public override string ToString() => TrapText.Write(this);
}

public enum TrapState : byte
{
    /// <summary>It waits to be set off.</summary>
    Ready,
    /// <summary>It has gone off and is not through with what it does.</summary>
    Acting,
    /// <summary>It is not ready again yet.</summary>
    Resting,
    /// <summary>It has gone off as often as it can.</summary>
    Spent,
    Disarmed,
    /// <summary>It can be set off, but nothing happens.</summary>
    Jammed,
}

public enum TrapNewsKind : byte
{
    /// <summary>It goes off. What it does may still be to come.</summary>
    SetOff,
    /// <summary>It should have gone off, but it is jammed.</summary>
    Stuck,
    /// <summary>The signs have ceased, and it does what it does then.</summary>
    Back,
    /// <summary>It can go off again.</summary>
    Ready,
    Armed, Disarmed, Jammed,
    /// <summary>Somebody tried to disarm it and did not succeed.</summary>
    NotDisarmed,
    /// <summary>Somebody (<see cref="TrapNews.Agent"/>) has found it.</summary>
    Found,
}

/// <summary>Something that happened to a trap.</summary>
/// <param name="Agent">Who set it off, disarmed it or found it, if anybody.</param>
public readonly record struct TrapNews(TrapNewsKind Kind, Trap Trap, Agent? Agent);

/// <summary>How an attempt to disarm a trap ends: the game's answer (<see cref="TrapSim.Disarming"/>).</summary>
public enum DisarmResult : byte { Disarmed, Failed, SetOff }
