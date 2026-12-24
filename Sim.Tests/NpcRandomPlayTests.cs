using System.Text; using Sim; using Sim.Ai; using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;
namespace Sim.Tests;
/// <summary>Random play of the whole NPC layer, with handlers that interfere: they remove, reset, take over, save and load. Every step is given by (op, arg) numbers and by the state of the game, never by hidden state of the test, so a loaded game can be played on in step with the unbroken one.</summary>
public class NpcRandomPlayTests(ITestOutputHelper o)
{
    const int N = 26;
    static uint H(params long[] v) { ulong h = 14695981039346656037; foreach (long x in v) { h ^= (ulong)x; h *= 1099511628211; h ^= h >> 29; } return (uint)(h >> 7); }

    /// <summary>Uses whatever the list of things offers at present; keeps only an id, as a game must.</summary>
    sealed class UseThings : Behaviour
    {
        public UseThings() { Priority = 12; }
        private int _thing = -1, _with = -1; private long _until;
        Entity? Pick(NpcBrain b) => b.World.Entities.All.Where(e => e.Def.Verb("pray") != null || e.Def.Verb(VerbNames.Open) != null || e.Def.Verb(VerbNames.Take) != null && e.Placement == EntityPlacement.Cells).OrderBy(e => H(e.Id, b.Agent.Id)).FirstOrDefault();
        public override double Score(NpcBrain b) => (b.Director.Clock + b.Agent.Id * 40) % 600 < 330 && Pick(b) != null ? Priority : 0;
        public override void Update(NpcBrain b, double dt)
        {
            if (b.Director.Clock < _until) return;
            var t = _thing < 0 ? null : b.World.Entities.Get(_thing); var w = _with < 0 ? null : b.World.Entities.Get(_with);
            if (t == null) { t = Pick(b); if (t == null) return; _thing = t.Id; w = b.World.Entities.All.FirstOrDefault(e => e.Placement == EntityPlacement.Held && e.HolderId == b.Agent.Id); _with = w?.Id ?? -1; }
            string verb = t.Def.Verb("pray") != null ? "pray" : t.Def.Verb(VerbNames.Open) != null ? (t.IsOpen ? VerbNames.Close : VerbNames.Open) : VerbNames.Take;
            var s = b.Interact(t, verb, verb == "pray" ? w : null);
            if (s is WorkStatus.Done or WorkStatus.Failed) { _thing = _with = -1; _until = b.Director.Clock + 30; }
        }
    }

