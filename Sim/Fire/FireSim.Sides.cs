namespace Sim;

// Thin pieces that a fire has to burn through (Flammability.BurnsThrough): which side of them
// burns, what the other side feels, and when the fire is through.
//
// The state block "fire sides" goes with the block "fire" and is written only while some piece
// burns on one side, is charred on one side or an event about one is still to be told:
//
//   int count: target, byte side (1 the lower cell's, 2 the upper cell's); strictly ascending
//   int count: int which of what is due in the block "fire", byte side; strictly ascending
//   int count: target, byte side of what is charred and does not burn; strictly ascending
public sealed partial class FireSim
{
    internal const string SidesKey = "fire sides";
    internal const int SidesVersion = 1;

    private static bool HasTwoSides(FireTarget t, Flammability burn, Entity? entity) =>
        burn.BurnsThrough > 0 && (t.IsFace || entity is { Placement: EntityPlacement.Face, Side: FaceSide.Both });

    private static Axis AxisOf(FireTarget t, Entity? entity) => entity?.Axis ?? t.Axis;

    /// <summary>The side of a thin piece that a cell is on.</summary>
    private static FaceSide SideTowards(FireTarget t, Entity? entity, Int3 cell)
    {
        var own = entity?.Cell ?? t.Cell;
        bool upper = AxisOf(t, entity) switch { Axis.X => cell.X >= own.X, Axis.Y => cell.Y >= own.Y, _ => cell.Z >= own.Z };
        return upper ? FaceSide.Positive : FaceSide.Negative;
    }

    private bool Faces(FireTarget t, FaceSide side, Int3 cell) =>
        side == FaceSide.Both || SideTowards(t, _world.Entities.Get(t.EntityId), cell) == side;

    /// <summary>The side a fire is on at the moment: both, too, while the door that burns stands open.</summary>
    private FaceSide SideNow(FireTarget t, Flame f, Entity? entity)
    {
        if (f.Side == FaceSide.Both || entity == null) return f.Side;
        if (entity.Placement != EntityPlacement.Face) return FaceSide.Both;
        var face = new FaceRef(entity.Cell, entity.Axis);
        return FaceOpen(face.Cell, face.Opposite) ? FaceSide.Both : f.Side;
    }

    /// <summary>Where a fire is: the place of the thing, and while a thin piece burns on one side the cell on that side.</summary>
    private Int3 CellOf(FireTarget t, Flame f, Entity? entity) =>
        SideNow(t, f, entity) == FaceSide.Negative ? new FaceRef(entity?.Cell ?? t.Cell, AxisOf(t, entity)).Opposite : PlaceOf(t, entity);

    /// <summary>Has as much burnt as has to? Counted in sixteenths of a unit, as the warmth behind it is, so that both get there in the same step.</summary>
    private static bool IsThrough(Flame f, Flammability burn, int units) => (f.Burnt * 16L + f.Sub) * 100 >= units * 16L * burn.BurnsThrough;

    private void ComeThrough(FireTarget t, Flame f, Entity? entity)
    {
        f.Side = FaceSide.Both;
        f.Cell = CellOf(t, f, entity);
        FlamesChanged();
    }

    /// <summary>What a fire on one side does on the other in a step, and whether it is through.</summary>
    /// <param name="now">The side it is on at the moment (<see cref="SideNow"/>).</param>
    private void BurnThrough(FireTarget t, Flame f, Flammability burn, int units, Entity? entity, FaceSide now)
    {
        if (IsThrough(f, burn, units) || !HasTwoSides(t, burn, entity))
        {
            ComeThrough(t, f, entity);
            return;
        }
        if (now == FaceSide.Both) return; // it stands open
        var behind = Rent();
        AirCells(t, entity, behind, f.Side == FaceSide.Positive ? FaceSide.Negative : FaceSide.Positive);
        // How far it has got, of how far it has to.
        long gone = (f.Burnt * 16L + f.Sub) * 100, all = units * 16L * burn.BurnsThrough;
        int ambient = _world.AmbientTemperatureUnits, ignites = Units(burn.IgniteC);
        int target = (int)Math.Min(ambient + (ignites - (long)ambient) * gone / all, Units(burn.FlameC));
        int step = (int)Math.Min((long)burn.HeatStepC * World.TemperatureScale * gone / all, int.MaxValue);
        bool hot = false;
        foreach (var c in behind)
        {
            int own = _world.GetTemperatureUnits(c);
            hot |= own >= ignites;
            if (own < target && step > 0) _world.SetTemperatureUnits(c, Math.Min(target, own + step));
        }
        Return(behind);
        if (hot) ComeThrough(t, f, entity);
    }

