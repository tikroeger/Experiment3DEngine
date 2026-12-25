using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Brigade;
using Godot;
using Sim;

// Whole calls played by clicks and keys. The hand that plays them stops time, looks where it is needed, clicks, and lets time go on:
// as a player does.
public partial class BrigadeMain
{
    private readonly HashSet<string> _shotsTaken = new();
    private readonly Dictionary<string, double> _triedAt = new();

    private async Task ShotOnce(string name)
    {
        if (_shotsTaken.Add(name)) await Shot(name);
    }

    /// <summary>Has this not been tried in the last seconds? Then it is now.</summary>
    private bool Again(string what, double seconds = 12)
    {
        if (_triedAt.TryGetValue(what, out double at) && _game.Seconds - at < seconds) return false;
        _triedAt[what] = _game.Seconds;
        return true;
    }

    // The careful bot decides and the mouse and the keys do it: the bot's orders are only written down (BrigadeGame.Dictation), time stops, and
    // the hand looks for the place on the screen where the same order is given.
    private readonly BrigadeBot _head = new(BotStyle.Careful);
    private readonly List<Wish> _wishes = new();
    private int _done, _missed;

    /// <summary>
    /// The first orders one after the other as the list on the screen says, and then a whole call as the careful bot would have it: doors shut, the hatch
    /// open, the hose on the stairs, everybody fetched; with a quick save and load on the way.
    /// </summary>
    private async Task PlayWell()
    {
        _sheets.ShowArrival(_game);
        await Frames(20);
        await Shot("good-1-arrival");
        await Press(Key.Enter);
        if (_sheets.Shown) throw new InvalidOperationException("the sheet did not go away");
        await Shot("good-2-street");
        await Press(Key.H);
        await Shot("good-3-help");
        await Press(Key.Enter);

        // The first orders, all while time stands still.
        if (!_paused || _game.Seconds > 1) throw new InvalidOperationException("time does not wait for the first orders");
        await Press(Key.Key1);
        await Point(new Vector2(800, 500));
        if (!_hud.Next.Contains("Jory: click the brass nozzle", StringComparison.Ordinal) || _hud.Next.Contains("Pell", StringComparison.Ordinal)) throw new InvalidOperationException($"the next order is not shown alone: {_hud.Next}");
        await Point(new Vector2(60, 60));
        await Shot("good-3-orders");
        Advised("Jory: click the brass nozzle", "Press 2 for Pell, then click the red hydrant", "Press 3 for Magda, then press O", "Press 4 for Finn, then click the house");
        await Press(Key.Key2);
        Advised("Press 1 for Jory, then click the brass nozzle", "Pell: click the red hydrant");
        await ChooseByMouse(_game.People[2]);
        await ClickGround(0, _game.NozzleCell);
        if (_game.People[0].Task.Kind != TaskKind.Nozzle) throw new InvalidOperationException("Jory does not go for the nozzle");
        if (!await ClickThing(1, _game.Find("hydrant_1")!, "connect")) throw new InvalidOperationException("the mouse cannot find the hydrant");
        await Press(Key.Key3);
        await Press(Key.O);
        if (_game.People[2].Task.Kind != TaskKind.Hatch) throw new InvalidOperationException("Magda does not go for the hatch");
        await Obey();
        if (!BrigadeAdvice.FirstDone(_game)) throw new InvalidOperationException("the list of first orders is not done with");
        await Press(Key.Space);

        bool saved = false;
        while (!_game.Over && _game.Seconds < BrigadeTrials.LongestSeconds)
        {
            if (!await Until(() => Decide() || !saved && _game.Seconds > 60, 60)) continue;
            await Press(Key.Space);
            await Obey();
            await Press(Key.Space);
            if (_game.Over) break;
            if (_paused) throw new InvalidOperationException("Space does not let time go on");
            if (_game.Find("skylight") is { IsOpen: true } hatch && _shotsTaken.Add("hatch")) { await ShowFloorOf(hatch.Cell); await Shot("good-4-hatch"); }
            if (_game.Spraying && !_game.Outside(_game.NozzleCell) && _shotsTaken.Add("water"))
            {
                await Press(Key.Key1);
                await LookAt(FeetOf(_game.People[0].Agent));
                await Shot("good-5-water");
            }
            if (_game.Crew.FirstOrDefault(c => c.Carrying >= 0) is { } carrier && !_game.Outside(carrier.Cell) && _shotsTaken.Add("carry"))
            {
                await Press(Key.Key1 + carrier.Id);
                await LookAt(FeetOf(carrier.Agent));
                await Shot("good-6-carry");
            }
            if (_game.Residents.FirstOrDefault(p => p.OnlySaid && p.SaidAt != null) is { } said && _shotsTaken.Add("said"))
            {
                await ShowFloorOf(said.SaidAt!.Value);
                await LookAt(new Vector3(said.SaidAt.Value.X, said.SaidAt.Value.Y, said.SaidAt.Value.Z));
                await Shot("good-6-said");
            }
            if (!saved && _game.Seconds > 60)
            {
                saved = true;
                await SaveAndLoad();
            }
        }
        await Frames(10);
        await Shot("good-9-end");
        GD.Print($"{_done} orders given by mouse and keys, {_missed} not");
        if (_game.Result is not { } r || r.Saved * 10 < r.People * 7 || r.CrewLost > 0) throw new InvalidOperationException($"not a good night: {_game.Result}");
        if (_missed * 5 > _done) throw new InvalidOperationException($"{_missed} orders could not be given by hand, {_done} could");
        GD.Print(r);
        await AnotherTry();
    }

