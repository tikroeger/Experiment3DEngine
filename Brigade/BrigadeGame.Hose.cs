using Sim;
using Sim.Rules;

namespace Brigade;

// The hose is a line of real cells from the engine's pump to the nozzle, along the way its bearer went. It is as long
// as the call says, and a door it runs through stays open: whoever takes the hose upstairs opens the house to the smoke.
public sealed partial class BrigadeGame
{
    private readonly List<Int3> _hose = new();
    private int _holder = -1, _helper = -1;
    private readonly SortedSet<int> _soaked = new();

    /// <summary>The cells the hose lies in, from the pump to the nozzle.</summary>
    public IReadOnlyList<Int3> Hose => _hose;
    public Int3 NozzleCell => _hose[^1];
    /// <summary>Who has the nozzle, or null if it lies somewhere.</summary>
    public Person? Holder { get => _holder < 0 ? null : _people[_holder]; private set => _holder = value?.Id ?? -1; }
    /// <summary>Who has been told to help with the hose.</summary>
    public Person? Helper { get => _helper < 0 ? null : _people[_helper]; private set => _helper = value?.Id ?? -1; }
    /// <summary>The second pair of hands is where it is needed: the stream is stronger and reaches farther.</summary>
    public bool Paired => Holder is { } h && Helper is { OnFeet: true } o && Near(h.Cell, o.Cell, 2);

    /// <summary>Where the water is to go; null shuts the nozzle.</summary>
    public Int3? SprayAt { get; private set; }
    /// <summary>Where it does go: the last cell before whatever is in the way. Null while there is no water.</summary>
    public Int3? SprayHits { get; private set; }
    /// <summary>Is water coming out?</summary>
    public bool Spraying => SprayHits != null;

    /// <summary>Seconds of water left in the engine, as long as there is no hydrant.</summary>
    public double Tank => Fixed.Whole(_tank.Current * 10) / 10.0;
    public bool OnHydrant { get; private set; }
    /// <summary>Fires put out with the hose.</summary>
    public int PutOut { get; private set; }
    /// <summary>Cells of floor in the house that have been under water.</summary>
    public int Soaked => _soaked.Count;

    private Stat _tank = null!;

    private void SetUpHose()
    {
        _hose.Add(Pump);
        _tank = Rules.Stats.DefinePool(RuleOwner.Game, "tank", Fixed.Of(Call.Tank));
    }

    /// <summary>Metres of hose that lie on the ground, from pump to nozzle.</summary>
    public double HoseUsed => LengthTo(_hose.Count - 1) / 10.0;

    /// <summary>In tenths of a metre, up to a place in the line.</summary>
    private int LengthTo(int index)
    {
        int length = 0;
        for (int i = 1; i <= index; i++) length += Tenths(_hose[i - 1], _hose[i]);
        return length;
    }

    private static int Tenths(Int3 a, Int3 b) => a.X != b.X && a.Z != b.Z ? 14 : 10;

    private bool HoseReaches(Int3 next) => PlaceOn(next) is var at && LengthTo(at) + Tenths(_hose[at], next) <= Call.Hose * 10;

    /// <summary>From where in the line the hose goes on to a cell: as early as possible, since it is pulled tight.</summary>
    private int PlaceOn(Int3 next)
    {
        for (int i = 0; i < _hose.Count - 1; i++)
        {
            if (_hose[i] == next && i > 0) return i - 1;
            if (Near(_hose[i], next, 1) && Nav.CanStep(World, _hose[i], next, ignoreFill: true)) return i;
        }
        return _hose.Count - 1;
    }

    private void LayHose(Int3 next)
    {
        if (next == NozzleCell) return;
        int at = PlaceOn(next);
        _hose.RemoveRange(at + 1, _hose.Count - at - 1);
        if (_hose[^1] != next) _hose.Add(next);
    }

    /// <summary>Does the hose run from one cell to its neighbour? Then a door between them cannot be shut.</summary>
    private bool HoseRuns(Int3 a, Int3 b)
    {
        for (int i = 1; i < _hose.Count; i++)
        {
            var (p, q) = (_hose[i - 1], _hose[i]);
            if (Same(p, a) && Same(q, b) || Same(p, b) && Same(q, a)) return true;
        }
        return false;

        static bool Same(Int3 hose, Int3 face) => hose.X == face.X && hose.Z == face.Z && Math.Abs(hose.Y - face.Y) <= 1;
    }

