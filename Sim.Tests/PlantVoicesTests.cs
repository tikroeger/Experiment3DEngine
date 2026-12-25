namespace Sim.Tests;

/// <summary>What the machines of a real plant are heard to do: the finished yard of the sandbox, without a loudspeaker.</summary>
public class PlantVoicesTests
{
    private sealed class Players : ISoundPlayers
    {
        public readonly Dictionary<int, string> Loops = new();
        public readonly List<string> Beats = new();
        public void StartLoop(int player, SoundDef sound, SoundBus bus, float gain, float pan, float rate) => Loops[player] = sound.Name;
        public void ChangeLoop(int player, float gain, float pan, float rate) { }
        public void StopLoop(int player) => Loops.Remove(player);
        public void PlayBeat(int player, SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate) => Beats.Add(sound.Name);
        public void StopBeats() { }
    }

    private sealed class Yard
    {
        public readonly PlantSite Site = PlantSite.Finished();
        public readonly Players Out = new();
        public readonly SoundHall Hall;
        public readonly PlantVoices Voices;
        public Simulation Sim => Site.Sim;
        public MachineFaults Faults => Sim.Machines.Faults;

        public Yard()
        {
            Hall = new SoundHall(Out);
            var bank = SoundBank.Read(File("bank.json"), File("voices.json"));
            Voices = new PlantVoices(Sim, (voice, machine, at) => Hall.Add(bank.Voices[voice], machine, (at.X, at.Y, at.Z)), Hall.Remove);
            Hall.Ear = new Ear((18, 1, 18), (1, 0), 20, 32);
        }

        private static string File(string name)
        {
            using var stream = typeof(PlantVoicesTests).Assembly.GetManifestResourceStream(name)!;
            return new StreamReader(stream).ReadToEnd();
        }

        public void Run(double seconds)
        {
            for (int i = 0; i < seconds * 60; i++)
            {
                Sim.Step();
                Voices.Step(1 / 60.0);
                Hall.Step(1 / 60.0);
            }
        }

        public Entity The(string type) => Sim.Machines.All.Select(m => m.Entity!).First(e => e.Def.Name == type);
        public IMachineSound Says(Entity e) => Voices.Of(e.Id)!.Voice.Machine;
    }

    [Fact]
    public void ARunningPlantIsHeardAndNothingInItIsAmiss()
    {
        var yard = new Yard();
        yard.Run(1);
        yard.Out.Beats.Clear();
        var engine = yard.Says(yard.The("engine"));
        double from = engine.Phase;
        yard.Run(20);
        double turns = engine.Phase - from;
        Assert.InRange(turns, 15, 35); // 300 a minute, slowed down as the wheel is
        Assert.InRange(yard.Out.Beats.Count(b => b == "engine_puff"), 2 * turns - 2, 2 * turns + 2);
        Assert.Contains("fire_steady", yard.Out.Loops.Values);
        Assert.InRange(yard.Says(yard.The("firebox")).Get("burning"), 100, 1000);
        Assert.True(yard.Says(yard.The("boiler")).Get("boiling") > 0);
        var amiss = SoundsThatWarn();
        Assert.DoesNotContain(yard.Out.Loops.Values, amiss.Contains);
        Assert.DoesNotContain(yard.Out.Beats, amiss.Contains);
    }

    private static HashSet<string> SoundsThatWarn() =>
        new() { "pump_rattle", "pump_suck", "pump_groan", "bearing_chirp", "bearing_squeal", "engine_knock", "engine_slug", "belt_slap", "belt_rub", "hiss_thin", "hiss_broad", "fire_howl", "boiler_crackle", "boiler_creak", "valve_pop", "valve_blow" };