    static NpcArchetype[] Kinds()
    {
        Int3 C(int i) => new(2 + i * 7 % (N - 4), 1, 2 + i * 11 % (N - 4));
        Behaviour[][] sets =
        {
            new Behaviour[] { new Idle { Post = C(1), Facing = 1 }, new Investigate { UseGait = Gait.Sneak, LookSeconds = 1 }, new Pursue { UseGait = Gait.Run, SearchSeconds = 2 } },
            new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(C(2), 1), new(C(3)), new(C(4), .5, 2) }, Loop = false }, new Investigate { LookSeconds = 1 }, new Pursue { SearchSeconds = 3 }, new Acknowledge { Seconds = .5, CooldownSeconds = 3, Range = 6 } },
            new Behaviour[] { new Wander { Centre = C(5), Radius = 7, PauseMin = 0, PauseMax = 1 }, new WorkCells { Cells = Enumerable.Range(0, 8).Select(C).ToArray(), UseGait = Gait.Sneak }, new Flee { UseGait = Gait.Run, CalmSeconds = 2 } },
            new Behaviour[] { new Follow(), new UseThings(), new Investigate { LookSeconds = 1 } },
            new Behaviour[] { new StayWhile { Place = C(6), Facing = 3, Needed = b => b.Director.Clock % 500 < 200 }, new UseThings(), new WorkCells { Cells = Enumerable.Range(3, 9).Select(C).ToArray(), Allowed = b => b.Director.Clock % 700 > 100 }, new Pursue { UseGait = Gait.Run, SearchSeconds = 2, CatchCooldown = .3 }, new Wander { Centre = C(7) } },
            new Behaviour[] { new Patrol(), new GoToAndInteract { Target = b => b.Director.Clock % 400 < 200 ? C(9) : null }, new Acknowledge { Seconds = 1, CooldownSeconds = 0 } },
        };
        return sets.Select((s, i) => new NpcArchetype { Name = "kind" + i, Behaviours = s, ThinkInterval = new[] { 6, 1, 3, 5, 9, 2 }[i], ShoutLoudness = i % 2 * 14, ReactionSeconds = new[] { .5, 0, .05, 2, .3, 1 }[i], TurnSeconds = 1 + i, Senses = new SenseConfig { ViewRange = 9 + i, HearingThreshold = i % 3, MinLight = i % 2 * 20, DarkNoticeability = i * .1, MemorySeconds = 3 + i } }).ToArray();
    }

    sealed class Game
    {
        public Simulation Sim = null!; public NpcDirector Npcs = null!; public NpcArchetype[] Kinds = null!; public World W => Sim.World;
        public StringBuilder Log = new(); public List<byte[]> Inner = new(); public bool Handlers, SaveInside, LoadInside, Workers, RealTimeOnly; public byte[]? Checkpoint; public int Depth, Events; public Dictionary<string, int> Count = new();

        public void Expectations() { foreach (var b in Npcs.Brains.ToArray()) Expect(b); }
        void Expect(NpcBrain b) { for (int i = 0; i < 2; i++) { var c = new Int3(2 + (b.Agent.Id * 5 + i * 9) % (N - 4), 1, 2 + (b.Agent.Id * 3 + i * 4) % (N - 4)); var w = W; b.Expect("e" + i, c, () => w.GetFill(c).Amt < 40, .9); } }
        public void AddBrain(Agent a, int arg)
        {
            var r = new Random(arg); Int3 Any() => new(r.Next(N), 1, r.Next(N)); Agent Who() => Sim.Agents[r.Next(Sim.Agents.Count)];
            Expect(Npcs.Add(a, Kinds[Workers ? 2 + r.Next(3) : r.Next(Kinds.Length)], r.Next(3) == 0 ? null : Par(r)));
        }
        NpcParameters Par(Random r)
        {
            Int3 Any() => new(r.Next(N), 1, r.Next(N)); Agent Who() => Sim.Agents[r.Next(Sim.Agents.Count)]; bool B() => r.Next(2) == 0;
            return new NpcParameters { Waypoints = B() ? Enumerable.Range(0, r.Next(4)).Select(_ => new Waypoint(Any(), r.Next(3) * .4, B() ? r.NextDouble() * 9 : null)).ToArray() : null, Post = B() ? Any() : null, PostFacing = B() ? r.NextDouble() * 20 - 10 : null, Centre = B() ? Any() : null, Radius = B() ? r.Next(9) : null, Leader = B() ? Who() : null, Subject = B() ? Who() : null, Cells = B() ? Enumerable.Range(0, r.Next(5)).Select(_ => Any()).ToArray() : null };
        }

        /// <summary>What a handler does is a function of the event and the clock only.</summary>
        void On(string what, params long[] v)
        {
            Events++; Count[what] = Count.GetValueOrDefault(what) + 1;
            Log.Append(what).Append(string.Join(",", v)).Append('@').Append(Sim.Tick).Append(';');
            uint h = H(v.Append(Sim.Tick).Append(what[0]).Append(what.Length).ToArray());
            if (SaveInside && h % 23 == 0) Inner.Add(LoadFixTests.Saved(W));
            // A handler loads the checkpoint: whatever was under way ends there, and the game plays on from the file.
            if (LoadInside && Checkpoint != null && Depth == 0 && h % 157 == 5) { Count["loaded inside"] = Count.GetValueOrDefault("loaded inside") + 1; LoadFixTests.Load(W, Checkpoint); Expectations(); Npcs.Light?.InvalidateAll(); return; }
            if (!Handlers || Depth > 2 || h / 23 % 5 != 0) return;
            Depth++;
            try { Do((int)(h / 200 % 26), (int)(h / 7919), v.Length > 0 ? (int)v[0] : -1, inside: true); } finally { Depth--; }
            if (SaveInside && h % 11 == 0) Inner.Add(LoadFixTests.Saved(W));
        }
        public void Listen()
        {
            Npcs.AlertChanged += (a, x, y) => On("alert", a.Id, (int)x, (int)y); Npcs.TargetSpotted += (a, b) => On("spotted", a.Id, b.Id); Npcs.TargetSighted += (a, b, t) => On("sighted", a.Id, b.Id, t ? 1 : 0);
            Npcs.TargetLost += (a, b) => On("lost", a.Id, b.Id); Npcs.GaveUp += (a, b) => On("gaveup", a.Id, b.Id); Npcs.Caught += (a, b) => On("caught", a.Id, b.Id);
            Npcs.NoiseHeard += (a, n, l) => On("heard", a.Id, (int)n.Kind, (long)(l * 1000)); Npcs.BehaviourChanged += (a, x, y) => On("behaviour", a.Id, x?.Name.Length ?? 0, y?.Name.Length ?? 0);
            Npcs.Acknowledged += (a, b) => On("ack", a.Id, b.Id); Npcs.WaypointReached += (a, i) => On("waypoint", a.Id, i); Npcs.StimulusNoticed += (a, c, k) => On("stimulus", a.Id, c.X, c.Z, (int)k); Npcs.ExpectationBroken += (a, e) => On("broken", a.Id, e.Name[1]);
            Sim.Scooped += (a, n) => On("scoop", a.Id, n); Sim.Interacted += (a, e, v) => On("used", a.Id, e.Id, v.Length); Sim.NoiseEmitted += n => On("noise", n.Source?.Id ?? -1, (int)n.Kind);
            Sim.TurnStarted += a => On("turn", a.Id); Sim.TurnEnded += a => On("turnend", a.Id); Sim.ModeChanged += m => On("mode", (int)m);
        }

        public void Do(int op, int arg, int whom = -1, bool inside = false)
        {
            var r = new Random(arg); Int3 Any() => new(r.Next(N), 1, r.Next(N)); if (Sim.Agents.Count == 0) return;
            Agent Who() => Sim.Agents[r.Next(Sim.Agents.Count)]; var a = whom >= 0 && whom < Sim.Agents.Count && r.Next(3) > 0 ? Sim.Agents[whom] : Who(); var b = Npcs.BrainOf(a); var w = W;
            if (Workers && op is (1 or 7 or 8 or 9 or 13 or 19 or 22)) op = 15; if (RealTimeOnly && op == 14) return;
            switch (op)
            {
                case 0: if (Sim.Mode == TimeMode.RealTime || Sim.ActiveAgent == a) Sim.OrderMove(a, Any()); break;
                case 1: Sim.EmitNoise(new Vec3d(r.Next(N) + .5, 1.5, r.Next(N) + .5), r.Next(25), r.Next(2) == 0 ? a : null, (NoiseKind)r.Next(3)); break;
                case 2: if (r.Next(3) == 0) Npcs.Remove(a); break;
                case 3: if (a.Id > 1) AddBrain(a, r.Next()); break;
                case 4: if (b != null) b.Control = (BrainControl)(r.Next(4) % 3); break;
                case 5: Npcs.SetGait(a, (Gait)r.Next(3)); break;
                case 6: Npcs.SetGaitProfile(a, GaitProfile.Around(1 + r.Next(5), r.Next(12))); break;
                case 7: case 8: Npcs.RaiseStimulus(Any(), (InterestKind)r.Next(3), r.Next(3) == 0 ? r.Next(20) : r.NextDouble(), r.Next(2) == 0, r.Next(2) == 0 ? a : null); break;
                case 9: b?.Reveal(Who(), Any()); break;
                case 10: if (b is { Percepts.Count: > 0 }) b.Forget(b.Percepts[r.Next(b.Percepts.Count)].Target); break;
                case 11: b?.Reset(); break;
                case 12: Sim.Teleport(a, Any()); break;
                case 13: Sim.Factions.Set(r.Next(4), r.Next(4), (Relation)r.Next(3), r.Next(2) == 0); break;
                case 14: if (r.Next(6) == 0) { if (Sim.Mode == TimeMode.RealTime) Sim.EnterTurnMode(); else Sim.LeaveTurnMode(); } break;
                case 15: case 16: w.SetFill(Any(), w.Materials.Id("snow"), (byte)r.Next(60, 255)); break;
                case 17: if (b != null) b.Parameters = Par(r); break;
                case 18: if (Sim.Agents.Count < 14) { var n = Sim.Spawn("s" + Sim.Agents.Count, Any()); n.Team = r.Next(4); if (r.Next(2) == 0) AddBrain(n, r.Next()); } break;
                case 19: if (a.Id > 0) a.Team = r.Next(4); break;
                case 20: { var c = Any(); if (w.Entities.At(c).Count == 0) w.Entities.Spawn(r.Next(2) == 0 ? "coin" : "altar", c); break; }
                case 21: { var all = w.Entities.All.ToArray(); if (all.Length > 0 && r.Next(2) == 0) w.Entities.Remove(all[r.Next(all.Length)]); break; }
                case 22: b?.SetInterest(Any(), (InterestKind)r.Next(3), Who()); break;
                case 23: if (b != null) switch (r.Next(6)) { case 0: b.MoveTo(Any()); break; case 1: b.Shovel(Any()); break; case 2: b.Stop(); break; case 3: b.StopWorking(); break; case 4: b.StopMoving(); break; default: if (w.Entities.All.FirstOrDefault(e => e.Def.Name == "altar") is { } e) b.Interact(e, "pray"); break; } break;
                case 24: Sim.EndTurn(); break;
                case 25: a.CanWork = r.Next(3) > 0; if (b != null && r.Next(3) == 0) b.SetGait((Gait)r.Next(3)); break;
            }
        }
        public void Tick(int seed, int t)
        {
            uint h = H(seed, t);
            if (t == 150 && LoadInside) Checkpoint ??= LoadFixTests.Saved(W);
            if (h % 5 == 0) Do((int)(h / 5 % 26), (int)(h / 131));
            if (Sim.Mode == TimeMode.TurnBased && Sim.ActiveAgent is { } a && !Sim.ActionInProgress && (a.Team == 0 || Npcs.BrainOf(a) is null or { Control: BrainControl.External }) && h % 3 != 0) Sim.EndTurn();
            if (Sim.Mode == TimeMode.TurnBased && h % 401 == 0) Sim.LeaveTurnMode();
            Sim.Step();
        }
    }

    static Game Make(int seed, bool populate, bool handlers, bool saveInside, bool loadInside = false)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs()); ushort brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(N - 1, 0, N - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w) { WeatherArea = (0, 0, N - 1, N - 1, 6) }; var npcs = sim.EnableNpcs((ulong)seed);
        sim.Verbs.Register("altar", "pray", (s, a, t, x) => { if (x != null) s.Entities.Remove(x); return (s.Tick + a.Id) % 4 != 0; });
        var g = new Game { Sim = sim, Npcs = npcs, Kinds = Kinds(), Handlers = handlers, SaveInside = saveInside, LoadInside = loadInside, Workers = seed / 10000 is 2 or 3, RealTimeOnly = seed / 10000 is 1 or 3 }; foreach (var k in g.Kinds) npcs.Register(k);
        if (seed % 2 == 0) { npcs.Light = new LightMap(w, 30); npcs.Light.AddLight(new(13, 3, 13), 10, 220); }
        if (seed % 5 == 0) npcs.MaxPathsPerTick = 1;
        if (!populate) return g;
        var r = new Random(seed); for (int i = 0; i < 40; i++) { var c = new Int3(r.Next(N), 1, r.Next(N)); var ax = r.Next(2) == 0 ? Axis.X : Axis.Z; w.SetFace(c, ax, brick); w.SetFace(c + Int3.Up, ax, brick); }
        for (int i = 0; i < 25; i++) w.SetFill(new(r.Next(N), 1, r.Next(N)), snow, (byte)r.Next(100, 255));
        w.Entities.Spawn("altar", new(8, 1, 8)); for (int i = 0; i < 4; i++) w.Entities.Spawn("coin", new(3 + 5 * i, 1, 20)); w.Entities.SpawnOnFace("door", new(12, 1, 12), Axis.X);
        for (int t = 1; t < 4; t++) { sim.Factions.Define("t" + t); if (!g.Workers) sim.Factions.Set(t, 0, Relation.Hostile); }
        for (int i = 0; i < 9; i++) { var a = sim.Spawn("a" + i, new(r.Next(N), 1, r.Next(N))); a.Initiative = r.Next(3); if (i > 1) { a.Team = 1 + r.Next(3); g.AddBrain(a, r.Next()); } }
        return g;
    }

    static string State(Game g)
    {
        var x = g.W.CollectState(); return string.Join(" ", x.Select(b => b.Key + ":" + H(b.Bytes.Select(v => (long)v).ToArray())));
    }
    static string Where(Exception e) => e.GetType().Name + " " + e.Message.Split('\n')[0] + " / " + (e.InnerException?.Message ?? "") + (e.StackTrace ?? "").Split('\n').Where(l => l.Contains("Sim/")).Take(3).Aggregate("", (a, l) => a + " <" + l.Trim().Split(" in ")[0].Replace("at Sim.", "") + ":" + l.Split(":line ").Last());

    void Play(int from, bool handlers, bool saveInside, int howMany, bool loadInside = false)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew(); var bad = new Dictionary<string, (int N, string First)>(); int seeds = 0, saves = 0, inner = 0; long ticks = 0; var count = new Dictionary<string, int>();
        void Bad(string key, string where) { bad[key] = bad.TryGetValue(key, out var b) ? (b.N + 1, b.First) : (1, where); }
       
        if (int.TryParse(Environment.GetEnvironmentVariable("NPC_PLAY_SEEDS"), out int more)) howMany = more; // for a longer hunt by hand
        for (int seed = from; seeds < howMany; seed++, seeds++)
        {
            var a = Make(seed, true, handlers, saveInside, loadInside); a.Listen(); Game? twin = seed % 3 == 0 ? Make(seed, true, handlers, saveInside, loadInside) : null; twin?.Listen(); int t = 0;
            try
            {
                for (; t < 900; t++)
                {
                    a.Tick(seed, t); ticks++; twin?.Tick(seed, t);
                    foreach (var f in a.Inner.Take(6))
                    {
                        inner++; var c = Make(seed, false, false, false);
                        try { LoadFixTests.Load(c.W, f); c.Expectations(); if (!LoadFixTests.Unzip(LoadFixTests.Saved(c.W)).SequenceEqual(LoadFixTests.Unzip(f))) Bad("save from a handler: saved again differs", $"seed {seed} tick {t}"); c.Sim.Step(); }
                        catch (Exception e) { Bad("save from a handler: " + Where(e), $"seed {seed} tick {t}"); }
                    }
                    a.Inner.Clear(); twin?.Inner.Clear();
                    if (H(seed, t, 77) % 220 != 0) continue;
                    saves++; var file = LoadFixTests.Saved(a.W);
                    var b = Make(seed, saves % 2 == 0, handlers, false, loadInside); b.Checkpoint = a.Checkpoint; if (saves % 2 == 0) { b.Listen(); for (int i = 0; i < 40; i++) b.Tick(seed + 1, i); b.Log.Clear(); }
                    try { b.Handlers = false; LoadFixTests.Load(b.W, file); b.Handlers = handlers; } catch (Exception e) { Bad("a save does not load: " + Where(e), $"seed {seed} tick {t}"); break; }
                    if (saves % 2 != 0) b.Listen(); b.Log.Clear(); b.Expectations(); b.Npcs.Light?.InvalidateAll();
                    var u = LoadFixTests.Unzip(LoadFixTests.Saved(b.W)); if (!u.SequenceEqual(LoadFixTests.Unzip(file))) { Bad("saved again differs", $"seed {seed} tick {t}: {State(a)} | {State(b)}"); break; }
                    int mark = a.Log.Length; string? diff = null; bool keep = a.SaveInside; a.SaveInside = false;
                    for (int i = 0; i < 160 && diff == null; i++)
                    {
                        t++; ticks++; a.Tick(seed, t); twin?.Tick(seed, t); b.Tick(seed, t);
                        if (State(a) != State(b)) diff = $"after {i + 1} more, mode {a.Sim.Mode}: {string.Join(" ", State(a).Split(' ').Except(State(b).Split(' ')).Select(s => s.Split(':')[0]))}; {string.Concat(a.Log.ToString(mark, a.Log.Length - mark).TakeLast(200))} || {string.Concat(b.Log.ToString().TakeLast(200))}";
                    }
                    a.SaveInside = keep;
                    if (diff != null) { Bad("continues differently", $"seed {seed} saved at {t}: {diff}"); break; }
                }
                if (twin != null && (State(twin) != State(a) || twin.Log.ToString() != a.Log.ToString())) Bad("two runs differ", $"seed {seed}");
            }
            catch (Exception e) { Bad("exception: " + Where(e), $"seed {seed} tick {t}"); }
            foreach (var (k, v) in a.Count) count[k] = count.GetValueOrDefault(k) + v;
        }
        o.WriteLine($"RESULT handlers {handlers}, saves inside {saveInside}: {seeds} seeds, {ticks} ticks, {saves} saves, {inner} from handlers; {string.Join(" ", count.OrderBy(c => c.Key).Select(c => c.Key + " " + c.Value))}");
        foreach (var (k, v) in bad.OrderByDescending(b => b.Value.N)) o.WriteLine($"BAD {v.N}x {k} -- {v.First}");
        Assert.Empty(bad);
    }

    // A few seeds each, so the whole class takes seconds. Set NPC_PLAY_SEEDS to play more.
    [Fact] public void Quiet() => Play(1000, false, false, 3);
    [Fact] public void WithHandlersThatInterfere() => Play(5000, true, false, 3);
    [Fact] public void WithHandlersThatAlsoSave() => Play(9000, true, true, 3);
    [Fact] public void InRealTimeOnly() => Play(11000, true, true, 3);
    [Fact] public void WithWorkers() => Play(20000, true, true, 3);
    [Fact] public void WithHandlersThatAlsoLoad() => Play(5000, true, true, 3, loadInside: true);
}
