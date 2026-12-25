namespace Sim;

/// <summary>What a thing one can build is made as. The turn (quarter turns clockwise from above) means the same for all of them.</summary>
public enum BuildForm : byte
{
    /// <summary>An entity standing in cells: a machine, a sofa, a stage lift.</summary>
    Stands,
    /// <summary>An entity in an opening on the side of the cell that the turn says (0 north, 1 east, 2 south, 3 west): a door, a window.</summary>
    InWall,
    /// <summary>An entity on the inner side of the wall there: a lamp, a painting, a switch.</summary>
    OnWall,
    /// <summary>An entity in the opening under the cell: a hatch.</summary>
    InFloor,
    /// <summary>A piece of a kind of the networks: pipe, shaft, wire.</summary>
    Pipe,
    /// <summary>A piece of a kind of belt, running the way the turn says.</summary>
    Belt,
    /// <summary>A full block of a material.</summary>
    Block,
    /// <summary>A half block of a material.</summary>
    Slab,
    /// <summary>A thin wall of a material on the side of the cell that the turn says.</summary>
    Wall,
    /// <summary>A thin floor of a material under the cell.</summary>
    Floor,
}

/// <summary>
/// Something a game lets people build, as data: added with <see cref="Builder.Add"/> at every start, like
/// all definitions, and saved by name only.
/// </summary>
/// <param name="Name">What orders and files call it.</param>
/// <param name="Form">What it is made as.</param>
/// <param name="Thing">The entity type, the kind of the networks or of belt, or the material.</param>
public sealed record BuildDef(string Name, BuildForm Form, string Thing)
{
    /// <summary>
    /// What it costs. Built at once it is paid from <see cref="Builder.Funds"/>. For a plan, workers bring what is
    /// a carriable entity type, and the rest (money, a permit) is paid when it is planned.
    /// </summary>
    public IReadOnlyList<GoodsAmount> Cost { get; init; } = Array.Empty<GoodsAmount>();
    /// <summary>What comes back of the cost when it is taken down, in percent, each kind rounded down.</summary>
    public int Refund { get; init; } = 100;
    /// <summary>Time and action points for one unit of work at it. Who builds at once pays the points of all units on their turn, and no time.</summary>
    public WorkCost Work { get; init; } = new(2, 2);
    /// <summary>Units of work to build it, and to take it down.</summary>
    public int Units { get; init; } = 1;
    /// <summary>May stand in a cell with snow, sand or water in it.</summary>
    public bool AllowsFill { get; init; }
    /// <summary>May stand on nothing.</summary>
    public bool Floats { get; init; }
    /// <summary>For machines: only where a pipe of the right kind already meets every one of its connections.</summary>
    public bool NeedsConnection { get; init; }
    /// <summary>
    /// For what stands: what it belongs on top of. One of these has to be in the cell below each of its lowest ones: an entity type, a kind of the networks (a variant of it or
    /// a machine filled with it will do), or a material, of which it wants the surface: a well on "water". A cursor looks for such a place near the pointer (<see cref="Builder.Sits"/>).
    /// </summary>
    public IReadOnlyList<string> SitsOn { get; init; } = Array.Empty<string>();
    /// <summary>It would do nothing anywhere else than on what it <see cref="SitsOn"/>, so it is built and moved only there.</summary>
    public bool OnlyThere { get; init; }
    /// <summary>For pipes: the sides it joins on when not turned.</summary>
    public NetworkSides Sides { get; init; } = NetworkSides.All;
    /// <summary>For belts: where the piece hands on, and whether it splits.</summary>
    public BeltWay Way { get; init; }
    public bool Splits { get; init; }
    /// <summary>The state values of an entity that are copied along with it (<see cref="Builder.Copy"/>), and come back when taking it down is undone.</summary>
    public IReadOnlyList<string> Keeps { get; init; } = new[] { StateKeys.Recipe, StateKeys.On };

    internal bool IsPiece => Form >= BuildForm.Block;
    internal bool IsEntity => Form <= BuildForm.InFloor;
}