    [Fact]
    public void AFaultIsHeardWhereItIsAndIsStillOnceItIsMended()
    {
        var yard = new Yard();
        yard.Faults.Add(PlantFaults.DryBearing with { On = new[] { "engine" } });
        yard.Faults.Add(PlantFaults.LeakingJoint with { On = new[] { "engine" } });
        var engine = yard.The("engine");
        Assert.True(yard.Faults.Set(engine, "dry_bearing", 600));
        Assert.True(yard.Faults.Set(engine, "leaking_joint", 700));
        yard.Run(3);
        Assert.Contains("bearing_squeal", yard.Out.Loops.Values);
        Assert.Contains("bearing_chirp", yard.Out.Beats);
        Assert.Contains("hiss_broad", yard.Out.Loops.Values);
        yard.Faults.Set(engine, "dry_bearing", 0);
        yard.Faults.Set(engine, "leaking_joint", 0);
        yard.Run(2);
        Assert.DoesNotContain("bearing_squeal", yard.Out.Loops.Values);
        Assert.DoesNotContain("hiss_broad", yard.Out.Loops.Values);
    }

    [Fact]
    public void EveryLaterMachineHasAVoiceAndABoilerWithItsFireInsideHasTwo()
    {
        var bank = SoundBank.Read(Text("bank.json"), Text("voices.json"));
        foreach (int facing in new[] { 0, 1 })
        {
            var sim = PlantBuildTests.Yard();
            PlantMachines.AddTo(sim, works: true);
            sim.Building.Funds = null;
            var given = new List<(string Voice, IMachineSound Says)>();
            var hall = new SoundHall(new Players());
            var voices = new PlantVoices(sim, (voice, machine, at) =>
            {
                given.Add((voice, machine));
                return hall.Add(bank.Voices[voice], machine, (at.X, at.Y, at.Z));
            }, hall.Remove);
            var spins = PlantKit.WorksEngines.Select(e => e.Name).Append("great_generator").Concat(PlantKit.Belts.Select(b => b.Name)).Append("flue_fan").Append("air_pump").Append("condensing_engine").Append("condensing_turbine");
            Assert.All(spins.Concat(PlantKit.WorksBoilers.Select(b => b.Shell.Name)).Append("furnace"), name => Assert.True(voices.VoiceOf.ContainsKey(name), name));
            Assert.All(voices.VoiceOf.Values, v => Assert.True(bank.Voices.ContainsKey(v), v));

            var boiler = PlantBuildTests.Put(sim, "lancashire_boiler", new(10, 1, 10), facing);
            ushort kind = sim.Networks.Catalog.KindId("lancashire_boiler"), flue = sim.Networks.Catalog.KindId("flue");
            var fire = sim.Machines.Of(boiler)!.Node!;
            var end = fire.Cell + fire.Def.Ports[fire.Def.Fire!.Flue].Offset;
            if (sim.Networks.NetworkAt(end, flue) < 0) sim.Networks.AddSegment(end, flue);
            var stack = sim.Networks.AddNode(PlantKit.Chimney("stack", 9, 10_000) , end + new Int3(1, 0, 0));
            sim.Networks.Put(boiler.Cell, kind, "water", 4500, 150);
            void Run(int steps)
            {
                for (int i = 0; i < steps; i++)
                {
                    fire.Add(0, 1000);
                    sim.Step();
                }
                voices.Step(1);
            }
            Run(3600);
            Assert.Equal(new[] { "boiler", "fire" }, given.Where(g => g.Voice != "boiler_house").Select(g => g.Voice).Order());
            var (water, flames) = (given.First(g => g.Voice == "boiler").Says, given.First(g => g.Voice == "fire").Says);
            Assert.True(water.Get("boiling") > 100 && flames.Get("burning") > 100, $"turned {facing}: boils {water.Get("boiling")}, burns {flames.Get("burning")}, speed {fire.Speed}, air {fire.Air}, {sim.Networks.StateAt(boiler.Cell, kind)}");
            Assert.Equal((0, 0, 0), (flames.Get("starved"), flames.Get("too_much_air"), water.Get("low_water")));
            // The damper nearly shut: the fire is short of air, and one hears it.
            stack.Opening = 200;
            Run(3000);
            Assert.InRange(flames.Get("starved"), 300, 1000);
            Assert.Same(voices.Of(boiler.Id)!.Voice.Machine, water);
        }

        static string Text(string name)
        {
            using var stream = typeof(PlantVoicesTests).Assembly.GetManifestResourceStream(name)!;
            return new StreamReader(stream).ReadToEnd();
        }
    }

