using Sim;
using Sim.Ai;

namespace Opera;

/// <summary>The lights that belong to the house and burn by the act: the chandelier over the hall and the lamps of the stage.</summary>
public sealed class LightRig
{
    /// <summary>For how light the hall is kept, and by act (0 to 2, 3 for the pauses): the chandelier.</summary>
    private static readonly int[,] Hall = { { 0, 0, 0, 200 }, { 105, 105, 70, 200 }, { 200, 200, 180, 200 } };
    private static readonly (int Light, int Reach)[] Stage = [(210, 17), (240, 18), (110, 9), (120, 10)];
    public const int Pause = 3;
    private static readonly Int3 HallAt = new(15, 3, 17), StageAt = new(15, 3, 11);

    private int _hall, _stage;
    private (int, int, int)? _set;

    public void Set(LightMap map, HouseLight light, int part)
    {
        var (hall, (stage, reach)) = (Hall[(int)light, part], Stage[part]);
        if (_set == (hall, stage, reach)) return;
        _set = (hall, stage, reach);
        if (_hall != 0) map.RemoveLight(_hall);
        if (_stage != 0) map.RemoveLight(_stage);
        _hall = hall > 0 ? map.AddLight(HallAt, 14, (byte)hall) : 0;
        _stage = map.AddLight(StageAt, reach, (byte)stage);
    }

    internal void Save(BinaryWriter w)
    {
        w.Write(_hall);
        w.Write(_stage);
        w.Write(_set.HasValue);
        var (a, b, c) = _set ?? default;
        w.Write(a); w.Write(b); w.Write(c);
    }

    internal static LightRig Read(BinaryReader r)
    {
        var rig = new LightRig { _hall = r.ReadInt32(), _stage = r.ReadInt32() };
        bool set = r.ReadBoolean();
        var v = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        rig._set = set ? v : null;
        return rig;
    }
}

public sealed partial class OperaGame
{
    private sealed class Purse(OperaGame game) : IBuildFunds
    {
        public long Has(int player, string good) => game.Money;
        public void Take(int player, string good, int count) => game.Money -= count;
        public int Give(int player, string good, int count)
        {
            game.Money += count;
            return count;
        }
    }

    /// <summary>The first row of the hall in which seats may stand: before it are the desk, the harp and the way to them.</summary>
    public const int FirstRow = 15;
    /// <summary>The way through the middle of the hall, which stays free.</summary>
    public static bool IsAisle(int x) => x is 15 or 16;

    public static readonly Reason OnlyInTheHall = new Reason("only in the hall").Saying("Seats belong into the hall, from the second row on");
    public static readonly Reason KeepTheAisle = new Reason("keep the aisle").Saying("The aisle has to stay free");
    public static readonly Reason OnlyWhereItWas = new Reason("only where it was").Saying("A panel fits only into one of the gaps made for it");
    public static readonly Reason InTheBox = new Reason("in the box").Saying("Not in the patron's box");
    public static readonly Reason Taken = new Reason("taken").Saying("Something stands there already");
    public static readonly Reason WallAcross = new Reason("wall across").Saying("A wall stands in the way: a mirror needs three metres of wall in one room");
    public static readonly Reason MirrorAcross = new Reason("mirror across").Saying("A mirror hangs across the gap: take it down first");
    public static readonly Reason OnlyInside = new Reason("only inside").Saying("Only inside the house");
    public static readonly Reason NotNow = new Reason("not now").Saying("The guests are here: building is for the morning");

    public HouseLight HouseLight { get; private set; }

    /// <summary>How bright the hall is kept during the acts. Costs gas and applause.</summary>
    public void SetHouseLight(HouseLight light)
    {
        if (Phase != Phase.Building || light == HouseLight) return;
        HouseLight = light;
        _stale = true;
    }

    private Builder Works => Sim.Building;
    private readonly List<(Int3 Cell, Axis Axis)> _gaps = new();

    private void SetUpBuilding()
    {
        foreach (var e in World.Entities.All) if (e.Def.Name == OperaDefs.Panel) _gaps.Add((e.Cell, e.Axis));
        foreach (var def in OperaDefs.Buildings) Works.Add(def);
        Works.Funds = new Purse(this);
        Works.Rule = (_, item) => WhyNot(item);
    }

    private Reason WhyNot(BuildItem item)
    {
        if (Phase != Phase.Building) return NotNow;
        var cell = item.Cell;
        if (!IsInside(cell)) return OnlyInside;
        switch (item.Def)
        {
            case OperaDefs.Seat:
                if (!World.Zones.Contains("hall", cell) || cell.Z < FirstRow) return OnlyInTheHall;
                if (IsAisle(cell.X)) return KeepTheAisle;
                break;
            case OperaDefs.Panel:
                var (at, axis) = Turned(cell, item.Rotation);
                if (!_gaps.Contains((at, axis))) return OnlyWhereItWas;
                // Asked anew: Mirrors() is brought up to date with the forecast, which may be later.
                return World.Entities.All.Any(e => Glass.Of(e) is { } m && m.Across().Any(f => IsOfPanel(f, at, axis))) ? MirrorAcross : Reason.None;
            case OperaDefs.Mirror:
                return Glass.On(cell, item.Rotation).Across().Any(IsWall) ? WallAcross : Reason.None;
        }
        if (World.Zones.Contains("box", cell)) return InTheBox;
        foreach (var e in World.Entities.At(cell)) if (e.Placement == EntityPlacement.Cells) return Taken;
        return _standing.Add(cell) ? Reason.None : Taken;
    }

    /// <summary>Where the things of the order that is being looked at will stand: two of them do not go into one cell either.</summary>
    private readonly HashSet<Int3> _standing = new();

