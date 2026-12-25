using System.Diagnostics; using System.Globalization; using System.Text; using System.Text.RegularExpressions; using Sim; using Sim.Levels;
namespace Sim.Tests;
/// <summary>
/// Random levels, stamps, saves and damaged input, each checked against a calculation of its
/// own. Every test runs a fixed number of seeds, so a run is the same every time; set
/// LEVEL_FUZZ_SECS to a number of seconds to let each go on for that long instead, and
/// LEVEL_FUZZ_SEED to look at one seed of the damaged-text test.
/// </summary>
public class LevelFuzzTests
{
    static double Secs => double.Parse(Environment.GetEnvironmentVariable("LEVEL_FUZZ_SECS") ?? "0", CultureInfo.InvariantCulture);
    /// <summary>Goes on for a fixed number of rounds, or for the time asked for.</summary>
    static bool More(Stopwatch c, int done, int rounds) => Secs > 0 ? c.Elapsed.TotalSeconds < Secs : done < rounds;
    static World W() => new(MaterialTable.CreateDefault());
    static readonly string[] Cultures = { "", "de-DE", "tr-TR", "fa-IR", "sv-SE", "ar-SA" };
    static readonly string[] Bits = { "a", "Z", "ı", "İ", "é", "ß", "漢", "😀", " ", "  ", "\"", "\\", "//", "/", "=", ".", "..", ":", "#", "-", "end", "0", "1", "{y}", "\u2028", "\u00a0", "'", "+", "@" };
    static string Text(Random r, bool name) { while (true) { var s = string.Concat(Enumerable.Range(0, r.Next(name ? 1 : 0, 6)).Select(_ => Bits[r.Next(Bits.Length)])); if (!name || LevelReader.IsName(s)) return s; } }
    static string Key(Random r) => new[] { "k", "ä", "a.b", "x:1", "a/b", "_", "-", "İ", "ı", "I", "i", "漢", "9" }[r.Next(13)] + r.Next(3);
    static Dictionary<string, string> Data(Random r) { var d = new Dictionary<string, string>(); for (int i = r.Next(4); i > 0; i--) { var v = Text(r, false); d[Key(r)] = NamedData.References(v).Count > 0 ? "x" : v; } return d; }
    static int? Dir(Random r) => r.Next(3) switch { 0 => null, 1 => 90 * r.Next(4), _ => r.Next(-720, 720) };

