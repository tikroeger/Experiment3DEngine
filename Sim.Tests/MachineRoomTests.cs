using Sim;
using Sim.Levels;
using static Sim.Tests.PlantBuildTests;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>Machines, belts and building sites in a room that is exchanged and comes back.</summary>
public class MachineRoomTests
{
    private const string Floor = "level 1\nsize 8 4 8\nlegend\n# = solid stone\nend\nbox # 0,0,0..7,0,7\n";
    private static readonly Int3 At = new(4, 0, 4);

    private static Simulation Make(Simulation? from = null)
    {
        var w = new World(MaterialTables.CreateFlammable(), Goods());
        if (from == null) w.SetSolidBox(new(0, -1, 0), new(23, 0, 23), w.Materials.Id("stone"));
        var sim = Define(new Simulation(w) { WeatherArea = (0, 0, 23, 23, 8) }, false);
        sim.Rooms.Define("hall", At, "works", [new("works", LevelReader.Read(Floor)), new("bare", LevelReader.Read(Floor)), new("rock", LevelReader.Read(Floor + "box # 0,1,0..7,3,7\n"))]);
        if (from != null) WorldSerializer.LoadInto(w, new MemoryStream(Bytes(from)));
        return sim;
    }

    private static ushort Kind(Simulation sim, string name) => sim.Networks.Catalog.KindId(name);
    private static int Pieces(Simulation sim, string kind) => sim.Networks.Segments.Count(s => s.Kind == Kind(sim, kind));

    /// <summary>Away and back, with saves and loads in between, in a world and its twin.</summary>
    private static Simulation AwayAndBack(Simulation sim, string to, bool loaded, Action<Simulation>? meanwhile = null)
    {
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", to));
        meanwhile?.Invoke(sim);
        sim.Steps(5);
        if (loaded) sim = Make(sim);
        sim.Steps(5);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "works"));
        var twin = Make(sim);
        sim.Steps(5);
        twin.Steps(5);
        Same(sim, twin);
        return sim;
    }

    [Theory]
    [InlineData("bare", false)]
    [InlineData("bare", true)]
    [InlineData("rock", false)]
    [InlineData("rock", true)]
    public void Machines_come_back_as_they_were(string to, bool loaded)
    {
        var sim = Make();
        var burst = Put(sim, "boiler", new(5, 1, 5));
        var hurt = Put(sim, "boiler", new(9, 1, 5));
        var whole = Put(sim, "tank", new(5, 1, 9));
        var lathe = Put(sim, "lathe", new(8, 1, 9));
        Assert.True(sim.Machines.Put(lathe, sim.Good("iron"), 4) > 1);
        sim.Machines.Hit(hurt, 40);
        sim.Steps(2);
        sim.Networks.DestroySegment(new(6, 1, 5), Kind(sim, "boiler")); // and nobody has looked yet
        string Work(Simulation s)
        {
            var m = s.Machines.Of(s.Entities.Get(lathe.Id)!)!;
            var at = new List<GoodsAmount>();
            s.Machines.GoodsAtWork(m, at);
            return $"{s.Machines.CountOf(m.Entity!, s.Good("iron"))}, {string.Join(",", at)}, {m.Progress}";
        }
        string work = Work(sim);
        sim = AwayAndBack(sim, to, loaded, s => Assert.Equal((0, 0, 0), (Pieces(s, "boiler"), Pieces(s, "tank"), Pieces(s, "wire"))));
        (int, bool) Of(Entity e) => (sim.Machines.Of(sim.Entities.Get(e.Id)!)!.Damage, sim.Machines.Of(sim.Entities.Get(e.Id)!)!.Broken);
        Assert.Equal(((100, true), (40, false), (0, false), (0, false)), (Of(burst), Of(hurt), Of(whole), Of(lathe)));
        Assert.Equal((7, 1, 1), (Pieces(sim, "boiler"), Pieces(sim, "tank"), Pieces(sim, "wire")));
        Assert.Equal(work, Work(sim));
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("rock")]
    public void A_belt_keeps_its_goods(string to)
    {
        var sim = Make();
        for (int x = 5; x < 9; x++) Assert.True(sim.Belts.Add(new(x, 1, 6), "belt", 1));
        sim.Belts.Put(new(5, 1, 6), sim.Good("coal"));
        sim.Steps(10);
        Assert.Equal(to == "rock" ? Reason.BeltInTheWay : Reason.None, sim.Rooms.WhyNot("hall", to));
        sim.Rooms.Exchange("hall", to);
        sim.Steps(5);
        sim.Rooms.Exchange("hall", "works");
        sim.Steps(5);
        Assert.Equal((4, 0), (sim.Belts.Pieces.Count, sim.Entities.All.Count(e => e.Def.Name == "coal")));
    }

    /// <summary>A plan to take something down that was put away waits until it is back.</summary>
    [Fact]
    public void A_plan_to_take_down_waits_for_its_room()
    {
        var sim = Make();
        var tank = Put(sim, "tank", new(5, 1, 7));
        Assert.True(sim.Building.TakeDown(new[] { sim.Building.ThingOf(tank)! }, asPlan: true).Ok);
        var boss = sim.Spawn("boss", new(3, 1, 7));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "rock"));
        Assert.False(sim.OrderBuild(boss, sim.Building.Sites[0]).Accepted);
        sim = Make(sim);
        sim.Steps(20);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "works"));
        Assert.Equal(0, Assert.Single(sim.Building.Sites).Done);
        Assert.True(sim.OrderBuild(sim.Agents.Single(), sim.Building.Sites[0]).Accepted);
        sim.Steps(100);
        Assert.Equal((0, 0, 0), (sim.Building.Sites.Count, sim.Entities.Count, Pieces(sim, "tank")));
    }

    /// <summary>The room is as it was if an exchange fails or is refused; a pipe of the level is still in the way.</summary>
    [Fact]
    public void A_pipe_beside_a_machine_is_still_in_the_way()
    {
        var sim = Make();
        Put(sim, "tank", new(5, 1, 7));
        sim.Networks.AddSegment(new(6, 1, 7), Kind(sim, "water_pipe"), NetworkSides.All);
        sim.Steps(1);
        Assert.Equal(Reason.PipeInTheWay, sim.Rooms.Exchange("hall", "rock"));
        Assert.Equal((1, 1), (Pieces(sim, "tank"), Pieces(sim, "water_pipe")));
    }
}