/// <summary>One thing to build at one place.</summary>
/// <param name="Def">Name of the <see cref="BuildDef"/>.</param>
/// <param name="Cell">Its cell; of something that stands, the lowest corner as it stands turned.</param>
/// <param name="Rotation">Quarter turns clockwise seen from above.</param>
public sealed record BuildItem(string Def, Int3 Cell, int Rotation = 0)
{
    /// <summary>State values the entity begins with: a recipe, a filter.</summary>
    public IReadOnlyList<(string Key, EntityValue Value)> State { get; init; } = Array.Empty<(string, EntityValue)>();

    /// <summary>It comes out of a <see cref="BuildPrint"/>: names in it are those of the original.</summary>
    internal bool Copied { get; init; }

    public override string ToString() => $"{Def} at {Cell.X},{Cell.Y},{Cell.Z}" + (Rotation == 0 ? "" : $" turned {Rotation}");
}

/// <summary>What is to be built, by whom and how. Any number of things at once: a run of pipe, a copied hall.</summary>
public sealed record BuildOrder(IReadOnlyList<BuildItem> Items)
{
    public BuildOrder(params BuildItem[] items) : this((IReadOnlyList<BuildItem>)items) { }

    /// <summary>The player whose order it is: any number the game likes. Funds, what is unlocked and undoing go by it.</summary>
    public int Player { get; init; }
    /// <summary>The agent who builds it: it has to be within <see cref="Builder.Reach"/>, and on its turn pays action points. Null for the hand of a player who sees all from above.</summary>
    public Agent? By { get; init; }
    /// <summary>Only planned: people bring what it costs and work at it. Who stands there, fill and what will hold it up matter only once it is done.</summary>
    public bool AsPlan { get; init; }
    /// <summary>Build what can be built and leave the rest; otherwise it is all or nothing.</summary>
    public bool Partly { get; init; }
    /// <summary>For a plan: the higher, the sooner.</summary>
    public int Priority { get; init; }
    /// <summary>
    /// The items are a line that goes on from what lies there. If the first of them is a flat belt and one of its kind is in that cell already, that one stays, for nothing;
    /// if it hands on to no other belt yet it is turned as the item says, with what lies on it, and turned back when the order is undone. Not for plans.
    /// </summary>
    public bool GoesOn { get; init; }
    /// <summary>From a level or a script, not from a player: free, whatever is unlocked, and not to be undone.</summary>
    public bool Quiet { get; init; }
}

/// <summary>Why something cannot be built, moved or taken down, besides the reasons orders have.</summary>
public static class BuildReason
{
    /// <summary>The game has not unlocked it for the player.</summary>
    public static readonly Reason NotUnlocked = new("not unlocked");
    public static readonly Reason OutOfBounds = new("out of bounds");
    /// <summary>Something solid is there, or another such thing.</summary>
    public static readonly Reason NoSpace = new("no space");
    public static readonly Reason Protected = new("protected");
    public static readonly Reason AgentInTheWay = new("agent in the way");
    public static readonly Reason EntityInTheWay = new("entity in the way");
    /// <summary>A platform, lift or vehicle is on its way through, or what rides on it.</summary>
    public static readonly Reason MoverInTheWay = new("mover in the way");
    /// <summary>Snow, sand or water lies there.</summary>
    public static readonly Reason FillInTheWay = new("fill in the way");
    /// <summary>Nothing would hold it up, or no wall is there to hang it on.</summary>
    public static readonly Reason Unsupported = new("unsupported");
    /// <summary>A connection that has to be there is not.</summary>
    public static readonly Reason NotConnected = new("not connected");
    /// <summary>It works only on top of something (<see cref="BuildDef.SitsOn"/>), and that is not there.</summary>
    public static readonly Reason NotOnItsPlace = new("not on its place");
    /// <summary>Not all that the plan needs has been brought.</summary>
    public static readonly Reason NotSupplied = new("not supplied");
    public static readonly Reason TooExpensive = new("too expensive");
    /// <summary>A plan for the same place is there.</summary>
    public static readonly Reason AlreadyPlanned = new("already planned");
    /// <summary>It is not there (any more).</summary>
    public static readonly Reason NothingThere = new("nothing there");
    /// <summary>No definition of that name.</summary>
    public static readonly Reason Unknown = new("unknown building");

