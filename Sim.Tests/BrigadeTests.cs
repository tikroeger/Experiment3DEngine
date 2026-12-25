using Brigade;
using Sim;

namespace Sim.Tests;

/// <summary>"Hold the Stairs": the houses, the rules one by one, and whole calls played by bots.</summary>
public class BrigadeTests
{
    /// <summary>A house in which nothing burns: for everything that is not about fire, and quick to make.</summary>
    private static BrigadeGame Quiet(string call = "easy", ulong seed = 1) => new(new BrigadeOptions { Call = call, Seed = seed, Fire = false });

    private static Person Jory(BrigadeGame g) => g.People[0];
    private static Person Pell(BrigadeGame g) => g.People[1];
    private static Person Magda(BrigadeGame g) => g.People[2];
    private static Person Finn(BrigadeGame g) => g.People[3];

    private static bool RunUntil(BrigadeGame game, Func<bool> done, double seconds = 60)
    {
        for (int i = 0; i < seconds * 60 && !done(); i++) game.Step();
        return done();
    }

    private static void Put(BrigadeGame game, Person who, Int3 cell) => game.Sim.Teleport(who.Agent, cell);

    /// <summary>Fills a room with smoke, from the floor to the ceiling.</summary>
    private static void Smoke(BrigadeGame game, string zone, byte amount)
    {
        foreach (var c in game.World.Zones[zone].Cells()) game.World.SetGas(c, game.World.Materials.Id("smoke"), amount);
    }

    private static bool Idle(Person p) => p.Task.Kind == TaskKind.None && p.Way.Count == 0 && !p.Agent.Moving;

    [Theory]
    [InlineData("easy")]
    [InlineData("middle")]
    [InlineData("hard")]
    public void EveryRoomOfEveryHouseCanBeReachedAndLeft(string call)
    {
        var game = Quiet(call);
        var finn = Finn(game);
        Assert.Equal(game.Call.Storeys * 6, game.World.Zones.All.Count(z => z.HasTag("room")));
        foreach (var room in game.World.Zones.All.Where(z => z.HasTag("room")))
        {
            var way = game.FindWay(finn, room.Contains, null, throughLocks: true);
            Assert.True(way is { Count: > 0 }, $"no way to {room.Name}");
        }
        Assert.All(game.Residents, r => Assert.NotNull(game.FindWay(r, game.Outside, null, throughLocks: true)));
        Assert.NotNull(game.Find("skylight"));
        Assert.NotNull(game.Find("hydrant_1"));
    }

    [Fact]
    public void TheSeedDecidesWhoIsHomeAndWhereItBurns()
    {
        static string Night(ulong seed)
        {
            var book = CallBook.Load();
            var dice = new Sim.Rules.RulesKit(new Simulation(new World(BrigadeDefs.Materials(), BrigadeDefs.Entities())), seed).Chance.Stream("setup");
            var s = CallSetup.Draw(book.Find("middle"), book, dice);
            return string.Join("|", s.Burning.Concat(s.People.Select(p => p.ToString())).Concat(s.Words.Select(w => w.Text)).Concat(s.OpenDoors).Concat(s.LockedDoors));
        }
        Assert.Equal(Night(4), Night(4));
        Assert.Equal(20, Enumerable.Range(0, 20).Select(i => Night((ulong)i)).Distinct().Count());
    }

    [Fact]
    public void SomebodyAsleepIsWokenAndLedOut()
    {
        var game = Quiet("middle", 3);
        var who = game.Residents.First(r => r.State == PersonState.Asleep && r.Kind != PersonKind.Child);
        foreach (var e in game.World.Entities.All.Where(game.IsDoor)) e.Set(StateKeys.Locked, false);
        Assert.True(game.Take(Finn(game), who).IsNone);
        Assert.True(RunUntil(game, () => who.State == PersonState.Safe, 90), $"{who.State} at {who.Cell}");
        Assert.True(game.Outside(who.Cell));
    }

