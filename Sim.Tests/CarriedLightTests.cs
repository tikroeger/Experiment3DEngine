using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>A light in somebody's hand lights the map where they are, and everybody sees by it.</summary>
public class CarriedLightTests
{
    private static EntityDefTable Things()
    {
        var defs = Defs();
        defs.Add(new EntityDef("lantern")
        {
            Carriable = true, Weight = 0.5, LightRadius = 6, LightIntensity = 200,
            InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true },
            Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1), new(VerbNames.Take, 0.2, 1) },
        });
        return defs;
    }

    private static Simulation Night(World? w = null)
    {
        if (w == null)
        {
            w = new World(MaterialTable.CreateDefault(), Things());
            w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
            ushort brick = w.Materials.Id("brick");
            for (int y = 1; y <= 3; y++)
            for (int z = 0; z < Size; z++)
                if (z != DoorZ || y == 3) w.SetFace(new(WallX, y, z), Axis.X, brick);
        }
        var sim = new Simulation(w);
        sim.Lights.Ambient = 0;
        return sim;
    }

    private static Entity Give(Simulation sim, Agent to, string what = "lantern")
    {
        var e = sim.World.Entities.Create(what);
        Assert.True(sim.World.Entities.GiveTo(to, e));
        return e;
    }

    private static readonly Int3 Up = Int3.Up;

    /// <summary>Every level by the light map, against one worked out from scratch with a light put where each lantern has to shine from.</summary>
    private static void SameAsFixedLights(Simulation sim)
    {
        using var fresh = new LightMap(sim.World, sim.Lights.Ambient);
        foreach (var e in sim.World.Entities.All)
        {
            if (e.Def.LightRadius == 0 || !e.IsOn) continue;
            if (e.Placement == EntityPlacement.Cells) fresh.AddLight(e.Cell, e.Def.LightRadius, e.Def.LightIntensity);
            else if (e.Placement == EntityPlacement.Held && sim.AgentById(e.HolderId) is { TakenOut: false } a)
                fresh.AddLight(a.Cell + Up, e.Def.LightRadius, e.Def.LightIntensity);
            else continue;
            Assert.True(sim.Shines(e));
        }
        Assert.Equal(fresh.Count, sim.Lights.Count);
        for (int y = 0; y < 5; y++)
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
            Assert.Equal(fresh.LightAt(new(x, y, z)), sim.Lights.LightAt(new(x, y, z)));
    }

    [Fact]
    public void ALanternInHandLightsThePlaceItsBearerIsInAndGoesAlong()
    {
        var sim = Night();
        var a = sim.Spawn("a", new(4, 1, 5));
        Assert.Equal(0, sim.Lights.LightAt(new(4, 1, 5)));
        var lantern = Give(sim, a);
        Assert.Equal(200, sim.Lights.LightAt(new(4, 2, 5)));
        Assert.Equal(200, sim.Lights.FixedLightAt(new(4, 2, 5)) + 200);
        SameAsFixedLights(sim);

        Assert.True(sim.OrderMove(a, new(15, 1, 5))); // through the doorway
        long version = sim.Lights.Version;
        while (a.Moving)
        {
            sim.Step();
            Assert.Equal(200, sim.Lights.LightAt(a.Cell + Up));
        }
        Assert.True(sim.Lights.Version > version);
        SameAsFixedLights(sim);
        sim.Teleport(a, new(3, 1, 20));
        SameAsFixedLights(sim);

        // Off, on, put down, taken up, in a bag, and out of it again.
        Assert.Equal(InteractResult.Done, sim.Interact(a, lantern, VerbNames.Toggle));
        Assert.False(sim.Shines(lantern));
        SameAsFixedLights(sim);
        Assert.Equal(0, sim.Lights.LightAt(new(3, 2, 20)));
        lantern.Set(StateKeys.On, true);
        SameAsFixedLights(sim);
        Assert.True(sim.Drop(a, lantern));
        SameAsFixedLights(sim);
        sim.Teleport(a, new(4, 1, 20));
        SameAsFixedLights(sim);
        Assert.True(sim.World.Entities.GiveTo(a, lantern));
        var bag = Give(sim, a, "bag");
        Assert.True(sim.World.Entities.PutInto(bag, lantern));
        Assert.False(sim.Shines(lantern));
        Assert.Equal(0, sim.Lights.Count);
        Assert.Equal(0, sim.Lights.LightAt(new(4, 2, 20)));
        Assert.True(sim.World.Entities.GiveTo(a, lantern));
        SameAsFixedLights(sim);
        var b = sim.Spawn("b", new(15, 1, 15));
        Assert.True(sim.World.Entities.GiveTo(b, lantern));
        SameAsFixedLights(sim);
        sim.World.Entities.Remove(lantern);
        Assert.Equal(0, sim.Lights.Count);
    }

    [Fact]
    public void WhoIsTakenOutTakesTheLightAlongAndWhoLeavesPutsItDown()
    {
        var sim = Night();
        var a = sim.Spawn("a", new(4, 1, 5));
        var lantern = Give(sim, a);
        sim.TakeOut(a);
        Assert.False(sim.Shines(lantern));
        SameAsFixedLights(sim);
        sim.BringBack(a, new(6, 1, 9));
        Assert.True(sim.Shines(lantern));
        SameAsFixedLights(sim);
        sim.Despawn(a);
        Assert.Equal(EntityPlacement.Cells, lantern.Placement);
        SameAsFixedLights(sim);
        var b = sim.Spawn("b", new(8, 1, 9));
        Give(sim, b);
        sim.Despawn(b, CarriedThings.Remove);
        Assert.Equal(1, sim.Lights.Count);
        SameAsFixedLights(sim);
    }

    [Fact]
    public void ALanternTakenInHandBringsTheLightMapIntoBeingAndNothingElseDoes()
    {
        var w = new World(MaterialTable.CreateDefault(), Things());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(4, 1, 5));
        Give(sim, a, "coin");
        Assert.Null(sim.LightsIfAny);
        Give(sim, a);
        Assert.Equal((255, 1), (sim.LightsIfAny!.Ambient, sim.Lights.Count));
    }

    [Fact]
    public void WhoCarriesALightIsSeenSoonerAndSeesMore()
    {
        (double OfThief, double OfPainting) See(bool thiefHas, bool guardHas)
        {
            var sim = Night();
            var npcs = sim.EnableNpcs(3);
            int guards = sim.Factions.Define("guards");
            sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
            var t = sim.Spawn("thief", new(18, 1, 12));
            var g = sim.Spawn("guard", new(18, 1, 8));
            g.Team = guards;
            var brain = npcs.Add(g, new NpcArchetype { Name = "g", Behaviours = new Behaviour[] { new Idle() } });
            if (thiefHas) Give(sim, t);
            if (guardHas) Give(sim, g);
            return (brain.NoticeabilityOf(t), brain.NoticeabilityOf(new Int3(18, 2, 11)));
        }
        var dark = See(false, false);
        var thief = See(true, false);
        var guard = See(false, true);
        Assert.True(thief.OfThief > 5 * dark.OfThief, $"{thief} {dark}");
        Assert.True(guard.OfThief > 2 * dark.OfThief, $"{guard} {dark}"); // the guard's lantern falls on the thief
        Assert.True(guard.OfPainting > 3 * dark.OfPainting);
        Assert.True(thief.OfThief > guard.OfThief);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsShownForSomebodyWithALanternIsWhatTheGuardSees(bool mapOfItsOwn)
    {
        var sim = Night();
        var npcs = sim.EnableNpcs(3);
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        var t = sim.Spawn("thief", new(18, 1, 20));
        var g = sim.Spawn("guard", new(13, 1, 5));
        g.Team = guards;
        var brain = npcs.Add(g, new NpcArchetype { Name = "g", Behaviours = new Behaviour[] { new Idle() }, Senses = new SenseConfig { FovRadians = 7, ViewRange = 12 } });
        Give(sim, t);
        Give(sim, t).Set(StateKeys.On, false);
        Give(sim, g);
        sim.World.SetSolid(new(16, 1, 8), sim.World.Materials.Id("stone"), CellShape.Slab);
        if (mapOfItsOwn) npcs.Light = new LightMap(sim.World, 90); // carried lights are in the simulation's map only
        var shown = new Dictionary<Int3, double>();
        brain.WatchedCells(shown, t);
        int seen = 0;
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        for (int y = 1; y < 3; y++)
        {
            var cell = new Int3(x, y, z);
            if (cell == g.Cell || !Nav.IsStandable(sim.World, cell)) continue;
            sim.Teleport(t, cell);
            double n = brain.NoticeabilityOf(t);
            Assert.Equal(n, brain.NoticeabilityAt(cell, t));
            Assert.Equal(n, shown.GetValueOrDefault(cell));
            if (n > 0) seen++;
        }
        Assert.True(seen > 60);
    }

    /// <summary>Random play with lanterns: always the levels of a map worked out afresh, and after loading the same ones and the same game.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void TheMapIsRightWhateverHappensAndAfterLoading(int seed)
    {
        var random = new Random(seed);
        var sim = Night();
        var w = sim.World;
        var door = Door(w);
        for (int i = 0; i < 4; i++) sim.Spawn($"a{i}", new(3 + i * 4, 1, 12));
        for (int i = 0; i < 4; i++) Give(sim, sim.Agents[i]);
        Give(sim, sim.Agents[0], "bag");
        for (int turn = 0; turn < 60; turn++)
        {
            var agent = sim.Agents.Count > 0 ? sim.Agents[random.Next(sim.Agents.Count)] : sim.Spawn("late", new(5, 1, 5));
            var things = w.Entities.All.Where(e => e.Def.Name == "lantern").ToList();
            var lantern = things[random.Next(things.Count)];
            var spot = new Int3(random.Next(Size), 1, random.Next(Size));
            switch (random.Next(11))
            {
                case 0: case 1: case 2: sim.OrderMove(agent, spot); break;
                case 3: lantern.Set(StateKeys.On, !lantern.IsOn); break;
                case 4: w.Entities.PlaceInCells(lantern, spot); break;
                case 5: w.Entities.GiveTo(agent, lantern); break;
                case 6: if (w.Entities.All.FirstOrDefault(e => e.Def.Name == "bag") is { } bag) w.Entities.PutInto(bag, lantern); break;
                case 7: if (agent.TakenOut) sim.BringBack(agent); else sim.TakeOut(agent); break;
                case 8: sim.Teleport(agent, spot); break;
                case 9: door.Set(StateKeys.Open, !door.IsOpen); break;
                case 10: if (turn % 3 == 0) sim.Despawn(agent); else w.SetSolid(spot + Up, w.Materials.Id(random.Next(2) == 0 ? "stone" : "air")); break;
            }
            for (int i = random.Next(40); i > 0; i--)
            {
                sim.Step();
                sim.Lights.LightAt(new(random.Next(Size), 1, random.Next(Size))); // some read one by one, some as a field
            }
            if (turn % 4 != 0) continue;
            SameAsFixedLights(sim);

            byte[] file = LoadFixTests.Saved(w);
            var other = Night(new World(MaterialTable.CreateDefault(), Things()));
            if (turn % 8 == 0)
            {
                // Into a game with lanterns and people of its own, under the same ids.
                var x = other.Spawn("x", new(1, 1, 1));
                Give(other, x);
                other.Spawn("y", new(2, 1, 1));
            }
            LoadFixTests.Load(other.World, file);
            Assert.Equal(file, LoadFixTests.Saved(other.World));
            SameAsFixedLights(other);
            for (int i = 0; i < 30; i++) { sim.Step(); other.Step(); }
            Assert.Equal(LoadFixTests.Saved(w), LoadFixTests.Saved(other.World));
            if (turn % 12 == 0)
            {
                // Play on in the loaded one.
                sim = other;
                w = sim.World;
                door = w.Entities.All.Single(e => e.Def.Name == "door");
            }
        }
    }

    [Fact]
    public void AFewQuestionsAboutAWalkingLanternDoNotWorkOutItsField()
    {
        var sim = Night();
        var a = sim.Spawn("a", new(2, 1, 12));
        Give(sim, a);
        sim.OrderMove(a, new(8, 1, 12));
        while (a.Moving)
        {
            sim.Step();
            sim.Lights.LightAt(a.Cell);
        }
        Assert.Equal(0, sim.Lights.Recomputes);
        // A wall that comes to stand in its light is noticed all the same.
        var behind = new Int3(5, 1, 12);
        Assert.True(sim.Lights.LightAt(behind) > 0);
        long version = sim.Lights.Version;
        sim.World.SetSolidBox(new(6, 1, 10), new(6, 4, 14), sim.World.Materials.Id("stone"));
        Assert.True(sim.Lights.Version > version);
        SameAsFixedLights(sim);
        Assert.Equal(1, sim.Lights.Recomputes); // all of it asked for: once is enough
    }

    [Fact]
    public void WalkingWithoutALightAllocatesNothingForLight()
    {
        var sim = Night();
        sim.Lights.AddLight(new(5, 2, 5), 6, 200);
        var a = sim.Spawn("a", new(2, 1, 12));
        var b = sim.Spawn("b", new(2, 1, 14));
        Give(sim, b);
        long OfCells(Agent who)
        {
            int x = 2;
            return Allocations.Of(() =>
            {
                for (int i = 0; i < 200; i++) who.Cell = new(2 + (x = (x + 1) % 6), 1, 12);
            });
        }
        Assert.Equal(0, OfCells(a));
        Assert.Equal(0, OfCells(b)); // and with one neither, though other chunks come into its reach
    }
}
