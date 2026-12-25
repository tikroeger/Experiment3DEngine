using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>Carried light, sight for a certain person, noise and light that is expected, where a mover carries people about.</summary>
public class MoverLightTests
{
    private static World Night()
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("lantern") { Carriable = true, LightRadius = 7, LightIntensity = 220 });
        defs.Add(new EntityDef("cloak") { Carriable = true, CarriedVisibility = 0.5 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(27, 0, 27), w.Materials.Id("stone"));
        return w;
    }

    private static readonly NpcArchetype Watcher = new()
    {
        Name = "watcher", Behaviours = new Behaviour[] { new Idle() }, Tells = Telling.OnMeeting(3),
        Senses = new SenseConfig { ViewRange = 20, FovRadians = 7, MinLight = 30, HearingThreshold = 0 },
    };

    private static NpcBrain Guard(Simulation sim, Int3 at)
    {
        var a = sim.Spawn("guard" + sim.Agents.Count, at);
        a.Team = 1;
        sim.Factions.Set(1, 0, Relation.Hostile);
        return (sim.Npcs ?? sim.EnableNpcs(1)).Add(a, Watcher);
    }

    private static Entity Give(Simulation sim, Agent to, string what)
    {
        var e = sim.World.Entities.Create(what);
        Assert.True(sim.World.Entities.GiveTo(to, e));
        return e;
    }

    /// <summary>A raft of slabs or a platform of planks, or a cabin with walls, that goes up and then across.</summary>
    private static Mover Ride(Simulation sim, string body)
    {
        var m = sim.World.Materials;
        var slabs = from z in Enumerable.Range(0, 2) from x in Enumerable.Range(0, 2) select new MoverCell(new(x, 0, z), m.Id("stone"), CellShape.Slab);
        return sim.Movers.Add(new MoverSpec("ride", body == "slabs" ? new MoverBody(slabs) : body == "cabin" ? MoverBody.Cabin(new(2, 2, 2), m.Id("wood"), m.Id("wood")) : MoverBody.Platform(2, 2, m.Id("wood")),
            new MoverPoint[] { new(new(10, 1, 10), "a"), new(new(10, 4, 10)), new(new(18, 4, 10), "b") }) { Speed = 1500 })!;
    }

    /// <summary>The levels around, against a map worked out afresh with a light where the bearer's has to be.</summary>
    private static void SameAsFresh(Simulation sim, Int3 lamp)
    {
        using var fresh = new LightMap(sim.World, sim.Lights.Ambient);
        fresh.AddLight(lamp, 7, 220);
        for (int y = 1; y < 8; y++)
        for (int z = 4; z < 18; z++)
        for (int x = 4; x < 26; x++)
            Assert.Equal(fresh.LightAt(new(x, y, z)), sim.Lights.LightAt(new(x, y, z)));
    }

    [Theory]
    [InlineData("slabs")] [InlineData("planks")] [InlineData("cabin")]
    public void AGuardSeesABearerOnADeckAsShownAndTheLightRidesAlong(string body)
    {
        var sim = new Simulation(Night());
        sim.Lights.Ambient = 0;
        var ride = Ride(sim, body);
        var thief = sim.Spawn("thief", new(10, 1, 10));
        thief.Visibility = 0.7;
        var guard = Guard(sim, new(15, 1, 17));
        Give(sim, thief, "cloak");
        var lantern = Give(sim, thief, "lantern");
        sim.Movers.GoTo(ride, "b");
        int moving = 0, seen = 0, sawInDark = 0;
        var shown = new Dictionary<Int3, double>();
        for (int i = 0; ride.CurrentStop != "b"; i++)
        {
            Assert.True(i < 1500);
            sim.Step();
            if (ride.InGrid) continue;
            moving++;
            if (i % 5 != 0) continue;
            Assert.Equal(220, sim.Lights.LightAt(thief.Cell + Int3.Up));
            if (i % 35 == 0) SameAsFresh(sim, thief.Cell + Int3.Up);

            double n = guard.NoticeabilityOf(thief);
            Assert.Equal(n, guard.NoticeabilityAt(thief.Cell, thief));
            Assert.Equal(n > 0, guard.WouldSee(thief.Cell, thief));
            guard.WatchedCells(shown, thief);
            Assert.Equal(n, shown.GetValueOrDefault(thief.Cell));
            foreach (var (cell, level) in shown) Assert.Equal(level, guard.NoticeabilityAt(cell, thief));
            // Every cell of the deck is asked with its own feet: as if the bearer rode there.
            foreach (var k in ride.Deck) Assert.Equal(guard.NoticeabilityAt(ride.Origin + k, thief), shown.GetValueOrDefault(ride.Origin + k));
            if (n > 0)
            {
                seen++;
                Assert.Equal(Math.Min(1, 0.35 * guard.NoticeabilityAt(thief.Cell)), n, 12); // the light is there already, so for anybody it is the same but for the factor
            }

            // Without the lantern it is dark.
            lantern.Set(StateKeys.On, false);
            if (guard.NoticeabilityOf(thief) > 0) sawInDark++;
            lantern.Set(StateKeys.On, true);
        }
        Assert.True(moving > 200, $"{moving}");
        Assert.Equal(0, sawInDark);
        if (body == "cabin") Assert.Equal(0, seen);
        else Assert.True(seen > 30, $"{seen}");
        SameAsFresh(sim, thief.Cell + Int3.Up);
    }

    [Fact]
    public void AFileSavedOnTheWayGoesOnTheSameWithTheLight()
    {
        var sim = new Simulation(Night());
        sim.Lights.Ambient = 0;
        var ride = Ride(sim, "planks");
        var thief = sim.Spawn("thief", new(10, 1, 10));
        Guard(sim, new(15, 1, 17));
        Give(sim, thief, "lantern");
        sim.Movers.GoTo(ride, "b");
        for (int i = 0; i < 200; i++) sim.Step();
        Assert.False(ride.InGrid);
        var w = Night();
        var other = new Simulation(w);
        other.EnableNpcs(1).Register(Watcher);
        LoadFixTests.Load(w, LoadFixTests.Saved(sim.World));
        SameAsFresh(other, other.Agents[0].Cell + Int3.Up);
        for (int i = 0; i < 300; i++)
        {
            sim.Step();
            other.Step();
            if (i % 50 == 0) SameAsFresh(other, thief.Cell + Int3.Up);
        }
        Assert.Equal(LoadFixTests.Saved(sim.World), LoadFixTests.Saved(w));
    }

    /// <summary>Who stands still on a platform takes no steps, however far it goes; what they do there is heard from where they are.</summary>
    [Fact]
    public void ARiderMakesNoFootstepsAndNoisesComeFromTheDeck()
    {
        var sim = new Simulation(Night());
        var ride = Ride(sim, "planks");
        var thief = sim.Spawn("thief", new(8, 1, 10));
        Guard(sim, new(15, 1, 17));
        var noises = new List<Noise>();
        sim.NoiseEmitted += noises.Add;
        Assert.True(sim.OrderMove(thief, new(10, 1, 10)));
        for (int i = 0; i < 120; i++) sim.Step();
        Assert.Equal(2, noises.Count); // walking on
        sim.Movers.GoTo(ride, "b");
        for (int i = 0; ride.CurrentStop != "b"; i++)
        {
            Assert.True(i < 1500);
            sim.Step();
            Assert.Equal(2, noises.Count);
            if (ride.InGrid || i % 20 != 0) continue;
            sim.MakeNoise(thief, 5);
            Assert.Equal(sim.FeetOf(thief).Y + 1, noises[2].Position.Y);
            Assert.Equal(thief.Cell, noises[2].Position.Cell - Int3.Up);
            noises.RemoveAt(2);
        }
        sim.Step();
        Assert.Equal(2, noises.Count);
        Assert.True(sim.OrderMove(thief, new(11, 4, 10)) || sim.OrderMove(thief, new(19, 4, 10)));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(noises.Count > 2); // and walking again
    }

    [Fact]
    public void AFloorOnItsWayHidesARoomThatOughtToBeLitAndStandingLampsRideToo()
    {
        var w = Night();
        var sim = new Simulation(w);
        sim.Lights.Ambient = 0;
        // Between the guard, up on a block, and the place on the ground goes a wide floor.
        w.SetSolidBox(new(4, 0, 10), new(4, 5, 10), w.Materials.Id("stone"));
        var floor = sim.Movers.Add(new MoverSpec("floor", MoverBody.Platform(12, 12, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(5, 1, 5), "down"), new(new(5, 4, 5), "up") }) { Speed = 400 })!;
        var guard = Guard(sim, new(4, 6, 10));
        var place = new Int3(9, 1, 10);
        var lamp = w.Entities.Create("lantern");
        Assert.True(w.Entities.PlaceInCells(lamp, new(12, 1, 10)));
        int found = 0;
        sim.Npcs!.ExpectationBroken += (_, _) => found++;
        guard.ExpectLight("light", place);
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.True(sim.Lights.FixedLightAt(place) >= NpcBrain.LitLevel);
        Assert.Equal(0, found);
        sim.Movers.GoTo(floor, "up");
        while (floor.Origin.Y < 3)
        {
            sim.Step();
            Assert.Equal(lamp.Cell.Y, floor.Origin.Y); // the lamp rides on it, and its light with it
            Assert.Equal(220, sim.Lights.FixedLightAt(lamp.Cell));
        }
        Assert.True(sim.Lights.FixedLightAt(place) < NpcBrain.LitLevel); // dark below,
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.False(Perception.CanSeeCell(w, sim.EyesOf(guard.Agent), place));
        Assert.Equal(0, found); // but the floor is in the way: nobody can tell from up there
    }
}
