using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

public enum BuildTool : byte
{
    /// <summary>Nothing in hand; pointing at a machine shows its ends.</summary>
    None,
    Build,
    TakeDown,
    /// <summary>Links a regulator, handwheel or lever to what is clicked next, see <see cref="MachineSim.Point"/>.</summary>
    Point,
    /// <summary>Has goods brought from one box or machine to the one clicked next.</summary>
    Haul,
}

/// <summary>
/// The hand of somebody who builds: a see-through preview of what a click would put there, green or red, with what it costs or why it cannot be. Works with
/// everything a <see cref="Builder"/> knows. It decides nothing itself: <see cref="Builder.Check(BuildOrder)"/> says whether something
/// fits, <see cref="Builder.Connections"/> where its pipes go. The scene calls <see cref="Point"/> in every frame and passes on clicks and keys.
///
/// Where the mouse points is a cell on the surface it meets: the ground, the top of a machine, the side of a boiler. What belongs on something (<see cref="BuildDef.SitsOn"/>)
/// goes there if that is near, and something large that does not fit is shifted a little (<see cref="Settle"/>). With <see cref="Raise"/> it stays on one level,
/// for pipes in the air; then nothing that stands in between is in the way.
/// </summary>
public sealed partial class BuildCursor : Node3D
{
    private static readonly Color Good = new(0.35f, 0.95f, 0.50f, 0.55f), Bad = new(1f, 0.28f, 0.22f, 0.55f), Gone = new(1f, 0.30f, 0.16f, 0.38f);

    private Simulation _sim = null!;
    private EntityView _things = null!;
    private PipeView _pipes = null!;
    private BeltView _belts = null!;
    private Pointer _pointer = null!;
    private readonly Node3D _ghost = new() { Name = "Ghost" }, _marks = new() { Name = "Marks" };
    private readonly Dictionary<Color, StandardMaterial3D> _paints = new();
    private static ArrayMesh? _arrow, _ball, _plate, _frame;
    private object? _shown, _marked;
    private long _checkedAt;
    private bool _turnedByHand, _idle, _goesOn;
    private Int3? _from;
    private Entity? _source;
    private string _good = "";

    /// <summary>Which player builds and pays.</summary>
    public int Player { get; set; }
    public BuildTool Tool { get; private set; }
    /// <summary>What is being built, if <see cref="Tool"/> says so.</summary>
    public BuildDef? Def { get; private set; }
    /// <summary>Quarter turns clockwise, for what is being built.</summary>
    public int Quarters { get; private set; }
    /// <summary>The level it stays on; null to follow what the mouse meets.</summary>
    public int? Level { get; private set; }
    /// <summary>The cell it is about; null if the mouse points nowhere.</summary>
    public Int3? Cell { get; private set; }
    /// <summary>Of a line of pipe or belt: where it begins.</summary>
    public Int3? From => Tool == BuildTool.Build ? _from : null;
    /// <summary>What a click would come to.</summary>
    public BuildCheck? Check { get; private set; }
    /// <summary>Words beside the mouse, bbcode; empty for none.</summary>
    public string Text { get; private set; } = "";
    /// <summary>Words for the ends of the machine on show.</summary>
    public List<Tag> Tags { get; } = new();
    /// <summary>What a thing is called on the screen.</summary>
    public Func<string, string> TitleOf { get; set; } = n => n.Replace('_', ' ');

    /// <summary>Something was done, or could not be: a line to show.</summary>
    public event Action<string>? Said;

    public static BuildCursor Create(Simulation sim, EntityView things, PipeView pipes, BeltView belts, Pointer pointer)
    {
        var cursor = new BuildCursor { Name = "BuildCursor", _sim = sim, _things = things, _pipes = pipes, _belts = belts, _pointer = pointer };
        cursor.AddChild(cursor._ghost);
        cursor.AddChild(cursor._marks);
        IsoCamera.IgnoreHeight(cursor);
        return cursor;
    }

    // ---- what is in the hand ----

    public void Choose(string def)
    {
        Drop();
        Def = _sim.Building.DefOf(def);
        Tool = Def == null ? BuildTool.None : BuildTool.Build;
        _turnedByHand = false;
    }

    public void ChooseTakeDown()
    {
        Drop();
        Tool = BuildTool.TakeDown;
    }

    /// <summary>The next click links this thing to another.</summary>
    public void ChoosePoint(Entity from)
    {
        Drop();
        (Tool, _source) = (BuildTool.Point, from);
    }

    /// <summary>The next click says where these goods are to be brought from here, for good.</summary>
    public void ChooseHaul(Entity from, string good)
    {
        Drop();
        (Tool, _source, _good) = (BuildTool.Haul, from, good);
    }

    private void Drop()
    {
        (Tool, Def, _from, _source, Check, Text) = (BuildTool.None, null, null, null, null, "");
        Level = null;
        _shown = null;
        Clear(_ghost);
    }

    /// <summary>One step back: from the line that was begun, then from the tool. False if there was nothing.</summary>
    public bool Cancel()
    {
        if (Tool == BuildTool.None) return false;
        if (_from != null && Tool == BuildTool.Build) _from = null;
        else Drop();
        return true;
    }

    public void Turn(int quarters)
    {
        Quarters = (Quarters + quarters) & 3;
        _turnedByHand = true;
    }

