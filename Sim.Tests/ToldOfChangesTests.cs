using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// Telling the game of changes of the world: everybody hears of everything, whatever else a
/// handler does (fail, save, load, change the world again), and none of it costs the world a thing.
/// </summary>
public class ToldOfChangesTests
{
    private sealed class Bug : Exception { }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static World Loaded(byte[] file)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        return w;
    }

    private static void Try(Action act)
    {
        try { act(); }
        catch (Exception e) when (e is Bug or AggregateException) { }
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("box")]
    [InlineData("step")]
    public void EveryListenerHearsOfEveryCellAlsoAfterOneThatFails(string how)
    {
        var w = Floor();
        var sim = new Simulation(w);
        if (how == "step") w.SetFill(new(5, 6, 5), w.Materials.Id("snow"), 200);
        var first = new List<Int3>();
        var second = new List<Int3>();
        w.Changed += c => { first.Add(c); throw new Bug(); };
        w.Changed += second.Add;
        for (int i = 0; i < 12; i++)
            Try(() =>
            {
                if (how == "cell") w.SetSolid(new(3 + i, 1, 3), 1);
                else if (how == "box") w.SetSolidBox(new(3, 1 + i, 3), new(5, 1 + i, 3), 1);
                else sim.Step();
            });
        Assert.NotEmpty(first);
        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData("break")]
    [InlineData("remove")]
    [InlineData("build")]
    public void WhatBecomesOfAPieceIsToldAlsoIfAHandlerOfItsCellFails(string how)
    {
        var w = Floor();
        ushort brick = w.Materials.Id("brick");
        var cell = new Int3(5, 1, 5);
        if (how != "build") w.SetSolid(cell, brick);
        var sim = new Simulation(w);
        var told = new List<string>();
        sim.Structure.Broken += _ => told.Add("break");
        sim.Structure.Removed += _ => told.Add("remove");
        sim.Structure.Placed += _ => told.Add("placed");
        sim.Structure.BlueprintCompleted += _ => told.Add("build");
        w.Changed += _ => throw new Bug();
        var error = Record.Exception(() =>
        {
            if (how == "break") sim.Structure.Break(Piece.Block(cell));
            else if (how == "remove") sim.Structure.Remove(Piece.Block(cell));
            else
            {
                sim.Structure.Plan(Piece.Block(cell), brick, out var plan);
                sim.Structure.Contribute(plan!.Id, 10_000);
            }
        });
        Assert.NotNull(error);
        Assert.Equal(how == "build" ? new[] { "placed", "build" } : new[] { how }, told);
    }

    [Fact]
    public void ABlueprintIsNotCompleteInAGameLoadedMeanwhile()
    {
        var w = Floor();
        var sim = new Simulation(w);
        sim.Structure.Plan(Piece.Block(new(5, 1, 5)), w.Materials.Id("brick"), out var plan);
        byte[] file = Saved(w);
        bool loaded = false;
        w.Changed += _ =>
        {
            if (loaded) return;
            loaded = true;
            WorldSerializer.LoadInto(w, new MemoryStream(file));
        };
        int told = 0;
        sim.Structure.Placed += _ => told++;
        sim.Structure.BlueprintCompleted += _ => told++;
        sim.Structure.Contribute(plan!.Id, 10_000);
        Assert.True(loaded);
        Assert.Equal(0, told);
        Assert.Equal(file, Saved(w));
    }

    [Fact]
    public void AStampHasItsPlacesBeforeAnybodyHearsOfIt()
    {
        const string hut = "level 1\nsize 2 1 1\nlegend\n# = solid stone\nend\nplan 0\n\n # #\n\nend\nzone room 0,0,0..1,0,0\nmarker post 1,0,0\n";
        var level = Levels.LevelReader.Read("level 1\nsize 12 6 12\n");
        var w = level.World;
        byte[]? file = null;
        var told = new List<string>();
        w.Changed += _ => { file ??= Saved(w); throw new Bug(); };
        w.Zones.Changed += name => { told.Add(name); throw new Bug(); };
        w.Markers.Changed += told.Add;
        Assert.Throws<AggregateException>(() => level.Stamp(Levels.LevelReader.Read(hut), new(5, 1, 5)));
        Assert.Equal(new[] { "room", "post" }, told);
        Assert.Equal(Saved(w), file);
        Assert.True(w.Zones.Has("room") && w.Markers.Has("post"));
    }

    /// <summary>Snow and water coming down, walls giving way, somebody walking.</summary>
    private static Simulation Busy(int seed)
    {
        var w = Floor();
        var r = new Random(seed);
        foreach (string fill in new[] { "snow", "water" })
            for (int i = 0; i < 40; i++)
                w.SetFill(new(r.Next(2, 20), 1 + r.Next(4), r.Next(2, 20)), w.Materials.Id(fill), (byte)r.Next(60, 256));
        for (int i = 3; i < 20; i += 4) w.SetSolid(new(i, 5, 7), w.Materials.Id("brick"));
        w.AmbientTemperature = seed % 2 == 0 ? -15 : 20;
        var sim = new Simulation(w) { WeatherArea = (0, 0, Size - 1, Size - 1, 6), Snowfall = 5 };
        sim.Structure.Enabled = true;
        sim.Structure.RecheckBox(new(0, 0, 0), new(Size - 1, 6, Size - 1));
        _ = sim.Ice;
        sim.OrderMove(sim.Spawn("a", new(1, 1, 1)), new(18, 1, 18));
        return sim;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGameSavedInAnEventOfTheWorldsStepPlaysOnTheSame(bool betweenRounds)
    {
        int saves = 0;
        for (int seed = 0; seed < 12; seed++)
        {
            var sim = Busy(seed);
            if (betweenRounds) sim.EnterTurnMode();
            byte[]? file = null;
            int wait = seed * 7;
            void Save(Int3 _) { if (file == null && wait-- <= 0) file = Saved(sim.World); }
            sim.World.Changed += Save;
            for (int i = 0; i < 100 && file == null; i++)
            {
                if (betweenRounds) sim.EndTurn();
                sim.Step();
            }
            sim.World.Changed -= Save;
            if (file == null) continue;
            saves++;
            var again = new Simulation(Loaded(file)) { WeatherArea = sim.WeatherArea, Snowfall = sim.Snowfall };
            again.Structure.Enabled = true;
            while (again.Tick < sim.Tick) again.Step();
            for (int i = 0; i < 60; i++) { sim.Step(); again.Step(); }
            if (again.Tick == sim.Tick) Assert.Equal(Saved(sim.World), Saved(again.World));
            else Assert.Fail($"seed {seed}: tick {sim.Tick} and {again.Tick}");
        }
        Assert.True(saves > 8, $"only {saves} saves");
    }

    [Fact]
    public void ASaveInASystemAfterTheWorldRunsTheOnesBehindIt()
    {
        Simulation Make(World w, List<string> ran, Action<string>? during)
        {
            var s = new Simulation(w);
            foreach (string name in new[] { "a", "b", "c" })
                s.AddSystem(name, StepPhase.AfterWorld, 0, _ => { ran.Add($"{name}{s.Tick}"); during?.Invoke(name); });
            return s;
        }
        var world = Floor();
        byte[]? file = null;
        var ran = new List<string>();
        var sim = Make(world, ran, name => { if (name == "b") file ??= Saved(world); });
        for (int i = 0; i < 6; i++) sim.Step();
        Assert.Equal(new[] { "a6", "b6", "c6" }, ran);
        var ranAgain = new List<string>();
        var loaded = Make(Loaded(file!), ranAgain, null);
        for (int i = 0; i < 6; i++) loaded.Step();
        Assert.Equal(new[] { "c6", "a12", "b12", "c12" }, ranAgain);
    }

    [Fact]
    public void HandlersThatFailCostTheWorldNothing()
    {
        for (int seed = 0; seed < 4; seed++)
        {
            byte[] Play(bool failing)
            {
                var sim = Busy(seed);
                int n = 0;
                void Fail() { if (failing && ++n % 17 == 0) throw new Bug(); }
                sim.World.Changed += _ => Fail();
                sim.Structure.Broken += _ => Fail();
                for (int i = 0; i < 120; i++) Try(sim.Step);
                Assert.True(!failing || n > 100);
                return Saved(sim.World);
            }
            Assert.Equal(Play(false), Play(true));
        }
    }

    [Fact]
    public void ABlastGoesOnIfAHandlerFails()
    {
        int Left(bool failing)
        {
            var w = Floor();
            w.SetSolidBox(new(3, 1, 3), new(9, 3, 3), w.Materials.Id("brick"));
            var sim = new Simulation(w);
            int exploded = 0;
            sim.Structure.Exploded += _ => exploded++;
            if (failing) sim.Structure.Broken += _ => throw new Bug();
            Try(() => sim.Structure.Explode(new(6, 2, 5), 5, 20_000));
            Assert.Equal(1, exploded);
            int left = 0;
            for (int x = 3; x < 10; x++)
                for (int y = 1; y < 4; y++) if (w.IsFullSolid(new(x, y, 3))) left++;
            return left;
        }
        Assert.InRange(Left(false), 0, 15);
        Assert.Equal(Left(false), Left(true));
    }

    [Fact]
    public void HandlersNeverRunInsideOneAnother()
    {
        var w = new World(MaterialTable.CreateDefault());
        const int length = 20_000;
        w.SetSolidBox(new(0, 0, 0), new(length, 0, 0), 1);
        var sim = new Simulation(w);
        ushort sand = w.Materials.Id("sand");
        int inside = 0, deepest = 0, told = 0;
        w.Changed += p =>
        {
            deepest = Math.Max(deepest, ++inside);
            told++;
            if (p.X < length) sim.Materials.Deposit(p.X + 1, 0, 9, sand, 200);
            inside--;
        };
        sim.Materials.Deposit(0, 0, 9, sand, 200);
        Assert.Equal(length + 1, told);
        Assert.Equal(1, deepest);
    }

    [Fact]
    public void PuttingBackWhatIsThereIsNoChange()
    {
        var w = Floor();
        ushort brick = w.Materials.Id("brick");
        Int3 low = new(5, 1, 5), high = new(7, 2, 5);
        w.SetSolidBox(low, high, brick);
        w.SetFace(new(9, 1, 9), Axis.X, brick);
        int told = 0;
        w.Changed += _ => { if (++told < 1000) w.SetSolidBox(low, high, brick); };
        w.SetFace(new(9, 1, 9), Axis.X, brick);
        Assert.Equal(0, told);
        w.SetSolid(new(6, 1, 5), 0);
        Assert.Equal(2, told); // taken out, and put back
        Assert.True(w.IsFullSolid(new(6, 1, 5)));
    }

    [Fact]
    public void AHandlerThatUndoesItsOwnAnswerForEverIsStoppedAndNamed()
    {
        var w = Floor();
        var cell = new Int3(5, 1, 5);
        int told = 0;
        w.Changed += c => { if (++told < 3 * World.MaxAnswers) w.SetSolid(c, w.IsFullSolid(c) ? (ushort)0 : (ushort)1); };
        var x = Assert.Throws<InvalidOperationException>(() => w.SetSolid(cell, 1));
        Assert.Contains("5,1,5", x.Message);
        Assert.InRange(told, 1, World.MaxAnswers + 10);
    }

    [Fact]
    public void AFailureOfTheChangeIsNotHiddenByOneOfAHandler()
    {
        var w = Floor();
        w.Changed += _ => throw new Bug();
        var x = Assert.Throws<AggregateException>(() => w.InOneGo(() =>
        {
            w.SetSolid(new(3, 1, 3), 1);
            throw new InvalidDataException();
        }));
        Assert.Collection(x.InnerExceptions, e => Assert.IsType<InvalidDataException>(e), e => Assert.IsType<Bug>(e));
    }

    [Fact]
    public void NoLevelIsSearchedForAWayToWhereNobodyCanStand()
    {
        var w = Floor();
        var wall = new Int3(12, 1, 12);
        w.SetSolid(wall, 1);
        var sim = new Simulation(w);
        var agent = sim.Spawn("a", new(2, 1, 2));
        var routes = sim.SearchTurnRoutes(agent);
        Assert.True(routes.Search(wall, cells: 1));
        Assert.Null(routes.To(wall));
        Assert.Equal(0, routes.Searched);
        sim.EnterTurnMode();
        Assert.Equal(Reason.Unreachable, sim.OrderMove(agent, wall).Why);
    }

    [Fact]
    public void WhoeverIsLeftOnCrackingIceIsWarned()
    {
        var sim = FireIceYard.Ground(-12);
        var w = sim.World;
        foreach (int x in new[] { 4, 8 })
        {
            w.SetSolid(new(x, 0, 6), 0);
            w.SetFill(new(x, 0, 6), w.Materials.Id("water"), 255);
        }
        while (sim.Ice.LidIn(new(4, 0, 6)) < 20 || sim.Ice.LidIn(new(8, 0, 6)) < 20) FireScenes.Steps(sim, 1);
        sim.Spawn("a", new(4, 1, 6));
        var b = sim.Spawn("b", new(8, 1, 6));
        var c = sim.Spawn("c", new(9, 1, 6));
        sim.Teleport(c, new(8, 1, 6));
        var warned = new List<string>();
        sim.Ice.Cracking += (_, who) =>
        {
            warned.Add(who.Name);
            if (who.Name == "a") sim.Teleport(b, new(12, 1, 12));
        };
        FireScenes.Steps(sim, 2);
        Assert.Equal(new[] { "a", "c" }, warned);
    }

    [Fact]
    public void WhatAnAgentLeavesBehindIsHeardOfWholeAndByAll()
    {
        foreach (var carried in new[] { CarriedThings.PutDown, CarriedThings.Remove })
        {
            var w = Floor();
            var sim = new Simulation(w);
            var porter = sim.Spawn("porter", new(8, 1, 8));
            porter.CarryCapacity = 100;
            for (int i = 0; i < 3; i++) Assert.True(sim.Entities.GiveTo(porter, sim.Entities.Create("coin")));
            var first = new List<int>();
            var second = new List<int>();
            byte[]? file = null;
            void Hear(Entity e) { first.Add(e.Id); file ??= Saved(w); throw new Bug(); }
            if (carried == CarriedThings.PutDown)
            {
                sim.Entities.Moved += Hear;
                sim.Entities.Moved += e => second.Add(e.Id);
            }
            else
            {
                sim.Entities.Removed += Hear;
                sim.Entities.Removed += e => second.Add(e.Id);
            }
            int left = 0;
            sim.AgentLeft += _ => left++;
            Assert.Throws<AggregateException>(() => sim.Despawn(porter, carried));
            Assert.Equal(3, first.Count);
            Assert.Equal(first, second);
            Assert.Equal(1, left);
            Assert.Equal(Saved(w), file);
        }
    }

    [Theory]
    [InlineData("a door that answers itself")]
    [InlineData("a wall that breaks meanwhile")]
    public void WhateverIsUnderWayIsFinishedWhenHandlersAreStopped(string what)
    {
        var w = Walled();
        w.SetFace(new(WallX, 2, 12), Axis.X, w.Materials.Id("brick"));
        var sim = new Simulation(w);
        var door = Door(w);
        int told = 0, wasOn = 0;
        if (what.StartsWith("a door"))
            w.Entities.BlockingChanged += _ => { if (++told < 5 * World.MaxAnswers) door.Set(StateKeys.Open, !door.IsOpen); };
        else
        {
            foreach (var side in new[] { FaceSide.Positive, FaceSide.Negative })
                Assert.NotNull(w.Entities.SpawnOnFace("painting", new(WallX, 2, 12), Axis.X, side));
            w.Entities.Moved += _ => { };
            w.Entities.StateChanged += (e, _) =>
            {
                if (++told < 5 * World.MaxAnswers) e.Set("n", told);
                if (told != World.MaxAnswers) return;
                Assert.True(sim.Structure.Break(Piece.Face(new(WallX, 2, 12), Axis.X)));
                wasOn++;
            };
        }
        var x = Assert.Throws<InvalidOperationException>(() => door.Set(StateKeys.Open, true));
        Assert.Contains("without end", x.Message);
        Assert.InRange(told, World.MaxAnswers / 4, 4 * World.MaxAnswers + 10); // (a door that opens is told of in four cells)
        if (what.StartsWith("a door")) return;
        Assert.Equal(1, wasOn);
        Assert.DoesNotContain(w.Entities.All, e => e.Def.Name == "painting" && e.Placement == EntityPlacement.Face);
    }

    [Theory]
    [InlineData("two cells")]
    [InlineData("a room")]
    [InlineData("temperature")]
    [InlineData("a door and a cell")]
    public void EverybodyHearsAgainAfterHandlersWereStopped(string how)
    {
        var w = Floor();
        ushort brick = w.Materials.Id("brick");
        Int3 a = new(5, 1, 5), b = new(6, 1, 5);
        var door = w.Entities.SpawnOnFace("door", new(9, 1, 9), Axis.X)!;
        bool on = true;
        int n = 0;
        ushort Other(Int3 c) => w.IsFullSolid(c) ? (ushort)0 : brick;
        void Answer(Int3 _)
        {
            if (!on || ++n > 5 * World.MaxAnswers) return;
            switch (how)
            {
                case "two cells": w.SetSolid(a, Other(a)); w.SetSolid(b, Other(b)); break;
                case "a room": w.SetSolidBox(a, new(10, 4, 10), Other(a)); break;
                case "temperature": w.SetTemperature(a, n % 300); w.SetTemperature(b, n % 300); break;
                default: door.Set(StateKeys.Open, !door.IsOpen); w.SetSolid(b, Other(b)); break;
            }
        }
        var heard = new HashSet<Int3>();
        w.Changed += Answer;
        w.TemperatureChanged += Answer;
        w.Changed += c => heard.Add(c);
        w.TemperatureChanged += c => heard.Add(c);
        w.Entities.StateChanged += (_, _) => { };
        w.Entities.BlockingChanged += c => heard.Add(c);

        Assert.Throws<InvalidOperationException>(() => w.SetSolid(new(2, 1, 2), brick));
        Assert.InRange(n, 2, 4 * World.MaxAnswers);
        on = false;
        for (int x = 4; x < 12; x++)
        for (int y = 1; y < 6; y++)
        for (int z = 4; z < 12; z++)
        {
            var c = new Int3(x, y, z);
            heard.Clear();
            w.SetSolid(c, Other(c));
            Assert.Contains(c, heard);
            heard.Clear();
            w.SetSolid(c, 0);
            heard.Clear();
            w.SetTemperature(c, 555);
            Assert.Contains(c, heard);
        }
        heard.Clear();
        door.Set(StateKeys.Open, !door.IsOpen);
        Assert.NotEmpty(heard);
    }

    [Fact]
    public void AChangeMayBeAsLargeAsItLikes()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        int told = 0;
        w.Changed += c =>
        {
            told++;
            if (c.Y == 0) w.SetTemperature(c, 30); // an honest answer here and there
        };
        w.TemperatureChanged += _ => told++;
        const int Size = 512, Height = 20; // more than five million
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, Height - 1, Size - 1), stone);
        Assert.Equal(Size * Size * (Height + 1), told);
        w.SetSolid(new(3, 100, 3), stone);
        Assert.Equal(Size * Size * (Height + 1) + 1, told);
    }

    [Fact]
    public void FailuresAreToldSideBySide()
    {
        var w = Floor();
        w.Changed += _ => throw new Bug();
        w.Changed += _ => throw new FormatException();
        var x = Assert.Throws<AggregateException>(() => w.ChangeAndTell(
            () => w.SetSolid(new(3, 1, 3), 1),
            () => throw new Bug()));
        Assert.Equal(new[] { typeof(Bug), typeof(FormatException), typeof(Bug) }, x.InnerExceptions.Select(e => e.GetType()));
        Assert.StartsWith("Several things failed", x.Message);
    }
}