    [Fact]
    public void ChildrenAreCarriedAndOnlyOneAtATime()
    {
        BrigadeGame? game = null;
        for (ulong seed = 0; seed < 30 && game == null; seed++)
            if (CallHasChildren(seed)) game = Quiet("middle", seed);
        Assert.NotNull(game);
        foreach (var e in game.World.Entities.All.Where(game.IsDoor)) e.Set(StateKeys.Locked, false);
        var children = game.Residents.Where(r => r.Kind == PersonKind.Child).Take(2).ToList();
        Assert.True(game.Take(Magda(game), children[0]).IsNone);
        Assert.True(RunUntil(game, () => children[0].State == PersonState.Carried));
        Assert.Equal(children[0].Id, Magda(game).Carrying);
        Assert.False(game.Take(Magda(game), children[1]).IsNone);
        Assert.False(game.TakeNozzle(Magda(game)).IsNone);
        Assert.True(RunUntil(game, () => children[0].State == PersonState.Safe));
        Assert.Equal(-1, Magda(game).Carrying);

        static bool CallHasChildren(ulong seed) => Quiet("middle", seed).Residents.Count(r => r.Kind == PersonKind.Child && r.State == PersonState.Asleep) >= 2;
    }

    [Fact]
    public void DoorsAreShutBehindUnlessToldOtherwise()
    {
        var game = Quiet();
        var door = game.Find("s1.right_door")!;
        var inside = game.World.Zones["s1.right_front"].Cells().First(c => Nav.IsStandable(game.World, c) && c.X > door.Cell.X + 2);
        Assert.True(game.Go(Finn(game), inside).IsNone);
        Assert.True(RunUntil(game, () => door.IsOpen));
        Assert.True(RunUntil(game, () => Idle(Finn(game))));
        Assert.False(door.IsOpen);
        game.SetShutsDoors(Finn(game), false);
        Assert.True(game.GoOut(Finn(game)).IsNone);
        Assert.True(RunUntil(game, () => Idle(Finn(game))));
        Assert.True(door.IsOpen);
    }

    [Fact]
    public void AHotDoorIsToldAndNotOpenedUntilTheOrderIsGivenAgain()
    {
        var game = Quiet();
        var door = game.Find("s1.right_door")!;
        foreach (var c in game.World.Zones["s1.right_front"].Cells()) game.World.SetTemperature(c, 200);
        var room = game.World.Zones["s1.right_front"];
        Assert.True(game.Search(Magda(game), room).IsNone);
        Assert.True(RunUntil(game, () => game.Notices.Any(n => n.Text.Contains("HOT"))));
        for (int i = 0; i < 60; i++) game.Step();
        Assert.False(door.IsOpen);
        Assert.Equal("hot", door.Get(BrigadeKeys.Felt).AsText);
        foreach (var c in room.Cells()) game.World.SetTemperature(c, 90);
        Assert.True(game.Search(Magda(game), room).IsNone);
        Assert.True(RunUntil(game, () => door.IsOpen));
    }

    [Fact]
    public void MagdaBreaksALockThatStopsTheOthers()
    {
        var game = Quiet();
        var door = game.Find("s2.left_door")!;
        door.Set(StateKeys.Locked, true);
        var room = game.World.Zones["s2.left_front"];
        Assert.Contains("locked", game.Search(Finn(game), room).Text);
        Assert.True(game.Search(Magda(game), room).IsNone);
        Assert.True(RunUntil(game, () => game.Searched.Contains(room.Name)));
        Assert.True(door.IsOpen);
        Assert.False(game.CanShut(door).IsNone); // broken
    }

