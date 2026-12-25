using Sim;

namespace Sim.Tests;

/// <summary>What views read from fire and ice: what is charred, which ice has changed, what is cracking. And ice frozen and thawed by command.</summary>
public class FireIceViewTests
{
    private static readonly Int3 Pool = new(6, 0, 6);

    /// <summary>Stone with a pool two cells deep and 3 × 3 wide around <see cref="Pool"/>, its top cells holding 200 units.</summary>
    private static Simulation Pond(int ambient)
    {
        var sim = FireIceYard.Ground(ambient);
        var w = sim.World;
        for (int z = 5; z <= 7; z++)
        for (int x = 5; x <= 7; x++)
        for (int y = -1; y <= 0; y++)
        {
            w.SetSolid(new(x, y, z), 0);
            w.SetFill(new(x, y, z), w.Materials.Id("water"), y == 0 ? (byte)200 : (byte)255);
        }
        return sim;
    }

    private static (string, int) Fill(Simulation sim, Int3 c) => (sim.World.Materials[sim.World.GetFill(c).Mat].Name, sim.World.GetFill(c).Amt);

    // ---- fire ----

    [Fact]
    public void WhatIsCharredIsListedAlsoAfterALoad()
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        ushort wood = w.Materials.Id("wood");
        FireTarget post = FireTarget.Block(new(3, 1, 3)), burning = FireTarget.Block(new(12, 1, 3)), replaced = FireTarget.Block(new(3, 1, 12));
        var wall = FireTarget.Face(new(12, 1, 12), Axis.X);
        foreach (var t in new[] { post, burning, replaced }) w.SetSolid(t.Cell, wood);
        w.SetFace(wall.Cell, Axis.X, wood);
        w.SetFill(new(8, 1, 13), w.Materials.Id("coal"), 90);
        var chair = w.Entities.Spawn("chair", new(8, 1, 8))!;
        var carried = w.Entities.Spawn("chair", new(8, 1, 3))!;
        Assert.Empty(sim.Fire.Charred);

        var all = new[] { post, burning, replaced, wall, FireTarget.Fill(new(8, 1, 13)), FireTarget.Of(chair), FireTarget.Of(carried) };
        foreach (var t in all) Assert.True(sim.Fire.Ignite(t));
        FireScenes.Steps(sim, 40);
        Assert.Empty(sim.Fire.Charred); // all of it still burns
        int gone = sim.Fire.BurntOf(FireTarget.Of(carried));
        foreach (var t in all)
            if (t != burning) Assert.True(sim.Fire.Extinguish(t));
        w.SetSolid(replaced.Cell, w.Materials.Id("stone"));
        w.Entities.Unplace(carried);

        var charred = sim.Fire.Charred;
        Assert.Equal(new[] { post, wall, FireTarget.Of(chair), FireTarget.Of(carried) }, charred.Select(c => c.Target));
        foreach (var c in charred) Assert.Equal(c.Target.EntityId == carried.Id ? gone : sim.Fire.BurntOf(c.Target), c.Burnt);
        Assert.All(charred, c => Assert.True(c.Burnt > 0));