    /// <summary>Stays on a level from now on, that much above or below where it is.</summary>
    public void Raise(int by) => Level = Math.Clamp((Level ?? Cell?.Y ?? 1) + by, -8, 60);

    /// <summary>Follows again what the mouse meets.</summary>
    public void FollowGround() => Level = null;

    // ---- where ----

    /// <summary>Of something larger than a cell, how far its lowest corner is from the cell pointed at.</summary>
    public Int3 Hold(string def, int rotation)
    {
        var size = _sim.Building.SizeOf(def, rotation);
        return new((size.X - 1) / 2, 0, (size.Z - 1) / 2);
    }

    /// <summary>What the mouse is on, of all that can be built: an entity, a pipe or a belt; nearest first.</summary>
    public BuiltThing? Under()
    {
        float reach = Pointer.Sight(_sim.World, Cutaway.None, _pointer.From, _pointer.Along) + 0.3f;
        var pipe = _pipes.Pick(_pointer.From, _pointer.Along, reach, out float pipeAt);
        var belt = _belts.Pick(_pointer.From, _pointer.Along, reach, out float beltAt);
        var thing = _things.Pick(_pointer.From, _pointer.Along, out float thingAt);
        if (thing != null && _sim.Building.ThingOf(thing) == null) thing = null;
        // Of a pipe inside a machine the machine is meant.
        if (thing != null && thingAt <= Math.Min(pipe == null ? float.MaxValue : pipeAt + 0.6f, belt == null ? float.MaxValue : beltAt)) return _sim.Building.ThingOf(thing);
        if (belt is { } b && (pipe == null || beltAt < pipeAt)) return _sim.Building.At(b).FirstOrDefault(t => t.Def.Form == BuildForm.Belt);
        if (pipe is { } p)
        {
            var kinds = _sim.Networks.Catalog;
            return _sim.Building.At(p.Cell).FirstOrDefault(t => t.Def.Form == BuildForm.Pipe && kinds.RootOf(kinds.KindId(t.Def.Thing)) == kinds.RootOf(p.Kind));
        }
        return null;
    }

    private Int3? Find()
    {
        Vector3 from = _pointer.From, along = _pointer.Along;
        if (Level is { } level)
        {
            if (Mathf.Abs(along.Y) < 0.001f) return null;
            var on = from + along * ((level - from.Y) / along.Y);
            return new(Mathf.FloorToInt(on.X), level, Mathf.FloorToInt(on.Z));
        }
        if (_things.Pick(from, along, out float far) is { } thing && thing.Placement == EntityPlacement.Cells)
        {
            var at = from + along * far;
            var (low, size) = (thing.Cell, thing.Size);
            // Its top counts from a little below the edge on, for few models reach up to it.
            if (at.Y < low.Y + size.Y - 0.35f)
                for (float back = 0.05f; back < 1.4f; back += 0.1f)
                {
                    var p = at - along * back;
                    var cell = new Int3(Mathf.FloorToInt(p.X), Mathf.Min(Mathf.FloorToInt(p.Y), low.Y + size.Y - 1), Mathf.FloorToInt(p.Z));
                    if (!Inside(cell)) return cell;
                }
            return new(Math.Clamp(Mathf.FloorToInt(at.X), low.X, low.X + size.X - 1), low.Y + size.Y, Math.Clamp(Mathf.FloorToInt(at.Z), low.Z, low.Z + size.Z - 1));
            bool Inside(Int3 c) => c.X >= low.X && c.X < low.X + size.X && c.Z >= low.Z && c.Z < low.Z + size.Z && c.Y >= low.Y && c.Y < low.Y + size.Y;
        }
        // A line of pipe goes on from the pipe pointed at; a gauge may sit on one.
        if (Def is { Form: BuildForm.Pipe } || (Def != null && _sim.Machines.DefOf(Def.Thing)?.Reads != null))
            if (_pipes.Pick(from, along, Pointer.Sight(_sim.World, Cutaway.None, from, along) + 0.3f, out _) is { } pipe) return pipe.Cell;
        return _pointer.Cell;
    }

    /// <summary>How far from the mouse, as one sees it, a place may be that something with <see cref="BuildDef.OnlyThere"/> goes to by itself, in metres.</summary>
    private const float Near = 1.75f;

    private object? _settledFor;
    private long _settledAt;
    private Int3 _settled;

    /// <summary>
    /// The cell that is meant by pointing at one with this in hand. What belongs on something goes on top of that, if that is what is pointed at, or if it is near and the thing is of no use
    /// elsewhere: the surface of a pond and not its bed. What is larger than a cell and does not fit as it is held goes where it does and still covers the cell pointed at.
    /// </summary>
    private Int3 Settle(BuildDef def, Int3 cell)
    {
        var size = _sim.Building.SizeOf(def.Name, Quarters);
        if (def.Form != BuildForm.Stands || def.SitsOn.Count == 0 && size.X == 1 && size.Z == 1) return cell;
        var spot = Mathf.Abs(_pointer.Along.Y) < 0.001f ? _pointer.From : _pointer.From + _pointer.Along * ((cell.Y - _pointer.From.Y) / _pointer.Along.Y);
        var under = _things.Pick(_pointer.From, _pointer.Along);
        var key = (def.Name, cell, Quarters, Level, under?.Id, Mathf.FloorToInt(spot.X * 2), Mathf.FloorToInt(spot.Z * 2));
        if (key.Equals(_settledFor) && _sim.Tick - _settledAt is >= 0 and < 20) return _settled;
        (_settledFor, _settledAt) = (key, _sim.Tick);

        var hold = Hold(def.Name, Quarters);
        var places = Seats(def, cell, size, under);
        bool seated = places.Count > 0;
        places.Add(cell - hold);
        if (!def.OnlyThere)
            places.AddRange(Enumerable.Range(0, size.X * size.Z).Select(i => cell - new Int3(i % size.X, 0, i / size.X)).Where(p => p != cell - hold).OrderBy(p => Off(p, size)));
        foreach (var place in places)
            if (_sim.Building.Check(new BuildOrder(new BuildItem(def.Name, place, Quarters)) { Player = Player }).Why[0].IsNone) return _settled = place + hold;
        // Nothing fits: then it is told what is wrong with the place it belongs in.
        return _settled = seated ? places[0] + hold : cell;
    }