    // ---- saving ----

    private sealed record SavedSides(List<(FireTarget Target, FaceSide Side)> Flames, List<(int Due, FaceSide Side)> Due, List<(FireTarget Target, FaceSide Side)> Scorched);

    /// <summary>What the block being loaded says, until the fires of the block "fire" are there too.</summary>
    private SavedSides? _sidesInFile;

    private void SaveSides(BinaryWriter w)
    {
        int flames = 0, due = 0, scorched = 0, at = 0;
        foreach (var f in _flames.Values) if (f.Side != FaceSide.Both) flames++;
        foreach (var d in _due) if (d.Info.Side != FaceSide.Both) due++;
        foreach (var s in _scorched.Values) if (s.Side != FaceSide.Both) scorched++;
        if (flames + due + scorched == 0) return;
        w.Write(flames);
        foreach (var (t, f) in _flames)
        {
            if (f.Side == FaceSide.Both) continue;
            Write(w, t);
            w.Write((byte)f.Side);
        }
        w.Write(due);
        foreach (var d in _due)
        {
            if (d.Info.Side != FaceSide.Both)
            {
                w.Write(at);
                w.Write((byte)d.Info.Side);
            }
            at++;
        }
        w.Write(scorched);
        foreach (var (t, s) in _scorched)
        {
            if (s.Side == FaceSide.Both) continue;
            Write(w, t);
            w.Write((byte)s.Side);
        }
    }

    private Action PrepareSides(BinaryReader r, int version)
    {
        var read = new SavedSides(new(), new(), new());
        Targets(read.Flames);
        for (int n = Count(5); n > 0; n--)
        {
            int which = r.ReadInt32();
            Require(which > (read.Due.Count == 0 ? -1 : read.Due[^1].Due));
            read.Due.Add((which, Side()));
        }
        Targets(read.Scorched);
        return () =>
        {
            _sidesInFile = read;
            PutSides();
        };

        void Targets(List<(FireTarget Target, FaceSide Side)> into)
        {
            for (int n = Count(6); n > 0; n--)
            {
                byte part = r.ReadByte();
                Require(part is (byte)FirePart.FaceX or (byte)FirePart.FaceY or (byte)FirePart.FaceZ or (byte)FirePart.Entity);
                FireTarget t;
                if (part == (byte)FirePart.Entity)
                {
                    int id = r.ReadInt32();
                    Require(id > 0);
                    t = FireTarget.Make(FirePart.Entity, default, id);
                }
                else
                {
                    long key = r.ReadInt64();
                    var cell = CellKey.Unpack(key);
                    Require(CellKey.Pack(cell) == key && InRange(cell));
                    t = FireTarget.Make((FirePart)part, cell, 0);
                }
                Require(into.Count == 0 || into[^1].Target.CompareTo(t) < 0);
                into.Add((t, Side()));
            }
        }

        int Count(int size)
        {
            int count = r.ReadInt32();
            Require(count >= 0 && count <= (r.BaseStream.Length - r.BaseStream.Position) / size);
            return count;
        }

        FaceSide Side()
        {
            byte side = r.ReadByte();
            Require(side is (byte)FaceSide.Negative or (byte)FaceSide.Positive);
            return (FaceSide)side;
        }

        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("World file has a damaged block of fire sides");
        }
    }

    /// <summary>Called when either of the two blocks is in place, whichever is first. A side of something that neither burns nor is charred is passed over.</summary>
    private void PutSides()
    {
        if (_sidesInFile is not { } sides) return;
        foreach (var (t, side) in sides.Flames)
            if (_flames.TryGetValue(t, out var f)) f.Side = side;
        foreach (var (t, side) in sides.Scorched)
            if (_scorched.TryGetValue(t, out var s)) _scorched[t] = s with { Side = side };
        foreach (var due in _due)
            foreach (var (which, side) in sides.Due)
                if (due.InFile == which) due.Info = due.Info with { Side = side };
        FlamesChanged();
    }
}
