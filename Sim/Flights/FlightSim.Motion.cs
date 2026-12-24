namespace Sim;

// How a thing gets from one tick to the next. The real flight and the preview go through the very
// same Advance and React, so that they cannot come apart; only what is done about it differs.
public sealed partial class FlightSim
{
    /// <summary>A person, for something that flies: a square column this wide to either side of the middle, and this high.</summary>
    internal const long BodyHalfWidth = 3 * UnitsPerCell / 10, BodyHeight = 7 * UnitsPerCell / 4;
    /// <summary>1 m/s in units a tick: what goes up again more slowly stays lying.</summary>
    private const long RestSpeed = 60_000;

    /// <summary>
    /// Where something is and how it moves. Positions in <see cref="UnitsPerCell"/>, speeds in the
    /// same a tick. The cell is kept as well: on the border between two the position alone does not say which.
    /// </summary>
    internal struct Body
    {
        public long X, Y, Z, Vx, Vy, Vz;
        public Int3 Cell;
        public int Ticks;
        /// <summary>The quarter turn in which it stood before; -1 for none, and then its heading says how it comes to lie.</summary>
        public int From;
        public bool Spent;
        /// <summary>It has struck a piece of the building, which is still to feel it: at <see cref="Wall"/>, on the way into <see cref="Next"/>.</summary>
        public bool Waits;
        public Piece Wall;
        public Int3 Next;
        /// <summary>Whom it went through; null for nobody.</summary>
        public List<int>? Hit;

        /// <summary>Units a tick.</summary>
        public readonly double Speed => Math.Sqrt((double)Vx * Vx + (double)Vy * Vy + (double)Vz * Vz);

        public void KeepInCell()
        {
            X = Math.Clamp(X, Cell.X * UnitsPerCell, (Cell.X + 1L) * UnitsPerCell);
            Y = Math.Clamp(Y, Cell.Y * UnitsPerCell, (Cell.Y + 1L) * UnitsPerCell);
            Z = Math.Clamp(Z, Cell.Z * UnitsPerCell, (Cell.Z + 1L) * UnitsPerCell);
        }
    }

    private enum Meets : byte { Nothing, Agent, Wall, Thing, Fill, Void }

    /// <summary>What it meets on the way of one tick, at the place the body then has.</summary>
    private struct Contact
    {
        public Meets With;
        public Agent? Agent;
        public Entity? Thing;
        public Piece Piece;
        /// <summary>The axis along which it was stopped, and the cell beyond.</summary>
        public Axis Axis;
        public Int3 Next;
    }

    /// <summary>What a preview takes for gone, because the flight would have broken it.</summary>
    private sealed class Ghosts
    {
        public readonly List<Piece> Pieces = new();
        public readonly List<Entity> Things = new();
    }

    /// <summary>A part of the way of one tick, 0 to 1. Both numbers stay far below a billion.</summary>
    private readonly record struct Part(long Num, long Den)
    {
        public static readonly Part Whole = new(1, 1);
        public bool Before(Part other) => Num * other.Den < other.Num * Den;
        public long Of(long way) => way * Num / Den;
    }

