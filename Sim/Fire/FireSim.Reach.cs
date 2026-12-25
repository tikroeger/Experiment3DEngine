namespace Sim;

// Where fire meets the world: which cells of air a thing burns into, what borders on a cell,
// what lies on what.
public sealed partial class FireSim
{
    // Lists for the length of one call. A stack, because a handler may call back in here.
    private readonly Stack<List<Int3>> _cellLists = new();
    private readonly Stack<List<FireTarget>> _targetLists = new();
    private List<Int3> Rent() => _cellLists.TryPop(out var list) ? list : new List<Int3>();
    private void Return(List<Int3> list) { list.Clear(); _cellLists.Push(list); }
    private List<FireTarget> RentTargets() => _targetLists.TryPop(out var list) ? list : new List<FireTarget>();
    private void ReturnTargets(List<FireTarget> list) { list.Clear(); _targetLists.Push(list); }

    /// <summary>The six neighbours: up, four sides, down.</summary>
    internal static Int3 Neighbour(Int3 c, int k) => k switch
    {
        0 => new(c.X, c.Y + 1, c.Z),
        1 => new(c.X + 1, c.Y, c.Z),
        2 => new(c.X, c.Y, c.Z + 1),
        3 => new(c.X - 1, c.Y, c.Z),
        4 => new(c.X, c.Y, c.Z - 1),
        _ => new(c.X, c.Y - 1, c.Z),
    };

    private bool IsFullSolid(Int3 c)
    {
        if (_cursor.Find(c) is not { } chunk) return false;
        int i = World.LocalIndex(c);
        return chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;
    }

    /// <summary>Is there air in the cell at all: not a full block, not brim-full of fill?</summary>
    private bool Airy(Int3 c)
    {
        if (_cursor.Find(c) is not { } chunk) return true;
        int i = World.LocalIndex(c);
        return chunk.FillAmt[i] != 255 && (chunk.Solid[i] == MaterialTable.Air || chunk.Shape[i] != (byte)CellShape.Full);
    }

    /// <summary>Is there nothing on the face between two neighbouring cells: no thin wall or floor but a grating, no half block's underside, nothing shut?</summary>
    private bool FaceOpen(Int3 a, Int3 b)
    {
        var face = FaceRef.Between(a, b);
        if (_cursor.Find(face.Cell) is { } chunk)
        {
            int i = World.LocalIndex(face.Cell);
            if (_world.Materials.Closes(chunk.Faces(face.Axis)[i])) return false;
            if (face.Axis == Axis.Y && chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Slab) return false;
        }
        return _world.Blockers is not { } blockers || blockers.FaceGasPassage(face.Cell, face.Axis) >= 256;
    }

    /// <summary>Can a flame reach from one cell into its neighbour?</summary>
    internal bool Passage(Int3 from, Int3 to) => !IsFullSolid(to) && FaceOpen(from, to);

