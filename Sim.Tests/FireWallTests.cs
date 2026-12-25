using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>Thin walls and doors against fire: burning through from one side, and letting little heat pass.</summary>
public class FireWallTests
{
    private static readonly Flammability Slow = Flammability.Wood with { BurnsThrough = 60, OutC = -300 };

    private static Simulation Empty(int through = 60)
    {
        var table = MaterialTables.CreateFlammable();
        MaterialTables.AddFuelGases(table);
        table.Add(new("panel", MaterialKind.Solid, 0.5f, 0.4f, 0.3f) { Conductivity = 0, Burn = Slow with { BurnsThrough = through } });
        table.Add(new("plaster", MaterialKind.Solid, 0.9f, 0.9f, 0.9f) { Conductivity = 1, Insulation = 20 });
        table.Add(new("steel", MaterialKind.Solid, 0.6f, 0.6f, 0.6f) { Conductivity = 0 });
        var defs = FireScenes.Defs();
        defs.Add(defs["door"] with { Name = "flat door", GasPassage = 3, HeatConductivity = 1, Insulation = 20, Burn = Slow with { BurnsThrough = through }, FuelUnits = 60 });
        return new Simulation(new World(table, defs) { AmbientTemperature = 20 });
    }

    /// <summary>Two closed rooms of 4 × 3 × 4, x 1…4 and 5…8, with a door between them at x = 5, z = 2, in a wall of a material.</summary>
    private static Simulation Flat(out Entity door, int through = 60, string wall = "steel", string shell = "steel")
    {
        var sim = Empty(through);
        var w = sim.World;
        ushort hull = w.Materials.Id(shell), between = w.Materials.Id(wall);
        w.SetSolidBox(new(0, 0, 0), new(9, 4, 5), hull);
        w.SetSolidBox(new(1, 1, 1), new(8, 3, 4), MaterialTable.Air);
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 4; z++)
            if (z != 2 || y == 3) w.SetFace(new(5, y, z), Axis.X, between);
        door = w.Entities.SpawnOnFace("flat door", new(5, 1, 2), Axis.X)!;
        return sim;
    }

    private static readonly Int3 Inside = new(4, 1, 2), Stairs = new(5, 1, 2);

    private static int Smoke(World w, Int3 c) => w.GetGas(c, w.Materials.Id("smoke")) + w.GetGas(c + Int3.Up, w.Materials.Id("smoke"));

    private static void Open(Entity door, bool open) => door.Set(StateKeys.Open, open);

    private static byte[] Save(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    private static Simulation Load(byte[] file, int through = 60)
    {
        var sim = Empty(through);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    [Fact]
    public void ADoorThatBurnsInsideWarmsTheStairsMoreAndMoreAndThenTheFireComesThrough()
    {
        var sim = Flat(out var door);
        var t = FireTarget.Of(door);
        Assert.True(sim.Fire.Ignite(t, Inside));
        Assert.Equal(FaceSide.Negative, sim.Fire.FireAt(t)!.Value.Side);

        float before = 20;
        int steps = 0;
        while (sim.Fire.FireAt(t) is { Side: FaceSide.Negative } fire)
        {
            float feel = sim.World.GetTemperature(Stairs);
            // Warmer all the time, but never beyond how far the fire has got: 36 of 60 units, from 20 to 300 °C.
            Assert.InRange(feel, before - 0.5f, 20 + 280f * (fire.Burnt + 1) / 36 + 1);
            Assert.Equal(0, sim.Fire.ExposureAt(Stairs).Flames);
            Assert.True(sim.Fire.ExposureAt(Inside).Flames > 0);
            before = feel;
            FireScenes.Steps(sim, 1);
            Assert.True(++steps < 400);
        }
        Assert.InRange(steps, 140, 146); // 36 units at a quarter of one a step
        Assert.InRange(before, 100, 300);
        Assert.True(sim.World.GetTemperature(Inside) > 450);
        Assert.True(Smoke(sim.World, Inside) > 5 * Smoke(sim.World, Stairs)); // what came under the door

        FireScenes.Steps(sim, 5);
        Assert.Equal(1, sim.Fire.ExposureAt(Stairs).Flames);
        Assert.True(sim.World.GetTemperature(Stairs) > 400);
    }

    [Fact]
    public void WithoutTheSettingBothSidesBurnAtOnceWhereverItIsLitFrom()
    {
        var one = Flat(out var a, through: 0);
        var two = Flat(out var b, through: 0);
        Assert.True(one.Fire.Ignite(FireTarget.Of(a), Inside));
        Assert.True(two.Fire.Ignite(b));
        Assert.Equal(FaceSide.Both, one.Fire.FireAt(FireTarget.Of(a))!.Value.Side);
        FireScenes.Steps(one, 30);
        FireScenes.Steps(two, 30);
        Assert.Equal(Save(two), Save(one));
        Assert.True(one.World.GetTemperature(Stairs) > 400);
        Assert.Contains(one.World.CollectState(), b => b.Key == "fire");
        Assert.DoesNotContain(one.World.CollectState(), b => b.Key == "fire sides");
    }

    [Fact]
    public void OpenedItBurnsOnBothSidesAndShutAgainOnOne()
    {
        var sim = Flat(out var door);
        var t = FireTarget.Of(door);
        sim.Fire.Ignite(t, Inside);
        FireScenes.Steps(sim, 20);
        Assert.Equal(0, sim.Fire.ExposureAt(Stairs).Flames);
        Open(door, true);
        Assert.Equal(FaceSide.Both, sim.Fire.FireAt(t)!.Value.Side);
        Assert.Equal(1, sim.Fire.ExposureAt(Stairs).Flames);
        Open(door, false);
        Assert.Equal(FaceSide.Negative, sim.Fire.FireAt(t)!.Value.Side);
        Assert.Equal(0, sim.Fire.ExposureAt(Stairs).Flames);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(10, true)]
    public void ADoorThatStoodOpenLongEnoughBurnsOnOnBothSides(int steps, bool both)
    {
        // By then the air on the other side is as hot as the door needs to catch there.
        var sim = Flat(out var door);
        sim.Fire.Ignite(FireTarget.Of(door), Inside);
        FireScenes.Steps(sim, 20);
        Open(door, true);
        FireScenes.Steps(sim, steps);
        Open(door, false);
        FireScenes.Steps(sim, 2);
        Assert.Equal(both ? FaceSide.Both : FaceSide.Negative, sim.Fire.FireAt(FireTarget.Of(door))!.Value.Side);
    }

    /// <summary>
    /// The door is the only thing that burns, and stays so: any other fire that starts or ends sets all lights anew, and
    /// would hide that the door had not. Lit from inside its light has to move, lit from the stairs to stay.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItsLightMovesWithTheDoorAndIsTheSameAfterALoad(bool fromTheStairs)
    {
        var sim = Flat(out var door);
        sim.Lights.Ambient = 0;
        var (lit, dark) = fromTheStairs ? (Stairs, Inside) : (Inside, Stairs);
        sim.Fire.Ignite(FireTarget.Of(door), lit);
        FireScenes.Steps(sim, 3);
        for (int i = 0; i < 4; i++)
        {
            bool open = i % 2 == 1;
            Assert.Equal(1, sim.Fire.BurningCount);
            Open(door, open);
            // At once, not only when some fire starts or ends.
            Assert.True(sim.Lights.LightAt(lit) > 100);
            Assert.Equal(open, sim.Lights.LightAt(dark) > 0);
            var again = Load(Save(sim));
            Assert.Equal(again.Fire.Lights, sim.Fire.Lights);
            for (int x = 1; x <= 8; x++)
            for (int z = 1; z <= 4; z++) Assert.Equal(again.Lights.LightAt(new(x, 1, z)), sim.Lights.LightAt(new(x, 1, z)));
            FireScenes.Steps(sim, 2);
        }
    }

    /// <summary>Whoever shovels snow beside a burning door does not have all lights gathered anew for each cell: only the door itself moves its light.</summary>
    [Fact]
    public void WhatLiesBesideTheDoorDoesNotMoveItsLight()
    {
        var sim = Flat(out var door);
        sim.Fire.Ignite(FireTarget.Of(door), Inside);
        ushort sand = sim.World.Materials.Id("sand");
        long before = sim.Fire.Version;
        foreach (var c in new[] { Inside, Stairs, Inside + new Int3(0, 0, 1), Stairs + new Int3(0, 0, -1) })
            for (int amount = 10; amount <= 40; amount += 10) sim.World.SetFill(c, sand, (byte)amount);
        Assert.Equal(before, sim.Fire.Version);
        Open(door, true);
        long open = sim.Fire.Version;
        Assert.True(open > before);
        sim.World.SetFill(Inside, sand, 50);
        Assert.Equal(open, sim.Fire.Version);
        Open(door, false);
        Assert.True(sim.Fire.Version > open);
        Assert.Equal(Load(Save(sim)).Fire.Lights, sim.Fire.Lights);
        Assert.Equal(Inside, sim.Fire.Lights.Single().Cell);
    }

    [Fact]
    public void AThinWallPutIntoTheOpenDoorwayMovesTheLightToo()
    {
        var sim = Flat(out var door);
        sim.Lights.Ambient = 0;
        sim.Fire.Ignite(FireTarget.Of(door), Inside);
        Open(door, true);
        for (int y = 1; y <= 2; y++) sim.World.SetFace(new(5, y, 2), Axis.X, sim.World.Materials.Id("steel"));
        Assert.Equal(FaceSide.Negative, sim.Fire.FireAt(FireTarget.Of(door))!.Value.Side);
        Assert.True(sim.Lights.LightAt(Inside) > 100);
        Assert.Equal(0, sim.Lights.LightAt(Stairs));
    }

    [Theory]
    [InlineData(FaceSide.Negative)]
    [InlineData(FaceSide.Positive)]
    public void AFireIsInTheCellOnTheSideThatBurnsAndLightsOthersFromThere(FaceSide side)
    {
        var sim = Flat(out var door, wall: "panel");
        var (lit, step) = side == FaceSide.Negative ? (Inside, new Int3(1, 0, 0)) : (Stairs, Int3.Zero);
        var told = new List<FireInfo>();
        sim.Fire.Ignited += told.Add;
        sim.Fire.Extinguished += (f, _) => told.Add(f);
        var t = FireTarget.Of(door);
        Assert.True(sim.Fire.Ignite(t, lit));
        Assert.Equal((side, lit), (sim.Fire.FireAt(t)!.Value.Side, sim.Fire.FireAt(t)!.Value.Cell));

        // Held to the wall beside it, it lights that on the same side.
        var beside = FireTarget.Face(new(5, 1, 3), Axis.X);
        Assert.True(sim.Fire.IgniteWith(door, beside));
        Assert.Equal((side, new Int3(5, 1, 3) - step), (sim.Fire.FireAt(beside)!.Value.Side, sim.Fire.FireAt(beside)!.Value.Cell));

        // Who stands at it hears that it is there, and not behind the door.
        var someone = sim.Spawn("someone", lit);
        sim.Hazards.Define("person", new HazardLimits { Flames = 1 });
        sim.Hazards.SetKind(someone, "person");
        var from = new List<Int3>();
        sim.Hazards.Exposed += h => { if (h.Kind == HazardKind.Fire) from.Add(h.Source); };
        FireScenes.Steps(sim, 1);
        Assert.Equal(lit, Assert.Single(from));

        // Open it burns on both sides, and then the cell is the door's own.
        Open(door, true);
        Assert.Equal((FaceSide.Both, Stairs), (sim.Fire.FireAt(t)!.Value.Side, sim.Fire.FireAt(t)!.Value.Cell));
        Open(door, false);
        Assert.Equal(lit, sim.Fire.Fires.Single(f => f.Target == t).Cell);
        Assert.Equal(lit, Load(Save(sim)).Fire.FireAt(t)!.Value.Cell);
        sim.Fire.Extinguish(t);
        Assert.Equal(new[] { lit, new Int3(5, 1, 3) - step, lit }, told.Select(f => f.Cell));
        Assert.All(told, f => Assert.Equal(side, f.Side));
    }

    [Fact]
    public void AFireOnBothSidesLightsADoorBesideItOnBoth()
    {
        var sim = Flat(out var door);
        var w = sim.World;
        w.EntityDefs.Add(w.EntityDefs["flat door"] with { Name = "torn door", Burn = Slow with { BurnsThrough = 0, HeatStepC = 0, Gives = Array.Empty<GasYield>() }, FuelUnits = 200 });
        for (int y = 1; y <= 2; y++) w.SetFace(new(5, y, 3), Axis.X, MaterialTable.Air);
        var other = w.Entities.SpawnOnFace("torn door", new(5, 1, 3), Axis.X)!;
        Assert.True(sim.Fire.Ignite(other));
        var t = FireTarget.Of(door);
        for (int i = 0; i < 200 && !sim.Fire.IsBurning(t); i++) FireScenes.Steps(sim, 1);
        Assert.Equal(FaceSide.Both, sim.Fire.FireAt(t)!.Value.Side);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(33)]
    [InlineData(7)]
    [InlineData(100)]
    public void ItComesThroughAtTheStepInWhichThatMuchHasBurnt(int through)
    {
        // 63 units at a quarter of one a step, whether or not there is air behind it that gets hot.
        foreach (bool air in new[] { true, false })
        {
            var sim = Empty(through);
            var w = sim.World;
            w.SetSolidBox(new(0, 0, 0), new(5, 2, 2), w.Materials.Id("steel"));
            w.SetSolid(new(2, 1, 1), MaterialTable.Air);
            if (air) w.SetSolid(new(3, 1, 1), MaterialTable.Air);
            w.SetFace(new(3, 1, 1), Axis.X, w.Materials.Id("panel"));
            w.Materials.Override(w.Materials[w.Materials.Id("panel")] with { Burn = Slow with { BurnsThrough = through, Gives = Array.Empty<GasYield>() } });
            var t = FireTarget.Face(new(3, 1, 1), Axis.X);
            Assert.True(sim.Fire.Ignite(t, new Int3(2, 1, 1)));
            int age = 0;
            for (; sim.Fire.FireAt(t) is { Side: not FaceSide.Both }; age++) FireScenes.Steps(sim, 1);
            Assert.Equal((63 * 4 * through + 99) / 100, age);
        }
    }

    [Theory]
    [InlineData("heat")]
    [InlineData("flame")]
    public void AFireOnTheOtherSideOpensThatSideEarlier(string what)
    {
        var sim = Flat(out var door);
        var t = FireTarget.Of(door);
        sim.Fire.Ignite(t, Inside);
        FireScenes.Steps(sim, 4);
        Assert.Equal(FaceSide.Negative, sim.Fire.FireAt(t)!.Value.Side);
        if (what == "heat") sim.Air.Thermal.SetSource(Stairs, 320);
        else
        {
            // A lantern's cool flame without its glass: it gives next to no heat.
            sim.World.Entities.Defs.Add(new EntityDef("candle") { Burn = Flammability.Torch with { HeatStepC = 1 }, FuelUnits = 200 });
            var candle = sim.World.Entities.Spawn("candle", Stairs)!;
            Assert.True(sim.Fire.Ignite(candle));
        }
        int steps = 0;
        while (sim.Fire.FireAt(t)!.Value.Side != FaceSide.Both)
        {
            FireScenes.Steps(sim, 1);
            Assert.True(++steps < 100); // by itself it would take 140
        }
        Assert.True(what == "heat" ? steps <= 2 : steps > 20);
    }

    [Fact]
    public void ACeilingBurnsThroughFromBelowAndLightsNothingAboveUntilThen()
    {
        var sim = Empty();
        var w = sim.World;
        ushort steel = w.Materials.Id("steel"), panel = w.Materials.Id("panel");
        w.SetSolidBox(new(0, 0, 0), new(5, 8, 5), steel);
        w.SetSolidBox(new(1, 1, 1), new(4, 7, 4), MaterialTable.Air);
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++) w.SetFace(new(x, 4, z), Axis.Y, (x, z) == (2, 2) ? panel : steel);
        var curtain = w.Entities.Spawn("chair", new(2, 4, 2))!;
        var t = FireTarget.Face(new(2, 4, 2), Axis.Y);
        sim.Fire.Ignite(new Int3(2, 3, 2)); // held up to it from below
        Assert.Equal(FaceSide.Negative, sim.Fire.FireAt(t)!.Value.Side);
        while (sim.Fire.FireAt(t) is { Side: FaceSide.Negative })
        {
            Assert.False(sim.Fire.IsBurning(curtain));
            Assert.Equal(0, Smoke(w, new(2, 4, 2)));
            Assert.All(sim.Fire.Lights, l => Assert.True(l.Cell.Y < 4));
            FireScenes.Steps(sim, 1);
        }
        FireScenes.Steps(sim, 60);
        Assert.True(sim.Fire.IsBurning(curtain) || w.Entities.Get(curtain.Id) == null);
    }

    [Fact]
    public void PutOutAndLitFromTheOtherSideItGoesOnFromWhatIsLeft()
    {
        var sim = Flat(out var door);
        var t = FireTarget.Of(door);
        sim.Fire.Ignite(t, Inside);
        FireScenes.Steps(sim, 60);
        int burnt = sim.Fire.BurntOf(t);
        sim.Fire.Extinguish(t);
        FireScenes.Steps(sim, FireSim.DampSteps + 1);
        if (!sim.Fire.IsBurning(t)) Assert.True(sim.Fire.Ignite(t, Stairs));
        var fire = sim.Fire.FireAt(t)!.Value;
        Assert.InRange(fire.Burnt, burnt, burnt + 1);
        Assert.NotEqual(FaceSide.Both, fire.Side);
    }

    [Fact]
    public void AFileSavedAtAnyMomentAlsoInsideAnEventGoesOnExactlyTheSame()
    {
        var sim = Flat(out var door, wall: "panel", shell: "plaster");
        var files = new List<byte[]>();
        void Watch(Simulation s, List<string> log)
        {
            s.Fire.Ignited += f => log.Add($"lit {f}");
            s.Fire.BurntOut += f => log.Add($"gone {f}");
        }
        var log = new List<string>();
        var starts = new List<int>();
        void Take() { files.Add(Save(sim)); starts.Add(log.Count); }
        Watch(sim, log);
        sim.Fire.Ignited += _ => { if (sim.Tick > 0 && files.Count < 12) Take(); };
        sim.Fire.Ignite(new Int3(4, 1, 1));
        sim.Fire.Ignite(FireTarget.Of(door), Inside);
        for (int i = 0; i < 1500; i++)
        {
            sim.Step();
            if (i % 211 == 5) Take();
        }
        Assert.Contains(log, l => l.StartsWith("lit") && l.Contains("Side = Negative"));
        var end = Save(sim);
        for (int i = 0; i < files.Count; i++)
        {
            var again = Load(files[i]);
            Assert.Equal(files[i], Save(again));
            var rest = new List<string>();
            Watch(again, rest);
            while (again.Tick < sim.Tick) again.Step();
            Assert.Equal(log.Skip(starts[i]), rest);
            Assert.Equal(end, Save(again));
        }
    }

    [Fact]
    public void WhatWentOutBeforeItWasThroughIsCharredOnThatSideAlsoAfterALoad()
    {
        var sim = Flat(out var door, wall: "panel");
        var (t, wall, both) = (FireTarget.Of(door), FireTarget.Face(new(5, 1, 4), Axis.X), FireTarget.Face(new(5, 3, 1), Axis.X));
        sim.Fire.Ignite(t, Inside);
        sim.Fire.Ignite(wall, new(5, 1, 4));
        sim.Fire.Ignite(both);
        FireScenes.Steps(sim, 12);
        foreach (var target in new[] { t, wall, both }) Assert.True(sim.Fire.Extinguish(target));
        FaceSide Side(Simulation s, FireTarget of) => s.Fire.Charred.Single(c => c.Target == of).Side;
        foreach (var s in new[] { sim, Load(Save(sim)) })
        {
            Assert.Equal((FaceSide.Negative, FaceSide.Positive, FaceSide.Both), (Side(s, t), Side(s, wall), Side(s, both)));
            Assert.Equal(Save(sim), Save(s));
        }
        // With both of them gone nothing is left to say.
        sim.World.Entities.Remove(door);
        sim.World.SetFace(new(5, 1, 4), Axis.X, sim.World.Materials.Id("steel"));
        sim.Fire.ExtinguishAll();
        foreach (var c in sim.Fire.Charred)
            if (c.Side != FaceSide.Both) sim.World.SetFace(c.Target.Cell, Axis.X, sim.World.Materials.Id("steel"));
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "fire sides");
    }

    [Fact]
    public void SeveralEventsStillToBeToldKeepTheirSides()
    {
        var sim = Flat(out var door, wall: "panel");
        byte[]? file = null;
        var log = new List<string>();
        sim.Fire.Ignited += f => { log.Add(f.ToString()); file ??= Save(sim); };
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 4; z++) sim.World.SetTemperature(new(4, y, z), 1500); // door and wall catch in one step
        FireScenes.Steps(sim, 5);
        Assert.True(log.Count >= 2);
        Assert.All(log, l => Assert.Contains("Side = Negative", l));
        var again = Load(file!);
        var rest = new List<string>();
        again.Fire.Ignited += f => rest.Add(f.ToString());
        while (again.Tick < sim.Tick) again.Step();
        Assert.Equal(log.Skip(1), rest);
        Assert.Equal(Save(sim), Save(again));
    }

    [Fact]
    public void ADamagedBlockOfSidesIsRefusedAndChangesNothing()
    {
        var sim = Flat(out var door);
        var beside = FireTarget.Face(new(5, 3, 4), Axis.X);
        sim.World.SetFace(beside.Cell, Axis.X, sim.World.Materials.Id("panel"));
        sim.Fire.Ignite(beside, new(5, 3, 4));
        FireScenes.Steps(sim, 8);
        sim.Fire.Extinguish(beside);
        sim.Fire.Ignite(FireTarget.Of(door), Inside);
        var blocks = sim.World.CollectState();
        var good = blocks.Single(b => b.Key == "fire sides").Bytes;
        int refused = 0, taken = 0;
        void Try(byte[] bytes, bool mustFail)
        {
            var file = OldFormats.Write(sim.World, 5, blocks.Select(b => b.Key == "fire sides" ? (b.Key, b.Version, bytes) : b).ToArray());
            var target = Empty();
            var before = Save(target);
            try { WorldSerializer.LoadInto(target.World, new MemoryStream(file)); }
            catch (InvalidDataException)
            {
                refused++;
                Assert.Equal(before, Save(target));
                return;
            }
            Assert.False(mustFail);
            FireScenes.Steps(target, 3);
            Load(Save(target));
            taken++;
        }
        Try(good, false);
        Assert.Equal(1, taken);
        for (int cut = 1; cut < good.Length; cut++) Try(good[..cut], true);
        Try(good.Append((byte)0).ToArray(), true);
        for (int i = 0; i < good.Length; i++)
            foreach (byte flip in new byte[] { 1, 2, 0x7F, 0x80 })
            {
                var bad = (byte[])good.Clone();
                bad[i] ^= flip;
                Try(bad, false);
            }
        Assert.True(refused > good.Length + 20 && taken > 1, $"{refused} refused, {taken} taken");
    }

    [Fact]
    public void RandomPlayGivesTheSameWithAndWithoutSaving()
    {
        for (int seed = 1; seed <= 6; seed++)
        {
            byte[] Play(bool saving)
            {
                var random = new Random(seed);
                var sim = Flat(out var door, through: 40, wall: "panel", shell: seed % 2 == 0 ? "plaster" : "steel");
                int id = door.Id;
                sim.Lights.Ambient = 0;
                for (int i = 0; i < 160; i++)
                {
                    var c = new Int3(random.Next(1, 9), random.Next(1, 4), random.Next(1, 5));
                    int what = random.Next(24);
                    if (what < 3) sim.Fire.Ignite(c);
                    else if (what == 3) sim.Fire.Extinguish(c);
                    else if (what == 4 && sim.World.Entities.Get(id) is { } d) Open(d, !d.IsOpen);
                    else if (what == 5) sim.World.SetTemperature(c, random.Next(100, 900));
                    else if (what == 6) sim.World.SetFill(c, sim.World.Materials.Id("water"), 60);
                    else if (what == 7) sim.World.SetFace(new(5, c.Y, c.Z), Axis.X, sim.World.Materials.Id("panel"));
                    else if (what == 8) sim.World.SetGas(c, sim.World.Materials.Id("smoke"), 0);
                    for (int n = random.Next(1, 14); n > 0; n--) sim.Step();
                    if (saving && i % 3 == 0) sim = Load(Save(sim), through: 40);
                    if (saving || i % 5 != 0) continue;
                    // What is lit follows from what burns, whatever led there.
                    var again = Load(Save(sim), through: 40);
                    for (int x = 1; x <= 8; x++)
                    for (int z = 1; z <= 4; z++) Assert.Equal(again.Lights.LightAt(new(x, 1, z)), sim.Lights.LightAt(new(x, 1, z)));
                }
                Assert.True(sim.Fire.UnitsBurnt > 0);
                return Save(sim);
            }
            Assert.Equal(Play(false), Play(true));
        }
    }

    [Fact]
    public void ReadyMadeWoodHoldsAFireBackAndClothDoesNot()
    {
        foreach (var (name, holds) in new[] { ("wood", true), ("cloth", false) })
        {
            var sim = Flat(out _, wall: name);
            var t = FireTarget.Face(new(5, 1, 4), Axis.X);
            Assert.True(sim.Fire.Ignite(t, new Int3(4, 1, 4)));
            FireScenes.Steps(sim, 3);
            Assert.Equal(holds ? FaceSide.Negative : FaceSide.Both, sim.Fire.FireAt(t)!.Value.Side);
            Assert.Equal(holds, sim.World.GetTemperature(new(5, 1, 4)) < 100);
        }
    }

    /// <summary>
    /// A small closed hut of thin wood keeps its smoke in as long as nothing is burnt through, so a fire inside chokes and the
    /// hut stays. With a window or a doorway, lit from outside, or of wood that burns on both sides at once, it burns down.
    /// </summary>
    [Theory]
    [InlineData(4, "closed", false)]
    [InlineData(6, "closed", false)]
    [InlineData(4, "window", true)]
    [InlineData(6, "window", true)]
    [InlineData(4, "doorway", true)]
    [InlineData(6, "doorway", true)]
    [InlineData(4, "lit from outside", true)]
    [InlineData(6, "lit from outside", true)]
    [InlineData(4, "both sides at once", true)]
    public void ASmallClosedHutChokesTheFireInsideIt(int size, string how, bool burnsDown)
    {
        var table = MaterialTables.CreateFlammable();
        ushort wood = table.Id("wood");
        if (how == "both sides at once") table.Override(table[wood] with { Burn = table[wood].Burn! with { BurnsThrough = 0 } });
        var w = new World(table) { AmbientTemperature = 10 };
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), table.Id("stone"));
        w.SetSolid(new(0, 20, 0), table.Id("stone")); // open sky above it
        var at = new Int3(5, 1, 5);
        int pieces = 0;
        void Put(Int3 c, Axis axis) { w.SetFace(at + c, axis, wood); pieces++; }
        for (int i = 0; i < size; i++)
        {
            for (int y = 0; y < 3; y++)
            {
                bool gap = i == size / 2 && (how == "doorway" && y < 2 || how == "window" && y == 1);
                if (!gap) Put(new(0, y, i), Axis.X);
                Put(new(size, y, i), Axis.X);
                Put(new(i, y, 0), Axis.Z);
                Put(new(i, y, size), Axis.Z);
            }
            for (int x = 0; x < size; x++) Put(new(x, 3, i), Axis.Y);
        }
        var sim = new Simulation(w);
        int burnt = 0;
        sim.Fire.BurntOut += _ => burnt++;
        var corner = at + new Int3(size - 1, 0, size - 1);
        Assert.True(sim.Fire.Ignite(FireTarget.Face(corner + new Int3(1, 0, 0), Axis.X), how == "lit from outside" ? corner + new Int3(1, 0, 0) : corner));
        for (int i = 0; i < 1000 && sim.Fire.BurningCount > 0; i++) FireScenes.Steps(sim, 1);
        Assert.Equal(0, sim.Fire.BurningCount);
        Assert.Equal(burnsDown ? pieces : 0, burnt);
    }

    /// <summary>Water puts a wall or a shut door out from either side, also from the one that does not burn yet.</summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public void WaterOnEitherSidePutsAWallOrADoorOut(int x, bool isDoor)
    {
        var sim = Flat(out var door, wall: "wood");
        var t = isDoor ? FireTarget.Of(door) : FireTarget.Face(new(5, 1, 4), Axis.X);
        Assert.True(sim.Fire.Ignite(t, isDoor ? Inside : new Int3(4, 1, 4)));
        FireScenes.Steps(sim, 3);
        Assert.Equal(FaceSide.Negative, sim.Fire.FireAt(t)!.Value.Side);
        FireEnd? end = null;
        sim.Fire.Extinguished += (f, e) => { if (f.Target == t) end = e; };
        for (int z = 1; z <= 4; z++) sim.World.SetFill(new(x, 1, z), sim.World.Materials.Id("water"), 255);
        FireScenes.Steps(sim, 1);
        Assert.Equal(FireEnd.Doused, end);
        Assert.False(sim.Fire.IsBurning(t));
    }

    /// <summary>A file from before there were sides: what burnt on both of them then does so still.</summary>
    [Fact]
    public void InAFileWithoutSidesWoodThatBurnsGoesOnBurningOnBoth()
    {
        var sim = Flat(out _, wall: "wood");
        var t = FireTarget.Face(new(5, 1, 4), Axis.X);
        Assert.True(sim.Fire.Ignite(t, new Int3(4, 1, 4)));
        FireScenes.Steps(sim, 3);
        var old = Load(OldFormats.Write(sim.World, 5, sim.World.CollectState().Where(b => b.Key != "fire sides").ToArray()));
        Assert.Equal(FaceSide.Both, old.Fire.FireAt(t)!.Value.Side);
        FireScenes.Steps(old, 5);
        Assert.Equal(1, old.Fire.ExposureAt(new(5, 1, 4)).Flames);
        Assert.True(old.World.GetTemperature(new(5, 1, 4)) > 300);
    }

    /// <summary>
    /// A floor of wooden blocks, level with the ground outside, in a room of thin brick walls: all of it burns, and none of it
    /// reaches out under or through the wall. (Drawings had shown flames at the foot of the wall outside.)
    /// </summary>
    [Fact]
    public void AFloorOfBlocksBurnsInsideTheWallsThatStandOnItsEdge()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(4, 0, 4), new(9, 0, 9), w.Materials.Id("wood"));
        for (int y = 1; y <= 3; y++)
        for (int i = 4; i <= 9; i++)
        {
            w.SetFace(new(4, y, i), Axis.X, brick);
            w.SetFace(new(10, y, i), Axis.X, brick);
            w.SetFace(new(i, y, 4), Axis.Z, brick);
            w.SetFace(new(i, y, 10), Axis.Z, brick);
        }
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++) Assert.True(sim.Fire.Ignite(FireTarget.Block(new(x, 0, z))));
        for (int step = 0; step < 30; step++)
        {
            FireScenes.Steps(sim, 1);
            Assert.Equal(36, sim.Fire.BurningCount);
            Assert.True(sim.Fire.ExposureAt(new(4, 1, 6)).Flames > 0);
            for (int i = 3; i <= 10; i++)
            for (int y = 0; y <= 2; y++)
                foreach (var c in new Int3[] { new(3, y, i), new(10, y, i), new(i, y, 3), new(i, y, 10) }) Assert.Equal(0, sim.Fire.ExposureAt(c).Flames);
        }
    }

    // ---- heat through insulated walls ----

    private static World Pair(string wall, int warm, int cool)
    {
        var w = Empty().World;
        w.SetSolidBox(new(0, 0, 0), new(3, 2, 2), w.Materials.Id("steel"));
        w.SetSolid(new(1, 1, 1), MaterialTable.Air);
        w.SetSolid(new(2, 1, 1), MaterialTable.Air);
        w.SetFace(new(2, 1, 1), Axis.X, w.Materials.Id(wall));
        w.SetTemperature(new(1, 1, 1), warm);
        w.SetTemperature(new(2, 1, 1), cool);
        return w;
    }

    [Fact]
    public void AnInsulatedWallLetsThroughExactlyItsShare()
    {
        // Held at 750 and 100 °C: 650 / 256 / 20 of a degree a step.
        var w = Pair("plaster", 750, 100);
        var heat = new ThermalSim(w);
        heat.SetSource(new(1, 1, 1), 750);
        double sum = 0;
        for (int i = 0; i < 2000; i++)
        {
            w.SetTemperature(new(2, 1, 1), 100);
            heat.Step();
            sum += w.GetTemperature(new(2, 1, 1)) - 100;
        }
        Assert.Equal(650.0 / 65536 * (256 / 20) * 2000, sum, 0.5);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(2, 2)]
    [InlineData(120, 60)]
    public void InsulationThatComesOutEvenIsTheSameAsLessConductivity(int conductivity, int insulation)
    {
        static World Make(byte k, int insulation)
        {
            var t = MaterialTables.CreateFlammable();
            t.Add(new("w", MaterialKind.Solid, 1, 1, 1) { Conductivity = k, Insulation = insulation });
            var w = new World(t) { AmbientTemperature = 20 };
            w.SetSolidBox(new(0, 0, 0), new(5, 5, 5), t.Id("w"));
            w.SetSolidBox(new(1, 1, 1), new(4, 4, 4), MaterialTable.Air);
            w.SetFace(new(3, 1, 1), Axis.X, t.Id("w"));
            w.SetTemperature(new(2, 2, 2), 900);
            return w;
        }
        var a = Make((byte)conductivity, insulation);
        var b = Make((byte)(conductivity / insulation), 1);
        var (heatA, heatB) = (new ThermalSim(a), new ThermalSim(b));
        for (int i = 0; i < 300; i++)
        {
            heatA.Step();
            heatB.Step();
            Assert.Equal(b.TemperatureCells(), a.TemperatureCells());
        }
    }

    [Fact]
    public void WarmthThatPassesSlowlyStillPassesUntilBothSidesAreLevelAndThenAllRests()
    {
        var w = Pair("plaster", 220, 120);
        var heat = new ThermalSim(w);
        int steps = 0;
        while (heat.ActiveCount > 0)
        {
            heat.Step();
            Assert.Equal(340f, w.GetTemperature(new(1, 1, 1)) + w.GetTemperature(new(2, 1, 1)));
            Assert.True(++steps < 40000);
        }
        Assert.InRange(w.GetTemperature(new(1, 1, 1)) - w.GetTemperature(new(2, 1, 1)), 0, 0.25f);
    }

    [Fact]
    public void AnInsulatedDoorHoldsWhatItSaysAndNothingWhenOpen()
    {
        float After(int insulation, bool open)
        {
            var sim = Empty();
            var w = sim.World;
            w.EntityDefs.Add(w.EntityDefs["door"] with { Name = "hatch", HeatConductivity = 1, Insulation = insulation });
            w.SetSolidBox(new(0, 0, 0), new(3, 3, 2), w.Materials.Id("steel"));
            w.SetSolidBox(new(1, 1, 1), new(2, 2, 1), MaterialTable.Air);
            var door = w.Entities.SpawnOnFace("hatch", new(2, 1, 1), Axis.X)!;
            if (open) Open(door, true);
            for (int y = 1; y <= 2; y++) sim.Air.Thermal.SetSource(new(1, y, 1), 750);
            FireScenes.Steps(sim, 100);
            return w.GetTemperature(new(2, 1, 1));
        }
        Assert.InRange(After(1, false), 230, 260);
        Assert.InRange(After(20, false), 30, 37);
        Assert.True(After(20, true) > 740);
    }

    [Fact]
    public void ALevelCanSayIt()
    {
        var sim = Empty();
        var level = LevelReader.Read("level 1\nsize 2 2 2\nmaterial lath kind=solid color=1,1,1 conductivity=1 insulation=30\nmaterial wood insulation=4\n");
        Assert.Equal((1, 30), (level.World.Materials[level.World.Materials.Id("lath")].Conductivity, level.World.Materials[level.World.Materials.Id("lath")].Insulation));
        Assert.Equal(4, level.World.Materials[level.World.Materials.Id("wood")].Insulation);
        var again = LevelReader.Read(LevelWriter.Write(level));
        Assert.Equal(30, again.World.Materials[again.World.Materials.Id("lath")].Insulation);
        Assert.Equal(4, again.World.Materials[again.World.Materials.Id("wood")].Insulation);
        foreach (string bad in new[] { "0", "257", "-1", "x" })
            Assert.ThrowsAny<Exception>(() => LevelReader.Read($"level 1\nsize 2 2 2\nmaterial wood insulation={bad}\n"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EntityDef("d") { Insulation = 0 });
    }
}