    [Fact]
    public void TheHoseHasALengthAndKeepsDoorsOpen()
    {
        var game = Quiet("middle");
        foreach (var e in game.World.Entities.All.Where(game.IsDoor)) e.Set(StateKeys.Locked, false);
        Assert.True(game.TakeNozzle(Jory(game)).IsNone);
        Assert.True(RunUntil(game, () => game.Holder == Jory(game)));
        var room = game.World.Zones["s1.left_front"];
        Assert.True(game.Go(Jory(game), room.Cells().First(c => Nav.IsStandable(game.World, c) && c.X == room.Bounds.Min.X + 3)).IsNone);
        Assert.True(RunUntil(game, () => Idle(Jory(game))));
        Assert.True(room.Contains(game.NozzleCell));
        Assert.InRange(game.HoseUsed, 8, game.Call.Hose);
        Assert.Contains("hose", game.CanShut(game.Find("s1.left_door")!).Text);
        Assert.True(game.Find("s1.left_door")!.IsOpen);

        // To the far end of the street it does not reach.
        Assert.True(game.Go(Jory(game), game.World.Zones["yard"].Cells().First(c => Nav.IsStandable(game.World, c))).IsNone);
        RunUntil(game, () => Idle(Jory(game)), 120);
        Assert.True(game.HoseUsed <= game.Call.Hose);
    }

    [Fact]
    public void WaterPutsOutAFireAndTheTankRunsDry()
    {
        var game = Quiet();
        var table = game.World.Entities.All.First(e => e.Def.Burn != null && !e.Def.FaceMounted && game.World.Zones["s1.right_front"].Contains(e.Cell));
        Assert.True(game.TakeNozzle(Jory(game)).IsNone);
        Assert.True(RunUntil(game, () => game.Holder == Jory(game)));
        var stand = game.FindWay(Jory(game), c => game.World.Zones["s1.right_front"].Contains(c) && game.Stream(c, table.Cell, game.SprayReach).Arrives);
        Assert.True(game.Go(Jory(game), stand![^1]).IsNone);
        Assert.True(RunUntil(game, () => Idle(Jory(game))));
        Assert.True(game.Sim.Fire.Ignite(table));
        Assert.True(game.Spray(table.Cell).IsNone);
        Assert.True(RunUntil(game, () => !game.Sim.Fire.IsBurning(table), 10));
        Assert.True(game.PutOut > 0);
        Assert.True(RunUntil(game, () => game.Tank < 0.2, game.Call.Tank * 2));
        Assert.True(RunUntil(game, () => !game.Spraying, 2));
        Assert.True(game.Connect(Pell(game)).IsNone);
        Assert.True(RunUntil(game, () => game.OnHydrant));
        Assert.True(game.Spray(table.Cell).IsNone);
        Assert.True(RunUntil(game, () => game.Spraying, 1));
    }

    [Fact]
    public void SmokeTakesTheBreathOfTheOneWithoutAMask()
    {
        var game = Quiet();
        Put(game, Magda(game), new Int3(13, 1, 13));
        Put(game, Finn(game), new Int3(14, 1, 13));
        for (int i = 0; i < 60 * 12; i++)
        {
            if (i % 6 == 0) Smoke(game, "s1.left_front", 200);
            game.Step();
        }
        Assert.InRange(game.Breath(Magda(game)), 30, 85);
        Assert.Equal(100, game.Breath(Finn(game)));
        Assert.InRange(game.Mask(Finn(game)), 70, 84);
        Assert.False(game.Sees(Magda(game), new Int3(10, 1, 13)));
        Assert.True(game.Sees(Magda(game), new Int3(14, 1, 13)));
    }

    [Fact]
    public void WhoeverHasNoFloorAnyMoreFallsAndLosesTheNozzle()
    {
        var game = Quiet();
        var jory = Jory(game);
        Assert.True(game.TakeNozzle(jory).IsNone);
        Assert.True(RunUntil(game, () => game.Holder == jory));
        Assert.True(game.Go(jory, new Int3(17, 4, 12)).IsNone);
        Assert.True(RunUntil(game, () => Idle(jory)));
        int before = game.Health(jory);
        game.Sim.Structure.Break(Piece.Face(jory.Cell, Axis.Y));
        Assert.True(RunUntil(game, () => jory.Cell.Y == 1 && !game.Sim.Falls.IsFalling(jory.Agent), 3)); // in the cell below first, on the floor a little later
        Assert.InRange(before - game.Health(jory), 15, 40);
        Assert.Null(game.Holder);
    }