    private void TakeUpNozzle(Person p)
    {
        Holder = p;
        if (p.Cell != NozzleCell) LayHose(p.Cell);
        p.Path.Clear();
    }

    public void DropNozzle()
    {
        if (Helper is { } helper && helper.Task.Kind == TaskKind.Help) helper.Task = PersonTask.None;
        (Holder, Helper, SprayAt, SprayHits) = (null, null, null, null);
    }

    /// <summary>Points the nozzle at a cell and opens it, or shuts it.</summary>
    public Reason Spray(Int3? at)
    {
        if (Holder == null) return Say("nobody has the nozzle");
        if (Dictated(new(Holder, WishKind.Water, new(TaskKind.None, at ?? default, at == null ? -1 : 0)))) return Reason.None;
        SprayAt = at;
        if (at == null) SprayHits = null;
        return Reason.None;
    }

    /// <summary>The helper goes where the nozzle goes.</summary>
    private void KeepAtHose(Person p)
    {
        if (Holder is not { } holder) { (p.Task, Helper) = (PersonTask.None, null); return; }
        if (Near(p.Cell, holder.Cell, 1) || (Sim.Tick + p.Id) % 10 != 0) return;
        if (FindWay(p, c => Near(c, holder.Cell, 1), holder.Cell) is { Count: > 0 } way) p.Path = way.Take(3).ToList();
    }

    /// <summary>How far the water reaches, in metres.</summary>
    public int SprayReach => Paired ? 9 : 7;

    /// <summary>Ten times a second: the stream puts out what it hits, cools the air and wets the floor.</summary>
    private void SprayWater()
    {
        if (WorldSteps % 10 == 0) DripThrough();
        SprayHits = null;
        if (SprayAt is not { } at || Holder is not { OnFeet: true } holder) return;
        if (!OnHydrant)
        {
            if (_tank.IsEmpty) { SprayAt = null; Tell("The engine's tank is empty. The hydrant!", Pump, bad: true); return; }
            Rules.Stats.Change(_tank, -(Fixed.One * (Paired ? 14 : 10) / 100));
        }

        var (hit, _) = Stream(holder.Cell, at, SprayReach, breakGlass: true);
        SprayHits = hit;
        if (WorldSteps % (Paired ? 5 : 10) == 0) PutOutNear(hit);
        Cool(hit);
        if (WorldSteps % 8 == 0) Wet(hit, Paired ? 9 : 6);
    }

    private Vec3d NozzleAt(Int3 cell) => new(cell.X + 0.5, Nav.FeetHeight(World, cell) + 1.4, cell.Z + 0.5);

    /// <summary>
    /// Where water ends that is aimed at a cell from where somebody stands, and whether it gets there. Aimed at the
    /// middle of it, or over the top if something low is in between: what comes down there counts as well.
    /// </summary>
    public (Int3 Hit, bool Arrives) Stream(Int3 from, Int3 at, int reach) => Stream(from, at, reach, breakGlass: false);

    private (Int3 Hit, bool Arrives) Stream(Int3 from, Int3 at, int reach, bool breakGlass)
    {
        var eye = NozzleAt(from);
        (Int3 Cell, double Left) best = (from + Int3.Up, double.MaxValue);
        foreach (double high in new[] { 0.5, 0.95, 1.6 })
        {
            var to = new Vec3d(at.X + 0.5, at.Y + high, at.Z + 0.5);
            double far = Math.Max(0.1, eye.DistanceTo(to));
            for (double d = 0.5; ; d += 0.5)
            {
                double part = Math.Min(1, Math.Min(d, reach) / far);
                var point = new Vec3d(eye.X + (to.X - eye.X) * part, eye.Y + (to.Y - eye.Y) * part, eye.Z + (to.Z - eye.Z) * part);
                if (!Perception.HasLineOfSight(World, eye, point)) break;
                double left = far * (1 - part);
                if (left < best.Left - 0.01) best = (point.Cell, left);
                if (part >= 1 || d >= reach) break;
            }
            if (best.Left < 0.01) break;
        }
        // One sees through a window; water breaks it.
        if (breakGlass) BreakOnTheWay(eye, best.Cell);
        // Near is not enough: there may be a wall in between, seen from where it ends.
        return (best.Cell, best.Cell == at || best.Left < 1.6 && Perception.CanSeeCell(World, Vec3d.CentreOf(best.Cell), at));
    }