    static Level Make(Random r)
    {
        var t = MaterialTable.CreateDefault(); int extra = r.Next(4) == 0 ? 25 : r.Next(3);
        for (int i = 0; i < extra; i++) { var k = (MaterialKind)r.Next(3); t.Add(new((r.Next(2) == 0 ? "ä" : "m") + i, k, r.NextSingle(), r.NextSingle(), r.NextSingle(), r.Next(2) == 0, (byte)r.Next(256)) { WadeLimit = (byte)r.Next(256), Conductivity = (byte)r.Next(128) }); }
        if (r.Next(3) == 0) t.Override(t[t.Id("sand")] with { Repose = (byte)r.Next(256), R = r.NextSingle() });
        var w = new World(t) { AmbientTemperatureUnits = r.Next(-31000, 300000) };
        int big = r.Next(3) == 0 ? 1 << r.Next(8, 31) : 40; Int3 o = new(r.Next(-big, big), r.Next(-big, big), r.Next(-big, big)); Int3 size = new(r.Next(1, 24), r.Next(1, 8), r.Next(1, 24));
        Int3 Any(int more = 0) => o + new Int3(r.Next(size.X + more), r.Next(size.Y), r.Next(size.Z + more));
        ushort Mat() { while (true) { var m = (ushort)r.Next(1, t.Count); if (t[m].Kind != MaterialKind.Gas) return m; } }
        int n = r.Next(5) == 0 ? r.Next(3) : r.Next(600); byte Amt() => (byte)r.Next(1, 256); bool few = r.Next(2) == 0;
        for (int i = 0; i < n; i++) switch (r.Next(6))
        {
            case 0: w.SetSolid(Any(), Mat()); break; case 1: w.SetSolid(Any(), Mat(), CellShape.Slab); break; case 2: w.SetFill(Any(), Mat(), few ? (byte)(r.Next(1, 4) * 60) : Amt()); break;
            case 3: { var p = Any(1); if (p.Z < o.Z + size.Z) w.SetFace(p, Axis.X, Mat()); break; } case 4: w.SetFace(Any(), Axis.Y, Mat()); break; default: { var p = Any(1); if (p.X < o.X + size.X) w.SetFace(p, Axis.Z, Mat()); break; }
        }
        var l = new Level(w, new Box3(o, o + size - new Int3(1, 1, 1)));
        for (int i = r.Next(4); i > 0; i--) w.Zones.Set(new Zone(Text(r, true), Enumerable.Range(0, r.Next(1, 4)).Select(_ => Box3.Of(Any(), Any())), Enumerable.Range(0, r.Next(3)).Select(_ => Text(r, true)), Data(r)));
        for (int i = r.Next(4); i > 0; i--) w.Markers.Set(new Marker(Text(r, true), Any(), Dir(r), Data(r)));
        for (int i = r.Next(3); i > 0; i--) w.Routes.Set(new Route(Text(r, true), Enumerable.Range(0, r.Next(1, 5)).Select(_ => w.Markers.Count > 0 && r.Next(2) == 0 && w.Markers.All[r.Next(w.Markers.Count)] is var m ? new RoutePoint(m.Cell, m.Facing, m.Name) : new RoutePoint(Any(), Dir(r) is { } f ? Facing.Normalize(f) : null)), Data(r)));
        for (int i = r.Next(6); i > 0; i--) l.Add(new LevelObject(Text(r, true), Any(), Dir(r), r.Next(2) == 0 ? null : (Side)r.Next(6), Data(r)));
        for (int i = r.Next(3); i > 0; i--) l.Settings[Key(r)] = Text(r, false);
        if (r.Next(2) == 0) l.Name = Text(r, true);
        return l;
    }
    static string D(IReadOnlyDictionary<string, string> d) => string.Join(";", d.Select(p => $"[{p.Key}]=[{p.Value}]"));
    static string Rest(Level l) => string.Join("\n", l.Zones.All.Select(z => $"zone {z.Name} {string.Join(" ", z.Boxes)} {string.Join(",", z.Tags)} {D(z.Data)}").Concat(l.Markers.All.Select(m => $"marker {m.Name} {m.Cell} {m.Facing} {D(m.Data)}"))
        .Concat(l.Routes.All.Select(x => $"route {x.Name} {string.Join(" ", x.Points)} {D(x.Data)}")).Concat(l.Objects.Select(x => $"object {x.Type} {x.Cell} {x.Facing} {x.Face} {D(x.Data)}")).Append(D(l.Settings)).Append(l.Name).Append(l.Bounds.ToString()).Append(l.World.AmbientTemperatureUnits.ToString())
        .Concat(Enumerable.Range(1, l.World.Materials.Count - 1).Select(i => l.World.Materials[(ushort)i]).Select(m => $"{m.Name} {m.Kind} {m.R:R} {m.G:R} {m.B:R} {m.Destructible} {m.Repose} {m.WadeLimit} {m.Conductivity}")));