    [Fact]
    public void ABurntStepIsLeaptOver()
    {
        var game = Quiet();
        var finn = Finn(game);
        Put(game, finn, new Int3(17, 4, 12));
        foreach (var c in game.World.Zones["s1.stairwell"].Cells())
            if (c.Y == 1 && game.World.GetSolid(c) != MaterialTable.Air) game.World.SetSolid(c, MaterialTable.Air);
        Assert.True(game.GoOut(finn).IsNone);
        Assert.True(RunUntil(game, () => game.Outside(finn.Cell)), $"{finn.Name} is still at {finn.Cell}");
        Assert.Contains(game.Notices, n => n.Text.Contains("leaps"));
    }

    [Fact]
    public void AShutDoorKeepsTheStairsClearAndTheHatchLetsTheSmokeOut()
    {
        int shut = TopLanding(open: false, hatch: false), open = TopLanding(open: true, hatch: false), vented = TopLanding(open: true, hatch: true);
        Assert.True(open > 80 && shut * 3 < open && vented * 2 < open, $"smoke on the top landing: shut {shut}, open {open}, open and vented {vented}");

        static int TopLanding(bool open, bool hatch)
        {
            var game = new BrigadeGame(new BrigadeOptions { Call = "middle", Seed = 0, Residents = false });
            string flat = game.Setup.Burning[0][..game.Setup.Burning[0].IndexOf('_')];
            if (open) game.Find(flat + "_door")!.Set(StateKeys.Open, true);
            if (hatch) game.Find("skylight")!.Set(StateKeys.Open, true);
            for (int i = 0; i < 60 * 60; i++) game.Step();
            var top = game.World.Zones[$"s{game.Call.Storeys}.stairwell"];
            return (int)top.Cells().Where(c => c.Y == top.Bounds.Min.Y).Average(c => game.DangerAt(c).Smoke);
        }
    }

    [Fact]
    public void WaterFromTheStairsPutsOutADoorThatBurnsOnTheFarSide()
    {
        var game = Quiet();
        var jory = Jory(game);
        var door = game.Find("s1.right_door")!;
        Assert.True(game.TakeNozzle(jory).IsNone);
        Assert.True(RunUntil(game, () => game.Holder == jory));
        var room = game.World.Zones["s1.right_front"];
        var stand = game.FindWay(jory, c => game.World.Zones["s1.stairwell"].Contains(c) && game.Stream(c, new FaceRef(door.Cell, door.Axis).Opposite, game.SprayReach).Arrives);
        Assert.True(game.Go(jory, stand![^1]).IsNone);
        Assert.True(RunUntil(game, () => Idle(jory)));
        var face = new FaceRef(door.Cell, door.Axis);
        var inside = room.Contains(face.Cell) ? face.Cell : face.Opposite;
        Assert.True(game.Sim.Fire.Ignite(FireTarget.Of(door), inside));
        for (int i = 0; i < 60; i++) game.Step();
        Assert.True(game.Sim.Fire.IsBurning(door));
        Assert.Equal(0, game.DangerAt(jory.Cell).Flames);
        Assert.False(door.IsOpen);
        Assert.True(game.Spray(inside == face.Cell ? face.Opposite : face.Cell).IsNone);
        Assert.True(RunUntil(game, () => !game.Sim.Fire.IsBurning(door), 10));
    }

