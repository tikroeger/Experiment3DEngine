using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;
using Tide;

// `-- --play=screen`: what clicks and keys do that are meant for the writing on the screen and not for the house, and what is said.
public partial class TideMain
{
    private static void Must(bool so, string what)
    {
        if (!so) throw new InvalidOperationException(what);
        GD.Print($"ok: {what}");
    }

    private async Task CheckTheScreen()
    {
        string path = ProjectSettings.GlobalizePath(_savePath);
        if (File.Exists(path)) File.Delete(path);
        string heard = "";
        _hud.Heard += text => heard = text;
        var size = GetViewport().GetVisibleRect().Size;
        Vector2 card = _hud.MiddleOfCard(1), goals = new(60, 30);

        _hud.ShowIntro();
        await Frames(5);
        Must(_hud.SheetSize.Y < size.Y - 20 && _hud.SheetSize.X < size.X - 20, $"the first page fits on the screen: {_hud.SheetSize} of {size}");
        await Click(card);
        Must(_hud.SheetShown && _selected.Count == 3, "a click on a card behind a sheet does nothing");
        await ClickButton("Begin");
        Must(!_hud.SheetShown, "the button of the first page begins");
        await CheckTheMenu();
        await Press(Key.H);
        await Frames(3);
        Must(_hud.SheetSize.Y < size.Y - 20 && _hud.SheetSize.X < size.X - 20, $"the help fits on the screen: {_hud.SheetSize} of {size}");
        await Press(Key.F9);
        Must(_hud.SheetShown && _hud.SheetText.Contains("no quick save"), "F9 without a file says so on the sheet");
        File.WriteAllText(path, "no save at all");
        await Press(Key.F9);
        Must(_hud.SheetText.Contains("damaged") && !_hud.SheetText.Contains("no quick save"), "F9 with a broken file says so on the sheet, in place of the line before");
        await Click(card);
        Must(_hud.SheetShown && _selected.Count == 3, "a click on a card behind the help chooses nobody");
        await Press(Key.Enter);
        Must(!_hud.SheetShown, "Enter closes the help");
        await Click(card);
        Must(_selected.SetEquals([1]), "a click on the card chooses Berit");
        await Press(Key.Key4);

        await Frames(60);
        foreach (var (what, at) in new[] { ("goals", goals), ("gauge", _hud.MiddleOfFloor(2)) })
        {
            await Click(at);
            Must(Idle(), $"a click on the {what} sends nobody anywhere");
        }
        Must(_shownFloor == 2, "a click on a floor of the small house shows that floor");
        await ClickAction("Marks");
        Must(Idle() && _allMarks, "a click on a button of the bar does what it says and sends nobody anywhere");
        await ClickAction("Marks");
        await Press(Key.Space);
        Must(_shownFloor == 1 && !_allMarks, "Space goes back to the floor of whoever is chosen");
        await ClickAction("Notebook");
        await Frames(3);
        Must(_book.Visible, "the button opens the notebook");
        await ClickButton("Close");
        Must(!_book.Visible && Idle(), "and its own button closes it");
        await CheckTheLongest(size);

        await Press(Key.F5);
        Must(new FileInfo(path).Length > 1000 && !File.Exists(path + ".new"), "F5 writes the file and leaves nothing beside it");
        await ClickGround(new Int3(20, 4, 12));
        await Until("everybody in the hall", Idle, 30);
        // Shut by one of three who are chosen, and nobody walks through it afterwards.
        await ClickGround(new Int3(20, 4, 20));
        await Until("everybody down the hall", Idle, 30);
        var cellar = _game.Find("cellar_door");
        if (!cellar.IsOpen)
        {
            await Together(cellar, VerbNames.Open);
            await ClickGround(new Int3(20, 4, 20));
            await Until("everybody down the hall again", Idle, 30);
        }
        await Press(Key.M); // an open door has a sign only if all signs are asked for
        await Together(cellar, VerbNames.Close);
        await Press(Key.M);
        double shut = _game.Seconds;
        await Until("ten seconds", () => _game.Seconds > shut + 10, 20);
        Must(!cellar.IsOpen, "a door that is shut with all three chosen stays shut");
        var ines = _game.Party[0];
        await Press(Key.Key4);
        for (int i = 0; i < 2; i++)
        {
            await Press(Key.L);
            await Until("the lantern", Idle, 10);
        }
        Must(_game.Party.Take(2).All(m => _game.LampOf(m)!.IsOn) && heard.Contains("Choose one"), "L with all three chosen lights the second lantern and puts none out");
        await ClickGround(new Int3(18, 4, 15));
        await Until("everybody in the cellar", () => Idle() && _game.Party.All(m => m.Agent.Cell.Y < 4), 40);
        Must(_beacon == null, "the mark goes once they are in the cellar");
        // Somebody sent to search, whose light goes out on the way.
        var chest = _world.Entities.All.Where(e => e.Get(TideKeys.Search).AsBool && e.Cell.Y < 4 && Offer(e) is { Action: { Possible: true, Verb: TideVerbs.Search } }).OrderByDescending(e => Far(ines, e)).First();
        var (who, search) = Offer(chest)!.Value;
        heard = "";
        Do(who, search);
        foreach (var lamp in _world.Entities.All.Where(e => e.Get(TideKeys.Oil).AsNumber > 0 && e.IsOn).ToList()) lamp.Set(StateKeys.On, false);
        // In the evening's own time: how far somebody walks in so many frames depends on the computer.
        double sent = _game.Seconds;
        for (int i = 0; !heard.Contains("too dark") && _game.Seconds < sent + 20; i++)
        {
            if (i == 900) GD.Print($"after 900 frames and {_game.Seconds - sent:0.0} s {who.First} {(who.Agent.Moving ? "is still walking" : "stands still")}");
            await Frames(1);
        }
        Must(heard.StartsWith(who.First + ": ") && heard.Contains("too dark"), $"an order that fails on arrival says why: \"{heard}\"");

        // Two of the three chosen are terrified: L still puts out nothing.
        await Press(Key.Key4);
        _game.LampOf(ines)!.Set(StateKeys.On, true);
        foreach (var lost in _game.Party.Skip(1)) _game.Rules.Stats.Set(_game.Rules.Stats.Get(Sim.Rules.RuleOwner.Of(lost.Agent), "nerve"), 0);
        await Press(Key.L);
        Must(_game.Able.Count() == 1 && _selected.Count == 3 && ines.Agent.InteractTarget == null && _game.LampOf(ines)!.IsOn, "L does not put out the only lantern when the others chosen are terrified");

        // Emlyn goes down: a click on the card sends somebody to help.
        var emlyn = _game.Party[2];
        for (int i = 0; i < 6; i++) _game.Wound(emlyn, 1, "Emlyn falls.");
        await Frames(10);
        await Click(_hud.MiddleOfCard(2));
        Must(emlyn.State == MemberState.Down && _game.Party.Any(m => m.Agent.Job != null), "a click on the card of somebody who is down sends help");
        // Impatient: the next click does not begin it anew, and the red line does not ask for one.
        var help = _game.HelperOf(emlyn)?.Agent.Job;
        await Click(_hud.MiddleOfCard(2));
        await Press(Key.Key3);
        Must(help != null && _game.HelperOf(emlyn)?.Agent.Job == help, "more clicks on the card leave the help alone");
        Must(_game.Emergency() is { } line && line.EndsWith("is helping") && !line.Contains("click"), "the red line says who is helping");

        await Press(Key.F9);
        Must(heard == "Loaded." && _hud.MessageText == "Loaded.", "after a load only that is on the screen");
        Must(_beacon != null, "the mark is back in the save from before the cellar");
        var before = _game;
        await Until("a second", () => _game.Seconds >= 1.5, 5);
        await Press(Key.F8);
        Must(_game == before && _pause.AsksToRestart, "F8 once only asks");
        await Press(Key.F8);
        Must(_game != before && _hud.SheetShown, "F8 twice starts another evening");
        Must(_layer.GetChildren().Select(c => c.GetType()).SequenceEqual([typeof(HeistMarks), typeof(TideHud), typeof(TurnHud), typeof(TideNotebook)]), "the turn strip lies over the rest in the second evening as well");
    }