    /// <summary>One tick of flight, up to the first thing met.</summary>
    private Contact Advance(ref Body b, FlightRules rules, Agent? by, Ghosts? ghosts)
    {
        if (b.Ticks < int.MaxValue) b.Ticks++;
        // Halfway between the speeds at the beginning and the end of the tick is exact for a constant pull.
        long pull = b.Spent || b.Ticks > MaxStraightTicks ? Math.Max(rules.Gravity, StandardGravity) : rules.Gravity;
        long dx = b.Vx, dy = b.Vy - pull / 2, dz = b.Vz;
        b.Vy = Math.Max(b.Vy - pull, -MaxSpeed * 60L);
        long x = b.X, y = b.Y, z = b.Z;

        var atSomeone = Part.Whole;
        var someone = b.Spent ? null : FirstAgent(b, dx, dy, dz, by, out atSomeone);

        var now = new Part(0, 1);
        while (true)
        {
            var exit = Part.Whole;
            int axis = -1;
            Crossing(x, dx, b.Cell.X, 0, ref exit, ref axis);
            Crossing(y, dy, b.Cell.Y, 1, ref exit, ref axis);
            Crossing(z, dz, b.Cell.Z, 2, ref exit, ref axis);

            // Inside the cell: down onto a half block or what fills it.
            var inside = Surface(b.Cell, y, dy, now, exit, ghosts, out var surface);
            if (someone != null && !(inside != Meets.Nothing && surface.Before(atSomeone)) && !exit.Before(atSomeone))
            {
                MoveTo(ref b, atSomeone);
                return new Contact { With = Meets.Agent, Agent = someone };
            }
            if (inside != Meets.Nothing)
            {
                MoveTo(ref b, surface);
                return new Contact { With = inside, Axis = Axis.Y, Piece = Piece.Block(b.Cell), Next = b.Cell + Int3.Down };
            }
            MoveTo(ref b, exit);
            if (axis < 0) return default;

            var next = axis switch
            {
                0 => b.Cell + new Int3(Math.Sign(dx), 0, 0),
                1 => b.Cell + new Int3(0, Math.Sign(dy), 0),
                _ => b.Cell + new Int3(0, 0, Math.Sign(dz)),
            };
            var contact = Border(b.Cell, next, y + exit.Of(dy), ghosts);
            if (contact.With != Meets.Nothing)
            {
                contact.Axis = (Axis)axis;
                contact.Next = next;
                return contact;
            }
            b.Cell = next;
            now = exit;
            if (next.Y < MaterialSim.KillY) return new Contact { With = Meets.Void };
        }

        void MoveTo(ref Body body, Part part)
        {
            (body.X, body.Y, body.Z) = (x + part.Of(dx), y + part.Of(dy), z + part.Of(dz));
            body.KeepInCell();
        }
    }

    /// <summary>When it leaves the cell along one axis, if that is before all found so far (on a tie X, then Y, then Z).</summary>
    private static void Crossing(long from, long way, int cell, int axis, ref Part first, ref int which)
    {
        if (way == 0) return;
        long border = (way > 0 ? cell + 1L : cell) * UnitsPerCell;
        var at = new Part(Math.Max(way > 0 ? border - from : from - border, 0), Math.Abs(way));
        // Exactly at the end of the tick it is still in its cell.
        if (!at.Before(first)) return;
        first = at;
        which = axis;
    }

    /// <summary>The half block and the fill of a cell: how high they reach, from the cell's bottom.</summary>
    private void Heights(Int3 cell, Ghosts? ghosts, out long slab, out long fill)
    {
        slab = _world.GetSolid(cell) != MaterialTable.Air && !IsGone(ghosts, Piece.Block(cell)) ? UnitsPerCell / 2 : 0;
        int amount = _world.GetFill(cell).Amt;
        fill = amount == 0 ? 0 : slab + (UnitsPerCell - slab) * amount / 255;
    }

    private Meets Surface(Int3 cell, long y, long dy, Part from, Part to, Ghosts? ghosts, out Part at)
    {
        at = from;
        Heights(cell, ghosts, out long slab, out long fill);
        long top = Math.Max(slab, fill);
        if (top == 0) return Meets.Nothing;
        var what = fill > 0 ? Meets.Fill : Meets.Wall;
        top += cell.Y * UnitsPerCell;
        if (y + from.Of(dy) <= top)
        {
            // In it already, as after it has bounced off it: only on the way down does that count.
            return what == Meets.Fill || dy < 0 ? what : Meets.Nothing;
        }
        if (dy >= 0 || y + to.Of(dy) > top) return Meets.Nothing;
        var reached = new Part(y - top, -dy);
        if (from.Before(reached)) at = reached;
        return what;
    }

    /// <summary>What stops it from getting out of one cell into the next.</summary>
    private Contact Border(Int3 cell, Int3 next, long y, Ghosts? ghosts)
    {
        var face = FaceRef.Between(cell, next);
        if (_world.GetFace(face.Cell, face.Axis) != MaterialTable.Air && !IsGone(ghosts, Piece.Face(face.Cell, face.Axis)))
            return new Contact { With = Meets.Wall, Piece = Piece.Face(face.Cell, face.Axis) };
        foreach (var e in _world.Entities.OnFace(face.Cell, face.Axis))
            if (Stops(e, ghosts)) return new Contact { With = Meets.Thing, Thing = e };
        if (_world.GetSolid(next) != MaterialTable.Air && !IsGone(ghosts, Piece.Block(next)))
        {
            // A half block fills the lower half: open from above, and from the side above its top.
            bool open = _world.GetShape(next) == CellShape.Slab && (next.Y < cell.Y || next.Y == cell.Y && y > next.Y * UnitsPerCell + UnitsPerCell / 2);
            if (!open) return new Contact { With = Meets.Wall, Piece = Piece.Block(next) };
        }
        foreach (var e in _world.Entities.At(next))
            if (Stops(e, ghosts)) return new Contact { With = Meets.Thing, Thing = e };
        return default;
    }

