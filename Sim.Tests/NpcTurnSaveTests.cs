using Sim; using Sim.Ai; using Xunit.Abstractions;
namespace Sim.Tests;
/// <summary>N steps, save, load, M steps against N+M, turn-based, small and explained. </summary>
public class NpcTurnSaveTests(ITestOutputHelper o)
{
    static (Simulation, NpcDirector, int) Flat() { var w = new World(MaterialTable.CreateDefault()); w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone")); var s = new Simulation(w); var n = s.EnableNpcs(7); int g = s.Factions.Define("guards"); s.Factions.Set(g, 0, Relation.Hostile); return (s, n, g); }
    static string Where(Simulation s) => $"round {s.Round} active {s.ActiveAgent?.Id} ticks {s.ActionTicks} clock {s.Npcs!.Clock} rnd {s.Npcs.RandomState} " + string.Join(";", s.Agents.Select(a => $"{a.Id}:{a.X:F3},{a.Z:F3},{a.Facing:F3},ap{a.ActionPoints}"));
    static NpcArchetype Kind(double wait) => new() { Name = "k", Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(4, 1, 5), wait), new(new(6, 1, 5), wait) } }, new Investigate() } };
    /// <param name="noise">A noise is made and the turn ended just before saving, before the next step.</param>
    [Theory] [InlineData(0, false)] [InlineData(3, false)] [InlineData(3, true)] public void SaveAnywhere(double wait, bool noise)
    {
        var bad = new List<string>(); string first = "";
        for (int stop = 1; stop < 120; stop++)
        {
            var (a, na, g) = Flat(); a.Spawn("hero", new(30, 1, 30)); var npc = a.Spawn("npc", new(3, 1, 5)); npc.Team = g; na.Add(npc, Kind(wait)); a.EnterTurnMode();
            void Go(Simulation s) { if (s.ActiveAgent is { Id: 0 }) s.EndTurn(); s.Step(); }
            for (int i = 0; i < stop; i++) Go(a);
            if (noise) { if (a.ActiveAgent is not { Id: 0 }) continue; a.EmitNoise(new Vec3d(10.5, 1, 5.5), 20); a.EndTurn(); }
            var (b, nb, _) = Flat(); nb.Register(Kind(wait)); LoadFixTests.Load(b.World, LoadFixTests.Saved(a.World)); var npc2 = b.Agents[1];
            for (int i = 0; i < 200; i++)
            {
                Go(a); Go(b);
                if (Where(a) == Where(b)) continue;
                bad.Add(stop + "+" + (i + 1)); if (first == "") first = $"saved after {stop}, step {i + 1}\n unbroken {Where(a)}\n loaded   {Where(b)}"; break;
            }
        }
        o.WriteLine($"wait {wait} noise {noise}: {bad.Count} differ: {string.Join(" ", bad.Take(20))}\n{first}"); Assert.Empty(bad);
    }
    /// <summary>What the first test of Pr42Repro on this subject saw as different bytes, explained.</summary>
    [Fact] public void ThinksOfATurnAreCountedOnAfterALoad()
    {
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(3, 1, 5), 1), new(new(6, 1, 5), 3), new(new(6, 1, 9), 0) } }, new Investigate() } };
        var kinds = new Dictionary<string, int>(); string first = "";
        for (int stop = 1; stop < 160; stop++)
        {
            var (a, na, g) = Flat(); a.Spawn("hero", new(30, 1, 30)); var npc = a.Spawn("npc", new(3, 1, 5)); npc.Team = g; na.Add(npc, kind); a.EnterTurnMode();
            void Go(Simulation s, int i) { if (s.ActiveAgent is { Id: 0 } && i % 7 == 0) s.EndTurn(); s.Step(); }
            for (int i = 0; i < stop; i++) Go(a, i);
            var file = LoadFixTests.Saved(a.World); var (b, nb, _) = Flat(); nb.Register(kind); LoadFixTests.Load(b.World, file);
            if (!LoadFixTests.Unzip(file).SequenceEqual(LoadFixTests.Unzip(LoadFixTests.Saved(b.World)))) kinds["at once"] = kinds.GetValueOrDefault("at once") + 1;
            for (int i = 0; i < 200; i++)
            {
                Go(a, i); Go(b, i); var x = a.World.CollectState(); var y = b.World.CollectState(); string? d = null;
                for (int k = 0; k < x.Count; k++) if (!x[k].Bytes.SequenceEqual(y[k].Bytes)) { int at = Enumerable.Range(0, Math.Min(x[k].Bytes.Length, y[k].Bytes.Length)).First(j => x[k].Bytes[j] != y[k].Bytes[j]); d = $"{x[k].Key} byte {at} of {x[k].Bytes.Length}: {x[k].Bytes[at]} / {y[k].Bytes[at]}"; break; }
                if (d == null) continue;
                kinds[d] = kinds.GetValueOrDefault(d) + 1; if (first == "") first = $"saved after {stop}, step {i + 1}: {d}\n unbroken {Where(a)} {b.Npcs!.Brains[0].Current?.Name}\n loaded   {Where(b)}"; break;
            }
        }
        o.WriteLine(first + "\n" + string.Join("\n", kinds)); Assert.Empty(kinds);
    }
}