    internal static Reason Of(BuildResult result) => result switch
    {
        BuildResult.Ok => Reason.None,
        BuildResult.Occupied => NoSpace,
        BuildResult.Protected => Protected,
        BuildResult.AgentInTheWay => AgentInTheWay,
        BuildResult.EntityInTheWay => EntityInTheWay,
        BuildResult.FillInTheWay => FillInTheWay,
        BuildResult.MoverInTheWay => MoverInTheWay,
        BuildResult.Unsupported => Unsupported,
        BuildResult.OutOfBounds => OutOfBounds,
        BuildResult.AlreadyPlanned => AlreadyPlanned,
        BuildResult.NothingThere => NothingThere,
        _ => Unknown,
    };
}

/// <summary>What would come of an order: for each thing in it whether it can be built and if not why, and what all of it costs.</summary>
public sealed class BuildCheck
{
    internal BuildCheck(IReadOnlyList<BuildItem> items, Reason[] why) => (Items, Why) = (items, why);

    public IReadOnlyList<BuildItem> Items { get; }
    /// <summary>For each of <see cref="Items"/>; <see cref="Reason.None"/> if nothing speaks against it.</summary>
    public IReadOnlyList<Reason> Why { get; internal set; }
    /// <summary>What speaks against the order as a whole: that of the first thing which cannot be built, or that it cannot be paid. None if it can be done.</summary>
    public Reason First { get; internal set; }
    public bool Ok => First.IsNone;
    /// <summary>The cost of the things that can be built, together.</summary>
    public IReadOnlyList<GoodsAmount> Cost { get; internal set; } = Array.Empty<GoodsAmount>();
    /// <summary>What of the cost the player does not have.</summary>
    public IReadOnlyList<GoodsAmount> Missing { get; internal set; } = Array.Empty<GoodsAmount>();
    /// <summary>After building: the things that are there now. For a plan the <see cref="Sites"/> instead.</summary>
    public IReadOnlyList<BuiltThing> Built { get; internal set; } = Array.Empty<BuiltThing>();
    public IReadOnlyList<BuildSite> Sites { get; internal set; } = Array.Empty<BuildSite>();

    public override string ToString() => Ok ? "ok" : $"{First}";
}

/// <summary>Something that stands in the world and that a definition says how to build, and so how to take down.</summary>
/// <param name="Entity">The entity, if it is one.</param>
public sealed record BuiltThing(BuildDef Def, BuildItem Item, Entity? Entity);

/// <summary>A connection of a machine as it would stand.</summary>
/// <param name="Cell">The cell of the machine it is in.</param>
/// <param name="Side">The side it opens to; the pipe has to be in the cell beyond. None if it has to be in <paramref name="Cell"/> itself.</param>
/// <param name="Joined">Something of its kind meets it there. If it is <paramref name="World"/>: the material is there, or there is room to let it out.</param>
/// <param name="Role">Which way it goes: in, out, or both (<see cref="NetworkPortRole.Storage"/>, <see cref="NetworkPortRole.Through"/>).</param>
/// <param name="Medium">What goes there: "steam", "water", "rotation"; the kind of goods of a chute, hopper or arm (empty for an arm: any).</param>
/// <param name="Beyond">The cell the pipe has to be in, or the material: what to mark on the ground.</param>
/// <param name="World">No pipe, but the open world: the coal on the grate, the ash in front of it, smoke, a pond, what an arm takes and puts down.</param>
public readonly record struct BuildConnection(string Kind, Int3 Cell, NetworkSides Side, bool Joined, NetworkPortRole Role, string Medium, Int3 Beyond, bool World = false);

/// <summary>
/// Who pays, and gets back. A game says what a player has: boxes in a depot (<see cref="BoxFunds"/>), a purse. Names are those in <see cref="BuildDef.Cost"/>.
/// Called in the middle of a change, so it should only count.
/// </summary>
public interface IBuildFunds
{
    long Has(int player, string good);
    void Take(int player, string good, int count);
    /// <summary>Returns how many it took back. What it does not take lies about where it came from, if it is something that can.</summary>
    int Give(int player, string good, int count);
}