    private void BreakOnTheWay(Vec3d eye, Int3 hit)
    {
        var to = Vec3d.CentreOf(hit);
        double far = eye.DistanceTo(to);
        var before = eye.Cell;
        for (double d = 0.2; d < far; d += 0.2)
        {
            double part = d / far;
            var cell = new Vec3d(eye.X + (to.X - eye.X) * part, eye.Y + (to.Y - eye.Y) * part, eye.Z + (to.Z - eye.Z) * part).Cell;
            if (cell == before) continue;
            foreach (var e in World.Entities.Between(before, cell).ToArray()) if (IsWindow(e) && !e.IsOpen) Smash(e);
            before = cell;
        }
    }

    private void PutOutNear(Int3 hit)
    {
        var centre = Vec3d.CentreOf(hit);
        FireTarget? best = null;
        double nearest = 2.7;
        foreach (var fire in Sim.Fire.Fires)
        {
            if (Math.Abs(fire.Cell.X - hit.X) > 3 || Math.Abs(fire.Cell.Z - hit.Z) > 3 || Math.Abs(fire.Cell.Y - hit.Y) > 3) continue;
            double d = centre.DistanceTo(Vec3d.CentreOf(fire.Cell));
            if (d >= nearest) continue;
            // It splashes around the place it hits, but not through a wall; both sides of what burns count.
            // That goes for a shut door as well, though it burns on the far side only: so the stairs can be held from outside.
            var face = fire.Target.IsFace ? new FaceRef(fire.Target.Cell, fire.Target.Axis)
                : World.Entities.Get(fire.Target.EntityId) is { Def.FaceMounted: true } hung ? new FaceRef(hung.Cell, hung.Axis) : (FaceRef?)null;
            if (!Perception.CanSeeCell(World, centre, fire.Cell) && (face is not { } f || !Perception.CanSeeCell(World, centre, f.Cell) && !Perception.CanSeeCell(World, centre, f.Opposite))) continue;
            (best, nearest) = (fire.Target, d);
        }
        if (best is { } target && Sim.Fire.Extinguish(target)) PutOut++;
    }

    private void Cool(Int3 hit)
    {
        ushort steam = World.Materials.Id("steam");
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
        {
            var cell = new Int3(hit.X + x, hit.Y + y, hit.Z + z);
            float hot = World.GetTemperature(cell);
            if (hot < 45 || World.IsFullSolid(cell)) continue;
            World.SetTemperature(cell, hot - (hot - 40) / (Paired ? 16 : 28));
            if (hot > 110) World.AddGas(cell, steam, 12);
        }
    }

    /// <summary>What does not turn to steam ends on the floor below.</summary>
    private void Wet(Int3 cell, int amount)
    {
        for (int down = 0; down < 4 && cell.Y > House.Min.Y && World.GetFace(cell, Axis.Y) == MaterialTable.Air && World.GetSolid(cell) == MaterialTable.Air; down++) cell += Int3.Down;
        if (!House.Contains(cell) || World.GetSolid(cell) != MaterialTable.Air) return;
        var (mat, has) = World.GetFill(cell);
        if (has > 0 && mat != _water) return;
        World.SetFill(cell, _water, (byte)Math.Min(40, has + amount));
        _soaked.Add((cell.Y * 64 + cell.Z) * 64 + cell.X);
    }

    /// <summary>Water does not stay on old boards: it comes through the ceiling below, and puts out a little there as well.</summary>
    private void DripThrough()
    {
        for (int y = House.Min.Y + 3; y <= House.Max.Y; y += 3)
        for (int z = House.Min.Z; z <= House.Max.Z; z++)
        for (int x = House.Min.X; x <= House.Max.X; x++)
        {
            var cell = new Int3(x, y, z);
            var (mat, has) = World.GetFill(cell);
            if (mat != _water || has < 3) continue;
            _soaked.Add((cell.Y * 64 + cell.Z) * 64 + cell.X);
            int drops = Math.Min(3, has - 1);
            World.SetFill(cell, _water, (byte)(has - drops));
            Wet(cell + Int3.Down, drops);
        }
    }
}
