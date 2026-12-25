using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;

// Somebody plays from outside, seeing only pictures: `-- --play=remote --remote=folder`. Each file `folder/N.do` (N = 1, 2, ...) holds commands, one a line; when they
// are done `folder/N.done` tells what was heard meanwhile. Between two files the yard stands still, so that thinking costs no time of the yard; the clock on the screen is the time played.
// Commands: key R | move x y | click x y | rclick x y | look x z | choose words | menu | button words | wait seconds | tell | wheel up|down n | shot name (JPEG, 1200 wide) | quit. Places are pixels of that picture;
// look brings a cell of the yard to the middle, in place of W A S D; choose takes the line of an open menu that begins like this. Write a file under another name and rename it, so that it is not read half done.
public partial class PlantMain
{
    private string _remote = "";
    private bool _frozen;
    private int _clicks, _keys;

    private async Task PlayRemote()
    {
        var heard = new System.Text.StringBuilder();
        void Listen() => _sim.Networks.Alarm += a => heard.AppendLine($"  [{_sim.Tick / 60.0:0.0}] alarm {a.What} {_sim.Networks.Catalog.Kinds[a.Kind].Name}");
        Listen();
        var site = _site;
        _hud.ShowIntro(_tasks, OS.GetCmdlineUserArgs().Contains("--finished"));
        for (int n = 1; ; n++)
        {
            string file = $"{_remote}/{n}.do";
            _frozen = true;
            while (!File.Exists(file)) await Frames(2);
            await Frames(2);
            _frozen = false;
            bool quit = false;
            foreach (string line in File.ReadAllLines(file))
            {
                string[] w = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 0) continue;
                float N(int i) => float.Parse(w[i], System.Globalization.CultureInfo.InvariantCulture);
                float wide = GetViewport().GetVisibleRect().Size.X / 1200f;
                Vector2 P(int i) => new Vector2(N(i), N(i + 1)) * wide;
                string rest = line.Trim()[w[0].Length..].Trim();
                try
                {
                    switch (w[0])
                    {
                        case "key": await Key_(Enum.Parse<Key>(w[1])); _keys++; break;
                        case "move": await Move(P(1)); await Frames(20); break;
                        case "click": await Click(P(1)); _clicks++; break;
                        case "rclick": await Click(P(1), MouseButton.Right); _clicks++; break;
                        case "wheel":
                            for (int i = 0; i < (int)N(2); i++)
                                foreach (bool pressed in new[] { true, false })
                                    Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = w[1] == "up" ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = pressed, Factor = 1, Position = OnWindow(_mouse), GlobalPosition = OnWindow(_mouse) });
                            await Frames(40);
                            break;
                        case "look":
                            _camera.CenterOn(new Vector3(N(1), 1, N(2)));
                            await Frames(60);
                            break;
                        case "button": await ClickButton(rest); _clicks++; break;
                        case "choose":
                            int at = Enumerable.Range(0, _menu.ItemCount).FirstOrDefault(i => _menu.GetItemText(i).StartsWith(rest, StringComparison.Ordinal), -1);
                            if (!_menu.Visible || at < 0) throw new InvalidOperationException($"no such line; there are: {string.Join(" | ", Enumerable.Range(0, _menu.ItemCount).Select(_menu.GetItemText))}");
                            _menu.Hide();
                            _menu.EmitSignal(PopupMenu.SignalName.IndexPressed, at);
                            await Frames(3);
                            _clicks++;
                            break;
                        case "menu": heard.AppendLine("  menu: " + (_menu.Visible ? string.Join(" | ", Enumerable.Range(0, _menu.ItemCount).Select(_menu.GetItemText)) : "closed")); break;
                        case "wait":
                            if (Still) await Frames((int)(N(1) * 60)); // the clock stands, and waiting for it would never end
                            else await Seconds(N(1));
                            break;
                        case "shot":
                            await Frames(8);
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            var image = GetViewport().GetTexture().GetImage();
                            image.Resize(1200, 1200 * image.GetHeight() / image.GetWidth(), Image.Interpolation.Lanczos);
                            image.SaveJpg($"{_remote}/{w[1]}.jpg", 0.6f);
                            break;
                        case "tell": Tell(); break;
                        case "quit": quit = true; break;
                        default: throw new ArgumentException("unknown command");
                    }
                }
                catch (Exception e)
                {
                    heard.AppendLine($"  '{line}' did not go: {e.Message}");
                }
                if (_site == site) continue;
                site = _site;
                heard.AppendLine("  (another yard)");
                Listen(); // it has a simulation of its own
            }
            await File.WriteAllTextAsync($"{_remote}/{n}.done", $"clock {_sim.Tick / 3600}:{_sim.Tick / 60 % 60:00} clicks {_clicks} keys {_keys} tool {_cursor.Tool} hint '{_cursor.Text.Replace('\n', '/')}' warn {_hud.Warns}\n{heard}");
            heard.Clear();
            if (quit) return;
        }
    }
}
