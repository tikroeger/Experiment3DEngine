using Sim;

namespace Sim.Tests;

/// <summary>What agents are told of what they are exposed to, and what becomes of it across saves.</summary>
public class HazardTests
{
    private static readonly HazardLimits Person = new() { HotC = 50, ColdC = -20, Gases = new[] { new GasLimit("smoke", 60, Breathed: true), new GasLimit("steam", 40) } };

    /// <summary>An open stone field at 10 °C with everybody a person.</summary>
    private static Simulation Field(List<HazardEvent>? told = null)
    {
        var sim = FireScenes.Field();
        sim.Hazards.Define("person", Person);
        sim.Hazards.Everyone = "person";
        if (told != null) sim.Hazards.Exposed += told.Add;
        return sim;
    }

    private static Simulation Reload(byte[] file, List<HazardEvent>? told = null)
    {
        var sim = Field(told);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    [Fact]
    public void WhoStandsByAFireIsToldWhenItBeginsEverySecondAndWhenItIsOver()
    {
        var told = new List<HazardEvent>();
        var sim = Field(told);
        var w = sim.World;
        w.SetSolid(new(5, 1, 5), w.Materials.Id("wood"));
        var near = sim.Spawn("near", new(6, 1, 5));
        var far = sim.Spawn("far", new(12, 1, 12));
        FireScenes.Steps(sim, 3);
        Assert.Empty(told);
        Assert.True(sim.Fire.Ignite(FireTarget.Block(new(5, 1, 5))));
        FireScenes.Steps(sim, 25);
        var fire = told.Where(e => e.Kind == HazardKind.Fire).ToList();
        Assert.Equal(new[] { HazardPhase.Began, HazardPhase.GoesOn, HazardPhase.GoesOn }, fire.Select(e => e.Phase));
        Assert.All(fire, e => Assert.Equal((near, 1, new Int3(5, 1, 5)), (e.Agent, e.Strength, e.Source)));
        Assert.Contains(told, e => e.Kind == HazardKind.Heat && e.Strength >= 50);
        Assert.DoesNotContain(told, e => e.Agent == far);
        Assert.Equal(new[] { HazardKind.Fire, HazardKind.Heat }, sim.Hazards.Of(near).Select(e => e.Kind));
        Assert.Equal(1, sim.Hazards.StrengthAt(new(4, 1, 5), HazardKind.Fire));

        told.Clear();
        sim.OrderMove(near, new(13, 1, 5));
        FireScenes.Steps(sim, 60);
        Assert.Equal(2, told.Count(e => e.Phase == HazardPhase.Ended));
        Assert.Empty(sim.Hazards.Of(near));
    }

    [Fact]
    public void GasIsNoticedWhereItIsBreathedAndColdWhereItIsCold()
    {
        var told = new List<HazardEvent>();
        var sim = Field(told);
        var w = sim.World;
        ushort smoke = w.Materials.Id("smoke"), steam = w.Materials.Id("steam");
        var agent = sim.Spawn("a", new(5, 1, 5));
        w.SetGas(new(5, 1, 5), smoke, 200); // at the feet
        sim.Hazards.Step();
        Assert.Empty(told);
        w.SetGas(new(5, 2, 5), smoke, 61);
        w.SetGas(new(5, 1, 5), steam, 40);
        sim.Hazards.Step();
        Assert.Equal(new[] { (steam, 40, new Int3(5, 1, 5)), (smoke, 61, new Int3(5, 2, 5)) }, told.Select(e => (e.Gas, e.Strength, e.Source)));
        Assert.Equal(61, sim.Hazards.Of(agent, HazardKind.Gas, smoke)!.Value.Strength);

        told.Clear();
        w.AmbientTemperature = -21;
        sim.Hazards.Step();
        Assert.Equal((HazardKind.Cold, HazardPhase.Began, -21), (told[0].Kind, told[0].Phase, told[0].Strength));
    }

    [Fact]
    public void AWallShieldsFromAnExplosionAndDistanceWeakensIt()
    {
        var told = new List<HazardEvent>();
        var sim = Field(told);
        var w = sim.World;
        for (int z = 0; z < 16; z++)
        for (int y = 1; y <= 6; y++)
            w.SetFace(new(8, y, z), Axis.X, w.Materials.Id("stone"));
        var close = sim.Spawn("close", new(5, 1, 5));
        var further = sim.Spawn("further", new(2, 1, 5));
        var behind = sim.Spawn("behind", new(9, 1, 5));
        var reached = new List<(Int3 Cell, int Strength)>();
        sim.Structure.Explode(new(6, 1, 5), 6, 600, reached);
        Assert.Empty(told); // not in the middle of whatever set it off
        sim.Step();
        Assert.Equal(new[] { close, further }, told.Select(e => e.Agent));
        Assert.All(told, e => Assert.Equal((HazardKind.Blast, HazardPhase.Struck, new Int3(6, 1, 5)), (e.Kind, e.Phase, e.Source)));
        foreach (var e in told)
            Assert.Equal(reached.Where(r => r.Cell == e.Agent.Cell || r.Cell == e.Agent.Cell + Int3.Up).Max(r => r.Strength), e.Strength);
        Assert.True(told[0].Strength > told[1].Strength);

        // Who stands in the opening the first one made is not shielded any more.
        w.SetFace(new(8, 1, 5), Axis.X, 0);
        told.Clear();
        sim.Structure.Explode(new(6, 1, 5), 6, 600);
        sim.Step();
        Assert.Contains(told, e => e.Agent == behind);
    }

    [Fact]
    public void ThingsThatFeelABlastAreToldOfAndMayBeRemoved()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        w.EntityDefs.Add(new EntityDef("vase") { FeelsBlast = 50 });
        var vase = w.Entities.Spawn("vase", new(5, 1, 5))!;
        var far = w.Entities.Spawn("vase", new(11, 1, 5))!;
        var coin = w.Entities.Spawn("coin", new(5, 1, 6))!;
        var told = new List<EntityBlast>();
        sim.Hazards.EntityBlasted += e => { told.Add(e); w.Entities.Remove(e.Entity); };
        sim.Structure.Explode(new(4, 1, 5), 8, 100);
        sim.Step();
        Assert.Equal(new[] { new EntityBlast(vase, 87, new(4, 1, 5)) }, told);
        Assert.False(vase.Alive);
        Assert.True(far.Alive && coin.Alive);
    }