        byte[] file = FireIceYard.Saved(sim);
        var copy = FireIceYard.Loaded(file);
        Assert.Equal(charred, copy.Fire.Charred);
        Assert.Equal(file, FireIceYard.Saved(copy)); // asking has changed nothing
        FireScenes.Steps(copy, FireSim.DampSteps);
        Assert.True(copy.Fire.Ignite(post));
        copy.World.Entities.Remove(copy.World.Entities.Get(chair.Id)!);
        Assert.Equal(new[] { wall, FireTarget.Of(carried) }, copy.Fire.Charred.Select(c => c.Target));
    }

    // ---- ice ----

    /// <summary>A view that looks only where <see cref="IceSim.ChangedSince"/> sends it, and at everything where that does not know.</summary>
    private sealed class Mirror(Simulation sim)
    {
        private readonly Dictionary<Int3, (int Lid, int Sheet)> _shown = new();
        private readonly HashSet<Int3> _changed = new();
        private long _seen = -1;
        public int Whole, Parts;

        public void Look()
        {
            _changed.Clear();
            if (sim.Ice.ChangedSince(_seen, _changed)) Parts += _changed.Count;
            else
            {
                Whole++;
                _shown.Clear();
                foreach (var ice in sim.Ice.Cells) _changed.Add(ice.Cell);
            }
            _seen = sim.Ice.Version;
            foreach (var c in _changed)
                if ((sim.Ice.LidIn(c), sim.Ice.SheetIn(c)) is var now && now != (0, 0)) _shown[c] = now;
                else _shown.Remove(c);
        }

        public void Check()
        {
            Assert.Equal(sim.Ice.Cells.Select(c => c.Cell).ToHashSet(), _shown.Keys.ToHashSet());
            foreach (var ice in sim.Ice.Cells) Assert.Equal(ice.Units, ice.Form == IceForm.Lid ? _shown[ice.Cell].Lid : _shown[ice.Cell].Sheet);
        }
    }

    [Fact]
    public void AViewThatLooksOnlyAtChangedIceHasAllOfIt()
    {
        var sim = Pond(-9);
        var w = sim.World;
        for (int x = 2; x < 14; x++) w.SetFill(new(x, 1, 11), w.Materials.Id("water"), 14); // becomes sheets
        var view = new Mirror(sim);
        byte[] file = Array.Empty<byte>();
        for (int i = 0; i < 400; i++)
        {
            if (i == 100) file = FireIceYard.Saved(sim);
            if (i == 200) w.AmbientTemperature = 9;
            if (i == 330) FireIceYard.Load(sim, file);
            FireScenes.Steps(sim, 1);
            if (i % 3 != 0) continue;
            view.Look();
            view.Check();
        }
        Assert.Equal(2, view.Whole); // at first, and after the load
        Assert.True(view.Parts > 200);
    }

    [Fact]
    public void WhatChangedIsKnownForSoManyChangesAndNotAcrossALoad()
    {
        var sim = Pond(-5);
        var cells = new List<Int3>();
        Assert.False(sim.Ice.ChangedSince(-1, cells));
        Assert.False(sim.Ice.ChangedSince(sim.Ice.Version + 1, cells));
        long start = sim.Ice.Version;
        Assert.True(sim.Ice.ChangedSince(start, cells));
        Assert.Empty(cells);

        Assert.Equal(10, sim.Ice.Freeze(Pool, 10));
        Assert.True(sim.Ice.ChangedSince(start, cells));
        Assert.Equal(new[] { Pool }, cells);
        while (sim.Ice.Version < start + IceSim.MaxChanges)
        {
            sim.Ice.Freeze(Pool, 1);
            if (sim.Ice.Version < start + IceSim.MaxChanges) sim.Ice.Thaw(Pool, 1);
        }
        cells.Clear();
        Assert.True(sim.Ice.ChangedSince(start, cells));
        Assert.Equal(IceSim.MaxChanges, cells.Count);
        sim.Ice.Freeze(Pool, 1);
        cells.Clear();
        Assert.False(sim.Ice.ChangedSince(start, cells));
        Assert.True(sim.Ice.ChangedSince(start + 1, cells));

        long before = sim.Ice.Version;
        FireIceYard.Load(sim, FireIceYard.Saved(sim));
        cells.Clear();
        Assert.False(sim.Ice.ChangedSince(before, cells));
        Assert.Empty(cells);
        Assert.True(sim.Ice.ChangedSince(sim.Ice.Version, cells));
    }

    [Fact]
    public void AskingWhereNothingHasChangedAllocatesNothing()
    {
        var sim = Pond(0); // neither freezes nor thaws
        sim.Ice.Freeze(Pool, 100);
        FireScenes.Steps(sim, 50);
        Assert.Equal(100, sim.Ice.LidIn(Pool));
        Assert.Equal(0, sim.Ice.AwakeCount);
        var cells = new HashSet<Int3>();
        long seen = sim.Ice.Version;
        int found = 0;
        void Ask()
        {
            for (int i = 0; i < 1000; i++)
            {
                if (!sim.Ice.ChangedSince(seen, cells)) found++;
                found += sim.Ice.Cracks.Count + sim.Fire.Charred.Count;
            }
        }
        Ask();
        Assert.Equal(0, Allocations.Of(Ask));
        Assert.Equal(0, found + cells.Count);
    }

    [Fact]
    public void ALoadedGameSaysWhatIsCrackingUnderWhom()
    {
        var sim = Pond(-5);
        while (sim.Ice.LidIn(Pool) < 20) FireScenes.Steps(sim, 1);
        Assert.Empty(sim.Ice.Cracks);
        var a = sim.Spawn("a", Pool + Int3.Up);
        sim.Spawn("b", Pool + Int3.Up);
        FireScenes.Steps(sim, 4);
        Assert.Equal(new[] { new IceCrack(Pool, 4, a) }, sim.Ice.Cracks);

        byte[] file = FireIceYard.Saved(sim);
        var copy = FireIceYard.Loaded(file);
        int told = 0, broke = 0;
        copy.Ice.Cracking += (_, _) => told++;
        copy.Ice.Broke += (_, _) => broke++;
        var crack = Assert.Single(copy.Ice.Cracks);
        Assert.Equal((Pool, 4, "a"), (crack.Cell, crack.Steps, crack.On.Name));
        Assert.Equal(file, FireIceYard.Saved(copy));
        FireScenes.Steps(copy, IceSim.CrackSteps - 4 - 1);
        Assert.Equal(IceSim.CrackSteps - 1, Assert.Single(copy.Ice.Cracks).Steps);
        Assert.Equal((0, 0), (told, broke));
        FireScenes.Steps(copy, 1);
        Assert.Equal((0, 1), (told, broke));
        Assert.Empty(copy.Ice.Cracks);

        // Whoever else stands there counts when the first has left, and with nobody on it the ice holds.
        sim.TakeOut(a);
        Assert.Equal("b", Assert.Single(sim.Ice.Cracks).On.Name);
        sim.TakeOut(sim.Agents[1]);
        Assert.Empty(sim.Ice.Cracks);
    }

    [Fact]
    public void IceFrozenThickerIsNotCrackingAnyMore()
    {
        var sim = Pond(-5);
        while (sim.Ice.LidIn(Pool) < 20) FireScenes.Steps(sim, 1);
        sim.Spawn("a", Pool + Int3.Up);
        FireScenes.Steps(sim, 3);
        Assert.Single(sim.Ice.Cracks);
        sim.Ice.Freeze(Pool, 5);
        Assert.Single(sim.Ice.Cracks); // still too thin
        sim.Ice.Freeze(Pool, 60);
        Assert.Empty(sim.Ice.Cracks); // at once, not only from the next step of the world on
        // Thawed thin again, it is too much for it again.
        sim.Ice.Thaw(Pool, sim.Ice.LidIn(Pool) - 20);
        Assert.Single(sim.Ice.Cracks);
        FireScenes.Steps(sim, IceSim.CrackSteps);
        Assert.Equal(0, sim.Ice.LidIn(Pool));
    }

    // ---- by command ----

    [Fact]
    public void FreezingByCommandDoesWhatFrostDoesAndThawingTurnsItBack()
    {
        var sim = Pond(0);
        var w = sim.World;
        long all = IceTests.AllWater(sim);
        var below = Pool + Int3.Down;
        var told = new List<Int3>();
        w.Changed += told.Add;

        Assert.Equal(0, sim.Ice.Freeze(below, 50)); // from the top down
        Assert.False(w.IceCarries(Pool + Int3.Up));
        Assert.Equal(70, sim.Ice.Freeze(Pool, 70));
        Assert.Equal(70, sim.Ice.LidIn(Pool));
        Assert.True(w.IceCarries(Pool + Int3.Up));
        Assert.Equal(("water", 200), Fill(sim, Pool));
        Assert.Empty(told); // a lid is not a change of a cell
        Assert.Equal(130, sim.Ice.Freeze(Pool, 1000)); // what is too much is not used
        Assert.Equal(("ice", 200), Fill(sim, Pool));
        Assert.Equal(new[] { Pool }, told);
        Assert.Equal(0, sim.Ice.Freeze(Pool, 10));
        Assert.Equal(255, sim.Ice.Freeze(below, 255)); // now its turn has come
        Assert.Equal(all, IceTests.AllWater(sim));
        Assert.Equal(455, sim.Ice.UnitsFrozen);

        Assert.Equal(60, sim.Ice.Thaw(Pool, 60));
        Assert.Equal((("water", 200), 140), (Fill(sim, Pool), sim.Ice.LidIn(Pool)));
        Assert.Equal(140, sim.Ice.Thaw(Pool, int.MaxValue));
        Assert.Equal(0, sim.Ice.Thaw(Pool, 5));
        Assert.Equal(255, sim.Ice.Thaw(below, 255));
        Assert.Equal((455L, 455L), (sim.Ice.UnitsFrozen, sim.Ice.UnitsThawed));
        Assert.Equal(all, IceTests.AllWater(sim));
        Assert.Null(w.Ice);

        // Nothing there that freezes, nothing asked for, nowhere.
        w.SetFill(new(2, 1, 2), w.Materials.Id("snow"), 100);
        w.SetFill(new(3, 1, 3), w.Materials.Id("oil"), 100);
        foreach (var c in new Int3[] { new(2, 1, 2), new(3, 1, 3), new(9, 1, 9), new(9, 0, 9), new(int.MaxValue, 0, 0), new(0, int.MinValue, 0) })
            Assert.Equal((0, 0), (sim.Ice.Freeze(c, 10), sim.Ice.Thaw(c, 10)));
        Assert.Equal((0, 0, 0), (sim.Ice.Freeze(Pool, 0), sim.Ice.Freeze(Pool, -5), sim.Ice.Thaw(Pool, -5)));
    }

    [Fact]
    public void AFilmFrozenByCommandIsASheetAndItsWaterNeedsRoomToThaw()
    {
        var sim = FireIceYard.Ground(0);
        var w = sim.World;
        ushort water = w.Materials.Id("water"), sand = w.Materials.Id("sand");
        var c = new Int3(6, 1, 6);
        w.SetFill(c, water, 20);
        Assert.Equal(20, sim.Ice.Freeze(c, 20));
        Assert.Equal((20, 0), (sim.Ice.SheetIn(c), w.GetFill(c).Amt));
        w.SetFill(c, water, 10); // more water on it, freezing onto it
        Assert.Equal(10, sim.Ice.Freeze(c, 99));
        Assert.Equal(30, sim.Ice.SheetIn(c));
        Assert.Equal(12, sim.Ice.Thaw(c, 12));
        Assert.Equal((18, 12), (sim.Ice.SheetIn(c), w.GetFill(c).Amt));
        Assert.Equal(18, sim.Ice.Thaw(c, 99));
        Assert.Equal(30, IceTests.AllWater(sim));

        // Under sand, with a wall on all sides but one: out there, and nowhere if that is shut too.
        Assert.Equal(30, sim.Ice.Freeze(c, 30));
        w.SetFill(c, sand, 255);
        w.SetFill(c + Int3.Up, sand, 255);
        foreach (var n in new Int3[] { new(5, 1, 6), new(6, 1, 5), new(6, 1, 7) }) w.SetSolid(n, w.Materials.Id("stone"));
        var open = new Int3(7, 1, 6);
        Assert.Equal(5, sim.Ice.Thaw(c, 5));
        Assert.Equal(("water", 5), Fill(sim, open));
        w.SetSolid(open, w.Materials.Id("stone"));
        Assert.Equal(0, sim.Ice.Thaw(c, 5));
        Assert.Equal(25, sim.Ice.SheetIn(c));
    }

    [Fact]
    public void IceMadeInTheWarmThawsAgainAndTurnModeStopsThat()
    {
        var sim = Pond(8);
        long all = IceTests.AllWater(sim);
        FireScenes.Steps(sim, 30);
        Assert.Equal(0, sim.Ice.AwakeCount);
        sim.Spawn("a", new(2, 1, 2));
        sim.EnterTurnMode();
        for (int i = 0; i < 50; i++) sim.Step();
        Assert.Equal(90, sim.Ice.Freeze(Pool, 90)); // at once
        Assert.Equal(90, sim.Ice.LidIn(Pool));
        for (int i = 0; i < 200; i++) sim.Step(); // somebody's turn: no time passes
        Assert.Equal(90, sim.Ice.LidIn(Pool));
        sim.LeaveTurnMode();
        FireScenes.Steps(sim, 40);
        Assert.InRange(sim.Ice.LidIn(Pool), 70, 89);
        FireScenes.Steps(sim, 600);
        Assert.Equal((0, 0), (sim.Ice.LidIn(Pool), sim.Ice.AwakeCount));
        Assert.Equal(all, IceTests.AllWater(sim));
    }

    /// <summary>From a handler in the middle of the ice's own events, and while a change is held back; a save made right there goes on the same.</summary>
    [Fact]
    public void AHandlerAndAHeldChangeMayFreezeAndThaw()
    {
        var sim = Pond(-5);
        var w = sim.World;
        while (sim.Ice.LidIn(Pool) < 20) FireScenes.Steps(sim, 1);
        long all = IceTests.AllWater(sim);
        var side = new Int3(5, 0, 5);
        byte[]? file = null;
        int cracks = 0, whole = 0;
        w.Changed += c =>
        {
            Assert.True(w.IsWhole);
            Assert.Equal(all, IceTests.AllWater(sim));
            if (c == Pool) whole++;
        };
        sim.Ice.Broke += (_, _) => Assert.Fail("it was made to hold");
        sim.Ice.Cracking += (c, _) =>
        {
            cracks++;
            Assert.True(sim.Ice.Freeze(c, 60) == 60); // the wizard makes it hold
            Assert.True(sim.Ice.Thaw(side, 7) == 7);
            Assert.Equal(all, IceTests.AllWater(sim));
            file = FireIceYard.Saved(sim);
        };
        sim.Spawn("a", Pool + Int3.Up);
        FireScenes.Steps(sim, 1);
        Assert.Equal(1, cracks);
        var copy = FireIceYard.Loaded(file!);
        Assert.Equal(file, FireIceYard.Saved(copy));
        // The step the save was made in is over for both.
        while (sim.Tick % Simulation.MaterialInterval != 0) sim.Step();
        while (copy.Tick < sim.Tick) copy.Step();
        FireScenes.Steps(sim, 30);
        FireScenes.Steps(copy, 30);
        Assert.Equal(1, cracks);
        Assert.Equal(FireIceYard.Saved(sim), FireIceYard.Saved(copy));

        w.BeginChange();
        int froze = sim.Ice.Freeze(Pool, 255);
        Assert.True(froze > 0);
        Assert.Equal(("ice", 200), Fill(sim, Pool));
        Assert.Equal(10, sim.Ice.Thaw(Pool, 10));
        Assert.Equal(0, whole);
        w.EndChange();
        Assert.Equal(1, whole); // told once, when all of it was done
    }
}
