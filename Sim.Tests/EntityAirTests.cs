using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Shut doors and windows hold back gas and heat; open ones do not.</summary>
public class EntityAirTests
{
    // A stone house with two rooms: west x 1..10, east x 11..20, both y 1..3 and z 1..10,
    // split by a thin wall on the plane x = 11 with a doorway two cells high at z = 5.
    private const int Split = 11, Gap = 5;
    private const int Unit = World.GasScale;

    private static World House()
    {
        var materials = MaterialTable.CreateDefault();
        materials.Add(new("fog", MaterialKind.Gas, 0.8f, 0.8f, 0.8f)); // neither rises nor sinks, never thins
        var defs = Defs();
        defs.Add(new EntityDef("hatch")
        {
            FaceMounted = true, Size = new(1, 2, 1), BlocksMovement = true, GasPassage = 0, HeatConductivity = 0,
            Openable = true, PassableWhenOpen = true,
        });
        defs.Add(new EntityDef("censer") { EmitsGas = "smoke", GasPerStep = 60 });
        var w = new World(materials, defs);
        w.SetSolidBox(new(0, 0, 0), new(21, 4, 11), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(20, 3, 10), 0);
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 10; z++)
            if (z != Gap || y == 3) w.SetFace(new(Split, y, z), Axis.X, brick);
        return w;
    }

    private static Entity Shut(World w, string type = "door") => w.Entities.SpawnOnFace(type, new(Split, 1, Gap), Axis.X)!;

    private static long In(World w, ushort gas, bool east)
    {
        long sum = 0;
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 10; z++)
        for (int x = east ? Split : 1; x <= (east ? 20 : Split - 1); x++)
            sum += w.GetGasFine(new(x, y, z), gas);
        return sum;
    }

    private static double MeanTemperature(World w, bool east)
    {
        double sum = 0;
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 10; z++)
        for (int x = east ? Split : 1; x <= (east ? 20 : Split - 1); x++)
            sum += w.GetTemperature(new(x, y, z));
        return sum / 300;
    }

    /// <summary>Lets 15 000 units of gas into the west room over 150 steps, then runs on; the total is checked every step.</summary>
    private static long Fill(World w, GasSim sim, ushort gas, int stepsAfter)
    {
        long emitted = 0;
        for (int i = 0; i < 150 + stepsAfter; i++)
        {
            if (i < 150) emitted += w.AddGas(new(3, 1, 5), gas, 100);
            sim.Step();
            Assert.Equal(emitted * Unit, w.TotalGasFine(gas));
        }
        return emitted * Unit;
    }

    [Fact]
    public void ASealedHatchKeepsGasInTheRoomUntilItIsOpened()
    {
        var w = House();
        var hatch = Shut(w, "hatch");
        ushort fog = w.Materials.Id("fog");
        var sim = new GasSim(w);

        long total = Fill(w, sim, fog, 200);
        for (int i = 0; i < 20000 && sim.ActiveCount > 0; i++) sim.Step();
        Assert.Equal(0, sim.ActiveCount);
        Assert.Equal(0, In(w, fog, east: true));
        Assert.Equal(total, In(w, fog, east: false));

        // Opening it wakes the gas at rest on the other side of it.
        hatch.Set(StateKeys.Open, true);
        Assert.True(sim.ActiveCount > 0);
        for (int i = 0; i < 20000 && sim.ActiveCount > 0; i++)
        {
            sim.Step();
            Assert.Equal(total, w.TotalGasFine(fog));
        }
        Assert.Equal(0, sim.ActiveCount);
        long east = In(w, fog, east: true);
        Assert.InRange(east, total * 40 / 100, total * 60 / 100);

        // Shut again, what is on each side stays there.
        hatch.Set(StateKeys.Open, false);
        long more = w.AddGas(new(3, 1, 5), fog, 200) * Unit;
        for (int i = 0; i < 20000 && sim.ActiveCount > 0; i++) sim.Step();
        Assert.Equal(east, In(w, fog, east: true));
        Assert.Equal(total + more, w.TotalGasFine(fog));
    }

    [Fact]
    public void AShutDoorLeaksALittleAndAnOpenOnePoursOut()
    {
        var w = House();
        var door = Shut(w);
        ushort fog = w.Materials.Id("fog");
        var sim = new GasSim(w);

        long total = Fill(w, sim, fog, 450);
        long leaked = In(w, fog, east: true);
        Assert.True(leaked > 0, "a door is not airtight");
        Assert.True(leaked < total / 10, $"{leaked * 100 / total}% got past the shut door");

        door.Set(StateKeys.Open, true);
        for (int i = 0; i < 600; i++)
        {
            sim.Step();
            Assert.Equal(total, w.TotalGasFine(fog));
        }
        Assert.True(In(w, fog, east: true) > total * 35 / 100, "the open door should let the room empty into the next");
    }

    [Fact]
    public void AnOpenDoorAndNoDoorAreTheSameToGasAndHeat()
    {
        World Run(bool withDoor, bool window)
        {
            var w = House();
            if (withDoor) Shut(w).Set(StateKeys.Open, true);
            // A window on a wall nothing goes through anyway changes nothing either.
            if (window) w.Entities.SpawnOnFace("window", new(Split, 2, 8), Axis.X);
            ushort fog = w.Materials.Id("fog");
            var air = new Atmosphere(w);
            air.Thermal.SetSource(new(3, 1, 5), 70);
            for (int i = 0; i < 400; i++)
            {
                if (i < 100) w.AddGas(new(3, 1, 5), fog, 100);
                air.Step();
            }
            return w;
        }
        string Air(World w) => string.Join(";", w.GasCells().Select(g => $"{g.Cell}{g.Amt}")) + "|" +
                               string.Join(";", w.TemperatureCells().Select(t => $"{t.Cell}{t.Celsius:R}"));

        string plain = Air(Run(withDoor: false, window: false));
        Assert.Equal(plain, Air(Run(withDoor: true, window: false)));
        Assert.Equal(plain, Air(Run(withDoor: false, window: true)));
    }

    [Fact]
    public void AHeatedRoomStaysWarmerWithTheDoorShut()
    {
        (double West, double East) Run(bool open)
        {
            var w = House();
            Shut(w).Set(StateKeys.Open, open);
            var sim = new ThermalSim(w);
            sim.SetSource(new(3, 1, 5), 80);
            for (int i = 0; i < 1500; i++) sim.Step();
            return (MeanTemperature(w, east: false), MeanTemperature(w, east: true));
        }

        var shut = Run(open: false);
        var open = Run(open: true);
        Assert.True(shut.West > open.West + 0.5, $"west {shut.West:0.0} °C shut, {open.West:0.0} °C open");
        Assert.True(shut.East < open.East - 0.2, $"east {shut.East:0.0} °C shut, {open.East:0.0} °C open");
    }

    [Fact]
    public void MovingADoorWakesTheAirOnBothSidesOfIt()
    {
        var w = House();
        var door = Shut(w);
        door.Set(StateKeys.Open, true);
        var sim = new ThermalSim(w);
        w.SetTemperature(new(Split - 1, 1, Gap), w.AmbientTemperature + 30);
        for (int i = 0; i < 5000 && sim.ActiveCount > 0; i++) sim.Step();
        var woken = new HashSet<Int3>();
        w.Entities.BlockingChanged += c => woken.Add(c);
        door.Set(StateKeys.Open, false);
        Assert.Contains(new Int3(Split, 1, Gap), woken);
        Assert.Contains(new Int3(Split - 1, 2, Gap), woken);

        // Heat at rest behind a door is looked at again when the door opens.
        var w2 = House();
        var door2 = Shut(w2, "hatch");
        var sim2 = new ThermalSim(w2);
        for (int i = 0; i < 50; i++) sim2.Step();
        Assert.Equal(0, sim2.ActiveCount);
        w2.SetTemperatureUnits(new(Split - 1, 1, Gap), w2.AmbientTemperature * World.TemperatureScale + 400);
        Assert.True(sim2.ActiveCount > 0);
    }

    // ---- with the whole simulation, and through a save ----

    private static Simulation Game(bool populate)
    {
        if (!populate)
        {
            var empty = House();
            empty.Clear();
            return new Simulation(empty);
        }
        var w = House();
        Shut(w);                                             // 1
        w.Entities.Spawn("stove", new(2, 1, 2));             // 2, off
        w.Entities.Spawn("censer", new(4, 1, 8));            // 3, smoking from the start
        var sim = new Simulation(w);
        sim.Spawn("warden", new(8, 1, 5));
        sim.Spawn("cook", new(3, 1, 3));
        return sim;
    }

    private static void Play(Simulation sim, int from, int to)
    {
        var store = sim.World.Entities;
        var warden = sim.Agents[0];
        var cook = sim.Agents[1];
        for (int tick = from; tick < to; tick++)
        {
            switch (tick)
            {
                case 30: sim.OrderInteract(cook, store.Get(2)!, VerbNames.Toggle); break;   // light the stove
                case 400: sim.OrderInteract(warden, store.Get(1)!, VerbNames.Open); break;
                case 900: sim.OrderMove(warden, new(15, 1, 5)); break;
                case 1300: sim.OrderInteract(warden, store.Get(1)!, VerbNames.Close); break;
                case 1700: store.Remove(store.Get(3)!); break;                               // the censer burns out
            }
            sim.Step();
        }
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(25)]
    [InlineData(399)]
    [InlineData(455)]
    [InlineData(1000)]
    [InlineData(1320)]
    [InlineData(1699)]
    [InlineData(1900)]
    public void SmokeAndHeatAroundADoorContinueExactlyFromASave(int before)
    {
        const int end = 2200;
        var straight = Game(populate: true);
        Play(straight, 0, end);

        var first = Game(populate: true);
        Play(first, 0, before);
        byte[] save = Saved(first.World);
        var resumed = Game(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Assert.Equal(save, Saved(resumed.World));
        Play(resumed, before, end);

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void TheSceneBehindThatReplayHasSmokeHeldAndThenLetOut()
    {
        var sim = Game(populate: true);
        var w = sim.World;
        ushort smoke = w.Materials.Id("smoke");
        Play(sim, 0, 400);
        long west = In(w, smoke, east: false), east = In(w, smoke, east: true);
        Assert.True(west > 100 * Unit, $"the censer should have filled the room, not {west / Unit}");
        Assert.True(east < west / 10, $"{east} of {west} got past the shut door");
        Assert.True(w.Entities.Get(2)!.IsOn);
        Assert.True(w.GetTemperature(new(2, 1, 2)) > w.AmbientTemperature + 20);

        Play(sim, 400, 1300);
        Assert.True(w.Entities.Get(1)!.IsOpen);
        // Smoke rises and most of it pools under the ceiling, above the lintel; what hangs lower pours through.
        long after = In(w, smoke, east: true);
        Assert.True(after > 300 * Unit && after > 100 * east, $"the open door should let smoke through: {after} against {east} before");
        Play(sim, 1300, 2200);
        Assert.False(w.Entities.Get(1)!.IsOpen);
        Assert.Equal(0, sim.Air.Gas.EmitterCount);
    }
}
