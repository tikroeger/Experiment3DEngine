using Sim; using Sim.Ai; using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;
namespace Sim.Tests;
/// <summary>The npcs block of a rich scene with any byte changed: refused with nothing changed, or loaded into something that steps, saves and loads.</summary>
public class NpcDamageTests(ITestOutputHelper o)
{
    static NpcArchetype Kind() => new() { Name = "k", ShoutLoudness = 9, Behaviours = new Behaviour[] { new Patrol { UseGait = Gait.Sneak }, new WorkCells(), new Investigate(), new Pursue { UseGait = Gait.Run }, new Acknowledge() } };
    static Simulation Make(bool full, bool turns = false)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs()); w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone")); var s = new Simulation(w); var n = s.EnableNpcs(5); n.Register(Kind()); if (!full) return s;
        int g = s.Factions.Define("guards"); s.Factions.Set(g, 0, Relation.Hostile); w.SetFill(new(4, 1, 9), w.Materials.Id("snow"), 220); var altar = w.Entities.Spawn("altar", new(12, 1, 12))!;
        s.Spawn("hero", new(9, 1, 3)); for (int i = 0; i < 4; i++) { var a = s.Spawn("n" + i, new(2 + 3 * i, 1, 5)); a.Team = i == 3 ? 0 : g; a.Facing = i; var b = n.Add(a, n.ArchetypeNamed("k")!, new NpcParameters { Waypoints = new Waypoint[] { new(new(2, 1, 12), 1, 2), new(new(9, 1, 9)) }, Cells = i == 1 ? new[] { new Int3(4, 1, 9) } : null, Leader = s.Agents[0], Subject = s.Agents[0], Post = new(1, 1, 1), PostFacing = 1, Radius = 2, Centre = new(3, 1, 3) }); b.Expect("e", new(5, 1, 6), () => false); }
        for (int i = 0; i < 25; i++) s.Step(); n.BrainOf(s.Agents[4])!.Interact(altar, "pray"); s.EmitNoise(new Vec3d(3, 1, 3), 7); n.SetGaitProfile(s.Agents[0], new GaitProfile(2, 4, 5, 9, 1, 0)); n.BrainOf(s.Agents[1])!.Control = BrainControl.Passes; if (turns) { s.EnterTurnMode(); for (int i = 0; i < 40; i++) { if (s.ActiveAgent is { Id: 0 }) s.EndTurn(); s.Step(); } } return s;
    }
    [Theory] [InlineData(false)] [InlineData(true)] public void EveryByte(bool turns)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew(); var donor = Make(true, turns); var blocks = donor.World.CollectState(); int at = blocks.FindIndex(b => b.Key == "npcs"); var good = blocks[at]; int refused = 0, loaded = 0, stepThrew = 0; var bad = new Dictionary<string, string>(); var rnd = new Random(4);
        var host = Make(true); byte[] host0 = LoadFixTests.Unzip(LoadFixTests.Saved(host.World));
        // Every fifth byte flipped, then every fifth set to 255, then some at random; NPC_DAMAGE_ALL=1 for every byte.
        int step = Environment.GetEnvironmentVariable("NPC_DAMAGE_ALL") == "1" ? 1 : 5;
        for (int i = turns ? 2 : 0; i < 2 * good.Bytes.Length + 300; i += i < 2 * good.Bytes.Length ? step : 1)
        {
            var bytes = (byte[])good.Bytes.Clone(); int p = i % bytes.Length; bytes[p] = i < bytes.Length ? (byte)(bytes[p] ^ 1) : i < 2 * bytes.Length ? (byte)255 : (byte)rnd.Next(256); if (i > 2 * bytes.Length + 150) bytes[rnd.Next(bytes.Length)] = (byte)rnd.Next(256);
            var list = new List<(string Key, int Version, byte[] Bytes)>(blocks); list[at] = (good.Key, good.Version, bytes);
            Dictionary<string, (int, byte[], Action)> prepared;
            try { prepared = host.World.PrepareState(list); }
            catch (InvalidDataException) { refused++; if (refused % 40 == 0 && !LoadFixTests.Unzip(LoadFixTests.Saved(host.World)).SequenceEqual(host0)) bad["refused but changed"] = $"byte {p}"; continue; }
            catch (Exception e) { bad["prepare threw " + e.GetType().Name] = $"byte {p}"; continue; }
            loaded++; var s = Make(false); s.World.SetSolidBox(new(0, 0, 0), new(15, 0, 15), s.World.Materials.Id("stone"));
            var errors = new List<Exception>(); var own = s.World.PrepareState(list); s.World.BeginCommitState(list, own); s.World.RaiseReloaded(errors); s.World.FinishCommitState(errors); if (errors.Count > 0) bad["commit failed: " + errors[0].InnerException?.Message] = $"byte {p}";
            try { for (int k = 0; k < 90; k++) s.Step(); } catch (InvalidOperationException e) when (e.Message.StartsWith("Loaded NPC state")) { stepThrew++; continue; } catch (Exception e) { bad["step: " + e.GetType().Name + e.StackTrace!.Split('\n').First(l => l.Contains("Sim/"))] = $"byte {p}: {good.Bytes[p]} -> {bytes[p]}"; continue; }
            try { var s3 = Make(false); LoadFixTests.Load(s3.World, LoadFixTests.Saved(s.World)); } catch (Exception e) { bad["loaded, stepped, then its own save does not load: " + e.Message] = $"byte {p}: {good.Bytes[p]} -> {bytes[p]}"; }
        }
        o.WriteLine($"RESULT turns {turns}:  {good.Bytes.Length} bytes: {refused} refused, {loaded} loaded ({stepThrew} of them name agents or archetypes that are missing); bad {string.Join(" || ", bad.Select(b => b.Key + " -- " + b.Value))}"); foreach (var (k, v) in bad) o.WriteLine($"BAD {k} -- {v}"); Assert.Empty(bad);
    }

    /// <summary>Text in a behaviour's state whose length cannot be read: refused when the file is checked, not thrown as a FormatException when the brains are rebuilt.</summary>
    [Fact] public void DamagedTextInABehavioursStateIsRefusedWithNothingChanged()
    {
        var donor = Make(true); var blocks = donor.World.CollectState(); int at = blocks.FindIndex(b => b.Key == "npcs"); var bytes = (byte[])blocks[at].Bytes.Clone();
        byte[] name = System.Text.Encoding.UTF8.GetBytes("_index"); int found = -1;
        for (int i = 1; i + name.Length <= bytes.Length && found < 0; i++) if (bytes[i - 1] == name.Length && bytes.AsSpan(i, name.Length).SequenceEqual(name)) found = i - 1;
        Assert.True(found > 0);
        for (int k = 0; k < 5; k++) bytes[found + k] = 0xFF; // a length of more than 32 bits
        blocks[at] = (blocks[at].Key, blocks[at].Version, bytes);
        var host = Make(true); byte[] before = LoadFixTests.Unzip(LoadFixTests.Saved(host.World));
        Assert.Throws<InvalidDataException>(() => LoadFixTests.Load(host.World, OldFormats.Write(donor.World, 5, blocks.ToArray())));
        Assert.Equal(before, LoadFixTests.Unzip(LoadFixTests.Saved(host.World)));
        for (int i = 0; i < 30; i++) host.Step();
    }
}