/// <summary>What a player has is what lies in some boxes of counted goods, in the order they are given.</summary>
public sealed class BoxFunds(Simulation sim, Func<int, IEnumerable<Entity>> boxes) : IBuildFunds
{
    public long Has(int player, string good) =>
        sim.World.EntityDefs.TryGet(good, out var def) ? boxes(player).Where(b => b.Alive).Sum(b => (long)sim.Machines.CountOf(b, def)) : 0;

    public void Take(int player, string good, int count)
    {
        var def = sim.World.EntityDefs[good];
        foreach (var box in boxes(player))
            if (count > 0 && box.Alive) count -= sim.Machines.Take(box, def, count);
    }

    public int Give(int player, string good, int count)
    {
        int left = count;
        if (sim.World.EntityDefs.TryGet(good, out var def))
            foreach (var box in boxes(player))
                if (left > 0 && box.Alive) left -= sim.Machines.Put(box, def, left);
        return count - left;
    }
}

/// <summary>
/// A plan somebody has to carry out: to build something, or to take it down. People bring goods with the job
/// <see cref="JobNames.Supply"/> and work with <see cref="JobNames.Build"/>.
/// </summary>
public sealed class BuildSite
{
    internal BuildSite(int id, BuildItem item, int player) => (Id, Item, Player) = (id, item, player);

    internal readonly Stock Brought = new();
    internal readonly Stock Needs = new();
    /// <summary>What was paid when it was planned.</summary>
    internal List<GoodsAmount> Paid = new();
    internal int Blueprint;
    internal int EntityId;

    public int Id { get; }
    public BuildItem Item { get; }
    public int Player { get; }
    /// <summary>It is to be taken down, not built.</summary>
    public bool TakesDown { get; internal set; }
    public int Priority { get; set; }
    /// <summary>Units of work done, of <see cref="Units"/>.</summary>
    public int Done { get; internal set; }
    public int Units { get; internal set; } = 1;
    /// <summary>All is brought and done, but this is in the way; tried again with every step of the world.</summary>
    public Reason Blocked { get; internal set; }
    /// <summary>Everything it costs is there.</summary>
    public bool Supplied
    {
        get
        {
            for (int i = 0; i < Needs.Kinds; i++) if (Brought.Of(Needs[i].Good) < Needs[i].Count) return false;
            return true;
        }
    }

    internal int MissingOf(int good) => Math.Max(0, Needs.Of(good) - Brought.Of(good));

    public override string ToString() => $"{(TakesDown ? "take down" : "build")} {Item} ({Done}/{Units})";
}

/// <summary>Things copied, with their places relative to the lowest corner of all, to be put down elsewhere and turned.</summary>
public sealed class BuildPrint
{
    private readonly (BuildItem Item, Int3 Size)[] _items;

    internal BuildPrint((BuildItem, Int3)[] items, Int3 size) => (_items, Size) = (items, size);

    /// <summary>The box they take up, not turned.</summary>
    public Int3 Size { get; }
    public int Count => _items.Length;

    /// <summary>The same things with their lowest corner in a cell, all turned together.</summary>
    public IReadOnlyList<BuildItem> At(Int3 origin, int rotation = 0)
    {
        rotation &= 3;
        var placed = new BuildItem[_items.Length];
        for (int i = 0; i < placed.Length; i++)
        {
            var (item, size) = _items[i];
            // The two far corners of its box, turned; the lower of them is where it goes.
            var a = Turning.Cell(item.Cell, Size, rotation);
            var b = Turning.Cell(item.Cell + size - new Int3(1, 1, 1), Size, rotation);
            placed[i] = item with { Cell = origin + new Int3(Math.Min(a.X, b.X), item.Cell.Y, Math.Min(a.Z, b.Z)), Rotation = (item.Rotation + rotation) & 3, Copied = true };
        }
        return placed;
    }
}