    [Fact]
    public void WhateverIsRefusedSaysWhy()
    {
        var dice = new Random(5);
        var game = new BrigadeGame(new BrigadeOptions { Call = "middle", Seed = 9 });
        var things = game.World.Entities.All.Select(e => e.Id).Append(9999).ToArray();
        var zones = game.World.Zones.All.Where(z => z.HasTag("room")).ToArray();
        int refused = 0;
        for (int i = 0; i < 1500; i++)
        {
            var kind = (TaskKind)(1 + dice.Next((int)TaskKind.Help));
            int target = kind switch { TaskKind.Take or TaskKind.Help => dice.Next(game.People.Count), TaskKind.Cut => dice.Next(3), _ => things[dice.Next(things.Length)] };
            var zone = zones[dice.Next(zones.Length)];
            var cell = kind == TaskKind.Hatch ? game.Find("skylight")?.Cell ?? zone.Bounds.Min : target >= 0 && game.World.Entities.Get(target) is { } e && kind != TaskKind.Take ? e.Cell : zone.Bounds.Min;
            var why = game.Order(game.People[dice.Next(5)], new(kind, cell, target, zone.Name));
            if (!why.IsNone) { refused++; Assert.False(string.IsNullOrWhiteSpace(why.Text), $"{kind} was refused without a word"); }
            for (int t = 0; t < 20 && !game.Over; t++) game.Step();
        }
        Assert.True(refused > 100, $"only {refused} refused");
    }

    [Fact]
    public void WhatIsDictatedIsOnlyWrittenDown()
    {
        var game = Quiet("middle");
        var wishes = new List<Wish>();
        game.Dictation = w => { wishes.Add(w); return true; };
        Assert.True(game.TakeNozzle(Jory(game)).IsNone);
        Assert.True(game.WishTaken);
        Assert.False(game.HelpWithHose(Pell(game)).IsNone); // still refused as always: nobody has it
        game.SetShutsDoors(Magda(game), false);
        game.Dictation = null;
        Assert.Equal(new[] { WishKind.Order, WishKind.LeaveDoors }, wishes.Select(w => w.Kind));
        Assert.Equal(TaskKind.Nozzle, wishes[0].Task.Kind);
        Assert.Equal(TaskKind.None, Jory(game).Task.Kind);
        Assert.True(Magda(game).ShutsDoors);
        Assert.True(game.TakeNozzle(Jory(game)).IsNone);
        Assert.Equal(TaskKind.Nozzle, Jory(game).Task.Kind);
    }

    [Theory]
    [InlineData("easy")]
    [InlineData("middle")]
    [InlineData("hard")]
    public void EveryCallCanBeWonAndLostAndTheEndSaysWhy(string call)
    {
        bool won = false, lost = false;
        for (ulong seed = 0; seed < 12 && !won; seed++)
        {
            var good = BrigadeTrials.Run(call, seed, BotStyle.Careful, out var game);
            won = good.Saved == good.People && good.CrewLost == 0;
            Assert.Contains(game.Story, n => n.Text.Contains("hatch"));
            Assert.All(game.Story, n => Assert.InRange(game.SecondsOf(n), -1, good.Seconds + 1));
        }
        for (ulong seed = 0; seed < 12 && !lost; seed++)
        {
            var bad = BrigadeTrials.Run(call, seed, BotStyle.Nothing, out var game);
            lost = bad.Saved * 2 < bad.People;
            if (bad.Saved == bad.People) continue;
            Assert.NotEqual("", game.Lesson);
            Assert.All(game.Residents.Where(r => r.State == PersonState.Dead), r =>
            {
                Assert.NotEqual(HarmKind.None, r.HarmedBy);
                Assert.Contains(game.Story, n => n.Bad && n.Text.StartsWith(r.FullName + " died"));
            });
        }
        Assert.True(won && lost, $"{call}: won {won}, lost {lost}");
    }

