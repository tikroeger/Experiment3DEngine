using Sim;
using Sim.Rules;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class NervesTests
{
    private const long One = Fixed.One;

    private static readonly NerveProfile Crew = new("crew")
    {
        Sources =
        [
            new(NerveCause.Dark, 4 * One) { Level = 30 },
            new(NerveCause.Alone, 1 * One) { Within = 6 },
            new(NerveCause.Company, -1 * One) { Within = 6 },
            new(NerveCause.Near, -5 * One) { Thing = "fire", Within = 4 },
            new(NerveCause.Sees, 2 * One) { Thing = "blood", Shock = 10 * One, Again = 5 },
            new(NerveCause.Hears) { Level = 3, Shock = 15 * One, Again = 2 },
            new(NerveCause.Panic, 6 * One) { Reaction = "flees", Within = 6 },
            new(NerveCause.Cold, 3 * One) { Level = -20 },
        ],
        Reactions = [new("stutters", 30 * One, 20 * One), new("flees", 60 * One, 40 * One) { Tag = "panicked" }],
    };

    private static World Room()
    {
        var defs = Defs();
        defs.Add(new EntityDef("fire") { LightRadius = 1, LightIntensity = 10 });
        defs.Add(new EntityDef("blood"));
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        return w;
    }

    private static (Simulation Sim, RulesKit Kit, Nerves Nerves) Make(World? world = null)
    {
        var sim = NewSim(world ?? Room());
        sim.Lights.Ambient = 200;
        var kit = new RulesKit(sim, 3);
        var nerves = new Nerves(sim, kit);
        nerves.Register(Crew);
        return (sim, kit, nerves);
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    [Fact]
    public void DarkAndLonelinessFrighten_LightAndCompanyCalm()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        nerves.Add(ann, "crew");
        Steps(sim, 600);
        Assert.Equal(10 * One, nerves.FearOf(ann)); // alone, a point a second
        sim.Lights.Ambient = 10;
        Steps(sim, 300);
        Assert.Equal(35 * One, nerves.FearOf(ann)); // and in the dark
        sim.Lights.Ambient = 200;
        var bo = sim.Spawn("Bo", new(7, 1, 5));
        Steps(sim, 600);
        Assert.Equal(25 * One, nerves.FearOf(ann));
        sim.World.Entities.Spawn("fire", new(5, 1, 7));
        Steps(sim, 300);
        Assert.Equal(0, nerves.FearOf(ann));
        Assert.False(nerves.Has(bo));
        nerves.Register(Crew with { Sources = [new(NerveCause.Cold, 2 * One) { Level = 60 }, new(NerveCause.Light, -1 * One) { Level = 150 }, new(NerveCause.Always, 3 * One)] });
        Steps(sim, 300);
        Assert.Equal(20 * One, nerves.FearOf(ann)); // 2 - 1 + 3 a second
    }

    [Fact]
    public void ReactionsBeginAndEnd_EachOnce_WithATagForTheRules()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        nerves.Add(ann, "crew");
        var log = new List<string>();
        nerves.Reacts += (a, r, begins) => { log.Add($"{r.Name} {begins}"); Assert.Equal(begins, nerves.IsIn(a, r.Name)); };
        nerves.Frighten(ann, 35 * One);
        nerves.Frighten(ann, 40 * One);
        Assert.True(sim.Scenario.HasTag(ann, "panicked"));
        nerves.Frighten(ann, -20 * One); // 55: still fleeing
        Assert.Equal(["stutters", "flees"], nerves.ReactionsOf(ann));
        nerves.Frighten(ann, -20 * One);
        Assert.False(sim.Scenario.HasTag(ann, "panicked"));
        nerves.Remove(ann);
        Assert.Equal(["stutters True", "flees True", "flees False", "stutters False"], log);
        Assert.Equal(0, nerves.FearOf(ann));
    }

    [Fact]
    public void WhatItSeesAndHearsShocksOnce_AndPanicSpreads()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        var bo = sim.Spawn("Bo", new(5, 1, 3));
        ann.Facing = bo.Facing = 0;
        nerves.Add(ann, "crew");
        sim.World.Entities.Spawn("blood", new(5, 1, 9));
        Steps(sim, 30);
        long first = nerves.FearOf(ann);
        Assert.InRange(first, 10 * One, 11 * One);
        Steps(sim, 60);
        Assert.InRange(nerves.FearOf(ann), first + One / 2, first + 2 * One); // no second shock while it lasts
        long before = nerves.FearOf(ann);
        sim.EmitNoise(new Vec3d(8, 1, 5), 12);
        Assert.Equal(before + 15 * One, nerves.FearOf(ann));
        sim.EmitNoise(new Vec3d(8, 1, 5), 12);
        sim.EmitNoise(new Vec3d(23, 1, 23), 5);
        sim.EmitNoise(new Vec3d(5, 1, 3), 12, bo);
        Assert.Equal(before + 15 * One, nerves.FearOf(ann));

        ann.Facing = Math.PI;
        nerves.Add(bo, "crew");
        nerves.Frighten(bo, 90 * One);
        before = nerves.FearOf(ann);
        Steps(sim, 60);
        Assert.Equal(before + 5 * One, nerves.FearOf(ann)); // 6 for the panic, less one for the company
    }

    [Fact]
    public void AFactorMakesSomebodyBrave_ForWhatFrightensAlone()
    {
        var (sim, kit, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        kit.Stats.Define(RuleOwner.Of(ann), Nerves.FearfulnessStat, One / 2);
        nerves.Add(ann, "crew");
        Assert.Equal(20 * One, nerves.Frighten(ann, 40 * One));
        Assert.Equal(-10 * One, nerves.Frighten(ann, -10 * One));
    }

    [Fact]
    public void InTurnsItsOwnTurnCounts_NotHowLongItTook()
    {
        var (sim, kit, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        var foe = sim.Spawn("foe", new(20, 1, 20));
        foe.Team = 1;
        ann.Initiative = 5;
        nerves.Add(ann, "crew");
        sim.EnterTurnMode();
        Steps(sim, 500);
        Assert.Equal(0, nerves.FearOf(ann)); // the player thinks
        Assert.Equal(ann, sim.ActiveAgent);
        sim.EndTurn();
        Assert.Equal(One * kit.TurnTicks / 60, nerves.FearOf(ann));
        long after = nerves.FearOf(ann);
        sim.OrderMove(foe, new(15, 1, 20));
        Steps(sim, 200);
        Assert.Equal(after, nerves.FearOf(ann));
    }

    [Fact]
    public void WhoLeavesTakesItsNervesAlong_AndHandlersMayDoAnything()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        var bo = sim.Spawn("Bo", new(5, 1, 7));
        nerves.Add(ann, "crew");
        nerves.Add(bo, "crew");
        nerves.Reacts += (a, r, begins) => { if (begins && r.Name == "flees" && !a.Gone) sim.Despawn(a); };
        nerves.Frighten(ann, 99 * One);
        Assert.True(ann.Gone);
        Assert.False(nerves.Has(ann));
        Steps(sim, 120);
        sim.TakeOut(bo);
        long fear = nerves.FearOf(bo);
        Steps(sim, 120);
        Assert.Equal(fear, nerves.FearOf(bo));

        var (sim2, _, nerves2) = Make();
        var cy = sim2.Spawn("Cy", new(5, 1, 5));
        nerves2.Add(cy, "crew");
        nerves2.Reacts += (a, _, begins) => nerves2.Frighten(a, begins ? -100 * One : 100 * One);
        Assert.Throws<InvalidOperationException>(() => nerves2.Frighten(cy, 35 * One));
    }

    [Fact]
    public void ItIsSavedExactly_AndDamagedOnesAreRefused()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        var bo = sim.Spawn("Bo", new(5, 1, 3));
        nerves.Add(ann, "crew");
        nerves.Add(bo, "crew");
        sim.World.Entities.Spawn("blood", new(5, 1, 9));
        nerves.Frighten(ann, 70 * One);
        Steps(sim, 95);
        byte[] saved = ScenarioKit.Saved(sim.World);
        var (sim2, _, nerves2) = Make(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        int told = 0;
        nerves2.Reacts += (_, _, _) => told++;
        WorldSerializer.LoadInto(sim2.World, new MemoryStream(saved));
        Assert.Equal(0, told);
        Assert.Equal(saved, ScenarioKit.Saved(sim2.World));
        Assert.Equal(nerves.ReactionsOf(ann), nerves2.ReactionsOf(sim2.Agents[0]));
        Steps(sim, 100);
        Steps(sim2, 100);
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(sim2.World));
        Assert.InRange(BlockDamage.Try(sim.World, Nerves.DefaultKey), 20, 10000);

        var (plain, _, _) = Make();
        Assert.DoesNotContain(plain.World.CollectState(), b => b.Key == Nerves.DefaultKey);
    }

    [Fact]
    public void ProfilesThatMakeNoSenseAreRefused()
    {
        var (sim, _, nerves) = Make();
        Assert.Throws<ArgumentException>(() => nerves.Register(new NerveProfile("")));
        Assert.Throws<ArgumentException>(() => nerves.Register(new NerveProfile("a") { Sources = [new(NerveCause.Near, 1)] }));
        Assert.Throws<ArgumentException>(() => nerves.Register(new NerveProfile("a") { Sources = [new(NerveCause.Panic, 1)] }));
        Assert.Throws<ArgumentException>(() => nerves.Register(new NerveProfile("a") { Reactions = [new("x", 5, 5)] }));
        Assert.Throws<ArgumentException>(() => nerves.Register(new NerveProfile("a") { Reactions = [new("x", 5, 1) { Tag = "team:1" }] }));
        Assert.Throws<ArgumentException>(() => nerves.Add(sim.Spawn("Ann", new(5, 1, 5)), "unknown"));
    }

    private static readonly NerveProfile Visitor = new("visitor")
    {
        Sources = [new(NerveCause.Hears) { Level = 1, Shock = 50 * One, Again = 60 }],
        Reactions = [new("screams", 40 * One, 10 * One)],
    };

    /// <summary>People in a row, each of whom hears only the scream of the one before.</summary>
    private static (Simulation Sim, Nerves Nerves) Row(int n, Action<Simulation, Agent>? onScream = null)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(4 * n + 8, 0, 3), w.Materials.Id("stone"));
        var (sim, _, nerves) = Make(w);
        nerves.Register(Visitor);
        for (int i = 0; i < n; i++)
        {
            var a = sim.Spawn("v" + i, new(4 + 4 * i, 1, 1));
            a.Team = i + 1;
            nerves.Add(a, "visitor");
        }
        Screams(sim, nerves, onScream);
        return (sim, nerves);
    }

    private static void Screams(Simulation sim, Nerves nerves, Action<Simulation, Agent>? onScream = null) => nerves.Reacts += (a, _, begins) =>
    {
        if (!begins) return;
        sim.EmitNoise(sim.FeetOf(a), 6, a);
        onScream?.Invoke(sim, a);
    };

    [Fact]
    public void AScreamGoesThroughACrowdOfAnyLength()
    {
        var heard = new List<int>();
        var (sim, nerves) = Row(150, (_, a) => heard.Add(a.Id));
        sim.EmitNoise(new Vec3d(2, 1, 1), 6);
        Assert.Equal(sim.Agents.Select(a => a.Id), heard); // one after the other, and all at once
        Assert.All(sim.Agents, a => Assert.True(nerves.IsIn(a, "screams")));
    }

    [Fact]
    public void ASaveInTheMiddleOfTheScreamsHasThoseWhoHaveStillToReact()
    {
        byte[]? file = null;
        var (sim, _) = Row(20, (s, a) => { if (a.Name == "v9") file = ScenarioKit.Saved(s.World); });
        sim.EmitNoise(new Vec3d(2, 1, 1), 6);
        var (into, _, nerves) = Make(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        nerves.Register(Visitor);
        int screams = 0;
        Screams(into, nerves, (_, _) => screams++);
        WorldSerializer.LoadInto(into.World, new MemoryStream(file!));
        Assert.Equal(file, ScenarioKit.Saved(into.World));
        into.Step();
        Assert.Equal(10, screams);
        Assert.All(into.Agents, a => Assert.True(nerves.IsIn(a, "screams")));
    }

    [Fact]
    public void AHandlerThatFailsKeepsNobodyFromReacting()
    {
        var (sim, nerves) = Row(12, (_, a) => { if (a.Name == "v5") throw new InvalidOperationException("boom"); });
        Assert.Equal("boom", Assert.Throws<InvalidOperationException>(() => sim.EmitNoise(new Vec3d(2, 1, 1), 6)).Message);
        sim.Step();
        Assert.All(sim.Agents, a => Assert.True(nerves.IsIn(a, "screams")));
    }

    [Fact]
    public void TwoWhoFrightenAndCalmEachOtherWithoutEndAreStopped()
    {
        var (sim, _, nerves) = Make();
        var (ann, bo) = (sim.Spawn("Ann", new(5, 1, 5)), sim.Spawn("Bo", new(5, 1, 7)));
        nerves.Add(ann, "crew");
        nerves.Add(bo, "crew");
        nerves.Reacts += (a, _, begins) => nerves.Frighten(a == ann ? bo : ann, a == ann == begins ? 35 * One : -100 * One);
        nerves.Reacts += (a, _, begins) => { if (a == bo) nerves.Frighten(ann, begins ? -100 * One : 35 * One); };
        Assert.Throws<InvalidOperationException>(() => nerves.Frighten(ann, 35 * One));
        sim.Step(); // and it goes on
    }

    [Fact]
    public void ABlockFromBeforeThoseWhoHaveStillToReactIsRead()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        nerves.Add(ann, "crew");
        nerves.Frighten(ann, 70 * One);
        var old = sim.World.CollectState().Select(b => b.Key == Nerves.DefaultKey ? (b.Key, 1, b.Bytes[..^4]) : b).ToArray();
        var (into, _, _) = Make(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        WorldSerializer.LoadInto(into.World, new MemoryStream(OldFormats.Write(sim.World, 5, old)));
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(into.World));
    }

    [Fact]
    public void WhatWorksOnSomebodyIsSaid_AndAskingChangesNothing()
    {
        var (sim, _, nerves) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 5));
        Assert.Empty(nerves.WorkingOn(ann));
        nerves.Add(ann, "crew");
        Assert.Equal([NerveCause.Alone], Causes());
        sim.Lights.Ambient = 10;
        sim.World.Entities.Spawn("blood", new(5, 1, 9));
        ann.Facing = 0;
        Steps(sim, 1);
        byte[] before = ScenarioKit.Saved(sim.World);
        Assert.Contains(NerveCause.Dark, Causes());
        Assert.Contains(NerveCause.Alone, Causes());
        Assert.Equal(before, ScenarioKit.Saved(sim.World)); // no shock is counted as had
        sim.Spawn("Bo", new(7, 1, 5));
        Assert.DoesNotContain(NerveCause.Alone, Causes());
        Assert.Contains(NerveCause.Company, Causes());

        IEnumerable<NerveCause> Causes() => nerves.WorkingOn(ann).Select(s => s.Cause);
    }
}