    [Fact]
    public void WhatComesDownHitsWhoStandsUnderItUnlessSomethingIsInBetween()
    {
        var told = new List<HazardEvent>();
        var sim = Field(told);
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(3, 5, 5), new(9, 5, 5), brick);
        w.SetFace(new(5, 4, 5), Axis.Y, brick); // a ceiling under the beam
        w.SetSolid(new(7, 3, 5), brick);        // a shelter
        w.Entities.Spawn("machine", new(8, 3, 5));
        var agents = Enumerable.Range(3, 6).Select(x => sim.Spawn("a" + x, new(x, 1, 5))).ToArray();
        sim.Structure.Enabled = true;
        sim.Structure.RecheckBox(new(3, 4, 5), new(9, 5, 5));
        FireScenes.Steps(sim, 12);
        // The beam and the ceiling hang in the air and come down; the block of the shelter was not asked about.
        Assert.Equal(new[] { (3, 255), (4, 255), (5, 318), (6, 255) }, told.Where(e => e.Kind == HazardKind.Debris).Select(e => (e.Agent.Cell.X, e.Strength)).Order());

        // Knocking down the wall beside oneself is nobody's debris.
        told.Clear();
        w.SetFace(new(3, 2, 5), Axis.X, brick);
        sim.Structure.Break(Piece.Face(new(3, 2, 5), Axis.X));
        sim.Step();
        Assert.Empty(told);
    }

    [Fact]
    public void OnlyWhoTakesPartIsToldOfAndBeingTakenOutEndsIt()
    {
        var told = new List<HazardEvent>();
        var sim = Field(told);
        sim.World.SetTemperature(new(5, 1, 5), 900);
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(5, 1, 5));
        var c = sim.Spawn("c", new(5, 1, 5));
        sim.Hazards.Define("salamander", HazardLimits.None);
        sim.Hazards.SetKind(c, "salamander");
        sim.TakeOut(b);
        sim.Hazards.Step();
        Assert.Equal(new[] { a }, told.Select(e => e.Agent));
        told.Clear();
        sim.TakeOut(a);
        sim.Structure.Explode(new(5, 1, 5), 3, 100);
        sim.Step();
        Assert.Empty(told);
        sim.Hazards.Step();
        Assert.Equal(new[] { (a, HazardPhase.Ended) }, told.Select(e => (e.Agent, e.Phase)));
        sim.Despawn(c);
        sim.Despawn(a);
        sim.Despawn(b);
        sim.Hazards.Step();
        Assert.Equal(FireScenes.Save(Reload(FireScenes.Save(sim.World)).World), FireScenes.Save(sim.World));
    }

    [Fact]
    public void NothingHappensWhileAPlayerThinksButABlowIsToldAtOnce()
    {
        var told = new List<HazardEvent>();
        var sim = Field(told);
        sim.World.SetTemperature(new(5, 1, 5), 900);
        sim.Spawn("a", new(5, 1, 5));
        sim.EnterTurnMode();
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Empty(told);
        sim.Structure.Explode(new(6, 1, 5), 4, 100);
        sim.Step();
        Assert.Equal(HazardKind.Blast, Assert.Single(told).Kind);
        sim.EndTurn(); // the world settles for a second
        for (int i = 0; i < 3; i++) sim.Step();
        Assert.Equal(HazardPhase.Began, told[1].Phase);
    }

    /// <summary>A room on fire with people in it, a charge and a beam that falls.</summary>
    private static Simulation Trouble()
    {
        var sim = Field();
        var w = sim.World;
        ushort wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(3, 1, 3), new(3, 3, 6), wood);
        w.SetSolidBox(new(2, 5, 8), new(8, 5, 8), brick);
        for (int i = 0; i < 6; i++) sim.Spawn("a" + i, new(4 + i, 1, 4 + i % 5));
        sim.Fire.Ignite(FireTarget.Block(new(3, 1, 4)));
        sim.Structure.Enabled = true;
        sim.Structure.RecheckBox(new(2, 5, 8), new(8, 5, 8));
        return sim;
    }

    [Fact]
    public void ASaveMadeInAnyOfItsEventsGoesOnExactly()
    {
        // What a handler does here changes the world, so that being told late or twice would show.
        void Act(Simulation s, HazardEvent e) => s.World.AddGas(e.Agent.Cell + new Int3(0, 4, 0), s.World.Materials.Id("steam"), 1 + (int)(s.Time % 5) + (int)e.Kind);

        var files = new List<(byte[] File, long Tick)>();
        var sim = Trouble();
        sim.Hazards.Exposed += e => Act(sim, e);
        sim.Hazards.Exposed += e => { if (files.Count < 40) files.Add((FireScenes.Save(sim.World), sim.Tick)); };
        for (int i = 0; i < 240; i++)
        {
            if (i == 63) sim.Structure.Explode(new(8, 1, 5), 5, 90);
            sim.Step();
        }
        Assert.True(files.Count > 15);
        var expected = FireScenes.Save(sim.World);
        foreach (var (file, tick) in files.Where(f => f.Tick > 64)) // (the charge is ours and not in the file)
        {
            var again = Field();
            again.Hazards.Exposed += e => Act(again, e);
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            Assert.Equal(file, FireScenes.Save(again.World));
            while (again.Tick < 240) again.Step();
            Assert.Equal(expected, FireScenes.Save(again.World));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhereverInTheTickABlowIsToldNothingOfTheTickIsLost(bool turns)
    {
        for (int at = 0; at < 6; at++)
        {
            Simulation New()
            {
                var s = FireScenes.Field();
                s.World.EntityDefs.Add(new EntityDef("vase") { FeelsBlast = 1 });
                s.Hazards.Define("person", Person);
                s.Hazards.Everyone = "person";
                return s;
            }
            // One plays on, one starts from a save made in the event, and one has a handler that throws.
            (Simulation Sim, byte[]? File) Play(bool throws)
            {
                var s = New();
                var w = s.World;
                var agent = s.Spawn("a", new(3, 1, 3));
                s.Spawn("b", new(4, 1, 4));
                w.Entities.Spawn("vase", new Int3(5, 1, 5));
                w.SetFill(new(8, 5, 8), w.Materials.Id("sand"), 200);
                w.SetGas(new(5, 1, 3), w.Materials.Id("smoke"), 200);
                if (turns) s.EnterTurnMode();
                s.OrderMove(agent, new(3, 1, 9));
                byte[]? file = null;
                for (int i = 0; i < 7 + at; i++) s.Step();
                s.Hazards.EntityBlasted += _ => file ??= FireScenes.Save(w);
                s.Hazards.Exposed += e =>
                {
                    if (e.Kind != HazardKind.Blast) return;
                    if (e.Agent != agent || at % 2 == 0) file ??= FireScenes.Save(w);
                    if (throws) throw new InvalidOperationException("faulty");
                };
                s.Structure.Explode(new(5, 1, 3), 4, 20);
                if (throws) Assert.ThrowsAny<Exception>(s.Step);
                else s.Step();
                return (s, file);
            }

            var (sim, file) = Play(throws: false);
            var (faulty, _) = Play(throws: true);
            Assert.Equal(turns ? 8 + at : 0, sim.ActionTicks);
            Assert.Equal(FireScenes.Save(sim.World), FireScenes.Save(faulty.World));
            var again = New();
            WorldSerializer.LoadInto(again.World, new MemoryStream(file!));
            Assert.Equal(sim.Tick, again.Tick);
            for (int i = 0; i < 20; i++)
            {
                sim.Step();
                again.Step();
            }
            Assert.Equal(FireScenes.Save(sim.World), FireScenes.Save(again.World));
        }
    }

    [Fact]
    public void AFileBringsItBackAndABadOneChangesNothing()
    {
        var sim = Trouble();
        byte[]? file = null;
        sim.Hazards.Exposed += e => { if (e.Phase == HazardPhase.GoesOn) file ??= FireScenes.Save(sim.World); };
        sim.Hazards.SetKind(sim.Agents[3], "ghost");
        FireScenes.Steps(sim, 20);
        Assert.NotNull(file);

        var bare = FireScenes.Field(); // has never heard of hazards
        WorldSerializer.LoadInto(bare.World, new MemoryStream(file!));
        Assert.Contains("hazards", bare.SystemsIn(StepPhase.AfterWorld));
        Assert.Equal(file, FireScenes.Save(bare.World));
        Assert.Equal("ghost", bare.Hazards.KindOf(bare.AgentById(3)!));
        Assert.Contains(bare.Agents, a => bare.Hazards.Of(a).Count > 0);

        var block = sim.World.CollectState().Single(b => b.Key == HazardSim.StateKey).Bytes;
        for (int cut = 0; cut < block.Length; cut++)
            Assert.ThrowsAny<Exception>(() => HazardSim.Check(sim.World, new BinaryReader(new MemoryStream(block, 0, cut)), HazardSim.StateVersion));
    }

    [Fact]
    public void HandlersMayFailLoadAndSetOffMore()
    {
        var sim = Trouble();
        var file = FireScenes.Save(sim.World);
        int heard = 0, blasts = 0;
        sim.Hazards.Exposed += _ => throw new InvalidOperationException("faulty");
        sim.Hazards.Exposed += e =>
        {
            heard++;
            if (e.Kind != HazardKind.Blast) return;
            blasts++;
            sim.Structure.Explode(e.Source, 4, 50); // an answer to every one: a step each, and no end within one
        };
        sim.Structure.Explode(new(8, 1, 5), 3, 50);
        Assert.ThrowsAny<Exception>(sim.Step);
        int first = blasts;
        Assert.InRange(first, 1, 6);
        Assert.ThrowsAny<Exception>(sim.Step);
        Assert.InRange(blasts, first + 1, 7 * first);

        sim.Hazards.Exposed += _ => WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        heard = 0;
        Assert.ThrowsAny<Exception>(sim.Step);
        Assert.Equal(1, heard);
        Assert.Equal(file, FireScenes.Save(sim.World));
    }

    [Fact]
    public void NobodyExposedCostsNoMemoryAndLeavesNoTrace()
    {
        var plain = FireScenes.Field();
        var sim = Field();
        foreach (var s in new[] { plain, sim })
            for (int i = 0; i < 30; i++) s.Spawn("a" + i, new(i % 15, 1, i / 15 * 3));
        FireScenes.Steps(sim, 5);
        FireScenes.Steps(plain, 5);
        Assert.Equal(0, Allocations.Of(() => FireScenes.Steps(sim, 20)));
        FireScenes.Steps(plain, (int)((sim.Tick - plain.Tick) / Simulation.MaterialInterval));
        Assert.Equal(FireScenes.Save(plain.World), FireScenes.Save(sim.World));
    }
}
