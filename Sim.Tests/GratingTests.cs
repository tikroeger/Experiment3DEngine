using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>Gratings (<see cref="MaterialDef.Grated"/>): they carry people and coarse things, and for everything else are not there. And railings (<see cref="EntityDef.ReachOver"/>).</summary>
public class GratingTests
{
    private static MaterialTable Table()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(MaterialTable.Grating);
        t.Add(new("ash", MaterialKind.Granular, 0.4f, 0.4f, 0.4f, Repose: 90) { Sifts = true });
        return t;
    }

    private static EntityDefTable Defs()
    {
        var defs = LadderTests.Defs();
        defs.Add(new EntityDef("railing") { FaceMounted = true, BlocksMovement = true, ReachOver = true });
        defs.Add(new EntityDef("gate")
        {
            FaceMounted = true, BlocksMovement = true, ReachOver = true, Openable = true, PassableWhenOpen = true,
            Verbs = new VerbDef[] { new(VerbNames.Open, 0.4, 1), new(VerbNames.Close, 0.4, 1) },
        });
        return defs;
    }

    /// <summary>A stone box with a floor half way up in part of it: of a grating, or none at all in the same places.</summary>
    private static Simulation Hall(string? floor, int seed, bool roof)
    {
        var w = new World(Table(), Defs());
        ushort stone = w.Materials.Id("stone"), mat = floor == null ? (ushort)0 : w.Materials.Id(floor);
        w.SetSolidBox(new(0, 0, 0), new(9, roof ? 9 : 8, 9), stone);
        w.SetSolidBox(new(1, 1, 1), new(8, 8, 8), 0);
        var r = new Random(seed);
        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 8; x++)
        {
            if (r.Next(5) > 0) w.SetFace(new(x, 5, z), Axis.Y, mat);
            if (r.Next(12) == 0) w.SetFace(new(x, r.Next(1, 8), z), Axis.X, mat);
            if (r.Next(12) == 0) w.SetFace(new(x, r.Next(1, 8), z), Axis.Z, mat);
            if (r.Next(12) == 0) w.SetFace(new(x, 3, z), Axis.Y, stone);
        }
        return new Simulation(w);
    }

    private static void SameButForTheFloor(World a, World b)
    {
        Assert.Equal(a.Chunks.Count, b.Chunks.Count);
        foreach (var (at, one) in a.Chunks)
        {
            var two = b.Chunks[at];
            Assert.Equal(one.FillMat, two.FillMat);
            Assert.Equal(one.FillAmt, two.FillAmt);
        }
        for (int y = 0; y < 12; y++)
        for (int z = 0; z < 10; z++)
        for (int x = 0; x < 10; x++)
        {
            var c = new Int3(x, y, z);
            Assert.Equal(a.GetTemperatureUnits(c), b.GetTemperatureUnits(c));
            foreach (string gas in new[] { "steam", "smoke" }) Assert.Equal(a.GetGasFine(c, a.Materials.Id(gas)), b.GetGasFine(c, b.Materials.Id(gas)));
            Assert.Equal(a.IsExposedToSky(c), b.IsExposedToSky(c));
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void SteamHeatWaterAndAshGoAsIfItWereNotThere(int seed, bool roof)
    {
        var sims = new[] { Hall("grating", seed, roof), Hall(null, seed, roof) };
        foreach (var sim in sims)
        {
            var w = sim.World;
            var r = new Random(seed);
            for (int step = 0; step < 900; step++)
            {
                if (step < 400 && step % 10 == 0)
                {
                    var c = new Int3(r.Next(1, 9), r.Next(5, 9), r.Next(1, 9));
                    if (w.GetFill(c).Amt == 0) w.SetFill(c, w.Materials.Id(r.Next(3) switch { 0 => "ash", 1 => "sand", _ => "water" }), (byte)r.Next(30, 255));
                    w.AddGas(new(r.Next(1, 9), r.Next(1, 9), r.Next(1, 9)), w.Materials.Id(r.Next(2) == 0 ? "steam" : "smoke"), 150);
                }
                if (step == 100) sim.Air.Thermal.SetSource(new(4, 2, 4), 300, 40);
                sim.Step();
            }
        }
        SameButForTheFloor(sims[0].World, sims[1].World);
    }

    [Fact]
    public void LightSightAndSoundPass()
    {
        var (grating, none, wood) = (Hall("grating", 5, true).World, Hall(null, 5, true).World, Hall("wood", 5, true).World);
        using var light = Lamp(grating);
        using var plain = Lamp(none);
        using var dark = Lamp(wood);
        int darker = 0;
        var heard = Sound.EmitSound(grating, new Int3(4, 1, 4), 14);
        var open = Sound.EmitSound(none, new Int3(4, 1, 4), 14);
        for (int i = 0; i < 1000; i++)
        {
            var c = new Int3(i % 10, i / 100, i / 10 % 10);
            Assert.Equal(plain.LightAt(c), light.LightAt(c));
            if (dark.LightAt(c) < light.LightAt(c)) darker++;
            Assert.Equal(open.At(c), heard.At(c));
            var eye = new Vec3d(4.5, 6.6, 4.5);
            Assert.Equal(Perception.CanSeeCell(none, eye, c), Perception.CanSeeCell(grating, eye, c));
        }
        Assert.True(darker > 20, $"{darker}");

        static LightMap Lamp(World w)
        {
            var map = new LightMap(w, 5);
            map.AddLight(new(4, 2, 4), 12, 210);
            return map;
        }
    }

    [Fact]
    public void ItCarriesPeopleThingsAndWhatIsCoarse()
    {
        var w = new World(Table(), Defs());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), ash = w.Materials.Id("ash"), rubble = w.Materials.Id("rubble");
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), stone);
        for (int i = 0; i < 100; i++) w.SetFace(new(i % 10, 5, i / 10), Axis.Y, w.Materials.Id("grating"));
        var sim = new Simulation(w);
        sim.Falls.Enabled = true;
        var a = sim.Spawn("a", new(1, 5, 1));
        var coin = w.Entities.Spawn("coin", new(3, 5, 3))!;
        w.SetFill(new(5, 5, 5), rubble, 100);
        w.SetFill(new(7, 5, 7), ash, 60);
        Assert.True(sim.Materials.Deposit(2, 7, 12, snow, 80));
        Assert.Equal(80, w.GetFill(new(2, 5, 7)).Amt); // it lies on it, and rain goes through
        Assert.True(sim.Materials.Deposit(8, 2, 12, w.Materials.Id("water"), 80));
        Assert.Equal(80, w.GetFill(new(8, 1, 2)).Amt);
        Assert.True(sim.OrderMove(a, new(8, 5, 8)).Accepted);
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(new(8, 5, 8), a.Cell);
        Assert.Equal(5, coin.Cell.Y);
        Assert.Equal((rubble, (byte)100), w.GetFill(new(5, 5, 5)));
        Assert.Equal(0, w.GetFill(new(7, 5, 7)).Amt);
        Assert.Equal((ash, (byte)60), w.GetFill(new(7, 1, 7)));
        // Once it is gone what lay on it falls.
        w.SetFace(new(5, 5, 5), Axis.Y, 0);
        for (int i = 0; i < 200; i++) sim.Step();
        Assert.Equal(0, w.GetFill(new(5, 5, 5)).Amt);
    }

    [Fact]
    public void ABlastGoesOnThroughIt()
    {
        int Broken(string floor)
        {
            var w = new World(Table());
            ushort wood = w.Materials.Id("wood"), mat = w.Materials.Id(floor);
            w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
            for (int i = 0; i < 100; i++) w.SetFace(new(i % 10, 3, i / 10), Axis.Y, mat);
            for (int i = 0; i < 100; i++) w.SetFace(new(i % 10, 5, i / 10), Axis.Y, wood);
            var sim = new Simulation(w);
            sim.Structure.Explode(new(5, 1, 5), 6, 60);
            return Enumerable.Range(0, 100).Count(i => w.GetFace(new(i % 10, 5, i / 10), Axis.Y) == 0);
        }
        Assert.True(Broken("grating") > 0);
        Assert.Equal(0, Broken("stone"));
    }

    [Fact]
    public void LevelsSayItAndAreToldWhatIsWrong()
    {
        const string text = """
            level 1
            size 3 2 3
            material mesh kind=solid color=0.3,0.3,0.3 grated=true
            material soot kind=granular color=0.1,0.1,0.1 sifts=true
            material sand sifts=false
            legend
            # = solid stone
            m = floor mesh
            end
            layer 0
            ###
            ###
            ###
            end
            layer 1
            ...
            .m.
            ...
            end
            """;
        var level = LevelReader.Read(text);
        var mats = level.World.Materials;
        Assert.True(mats[mats.Id("mesh")].Grated && mats[mats.Id("soot")].Sifts && !mats[mats.Id("sand")].Sifts);
        var again = LevelReader.Read(LevelWriter.Write(level)).World.Materials;
        Assert.True(again[again.Id("mesh")].Grated && again[again.Id("soot")].Sifts && !again[again.Id("sand")].Sifts);
        foreach (var (from, to, says) in new[]
        {
            ("grated=true", "grated=1", "grated=true or grated=false"), ("sifts=true", "sifts=yes", "sifts=true or sifts=false"),
            ("sand sifts=false", "sand grated=true", "no solid"), ("sand sifts=false", "stone sifts=true", "not granular"),
        })
            Assert.Contains(says, Assert.Throws<LevelFormatException>(() => LevelReader.Read(text.Replace(from, to))).Message);
    }

    // ---- railings ----

    [Fact]
    public void ARailingIsInTheWayOfFeetOnly()
    {
        var w = new World(Table(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 4), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        for (int z = 0; z < 5; z++) Assert.NotNull(w.Entities.SpawnOnFace("railing", new(5, 1, z), Axis.X));
        var a = sim.Spawn("a", new(4, 1, 2));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(6, 1, 2)).Why);
        Assert.True(Perception.HasLineOfSight(w, new(4.5, 1.5, 2.5), new(7.5, 1.5, 2.5)));
        Assert.Equal(Sound.HearingAt(w, new(4, 1, 2), 9, new(5, 1, 2)), Sound.HearingAt(w, new(5, 1, 2), 9, new(4, 1, 2)));
        // A chest behind it is opened over it; what is thrown goes over; water runs under.
        var chest = w.Entities.Spawn("chest", new(5, 1, 2))!;
        Assert.Contains(new Int3(4, 1, 2), sim.InteractionSpots(chest));
        Assert.True(sim.OrderInteract(a, chest, VerbNames.Open).Accepted);
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.True(chest.IsOpen);
        w.SetFill(new(4, 1, 0), w.Materials.Id("water"), 200);
        bool ran = false;
        for (int i = 0; i < 100; i++)
        {
            sim.Step();
            ran |= w.GetFill(new(5, 1, 0)).Amt > 0;
        }
        Assert.True(ran);
        // What is thrown low passes over it.
        var flight = sim.Flights.Launch("coin", new Vec3d(4.5, 1.6, 3.5), new Int3(6000, 0, 0));
        Assert.NotNull(flight);
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.True(w.Entities.All.Single(e => e.Def.Name == "coin").Cell.X >= 5);
        // A gate in it lets people through.
        w.Entities.Remove(w.Entities.OnFace(new(5, 1, 4), Axis.X)[0]);
        Assert.NotNull(w.Entities.SpawnOnFace("gate", new(5, 1, 4), Axis.X));
        Assert.True(sim.OrderMove(a, new(8, 1, 4)).Accepted);
        for (int i = 0; i < 400; i++) sim.Step();
        Assert.Equal(new(8, 1, 4), a.Cell);
    }

    [Fact]
    public void ARailingStandsOnTheFloorBesideIt()
    {
        var sim = LadderTests.Storeys("none");
        sim.World.EntityDefs.Add(new EntityDef("railing") { FaceMounted = true, BlocksMovement = true, ReachOver = true });
        sim.Building.Add(new BuildDef("railing", BuildForm.InWall, "railing"));
        var w = sim.World;
        for (int z = 1; z < 4; z++) for (int y = 1; y < 5; y++) w.SetFace(new(6, y, z), Axis.X, 0); // nothing under the edge
        Assert.Equal(BuildReason.Unsupported, sim.Building.Check("railing", new(3, 3, 2), 1).First);
        var built = sim.Building.Build(new BuildOrder(Enumerable.Range(1, 3).Select(z => new BuildItem("railing", new(5, 5, z), 1)).ToArray()));
        Assert.True(built.Ok, $"{built.First}");
        Assert.Equal(3, built.Built.Count);
        Assert.True(w.Entities.FaceBlocksMovement(new(6, 5, 2), Axis.X));
        sim.Structure.Remove(Piece.Face(new(6, 5, 2), Axis.Y), BuildFlags.IgnoreAgents);
        Assert.Single(w.Entities.All, e => e.Cell.Z == 1);
        Assert.DoesNotContain(w.Entities.All, e => e.Cell.Z == 2);
    }

    [Fact]
    public void WhatIsReachedOverHasToBeLow()
    {
        var defs = EntityDefTable.CreateDefault();
        Assert.Throws<ArgumentException>(() => defs.Add(new EntityDef("x") { ReachOver = true }));
        Assert.Throws<ArgumentException>(() => defs.Add(new EntityDef("x") { ReachOver = true, FaceMounted = true, BlocksMovement = true, BlocksSight = true }));
        Assert.Throws<ArgumentException>(() => defs.Add(new EntityDef("x") { ReachOver = true, FaceMounted = true, BlocksMovement = true, Size = new(1, 2, 1) }));
    }

    [Fact]
    public void DrawnItIsBarsWithBeamsUnderThem()
    {
        var w = new World(Table());
        w.SetFace(new(1, 2, 1), Axis.Y, w.Materials.Id("grating"));
        var mesh = ChunkMesher.Build(w, new(0, 0, 0));
        var heights = Enumerable.Range(0, mesh.VertexCount).Select(i => mesh.Positions[3 * i + 1]).ToList();
        Assert.Equal(2f, heights.Max(), 4);
        Assert.Equal(2f - 0.18f, heights.Min(), 4);
        Assert.True(mesh.VertexCount < 400);
    }
}