    [Fact] public void RandomLevelsSurviveText()
    {
        var c = Stopwatch.StartNew(); int n = 0; long cells = 0; var bad = new Dictionary<string, (int N, int Seed)>(); var old = CultureInfo.CurrentCulture;
        try
        {
            for (int seed = 1; More(c, n, 150); seed++, n++)
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(Cultures[seed % Cultures.Length]); var r = new Random(seed); var l = Make(r);
                try
                {
                    string text = LevelWriter.Write(l); if (seed % 4 == 1) text = text.Replace("\n", "\r\n"); var b = LevelReader.Read(text);
                    if (LevelSupport.FirstDifference(l.World, b.World) is { } d) throw new Exception("cells differ " + (seed < 0 ? d : "")); cells += LevelSupport.CellsCompared(l.World, b.World);
                    if (Rest(l) != Rest(b)) { var x = Rest(l).Split('\n').Zip(Rest(b).Split('\n')).First(p => p.First != p.Second); throw new Exception("rest differs: " + x.First.Split(' ')[0] + (bad.Count < 3 ? x.ToString() : "")); }
                    if (LevelWriter.Write(b) != text.Replace("\r\n", "\n")) throw new Exception("text differs");
                    CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; if (LevelWriter.Write(l) != text.Replace("\r\n", "\n")) throw new Exception("text depends on culture");
                }
                catch (Exception e) { string m = e.GetType().Name + " " + Regex.Replace(e.Message, @"-?\d+", "N"); bad[m] = (bad.GetValueOrDefault(m).N + 1, seed); }
            }
        }
        finally { CultureInfo.CurrentCulture = old; }
        Assert.True(bad.Count == 0, $"roundtrip: {n} levels, {cells} cells; " + string.Join(" | ", bad.OrderByDescending(p => p.Value.N).Take(12).Select(p => $"{p.Value} {p.Key}")));
    }

    static string Mutate(Random r, string s, string[] pool)
    {
        var b = new StringBuilder(s);
        for (int k = r.Next(1, 5); k > 0 && b.Length > 0; k--)
        {
            int i = r.Next(b.Length);
            switch (r.Next(9))
            {
                case 0: b.Remove(i, Math.Min(r.Next(1, 6), b.Length - i)); break;
                case 1: b.Insert(i, Bits[r.Next(Bits.Length)]); break;
                case 2: b[i] = (char)r.Next(0, r.Next(2) == 0 ? 128 : 65536); break;
                case 3: b.Length = i; break;
                case 4: b.Insert(i, new[] { "\t", "\r", "\0", "\n", ",", "2147483647", "-2147483648", "99999999999", "\"", "@", "end\n", "end prefab\n", "legend\n", "prefab p\nsize 2 2 2\n", "prefab o from p\nwithout marker m\n" }[r.Next(15)]); break;
                default:
                    var lines = b.ToString().Split('\n').ToList(); int x = r.Next(lines.Count), y = r.Next(lines.Count);
                    switch (r.Next(5))
                    {
                        case 0: lines.RemoveAt(x); break; case 1: lines.Insert(y, lines[x]); break; case 2: (lines[x], lines[y]) = (lines[y], lines[x]); break; case 3: lines.Insert(x, pool[r.Next(pool.Length)]); break;
                        default: var w = lines[x].Split(' ').ToList(); if (w.Count > 1) { if (r.Next(2) == 0) w.RemoveAt(r.Next(w.Count)); else w[r.Next(w.Count)] = pool[r.Next(pool.Length)].Split(' ')[^1]; } lines[x] = string.Join(" ", w); break;
                    }
                    b.Clear().Append(string.Join("\n", lines)); break;
            }
        }
        return b.ToString();
    }
    static bool Same(World a, World b)
    {
        foreach (var cc in a.Chunks.Keys.Concat(b.Chunks.Keys).Distinct())
        {
            var x = a.Chunks.GetValueOrDefault(cc) ?? new Chunk(); var y = b.Chunks.GetValueOrDefault(cc) ?? new Chunk();
            if (!x.Solid.AsSpan().SequenceEqual(y.Solid) || !x.Shape.AsSpan().SequenceEqual(y.Shape) || !x.FillMat.AsSpan().SequenceEqual(y.FillMat) || !x.FillAmt.AsSpan().SequenceEqual(y.FillAmt) || !x.FaceX.AsSpan().SequenceEqual(y.FaceX) || !x.FaceY.AsSpan().SequenceEqual(y.FaceY) || !x.FaceZ.AsSpan().SequenceEqual(y.FaceZ)) return false;
        }
        return true;
    }
    [Theory] [InlineData(1)] [InlineData(2)] public void DamagedTextGivesAFormatErrorWithAPlace(int part)
    {
        string design = Regex.Match(File.ReadAllText(Path.Combine(LevelSupport.LevelsFolder(), "..", "DESIGN.md")).Replace("\r", ""), "```level\n(.*?)```", RegexOptions.Singleline).Groups[1].Value; Assert.True(design.Length > 500);
        string extra = "level 1\nsize 9 4 9\nlegend\n# = solid stone\ns = solid wood slab fill snow 9 floor roof\n- | = wall brick\nend\nprefab p\nsize 3 2 2\nplan 0\n+-+-+-+\n|# s .|\n+ + + +\n|. . .|\n+-+-+-+\nend\nstamp q 0,0,0\nmarker m 1,0,1 facing=e to=@z\nzone z 0,0,0..1,1,1 tags=a,b\nroute r @m 1,1,1:45\nobject door 0,0,0 face=s of=@m,@r\nend prefab\nstamp p 0,0,0 rot=90 as=a\nstamp p 4,1,4 mirror=z rot=270 as=b mode=replace\nwall none 0,0,0..3,3,3 around up\nstairs wood 1,0,1 e 4\nfill snow 0..1 at 7,7\n1 .\n255 0\nend\n";
        const string q = "level 1\nsize 1 1 1\nbox # 0,0,0\nlegend\n# = solid sand\nend\n"; string good = "level 1\nlegend\n# = solid sand\nend\nsize 1 1 1\nbox # 0,0,0\n";
        var files = new[] { design, extra, File.ReadAllText(Path.Combine(LevelSupport.LevelsFolder(), "heist-museum.level")), File.ReadAllText(Path.Combine(LevelSupport.LevelsFolder(), "snow-corner-house.level")), good };
        LevelReader.Read(design); LevelReader.Read(extra, new LevelReadOptions { Prefabs = _ => good });
        var pool = files.SelectMany(f => f.Split('\n')).Where(l => l.Trim().Length > 0).ToArray(); var c = Stopwatch.StartNew(); int n = 0, ok = 0, err = 0, refused = 0, seed = Show >= 0 ? Show : part * 1000000; int rounds = Show >= 0 ? 1 : 1500; double worst = 0; var bad = new Dictionary<string, (int N, int Seed)>(); string? now = null; var clock = new Stopwatch(); bool done = false;
        var th = new Thread(() =>
        {
            for (; More(c, n, rounds); seed++, n++)
            {
                var r = new Random(seed); string text = Mutate(r, files[r.Next(12) switch { 0 => 2, 1 => 3, var v => v & 1 }], pool), pre = r.Next(2) == 0 ? good : Mutate(r, r.Next(3) == 0 ? q : r.Next(2) == 0 ? good : extra, pool);
                if (Regex.Matches(text + "\n" + pre, @"^\s*size\s+([0-9]+)\s+([0-9]+)\s+([0-9]+)", RegexOptions.Multiline).Any(m => double.Parse(m.Groups[1].Value) * double.Parse(m.Groups[2].Value) * double.Parse(m.Groups[3].Value) > 300000)) continue;
                now = text; clock.Restart();
                try
                {
                    Level l;
                    try { l = LevelReader.Read(text, new LevelReadOptions { Prefabs = x => pre }); ok++; }
                    catch (LevelFormatException e)
                    {
                        err++; var src = (e.File == "level" ? text : pre).Split('\n'); if (e.Line < 1 || e.Line > src.Length || e.Column < 1 || e.Column > src[e.Line - 1].Length + 1) throw new Exception($"place outside the text: {e.Message.Split(':')[1]}"); continue;
                    }
                    string t; try { t = LevelWriter.Write(l); } catch (ArgumentException e) { refused++; string m = "WRITER REFUSES " + Regex.Replace(e.Message, "'.*?'", "X", RegexOptions.Singleline); bad[m] = (bad.GetValueOrDefault(m).N + 1, seed); continue; }
                    var b = LevelReader.Read(t); if (!Same(l.World, b.World)) throw new Exception("cells differ after writing" + (Show >= 0 ? ": " + LevelSupport.FirstDifference(l.World, b.World) + "\n" + text + "\n=====PRE\n" + pre + "\n=====WRITTEN\n" + t : "")); if (LevelWriter.Write(b) != t) throw new Exception("text not canonical");
                }
                catch (Exception e) { string m = e.GetType().Name + " " + Regex.Replace(e.Message, @"-?\d+", "N"); if (m.Length > 150 && Show < 0) m = m[..150]; bad[m] = (bad.GetValueOrDefault(m).N + 1, seed); }
                finally { worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds); }
            }
            done = true;
        }) { IsBackground = true }; th.Start(); th.Join(TimeSpan.FromSeconds(Secs + 120));
        Assert.True(done, "still reading after two minutes:\n" + now);
        Assert.True(bad.Count == 0, $"mutate {part}: {n} texts, {ok} read, {err} errors, {refused} writer refused, worst {worst:0} ms (seed {seed}); " + string.Join(" | ", bad.OrderByDescending(p => p.Value.N).Take(15).Select(p => $"{p.Value} {p.Key}")));
    }

    /// <summary>Own arithmetic: doubled coordinates of centres, mirror first, then clockwise turns (north to east).</summary>
    static (int X, int Z) Turn(int X, int Z, int sx, int sz, int turns, bool mirror) { if (mirror) X = 2 * sx - X; for (int i = 0; i < turns; i++) { (X, Z) = (2 * sz - Z, X); (sx, sz) = (sz, sx); } return (X, Z); }
    [Fact] public void StampsAgreeWithAnIndependentCalculation()
    {
        var c = Stopwatch.StartNew(); int n = 0; long faces = 0, things = 0; var bad = new Dictionary<string, (int, int)>();
        for (int seed = 1; More(c, n, 400); seed++, n++)
        {
            var r = new Random(seed); int turns = seed % 4; bool mirror = seed / 4 % 2 == 1, replace = seed / 8 % 2 == 1;
            try
            {
                var t = MaterialTable.CreateDefault(); Int3 s = new(r.Next(1, 7), r.Next(1, 4), r.Next(1, 7)), po = new(r.Next(-40, 40), r.Next(-9, 9), r.Next(-40, 40)); var pw = new World(t); var p = new Level(pw, new Box3(po, po + s - new Int3(1, 1, 1)));
                var dw = new World(t); Int3 lo = new(r.Next(-30, 0), -5, r.Next(-30, 0)); var dst = new Level(dw, new Box3(lo, lo + new Int3(19, 9, 19))); ushort M() => (ushort)r.Next(1, 9);
                void Cell(World w, Int3 q) { switch (r.Next(4)) { case 0: w.SetSolid(q, M()); break; case 1: w.SetSolid(q, M(), CellShape.Slab); w.SetFill(q, 6, (byte)r.Next(1, 256)); break; case 2: w.SetFill(q, 8, (byte)r.Next(1, 256)); break; } if (r.Next(3) == 0) w.SetFace(q, Axis.Y, M()); }
                for (int y = 0; y < s.Y; y++) for (int z = 0; z <= s.Z; z++) for (int x = 0; x <= s.X; x++) { var q = po + new Int3(x, y, z); if (x < s.X && z < s.Z) Cell(pw, q); if (z < s.Z && r.Next(2) == 0) pw.SetFace(q, Axis.X, M()); if (x < s.X && r.Next(2) == 0) pw.SetFace(q, Axis.Z, M()); }
                for (int i = 0; i < 600; i++) { var q = lo + new Int3(r.Next(20), r.Next(10), r.Next(20)); Cell(dw, q); if (r.Next(2) == 0) dw.SetFace(q, r.Next(2) == 0 ? Axis.X : Axis.Z, M()); }
                Int3 ts = turns % 2 == 0 ? s : new(s.Z, s.Y, s.X); Int3 at = lo + new Int3(r.Next(20 - ts.X + 1), r.Next(10 - ts.Y + 1), r.Next(20 - ts.Z + 1));
                (ushort, CellShape, ushort, byte, ushort) C(World w, Int3 q) { var f = w.GetFill(q); return (w.GetSolid(q), w.GetShape(q), f.Mat, f.Amt, w.GetFace(q, Axis.Y)); }
                // what should be there: a copy of the target with everything of the fragment put in by centre
                var wantC = new Dictionary<Int3, (ushort S, CellShape Sh, ushort F, byte A, ushort Fl)>(); var wantF = new Dictionary<(int, int, int), ushort>(); // faces by doubled centre x,z
                for (int y = -1; y < 11; y++) for (int z = -1; z < 22; z++) for (int x = -1; x < 22; x++) { var q = lo + new Int3(x, y, z); wantC[q] = C(dw, q); wantF[(2 * q.X, q.Y, 2 * q.Z + 1)] = dw.GetFace(q, Axis.X); wantF[(2 * q.X + 1, q.Y, 2 * q.Z)] = dw.GetFace(q, Axis.Z); }
                Int3 Map(Int3 q) { var (X, Z) = Turn(2 * (q.X - po.X) + 1, 2 * (q.Z - po.Z) + 1, s.X, s.Z, turns, mirror); return new(at.X + (X - 1) / 2, at.Y + q.Y - po.Y, at.Z + (Z - 1) / 2); }
                for (int y = 0; y < s.Y; y++) for (int Z = 0; Z <= 2 * s.Z; Z++) for (int X = 0; X <= 2 * s.X; X++)
                {
                    bool ox = X % 2 == 1, oz = Z % 2 == 1; if (!ox && !oz) continue; var q = po + new Int3(X / 2, y, Z / 2);
                    if (ox && oz)
                    {
                        var k = C(pw, q); var m = Map(q); var g = wantC[m];
                        if (replace) g = k; else { if (k.Item1 != 0) { g.S = k.Item1; g.Sh = k.Item2; if (g.Sh == CellShape.Full) { g.F = 0; g.A = 0; } } if (k.Item4 != 0 && !(g.S != 0 && g.Sh == CellShape.Full)) { g.F = k.Item3; g.A = k.Item4; } if (k.Item5 != 0) g.Fl = k.Item5; }
                        wantC[m] = g;
                    }
                    else { ushort f = pw.GetFace(q, ox ? Axis.Z : Axis.X); if (f == 0 && !replace) continue; var (A, B) = Turn(X, Z, s.X, s.Z, turns, mirror); wantF[(2 * at.X + A, at.Y + y, 2 * at.Z + B)] = f; faces++; }
                }
                // things: a face-mounted lamp per side, a marker with direction, a route, a zone
                Int3 In() => po + new Int3(r.Next(s.X), r.Next(s.Y), r.Next(s.Z)); (int X, int Z)[] off = { (0, -1), (1, 0), (0, 1), (-1, 0) };
                var objs = new List<(Int3 C, int Dir, Int3 Want, int WX, int WZ)>(); for (int i = 0; i < 4; i++) { var q = In(); int d = r.Next(4); p.Add(new LevelObject("lamp", q, d * 90, (Side)d, new Dictionary<string, string> { ["n"] = "@m", ["i"] = i.ToString() })); var a = Map(q); var b2 = Turn(2 * (q.X - po.X) + 1 + 2 * off[d].X, 2 * (q.Z - po.Z) + 1 + 2 * off[d].Z, s.X, s.Z, turns, mirror); var a2 = Turn(2 * (q.X - po.X) + 1, 2 * (q.Z - po.Z) + 1, s.X, s.Z, turns, mirror); objs.Add((q, d, a, (b2.X - a2.X) / 2, (b2.Z - a2.Z) / 2)); }
                pw.Markers.Set(new Marker("m", In(), 30)); Int3 z0 = In(), z1 = In(); pw.Zones.Set(new Zone("z", new[] { Box3.Of(z0, z1) }, null, new Dictionary<string, string> { ["r"] = "@m,@z,@r" })); pw.Routes.Set(new Route("r", new[] { new RoutePoint(pw.Markers["m"].Cell, 30, "m"), new RoutePoint(In(), 200) }));
                if (r.Next(2) == 0) { var p2 = LevelReader.Read(LevelWriter.Write(p)); if (r.Next(2) == 0) p = p2; } // the text of a prefab stamps alike
                dst.Stamp(p, at, new LevelTransform(turns, mirror), replace ? StampMode.Replace : StampMode.Merge, "a b");
                foreach (var (q, k) in wantC) if (C(dw, q) != (k.S, k.Sh, k.F, k.A, k.Fl)) throw new Exception("cell");
                foreach (var (q, m) in wantF) { bool isX = q.Item1 % 2 == 0; var cell = new Int3(q.Item1 >> 1, q.Item2, q.Item3 >> 1); if (dw.GetFace(cell, isX ? Axis.X : Axis.Z) != m) throw new Exception("face"); }
                int Deg(int d) => ((mirror ? 360 - d : d) + 90 * turns) % 360;
                if (dw.Markers["a b.m"].Cell != Map(pw.Markers["m"].Cell) || dw.Markers["a b.m"].Facing != Deg(30)) throw new Exception("marker"); if (dw.Routes["a b.r"].Points[1] != new RoutePoint(Map(pw.Routes["r"].Points[1].Cell), Deg(200)) || dw.Routes["a b.r"].Points[0].Marker != "a b.m") throw new Exception("route");
                if (!Box3.Of(z0, z1).Cells().Select(Map).ToHashSet().SetEquals(dw.Zones["a b.z"].Cells())) throw new Exception("zone"); if (dw.Zones["a b.z"].Data["r"] != "@a b.m,@a b.z,@a b.r" || dst.BrokenReferences().Count > 0) throw new Exception("refs");
                for (int i = 0; i < 4; i++)
                {
                    var o = dst.Objects[i]; var w = objs[i]; Side side = (w.WX, w.WZ) switch { (0, -1) => Side.North, (1, 0) => Side.East, (0, 1) => Side.South, _ => Side.West }; if (o.Cell != w.Want || o.Face != side || o.Facing != 90 * (int)side) throw new Exception("object");
                    try { var e = LevelEntities.SpawnOne(dw, o); things++; var f = new FaceRef(e.Cell, e.Axis); if (new[] { f.Cell, f.Opposite }[e.Side == FaceSide.Positive ? 0 : 1] != w.Want || f != FaceRef.Between(w.Want, w.Want + new Int3(w.WX, 0, w.WZ))) throw new Exception("lamp"); } catch (InvalidOperationException e) when (e.Message.Contains("on that face already")) { }
                }
            }
            catch (Exception e) { bad[e.GetType().Name + " " + e.Message] = (bad.GetValueOrDefault(e.GetType().Name + " " + e.Message).Item1 + 1, seed); }
        }
        Assert.True(bad.Count == 0, $"stamps: {n} stamps, {faces} walls, {things} lamps spawned; " + string.Join(" | ", bad.Take(12).Select(p => $"{p.Value} {p.Key}")));
    }

    static string Places(World w) => string.Join("\n", w.Zones.All.Select(z => $"{z.Name} {string.Join(" ", z.Boxes)} {string.Join(",", z.Tags)} {D(z.Data)}").Concat(w.Markers.All.Select(m => $"{m.Name} {m.Cell} {m.Facing} {D(m.Data)}")).Concat(w.Routes.All.Select(x => $"{x.Name} {string.Join(" ", x.Points)} {D(x.Data)}")));
    [Fact] public void PlacesUnderHandlersSaveAndLoad()
    {
        var c = Stopwatch.StartNew(); int n = 0, saves = 0, inLoad = 0; var bad = new Dictionary<string, (int, int)>();
        for (int seed = 1; More(c, n, 150); seed++, n++)
        {
            var r = new Random(seed); World Fresh() { var x = W(); _ = new Simulation(x); return x; } var w = Fresh(); var files = new List<byte[]>(); int depth = 0; bool loading = false;
            Int3 P() => new(r.Next(-40, 40), r.Next(-20, 20), r.Next(-40, 40)); string N() => "n" + r.Next(6) + Bits[r.Next(Bits.Length)];
            void Edit() { switch (r.Next(9)) { case 0: case 1: { var a = P(); w.Zones.Set(new Zone(N(), Enumerable.Range(0, r.Next(1, 3)).Select(_ => Box3.Of(P(), P())), new[] { Text(r, false), "t" }, Data(r))); break; } case 2: w.Zones.Remove(w.Zones.Count > 0 ? w.Zones.All[r.Next(w.Zones.Count)].Name : "x"); break; case 3: w.Markers.Set(new Marker(N(), P(), Dir(r), Data(r))); break; case 4: w.Routes.Set(new Route(N(), new[] { new RoutePoint(P(), r.Next(360), Text(r, false)), new RoutePoint(P()) }, Data(r))); break; case 5: if (r.Next(4) == 0) w.Zones.Clear(); break; case 6: if (r.Next(4) == 0) w.Markers.Clear(); break; case 7: w.Routes.Remove(w.Routes.Count > 0 ? w.Routes.All[0].Name : ""); break; default: w.SetFill(P(), 6, 99); break; } }
            void On(string _) { if (r.Next(3) == 0 && files.Count < 6) { files.Add(LoadFixTests.Saved(w)); if (loading) inLoad++; } if (depth < 3 && r.Next(3) == 0) { depth++; Edit(); depth--; } }
            w.Zones.Changed += On; w.Markers.Changed += On; w.Routes.Changed += On;
            try
            {
                for (int i = 0; i < 25; i++)
                {
                    Edit(); var q = P(); var got = new List<Zone>(); w.Zones.At(q, got); if (!got.SequenceEqual(w.Zones.All.Where(z => z.Contains(q)))) throw new Exception("At differs"); if (w.Zones.FirstAt(q, "t") != got.FirstOrDefault()) throw new Exception("FirstAt differs");
                    if (i % 8 == 7) files.Add(LoadFixTests.Saved(w)); if (i == 15) { loading = true; LoadFixTests.Load(w, files[^1]); loading = false; }
                }
                foreach (var f in files) { saves++; var b = Fresh(); LoadFixTests.Load(b, f); if (!LoadFixTests.Unzip(LoadFixTests.Saved(b)).SequenceEqual(LoadFixTests.Unzip(f))) throw new Exception("saved again differs"); }
            }
            catch (Exception e) { string m = e.GetType().Name + " " + e.Message; bad[m] = (bad.GetValueOrDefault(m).Item1 + 1, seed); }
        }
        Assert.True(bad.Count == 0, $"places: {n} rounds, {saves} saves ({inLoad} taken by handlers during a load); " + string.Join(" | ", bad.Take(12).Select(p => $"{p.Value} {p.Key}")));
    }
    [Fact] public void ADamagedPlacesBlockFailsOrMeansWhatItSays()
    {
        var c = Stopwatch.StartNew(); int n = 0, thrown = 0, loaded = 0; var bad = new Dictionary<string, (int, int)>();
        var src = W(); src.Zones.Set(new Zone("ab", new[] { new Box3(default, new(3, 3, 3)) }, new[] { "s", "t" }, new Dictionary<string, string> { ["k"] = "v", ["l"] = "w" })); src.Zones.Set(new Zone("ac", new[] { new Box3(default, default) })); src.Markers.Set(new Marker("m", default, 5)); src.Markers.Set(new Marker("n", default)); src.Routes.Set(new Route("r", new[] { new RoutePoint(default, 9, "m") }));
        byte[] good; { using var ms = new MemoryStream(); using var bw = new BinaryWriter(ms); PlacesSave(src, bw); good = ms.ToArray(); }
        for (int seed = 0; More(c, n, 4000); seed++, n++)
        {
            var r = new Random(seed); var b = good.ToList(); for (int k = r.Next(1, 3); k > 0; k--) switch (r.Next(4)) { case 0: b.RemoveRange(r.Next(b.Count), 1); break; case 1: b.Insert(r.Next(b.Count), (byte)r.Next(256)); break; default: b[r.Next(b.Count)] = (byte)(r.Next(3) == 0 ? r.Next(256) : r.Next(8)); break; }
            var bytes = b.ToArray(); var donor = W(); donor.AttachState(World.PlacesStateKey, 1, x => x.Write(bytes), (_, _) => () => { }); var f = LoadFixTests.Saved(donor);
            var w = W(); w.SetSolid(new(1, 1, 1), 2); w.Zones.Set(new Zone("old", new[] { new Box3(default, default) })); string before = Places(w); int events = 0; w.Zones.Changed += _ => events++;
            try { LoadFixTests.Load(w, f); loaded++; using var ms = new MemoryStream(); using var bw = new BinaryWriter(ms); PlacesSave(w, bw); if (!ms.ToArray().SequenceEqual(bytes)) bad["accepted, but saved again differs"] = (bad.GetValueOrDefault("accepted, but saved again differs").Item1 + 1, seed); }
            catch (InvalidDataException) { thrown++; if (Places(w) != before || events > 0 || w.GetSolid(new(1, 1, 1)) != 2) bad["changed by a failed load"] = (1, seed); }
            catch (Exception e) { bad[e.GetType().Name + e.Message] = (1, seed); }
        }
        Assert.True(bad.Count == 0, $"damage: {n} blocks, {thrown} refused, {loaded} loaded; " + string.Join(" | ", bad.Take(12).Select(p => $"{p.Value} {p.Key}")));
    }
    static void PlacesSave(World w, BinaryWriter to)
    {   // the block out of a real save, found by its key
        var raw = LoadFixTests.Unzip(LoadFixTests.Saved(w)); var key = new byte[] { 6 }.Concat(Encoding.UTF8.GetBytes("places")).ToArray(); int i = raw.AsSpan().LastIndexOf(key); int len = BitConverter.ToInt32(raw, i + 11); to.Write(raw, i + 15, len);
    }
    [Fact] public void ShowSeed()
    {
        if (Environment.GetEnvironmentVariable("LEVEL_FUZZ_SEED") is not { } sd) return; int seed = int.Parse(sd); Show = seed; try { DamagedTextGivesAFormatErrorWithAPlace(1); } finally { Show = -1; }
    }
    static int Show = -1;
}
