using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;

// Somebody plays from outside, seeing only pictures: `-- --play=remote --remote=folder [--fast=n]`. Each file `folder/N.do` (N = 1, 2, ...) holds commands, one a line; when they are
// done `folder/N.done` tells the time played and the new lines of the journal. Between two files everything stands still, so that thinking costs no time. With --fast all time runs n
// times as fast, words and clicks too, so that waiting is short for whoever plays and the same for the game.
// Commands: key R | move x y | click x y | rclick x y | button words | over words (points at a button) | wait seconds | until words seconds | wheel up|down n | look x z | shot name (JPEG, 1200 wide) | tell (the numbers behind the picture) | quit. Places are pixels
// of that picture; look brings a cell to the middle, in place of W A S D; until waits for a line of the journal with these words, or for `any`. Write a file under another name and rename it.
public partial class SteamMain
{
    /// <summary>Where the orders come from; journal and save lie there too, since other runs may write to the usual ones at the same time.</summary>
    private string _remote = "";
    private double _played;
    /// <summary>Between two orders. The time scale alone does not hold the steps of the game.</summary>
    private bool _frozen;
    private int _clicks, _keys, _looks, _told;

    private string[] NewLines()
    {
        using var file = new FileStream($"{_remote}/journal.txt", FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        string[] all = new StreamReader(file).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fresh = all.Skip(_told).ToArray();
        _told = all.Length;
        return fresh;
    }

    private async Task PlayRemote()
    {
        string folder = _remote;
        for (int n = 1; ; n++)
        {
            string file = $"{folder}/{n}.do";
            (Engine.TimeScale, _frozen) = (0, true);
            while (!File.Exists(file)) await Frames(2);
            (Engine.TimeScale, _frozen) = (_fast, false);
            // The steps of the game do not follow the time scale by themselves; without this the words would run ahead of the machines.
            (Engine.PhysicsTicksPerSecond, Engine.MaxPhysicsStepsPerFrame) = (60 * _fast, 8 * _fast);
            var heard = new System.Text.StringBuilder();
            bool quit = false;
            foreach (string line in File.ReadAllLines(file))
            {
                string[] w = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 0) continue;
                try
                {
                    if (w[0] == "quit") quit = true;
                    else await Obey(w, line.Trim()[w[0].Length..].Trim(), folder, heard);
                }
                catch (Exception e)
                {
                    heard.AppendLine($"  '{line}' did not go: {e.Message}");
                }
            }
            foreach (string said in NewLines()) Tell(heard, said);
            await File.WriteAllTextAsync($"{folder}/{n}.done", string.Create(CultureInfo.InvariantCulture,
                $"played {_played:0.0} s (tick {_sim.Tick}), day {_game.Day} {_game.Clock.TimeText}, {_game.Purse.Crowns:0.0} crowns, speed {(_paused ? 0 : _speed)}, clicks {_clicks} keys {_keys} looks {_looks}\n{heard}"));
            if (quit) return;
        }
    }

    private static void Tell(System.Text.StringBuilder into, string line) => into.AppendLine("  " + string.Join(" | ", line.Split('\t').Skip(2)));

    private async Task Wait(double seconds, Func<bool>? done = null)
    {
        for (double left = seconds; left > 0 && done?.Invoke() != true; left -= GetProcessDeltaTime())
        {
            await Frames(1);
            _played += GetProcessDeltaTime();
        }
    }

    private async Task Obey(string[] w, string rest, string folder, System.Text.StringBuilder heard)
    {
        float N(int i) => float.Parse(w[i], CultureInfo.InvariantCulture);
        Vector2 P() => new Vector2(N(1), N(2)) * (GetViewport().GetVisibleRect().Size.X / 1200f);
        switch (w[0])
        {
            case "key": await Press(Enum.Parse<Key>(w[1])); _keys++; break;
            case "move": await MoveTo(P()); await Wait(0.5); break;
            case "click": await Click(P()); _clicks++; break;
            case "rclick":
                var at = P();
                await MoveTo(at);
                foreach (bool pressed in new[] { true, false })
                    Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = MouseButton.Right, Pressed = pressed, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
                await Frames(3);
                _clicks++;
                break;
            case "button": await ClickButton(rest); _clicks++; break;
            case "over": await MoveTo(await ButtonAt(rest)); await Wait(0.5); break;
            case "wait": await Wait(N(1)); break;
            case "until":
                string words = string.Join(' ', w[1..^1]);
                bool came = false;
                await Wait(N(w.Length - 1), () =>
                {
                    foreach (string said in NewLines())
                    {
                        Tell(heard, said);
                        came |= words == "any" || said.Contains(words, StringComparison.OrdinalIgnoreCase);
                    }
                    return came;
                });
                if (!came) heard.AppendLine($"  (nothing with '{words}' came)");
                break;
            case "wheel":
                for (int i = 0; i < (int)N(2); i++)
                    foreach (bool pressed in new[] { true, false })
                        Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = w[1] == "up" ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = pressed, Factor = 1, Position = OnWindow(_mouse), GlobalPosition = OnWindow(_mouse) });
                await Wait(0.7);
                _looks++;
                break;
            case "tell":
                var engine = _sim.Machines.All.FirstOrDefault(m => m.Entity is { } e && e.Def.Name == Steam.SteamDefs.SmallEngine);
                heard.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {_game.Clock.TimeText}: {_game.Purse.Crowns:0.0} crowns, {_game.Pressure / 100.0:0.0} bar, water {_game.WaterLevel / 10} %, engine {engine?.Node?.LastCycles.ToString(CultureInfo.InvariantCulture) ?? "none"}; ")
                    + string.Join(", ", _game.Customers.Where(c => c.Signed).Select(c => $"{c.Def.Name} {c.Share / 10} %")));
                break;
            case "look": _camera.CenterOn(new Vector3(N(1), 1, N(2))); await Wait(0.7); _looks++; break;
            case "shot":
                await Frames(8);
                var image = GetViewport().Picture();
                image.Resize(1200, 1200 * image.GetHeight() / image.GetWidth(), Image.Interpolation.Lanczos);
                image.SaveJpg($"{folder}/{w[1]}.jpg", 0.6f);
                break;
            default: throw new ArgumentException("unknown command");
        }
    }
}
