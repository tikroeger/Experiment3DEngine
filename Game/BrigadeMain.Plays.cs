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

    private static bool Idle(Person p) => p.OnFeet && p.Task.Kind == TaskKind.None && p.Way.Count == 0 && p.Busy == 0;
    private bool HandsFull(Person p) => p.Carrying >= 0 || _game.Residents.Any(r => r.Leader == p.Id);

    /// <summary>Doors shut, the hatch open, the hose on the stairs, everybody fetched; with a quick save and load on the way.</summary>
    private async Task PlayWell()
    {
        _sheets.ShowArrival(_game);
        await Frames(20);
        await Shot("good-1-arrival");
        await Click(new Vector2(800, 900));
        if (_sheets.Shown) throw new InvalidOperationException("the sheet did not go away");
        await Shot("good-2-street");
        await Press(Key.H);
        await Shot("good-3-help");
        await Click(new Vector2(800, 900));

        // The first orders, all while time stands still.
        if (!_paused || _game.Seconds > 1) throw new InvalidOperationException("time does not wait for the first orders");
        await ClickGround(0, _game.NozzleCell);
        if (_game.People[0].Task.Kind != TaskKind.Nozzle) throw new InvalidOperationException("Jory does not go for the nozzle");
        if (!await ClickThing(1, _game.Find("hydrant_1")!, "connect")) throw new InvalidOperationException("the mouse cannot find the hydrant");
        await Press(Key.Key3);
        await Press(Key.O);
        if (_game.People[2].Task.Kind != TaskKind.Hatch) throw new InvalidOperationException("Magda does not go for the hatch");
        await Manage();
        await Press(Key.Space);

        bool saved = false;
        for (int round = 0; round < 400 && !_game.Over; round++)
        {
            await Until(() => _game.Crew.Any(Wants), 6);
            if (_game.Over) break;
            await Press(Key.Space);
            await Manage();
            await Press(Key.Space);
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
            if (!saved && _game.Seconds > 60)
            {
                saved = true;
                await SaveAndLoad();
            }
            if (AllFetched() && _game.Standing > 0)
            {
                foreach (var p in _game.Crew.Where(c => c.OnFeet).ToList()) { await Press(Key.Key1 + p.Id); await Press(Key.L); }
                await Until(() => _game.CanEnd, 60);
                await Shot("good-7-outside");
                await Press(Key.Enter);
                await Shot("good-8-question");
                await Press(Key.Enter);
            }
        }
        await Frames(10);
        await Shot("good-9-end");
        if (_game.Result is not { } r || r.Saved * 10 < r.People * 7 || r.CrewLost > 0) throw new InvalidOperationException($"not a good night: {_game.Result}");
        await Press(Key.R);
        if (_game.Over || !_sheets.Shown) throw new InvalidOperationException("R did not start again");

        bool AllFetched() => _game.Residents.All(r => r.Out || !r.Found && !r.Reported) && _world.Zones.All.Where(z => z.HasTag("room")).All(z => _game.Searched.Contains(z.Name) || GivenUp(z));
        bool Wants(Person p) => Idle(p) && (p.Id > 1 || !_game.Spraying && Again("idle hose", 3));
    }

    private bool GivenUp(Zone room) => _triedAt.Keys.Count(k => k.StartsWith(room.Name + "#", StringComparison.Ordinal)) >= 4;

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

    /// <summary>Gives everybody who stands about something to do, by clicks. Time stands still meanwhile.</summary>
    private async Task Manage()
    {
        foreach (var p in _game.Crew.Where(Idle).ToList())
        {
            if (_game.Breath(p) < 45 && _game.Mask(p) == 0 && !_game.Outside(p.Cell) || HandsFull(p))
            {
                await Press(Key.Key1 + p.Id);
                await Press(Key.L);
                continue;
            }
            if (p.Id == 0) await ManageHose(p);
            else if (p.Id == 1) await ManageHelper();
            else if (!_game.Outside(p.Cell) || _game.Breath(p) > 90) await ManageSearcher(p);
        }
    }

    private async Task ManageHelper()
    {
        if (_game.Holder is { } holder && _game.Helper == null && Again("help", 4)) await ClickPerson(1, holder);
    }

    /// <summary>To where one can see it burn, and water on it.</summary>
    private async Task ManageHose(Person p)
    {
        if (_game.Holder == null) { await ClickGround(0, _game.NozzleCell); return; }
        if (_game.Holder != p) return;
        var burning = _game.Sim.Fire.Fires.Where(f => !f.Choked).Select(f => f.Cell).Distinct().ToList();
        var near = burning.Where(f => _game.Stream(p.Cell, f, _game.SprayReach).Arrives).OrderBy(f => Apart(f, p.Cell)).ToList();
        if (near.Count > 0 && !_game.Outside(p.Cell))
        {
            await ClickGround(0, near[0], MouseButton.Right);
            if (_game.SprayAt == null) _game.Spray(near[0]);
            return;
        }
        if (!Again("hose", 3)) return;
        if (_game.FindWay(p, c => !_game.Outside(c) && _game.DangerAt(c) is { Hot: < 120, Flames: 0 } && burning.Any(f => Apart(f, c) < 7 && _game.Stream(c, f, _game.SprayReach).Arrives)) is { Count: > 0 } way)
            await ClickGround(0, way[^1]);
        else if (_game.Setup.Burning.Select(b => _game.Find(b[..b.IndexOf('_')] + "_door")).FirstOrDefault(d => d is { IsOpen: false }) is { } door) await ClickThing(0, door, "open");
    }

    private static int Apart(Int3 a, Int3 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) + 3 * Math.Abs(a.Y - b.Y);

    private async Task ManageSearcher(Person p)
    {
        foreach (var r in _game.Residents.Where(r => !r.Out && (r.Found || r.Reported) && r.State != PersonState.Carried && r.Leader < 0).OrderBy(r => Apart(r.Cell, p.Cell)).ToList())
        {
            if (_game.Crew.Any(c => c.Task.Kind == TaskKind.Take && c.Task.Target == r.Id) || !Again($"take {r.Id} {p.Id}", 8)) continue;
            // Whoever is only reported cannot be clicked on: they are looked for.
            bool visible = _people[r.Id].Visible || r.SeenAt >= 0;
            if (visible && await ClickPerson(p.Id, r) && !Idle(p)) return;
            if (_game.RoomAt(r.Cell) is { } there && await SearchRoom(p, there)) return;
        }
        var rooms = _world.Zones.All.Where(z => z.HasTag("room") && !_game.Searched.Contains(z.Name) && _game.Crew.All(c => c.Task.Zone != z.Name) && !_game.Setup.Burning.Contains(z.Name))
            .OrderByDescending(z => _game.Setup.Words.Any(w => w.Count > 0 && z.Name.StartsWith(w.Flat, StringComparison.Ordinal))).ThenByDescending(z => z.Bounds.Min.Y).ThenBy(z => z.Name, StringComparer.Ordinal).ToList();
        foreach (var room in rooms.Where(z => Again($"{z.Name}#{(int)_game.Seconds / 15}", 15)).Take(3))
        {
            if (await SearchRoom(p, room)) return;
            var door = _game.Find(room.Name[..room.Name.IndexOf('_')] + "_door");
            if (door is { IsLocked: true } && await ClickThing(p.Id, door, "break")) return;
        }
        if (!_game.Outside(p.Cell)) await Press(Key.L);
    }

    /// <summary>The mouse on the floor of a room, and F.</summary>
    private async Task<bool> SearchRoom(Person p, Zone room)
    {
        if (room.Cells().Where(c => c.Y == room.Bounds.Min.Y && Nav.IsStandable(_world, c)).OrderBy(c => c.X + c.Z).ToList() is not { Count: > 0 } floor) return false;
        await Press(Key.Key1 + p.Id);
        var cell = floor[floor.Count / 2];
        await ShowFloorOf(cell);
        var place = new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f);
        await LookAt(place);
        await Point(_camera.UnprojectPosition(place));
        await Press(Key.F);
        return p.Task.Kind == TaskKind.Search;
    }

    /// <summary>All doors open and nobody at the hose, until the house is lost.</summary>
    private async Task PlayToLose()
    {
        _sheets.ShowArrival(_game);
        await Frames(20);
        await Click(new Vector2(800, 900));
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
        if (_game.Result is not { } r || r.Standing > 65) throw new InvalidOperationException($"the house still stands: {_game.Result}");
    }

    /// <summary>What the other scripts leave out: the choice of a call, the menu, crawling, other floors, a damaged save, the walls.</summary>
    private async Task PlayTour()
    {
        await Frames(20);
        await Press(Key.F8);
        await Shot("tour-1-calls");
        await Press(Key.Key1);
        if (_game.Options.Call != "easy") throw new InvalidOperationException("1 did not choose the easy call");
        await Click(new Vector2(800, 900));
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