    private static bool Stops(Entity e, Ghosts? ghosts) =>
        (e.Def.StopsThrown ?? (e.Def.BlocksMovement && (e.Placement == EntityPlacement.Face || !e.Def.FaceMounted)))
        && e.Blocking && !(ghosts != null && ghosts.Things.Contains(e));

    private static bool IsGone(Ghosts? ghosts, Piece piece) => ghosts != null && ghosts.Pieces.Contains(piece);

    /// <summary>Who is the first in its way within a tick; of two at once the one with the lower id.</summary>
    private Agent? FirstAgent(in Body b, long dx, long dy, long dz, Agent? by, out Part at)
    {
        Agent? first = null;
        at = Part.Whole;
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            if (a == by || !a.Present || Math.Abs((long)a.Cell.X - b.Cell.X) > 5 || Math.Abs((long)a.Cell.Z - b.Cell.Z) > 5 || Math.Abs((long)a.Cell.Y - b.Cell.Y) > 7) continue;
            long x = Units(a.X), y = Units(a.Y), z = Units(a.Z);
            var enter = new Part(0, 1);
            var leave = Part.Whole;
            if (!Within(b.X, dx, x - BodyHalfWidth, x + BodyHalfWidth, ref enter, ref leave)
                || !Within(b.Y, dy, y, y + BodyHeight, ref enter, ref leave)
                || !Within(b.Z, dz, z - BodyHalfWidth, z + BodyHalfWidth, ref enter, ref leave)) continue;
            if (first != null && !enter.Before(at)) continue;
            if (b.Hit != null && b.Hit.Contains(a.Id)) continue;
            first = a;
            at = enter;
        }
        return first;
    }

    /// <summary>Narrows a part of the way down to where it is between two borders of one axis.</summary>
    private static bool Within(long from, long way, long low, long high, ref Part enter, ref Part leave)
    {
        if (way == 0) return from >= low && from <= high;
        long length = Math.Abs(way), near = way > 0 ? low - from : from - high, far = way > 0 ? high - from : from - low;
        if (far < 0 || near > length) return false;
        if (near > 0 && enter.Before(new Part(near, length))) enter = new Part(near, length);
        if (far < length && new Part(far, length).Before(leave)) leave = new Part(far, length);
        return !leave.Before(enter);
    }

    // ---- what comes of it ----

    private enum Outcome : byte { GoesOn, Breaks, Sticks, Lands, Lost }

    /// <summary>Turns a contact into what becomes of the thing, and gives the body its new speed.</summary>
    /// <param name="blow">Damage the piece it met is to take before it is certain how it goes on.</param>
    /// <param name="shatters">What it met breaks.</param>
    private Outcome React(ref Body b, in Contact met, Entity? thing, EntityDef def, FlightRules rules, int strength, out int blow, out bool shatters)
    {
        blow = 0;
        shatters = false;
        if (met.With == Meets.Void) return Outcome.Lost;
        if (met.With == Meets.Fill) return Outcome.Lands; // soft: nothing breaks in snow or water
        bool breaks = def.BreaksFrom is { } own && strength >= own;
        if (met.With == Meets.Agent)
        {
            (b.Hit ??= new List<int>()).Add(met.Agent!.Id);
            if (breaks) return Outcome.Breaks;
            if (rules.Pierces) return Outcome.GoesOn;
            Rebound(ref b, rules, x: true, y: false, z: true);
            return Outcome.GoesOn;
        }
        if (met.With == Meets.Thing) shatters = met.Thing!.Def.BreaksFrom is { } least && strength >= least;
        if (breaks) return Outcome.Breaks;
        if (shatters)
        {
            Slow(ref b);
            return Outcome.GoesOn;
        }
        if (met.With == Meets.Wall)
        {
            if (rules.SticksFrom is { } firm && strength >= firm && CanStick(def, thing, met, b.Cell)) return Outcome.Sticks;
            if (!b.Spent && rules.Damage > 0) blow = (int)Math.Min((long)strength * rules.Damage / 100, int.MaxValue);
        }
        return Bounce(ref b, met.Axis, rules);
    }

    /// <summary>Off a surface across an axis; on the ground it may come to rest instead.</summary>
    private static Outcome Bounce(ref Body b, Axis axis, FlightRules rules)
    {
        if (axis == Axis.Y && b.Vy <= 0 && -b.Vy * rules.Bounce / 100 < RestSpeed) return Outcome.Lands;
        Rebound(ref b, rules, axis == Axis.X, axis == Axis.Y, axis == Axis.Z);
        return Outcome.GoesOn;
    }

    private static void Rebound(ref Body b, FlightRules rules, bool x, bool y, bool z)
    {
        b.Spent = true;
        b.Vx = x ? -b.Vx * rules.Bounce / 100 : b.Vx * 7 / 10;
        b.Vy = y ? -b.Vy * rules.Bounce / 100 : b.Vy * 7 / 10;
        b.Vz = z ? -b.Vz * rules.Bounce / 100 : b.Vz * 7 / 10;
    }

    private static void Slow(ref Body b)
    {
        b.Vx /= 2;
        b.Vy /= 2;
        b.Vz /= 2;
    }

    private bool CanStick(EntityDef def, Entity? thing, in Contact met, Int3 cell)
    {
        if (!def.FaceMounted || !def.Carriable) return false;
        var (face, side) = FaceOf(met, cell);
        return _world.Entities.CanPlaceOnFace(def, face.Cell, face.Axis, side, thing);
    }

    /// <summary>The face it sits on when it stays in what it met, and on which side of it.</summary>
    private static (FaceRef Face, FaceSide Side) FaceOf(in Contact met, Int3 cell)
    {
        // The top of a half block has no face of its own: it lies on the ground of the cell.
        var face = FaceRef.Between(cell, met.Next);
        return (face, face.Cell == cell ? FaceSide.Positive : FaceSide.Negative);
    }

    // ---- the real one ----

    private void Fly(Flight flight)
    {
        ref var b = ref flight.Body;
        var thing = flight.Thing;
        var rules = RulesOf(thing.Def);
        if (b.Waits)
        {
            b.Waits = false;
            if (Has(b.Wall)) // it held
            {
                var axis = b.Next.X != b.Cell.X ? Axis.X : b.Next.Y != b.Cell.Y ? Axis.Y : Axis.Z;
                int hard = StrengthOf(thing, b);
                if (Bounce(ref b, axis, rules) == Outcome.Lands) Land(flight, hard, rules.Noise);
                else Note(new Due { Kind = FlightNewsKind.HitWall, Noise = rules.Noise }, flight, hard);
                return;
            }
            Note(new Due { Kind = FlightNewsKind.HitWall, Noise = rules.Noise }, flight, StrengthOf(thing, b));
            Slow(ref b);
        }
        var before = b.Cell;
        var met = Advance(ref b, rules, flight.By, null);
        if (b.Cell != before) Entered?.Invoke(flight, b.Cell);
        if (met.With == Meets.Nothing) return;

        int strength = StrengthOf(thing, b);
        var was = b;
        var outcome = React(ref b, met, thing, thing.Def, rules, strength, out int blow, out bool shatters);
        bool soft = met.With == Meets.Fill, hurts = !was.Spent;
        switch (met.With)
        {
            case Meets.Agent:
                Note(new Due { Kind = FlightNewsKind.HitAgent, Agent = met.Agent!.Id, Noise = rules.Noise / 2 }, flight, strength);
                _sim.StruckBy(met.Agent, strength, b.Cell, thing, flight.By, flight.Cause);
                break;
            case Meets.Thing:
                Note(new Due { Kind = shatters ? FlightNewsKind.BrokeThing : FlightNewsKind.HitThing, Struck = met.Thing!.Id, StruckType = met.Thing.Def.Name, Noise = rules.Noise }, flight, strength);
                if (shatters) Shatter(met.Thing, met.Thing.Placement == EntityPlacement.Cells ? met.Next : b.Cell);
                break;
            case Meets.Wall when outcome == Outcome.GoesOn && hurts && blow == 0:
                Note(new Due { Kind = FlightNewsKind.HitWall, Noise = rules.Noise }, flight, strength);
                break;
        }
        if (blow > 0)
        {
            _due.Enqueue(new Due { What = DueKind.Blow, Piece = met.Piece, Strength = blow, Type = "" });
            // How it goes on is known when the wall has felt it. Until then it is as fast as it was.
            b = was;
            b.Waits = true;
            b.Wall = met.Piece;
            b.Next = met.Next;
            return;
        }
        switch (outcome)
        {
            case Outcome.Breaks:
                Note(new Due { Kind = FlightNewsKind.Broke, Cell = b.Cell, Noise = met.With == Meets.Wall ? rules.Noise : 0 }, flight, strength);
                Shatter(thing, b.Cell);
                break;
            case Outcome.Sticks:
                var (face, side) = FaceOf(met, b.Cell);
                Note(new Due { Kind = FlightNewsKind.Stuck, Noise = rules.Noise }, flight, strength);
                _flights.Remove(thing.Id);
                _world.Entities.PlaceOnFace(thing, face.Cell, face.Axis, side);
                break;
            case Outcome.Lands:
                Land(flight, strength, hurts && !soft ? rules.Noise : rules.Noise / 4);
                break;
            case Outcome.Lost:
                Note(new Due { Kind = FlightNewsKind.Lost, Cell = b.Cell }, flight, strength);
                _world.Entities.Remove(thing);
                break;
        }
    }

    private bool Has(Piece piece) =>
        (piece.IsFace ? _world.GetFace(piece.Cell, piece.Axis) : _world.GetSolid(piece.Cell)) != MaterialTable.Air;

    /// <summary>Removes a thing that breaks; what was in it lies in a cell.</summary>
    private void Shatter(Entity thing, Int3 cell)
    {
        foreach (var inner in _world.Entities.ContentsOf(thing).ToArray())
            if (!PlaceNear(inner, cell, 0)) _world.Entities.Unplace(inner);
        _world.Entities.Remove(thing);
    }

    private void Land(Flight flight, int strength, double noise = 0)
    {
        ref var b = ref flight.Body;
        var thing = flight.Thing;
        var cell = Settled(b.Cell, out string? into);
        int rotation = b.From >= 0 ? b.From : Heading(b.Vx, b.Vz);
        _flights.Remove(thing.Id);
        if (PlaceNear(thing, cell, rotation)) Note(new Due { Kind = FlightNewsKind.Landed, Cell = thing.Cell, Into = into, Noise = noise }, flight, strength);
        else
        {
            // Nowhere to put it: it is left nowhere rather than lost, for the game to decide.
            _sim.RefreshFlying(thing);
            Note(new Due { Kind = FlightNewsKind.Lost, Cell = cell, Into = into, Noise = noise }, flight, strength);
        }
    }

    /// <summary>Through water it sinks to the ground.</summary>
    private Int3 Settled(Int3 cell, out string? into)
    {
        into = null;
        var (mat, amount) = _world.GetFill(cell);
        if (amount == 0) return cell;
        into = _world.Materials[mat].Name;
        while (_world.GetFill(cell) is { Amt: > 0 } fill && _world.Materials[fill.Mat].Kind == MaterialKind.Liquid && !_world.HasFloorIn(cell))
        {
            var below = cell + Int3.Down;
            if (below.Y < MaterialSim.KillY || _world.IsFullSolid(below) || _world.Entities.BlocksCellMovement(below)) break;
            cell = below;
        }
        return cell;
    }

    /// <summary>The quarter turn that has the length of a thing (its Z at rotation 0) along the way it flew.</summary>
    internal static int Heading(long vx, long vz) => Math.Abs(vx) > Math.Abs(vz) ? vx > 0 ? 1 : 3 : vz >= 0 ? 0 : 2;

    private bool PlaceNear(Entity thing, Int3 cell, int rotation)
    {
        if (FindRoom(thing.Def, thing, cell, rotation) is not { } spot) return false;
        return _world.Entities.PlaceInCells(thing, spot, rotation);
    }

    /// <summary>The cell for something that comes down in a cell: that one, or for something that blocks the way the nearest with room and nobody in it.</summary>
    private Int3? FindRoom(EntityDef def, Entity? thing, Int3 cell, int rotation)
    {
        bool bulky = def.BlocksMovement && !def.FaceMounted;
        if (!bulky && _world.Entities.CanPlaceInCells(def, cell, rotation, thing)) return cell;
        var cells = new List<Int3>();
        if (Fits(cell)) return cell;
        // It may have come down on a cell one cannot stand in; then those beside it are looked at.
        var from = Nav.IsStandable(_world, cell) ? cell : Nav.SnapToStandable(_world, cell);
        if (from is not { } start) return null;
        foreach (var spot in Nav.NearbyStandable(_world, start, 64))
            if (Fits(spot)) return spot;
        return null;

        bool Fits(Int3 at)
        {
            if (!_world.Entities.CanPlaceInCells(def, at, rotation, thing)) return false;
            if (!bulky) return true;
            cells.Clear();
            EntityStore.Footprint(def, at, rotation, cells);
            return !cells.Exists(_sim.IsBodyIn);
        }
    }

    // ---- the preview ----

    /// <summary>
    /// Where a thing would fly if it were launched now, and whom and what it would hit. Changes
    /// nothing. Everybody and everything is taken to stay where it is, so it holds as long as they do.
    /// Null if it cannot start there.
    /// </summary>
    public FlightPath? Preview(Entity thing, Vec3d from, Int3 velocity, Agent? by = null)
    {
        ArgumentNullException.ThrowIfNull(thing);
        if (!CanFly(thing)) return null;
        int rotation = thing.Placement is EntityPlacement.Cells or EntityPlacement.Face ? thing.Rotation : -1;
        return Preview(thing.Def, thing, _world.Entities.WeightOf(thing), from, velocity, rotation, by, null);
    }

    /// <summary>The same for a new thing of a type.</summary>
    public FlightPath? Preview(string type, Vec3d from, Int3 velocity, Agent? by = null)
    {
        var def = _world.EntityDefs[type];
        return def.FaceMounted && !def.Carriable ? null : Preview(def, null, def.Weight, from, velocity, -1, by, null);
    }

    private FlightPath? Preview(EntityDef def, Entity? thing, double weight, Vec3d from, Int3 velocity, int rotation, Agent? by, Func<Body, Contact, bool>? aim)
    {
        if (Start(from, velocity) is not { } b) return null;
        b.From = rotation;
        var rules = RulesOf(def);
        var ghosts = new Ghosts();
        if (thing != null) ghosts.Things.Add(thing); // it is not there any more when it flies
        var points = new List<Vec3d> { Metres(b.X, b.Y, b.Z) };
        var agents = new List<Agent>();
        Entity? struck = null;
        int firstHit = -1, firstStrength = 0;
        bool reaches = false;
        while (true)
        {
            var met = Advance(ref b, rules, by, ghosts);
            points.Add(Metres(b.X, b.Y, b.Z));
            if (firstHit < 0 && aim != null && aim(b, met)) reaches = true;
            if (met.With == Meets.Nothing) continue;
            int strength = StrengthOf(weight, b.Speed / 60_000.0);
            if (firstHit < 0)
            {
                firstHit = points.Count - 1;
                firstStrength = strength;
            }
            if (met.With == Meets.Agent) agents.Add(met.Agent!);
            if (met.With == Meets.Thing) struck ??= met.Thing;
            var was = b;
            var outcome = React(ref b, met, thing, def, rules, strength, out int blow, out bool shatters);
            if (shatters) ghosts.Things.Add(met.Thing!);
            if (blow > 0)
            {
                bool gone = _sim.WouldBreak(met.Piece, blow);
                if (gone)
                {
                    b = was;
                    Slow(ref b);
                    ghosts.Pieces.Add(met.Piece);
                    continue;
                }
                points.Add(points[^1]); // the tick in which the wall feels it
            }
            if (outcome == Outcome.GoesOn) continue;
            var cell = b.Cell;
            var end = outcome switch
            {
                Outcome.Breaks => FlightNewsKind.Broke,
                Outcome.Sticks => FlightNewsKind.Stuck,
                Outcome.Lost => FlightNewsKind.Lost,
                _ => FlightNewsKind.Landed,
            };
            if (outcome == Outcome.Lands)
            {
                cell = Settled(cell, out _);
                if (FindRoom(def, thing, cell, b.From >= 0 ? b.From : Heading(b.Vx, b.Vz)) is { } room) cell = room;
                else end = FlightNewsKind.Lost;
            }
            return new FlightPath(points, end, cell, firstHit) { Agents = agents, Struck = struck, Strength = firstStrength, Reaches = reaches };
        }
    }
}