    [Fact]
    public void TheCallCanBeEndedOnlyWithTheCrewOutside()
    {
        var game = Quiet();
        Put(game, Finn(game), new Int3(17, 1, 12));
        Assert.False(game.EndCall());
        Assert.True(game.GoOut(Finn(game)).IsNone);
        Assert.True(RunUntil(game, () => game.CanEnd));
        Assert.True(game.EndCall());
        Assert.True(game.Over);
        Assert.False(game.Go(Finn(game), new Int3(17, 1, 12)).IsNone);
    }

    [Theory]
    [InlineData(0, "A night to be proud of")]
    [InlineData(1, "Everybody but one of us")]
    [InlineData(2, "Everybody but two of us")]
    [InlineData(3, "Everybody but three of us")]
    public void TheTitleCountsTheDeadOfTheCrew(int dead, string title)
    {
        var game = Quiet();
        foreach (var r in game.Residents.ToList()) r.State = PersonState.Safe;
        foreach (var c in game.Crew.Take(dead).ToList()) c.State = PersonState.Dead;
        Assert.True(game.EndCall());
        Assert.Equal(title, game.Result!.Title);
        Assert.Equal(dead, game.Result.CrewLost);
    }

    [Fact]
    public void NobodyIsMissingWhenAllOfWhomTheNeighboursSpokeAreAccountedFor()
    {
        // A night on which the neighbours are sure of somebody in a flat where nobody is at home.
        var game = Enumerable.Range(0, 60).Select(i => Quiet("middle", (ulong)i)).First(g => g.Setup.Words.Any(w => w.Count > 0 && g.Residents.All(r => r.Flat != w.Flat)));
        string empty = game.Setup.Words.First(w => w.Count > 0 && game.Residents.All(r => r.Flat != w.Flat)).Flat;
        foreach (var e in game.World.Entities.All.Where(game.IsDoor)) e.Set(StateKeys.Locked, false);
        Assert.False(game.NobodyMissing);
        foreach (var r in game.Residents.ToList()) { r.State = PersonState.Up; Put(game, r, game.Pump); }
        Assert.True(RunUntil(game, () => game.Residents.All(r => r.State == PersonState.Safe), 5));
        Assert.Empty(game.StillInside);
        Assert.False(game.NobodyMissing);
        int before = game.RoomsToSearch;
        foreach (var room in game.World.Zones.All.Where(z => z.Name.StartsWith(empty + "_")).ToList())
        {
            Assert.False(game.NobodyMissing);
            Assert.True(game.Search(Finn(game), room).IsNone);
            Assert.True(RunUntil(game, () => game.Searched.Contains(room.Name)), room.Name);
        }
        Assert.True(game.NobodyMissing);
        Assert.Equal(before - 3, game.RoomsToSearch);
    }

    [Fact]
    public void WhoIsOnlyReportedCountsAsInsideUntilSomebodyHasSeenThem()
    {
        var game = Quiet("middle", 3);
        var who = game.Residents.First();
        Assert.DoesNotContain(who, game.StillInside);
        who.Reported = true;
        Assert.Contains(who, game.StillInside);
        who.State = PersonState.Dead; // which nobody can know
        Assert.Contains(who, game.StillInside);
        who.Found = true;
        Assert.DoesNotContain(who, game.StillInside);
    }