    /// <summary>With the mouse on it the box at the top left lists all first orders. It says who has to be chosen, and only as long as they are not.</summary>
    private void Advised(params string[] lines)
    {
        string advice = _hud.Next;
        foreach (string line in lines) if (!advice.Contains(line, StringComparison.Ordinal)) throw new InvalidOperationException($"the list of first orders does not say '{line}': {advice}");
    }

    /// <summary>From the last sheet: the same night again, and it is the same.</summary>
    private async Task AnotherTry()
    {
        var before = _game;
        await Press(Key.R);
        if (_game == before || _game.Over || !_sheets.Shown || _game.Options != before.Options) throw new InvalidOperationException("R did not start the same night again");
    }

    /// <summary>Has the bot something to order? It is asked at most once for a tick.</summary>
    private bool Decide()
    {
        if (_game.Sim.Tick == _askedAt && _askedOf == _game) return _wishes.Count > 0;
        (_askedAt, _askedOf) = (_game.Sim.Tick, _game);
        return Ask();
    }

    private long _askedAt = -1;
    private BrigadeGame? _askedOf;

    private bool Ask()
    {
        _wishes.Clear();
        _game.Dictation = w =>
        {
            if (Needless(w)) return false;
            _wishes.Add(w);
            return true;
        };
        try { _head.Act(_game); }
        finally { _game.Dictation = null; }
        return _wishes.Count > 0;
    }

    /// <summary>What is so already, or was tried a moment ago, needs no hand.</summary>
    private bool Needless(Wish w) => w.Kind switch
    {
        WishKind.Water when w.Task.Target >= 0 => _game.SprayAt is { } now && (now == w.Task.Cell || Apart(now, w.Task.Cell) < 3 && _game.Sim.Fire.Fires.Any(f => !f.Choked && Apart(f.Cell, now) < 3)) || !Again("water", 0.8),
        WishKind.Water => _game.SprayAt == null,
        WishKind.Halt => w.Who!.Way.Count == 0 && w.Who.Task.Kind == TaskKind.None,
        WishKind.ShutDoors => w.Who!.ShutsDoors,
        WishKind.LeaveDoors => !w.Who!.ShutsDoors,
        WishKind.Order => _triedAt.TryGetValue(Named(w), out double at) && _game.Seconds - at < 3,
        _ => false,
    };

    private static string Named(Wish w) => $"{w.Who!.Id} {w.Task}";

    /// <summary>Carries out what is wished, and asks again until nothing more is. Time stands still meanwhile.</summary>
    private async Task Obey()
    {
        Log($"asked at tick {_game.Sim.Tick}, {_wishes.Count} wishes");
        for (int i = 0; i < 12; i++)
        {
            foreach (var wish in _wishes.ToList())
            {
                bool well = await Carry(wish);
                if (well) _done++; else _missed++;
                Log($"{(well ? "did" : "MISSED")} {wish.Kind} {wish.Who?.Name} {wish.Task}");
                if (wish.Kind == WishKind.Order) _triedAt[Named(wish)] = _game.Seconds;
                if (_game.Over) return;
            }
            if (!Ask()) return;
        }
    }

