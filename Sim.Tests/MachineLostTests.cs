using Sim;
using static Sim.Tests.PlantBuildTests;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>A machine of whose own pieces some have burst is broken, wherever it goes before anybody has looked, and they stay away until it is mended.</summary>
public class MachineLostTests
{
    private static Simulation Reload(Simulation sim, string way)
    {
        var twin = Define(new Simulation(new World(MaterialTables.CreateFlammable(), Goods())) { WeatherArea = sim.WeatherArea }, false);
        Movers(twin, way);
        WorldSerializer.LoadInto(twin.World, new MemoryStream(Bytes(sim)));
        return twin;
    }

    private static ushort Kind(Simulation sim, string name) => sim.Networks.Catalog.KindId(name);
    private static int Pieces(Simulation sim, string kind) => sim.Networks.Segments.Count(s => s.Kind == Kind(sim, kind));

    private static void Movers(Simulation sim, string way)
    {
        var mats = sim.World.Materials;
        if (way == "lift")
            sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(6, 4, mats.Id("wood")), new MoverPoint[] { new(new(4, 1, 4), "a"), new(new(4, 4, 4), "b") }));
        else if (way == "wall")
            sim.Movers.Add(new MoverSpec("wall", MoverBody.Block(new(1, 2, 2), mats.Id("stone")), new MoverPoint[] { new(new(2, 1, 5), "a"), new(new(9, 1, 5), "b") }) { OnEntity = MoverRule.Push });
    }

    private static void Go(Simulation sim, string way, Entity e)
    {
        switch (way)
        {
            case "built elsewhere": Assert.True(sim.Building.Move(e, new(10, 1, 10), 1).Ok); break;
            case "hands": sim.Entities.Unplace(e); break;
            case "fall": for (int x = 5; x < 7; x++) for (int z = 5; z < 7; z++) sim.Structure.Damage(Piece.Block(new(x, 2, z)), 1_000_000, DamageKind.Blast); break;
            default: sim.Movers.GoTo(sim.Movers.All.Single(), "b"); break;
        }
    }

    private static (Simulation Sim, Entity Boiler) Scene(string way)
    {
        var sim = Yard();
        if (way == "fall") sim.World.SetSolidBox(new(5, 2, 5), new(6, 2, 6), sim.World.Materials.Id("wood"));
        Movers(sim, way);
        var boiler = Put(sim, "boiler", new(5, way == "fall" ? 3 : 1, 5));
        sim.Steps(2);
        return (sim, boiler);
    }

    [Theory]
    [InlineData("built elsewhere", false)]
    [InlineData("built elsewhere", true)]
    [InlineData("hands", false)]
    [InlineData("hands", true)]
    [InlineData("fall", false)]
    [InlineData("fall", true)]
    [InlineData("lift", false)]
    [InlineData("lift", true)]
    [InlineData("wall", false)]
    [InlineData("wall", true)]
    public void What_burst_stays_burst_however_it_is_moved(string way, bool loaded)
    {
        // How long until it is on its way, so that the piece can go just before.
        var (sim, e) = Scene(way);
        var start = e.Cell;
        int ticks = 0;
        for (Go(sim, way, e); e.Cell == start && e.Placement == EntityPlacement.Cells; ticks++)
        {
            Assert.True(ticks < 1000, "it does not move");
            sim.Step();
        }

        (sim, e) = Scene(way);
        if (ticks > 0) Go(sim, way, e);
        for (int i = 1; i < ticks; i++) sim.Step();
        Assert.Equal(start, e.Cell);
        Assert.True(sim.Networks.DestroySegment(start + new Int3(1, 0, 0), Kind(sim, "boiler")));
        var twin = Reload(sim, way);
        if (loaded) (sim, twin) = (twin, sim);
        foreach (var s in new[] { sim, twin })
        {
            e = s.Entities.All.Single(x => x.Def.Name == "boiler");
            if (ticks == 0) Go(s, way, e); else s.Step();
            Assert.True(e.Cell != start || e.Placement != EntityPlacement.Cells);
            var m = s.Machines.Of(e)!;
            Assert.Equal((true, 100), (m.Broken, m.Damage));
        }
        Same(sim, twin);
        twin = Reload(sim, way);
        foreach (var s in new[] { sim, twin })
        {
            e = s.Entities.All.Single(x => x.Def.Name == "boiler");
            if (way == "hands") Assert.True(s.Entities.PlaceInCells(e, new(8, 1, 8), 2));
            s.Steps(100);
            var m = s.Machines.Of(e)!;
            Assert.Equal((MachineStatus.Broken, 3), (m.Status, Pieces(s, "boiler")));
        }
        Same(sim, twin);
        Assert.Equal(100, sim.Machines.Mend(e = sim.Entities.All.Single(x => x.Def.Name == "boiler"), 100));
        sim.Steps(1);
        Assert.Equal((false, 4), (sim.Machines.Of(e)!.Broken, Pieces(sim, "boiler")));
    }

    /// <summary>One that is only damaged takes all its pieces along, and says that it is broken as soon as it stands again.</summary>
    [Fact]
    public void One_broken_by_a_blow_keeps_its_pieces()
    {
        var (sim, e) = Scene("hands");
        Assert.True(sim.Machines.Hit(e, 100));
        sim.Entities.Unplace(e);
        Assert.Equal((MachineStatus.Away, 0), (sim.Machines.Of(e)!.Status, Pieces(sim, "boiler")));
        Assert.True(sim.Entities.PlaceInCells(e, new(8, 1, 8), 1));
        Assert.Equal((MachineStatus.Broken, 4), (sim.Machines.Of(e)!.Status, Pieces(sim, "boiler")));
    }

    /// <summary>As it was seen: a boiler blows the ground away under itself and comes down on what is below.</summary>
    [Fact]
    public void A_boiler_that_explodes_and_falls_is_broken()
    {
        var (sim, e) = Scene("fall");
        int blasts = 0;
        sim.Structure.Exploded += _ => blasts++;
        sim.Networks.Put(e.Cell, Kind(sim, "boiler"), "water", 200, 90);
        Assert.True(sim.Networks.Put(e.Cell, Kind(sim, "boiler"), "steam", 1_000_000, 300, beyond: true) > 0);
        for (int i = 0; i < 1000 && e.Cell.Y > 1; i++) sim.Step();
        Assert.True(blasts > 0);
        sim.Steps(5);
        var m = sim.Machines.Of(e)!;
        Assert.Equal((new Int3(5, 1, 5), true, 100, MachineStatus.Broken, 0), (e.Cell, m.Broken, m.Damage, m.Status, Pieces(sim, "boiler")));
    }

    /// <summary>Two that move at once: neither takes the pieces of the other, about to go, for somebody else's in its new place.</summary>
    [Theory]
    [InlineData("wall", false)]
    [InlineData("wall", true)]
    [InlineData("lift", false)]
    [InlineData("lift", true)]
    public void Machines_that_move_together_all_keep_their_pieces(string way, bool turned)
    {
        var sim = Yard();
        Movers(sim, way);
        var cells = way == "wall" ? new Int3[] { new(4, 1, 5), new(5, 1, 5) } : new Int3[] { new(5, 1, 5), new(5, 2, 5) };
        if (turned) Array.Reverse(cells);
        var tanks = cells.Select(c => sim.Entities.Spawn("tank", c)!).ToList();
        sim.Steps(2);
        Assert.Equal(2, Pieces(sim, "tank"));
        Go(sim, way, tanks[0]);
        for (int i = 0; i < 600; i++)
        {
            sim.Step();
            Assert.True(Pieces(sim, "tank") == 2, $"tick {i}: {string.Join(", ", tanks.Select(t => t.Cell))}");
        }
        Assert.All(tanks, t => Assert.True(!cells.Contains(t.Cell) && !sim.Machines.Of(t)!.Broken));
    }

    /// <summary>One whose pieces have just burst is not counted among others as if it were new.</summary>
    [Fact]
    public void One_that_has_just_burst_is_no_plain_goods()
    {
        var goods = Goods();
        goods.Add(new EntityDef("keg") { Carriable = true });
        var w = new World(MaterialTables.CreateFlammable(), goods);
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = Define(new Simulation(w), false);
        sim.Machines.Add(new MachineDef("keg") { Vessel = "tank", HitPoints = 5 });
        var keg = sim.Entities.Spawn("keg", new(4, 1, 4))!;
        sim.Steps(1);
        Assert.True(sim.Entities.IsPlainGoods(keg));
        sim.Networks.DestroySegment(new(4, 1, 4), Kind(sim, "tank"));
        Assert.False(sim.Entities.IsPlainGoods(keg));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_moving_bursting_and_mending_loses_no_damage(int seed)
    {
        var random = new Random(seed);
        var sim = Yard(12);
        foreach (var (what, i) in new[] { "boiler", "tank", "tank", "engine", "generator", "boiler" }.Select((n, i) => (n, i))) sim.Entities.Spawn(what, new(1 + 3 * (i % 3), 1, 2 + 4 * (i / 3)));
        var twin = Reload(sim, "");
        var hurt = new SortedSet<int>();
        int bursts = 0, mended = 0;
        for (int round = 0; round < 400; round++)
        {
            int dice = random.Next(100), at = random.Next(6), other = random.Next(6), piece = random.Next(1000), turn = random.Next(4);
            Int3 to = new(random.Next(1, 10), random.Next(1, 3), random.Next(1, 10)), there = new(random.Next(1, 10), 1, random.Next(1, 10));
            foreach (var s in new[] { sim, twin })
            {
                var all = s.Entities.All.ToList();
                s.Networks.LoadPendingState();
                var own = s.Networks.Segments.ToList();
                if (dice < 30 && own.Count > 0)
                {
                    var gone = own[piece % own.Count];
                    var whose = all.Single(e => s.Machines.IsConnection(gone.Cell, gone.Kind) && e.Placement == EntityPlacement.Cells && s.Entities.CellsOf(e).Contains(gone.Cell));
                    Assert.True(s.Networks.DestroySegment(gone.Cell, gone.Kind));
                    if (s == sim) (bursts, _) = (bursts + 1, hurt.Add(whose.Id));
                }
                if (dice % 3 == 0) s.Entities.PlaceInCells(all[at], to, turn);
                if (dice % 7 == 0) s.Entities.Unplace(all[other]);
                if (dice % 5 == 0)
                    using (s.World.Telling()) // two at once
                    {
                        s.Entities.PlaceInCells(all[other], there, turn);
                        s.Entities.PlaceInCells(all[at], to, 0);
                    }
                if (dice > 70)
                {
                    s.Steps(1);
                    if (s.Machines.Mend(all[at], 100) > 0 && s == sim) (mended, _) = (mended + 1, hurt.Remove(all[at].Id));
                }
                s.Steps(dice % 2);
            }
            Same(sim, twin);
            if (round % 4 == 0) twin = Reload(sim, "");
            if (dice % 2 == 0) continue;
            Assert.Equal(hurt, sim.Machines.All.Where(m => m.Broken).Select(m => m.Entity!.Id));
            foreach (var e in sim.Entities.All.Where(e => e.Def.Name is "boiler" or "tank" && e.Placement == EntityPlacement.Cells && !hurt.Contains(e.Id)))
                Assert.All(sim.Entities.CellsOf(e), c => Assert.True(sim.Networks.TryGetSegment(c, Kind(sim, e.Def.Name), out _), $"{round}: {e} lacks a piece"));
        }
        Assert.True(bursts > 40 && mended > 5, $"{bursts} burst, {mended} mended");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_the_game_no_longer_makes_a_machine_is_not_mended(bool burst)
    {
        var sim = Yard();
        var boiler = Put(sim, "boiler", new(5, 1, 5));
        if (burst) sim.Networks.DestroySegment(new(5, 1, 5), Kind(sim, "boiler"));
        else sim.Machines.Hit(boiler, 100);
        sim.Steps(1);
        Assert.True(sim.Machines.Of(boiler)!.Broken);

        var goods = Goods();
        goods.Add(new EntityDef("boiler") { Size = new(2, 1, 2), BlocksMovement = true });
        var other = new Simulation(new World(MaterialTables.CreateFlammable(), goods));
        PlantKit.AddTo(other.Networks.Catalog);
        WorldSerializer.LoadInto(other.World, new MemoryStream(Bytes(sim)));
        other.Steps(1);
        var there = other.Entities.Get(boiler.Id)!;
        Assert.Null(other.Machines.Of(there)!.Def);
        Assert.Equal(0, other.Machines.Mend(there, 1000));
        Assert.True(other.Machines.Of(there)!.Broken);

        // Once the game makes it again it can be mended, and has all its pieces.
        var again = Reload(other, "");
        again.Steps(1);
        var back = again.Entities.Get(boiler.Id)!;
        Assert.True(again.Machines.Mend(back, 1000) > 0);
        Assert.False(again.Machines.Of(back)!.Broken);
        Assert.True(again.Networks.TryGetSegment(new(5, 1, 5), Kind(again, "boiler"), out _));
    }
}