    /// <summary>The places around a cell that something belongs in, nearest to the mouse first; those that cover one machine before those between two.</summary>
    private List<Int3> Seats(BuildDef def, Int3 cell, Int3 size, Entity? under)
    {
        var found = new List<(Int3 Place, int On, float Off)>();
        if (def.SitsOn.Count == 0) return new();
        for (int y = Level ?? cell.Y - 2; y <= (Level ?? cell.Y + 3); y++)
        for (int x = cell.X - 3; x <= cell.X + 3; x++)
        for (int z = cell.Z - 3; z <= cell.Z + 3; z++)
        {
            var place = new Int3(x, y, z);
            float off = Off(place, size);
            var on = new HashSet<int>();
            for (int i = 0; i < size.X * size.Z; i++)
                foreach (var e in _sim.Entities.At(place + new Int3(i % size.X, -1, i / size.X))) on.Add(e.Id);
            bool covers = y == cell.Y && cell.X >= x && cell.X < x + size.X && cell.Z >= z && cell.Z < z + size.Z;
            if (!covers && !(under != null && on.Contains(under.Id)) && !(def.OnlyThere && off < Near)) continue;
            if (_sim.Building.Sits(def.Name, place, Quarters)) found.Add((place, Math.Max(1, on.Count), off));
        }
        return found.OrderBy(f => f.On).ThenBy(f => f.Off).Take(12).Select(f => f.Place).ToList();
    }

    /// <summary>How far the middle of a place is from where the mouse points, as one sees it.</summary>
    private float Off(Int3 place, Int3 size)
    {
        var to = new Vector3(place.X + size.X / 2f, place.Y, place.Z + size.Z / 2f) - _pointer.From;
        return (to - _pointer.Along * to.Dot(_pointer.Along)).Length();
    }

    // ---- every frame ----

    /// <summary>Looks where the mouse is and shows what a click would do there. <paramref name="idle"/>: the mouse is over something else.</summary>
    public void Point(bool idle)
    {
        Tags.Clear();
        Text = "";
        _idle = idle;
        Cell = idle ? null : Find();
        _things.HighlightColor = new Color(1f, 0.86f, 0.35f);
        int? outlined = null;
        switch (Tool)
        {
            case BuildTool.Build: PointBuild(); break;
            case BuildTool.TakeDown: outlined = PointTakeDown(idle); break;
            case BuildTool.Point or BuildTool.Haul: outlined = PointLink(idle); break;
            default:
                Show(null, () => { });
                var under = idle ? null : _pointer.Person != null ? null : Under();
                outlined = under?.Entity?.Id;
                if (under?.Entity is { } e) Mark((e.Id, _sim.Tick / 30), _sim.Building.Connections(under.Def.Name, under.Item.Cell, under.Item.Rotation), false);
                else Mark(null, Array.Empty<BuildConnection>(), false);
                break;
        }
        _things.Highlight = outlined;
    }

    private bool IsLine => Def is { Form: BuildForm.Pipe or BuildForm.Block or BuildForm.Slab or BuildForm.Floor } or { Form: BuildForm.Belt, Way: BeltWay.Ahead, Splits: false };