    /// <summary>Escape, the menu, its settings and its help, by mouse and by the keys written in it. The evening waits all the while.</summary>
    private async Task CheckTheMenu()
    {
        await Until("a moment of the evening", () => _game.Seconds > 0.5, 5);
        double before = _game.Seconds;
        await Press(Key.Escape);
        Must(_pause.Open, "Escape opens the menu");
        await Shot("screen-menu");
        await Frames(60);
        Must(_game.Seconds <= before + 0.2, "the evening stands still behind the menu");
        await ClickButton("Settings");
        await Shot("screen-settings");
        await ClickButton("Back");
        Must(_pause.Open, "Back in the settings leads to the menu");
        await ClickButton("Help");
        Must(_hud.SheetShown && !_pause.Open, "Help in the menu shows the help");
        await Press(Key.Escape);
        Must(!_hud.SheetShown && !_pause.Open, "Escape closes the help");
        await Press(Key.P);
        Must(_pause.Open, "P pauses");
        await Press(Key.H);
        Must(_hud.SheetShown && !_pause.Open, "H in the menu shows the help, as is written there");
        await Press(Key.Escape);
        await Press(Key.Escape);
        await Press(Key.Escape);
        Must(!Paused, "Escape closes the menu again");
        Must(_game.Seconds <= before + 0.5, "and hardly any time has passed");
    }