    private BuildOrder OrderOf(IReadOnlyList<BuildItem> items)
    {
        _standing.Clear();
        return new BuildOrder(items) { Partly = items.Count > 1 };
    }

    /// <summary>Whether a wall stands in a face, or something that fills a gap in one, as a panel does. What only hangs on a wall does not count.</summary>
    private bool IsWall((Int3 Cell, Axis Axis) face) =>
        World.GetFace(face.Cell, face.Axis) != MaterialTable.Air || World.Entities.OnFace(face.Cell, face.Axis).Any(e => e.Side == FaceSide.Both);

    private bool IsOfPanel((Int3 Cell, Axis Axis) face, Int3 at, Axis axis)
    {
        var size = World.Entities.Defs[OperaDefs.Panel].Size;
        var d = face.Cell - at;
        int along = axis == Axis.X ? d.Z : d.X, off = axis == Axis.X ? d.X : d.Z;
        return face.Axis == axis && off == 0 && along >= 0 && along < size.X && d.Y >= 0 && d.Y < size.Y;
    }

    /// <summary>The face on the side of a cell that quarter turns say: 0 north, 1 east, 2 south, 3 west.</summary>
    private static (Int3, Axis) Turned(Int3 cell, int rotation) => (rotation & 3) switch
    {
        0 => (cell, Axis.Z),
        1 => (cell + new Int3(1, 0, 0), Axis.X),
        2 => (cell + new Int3(0, 0, 1), Axis.Z),
        _ => (cell, Axis.X),
    };

    /// <summary>What would come of building this: the reasons against each thing, and what all costs.</summary>
    public BuildCheck Check(IReadOnlyList<BuildItem> items) => Works.Check(OrderOf(items));

    /// <summary>Builds: one thing, or of several as much as fits and can be paid. One order, undone as one.</summary>
    public BuildCheck Build(IReadOnlyList<BuildItem> items) => Works.Build(OrderOf(items));
    public BuildCheck Build(string def, Int3 cell, int rotation = 0) => Build([new BuildItem(def, cell, rotation)]);

    /// <summary>What a thing brings when it is taken away: half of what it cost, nothing for the house's own lamps.</summary>
    public int Refund(Entity e) => Works.DefOf(e.Def.Name) is { } def ? def.Cost[0].Count * def.Refund / 100 : 0;
    public bool CanTakeAway(Entity e) => Phase == Phase.Building && Works.DefOf(e.Def.Name) != null;

    /// <summary>Takes something away, for half its price.</summary>
    public Reason TakeAway(params Entity[] things)
    {
        if (Phase != Phase.Building) return NotNow;
        var built = things.Select(Works.ThingOf).OfType<BuiltThing>().ToArray();
        return built.Length == 0 ? Reason.NothingToDo : Works.TakeDown(built).First;
    }

    public int UndoCount => Phase == Phase.Building ? Works.UndoCount(0) - _notToUndo : 0;
    /// <summary>Orders of earlier mornings: those are done with.</summary>
    private int _notToUndo;

    public Reason Undo() => UndoCount > 0 ? Works.Undo() : Reason.NothingToDo;

    // ---- seats and posts ----

    public IEnumerable<Entity> Seats() => World.Entities.All.Where(e => e.Def.Name == OperaDefs.Seat);
    public IEnumerable<Entity> Posts() => World.Entities.All.Where(e => e.Def.Name == OperaDefs.Post);
    public int LampCount => World.Entities.All.Count(e => e.Def.Name == OperaDefs.Lamp);
    /// <summary>The places where a piece of wall comes out, by the face it stands in.</summary>
    public IReadOnlyList<(Int3 Cell, Axis Axis)> Gaps => _gaps;
    /// <summary>Pieces of wall that are out. The house looks shabby for it.</summary>
    public int OpenGaps => _gaps.Count - World.Entities.All.Count(e => e.Def.Name == OperaDefs.Panel);

    private readonly Dictionary<Int3, double> _qualities = new();

    /// <summary>How good a seat is, 0 to 1: how much of the stage one sees from it and from how near.</summary>
    public double QualityOf(Int3 seat)
    {
        if (_qualities.TryGetValue(seat, out double known)) return known;
        var eye = Eye.In(World, seat, ToStage(seat), GuestEyes);
        int seen = 0, all = 0;
        for (int z = 8; z <= 12; z++)
            for (int x = 9; x <= 22; x++)
            {
                all++;
                if (Looking.Reaches(World, eye, new Int3(x, FloorY, z), out _)) seen++;
            }
        double aside = Math.Abs(seat.X + 0.5 - Focus.X) / 8, back = (seat.Z - FirstRow) / 7.0;
        return _qualities[seat] = Math.Clamp((double)seen / all * (1 - 0.35 * aside - 0.40 * back), 0, 1);
    }

    /// <summary>What a guest pays for a seat this evening if everybody claps.</summary>
    public int PriceOf(Int3 seat) => (int)Math.Round((3 + 9 * QualityOf(seat)) * Tonight.Prices / 100);

    /// <summary>How many want to come, whatever seats there are.</summary>
    public int Demand => 10 + Reputation * 45 / 100 + (EveningIndex == Evening.All.Count - 1 ? 12 : 0);

    /// <summary>Who gets which seat: the best are taken first.</summary>
    public IReadOnlyList<(Int3 Cell, double Quality, int Price)> Expected() =>
        Seats().Select(e => (e.Cell, Quality: QualityOf(e.Cell), Price: PriceOf(e.Cell)))
            .OrderByDescending(s => s.Quality).ThenBy(s => s.Cell.Z).ThenBy(s => s.Cell.X).Take(Demand).ToArray();
}
