using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Dangers and fire where people ride: on an open platform, in a cabin, with a torch in the hand.</summary>
public class DangerOnMoversTests
{
    private const int Top = 9;

    private static Simulation Empty()
    {
        var table = MaterialTables.CreateFlammable();
        MaterialTables.AddFuelGases(table);
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("torch") { Carriable = true, Burn = Flammability.Torch, BurnsInHand = true });
        var w = new World(table, defs) { AmbientTemperature = 10 };
        var sim = new Simulation(w);
        sim.Hazards.Define("person", new HazardLimits());
        sim.Hazards.Everyone = "person";
        return sim;
    }

    /// <summary>A lift from y = 1 to y = 9 on a stone floor: an open platform or a cabin that is shut all round.</summary>
    private static (Simulation Sim, Mover Lift) Shaft(bool cabin, bool halfBlocks = false)
    {
        var sim = Empty();
        ushort stone = sim.World.Materials.Id("stone"), wood = sim.World.Materials.Id("wood");
        sim.World.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        var body = cabin ? MoverBody.Cabin(new(2, 2, 2), wood, wood) : halfBlocks
            ? new MoverBody(from z in Enumerable.Range(0, 2) from x in Enumerable.Range(0, 2) select new MoverCell(new(x, 0, z), wood, CellShape.Slab))
            : MoverBody.Platform(2, 2, wood);
        var lift = sim.Movers.Add(new MoverSpec("lift", body, new MoverPoint[] { new(new(6, 1, 5), "down"), new(new(6, Top, 5), "up") }))!;
        return (sim, lift);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARoofThatRidesAlongSheltersAndAnOpenDeckDoesNot(bool cabin)
    {
        var (sim, lift) = Shaft(cabin);
        var told = new List<HazardEvent>();
        sim.Hazards.Exposed += told.Add;
        var rider = sim.Spawn("rider", new(6, 1, 5));
        var beam = new Int3(6, Top + 5, 5);
        for (int i = 0; i < 12; i++) // at any height between two cells
        {
            told.Clear();
            sim.World.SetSolid(beam, sim.World.Materials.Id("brick"));
            if (lift.InGrid) Assert.True(sim.Movers.GoTo(lift, i < 6 ? "up" : "down"));
            Until(sim, () => !lift.InGrid); // it waits a little before it leaves
            Run(sim, 7 + i);
            Assert.False(lift.InGrid);
            Assert.True(sim.Structure.Break(Piece.Block(beam)));
            sim.Step();
            Assert.Equal(cabin ? 0 : 1, told.Count(e => e.Agent == rider && e.Kind == HazardKind.Debris));

            // A blast right beside the lift.
            told.Clear();
            sim.Structure.Explode(rider.Cell + new Int3(-1, 0, 0), 4, 40);
            sim.Step();
            Assert.Equal(cabin ? 0 : 1, told.Count(e => e.Agent == rider && e.Kind == HazardKind.Blast));
            for (int y = 0; y < 5; y++) sim.World.SetFill(beam - new Int3(0, y, 0), 0, 0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhoStandsUnderALiftIsShelteredByIt(bool halfBlocks)
    {
        var (sim, lift) = Shaft(cabin: false, halfBlocks);
        var told = new List<HazardEvent>();
        sim.Hazards.Exposed += told.Add;
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.Y > 5);
        sim.Spawn("below", new(6, 1, 5));
        sim.World.SetSolid(new(6, Top + 5, 5), sim.World.Materials.Id("brick"));
        Assert.True(sim.Structure.Break(Piece.Block(new(6, Top + 5, 5))));
        sim.Step();
        Assert.Empty(told);
    }

    /// <summary>A half block closes the bottom of its cell: to what comes from below and from above, on the way as at a stop.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeckOfHalfBlocksPartsWhatIsAboveItFromWhatIsBelow(bool riding)
    {
        var (sim, lift) = Shaft(cabin: false, halfBlocks: true);
        var told = new List<HazardEvent>();
        sim.Hazards.Exposed += told.Add;
        var rider = sim.Spawn("rider", new(6, 1, 5));
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => riding ? lift.Y > 5 : lift.InGrid && lift.CurrentStop == "up");
        Assert.Equal(!riding, lift.InGrid);
        var below = sim.Spawn("below", new(6, 1, 5));

        // The one above is hit by what falls, the one below is not.
        sim.World.SetSolid(new(6, Top + 5, 5), sim.World.Materials.Id("brick"));
        Assert.True(sim.Structure.Break(Piece.Block(new(6, Top + 5, 5))));
        sim.Step();
        Assert.Equal(new[] { rider }, told.Select(e => e.Agent));

        // An explosion right under the deck reaches the one below only.
        told.Clear();
        sim.Structure.Explode(rider.Cell + new Int3(0, -1, 0), 9, 90);
        sim.Step();
        Assert.Contains(told, e => e.Agent == below && e.Kind == HazardKind.Blast);
        Assert.DoesNotContain(told, e => e.Agent == rider && e.Kind == HazardKind.Blast);
    }

    /// <summary>The door of a cabin burns on from the side it was lit from while it rides, and a save changes nothing.</summary>
    [Fact]
    public void ADoorThatBurnsOnOneSideDoesSoOnTheWayToo()
    {
        Simulation Made()
        {
            var made = Empty();
            made.World.EntityDefs.Add(made.World.EntityDefs["door"] with { Name = "cabin door", Burn = Flammability.Wood with { BurnsThrough = 80, BurnRate = 1, OutC = -300 }, FuelUnits = 120 });
            return made;
        }
        var sim = Made();
        var w = sim.World;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        var open = new[] { new FaceRef(new(0, 0, 0), Axis.X), new FaceRef(new(0, 1, 0), Axis.X) };
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Cabin(new(2, 2, 2), stone, stone, open), new MoverPoint[] { new(new(6, 1, 5), "down"), new(new(6, Top, 5), "up") }))!;
        var door = w.Entities.SpawnOnFace("cabin door", new(6, 1, 5), Axis.X)!;
        Assert.True(sim.Movers.Attach(lift, door));
        var t = FireTarget.Of(door);
        Assert.True(sim.Fire.Ignite(t, new Int3(6, 1, 5)));
        Assert.True(sim.Movers.GoTo(lift, "up"));
        byte[]? file = null;
        int way = 0;
        while (true)
        {
            sim.Step();
            if (!lift.InGrid && ++way == 100) file = Save(sim);
            Assert.Equal(FaceSide.Positive, sim.Fire.FireAt(t)!.Value.Side);
            Assert.Equal(0, sim.Fire.ExposureAt(door.Cell + new Int3(-1, 0, 0)).Flames);
            Assert.True(sim.Fire.ExposureAt(door.Cell).Flames > 0);
            if (lift.InGrid && way > 0) break;
            Assert.True(sim.Tick < 2000);
        }
        Assert.Equal(Top, door.Cell.Y);
        var again = Made();
        WorldSerializer.LoadInto(again.World, new MemoryStream(file!));
        while (again.Tick < sim.Tick) again.Step();
        Assert.Equal(Save(sim), Save(again));
    }

    [Fact]
    public void ATorchRidesAlongInTheHandAndOnTheDeckAndLightsGasUpThere()
    {
        var (sim, lift) = Shaft(cabin: false);
        var w = sim.World;
        sim.Lights.Ambient = 0;
        var rider = sim.Spawn("rider", new(6, 1, 5));
        var held = w.Entities.Create("torch");
        Assert.True(w.Entities.GiveTo(rider, held));
        var laid = w.Entities.Spawn("torch", new Int3(7, 1, 6))!;
        Assert.True(sim.Fire.Ignite(held) && sim.Fire.Ignite(laid));
        int bangs = 0;
        sim.GasFire.Ignited += _ => bangs++;
        sim.GasFire.Exploded += _ => bangs++;
        Assert.True(sim.Movers.GoTo(lift, "up"));
        var files = new List<byte[]>();
        while (!lift.InGrid || lift.CurrentStop != "up")
        {
            sim.Step();
            if (sim.Tick % 37 == 0) files.Add(Save(sim));
            Assert.True(sim.Fire.IsBurning(held) && sim.Fire.IsBurning(laid) && sim.Shines(held) && sim.Shines(laid));
            Assert.Equal(rider.Cell, sim.Fire.FireAt(FireTarget.Of(held))!.Value.Cell);
            Assert.True(sim.Tick < 3000);
        }
        Assert.Equal(new Int3(6, Top, 5), rider.Cell);
        Assert.True(sim.Lights.LightAt(new(5, Top, 5)) > 100);
        Assert.Equal(0, sim.Lights.LightAt(new(6, 1, 5)));

        Assert.True(files.Count > 3);
        var end = Save(sim);
        foreach (var file in files)
        {
            var again = Empty();
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            Assert.Equal(file, Save(again));
            while (again.Tick < sim.Tick) again.Step();
            Assert.Equal(end, Save(again));
        }

        Assert.Equal(0, bangs);
        sim.Air.Gas.SetEmitter(new(5, Top, 5), w.Materials.Id("vapour"), 200);
        FireScenes.Steps(sim, 8);
        Assert.True(bangs > 0);
    }

    [Fact]
    public void FlamesAndExplodingGasDoNotGetIntoAShutCabinOnItsWay()
    {
        foreach (bool cabin in new[] { false, true })
        {
            var (sim, lift) = Shaft(cabin);
            var w = sim.World;
            sim.Spawn("rider", new(6, 1, 5));
            var told = new List<HazardEvent>();
            sim.Hazards.Exposed += told.Add;
            sim.Movers.GoTo(lift, "up");
            Until(sim, () => lift.Y > 4);
            int y = lift.CellBelow();
            for (int z = 3; z <= 8; z++)
            for (int x = 1; x <= 5; x++)
            for (int up = 0; up < 3; up++) w.SetGas(new(x, y + up, z), w.Materials.Id("fuelgas"), 220);
            int bangs = 0;
            sim.GasFire.Exploded += _ => bangs++;
            Assert.True(sim.GasFire.Ignite(new(3, y + 1, 5)));
            FireScenes.Steps(sim, 2);
            Assert.True(bangs > 0);
            Assert.False(lift.InGrid);
            Assert.Equal(!cabin, told.Any(e => e.Kind == HazardKind.Blast));
        }
    }

    [Fact]
    public void ABlowSetOffByNewsOfAMoverIsToldWithinTheTickAndSavesExactly()
    {
        Simulation Made(out Mover block)
        {
            var sim = Empty();
            var w = sim.World;
            ushort stone = w.Materials.Id("stone");
            w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
            w.SetSolidBox(new(8, 1, 4), new(8, 3, 6), stone);
            block = sim.Movers.Add(new MoverSpec("press", MoverBody.Block(new(1, 2, 1), stone),
                new MoverPoint[] { new(new(2, 1, 5), "back"), new(new(7, 1, 5), "shut") }) { OnAgent = MoverRule.Crush })!;
            return sim;
        }
        // A game's answer to being crushed, from data or code: here with an explosion, the worst case.
        void Answer(Simulation s) => s.Movers.Crushed += (_, hit) => s.Structure.Explode(hit.Cell, 3, 30);

        var sim = Made(out var press);
        Answer(sim);
        var victim = sim.Spawn("victim", new(6, 1, 5));
        byte[]? file = null;
        long crushed = 0, at = 0;
        sim.Movers.Crushed += (_, _) => { if (crushed == 0) crushed = sim.Tick; };
        sim.Hazards.Exposed += e =>
        {
            Assert.Equal((victim, HazardKind.Blast), (e.Agent, e.Kind));
            at = sim.Tick;
            file ??= Save(sim);
        };
        sim.Movers.GoTo(press, "shut");
        Until(sim, () => file != null);
        Assert.Equal((crushed, crushed), (at, sim.Tick));

        var again = Empty();
        Answer(again);
        WorldSerializer.LoadInto(again.World, new MemoryStream(file!));
        Run(sim, 130);
        Run(again, 130);
        Assert.Equal(Save(sim), Save(again));
    }
}

file static class MoverPlaces
{
    public static int CellBelow(this Mover m) => (int)Math.Floor(m.Y);
}