    [Fact]
    public void WhoIsOnlyReportedIsShownWhereTheyWereSaidToBe()
    {
        // Two of one flat; one comes out by themselves and tells of the other, who then goes to another room.
        var game = Enumerable.Range(0, 60).Select(i => Quiet("middle", (ulong)i)).First(g => g.Residents.GroupBy(r => r.Flat).Any(f => f.Count() > 1));
        var home = game.Residents.GroupBy(r => r.Flat).First(f => f.Count() > 1).ToList();
        Person tells = home[0], other = home[1];
        foreach (var r in game.Residents.ToList()) r.State = PersonState.Asleep;
        Zone Room(string name) => game.World.Zones[$"{other.Flat}_{name}"];
        Int3 Floor(Zone room) => room.Cells().Last(c => c.Y == room.Bounds.Min.Y && Nav.IsStandable(game.World, c));
        Put(game, other, Floor(Room("front")));
        tells.State = PersonState.Up;
        Put(game, tells, game.Pump);
        Assert.True(RunUntil(game, () => other.Reported, 5));
        Assert.True(other.OnlySaid);
        Assert.True(Room("front").Contains(other.SaidAt!.Value));
        var said = other.SaidAt;
        Put(game, other, Floor(Room("bedroom")));
        for (int i = 0; i < 30; i++) game.Step();
        Assert.Equal(said, other.SaidAt);

        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        Assert.Equal(said, BrigadeGame.Open(file).People[other.Id].SaidAt);

        // The room is searched and they are not in it: then it is no longer said.
        foreach (var e in game.World.Entities.All.Where(game.IsDoor)) { e.Set(StateKeys.Locked, false); e.Set(StateKeys.Open, false); }
        Assert.True(game.Search(Finn(game), Room("front")).IsNone);
        Assert.True(RunUntil(game, () => game.Searched.Contains(Room("front").Name)));
        if (!other.Found) Assert.Null(other.SaidAt);
        Assert.True(game.Search(Finn(game), Room("bedroom")).IsNone);
        Assert.True(RunUntil(game, () => other.Found));
        Assert.False(other.OnlySaid);
    }

    [Fact]
    public void WhoIsSentToWhereAMateStandsGoesBesideThem()
    {
        var game = Quiet();
        Person jory = Jory(game), pell = Pell(game);
        var room = game.World.Zones["s1.right_front"];
        foreach (var e in game.World.Entities.All.Where(game.IsDoor)) e.Set(StateKeys.Locked, false);
        // In every corner of the room, also where a wall or a door is next to it.
        foreach (var cell in room.Cells().Where(c => c.Y == room.Bounds.Min.Y && Nav.IsStandable(game.World, c)).Where((_, i) => i % 5 == 0).ToList())
        {
            Put(game, pell, cell);
            Put(game, jory, game.Pump);
            Assert.Equal(pell, game.WhoStandsAt(jory, cell));
            Assert.True(game.Go(jory, cell).IsNone);
            Assert.True(RunUntil(game, () => Idle(jory)));
            Assert.NotEqual(cell, jory.Cell);
            Assert.True(BrigadeGame.Near(jory.Cell, cell, 1), $"{jory.Cell} is not beside {cell}");
            Assert.True(room.Contains(jory.Cell));
            // Once more, and there is no better place: that is said.
            var why = game.Go(jory, cell);
            Assert.False(why.IsNone);
            Assert.Contains("Pell", why.Text);
        }
        // All four to one place: four places.
        foreach (var c in game.Crew.ToList()) Assert.True(game.Go(c, room.Bounds.Min + new Int3(2, 0, 2)).IsNone || Idle(c));
        Assert.True(RunUntil(game, () => game.Crew.All(Idle)));
        Assert.Equal(4, game.Crew.Select(c => c.Cell).Distinct().Count());
        foreach (var c in game.Crew.ToList()) Assert.True(game.GoOut(c).IsNone);
        Assert.True(RunUntil(game, () => game.Crew.All(Idle)));
        Assert.Equal(4, game.Crew.Select(c => c.Cell).Distinct().Count());
        Assert.All(game.Crew, c => Assert.True(BrigadeGame.Near(c.Cell, game.Pump, 2)));
    }

    [Fact]
    public void ACarefulBotSavesMoreThanOneThatDoesNothing()
    {
        var nothing = BrigadeTrials.Run("easy", 2, BotStyle.Nothing, out _);
        var careful = BrigadeTrials.Run("easy", 2, BotStyle.Careful, out var game);
        Assert.True(game.Over);
        Assert.True(careful.Saved >= nothing.Saved && careful.Points > nothing.Points, $"{careful} against {nothing}");
        Assert.Equal(0, careful.CrewLost);
    }
}
