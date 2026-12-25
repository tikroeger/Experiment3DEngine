using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class SpiritBehaviourTests
{
    private static readonly AgentBody Ghost = new() { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true };

    private static (Simulation Sim, Agent Ghost, NpcBrain Brain) With(AgentBody body, Int3 at, params Behaviour[] behaviours)
    {
        var w = Walled();
        var sim = NewSim(w);
        var g = sim.Spawn("g", at);
        g.Team = 5;
        sim.Spirits.SetBody(g, body);
        var npcs = sim.EnableNpcs(7);
        return (sim, g, npcs.Add(g, new NpcArchetype { Name = "spirit", Behaviours = behaviours }));
    }

    private static void Steps(Simulation sim, int n, Action? each = null) { for (int i = 0; i < n; i++) { sim.Step(); each?.Invoke(); } }

    [Fact]
    public void ItHauntsWhereTheThingIsItIsBoundTo()
    {
        var (sim, g, _) = With(Ghost, new(5, 1, 12), new Haunt { Radius = 5, PauseMin = 0, PauseMax = 0.5 });
        var locket = sim.World.Entities.Spawn("coin", new(8, 1, 12))!;
        sim.Spirits.SetBody(g, Ghost with { Tie = new Tie { Thing = locket.Id, Reach = 5 } });
        var cells = new HashSet<Int3>();
        Steps(sim, 3000, () => cells.Add(g.Cell));
        Assert.Contains(cells, c => c.X >= WallX);
        Assert.Contains(cells, c => c.X < WallX);
        Assert.Contains(cells, c => c.Y > 1);
        Assert.All(cells, c => Assert.True((c.X - 8) * (c.X - 8) + (c.Y - 1) * (c.Y - 1) + (c.Z - 12) * (c.Z - 12) <= 25));
    }

    [Fact]
    public void ItFollowsWithoutBeingSeen()
    {
        var (sim, g, _) = With(Ghost, new(5, 1, 20), new Stalk { Near = 3, Far = 8 });
        var ann = sim.Spawn("Ann", new(5, 1, 12));
        ann.Facing = 0; // towards +Z, at the ghost
        int seen = 0, watched = 0;
        sim.Sight.Watch(new("ghost", Viewers.Team(0), g));
        Steps(sim, 600);
        for (int leg = 0; leg < 4; leg++)
        {
            sim.OrderMove(ann, leg % 2 == 0 ? new(3, 1, 4) : new(8, 1, 18));
            Steps(sim, 420, () => { watched++; if (sim.Sight.Find("ghost")!.Seen) seen++; });
        }
        Assert.True(seen < watched / 4, $"seen in {seen} of {watched} ticks");
        double dx = g.X - ann.X, dz = g.Z - ann.Z;
        Assert.InRange(Math.Sqrt(dx * dx + dz * dz), 2, 11);
    }

    [Fact]
    public void ItAppearsBeforeSomebodyAndVanishes()
    {
        var (sim, g, _) = With(Ghost, new(20, 1, 20), new Apparition { HiddenMin = 1, HiddenMax = 3, SeenSeconds = 1 });
        var ann = sim.Spawn("Ann", new(5, 1, 12));
        var told = new List<bool>();
        int seenWhileShown = 0;
        sim.Spirits.HiddenChanged += (a, hidden) => told.Add(hidden);
        Steps(sim, 2400, () => { if (!sim.Spirits.IsHidden(g) && sim.Sight.Sees(ann, g)) seenWhileShown++; });
        Assert.True(told.Count >= 6);
        for (int i = 0; i < told.Count; i++) Assert.Equal(i % 2 == 0, told[i]);
        Assert.True(seenWhileShown > 60);
    }

    [Fact]
    public void ItIsDrawnByLight_OrShunsPeople()
    {
        var defs = Defs();
        defs.Add(new EntityDef("lamp1") { LightRadius = 8, LightIntensity = 250 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        var sim = NewSim(w);
        w.Entities.Spawn("lamp1", new(12, 1, 12));
        sim.Lights.Ambient = 0;
        var npcs = sim.EnableNpcs(3);
        var moth = sim.Spawn("moth", new(6, 1, 12));
        var shy = sim.Spawn("shy", new(18, 1, 5));
        sim.Spirits.SetBody(moth, new AgentBody { Floats = true });
        npcs.Add(moth, new NpcArchetype { Name = "moth", Behaviours = [new Drawn { Light = 1 }] });
        npcs.Add(shy, new NpcArchetype { Name = "shy", Behaviours = [new Drawn { People = -1 }] });
        moth.Team = shy.Team = 5;
        sim.Spawn("Ann", new(20, 1, 4));
        int before = sim.Lights.LightAt(moth.Cell);
        Steps(sim, 1800);
        Assert.True(sim.Lights.LightAt(moth.Cell) > before + 50);
        Assert.True(Math.Abs(shy.Cell.X - 20) + Math.Abs(shy.Cell.Z - 4) > 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomPlayWithSavesGoesOnAlike(int seed)
    {
        var random = new Random(seed);
        var defs = Defs();
        defs.Add(new EntityDef("salt") { Properties = new Dictionary<string, EntityValue> { [StateKeys.Ward] = "salt" } });
        defs.Add(new EntityDef("lamp1") { LightRadius = 5, LightIntensity = 220 });
        var archetype = new NpcArchetype
        {
            Name = "spirit",
            Behaviours = [new Haunt { Radius = 8, PauseMax = 1 , Centre = new(9, 1, 9) }, new Stalk { Range = 9, Near = 2 }, new Apparition { Priority = 1, HiddenMin = 1, HiddenMax = 2 }, new Drawn { Light = -1, People = 0.5, Priority = 1.5 }],
        };
        Simulation Make(World w)
        {
            var s = NewSim(w);
            s.EnableNpcs(5).Register(archetype);
            return s;
        }
        var world = new World(MaterialTable.CreateDefault(), defs);
        world.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), world.Materials.Id("stone"));
        for (int z = 0; z < Size; z++) for (int y = 1; y < 4; y++) if (z != 7) world.SetFace(new(WallX, y, z), Axis.X, world.Materials.Id("brick"));
        var sim = Make(world);
        sim.Lights.Ambient = 60;
        for (int i = 0; i < 4; i++)
        {
            var a = sim.Spawn("a" + i, new(3 + 4 * i, 1, 5 + 2 * i));
            if (i < 2) continue;
            a.Team = 5;
            sim.Spirits.SetBody(a, Ghost with { StoppedBy = ["salt"], MaxLight = i == 2 ? 150 : null });
            sim.Npcs!.Add(a, archetype);
        }
        sim.Sight.Watch(new("g", Viewers.Team(0), sim.Agents[2]) { After = 20 });
        var copy = sim;
        for (int turn = 0; turn < 50; turn++)
        {
            int kind = random.Next(9), x = random.Next(Size), z = random.Next(Size), who = random.Next(4), ticks = random.Next(1, 40);
            foreach (var s in ReferenceEquals(copy, sim) ? new[] { sim } : [sim, copy])
            {
                var store = s.World.Entities;
                switch (kind)
                {
                    case 0: store.Spawn("salt", new(x, 1, z)); break;
                    case 1: if (store.Spawn("lamp1", new(x, 1, z)) is { } lamp) s.LightPlays.Play(lamp, who == 0 ? "dying" : "failing", ticks); break;
                    case 2: if (store.All.FirstOrDefault() is { } e) store.Remove(e); break;
                    case 3: case 4: s.OrderMove(s.Agents[who % 2], new(x, 1, z)); break;
                    case 5: s.Spirits.Hide(s.Agents[2 + who % 2], x % 2 == 0); break;
                    case 6: if (s.Mode == TimeMode.RealTime) s.EnterTurnMode(); else s.LeaveTurnMode(); break;
                    case 7: if (s.Mode == TimeMode.TurnBased && s.ActiveAgent is { Team: 0 }) s.EndTurn(); break;
                }
                Steps(s, ticks);
            }
            if (!ReferenceEquals(copy, sim)) Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(copy.World));
            if (turn % 6 != 5) continue;
            copy = Make(new World(MaterialTable.CreateDefault(), defs));
            WorldSerializer.LoadInto(copy.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        }
    }
}