    private static int Apart(Int3 a, Int3 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) + 3 * Math.Abs(a.Y - b.Y);

    /// <summary>One order by mouse or key. True if it was taken as it was meant.</summary>
    private async Task<bool> Carry(Wish wish)
    {
        var who = wish.Who;
        if (who != null) await Press(Key.Key1 + who.Id);
        var task = wish.Task;
        switch (wish.Kind)
        {
            case WishKind.Halt or WishKind.Water when wish.Kind == WishKind.Halt || task.Target < 0:
                await Press(Key.Backspace);
                return who!.Way.Count == 0;
            case WishKind.Water:
                await ClickGround(who!.Id, task.Cell, MouseButton.Right);
                return _game.SprayAt is { } at && Math.Abs(at.X - task.Cell.X) + Math.Abs(at.Z - task.Cell.Z) < 3 && FloorOf(at) == FloorOf(task.Cell);
            case WishKind.ShutDoors or WishKind.LeaveDoors:
                await Press(Key.T);
                return who!.ShutsDoors == (wish.Kind == WishKind.ShutDoors);
            case WishKind.EndCall:
                await Press(Key.Enter);
                await Shot("good-8-question");
                await Press(Key.Enter);
                return _game.Over;
        }
        var thing = task.Kind is TaskKind.Take or TaskKind.Help || task.Target < 0 ? null : _world.Entities.Get(task.Target);
        switch (task.Kind)
        {
            case TaskKind.Go when _game.Outside(task.Cell) && (BrigadeGame.Near(task.Cell, _game.Pump, 2) && !BrigadeGame.Near(who!.Cell, _game.Pump, 2) || !_game.Outside(who!.Cell)): await Press(Key.L); break;
            case TaskKind.Go or TaskKind.Nozzle: await ClickGround(who!.Id, task.Cell); break;
            case TaskKind.Hatch: await Press(Key.O); break;
            case TaskKind.Search: await SearchRoom(who!, _world.Zones[task.Zone]); break;
            case TaskKind.Help: await ClickPerson(who!.Id, _game.People[task.Target]); break;
            case TaskKind.Take:
                // Whoever is only reported, or out of sight again, cannot be clicked on.
                var other = _game.People[task.Target];
                await ShowFloorOf(other.Cell); // nobody inside is seen while the house is shown from the street
                if (_people[other.Id].Visible && await ClickPerson(who!.Id, other) && who.Task.Kind == TaskKind.Take) break;
                if (_game.RoomAt(other.Cell) is { } there) return await SearchRoom(who!, there);
                // On the stairs there is nothing to search: "click there" is to walk up to them, and then they are seen.
                await ClickGround(who!.Id, other.Cell);
                return who.Way.Count > 0;
            case TaskKind.Hydrant: await ClickThing(who!.Id, thing!, "connect"); break;
            case TaskKind.Open: await ClickThing(who!.Id, thing!, "open"); break;
            case TaskKind.Shut: await ClickThing(who!.Id, thing!, "shut"); break;
            case TaskKind.Force or TaskKind.Jump: await Choose(who!, thing!, task.Kind == TaskKind.Jump ? "jump" : _game.IsWindow(thing!) ? "smash" : "break"); break;
            default: return false;
        }
        return who!.Task.Kind == task.Kind || task.Kind == TaskKind.Search && who.Task.Kind != TaskKind.None;
    }

    /// <summary>What a left click does not do at once stands in the menu of the right one.</summary>
    private async Task Choose(Person who, Entity thing, string what)
    {
        if (await ClickThing(who.Id, thing, what)) return;
        if (!await FindThing(thing)) return;
        await Click(_mouse, MouseButton.Right);
        if (!_menu.Visible) return;
        int line = Enumerable.Range(0, _menu.ItemCount).FirstOrDefault(i => !_menu.IsItemDisabled(i) && _menu.GetItemText(i).StartsWith($"{who.Name}: {what}", StringComparison.Ordinal), -1);
        if (line < 0) { _menu.Hide(); return; }
        float high = _menu.Size.Y / (float)_menu.ItemCount;
        await Click(new Vector2(_menu.Position.X + 40, _menu.Position.Y + high * (line + 0.5f)));
        if (_menu.Visible) _menu.Hide();
    }