    private void PointBuild()
    {
        if (Cell is not { } cell || Def is not { } def)
        {
            Check = null;
            Show(null, () => { });
            Mark(null, Array.Empty<BuildConnection>(), false);
            return;
        }
        if (_sim.Machines.DefOf(def.Thing)?.Reads != null && !_turnedByHand && !_sim.Building.Connections(def.Name, cell, Quarters).Any(c => c.Joined))
            for (int r = 0; r < 4; r++) // a gauge turns by itself to what there is to read
                if (_sim.Building.Connections(def.Name, cell, r).Any(c => c.Joined)) { Quarters = r; break; }
        Cell = cell = Settle(def, cell);

        IReadOnlyList<BuildItem> items;
        string? cannot = null;
        _goesOn = false;
        if (IsLine && _from is { } start)
        {
            items = Array.Empty<BuildItem>();
            try { items = Items(def, start, cell); }
            catch (ArgumentException) { cannot = def.Form == BuildForm.Belt ? "too steep: a slope needs a cell for each metre" : "too long: lay it in two pieces"; }
        }
        else items = new[] { new BuildItem(def.Name, cell - Hold(def.Name, Quarters), Quarters) };

        var key = (def.Name, cell, Quarters, _from, cannot);
        if (!key.Equals(_shown) || _sim.Tick - _checkedAt >= 20 || _sim.Tick < _checkedAt)
        {
            _checkedAt = _sim.Tick;
            Check = items.Count == 0 ? null : _sim.Building.Check(new BuildOrder(items) { Player = Player, GoesOn = _goesOn });
            _shown = null;
        }
        Show(key, () => Draw(def, items));
        if (def.Form == BuildForm.Stands) Mark((key, _sim.Tick / 30), _sim.Building.Connections(def.Name, items[0].Cell, Quarters), true);
        else Mark(null, Array.Empty<BuildConnection>(), false);

        int fresh = items.Count - (_goesOn ? 1 : 0);
        string size = fresh > 1 ? $"{fresh} x {TitleOf(def.Name)}" : TitleOf(def.Name);
        Text = $"[b]{size}[/b]" + (Check is { } c ? "  " + Price(c.Cost.Count > 0 ? c.Cost : def.Cost.Select(g => g with { Count = g.Count * items.Count }).ToArray()) : "");
        if (cannot != null) Text += "\n" + Tint(Bad, cannot);
        else if (Check is { Ok: false } not) Text += "\n" + Tint(Bad, Refusal(not) is var why ? char.ToUpperInvariant(why[0]) + why[1..] : "");
        else if (items.Count == 0) Text += "\n" + Tint(new(0.7f, 0.72f, 0.78f), "point at where it goes");
        else if (Loose(items) is { } loose) Text += "\n" + Tint(new(1f, 0.82f, 0.40f), loose);
        if (Level is { } level) Text += "\n" + Tint(new(0.7f, 0.72f, 0.78f), $"level {level}");
    }

    private IReadOnlyList<BuildItem> Items(BuildDef def, Int3 from, Int3 to)
    {
        var list = def.Form == BuildForm.Belt
            ? _sim.Building.BeltLine(def.Name, from, to, _sim.Building.Defs.FirstOrDefault(d => d.Form == BuildForm.Belt && d.Thing == def.Thing && d.Way == (to.Y > from.Y ? BeltWay.Up : BeltWay.Down))?.Name, Quarters)
            : _sim.Building.Line(def.Name, from, to, Quarters);
        // It goes on from a piece that is there already; the end of a belt is turned to where the line goes.
        if (def.Form == BuildForm.Belt && _sim.Belts.TryGet(from, out _))
        {
            if (list.Count < 2) return Array.Empty<BuildItem>();
            if (list[0].Def != def.Name) throw new ArgumentException("The first slope would have to be where there is a belt already");
            _goesOn = true;
            return list;
        }
        bool there = def.Form == BuildForm.Pipe && _sim.Networks.TryGetSegment(from, _sim.Networks.Catalog.KindId(def.Thing), out _);
        return there ? list.Skip(1).ToArray() : list;
    }

    /// <summary>What stands where something of an order cannot go for lack of room, if it was built.</summary>
    public string? InTheWay(BuildCheck check)
    {
        for (int i = 0; i < check.Items.Count; i++)
        {
            if (check.Why[i] != BuildReason.NoSpace && check.Why[i] != BuildReason.EntityInTheWay) continue;
            var item = check.Items[i];
            var size = _sim.Building.SizeOf(item.Def, item.Rotation);
            for (int x = 0; x < size.X; x++)
            for (int y = 0; y < size.Y; y++)
            for (int z = 0; z < size.Z; z++)
                foreach (var thing in _sim.Building.At(item.Cell + new Int3(x, y, z)))
                    if (thing.Def.Form is BuildForm.Stands or BuildForm.Pipe or BuildForm.Belt) return "the " + TitleOf(thing.Def.Name);
        }
        return null;
    }

    private string? Loose(IReadOnlyList<BuildItem> items)
    {
        if (items.Count != 1 || Def!.Form != BuildForm.Stands) return null;
        var ends = _sim.Building.Connections(Def.Name, items[0].Cell, Quarters);
        if (_sim.Machines.DefOf(Def.Thing)?.Reads != null) return ends.Any(c => c.Joined) ? null : "nothing to read here";
        int open = ends.Where(c => !c.World).GroupBy(c => (c.Cell, c.Kind)).Count(g => g.All(c => !c.Joined));
        return open == 0 ? null : open == 1 ? "one end is still open" : $"{open} ends are still open";
    }

    private int? PointTakeDown(bool idle)
    {
        Mark(null, Array.Empty<BuildConnection>(), false);
        var things = idle ? Array.Empty<BuiltThing>() : Marked();
        Check = things.Count == 0 ? null : _sim.Building.CheckTakeDown(things, Player);
        var box = _from is { } a && Cell is { } b && a != b ? (Low(a, b), High(a, b)) : default((Int3, Int3)?);
        Show((things.Count, things.Count > 0 ? things[0].Item : null, box, "down"), () =>
        {
            if (box is var (low, high)) Box(new(low.X, low.Y, low.Z), new(high.X + 1, high.Y + 0.15f, high.Z + 1), Gone);
            foreach (var t in things)
                if (t.Entity == null) Box(new Vector3(t.Item.Cell.X, t.Item.Cell.Y, t.Item.Cell.Z) + Vector3.One * 0.12f, new Vector3(t.Item.Cell.X, t.Item.Cell.Y, t.Item.Cell.Z) + Vector3.One * 0.88f, Gone);
        });
        Text = "[b]Take down[/b]" + (things.Count == 0 ? "" : things.Count == 1 ? $" {TitleOf(things[0].Def.Name)}" : $" {things.Count} things") + (Check is { Ok: true, Cost.Count: > 0 } c ? $"\n{Tint(Good, "+ " + Price(c.Cost))}" : Check is { Ok: false } not ? "\n" + Tint(Bad, Why(not)) : "");
        _things.HighlightColor = new Color(1f, 0.35f, 0.25f);
        return things.Count == 1 ? things[0].Entity?.Id : null;
    }

