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
        Vector2 card = new(130, size.Y - 14 - 138 * 2 + 60), goals = new(60, 30);

        _hud.ShowIntro();
        await Frames(5);
        Must(_hud.SheetHeight < size.Y - 20, $"the first page fits on the screen: {_hud.SheetHeight:0} of {size.Y:0}");
        await Click(card);
        await Press(Key.P);
        Must(_hud.SheetShown, "P pauses");
        await Press(Key.F9);
        Must(_hud.SheetShown && _hud.SheetText.Contains("no quick save"), "F9 without a file says so on the sheet");
        File.WriteAllText(path, "no save at all");
        await Press(Key.F9);
        Must(_hud.SheetText.Contains("damaged") && !_hud.SheetText.Contains("no quick save"), "F9 with a broken file says so on the sheet, in place of the line before");
        await Click(card);
        Must(!_hud.SheetShown && _selected.Count == 3, "a click on a card behind a sheet closes the sheet and chooses nobody");
        await Click(card);
        Must(_selected.SetEquals([1]), "a click on the card chooses Berit");
        await Press(Key.Key4);

        await Frames(60);
        foreach (var (what, at) in new[] { ("goals", goals), ("gauge", new Vector2(size.X - 100, 100)), ("keys", new Vector2(size.X - 60, size.Y - 24)) })
        {
            await Click(at);
            Must(Idle(), $"a click on the {what} sends nobody anywhere");
        }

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
        for (int i = 0; i < 900 && !heard.Contains("too dark"); i++) await Frames(1);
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
        await Click(new Vector2(130, size.Y - 14 - 138 + 60));
        Must(emlyn.State == MemberState.Down && _game.Party.Any(m => m.Agent.Job != null), "a click on the card of somebody who is down sends help");
        // Impatient: the next click does not begin it anew, and the red line does not ask for one.
        var help = _game.HelperOf(emlyn)?.Agent.Job;
        await Click(new Vector2(130, size.Y - 14 - 138 + 60));
        await Press(Key.Key3);
        Must(help != null && _game.HelperOf(emlyn)?.Agent.Job == help, "more clicks on the card leave the help alone");
        Must(_game.Emergency() is { } line && line.EndsWith("is helping") && !line.Contains("click"), "the red line says who is helping");

        await Press(Key.F9);
        Must(heard == "Loaded." && _hud.LineCount == 1, "after a load only that is on the screen");
        Must(_beacon != null, "the mark is back in the save from before the cellar");
        var before = _game;
        await Until("a second", () => _game.Seconds >= 1.5, 5);
        await Press(Key.F8);
        Must(_game == before && heard.Contains("F8"), "F8 once only asks");
        await Press(Key.F8);
        Must(_game != before && _hud.SheetShown, "F8 twice starts another evening");
        Must(_layer.GetChildren().Select(c => c.GetType()).SequenceEqual([typeof(HeistMarks), typeof(TideHud), typeof(TurnHud), typeof(TideNotebook)]), "the turn strip lies over the rest in the second evening as well");
    }
}
