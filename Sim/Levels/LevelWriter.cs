using System.Globalization;
using System.Text;

namespace Sim.Levels;

public sealed class LevelWriteOptions
{
    /// <summary>
    /// The table a reader will start from. Materials it lacks, or has differently, are
    /// written out; the default table if null.
    /// </summary>
    public MaterialTable? BaseMaterials { get; set; }
}

/// <summary>
/// Writes a level, or any world, as level text in one fixed form: the same content always
/// gives the same text, and reading that text and writing it again gives it back unchanged.
/// What it writes is what a level describes: structure, fill, thin walls and floors, the
/// ambient temperature, materials, zones, markers, routes, objects and settings. Gas,
/// temperatures, heat sources and everything that moves are the business of a save.
///
/// Whatever it writes, <see cref="LevelReader"/> reads. What the format cannot say is refused
/// with an <see cref="ArgumentException"/> that names it: a level larger than the reader's
/// limits, a zone, marker, route point or object outside the level's bounds, a name the
/// format has no way to write, a material the reader's table could not take.
/// </summary>
public static class LevelWriter
{
    /// <summary>With more kinds of cell than this, fill amounts move out of the legend into number grids.</summary>
    public const int MaxCellSymbols = 48;

    public static string Write(World world, LevelWriteOptions? options = null) => Write(Level.FromWorld(world), options);

    public static void Save(Level level, string path, LevelWriteOptions? options = null) => File.WriteAllText(path, Write(level, options));