    [Fact]
    public void WhatIsBrokenOrGoneIsSilentAndNothingRunsWhileTheGameWaits()
    {
        var yard = new Yard();
        yard.Run(1);
        var engine = yard.The("engine");
        var says = yard.Says(engine);
        int heard = yard.Hall.Machines.Count;
        double at = says.Phase;
        for (int i = 0; i < 60; i++) yard.Voices.Step(0);
        Assert.Equal(at, says.Phase);
        Assert.True(yard.Sim.Building.TakeDown(new[] { yard.Sim.Building.ThingOf(engine)! }).Ok);
        yard.Run(1);
        Assert.Null(yard.Voices.Of(engine.Id));
        Assert.Equal(heard - 1, yard.Hall.Machines.Count);
        yard.Out.Beats.Clear();
        yard.Run(2);
        Assert.DoesNotContain("engine_puff", yard.Out.Beats);
    }

    [Fact]
    public void TheBeatsKeepToTheWheelOneSees()
    {
        var yard = new Yard();
        double drawn = 0.4;
        yard.Voices.Drawn = _ => (float)(drawn % 1);
        var engine = yard.The("engine");
        yard.Voices.Step(1 / 60.0);
        var says = yard.Says(engine);
        for (int i = 0; i < 300; i++)
        {
            drawn += says.Speed / 60;
            yard.Voices.Step(1 / 60.0);
        }
        Assert.InRange(says.Speed, 1, 2);
        double off = says.Phase - drawn;
        Assert.InRange(Math.Abs(off - Math.Round(off)), 0, 0.02);
        Assert.InRange(says.Phase, 4, 9);
    }

    [Fact]
    public void ABoilerNearItsLimitCreaks()
    {
        var yard = new Yard();
        yard.Run(1);
        var boiler = yard.Says(yard.The("boiler"));
        Assert.Equal(0, boiler.Get("low_water"));
        Assert.Equal(0, boiler.Get("near_limit"));
        foreach (var m in yard.Sim.Machines.All.ToList())
            if (m.Entity!.Def.Name == "regulator") yard.Sim.Building.TakeDown(new[] { yard.Sim.Building.ThingOf(m.Entity)! });
        foreach (var m in yard.Sim.Machines.All)
            if (m.Entity!.Def.Name is "steam_valve" or "safety_valve" or "pump" or "electric_pump") m.Node!.Enabled = false;
            else if (m.Entity.Def.Name == "firebox") m.Node!.Opening = 1000;
        int most = 0;
        for (int i = 0; i < 240 && most < 500; i++)
        {
            yard.Run(1);
            most = Math.Max(most, boiler.Get("near_limit"));
        }
        Assert.InRange(most, 500, 1000);
        Assert.Contains("boiler_creak", yard.Out.Beats);
    }

    [Fact]
    public void ABoilerThatGetsLowOnWaterCrackles()
    {
        var yard = new Yard();
        foreach (var m in yard.Sim.Machines.All)
            if (m.Entity!.Def.Name is "pump" or "electric_pump" or "hand_pump") m.Node!.Enabled = false;
        yard.Run(1);
        var boiler = yard.Says(yard.The("boiler"));
        Assert.Equal(0, boiler.Get("low_water"));
        // The engine stops as well before long, for want of cooling, so the boiler gets low and not quite dry.
        for (int i = 0; i < 1200 && boiler.Get("low_water") < 300; i++) yard.Run(1);
        Assert.InRange(boiler.Get("low_water"), 300, 1000);
        Assert.Contains("boiler_crackle", yard.Out.Beats);
    }
}
