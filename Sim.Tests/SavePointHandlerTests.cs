using System.Linq.Expressions;
using System.Reflection;
using Sim;
using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>
/// What a game does between two steps tells its news before it is done. A save asked for in any
/// such handler waits: every event of the engine is raised with something under way.
/// </summary>
public class SavePointHandlerTests
{
    private static readonly NpcArchetype Guard = new()
    {
        Name = "guard", ThinkInterval = 1, ShoutLoudness = 14, Tells = new Telling { AtOnce = true },
        Senses = new SenseConfig { ViewRange = 12, FovRadians = 6 },
        Behaviours = new Behaviour[] { new Investigate(), new Pursue(), new Wander() },
    };

    private static Simulation Hall(out RulesKit kit)
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("crate") { BlocksMovement = true, Burn = Flammability.Wood, FuelUnits = 40 });
        defs.Add(new EntityDef("grain") { Carriable = true, Weight = 1, Stack = 20 });
        defs.Add(new EntityDef("mill") { BlocksMovement = true });
        defs.Add(new EntityDef("boulder") { BlocksMovement = true, Weight = 1500, Rolls = new RollRules() });
        defs.Add(new EntityDef("plate") { Senses = new SenseRules { Weight = 30 } });
        var w = new World(MaterialTables.Freezing(MaterialTables.CreateFlammable()), defs) { AmbientTemperature = 10 };
        w.SetSolidBox(new(0, 0, 0), new(30, 0, 30), w.Materials.Id("stone"));
        var sim = new Simulation(w) { Falls = { Enabled = true } };
        kit = new RulesKit(sim, 5);
        sim.EnableNpcs(3).Register(Guard);
        sim.Hazards.Define("person", new HazardLimits { HotC = 50, ColdC = -20 });
        sim.Hazards.Everyone = "person";
        sim.Factions.Define("guards");
        sim.Factions.Set(1, 0, Relation.Hostile);
        var c = sim.Networks.Catalog;
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        c.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 40 });
        sim.Machines.Add(new MachineDef("mill") { Slots = 2, HitPoints = 10, Connections = new MachineConnection[] { new("pipe", new(0, 0, 0), NetworkSides.XNeg) } });
        sim.Belts.AddKind(new BeltDef("belt"));
        sim.Building.Add(new BuildDef("mill", BuildForm.Stands, "mill"));
        sim.Building.Add(new BuildDef("block", BuildForm.Block, "wood") { Units = 2 });
        sim.Building.Add(new BuildDef("belt", BuildForm.Belt, "belt"));
        return sim;
    }

    private static Agent AddGuard(Simulation sim, Int3 at)
    {
        var a = sim.Spawn("guard" + sim.Agents.Count, at);
        a.Team = 1;
        sim.Npcs!.Add(a, Guard);
        return a;
    }

    /// <summary>Has every event of the parts call back with its name.</summary>
    private static HashSet<Type> ListenToAll(IEnumerable<object> parts, Action<string> heard)
    {
        var types = new HashSet<Type>();
        foreach (object part in parts)
            for (var t = part.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var e in t.GetEvents(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    types.Add(t.IsGenericType ? t.GetGenericTypeDefinition() : t);
                    var args = e.EventHandlerType!.GetMethod("Invoke")!.GetParameters().Select(p => Expression.Parameter(p.ParameterType)).ToArray();
                    string name = $"{part.GetType().Name}.{e.Name}";
                    e.AddEventHandler(part, Expression.Lambda(e.EventHandlerType, Expression.Invoke(Expression.Constant(heard), Expression.Constant(name)), args).Compile());
                }
        return types;
    }

    [Fact]
    public void EveryEventToldBetweenTwoStepsIsToldWithSomethingUnderWay()
    {
        var sim = Hall(out var kit);
        var w = sim.World;
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        bool stepping = false;
        int asked = 0, done = 0;
        var told = new SortedSet<string>(StringComparer.Ordinal);
        var bare = new SortedSet<string>(StringComparer.Ordinal);
        void Heard(string name)
        {
            if (stepping) return;
            told.Add(name);
            if (!sim.UnderWay) bare.Add(name);
            asked++;
            sim.AtSavePoint(() => done++);
        }
        var sc = sim.Scenario;
        var nerves = new Nerves(sim, kit);
        var parts = new object[]
        {
            sim, w, w.Entities, w.Zones, w.Markers, w.Routes, sim.Ice, sim.Hazards, sim.Networks, sim.Fire, sim.GasFire, sim.Falls, sim.Movers, sim.Flights, sim.Rolling, sim.Traps,
            sim.Machines, sim.Machines.Faults, sim.Building, sim.Crew, sim.Sight, sim.Spirits, sim.Forces, sim.Rooms, nerves,
            sim.Npcs!, sim.Structure, kit.Stats, kit.Effects, kit.Chance.CreateDeck("deck"), sc, sc.State, sc.Zones, sc.Triggers, sc.Objectives, sc.Timers,
        };
        var types = ListenToAll(parts, Heard);
        var all = typeof(Simulation).Assembly.GetTypes().Where(t => t.GetEvents(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Length > 0);
        Assert.Empty(all.Except(types)); // a part that is new has to be put in the list above

        EntityDef Good(string name) => w.EntityDefs[name];
        void Do(Action call)
        {
            call();
            Assert.Equal(0, done);
            stepping = true;
            sim.Step();
            stepping = false;
            Assert.Equal(asked, done);
            asked = done = 0;
        }

        // The world, things and places.
        Do(() => w.SetSolidBox(new(3, 1, 3), new(5, 2, 3), stone));
        Do(() => w.AmbientTemperature = 12);
        Do(() => { w.SetTemperature(new(9, 3, 9), 30); w.SetGas(new(9, 3, 9), w.Materials.Id("smoke"), 50); });
        Entity crate = null!;
        Do(() => crate = w.Entities.Spawn("crate", new(20, 1, 20))!);
        Do(() => crate.Set("on", true));
        Do(() => w.Entities.Remove(crate));
        Do(() => { w.Zones.Set(new Zone("hall", new[] { new Box3(new(0, 1, 0), new(9, 3, 9)) })); w.Markers.Set(new Marker("m", new(1, 1, 1))); w.Routes.Set(new Route("r", new RoutePoint[] { new(new(1, 1, 1)) })); });
        Do(() => { w.Zones.Remove("hall"); w.Markers.Clear(); w.Routes.Remove("r"); });

        // What is built, broken and blown up.
        var s = sim.Structure;
        Do(() => { s.Place(Piece.Block(new(12, 1, 12)), wood); s.Place(Piece.Block(new(13, 1, 12)), wood); });
        Do(() => s.Damage(Piece.Block(new(12, 1, 12)), 1, DamageKind.Blast));
        Do(() => s.Remove(Piece.Block(new(13, 1, 12))));
        Do(() => { s.Plan(Piece.Block(new(14, 1, 14)), wood, out var plan, required: 5); s.Contribute(plan!.Id, 2); s.Contribute(plan.Id, 3); });
        Do(() => { s.Plan(Piece.Block(new(15, 1, 14)), wood, out var plan, required: 5); s.Cancel(plan!.Id); });
        Do(() => { w.SetFace(new(16, 1, 5), Axis.X, wood); w.Entities.SpawnOnFace("painting", new(16, 1, 5), Axis.X); });
        Do(() => s.Explode(new(15, 1, 5), 3, 100_000));

        // Pipes, fire, ice, movers.
        Do(() => { sim.Networks.AddSegment(new(20, 1, 3), 0); sim.Networks.DestroySegment(new(20, 1, 3), 0); });
        Do(() => { sim.Networks.AddSegment(new(20, 1, 3), 0); w.SetSolid(new(20, 1, 3), stone); });
        Do(() => { w.SetSolid(new(22, 1, 3), wood); sim.Fire.Ignite(FireTarget.Block(new(22, 1, 3))); });
        Do(() => sim.Fire.Extinguish(FireTarget.Block(new(22, 1, 3))));
        Mover lift = null!;
        Do(() => lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(26, 1, 5), "down"), new(new(26, 5, 5), "up") }))!);
        Do(() => sim.Movers.GoTo(lift, "up"));

        // What flies and rolls, and traps.
        Entity coin = null!, ball = null!;
        Do(() => { coin = w.Entities.Spawn("coin", new(2, 1, 26))!; ball = w.Entities.Spawn("boulder", new(4, 1, 24))!; });
        Do(() => Assert.NotNull(sim.Flights.Launch(coin, new Vec3d(2.5, 2.5, 26.5), new(3000, 3000, 0))));
        Do(() => Assert.True(sim.Flights.Catch(coin)));
        Do(() => sim.Flights.Launch("coin", new Vec3d(2.5, 2.5, 28.5), new(3000, 0, 0)));
        Do(() => Assert.True(sim.Rolling.Push(ball, new(1, 0, 0), 2000)));
        Do(() => Assert.True(sim.Rolling.Stop(ball)));
        Do(() => sim.Rolling.Release(ball, new(1, 0, 0)));
        Trap trap = null!;
        Do(() => { w.Entities.Spawn("plate", new(2, 1, 22))!.Set("name", "plate"); trap = sim.Traps.Add(TrapText.ReadTrap("trap t when=plate reset=2s\nnoise 2,1,22 loudness=5\nend", default)); });
        Do(() => Assert.True(sim.Traps.SetOff(trap)));
        Do(() => { sim.Traps.Jam(trap); sim.Traps.Arm(trap); sim.Traps.RevealTo(trap, 1); sim.Traps.Mark(trap); });
        Do(() => sim.Traps.Disarm(trap));

        // A works: building, machines, belts and hauls.
        var plant = sim.Building;
        BuildSite site = null!;
        Do(() => Assert.True(plant.Build(new BuildOrder(new BuildItem("mill", new(20, 1, 24)))).Ok));
        Do(() => Assert.True(plant.Build(new BuildOrder(new BuildItem("belt", new(20, 1, 27)))).Ok));
        Do(() => site = plant.Build(new BuildOrder(new BuildItem("block", new(23, 1, 24))) { AsPlan = true }).Sites[0]);
        Do(() => { plant.WorkAt(site); plant.WorkAt(site); });
        Do(() => { site = plant.Build(new BuildOrder(new BuildItem("block", new(24, 1, 24))) { AsPlan = true }).Sites[0]; plant.Cancel(site); });
        Do(() => Assert.True(plant.TakeDown(plant.At(new(23, 1, 24))).Ok));
        var mill = w.Entities.At(new(20, 1, 24)).Single();
        Do(() => Assert.Equal(3, sim.Machines.Put(mill, Good("grain"), 3)));
        Do(() => { sim.Machines.Hit(mill, 10); sim.Machines.Mend(mill, 10); });
        Do(() => { sim.Machines.Faults.Add(new FaultDef("loose stone") { On = new[] { "mill" } }); Assert.True(sim.Machines.Faults.Set(mill, "loose stone", 600)); });
        Do(() => Assert.Equal(600, sim.Machines.Faults.Mend(mill, "loose stone", 1000)));
        Do(() => { w.Entities.PlaceInCells(mill, new(21, 1, 25)); _ = sim.Machines.Of(mill); });
        Do(() => sim.Crew.Cancel(sim.Crew.Add(Good("grain"), 2, mill, new Int3(18, 1, 26))));
        told.Remove("NetworkSim.SegmentDestroyed");
        Do(() => sim.Machines.Destroy(mill));
        Assert.Contains("NetworkSim.SegmentDestroyed", told); // the end of a pipe it had brought

        // People: their orders, coming and going, what guards notice.
        Agent guard = null!, thief = null!;
        Do(() => { guard = AddGuard(sim, new(6, 1, 10)); AddGuard(sim, new(6, 1, 14)); thief = sim.Spawn("thief", new(28, 1, 28)); });
        Do(() => sim.EmitNoise(new Vec3d(7.5, 1.5, 12.5), 5));
        Do(() => sim.Npcs!.RaiseStimulus(new(8, 1, 12), InterestKind.Noise, 30, sightRequired: false));
        Do(() => sim.Npcs!.Shout(guard, 10, null, new(3, 1, 9)));
        Do(() => sim.Npcs!.BrainOf(guard)!.Reveal(thief, thief.Cell));
        Do(() => sim.Npcs!.BrainOf(guard)!.Forget(thief));
        Do(() => sim.Npcs!.RaiseStimulus(new(8, 1, 12), InterestKind.Noise, 30, sightRequired: false));
        Do(() => sim.Npcs!.BrainOf(guard)!.Reset());
        Do(() => sim.Teleport(guard, new(4, 1, 10)));
        sim.Verbs.Register("pray", (_, _, _, _) => true);
        Entity altar = null!;
        Do(() => altar = w.Entities.Spawn("altar", new(27, 1, 28))!);
        Do(() => sim.Interact(thief, altar, "pray"));
        Do(() => { sim.OrderInteract(thief, altar, "pray"); sim.Stop(thief); });
        Do(() => { sim.TakeOut(thief); sim.BringBack(thief); });
        Do(() => sim.EnterTurnMode());
        Do(() => sim.LeaveTurnMode());
        Do(() => sim.Despawn(thief));

        // Ghosts. (What watches see is told within a step.)
        Agent ghost = null!;
        Do(() => { ghost = sim.Spawn("ghost", new(28, 1, 26)); sim.Spirits.SetBody(ghost, new AgentBody { Walls = true, Floats = true }); });
        Do(() => { sim.Spirits.Hide(ghost); sim.Spirits.Hide(ghost, false); });
        Do(() => Assert.True(sim.Spirits.LayToRest(ghost)));

        // Forces, rooms and nerves.
        Entity penny = null!;
        Do(() => { sim.Forces.Register(new Force("unrest") { Lifts = 20, Reach = 6 }); penny = w.Entities.Spawn("coin", new(28, 1, 26))!; });
        Do(() => Assert.Equal(Reason.None, sim.Forces.Lift("unrest", (ForceSource)new Int3(27, 1, 26), penny, 1)));
        Do(() => Assert.True(sim.Forces.Drop(penny)));
        const string box = "level 1\nsize 2 2 2\nlegend\n# = solid stone\nend\n";
        Do(() => sim.Rooms.Define("nook", new(27, 6, 26), "a", [new("a", LevelReader.Read(box)), new("b", LevelReader.Read(box + "box # 0,0,0..1,0,0\n"))]));
        Do(() => Assert.Equal(Reason.None, sim.Rooms.Exchange("nook", "b")));
        Do(() =>
        {
            nerves.Register(new NerveProfile("crew") { Reactions = [new("shaking", Fixed.Of(5), Fixed.Of(2))] });
            nerves.Add(sim.Agents[0], "crew");
        });
        Do(() => nerves.Frighten(sim.Agents[0], Fixed.Of(9)));

        // The rules.
        var one = RuleOwner.Game;
        Do(() =>
        {
            var pool = kit.Stats.DefinePool(one, "life", Fixed.Of(10));
            kit.Stats.AddThreshold(pool, Fixed.Of(5));
            kit.Stats.Set(pool, 0);
            kit.Stats.Set(pool, Fixed.Of(10));
            kit.Stats.SetBase(kit.Stats.Define(one, "wits", Fixed.Of(1)), Fixed.Of(2));
        });
        Do(() => { kit.Effects.Define(new EffectDef { Name = "wet" }); kit.Effects.Apply(one, "wet", out _); kit.Effects.Remove(one, "wet"); });
        Do(() => { var deck = kit.Chance.Decks[0]; deck.AddCopies("card", 1, 3); deck.Draw(); deck.DiscardHeld(); deck.ShuffleDiscardsIn(); });

        // The story.
        Do(() =>
        {
            sc.State.DefineFlag("f");
            sc.State.DefineCounter("n");
            sc.State.DefineText("x");
            sc.Triggers.Add(new Trigger("t", TriggerSource.Event("go"), TriggerAction.Add("n")));
            sc.Timers.Add(new ScenarioTimer("bell") { Delay = 5 });
            sc.Objectives.AddStage(new Stage("one"));
            sc.Objectives.AddStage(new Stage("two"));
            sc.Objectives.Add(new Objective("find") { Target = 3 });
        });
        Do(() => { sc.Raise("go"); sc.State.SetFlag("f", true); sc.State.SetText("x", "y"); });
        Do(() => { sc.Timers.Start(sc.Timers.Find("bell")!); sc.Clock.Advance(20); });
        Do(() => { var o = sc.Objectives.Find("find")!; sc.Objectives.SetProgress(o, 1); sc.Objectives.Set(o, ObjectiveState.Done); sc.Objectives.NextStage(); });
        Do(() => sc.Resolve(ScenarioOutcome.Won));

        Assert.Empty(bare);
        // So that this goes on testing something.
        var expected = new[]
        {
            "World.Changed", "World.AmbientChanged", "World.TemperatureChanged", "World.GasChanged", "EntityStore.Added", "EntityStore.StateChanged", "EntityStore.Removed",
            "ZoneSet.Changed", "MarkerSet.Changed", "RouteSet.Changed",
            "StructureSim.Placed", "StructureSim.Damaged", "StructureSim.Removed", "StructureSim.Broken", "StructureSim.Exploded", "StructureSim.EntityUnseated",
            "StructureSim.BlueprintChanged", "StructureSim.BlueprintCompleted", "StructureSim.BlueprintCancelled",
            "MachineSim.StatusChanged", "MachineFaults.StageChanged", "MachineFaults.Mended", "Builder.Built", "Builder.TakenDown", "Builder.SiteChanged", "Builder.SiteEnded", "Crew.HaulEnded",
            "NetworkSim.SegmentDestroyed", "FireSim.Ignited", "FireSim.Extinguished",
            "Simulation.AgentSpawned", "Simulation.AgentTakenOut", "Simulation.AgentLeft", "Simulation.Interacted", "Simulation.WorkFailed", "Simulation.NoiseEmitted",
            "Simulation.ModeChanged", "Simulation.TurnStarted", "Simulation.RoundStarted", "SpiritSim.HiddenChanged", "SpiritSim.Rested", "ForceSim.Happened", "RoomSim.Exchanged", "Nerves.Reacts",
            "NpcDirector.StimulusNoticed", "NpcDirector.AlertChanged", "NpcDirector.BehaviourChanged", "NpcDirector.GaveUp",
            "Stats.Changed", "Stats.ValueChanged", "Stats.Depleted", "Stats.Restored", "Stats.Filled", "Stats.ThresholdCrossed", "Effects.Applied", "Effects.Expired", "Deck.Drawn", "Deck.Reshuffled",
            "Scenario.EventRaised", "Scenario.Resolved", "StateStore.FlagChanged", "StateStore.CounterChanged", "StateStore.TextChanged", "TriggerSet.Fired", "TimerSet.Fired",
            "ObjectiveSet.Changed", "ObjectiveSet.ProgressChanged", "ObjectiveSet.StageChanged",
        };
        Assert.Empty(expected.Except(told));
    }

    /// <summary>A landing is told in the middle of a step only, so the test above never hears of it. What is asked for then is done after that step.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AFileAskedForAtALandingGoesOnAsTheGameDoes(bool turns)
    {
        var sim = Hall(out _);
        sim.World.SetSolidBox(new(12, 0, 0), new(12, 0, 30), MaterialTable.Air);
        AddGuard(sim, new(16, 1, 8));
        var a = sim.Spawn("a", new(10, 1, 5));
        a.Leap = new LeapRules();
        if (turns)
        {
            sim.EnterTurnMode(new[] { a });
            for (int i = 0; i < 10 && sim.ActiveAgent != a; i++) sim.Step();
        }
        byte[]? file = null, then = null;
        int told = 0;
        sim.Leapt += (_, _, _) =>
        {
            told++;
            Assert.True(sim.UnderWay);
            sim.AtSavePoint(() => file = LoadFixTests.Saved(sim.World));
            Assert.Null(file);
        };
        Assert.True(sim.OrderMove(a, new(14, 1, 5)));
        for (int i = 0; i < 200 && file == null; i++)
        {
            sim.Step();
            then = LoadFixTests.Saved(sim.World);
        }
        Assert.Equal(1, told);
        Assert.Equal(then, file);

        var other = Hall(out _);
        LoadFixTests.Load(other.World, file!);
        for (int i = 0; i < 60; i++) { sim.Step(); other.Step(); }
        Assert.Equal(new Int3(14, 1, 5), a.Cell);
        Assert.Equal(LoadFixTests.Saved(sim.World), LoadFixTests.Saved(other.World));
    }

    /// <summary>The file holds the call whole, not as far as it had got when it was asked for.</summary>
    [Theory]
    [InlineData("explosion")] [InlineData("stimulus")] [InlineData("reset")] [InlineData("level")] [InlineData("plant")]
    public void AFileAskedForInTheMiddleOfACallHoldsAllOfIt(string what)
    {
        var sim = Hall(out _);
        var w = sim.World;
        w.SetSolidBox(new(12, 1, 12), new(16, 3, 16), w.Materials.Id("wood"));
        for (int i = 0; i < 4; i++) AddGuard(sim, new(3 + 2 * i, 1, 5));
        for (int i = 0; i < 3; i++) sim.Step();
        if (what == "reset")
        {
            sim.Npcs!.RaiseStimulus(new(6, 1, 8), InterestKind.Noise, 40, sightRequired: false);
            for (int i = 0; i < 3; i++) sim.Step();
        }

        byte[]? file = null;
        void Save() { if (file == null) sim.AtSavePoint(() => file ??= LoadFixTests.Saved(w)); }
        int calls = 0;
        void Ask() { calls++; Save(); }
        sim.Structure.Broken += _ => Ask();
        sim.Structure.Damaged += _ => Ask();
        sim.Npcs!.StimulusNoticed += (_, _, _) => Ask();
        sim.Npcs.BehaviourChanged += (_, _, _) => Ask();
        sim.Npcs.AlertChanged += (_, _, _) => Ask();
        switch (what)
        {
            case "explosion": sim.Structure.Explode(new(14, 5, 14), 6, 200); break;
            case "stimulus": sim.Npcs.RaiseStimulus(new(6, 1, 8), InterestKind.Noise, 40, sightRequired: false); break;
            case "reset": sim.Npcs.Brains[0].Reset(); break;
            case "plant":
                var works = new Level(w, new Box3(new(0, 0, 0), new(30, 10, 30)));
                for (int i = 0; i < 4; i++) works.Add(new LevelObject("mill", new(20 + 2 * i, 1, 20)));
                LevelPlant.Spawn(sim, works, (_, _) => Ask());
                break;
            default:
                var level = new Level(w, new Box3(new(0, 0, 0), new(30, 10, 30)));
                for (int i = 0; i < 4; i++) level.Add(new LevelObject("lamp-post", new(20 + i, 1, 20)));
                level.Build(new LevelObjectFactories().Register("lamp-post", (_, o) => { w.SetSolid(o.Cell, w.Materials.Id("stone")); Ask(); }));
                break;
        }
        Assert.True(calls >= 2, $"told {calls} times");
        Assert.Null(file);
        byte[] whole = LoadFixTests.Saved(w);
        sim.Step();
        Assert.Equal(whole, file);

        var other = Hall(out _);
        LoadFixTests.Load(other.World, file!);
        for (int i = 0; i < 12; i++) { other.Step(); if (i > 0) sim.Step(); }
        Assert.Equal(LoadFixTests.Saved(w), LoadFixTests.Saved(other.World));
    }
}