    private static Int3 Low(Int3 a, Int3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    private static Int3 High(Int3 a, Int3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

    /// <summary>What would be taken down: what the mouse is on, or everything over the ground it was drawn across.</summary>
    private IReadOnlyList<BuiltThing> Marked()
    {
        if (_from is not { } a || Cell is not { } b || a == b) return Under() is { } one ? new[] { one } : Array.Empty<BuiltThing>();
        var (low, high) = (Low(a, b), High(a, b));
        var found = new List<BuiltThing>();
        var ids = new HashSet<int>();
        for (int x = low.X; x <= high.X; x++)
        for (int z = low.Z; z <= high.Z; z++)
        for (int y = low.Y - 1; y <= high.Y + 6; y++)
            foreach (var t in _sim.Building.At(new(x, y, z)))
                if (t.Def.Form is BuildForm.Stands or BuildForm.Pipe or BuildForm.Belt && (t.Entity is not { } e || ids.Add(e.Id))) found.Add(t);
        if (found.Count == 0) return found;
        // What has to stay is left out, unless it is all there is.
        var why = _sim.Building.CheckTakeDown(found, Player).Why;
        var may = found.Where((_, i) => why[i].IsNone).ToList();
        return may.Count > 0 ? may : found;
    }

    private int? PointLink(bool idle)
    {
        Show(null, () => { });
        Mark(null, Array.Empty<BuildConnection>(), false);
        if (_source is not { Alive: true } source) { Drop(); return null; }
        var target = idle ? null : _things.Pick(_pointer.From, _pointer.Along);
        bool ok = target != null && (Tool == BuildTool.Point ? _sim.Machines.WhyNotPoint(source, target).IsNone : MayHaul(source, target));
        _things.HighlightColor = ok ? new Color(0.40f, 1f, 0.55f) : new Color(1f, 0.35f, 0.25f);
        string what = Tool == BuildTool.Point ? $"[b]{NameOf(source)}[/b]: point it at " + (_sim.Machines.DefOf(source.Def.Name)?.Regulates == true ? "a gauge and at what it sets" : "what it sets") : $"[b]Bring {_good}[/b] from {NameOf(source)} to ...";
        Text = what + (target == null || target == source ? "" : ok ? "\n" + Tint(Good, NameOf(target)) : "\n" + Tint(Bad, $"not {NameOf(target)}"));
        return target != source ? target?.Id : null;
    }

    private bool MayHaul(Entity from, Entity to) => from != to && _sim.Machines.RoomFor(to, _sim.World.EntityDefs[_good]) > 0;

    /// <summary>The thing something is linked from while pointing, for the line to the mouse.</summary>
    public Entity? Source => Tool is BuildTool.Point or BuildTool.Haul && _source is { Alive: true } ? _source : null;

    private string NameOf(Entity e) => e.Get(InstrumentKeys.Name).AsText is { Length: > 0 } name ? name.Replace('_', ' ') : TitleOf(e.Def.Name);

    // ---- clicks ----

    /// <summary>The button went down. Returns true if the click was for the cursor.</summary>
    public bool Press()
    {
        switch (Tool)
        {
            case BuildTool.Build:
                if (Cell is not { } cell || Def is not { } def) return true;
                if (IsLine && _from == null)
                {
                    _from = cell;
                    return true;
                }
                if (Check is not { } check) return true;
                var done = _sim.Building.Build(new BuildOrder(check.Items) { Player = Player, GoesOn = _goesOn });
                if (!done.Ok) Said?.Invoke($"{TitleOf(def.Name)}: {Refusal(done)}.");
                else if (_from != null) _from = cell; // and on from there
                _shown = null;
                return true;
            case BuildTool.TakeDown:
                _from = Cell;
                return true;
            case BuildTool.Point or BuildTool.Haul:
                if (_source is not { } source || _things.Pick(_pointer.From, _pointer.Along) is not { } target) return true;
                if (Tool == BuildTool.Point) Link(source, target);
                else if (!MayHaul(source, target)) Said?.Invoke($"{NameOf(target)} takes no {_good}.");
                else
                {
                    bool box = _sim.Machines.DefOf(target.Def.Name) is { Recipes.Count: 0, Outlet: null };
                    if (!_sim.Crew.Hauls.Any(h => h.Player == Player && h.Good == _good && h.From.EntityId == source.Id && h.To.EntityId == target.Id))
                        _sim.Crew.Add(_sim.World.EntityDefs[_good], box ? 0 : 4, source, target, 1, Player, keep: true);
                    Said?.Invoke($"{_good} will be brought from {NameOf(source)} to {NameOf(target)}.");
                    Drop();
                }
                return true;
            default:
                return false;
        }
    }

    private void Link(Entity source, Entity target)
    {
        if (_sim.Machines.Point(source, target) is { IsNone: false }) { Said?.Invoke($"The {TitleOf(source.Def.Name)} can do nothing with {NameOf(target)}."); return; }
        bool gauge = _sim.Machines.DefOf(target.Def.Name)?.Reads != null;
        Said?.Invoke(gauge ? $"It goes by {NameOf(target)}." : $"It sets {NameOf(target)}.");
        // A regulator wants two things; whichever is missing comes next.
        bool more = _sim.Machines.DefOf(source.Def.Name)?.Regulates == true && (source.Get(InstrumentKeys.Gauge).AsText.Length == 0 || source.Get(InstrumentKeys.Sets).AsText.Length == 0);
        if (!more) Drop();
    }

    /// <summary>The button went up: what was marked to be taken down goes.</summary>
    public void Release()
    {
        if (Tool != BuildTool.TakeDown || _from == null) return;
        // Let go of over a panel: whoever draws there has thought better of it, and does not mean what is behind it.
        var things = _idle ? Array.Empty<BuiltThing>() : Marked();
        _from = null;
        _shown = null;
        if (things.Count == 0) return;
        var done = _sim.Building.TakeDown(things, Player);
        Said?.Invoke(done.Ok ? $"Taken down: {(things.Count == 1 ? TitleOf(things[0].Def.Name) : things.Count + " things")}." : $"That stays: {Why(done)}.");
    }

    public void Undo()
    {
        _shown = null;
        if (_sim.Building.UndoCount(Player) == 0) Said?.Invoke("Nothing to undo.");
        else if (_sim.Building.Undo(Player) is { IsNone: false } not) Said?.Invoke($"That cannot be undone: {Why(not)}.");
    }

    // ---- words ----

    private static string Tint(Color color, string text) => $"[color=#{new Color(color, 1).Lightened(0.15f).ToHtml(false)}]{text}[/color]";
    private static string Price(IReadOnlyList<GoodsAmount> cost) => string.Join(", ", cost.Select(c => $"{c.Count} {c.Good}"));

    /// <summary>Why an order cannot be carried out, with what is in the way or where the thing belongs, and what to do about it.</summary>
    public string Refusal(BuildCheck check)
    {
        int first = Enumerable.Range(0, check.Items.Count).FirstOrDefault(i => !check.Why[i].IsNone, -1);
        if (first >= 0 && _sim.Building.DefOf(check.Items[first].Def) is { SitsOn.Count: > 0 } def)
        {
            if (check.First == BuildReason.NotOnItsPlace) return $"put it {PlaceOf(def)}";
            if (check.First == BuildReason.Unsupported) return $"put it {PlaceOf(def)}, or on the ground";
        }
        return (check.First == BuildReason.NoSpace || check.First == BuildReason.EntityInTheWay) && InTheWay(check) is { } there ? $"{there} is there already: take it down or choose another place" : Why(check);
    }

    /// <summary>"on top of a boiler or a steam pipe", "on the water".</summary>
    private string PlaceOf(BuildDef def)
    {
        bool Lies(string name) => !_sim.World.EntityDefs.TryGet(name, out _) && !_sim.Networks.Catalog.TryKindId(name, out _);
        var names = def.SitsOn.Select(n => (Lies(n) ? "the " : "aeiou".Contains(TitleOf(n)[0]) ? "an " : "a ") + TitleOf(n)).ToList();
        return (def.SitsOn.All(Lies) ? "on " : "on top of ") + (names.Count == 1 ? names[0] : string.Join(", ", names.SkipLast(1)) + " or " + names[^1]);
    }

    public static string Why(BuildCheck check) => check.First == BuildReason.TooExpensive && check.Missing.Count > 0 ? $"{Price(check.Missing)} missing: what you take down gives some back" : Why(check.First);

    public static string Why(Reason reason) => reason switch
    {
        _ when reason == BuildReason.NoSpace => "there is no room: choose a free place", _ when reason == BuildReason.Unsupported => "all of it needs firm ground or a machine under it",
        _ when reason == BuildReason.AgentInTheWay => "somebody stands there: wait until they have gone, or send them away", _ when reason == BuildReason.EntityInTheWay => "something stands there: take it away or choose another place",
        _ when reason == BuildReason.FillInTheWay => "water or snow lies there: choose a dry place", _ when reason == BuildReason.OutOfBounds => "that is outside the yard: stay inside it",
        _ when reason == BuildReason.NotConnected => "it joins nothing: put it at the end of a pipe", _ when reason == BuildReason.MoverInTheWay => "a vehicle is there: wait until it has gone by",
        _ when reason == BuildReason.NotOnItsPlace => "it does nothing there: put it on top of what it works on", _ when reason == BuildReason.TooExpensive => "there is not enough to pay for it: what you take down gives some back", _ => reason.ToString() is { Length: > 0 } s ? reason.Name ?? s : "no",
    };

    // ---- the preview ----

    private static void Clear(Node3D node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void Show(object? key, Action draw)
    {
        if (key != null && key.Equals(_shown) || key == null && _shown == null && _ghost.GetChildCount() == 0) return;
        _shown = key;
        Clear(_ghost);
        if (key != null) draw();
    }

    private StandardMaterial3D Paint(Color color)
    {
        if (_paints.TryGetValue(color, out var paint)) return paint;
        return _paints[color] = new StandardMaterial3D
        {
            AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.8f, EmissionEnabled = true, Emission = new Color(color, 1), EmissionEnergyMultiplier = 0.25f,
        };
    }

    private MeshInstance3D Put(Node3D parent, Mesh mesh, Transform3D place, Color color)
    {
        var node = new MeshInstance3D { Mesh = mesh, Transform = place, MaterialOverride = Paint(color), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(node);
        return node;
    }

    private void Box(Vector3 low, Vector3 high, Color color) => Put(_ghost, new BoxMesh { Size = high - low }, new(Basis.Identity, (low + high) / 2), color);

    private void Draw(BuildDef def, IReadOnlyList<BuildItem> items)
    {
        bool Fits(int i) => Check is { } c && (c.Ok || i < c.Why.Count && c.Why[i].IsNone && c.First != BuildReason.TooExpensive);
        var cells = items.Select(i => i.Cell).ToHashSet();
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var color = Fits(i) ? Good : Bad;
            var size = _sim.Building.SizeOf(def.Name, item.Rotation);
            var low = new Vector3(item.Cell.X, item.Cell.Y, item.Cell.Z);
            var middle = low + Vector3.One * 0.5f;
            switch (def.Form)
            {
                case BuildForm.Stands:
                    Thing(def, item, color);
                    break;
                case BuildForm.Pipe:
                {
                    var look = PipeView.LookOf(def.Thing);
                    ushort kind = _sim.Networks.Catalog.KindId(def.Thing);
                    int arms = 0;
                    foreach (var (side, way, _) in PipeView.Ways)
                    {
                        if (!cells.Contains(item.Cell + way) && !_sim.Networks.TryGetSegment(item.Cell + way, kind, out _)) continue;
                        arms++;
                        Put(_ghost, new CylinderMesh { TopRadius = Mathf.Max(look.Radius, 0.07f), BottomRadius = Mathf.Max(look.Radius, 0.07f), Height = 0.5f, RadialSegments = 12, Rings = 1 },
                            BeltView.Along(middle, middle + new Vector3(way.X, way.Y, way.Z) * 0.5f, 0).ScaledLocal(new(1, 1, 2)) * new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), Vector3.Zero), color);
                    }
                    Put(_ghost, new SphereMesh { Radius = Mathf.Max(look.Radius, 0.07f) * (arms == 0 ? 1.5f : 1.1f), Height = Mathf.Max(look.Radius, 0.07f) * (arms == 0 ? 3f : 2.2f) }, new(Basis.Identity, middle), color);
                    break;
                }
                case BuildForm.Belt:
                {
                    var b = new ModelBuilder();
                    BeltView.Strip(b, 1);
                    var strip = b.Build("strip");
                    var ahead = Turning.Ahead(item.Rotation);
                    var way = new Vector3(ahead.X, def.Way == BeltWay.Up || _sim.Building.DefOf(item.Def)?.Way == BeltWay.Up ? 0.9f : _sim.Building.DefOf(item.Def)?.Way == BeltWay.Down ? -0.9f : 0, ahead.Z);
                    var at = low + new Vector3(0.5f, BeltView.Top + way.Y * 0.5f, 0.5f);
                    if (def.Way is BeltWay.Lift or BeltWay.Drop) (way, at) = (Vector3.Up, middle);
                    Put(_ghost, strip.Mesh, BeltView.Along(at - way / 2, at + way / 2, 0), color);
                    strip.Free();
                    if (def.Way == BeltWay.Lift) way = new(ahead.X, 0, ahead.Z);
                    Put(_ghost, Arrow, new(new Basis(new Quaternion(Vector3.Up, way.Normalized() is var n && n.Dot(Vector3.Up) < -0.999f ? Vector3.Right : n)), at + Vector3.Up * 0.12f), new Color(color, 0.9f));
                    break;
                }
                default:
                    Box(low + Vector3.One * 0.02f, low + new Vector3(size.X, def.Form == BuildForm.Slab ? 0.5f : def.Form == BuildForm.Floor ? 0.1f : size.Y, size.Z) - Vector3.One * 0.02f, color);
                    break;
            }
            // The cells it takes, and a line down to the ground if it hangs in the air.
            if (i == 0 || i == items.Count - 1)
            {
                float ground = Ground(item.Cell);
                Box(new(low.X + 0.03f, ground + 0.01f, low.Z + 0.03f), new(low.X + size.X - 0.03f, ground + 0.035f, low.Z + size.Z - 0.03f), new Color(color, 0.30f));
                if (low.Y - ground > 0.4f) Box(new(middle.X - 0.02f, ground, middle.Z - 0.02f), new(middle.X + 0.02f, low.Y, middle.Z + 0.02f), new Color(color, 0.8f));
            }
        }
    }

    /// <summary>The top of what is full below a cell, no farther down than one would look.</summary>
    private float Ground(Int3 cell)
    {
        for (int y = cell.Y; y > cell.Y - 24; y--)
            if (_sim.World.IsFullSolid(cell with { Y = y - 1 })) return y;
        return cell.Y;
    }

    private void Thing(BuildDef def, BuildItem item, Color color)
    {
        var type = _sim.World.EntityDefs[def.Thing];
        var size = _sim.Building.SizeOf(def.Name, item.Rotation);
        var body = _things.Models.For(type).Build(new EntityShape(type, new(type.Size.X, type.Size.Y, type.Size.Z), type.Size.Y, _things.Models.Style, null, false, item.Rotation & 1));
        _ghost.AddChild(body);
        body.Transform = new Transform3D(new Basis(Vector3.Up, item.Rotation * Mathf.Pi / 2), new(item.Cell.X + size.X / 2f, item.Cell.Y, item.Cell.Z + size.Z / 2f)) * body.Transform;
        Dress(body);

        void Dress(Node node)
        {
            if (node is Light3D light) light.Visible = false;
            if (node is GeometryInstance3D shape) (shape.MaterialOverride, shape.CastShadow) = (Paint(color), GeometryInstance3D.ShadowCastingSetting.Off);
            foreach (var child in node.GetChildren()) Dress(child);
        }
    }

    // ---- the ends of a machine ----

    private static ArrayMesh Model(Action<ModelBuilder> make)
    {
        var b = new ModelBuilder();
        make(b);
        var node = b.Build("mark");
        var mesh = (ArrayMesh)node.Mesh;
        node.Free();
        return mesh;
    }

    /// <summary>An arrow up, 0.5 long around the origin.</summary>
    private static ArrayMesh Arrow => _arrow ??= Model(b =>
    {
        var paint = b.Paint(Colors.White);
        b.Rod(paint, new(0, -0.25f, 0), new(0, 0.04f, 0), 0.05f, 10);
        b.Add(SoftMesh.Loft(paint, new Ring[] { new(0, 0.15f, 0.15f), new(0.24f, 0.01f, 0.01f) }, 14, smoothing: 1), new(0, 0.02f, 0));
    });
    private static ArrayMesh Ball => _ball ??= Model(b => b.Add(SoftMesh.Ball(b.Paint(Colors.White), 0.10f, 0.10f, 0.10f)));
    private static ArrayMesh Plate => _plate ??= Model(b => b.Add(ModelKit.Box(b.Paint(Colors.White), new(0.80f, 0.03f, 0.80f), 0.10f, 0.01f)));
    private static ArrayMesh Frame => _frame ??= Model(b => b.Add(ModelKit.Ring(b.Paint(Colors.White), 0.27f, 0.05f)));

    /// <summary>
    /// Marks where pipes have to go: an arrow into the machine or out of it in the colour of what flows there, both ways where it may; solid where it is joined already, a
    /// pale one in a ring where it is not. A plate on the ground stands for the open world: coal, ash, smoke, a pond. One end with many sides, like that of a wire, is dotted.
    /// </summary>
    private void Mark(object? key, IReadOnlyList<BuildConnection> ends, bool words)
    {
        if (ends.Count == 0) key = null;
        bool same = Equals(key, _marked);
        if (!same)
        {
            _marked = key;
            Clear(_marks);
        }
        foreach (var end in ends.GroupBy(c => (c.Cell, c.Kind, c.World)))
        {
            bool joined = end.Any(c => c.Joined), many = end.Count() > 2;
            var color = PlantModels.ColorOf(end.First().Medium);
            foreach (var c in end)
            {
                if (many && joined && !c.Joined) continue;
                if (!same) Mark(c, color, many && !joined);
            }
            var first = end.FirstOrDefault(c => c.Joined, end.First());
            if (first.Side == NetworkSides.None && !first.World && joined) continue;
            string medium = first.Medium == "" ? first.Role == NetworkPortRole.Input ? "takes" : "puts" : first.Medium;
            if (words || !joined) Tags.Add(new(Middle(first.Beyond) + new Vector3(0, first.World ? 0.1f : 0.35f, 0), joined || first.World ? medium : $"{medium}?", color.Lightened(0.15f), 2));
        }
    }

    private static Vector3 Middle(Int3 c) => new(c.X + 0.5f, c.Y + 0.5f, c.Z + 0.5f);

    private void Mark(BuildConnection c, Color color, bool dotted)
    {
        var at = Middle(c.Beyond);
        var way = Middle(c.Cell) - at;
        if (c.World)
        {
            Put(_marks, Plate, new(Basis.Identity, at - new Vector3(0, 0.46f, 0)), new Color(color, c.Joined ? 0.75f : 0.35f));
            if (way.LengthSquared() < 0.01f) return;
        }
        if (way.LengthSquared() < 0.01f)
        {
            Put(_marks, Ball, new(Basis.Identity, at), new Color(color, c.Joined ? 1 : 0.4f));
            return;
        }
        way = way.Normalized();
        if (dotted)
        {
            Put(_marks, Ball, new(Basis.Identity, at + way * 0.25f), new Color(color, 0.6f));
            return;
        }
        var turn = new Basis(way.Dot(Vector3.Up) < -0.999f ? new Quaternion(Vector3.Right, Mathf.Pi) : new Quaternion(Vector3.Up, way));
        var back = turn * new Basis(Vector3.Right, Mathf.Pi);
        var paint = new Color(color, c.Joined ? 1 : 0.45f);
        if (c.Role == NetworkPortRole.Output) Put(_marks, Arrow, new(back, at + way * 0.1f), paint);
        else Put(_marks, Arrow, new(turn, at + way * (c.Role == NetworkPortRole.Input ? 0.1f : 0.22f)), paint);
        if (c.Role is NetworkPortRole.Through or NetworkPortRole.Storage) Put(_marks, Arrow, new(back, at - way * 0.1f), paint);
        if (!c.Joined && !c.World) Put(_marks, Frame, new(turn, at + way * 0.2f), new Color(color, 0.8f));
    }
}