    private async Task SaveAndLoad()
    {
        await Press(Key.F5);
        double then = _game.Seconds;
        var before = _game;
        await Until(() => false, 1);
        await Press(Key.F9);
        if (_game == before || Math.Abs(_game.Seconds - then) > 0.5 || !_paused) throw new InvalidOperationException($"the quick save did not come back: {then} and {_game.Seconds}");
        await Press(Key.Space);
    }

    /// <summary>The mouse on the floor of a room, and F.</summary>
    private async Task<bool> SearchRoom(Person p, Zone room)
    {
        if (room.Cells().Where(c => c.Y == room.Bounds.Min.Y && Nav.IsStandable(_world, c)).OrderBy(c => c.X + c.Z).ToList() is not { Count: > 0 } floor) return false;
        await Press(Key.Key1 + p.Id);
        await ShowFloorOf(floor[0]);
        for (int i = 0; i < floor.Count; i++)
        {
            // From the middle outwards, until the mouse is on this room and not on a wall before it.
            var cell = floor[(floor.Count / 2 + (i % 2 == 0 ? i / 2 : floor.Count - 1 - i / 2)) % floor.Count];
            var place = new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f);
            await LookAt(place);
            await Point(_camera.UnprojectPosition(place));
            if (_pointer.Cell is { } at && _game.RoomAt(at) == room) break;
        }
        await Press(Key.F);
        return p.Task.Kind == TaskKind.Search;
    }

    /// <summary>All doors open and nobody at the hose, until the house is lost.</summary>
    private async Task PlayToLose()
    {
        _sheets.ShowArrival(_game);
        await Frames(20);
        await Press(Key.Enter);
        await Press(Key.Space);
        // Magda opens every door there is, and nobody shuts one.
        await Press(Key.Key5);
        await Press(Key.T);
        if (_game.Crew.Any(c => c.ShutsDoors)) throw new InvalidOperationException("T did not change what they do with doors");
        string flat = _game.Setup.Burning[0];
        var door = _game.Find(flat[..flat.IndexOf('_')] + "_door")!;
        await ClickThing(2, door, "open");
        await Until(() => door.IsOpen, 40);
        await Shot("lost-1-door");
        await Press(Key.Key3);
        await Press(Key.L);
        double[] at = { 60, 120, 180, 260, 340 };
        for (int i = 0; i < at.Length; i++)
        {
            double until = at[i];
            await Until(() => _game.Seconds >= until, 200);
            await Press(Key.Key3);
            if (i % 2 == 1) await ShowFloorOf(new Int3(17, 1 + 3 * (door.Cell.Y / 3), 10));
            await LookAt(new Vector3(17.5f, 4, 13));
            await Shot($"lost-{i + 2}-at-{until:0}");
        }
        while (!_game.Over && _game.Seconds < 1200) await Frames(1);
        await Frames(10);
        await Shot("lost-9-end");
        if (_game.Result is not { } r || r.Standing > 70 || r.Saved == r.People) throw new InvalidOperationException($"that was not lost: {_game.Result}");
        if (_game.Lesson == "" || !_game.Story.Any(n => n.Bad)) throw new InvalidOperationException("the end does not say why");
        GD.Print(r);
        GD.Print(_game.Lesson);
        await AnotherTry();
    }

    /// <summary>A save from elsewhere (<c>--save=</c>), as after an update of the game: it loads, and the call goes on.</summary>
    private async Task PlayLoad()
    {
        await Frames(20);
        var before = _game;
        await Press(Key.F9);
        if (_game == before || !_paused || _sheets.Shown) throw new InvalidOperationException("the save did not load");
        double then = _game.Seconds;
        GD.Print($"loaded {_game.Call.Name}, night {_game.Options.Seed}, at {then:0.0} s: {_game.Searched.Count} rooms searched, {_game.Residents.Count(p => p.State == PersonState.Safe)} safe, {_game.Sim.Fire.BurningCount} fires, {_game.Standing}% stands");
        await Shot("load-1");
        await Press(Key.Space);
        if (!await Until(() => _game.Seconds > then + 10, 20)) throw new InvalidOperationException("the call does not go on");
        await Shot("load-2");
    }

    /// <summary>
    /// Escape, the menu, its settings and its help, by mouse and by key. The call waits as long as any of them is open, and goes on after.
    /// </summary>
    private async Task ThroughTheMenu()
    {
        if (_paused) throw new InvalidOperationException("time has to run to see whether the menu stops it");
        await Press(Key.Escape);
        if (!_pause.Open) throw new InvalidOperationException("Esc did not open the menu");
        long tick = _game.Sim.Tick;
        await Shot("tour-6-pause");
        await ClickButton("Settings");
        await ClickButton("Back");
        await ClickButton("Help");
        if (_pause.Open || _sheets.On != BrigadeSheets.Page.Help) throw new InvalidOperationException("the menu did not open the help");
        await Frames(20);
        await Press(Key.P); // P puts the help away as well
        await Press(Key.P);
        await Press(Key.H); // as written beside its row
        if (_pause.Open || _sheets.On != BrigadeSheets.Page.Help) throw new InvalidOperationException("H in the menu did not open the help");
        await Press(Key.Escape);
        await Press(Key.Escape);
        if (!_pause.Open) throw new InvalidOperationException("Esc did not open the menu again");
        long passed = _game.Sim.Tick - tick;
        await Press(Key.Escape);
        if (Covered) throw new InvalidOperationException("Esc did not close the menu");
        // Between one page and the next there are a few frames in which the call may go on.
        if (passed > 40) throw new InvalidOperationException($"the call went on behind the menu for {passed} ticks");
        tick = _game.Sim.Tick;
        await Frames(20);
        if (_game.Sim.Tick == tick) throw new InvalidOperationException("the call does not go on after the menu");
    }

    /// <summary>Small and large words: larger ones leave less room, and the panels have to find their places all the same, and so has the longest page.</summary>
    private async Task LargerWords()
    {
        (_tryAdvice, _toldFirst) = (BrigadeAdvice.Longest, true);
        await Shot("tour-8-longest");
        foreach (string size in new[] { "Small", "Large", "Normal" })
        {
            await Press(Key.Escape);
            await ClickButton("Settings");
            await ClickButton(size);
            await ClickButton("Back");
            await Press(Key.Escape);
            if (size == "Normal") break;
            await Press(Key.H);
            await Frames(4);
            GD.Print($"words {size}: picture {_hud.GetViewportRect().Size}, help {_sheets.PageAt.Size}, {string.Join(", ", _hud.Panels().Select(p => $"{p.Name} {p.At}"))}");
            await Press(Key.Escape);
            await Shot($"tour-8-{size.ToLowerInvariant().Replace(' ', '-')}");
        }
        (_tryAdvice, _toldFirst) = (null, false);
    }

    /// <summary>The button "Search" with nothing under the mouse but itself, and then a click on a room; Escape and the right button leave it.</summary>
    private async Task SearchByButton(int who)
    {
        string burning = _game.Setup.Burning[0][..2];
        var room = _world.Zones.All.First(z => z.HasTag("room") && !z.Name.StartsWith(burning, StringComparison.Ordinal) && !_game.Searched.Contains(z.Name));
        await Press(Key.Space);
        await Press(Key.Key1 + who);
        await ShowFloorOf(room.Bounds.Min);
        await ClickAction("Search");
        if (!_seeking) throw new InvalidOperationException("the button did not ask for a room");
        await Press(Key.Escape);
        if (_seeking || _pause.Open) throw new InvalidOperationException("Esc did not leave the choice of a room, and only that");
        await ClickAction("Search");
        await LookAt(new Vector3(room.Bounds.Min.X + 1.5f, room.Bounds.Min.Y, room.Bounds.Min.Z + 1.5f));
        await Point(_camera.UnprojectPosition(new Vector3(room.Bounds.Min.X + 1.5f, room.Bounds.Min.Y + 0.02f, room.Bounds.Min.Z + 1.5f)));
        await Shot("tour-7-search");
        await Click(_mouse);
        if (_seeking || _game.People[who].Task is not { Kind: TaskKind.Search } task || task.Zone != room.Name) throw new InvalidOperationException($"the click did not name {room.Name}: {_game.People[who].Task}");
        await Press(Key.Space);
    }

    /// <summary>As a player finds it: the list of calls, with nothing behind it that could be saved or gone back to.</summary>
    private async Task BeforeAnyCall()
    {
        _standIn = true;
        ShowCalls();
        bool had = HasSave;
        ulong written = had ? FileAccess.GetModifiedTime(_savePath) : 0;
        await Press(Key.Escape);
        if (!_pause.Open) throw new InvalidOperationException("Esc on the list of calls did not open the menu");
        await Press(Key.F5);
        if (_sheets.On != BrigadeSheets.Page.Trouble || HasSave != had || had && FileAccess.GetModifiedTime(_savePath) != written) throw new InvalidOperationException("a call that nobody chose was saved");
        await Press(Key.Enter);
        if (_sheets.On != BrigadeSheets.Page.Calls) throw new InvalidOperationException("the list of calls did not come back");
        await ClickButton("2   Tallow Street 12");
        if (_standIn || _sheets.On != BrigadeSheets.Page.Arrival) throw new InvalidOperationException("the button did not go to the call");
        await Press(Key.Enter);
    }

    /// <summary>What the other scripts leave out: the choice of a call, the menus, crawling, other floors, a damaged save, the walls.</summary>
    private async Task PlayTour()
    {
        await Frames(20);
        await BeforeAnyCall();
        await Press(Key.F8);
        await Shot("tour-1-calls");
        foreach (var (key, call) in new[] { (Key.Key3, "hard"), (Key.Key2, "middle"), (Key.Key1, "easy") })
        {
            if (_sheets.On != BrigadeSheets.Page.Calls) await Press(Key.F8);
            await Press(key);
            if (_game.Options.Call != call || _sheets.On != BrigadeSheets.Page.Arrival) throw new InvalidOperationException($"{key} did not go to the {call} call");
        }
        await ClickButton("Begin");
        if (_sheets.Shown) throw new InvalidOperationException("the button did not put the sheet away");
        await Shot("tour-2-easy");
        await Press(Key.Key4);
        await ShowFloorOf(new Int3(12, 1, 12));
        var door = _game.Find("s1.right_door")!;
        await LookAt(new Vector3(door.Cell.X, door.Cell.Y, door.Cell.Z + 0.5f));
        await Click(_camera.UnprojectPosition(new Vector3(door.Cell.X, door.Cell.Y + 0.4f, door.Cell.Z + 0.5f)), MouseButton.Right);
        if (!_menu.Visible) throw new InvalidOperationException($"a right click opened no menu: thing {PointedThing?.Def.Name}, person {_pointer.Person != null}, cell {_pointer.Cell}, choices {Choices().Count}, floor {ShownFloor}, closed {_closed}, sheet {_sheets.Shown}, over controls {Pointer.OverControls(_layer, _mouse)}");
        await Shot("tour-3-menu");
        await Click(new Vector2(_menu.Position.X + 40, _menu.Position.Y + 16));
        if (_game.People[3].Task.Kind != TaskKind.Open) throw new InvalidOperationException("the menu gave no order");
        await Press(Key.C);
        if (!_game.People[3].Crawls) throw new InvalidOperationException("C does not make them crawl");
        await Press(Key.Space);
        await Until(() => door.IsOpen, 40);
        await Press(Key.B);
        await Shot("tour-4-crawl");
        await Press(Key.B);
        await Press(Key.R);
        await Shot("tour-5-upstairs");
        await ThroughTheMenu();
        await LargerWords();
        await SearchByButton(3);
        await Press(Key.F5);
        using (var file = FileAccess.Open(_savePath, FileAccess.ModeFlags.ReadWrite))
        {
            file.Seek(file.GetLength() / 2);
            file.StoreBuffer(new byte[64]);
        }
        var before = _game;
        await Press(Key.F9);
        if (_game != before) throw new InvalidOperationException("a damaged save took the place of the game");
        await Press(Key.F8);
        await Press(Key.Escape);
        if (_sheets.Shown || _game != before) throw new InvalidOperationException("Esc did not go back to the call");
    }
}
