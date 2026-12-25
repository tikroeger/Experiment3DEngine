using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>A guard notices that a lamp is out, or a room dark, that ought not to be.</summary>
public class ExpectLightTests
{
    private const int Size = 40;
    private static readonly Int3 Middle = new(12, 1, 10);

    private sealed class Room
    {
        public readonly Simulation Sim;
        public readonly NpcDirector Npcs;
        public readonly Entity Lamp;
        public readonly List<string> Log = new();

        /// <summary>A room of 20 × 20 in the dark, one lamp in the middle, and beyond the wall at x = 20 another room.</summary>
        public Room(bool night = true)
        {
            var defs = EntityDefTable.CreateDefault();
            defs.Add(new EntityDef("floor lamp") { LightRadius = 8, LightIntensity = 220, InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true } });
            defs.Add(new EntityDef("lantern") { Carriable = true, LightRadius = 8, LightIntensity = 220 });
            var w = new World(MaterialTable.CreateDefault(), defs);
            w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, 19), w.Materials.Id("stone"));
            for (int y = 1; y <= 4; y++)
            for (int z = 0; z < 20; z++) w.SetFace(new(20, y, z), Axis.X, w.Materials.Id("brick"));
            Sim = new Simulation(w);
            Npcs = Sim.EnableNpcs(5);
            Npcs.Register(Kind);
            Lamp = w.Entities.Create("floor lamp");
            Assert.True(w.Entities.PlaceInCells(Lamp, Middle + Int3.Up));
            if (night) Sim.Lights.Ambient = 0;
            Npcs.ExpectationBroken += (a, e) => Log.Add($"{a.Name} finds {e.Name}");
        }

        public NpcBrain Guard(string name, Int3 cell, double facing = 0)
        {
            int guards = Sim.Factions.Define("guards");
            var a = Sim.Spawn(name, cell);
            a.Team = guards;
            a.Facing = facing;
            return Npcs.Add(a, Kind);
        }

        public void Steps(int n) { for (int i = 0; i < n; i++) Sim.Step(); }
        public string Take() { string s = string.Join(", ", Log); Log.Clear(); return s; }
    }

    private static readonly NpcArchetype Kind = new()
    {
        Name = "g", Tells = Telling.ByRadio, Behaviours = new Behaviour[] { new Idle() },
        Senses = new SenseConfig { FovRadians = 7, ViewRange = 12, MinLight = 40, ProximityRange = 2, DarkNoticeability = 0 },
    };

    [Fact]
    public void ADarkRoomIsNoticedThoughNothingInItCanBeSeen()
    {
        var r = new Room();
        var a = r.Guard("a", new(5, 1, 10));
        a.ExpectLight("light", Middle);
        a.Expect("plain", Middle, () => r.Lamp.IsOn); // as things are seen in general: too dark to tell
        r.Steps(20);
        Assert.Equal("", r.Take());
        r.Lamp.Set(StateKeys.On, false);
        Assert.Equal(0, a.NoticeabilityOf(Middle));
        r.Steps(20);
        Assert.Equal("a finds light", r.Take());
        Assert.Equal((InterestKind.Oddity, Middle), (a.Interest!.Kind, a.Interest.Cell));
        r.Steps(60);
        Assert.Equal("", r.Take());
        r.Lamp.Set(StateKeys.On, true);
        r.Steps(20);
        Assert.False(a.KnowsBroken("light"));
        r.Lamp.Set(StateKeys.On, false);
        r.Steps(20);
        Assert.Equal("a finds light", r.Take());
    }

    [Fact]
    public void ALampThatIsOutIsNoticedByItself()
    {
        var r = new Room();
        r.Sim.Lights.AddLight(new(13, 2, 12), 8, 250); // the room is bright all the same
        var a = r.Guard("a", new(5, 1, 10));
        a.ExpectLight("room", Middle);
        a.Expect("lamp", r.Lamp.Cell, () => r.Lamp.IsOn, inDark: true);
        r.Steps(20);
        r.Lamp.Set(StateKeys.On, false);
        r.Steps(20);
        Assert.Equal("a finds lamp", r.Take());
    }

    [Fact]
    public void ItsOwnLanternDoesNotHideThatTheLampsAreOut()
    {
        var r = new Room();
        var a = r.Guard("a", new(10, 1, 10));
        Assert.True(r.Sim.World.Entities.GiveTo(a.Agent, r.Sim.World.Entities.Create("lantern")));
        a.ExpectLight("light", Middle);
        r.Steps(20);
        r.Lamp.Set(StateKeys.On, false);
        Assert.True(r.Sim.Lights.LightAt(Middle) >= NpcBrain.LitLevel);
        r.Steps(20);
        Assert.Equal("a finds light", r.Take());
    }

    [Fact]
    public void NotThroughAWallNorTooFarNorByDayAndTheTeamIsTold()
    {
        var r = new Room();
        r.Lamp.Set(StateKeys.On, false);
        var beyond = r.Guard("beyond", new(22, 1, 10));
        var far = r.Guard("far", new(0, 1, 1));
        beyond.ExpectLight("light", Middle);
        far.ExpectLight("light", Middle);
        r.Steps(30);
        Assert.Equal("", r.Take());
        r.Guard("near", new(8, 1, 10)).ExpectLight("light", Middle);
        r.Steps(30);
        Assert.Equal("near finds light", r.Take());
        Assert.True(beyond.Expectations[0].Noticed && far.Expectations[0].Noticed);

        var day = new Room(night: false);
        day.Lamp.Set(StateKeys.On, false);
        day.Guard("a", new(8, 1, 10)).ExpectLight("light", Middle);
        day.Steps(30);
        Assert.Equal("", day.Take());
    }

    [Theory]
    [InlineData(100, true)] [InlineData(10, false)]
    public void HowLightItOughtToBeIsTheGames(byte atLeast, bool found)
    {
        var r = new Room();
        r.Lamp.Set(StateKeys.On, false);
        r.Sim.Lights.Ambient = 60;
        r.Guard("a", new(8, 1, 10)).ExpectLight("light", Middle, atLeast);
        r.Steps(30);
        Assert.Equal(found ? "a finds light" : "", r.Take());
    }

    [Fact]
    public void WhatWasNoticedIsSaved()
    {
        var r = new Room();
        r.Guard("a", new(8, 1, 10)).ExpectLight("light", Middle);
        r.Lamp.Set(StateKeys.On, false);
        r.Steps(30);
        r.Take();
        var q = new Room();
        LoadFixTests.Load(q.Sim.World, LoadFixTests.Saved(r.Sim.World));
        foreach (var b in q.Npcs.Brains) b.ExpectLight("light", Middle);
        for (int i = 0; i < 30; i++) { r.Sim.Step(); q.Sim.Step(); }
        Assert.Equal("", q.Take());
        Assert.Equal(LoadFixTests.Saved(r.Sim.World), LoadFixTests.Saved(q.Sim.World));
    }

    [Fact]
    public void LookingAtTheLightAllocatesNothing()
    {
        var r = new Room();
        r.Guard("a", new(8, 1, 10)).ExpectLight("light", Middle);
        r.Guard("b", new(8, 1, 12)).ExpectLight("light", Middle);
        r.Steps(120);
        Assert.Equal(0, Allocations.Of(() => r.Steps(120)));
    }
}