    /// <summary>
    /// The cells of air at the surface of a thing, highest first: what it heats, and where it
    /// needs air. For a block the open neighbours, for a half block its own cell, for a thin
    /// wall or floor both sides, for fill its own cell or, if that is full to the brim, the one
    /// above; for an entity the cells it stands in or, on a face, the side it is mounted on, and for
    /// one that is carried the cell of its bearer's head. <paramref name="side"/> leaves out one side of a thin piece.
    /// </summary>
    private void AirCells(FireTarget t, Entity? entity, List<Int3> into, FaceSide side = FaceSide.Both)
    {
        switch (t.Part)
        {
            case FirePart.Block:
                if (!IsFullSolid(t.Cell))
                {
                    if (Airy(t.Cell)) into.Add(t.Cell);
                    break;
                }
                for (int k = 0; k < 6; k++)
                {
                    var n = Neighbour(t.Cell, k);
                    if (Airy(n) && FaceOpen(t.Cell, n)) into.Add(n);
                }
                break;
            case FirePart.Fill:
                if (_world.GetFill(t.Cell).Amt != 255) into.Add(t.Cell);
                else
                {
                    var up = t.Cell + Int3.Up;
                    if (Passage(t.Cell, up) && _world.GetFill(up).Amt == 0) into.Add(up);
                }
                break;
            case FirePart.Entity:
                if (IsHeld(entity))
                {
                    // Held up beside the head.
                    var feet = PlaceOf(t, entity);
                    AddOnce(feet + Int3.Up);
                    if (into.Count == 0) AddOnce(feet);
                    break;
                }
                if (entity!.Placement == EntityPlacement.Face)
                {
                    foreach (var f in _world.Entities.FacesOf(entity))
                    {
                        if (entity.Side != FaceSide.Negative && side != FaceSide.Negative) AddOnce(f.Cell);
                        if (entity.Side != FaceSide.Positive && side != FaceSide.Positive) AddOnce(f.Opposite);
                    }
                }
                else
                {
                    foreach (var c in _world.Entities.CellsOf(entity)) AddOnce(c);
                }
                into.Sort(static (a, b) => a.Y != b.Y ? b.Y.CompareTo(a.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
                break;
            default:
                if (side != FaceSide.Negative) AddOnce(t.Cell);
                if (side != FaceSide.Positive) AddOnce(new FaceRef(t.Cell, t.Axis).Opposite);
                break;
        }

        void AddOnce(Int3 c)
        {
            if (Airy(c) && !into.Contains(c)) into.Add(c);
        }
    }

    /// <summary>How much of the air in a cell gas has taken the place of, in 1/<see cref="World.GasScale"/> units.</summary>
    private int Displaced(Int3 c)
    {
        if (!_world.AnyGas || _cursor.Find(c)?.Gas is not { } layers) return 0;
        int i = World.LocalIndex(c);
        long sum = 0;
        foreach (var layer in layers)
            if (layer.Amt[i] != 0) sum += (long)layer.Amt[i] * _world.Materials[layer.Mat].Smothers / 100;
        return (int)Math.Min(sum, int.MaxValue);
    }

    private bool HasAir(FireTarget t, Flammability burn, Entity? entity, FaceSide side)
    {
        var air = Rent();
        AirCells(t, entity, air, side);
        bool any = false;
        foreach (var c in air) any |= Displaced(c) < burn.ChokeAt * World.GasScale;
        Return(air);
        return any;
    }

    /// <summary>Is there so much water, snow or sand on or against a thing that it cannot burn?</summary>
    private bool Quenched(FireTarget t, Flammability burn, Entity? entity)
    {
        switch (t.Part)
        {
            case FirePart.Block:
                if (!IsFullSolid(t.Cell)) return Wets(t.Cell, DouseOnTop, burn);
                for (int k = 0; k < 5; k++)
                {
                    var n = Neighbour(t.Cell, k);
                    if (Wets(n, k == 0 ? DouseOnTop : DouseBeside, burn) && FaceOpen(t.Cell, n)) return true;
                }
                return false;
            case FirePart.Fill:
                var up = t.Cell + Int3.Up;
                return Wets(up, DouseOnTop, burn) && FaceOpen(t.Cell, up);
            case FirePart.FaceY:
                return Wets(t.Cell, DouseOnTop, burn);
            case FirePart.Entity when IsHeld(entity):
                return Wets(PlaceOf(t, entity) + Int3.Up, DouseBeside, burn);
            case FirePart.Entity:
                var cells = Rent();
                AirCells(t, entity, cells);
                bool any = false;
                foreach (var c in cells) any |= Wets(c, DouseBeside, burn);
                Return(cells);
                return any;
            default:
                return Wets(t.Cell, DouseBeside, burn) || Wets(new FaceRef(t.Cell, t.Axis).Opposite, DouseBeside, burn);
        }
    }

    private bool Wets(Int3 c, int amount, Flammability burn)
    {
        if (_cursor.Find(c) is not { } chunk) return false;
        int i = World.LocalIndex(c);
        if (chunk.FillAmt[i] < amount) return false;
        var def = _world.Materials[chunk.FillMat[i]];
        return def.Quenches && (burn.PutOutByWater || def.Kind != MaterialKind.Liquid);
    }

    /// <summary>
    /// Everything of a kind that can burn that is in a cell or on one of its faces; with
    /// <paramref name="neighbours"/> also the blocks and the fill below that border on it. Added to
    /// what the list holds; what was found from another cell is added again, as it may show this one another side.
    /// </summary>
    private void Exposed(Int3 p, List<FireTarget> into, bool neighbours)
    {
        int first = into.Count;
        if (_cursor.Find(p) is { } own)
        {
            int i = World.LocalIndex(p);
            if (Fuel(own.Solid[i])) into.Add(FireTarget.Block(p));
            if (Fuel(own.FillMat[i])) into.Add(FireTarget.Fill(p));
        }
        Face(p, Axis.X);
        Face(p, Axis.Y);
        Face(p, Axis.Z);
        Face(new Int3(p.X + 1, p.Y, p.Z), Axis.X);
        Face(new Int3(p.X, p.Y + 1, p.Z), Axis.Y);
        Face(new Int3(p.X, p.Y, p.Z + 1), Axis.Z);
        if (_entityFuel)
            foreach (var e in _world.Entities.At(p)) Add(e);
        if (!neighbours || IsFullSolid(p)) return;
        for (int k = 0; k < 6; k++)
        {
            var n = Neighbour(p, k);
            if (_cursor.Find(n) is not { } chunk) continue;
            int i = World.LocalIndex(n);
            if (chunk.Shape[i] == (byte)CellShape.Full && Fuel(chunk.Solid[i]) && FaceOpen(p, n)) into.Add(FireTarget.Block(n));
            if (k == 5 && Fuel(chunk.FillMat[i]) && FaceOpen(p, n)) into.Add(FireTarget.Fill(n));
        }

        bool Fuel(ushort mat) => mat != MaterialTable.Air && mat < _fuels.Length && _fuels[mat] != null;

        void Face(Int3 c, Axis axis)
        {
            if (_cursor.Find(c) is { } chunk && Fuel(chunk.Faces(axis)[World.LocalIndex(c)])) into.Add(FireTarget.Face(c, axis));
            if (!_entityFuel) return;
            foreach (var e in _world.Entities.OnFace(c, axis)) Add(e);
        }

        void Add(Entity e)
        {
            if (e.Def.Burn == null) return;
            var t = FireTarget.Of(e);
            if (into.IndexOf(t, first) < 0) into.Add(t);
        }
    }

    /// <summary>The cells of air that flames reach which light gas (<see cref="Flammability.LightsGas"/>), in a fixed order, some perhaps twice.</summary>
    internal void FlameCells(List<Int3> into)
    {
        if (_flames.Count == 0) return;
        var air = Rent();
        foreach (var (t, f) in _flames)
        {
            if (f.Choked || !Resolve(t, out var burn, out ushort mat, out _, out var entity) || mat != f.Mat || !burn.LightsGas) continue;
            air.Clear();
            AirCells(t, entity, air, SideNow(t, f, entity));
            if (IsHeld(entity) && !air.Contains(f.Cell)) air.Add(f.Cell); // what lies on the ground too
            into.AddRange(air);
        }
        Return(air);
    }

    // ---- light ----

    /// <summary>Gas that burns shines too.</summary>
    internal GasFireSim? Gas;

    private List<FireLight> _shown = new();
    private readonly List<int> _lightIds = new();

    /// <summary>
    /// The fires as lights, burning gas among them, for a light map or a view: fires in the same block of 4 × 4 × 4
    /// cells count as one light, stronger and wider the more there are, and of these the
    /// <see cref="MaxLights"/> with the most fires are given. It depends on nothing but what
    /// burns. Torches and the like (<see cref="EntityDef.BurnsInHand"/>) are not among them: each is a
    /// lamp of its own (see <see cref="Simulation.Shines"/>). <see cref="Simulation.Lights"/> takes them over by itself, if it is used.
    /// </summary>
    public IReadOnlyList<FireLight> Lights
    {
        get
        {
            var clusters = new SortedDictionary<long, (int Count, Int3 Cell, int Radius, int Intensity)>();
            void Add(Int3 cell, int radius, byte intensity)
            {
                long key = CellKey.Pack(new Int3(cell.X >> 2, cell.Y >> 2, cell.Z >> 2));
                var c = clusters.TryGetValue(key, out var old) ? old : (Count: 0, Cell: cell, Radius: 0, Intensity: 0);
                clusters[key] = (c.Count + 1, c.Cell, Math.Max(c.Radius, radius), Math.Max(c.Intensity, intensity));
            }
            foreach (var (t, f) in _flames)
            {
                if (!Resolve(t, out var burn, out ushort mat, out _, out var entity) || mat != f.Mat || burn.LightRadius == 0) continue;
                if (entity is { Def.BurnsInHand: true }) continue; // a lamp: see Simulation.LightOf
                Add(CellOf(t, f, entity), burn.LightRadius, burn.LightIntensity);
            }
            if (Gas is { BurningCount: > 0 } gas)
                foreach (var flame in gas.Burning)
                    if (_world.Materials[flame.Gas].GasFire is { LightRadius: > 0 } burn) Add(flame.Cell, burn.LightRadius, burn.LightIntensity);
            var lights = new List<FireLight>();
            foreach (var (_, c) in clusters.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Key).Take(_maxLights))
            {
                int wider = c.Count >= 8 ? 3 : c.Count >= 4 ? 2 : c.Count >= 2 ? 1 : 0;
                lights.Add(new FireLight(c.Cell, Math.Min(c.Radius + wider, LightMap.MaxRadius), (byte)Math.Min(255, c.Intensity + 8 * c.Count)));
            }
            return lights;
        }
    }

    private void FlamesChanged()
    {
        Version++;
        if (_stepping) _lightsStale = true;
        else SyncLights();
    }

    /// <summary>Brings the simulation's light map, if there is one, in line with <see cref="Lights"/>.</summary>
    internal void SyncLights()
    {
        _lightsStale = false;
        if (_lightMap() is not { } map) return;
        if (_flames.Count == 0 && _shown.Count == 0 && Gas is not { BurningCount: > 0 }) return;
        var wanted = (List<FireLight>)Lights;
        if (wanted.SequenceEqual(_shown)) return;
        // A light that stays keeps its field, which is dear to compute.
        var ids = new List<int>();
        foreach (var light in wanted)
        {
            int at = _shown.IndexOf(light);
            if (at >= 0)
            {
                ids.Add(_lightIds[at]);
                _shown.RemoveAt(at);
                _lightIds.RemoveAt(at);
            }
            else ids.Add(map.AddLamp(light.Cell, light.Radius, light.Intensity));
        }
        foreach (int id in _lightIds) map.RemoveLight(id);
        _lightIds.Clear();
        _lightIds.AddRange(ids);
        _shown = wanted;
    }
}