    /// <summary>The longest that can be said, in all places at once: nothing may lie over anything else, and the notebook must hold ten clues of any evening.</summary>
    private async Task CheckTheLongest(Vector2 size)
    {
        _hud.ShowDraw(new TideCheck(_game.Party[2], Hurdle.Learning, 5, 4, 88, "undertow", 0, false));
        _hud.Say(string.Join(" ", Enumerable.Repeat("The ground floor goes next. Unless the doors hold, chapel, winter garden and library are cut off.", 3)));
        await Frames(20);
        var panels = _hud.Panels().ToList();
        foreach (var (name, at) in panels)
        {
            if (at.Position.X < 0 || at.Position.Y < 0 || at.End.X > size.X || at.End.Y > size.Y) throw new InvalidOperationException($"the {name} leaves the screen: {at}");
            foreach (var (other, there) in panels)
                if (other != name && at.Intersects(there)) throw new InvalidOperationException($"the {name} {at} lies over the {other} {there}");
        }
        Must(panels.Count == 9, $"nothing lies over anything else: {string.Join(", ", panels.Select(p => p.Name))}");
        float most = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            // Every clue of that evening, as it would stand on the left page.
            var book = new TideNotebookProbe(new TideGame(new TideOptions { Seed = seed }));
            most = Math.Max(most, await book.Measure(this));
        }
        GD.Print($"the fullest left page takes {most:P0} of its height");
        Must(most <= 1, "ten clues of any of forty evenings fit on the left page");
        _hud.Forget();
    }

    /// <summary>A notebook in which every clue is known, for its size.</summary>
    private sealed class TideNotebookProbe
    {
        private readonly TideNotebook _book;

        public TideNotebookProbe(TideGame game)
        {
            foreach (var clue in game.World.Entities.All.Where(e => e.Def.Name == TideDefs.Clue)) clue.Set(TideKeys.Known, true);
            _book = TideNotebook.Create(game);
        }

        public async Task<float> Measure(TideMain scene)
        {
            scene._pause.AddChild(_book);
            _book.Open();
            await scene.Frames(3);
            var (need, room) = _book.Lines;
            _book.QueueFree();
            return need / room;
        }
    }

    /// <summary>Goes on from the save given with --save, or rather from a copy: this script writes one of its own afterwards.</summary>
    private async Task GoOnFromSave()
    {
        string given = ProjectSettings.GlobalizePath(_savePath), copy = ProjectSettings.GlobalizePath("user://tide-load-script.save");
        File.Copy(given, copy, overwrite: true);
        _savePath = copy;
        string heard = "";
        _hud.Heard += text => heard = text;
        await Press(Key.F9);
        Must(heard == "Loaded.", $"the save loads: \"{heard}\"");
        double at = _game.Seconds;
        int known = _game.Known.Count();
        GD.Print($"loaded: evening {_game.Seed}, {at:0.0} s, {known} clues ({string.Join("; ", _game.Known.Select(c => c.Title))}); {Party()}");
        Must(at > 1 && known > 0, "it is an evening under way, with clues");
        await Until("three seconds more", () => _game.Seconds > at + 3, 10);
        await Press(Key.N);
        await Frames(3);
        await Click(_book.PlaceOf(Question.What, 2));
        Must(_book.Visible && _game.MarkOf(Question.What, 2) == 1, "the notebook opens and takes a mark");
        await Shot("load-notebook");
        await ClickButton("Close");
        await Press(Key.F5);
        await Press(Key.F9);
        Must(heard == "Loaded." && _game.Known.Count() == known && _game.MarkOf(Question.What, 2) == 1, "saved again and loaded again, it holds the same clues and the mark");
        File.Delete(copy);
    }
}