    public static string Write(Level level, LevelWriteOptions? options = null)
    {
        var sb = new StringBuilder();
        var w = level.World;
        var b = level.Bounds;
        var size = b.Size;

        if (size.X > LevelReader.MaxWidth || size.Z > LevelReader.MaxWidth || size.Y > LevelReader.MaxHeight)
            throw new ArgumentException($"A level of {size.X} x {size.Y} x {size.Z} cells is larger than a level file can be " +
                                        $"({LevelReader.MaxWidth} x {LevelReader.MaxHeight} x {LevelReader.MaxWidth}); write it in parts");
        float ambient = w.AmbientCelsius;
        if (ambient is < LevelReader.MinAmbient or > LevelReader.MaxAmbient)
            throw new ArgumentException($"An ambient temperature of {ambient.ToString("R", CultureInfo.InvariantCulture)} °C is outside what a level file can say " +
                                        $"({LevelReader.MinAmbient} to {LevelReader.MaxAmbient})");
        CheckInside(level);
        if (level.Rooms.Count > 0)
            throw new ArgumentException($"The room '{level.Rooms[0].Name}' has other variants, which would be lost: a level with rooms cannot be written (Write(level.World) writes it as it is now)");

        sb.Append("level ").Append(LevelReader.FormatVersion).Append('\n');
        // The name of a level is free text, not a name other things refer to.
        if (level.Name.Length > 0) sb.Append("name ").Append(Quoted(level.Name, "the level name", alwaysIfEmpty: true)).Append('\n');
        sb.Append(Inv($"size {size.X} {size.Y} {size.Z}\n"));
        sb.Append("origin ").Append(CellText.Of(b.Min)).Append('\n');
        sb.Append("ambient ").Append(ambient.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        foreach (var (key, value) in level.Settings)
            sb.Append("set ").Append(Pair(key, value)).Append('\n');

        WriteMaterials(sb, w.Materials, options?.BaseMaterials ?? MaterialTable.CreateDefault());

        // What is there: kinds of cell and wall materials, by layer.
        var kinds = new HashSet<CellKind>();
        var wallMats = new SortedSet<ushort>();
        for (int y = b.Min.Y; y <= b.Max.Y; y++)
        for (int z = b.Min.Z; z <= b.Max.Z + 1; z++)
        for (int x = b.Min.X; x <= b.Max.X + 1; x++)
        {
            var p = new Int3(x, y, z);
            if (x <= b.Max.X && z <= b.Max.Z)
            {
                var kind = CellKind.At(w, p);
                if (!kind.IsEmpty) kinds.Add(kind);
            }
            if (z <= b.Max.Z && w.GetFace(p, Axis.X) is var fx and not 0) wallMats.Add(fx);
            if (x <= b.Max.X && w.GetFace(p, Axis.Z) is var fz and not 0) wallMats.Add(fz);
        }
        bool split = kinds.Count > MaxCellSymbols;
        if (split)
        {
            var structure = new HashSet<CellKind>();
            foreach (var k in kinds)
            {
                var s = k with { FillMat = 0, FillAmt = 0 };
                if (!s.IsEmpty) structure.Add(s);
            }
            kinds = structure;
        }

        var cellSymbols = AssignCells(kinds, level.Legend, w.Materials);
        var wallSymbols = AssignWalls(wallMats, level.Legend);
        WriteLegend(sb, cellSymbols, wallSymbols, w.Materials);

        // Layers, from the bottom up; equal neighbours share one block.
        var layers = new List<(int Y, string? Head, List<string>? Rows, string Fills)>();
        for (int y = b.Min.Y; y <= b.Max.Y; y++)
        {
            var (head, rows) = StructureBlock(level, y, split, cellSymbols, wallSymbols);
            layers.Add((y, head, rows, split ? FillBlocks(level, y) : ""));
        }
        for (int i = 0; i < layers.Count;)
        {
            var first = layers[i];
            int j = i + 1;
            if (first.Head != null)
                while (j < layers.Count && layers[j].Head == first.Head && layers[j].Rows!.SequenceEqual(first.Rows!)) j++;
            if (first.Head != null)
            {
                sb.Append('\n');
                string ys = j - i == 1 ? Inv($"{first.Y}") : Inv($"{first.Y}..{layers[j - 1].Y}");
                sb.Append(first.Head.Replace("{y}", ys)).Append('\n');
                foreach (var row in first.Rows!) sb.Append(row).Append('\n');
                sb.Append("end\n");
            }
            for (int k = i; k < j; k++) sb.Append(layers[k].Fills);
            i = j;
        }
        WriteRoof(sb, level);

        if (level.Zones.Count > 0) sb.Append('\n');
        foreach (var zone in level.Zones.All)
        {
            sb.Append("zone ").Append(Word(zone.Name, "a zone name"));
            foreach (var box in zone.Boxes) sb.Append(' ').Append(CellText.Of(box));
            if (zone.Tags.Count > 0)
                sb.Append(' ').Append(Pair("tags", string.Join(",", zone.Tags.Select(t => Checked(t, "a tag")))));
            AppendData(sb, zone.Data, "tags");
            sb.Append('\n');
        }

        if (level.Markers.Count > 0) sb.Append('\n');
        foreach (var m in level.Markers.All)
        {
            sb.Append("marker ").Append(Word(m.Name, "a marker name")).Append(' ').Append(CellText.Of(m.Cell));
            if (m.Facing is { } f) sb.Append(" facing=").Append(Facing.Text(f));
            AppendData(sb, m.Data, "facing");
            sb.Append('\n');
        }

        if (level.Routes.Count > 0) sb.Append('\n');
        foreach (var route in level.Routes.All)
        {
            sb.Append("route ").Append(Word(route.Name, "a route name"));
            foreach (var p in route.Points)
            {
                sb.Append(' ');
                if (p.Marker != null && level.Markers.TryGet(p.Marker, out var m) && m.Cell == p.Cell && m.Facing == p.Facing)
                    sb.Append(Word("@" + Checked(p.Marker, "a marker name"), "a marker name", reference: true));
                else
                {
                    sb.Append(CellText.Of(p.Cell));
                    if (p.Facing is { } f) sb.Append(':').Append(Facing.Text(f));
                }
            }
            AppendData(sb, route.Data);
            sb.Append('\n');
        }

        if (level.Objects.Count > 0) sb.Append('\n');
        foreach (var o in level.Objects)
        {
            sb.Append("object ").Append(Word(o.Type, "an object type")).Append(' ').Append(CellText.Of(o.Cell));
            if (o.Face is { } side) sb.Append(" face=").Append(side.Text());
            if (o.Facing is { } f) sb.Append(" facing=").Append(Facing.Text(f));
            AppendData(sb, o.Data, "face", "facing");
            sb.Append('\n');
        }
        foreach (var t in level.Traps) sb.Append('\n').Append(TrapText.Write(t));
        return sb.ToString();
    }

    /// <summary>A zone, a marker, a route point or an object outside the level could not be read back.</summary>
    private static void CheckInside(Level level)
    {
        var b = level.Bounds;
        void Inside(bool inside, string what)
        {
            if (!inside) throw new ArgumentException($"{what} lies outside the level ({CellText.Of(b)}) and cannot be written in its file");
        }
        foreach (var zone in level.Zones.All)
        foreach (var box in zone.Boxes)
            Inside(b.Contains(box), $"Zone '{zone.Name}' ({CellText.Of(box)})");
        foreach (var m in level.Markers.All) Inside(b.Contains(m.Cell), $"Marker '{m.Name}' ({CellText.Of(m.Cell)})");
        foreach (var route in level.Routes.All)
        foreach (var p in route.Points)
            Inside(b.Contains(p.Cell), $"A point of route '{route.Name}' ({CellText.Of(p.Cell)})");
        foreach (var o in level.Objects) Inside(b.Contains(o.Cell), $"The {o}");
        foreach (var t in level.Traps)
        foreach (var box in t.Area.Concat(t.Do.Concat(t.Back).SelectMany(e => e.To is { } to ? e.Cells.Append(new Box3(to, to)) : e.Cells)))
            Inside(b.Contains(box), $"A part of trap '{t.Name}' ({CellText.Of(box)})");
    }

    /// <summary>
    /// Thin floors lying on top of the highest layer (a roof) belong to the cells above the
    /// level, which no layer draws: they are written as <c>wall … up</c>, in as few boxes as
    /// going row by row finds.
    /// </summary>
    private static void WriteRoof(StringBuilder sb, Level level)
    {
        var w = level.World;
        var b = level.Bounds;
        int nx = b.Size.X, nz = b.Size.Z, y = b.Max.Y;
        ushort[,]? roof = null;
        for (int j = 0; j < nz; j++)
        for (int i = 0; i < nx; i++)
        {
            ushort mat = w.GetFace(new Int3(b.Min.X + i, y + 1, b.Min.Z + j), Axis.Y);
            if (mat != 0) (roof ??= new ushort[nx, nz])[i, j] = mat;
        }
        if (roof == null) return;
        sb.Append('\n');
        for (int j = 0; j < nz; j++)
        for (int i = 0; i < nx; i++)
        {
            ushort mat = roof[i, j];
            if (mat == 0) continue;
            int i1 = i;
            while (i1 + 1 < nx && roof[i1 + 1, j] == mat) i1++;
            int j1 = j;
            while (j1 + 1 < nz && RowIs(j1 + 1)) j1++;
            for (int jj = j; jj <= j1; jj++)
            for (int ii = i; ii <= i1; ii++)
                roof[ii, jj] = 0;
            var box = new Box3(new Int3(b.Min.X + i, y, b.Min.Z + j), new Int3(b.Min.X + i1, y, b.Min.Z + j1));
            // Bare, "none" would mean no wall.
            string name = MaterialName(w.Materials[mat]);
            sb.Append("wall ").Append(name == "none" ? "\"none\"" : name).Append(' ').Append(CellText.Of(box)).Append(" up\n");

            bool RowIs(int row)
            {
                for (int ii = i; ii <= i1; ii++)
                    if (roof[ii, row] != mat) return false;
                return true;
            }
        }
    }

    /// <summary>
    /// The smallest box around everything a world holds, its zones, markers and routes
    /// included, such that every thin wall is on a side of one of its cells. An empty world
    /// gives the single cell 0,0,0.
    /// </summary>
    public static Box3 ContentBounds(World world)
    {
        var cover = new Cover();
        foreach (var (cc, chunk) in world.Chunks)
        for (int i = 0; i < Chunk.Volume; i++)
        {
            bool cell = chunk.Solid[i] != 0 || chunk.FillAmt[i] != 0 || chunk.FaceY[i] != 0;
            bool fx = chunk.FaceX[i] != 0, fz = chunk.FaceZ[i] != 0;
            if (!cell && !fx && !fz) continue;
            var p = World.CellAt(cc, i);
            if (cell) cover.Cell(p.X, p.Y, p.Z);
            if (fx) cover.WallX(p.X, p.Y, p.Z);
            if (fz) cover.WallZ(p.X, p.Y, p.Z);
        }
        Box3? all = cover.Box(null);
        void Add(Box3 box) => all = all is { } a ? a.Union(box) : box;
        foreach (var zone in world.Zones.All) Add(zone.Bounds);
        foreach (var m in world.Markers.All) Add(new Box3(m.Cell, m.Cell));
        foreach (var route in world.Routes.All)
        foreach (var p in route.Points)
            Add(new Box3(p.Cell, p.Cell));
        return all ?? new Box3(Int3.Zero, Int3.Zero);
    }

    /// <summary>Grows a box around cells and around walls, which may sit on its far sides.</summary>
    private struct Cover
    {
        private bool _any;
        private int _x0, _x1, _y0, _y1, _z0, _z1;

        private void Start()
        {
            if (_any) return;
            _any = true;
            _x0 = _y0 = _z0 = int.MaxValue;
            _x1 = _y1 = _z1 = int.MinValue;
        }

        public void Cell(int x, int y, int z)
        {
            Start();
            _x0 = Math.Min(_x0, x); _x1 = Math.Max(_x1, x);
            _y0 = Math.Min(_y0, y); _y1 = Math.Max(_y1, y);
            _z0 = Math.Min(_z0, z); _z1 = Math.Max(_z1, z);
        }

        /// <summary>A wall on the low-x side of a cell: the box may end one cell before it.</summary>
        public void WallX(int x, int y, int z)
        {
            Start();
            _x0 = Math.Min(_x0, x); _x1 = Math.Max(_x1, x - 1);
            _y0 = Math.Min(_y0, y); _y1 = Math.Max(_y1, y);
            _z0 = Math.Min(_z0, z); _z1 = Math.Max(_z1, z);
        }

        public void WallZ(int x, int y, int z)
        {
            Start();
            _x0 = Math.Min(_x0, x); _x1 = Math.Max(_x1, x);
            _y0 = Math.Min(_y0, y); _y1 = Math.Max(_y1, y);
            _z0 = Math.Min(_z0, z); _z1 = Math.Max(_z1, z - 1);
        }

        /// <summary>The box, kept inside <paramref name="within"/> if one is given; null if nothing was added.</summary>
        public Box3? Box(Box3? within)
        {
            if (!_any) return null;
            int x0 = _x0, x1 = _x1, z0 = _z0, z1 = _z1;
            // Only walls on one plane: they are the near side of one row of cells, or, at the
            // far edge of the level, the far side of its last row.
            if (x1 < x0) { if (within is { } b && x0 > b.Max.X) x0 = x1; else x1 = x0; }
            if (z1 < z0) { if (within is { } b && z0 > b.Max.Z) z0 = z1; else z1 = z0; }
            return new Box3(new Int3(x0, _y0, z0), new Int3(x1, _y1, z1));
        }
    }

    // ---- materials ----

    private static void WriteMaterials(StringBuilder sb, MaterialTable mats, MaterialTable baseline)
    {
        for (ushort id = 1; id < mats.Count; id++)
        {
            var def = mats[id];
            var parts = new List<string>();
            if (baseline.TryId(def.Name, out ushort bid))
            {
                var old = baseline[bid];
                if (old.Kind != def.Kind)
                    throw new ArgumentException($"Material '{def.Name}' is {Kind(def)} here, but {Kind(old)} in the table a reader starts from; a level file cannot change what kind a material is");
                if (old.R != def.R || old.G != def.G || old.B != def.B) parts.Add(Color(def));
                if (old.Destructible != def.Destructible) parts.Add("destructible=" + (def.Destructible ? "true" : "false"));
                if (old.Repose != def.Repose) parts.Add(Inv($"repose={def.Repose}"));
                if (old.WadeLimit != def.WadeLimit) parts.Add(Inv($"wade={def.WadeLimit}"));
                if (old.Conductivity != def.Conductivity) parts.Add(Conductivity(def));
                if (old.Insulation != def.Insulation) parts.Add(Inv($"insulation={def.Insulation}"));
                if (old.Drain != def.Drain) parts.Add(Inv($"drain={def.Drain}"));
                if (old.Grated != def.Grated) parts.Add("grated=" + (def.Grated ? "true" : "false"));
                if (old.Sifts != def.Sifts) parts.Add("sifts=" + (def.Sifts ? "true" : "false"));
                if (parts.Count == 0) continue;
            }
            else
            {
                var fresh = new MaterialDef(def.Name, def.Kind, def.R, def.G, def.B);
                parts.Add("kind=" + Kind(def));
                parts.Add(Color(def));
                if (!def.Destructible) parts.Add("destructible=false");
                if (def.Repose != fresh.Repose) parts.Add(Inv($"repose={def.Repose}"));
                if (def.WadeLimit != fresh.WadeLimit) parts.Add(Inv($"wade={def.WadeLimit}"));
                if (def.Conductivity != fresh.Conductivity) parts.Add(Conductivity(def));
                if (def.Insulation != fresh.Insulation) parts.Add(Inv($"insulation={def.Insulation}"));
                if (def.Drain != fresh.Drain) parts.Add(Inv($"drain={def.Drain}"));
                if (def.Grated) parts.Add("grated=true");
                if (def.Sifts) parts.Add("sifts=true");
            }
            sb.Append("material ").Append(MaterialName(def)).Append(' ').Append(string.Join(" ", parts)).Append('\n');
        }

        static string Kind(MaterialDef d) => d.Kind.ToString().ToLowerInvariant();
        static string Color(MaterialDef d) => "color=" + F(d, d.R) + "," + F(d, d.G) + "," + F(d, d.B);
        static string F(MaterialDef d, float f) => f is >= 0 and <= 1
            ? f.ToString("R", CultureInfo.InvariantCulture)
            : throw new ArgumentException($"Material '{d.Name}' has a colour outside 0 to 1, which a level file cannot say");
        static string Conductivity(MaterialDef d) => d.Conductivity <= LevelReader.MaxConductivity
            ? Inv($"conductivity={d.Conductivity}")
            : throw new ArgumentException($"Material '{d.Name}' has conductivity {d.Conductivity}; a level file goes up to {LevelReader.MaxConductivity}");
    }

    /// <summary>A material's name as one word of level text.</summary>
    private static string MaterialName(MaterialDef def) =>
        def.Name.Length > 0
            ? Quoted(def.Name, "a material name", alwaysIfEmpty: true, quoteEquals: true)
            : throw new ArgumentException("A material without a name cannot be written in a level file");

    // ---- legend ----

    private static IComparer<CellKind> KindOrder { get; } = Comparer<CellKind>.Create((a, b) =>
    {
        int c = a.Solid.CompareTo(b.Solid);
        if (c == 0) c = ((byte)a.Shape).CompareTo((byte)b.Shape);
        if (c == 0) c = a.Floor.CompareTo(b.Floor);
        if (c == 0) c = a.FillMat.CompareTo(b.FillMat);
        if (c == 0) c = a.FillAmt.CompareTo(b.FillAmt);
        return c;
    });

    // Symbols that mean something to the format, or would let a grid row read "end".
    private const string NeverCell = " .=\"e";
    private const string CellPool = "abcdfghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789#%&*@$?<>[]{}()'`/\\,";
    private static readonly (char, char)[] WallPairs = { ('-', '|'), ('~', '!'), ('_', ':'), ('^', ';') };

    private static SortedDictionary<CellKind, char> AssignCells(HashSet<CellKind> kinds, Legend hints, MaterialTable mats)
    {
        var result = new SortedDictionary<CellKind, char>(KindOrder);
        var used = new HashSet<char>();
        var ordered = kinds.OrderBy(k => k, KindOrder).ToList();
        foreach (var kind in ordered)
            if (hints.Cells.TryGetValue(kind, out char c) && !NeverCell.Contains(c) && !char.IsWhiteSpace(c) && used.Add(c))
                result[kind] = c;
        // A plain block gets the first letter of its material where that is free.
        foreach (var kind in ordered)
        {
            if (result.ContainsKey(kind) || kind.Shape != CellShape.Full || kind.FillAmt != 0 || kind.Floor != 0) continue;
            char c = char.ToLowerInvariant(mats[kind.Solid].Name[0]);
            if (!CellPool.Contains(c)) c = char.ToUpperInvariant(c);
            if (CellPool.Contains(c) && used.Add(c)) result[kind] = c;
        }
        int next = 0;
        foreach (var kind in ordered)
        {
            if (result.ContainsKey(kind)) continue;
            while (true)
            {
                // Past the plain symbols, accented letters go on for as long as anybody needs.
                char c = next < CellPool.Length ? CellPool[next] : (char)(0x00C0 + next - CellPool.Length);
                next++;
                if (next > CellPool.Length && !char.IsLetter(c)) continue;
                if (!used.Add(c)) continue;
                result[kind] = c;
                break;
            }
        }
        return result;
    }

    private static SortedDictionary<ushort, (char Along, char Across)> AssignWalls(SortedSet<ushort> mats, Legend hints)
    {
        var result = new SortedDictionary<ushort, (char, char)>();
        var used = new HashSet<char> { ' ', '.', '=', '"', 'e' };
        foreach (ushort mat in mats)
            if (hints.Walls.TryGetValue(mat, out var pair) && !used.Contains(pair.Along) && !used.Contains(pair.Across) &&
                !char.IsWhiteSpace(pair.Along) && !char.IsWhiteSpace(pair.Across))
            {
                used.Add(pair.Along);
                used.Add(pair.Across);
                result[mat] = pair;
            }
        int nextPair = 0;
        char letter = 'A';
        foreach (ushort mat in mats)
        {
            if (result.ContainsKey(mat)) continue;
            while (nextPair < WallPairs.Length && (used.Contains(WallPairs[nextPair].Item1) || used.Contains(WallPairs[nextPair].Item2))) nextPair++;
            if (nextPair < WallPairs.Length)
            {
                result[mat] = WallPairs[nextPair];
                used.Add(WallPairs[nextPair].Item1);
                used.Add(WallPairs[nextPair].Item2);
                continue;
            }
            while (used.Contains(letter) || !char.IsLetter(letter)) letter++;
            used.Add(letter);
            result[mat] = (letter, letter);
        }
        return result;
    }

    private static void WriteLegend(StringBuilder sb, SortedDictionary<CellKind, char> cells, SortedDictionary<ushort, (char Along, char Across)> walls, MaterialTable mats)
    {
        if (cells.Count == 0 && walls.Count == 0) return;
        sb.Append("\nlegend\n");
        foreach (var (kind, symbol) in cells)
        {
            sb.Append(symbol).Append(" =");
            if (kind.Solid != 0) sb.Append(" solid ").Append(MaterialName(mats[kind.Solid])).Append(kind.Shape == CellShape.Slab ? " slab" : "");
            if (kind.FillAmt != 0) sb.Append(" fill ").Append(MaterialName(mats[kind.FillMat])).Append(Inv($" {kind.FillAmt}"));
            if (kind.Floor != 0) sb.Append(" floor ").Append(MaterialName(mats[kind.Floor]));
            sb.Append('\n');
        }
        foreach (var (mat, (along, across)) in walls)
        {
            sb.Append(along);
            if (across != along) sb.Append(' ').Append(across);
            sb.Append(" = wall ").Append(MaterialName(mats[mat])).Append('\n');
        }
        sb.Append("end\n");
    }

    // ---- layers ----

    private static (string? Head, List<string>? Rows) StructureBlock(Level level, int y, bool split,
        SortedDictionary<CellKind, char> cellSymbols, SortedDictionary<ushort, (char Along, char Across)> wallSymbols)
    {
        var w = level.World;
        var b = level.Bounds;
        var cover = new Cover();
        bool walls = false;
        for (int z = b.Min.Z; z <= b.Max.Z + 1; z++)
        for (int x = b.Min.X; x <= b.Max.X + 1; x++)
        {
            var p = new Int3(x, y, z);
            if (x <= b.Max.X && z <= b.Max.Z && !Kind(p).IsEmpty) cover.Cell(x, y, z);
            if (z <= b.Max.Z && w.GetFace(p, Axis.X) != 0) { cover.WallX(x, y, z); walls = true; }
            if (x <= b.Max.X && w.GetFace(p, Axis.Z) != 0) { cover.WallZ(x, y, z); walls = true; }
        }
        if (cover.Box(b) is not { } crop) return (null, null);
        int x0 = crop.Min.X, z0 = crop.Min.Z, nx = crop.Max.X - x0 + 1, nz = crop.Max.Z - z0 + 1;
        var rows = new List<string>();
        string at = Inv($" at {x0},{z0}");

        if (!walls)
        {
            var line = new char[nx];
            for (int j = 0; j < nz; j++)
            {
                for (int i = 0; i < nx; i++) line[i] = Symbol(new Int3(x0 + i, y, z0 + j));
                rows.Add(new string(line));
            }
            return ("layer {y}" + at, rows);
        }

        char WallX(int i, int j) => w.GetFace(new Int3(x0 + i, y, z0 + j), Axis.X) is var m and not 0 ? wallSymbols[m].Across : ' ';
        char WallZ(int i, int j) => w.GetFace(new Int3(x0 + i, y, z0 + j), Axis.Z) is var m and not 0 ? wallSymbols[m].Along : ' ';
        var row = new char[2 * nx + 1];
        for (int j = 0; j <= nz; j++)
        {
            // The edge row above cell row j (and below the last one).
            for (int i = 0; i <= nx; i++)
            {
                bool post = (i > 0 && WallZ(i - 1, j) != ' ') || (i < nx && WallZ(i, j) != ' ') ||
                            (j > 0 && WallX(i, j - 1) != ' ') || (j < nz && WallX(i, j) != ' ');
                row[2 * i] = post ? '+' : ' ';
                if (i < nx) row[2 * i + 1] = WallZ(i, j);
            }
            rows.Add(new string(row).TrimEnd());
            if (j == nz) break;
            for (int i = 0; i <= nx; i++)
            {
                row[2 * i] = WallX(i, j);
                if (i < nx) row[2 * i + 1] = Symbol(new Int3(x0 + i, y, z0 + j));
            }
            rows.Add(new string(row).TrimEnd());
        }
        return ("plan {y}" + at, rows);

        CellKind Kind(Int3 p)
        {
            var kind = CellKind.At(w, p);
            return split ? kind with { FillMat = 0, FillAmt = 0 } : kind;
        }

        char Symbol(Int3 p)
        {
            var kind = Kind(p);
            return kind.IsEmpty ? '.' : cellSymbols[kind];
        }
    }

    /// <summary>One number grid per fill material present in the layer, in order of material id.</summary>
    private static string FillBlocks(Level level, int y)
    {
        var w = level.World;
        var b = level.Bounds;
        var crops = new SortedDictionary<ushort, Cover>();
        for (int z = b.Min.Z; z <= b.Max.Z; z++)
        for (int x = b.Min.X; x <= b.Max.X; x++)
        {
            var (mat, amt) = w.GetFill(new Int3(x, y, z));
            if (amt == 0) continue;
            crops.TryGetValue(mat, out var cover);
            cover.Cell(x, y, z);
            crops[mat] = cover;
        }
        var sb = new StringBuilder();
        foreach (var (mat, cover) in crops)
        {
            var crop = cover.Box(b)!.Value;
            sb.Append("\nfill ").Append(MaterialName(w.Materials[mat])).Append(Inv($" {y} at {crop.Min.X},{crop.Min.Z}\n"));
            for (int z = crop.Min.Z; z <= crop.Max.Z; z++)
            {
                for (int x = crop.Min.X; x <= crop.Max.X; x++)
                {
                    var (m, amt) = w.GetFill(new Int3(x, y, z));
                    string text = amt != 0 && m == mat ? amt.ToString(CultureInfo.InvariantCulture) : ".";
                    if (x > crop.Min.X) sb.Append(' ');
                    sb.Append(text.PadLeft(3));
                }
                sb.Append('\n');
            }
            sb.Append("end\n");
        }
        return sb.ToString();
    }

    // ---- words ----

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static void AppendData(StringBuilder sb, IReadOnlyDictionary<string, string> data, params string[] reserved)
    {
        foreach (var (key, value) in data)
        {
            if (Array.IndexOf(reserved, key) >= 0)
                throw new ArgumentException($"The data key '{key}' has a meaning of its own in a level file and cannot be used for free data here");
            sb.Append(' ').Append(Pair(key, value));
        }
    }

    internal static string Pair(string key, string value)
    {
        if (!LevelReader.IsKey(key)) throw new ArgumentException($"'{key}' cannot be written as a key in a level file: use letters, digits and _ - . : /");
        return key + "=" + Quoted(value, "a value", alwaysIfEmpty: true);
    }

    private static string Checked(string name, string what) =>
        LevelReader.IsName(name) ? name : throw new ArgumentException($"'{name}' cannot be written as {what} in a level file: it must not be empty, contain a comma or start with @");

    internal static string Word(string text, string what, bool reference = false)
    {
        if (!reference) Checked(text, what);
        // A bare word with = in it would read as key=value.
        return Quoted(text, what, alwaysIfEmpty: true, quoteEquals: true);
    }

    private static string Quoted(string text, string what, bool alwaysIfEmpty, bool quoteEquals = false)
    {
        bool quote = text.Length == 0 && alwaysIfEmpty || text.StartsWith("//", StringComparison.Ordinal);
        foreach (char c in text)
        {
            if (char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
                throw new ArgumentException($"{what} with a control character (U+{(int)c:X4}) cannot be written in a level file");
            if (char.IsWhiteSpace(c) || c == '"' || c == '\\' || (quoteEquals && c == '=')) quote = true;
        }
        if (!quote) return text;
        return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"";
    }
}
