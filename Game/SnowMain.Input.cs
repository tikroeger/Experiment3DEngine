using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using SnowDay;

// What the mouse points at, what a click there does, and the keys.
public partial class SnowMain
{
    /// <summary>The keys that accept the first, second, ... job of the day.</summary>
    public static readonly Key[] JobKeys = { Key.J, Key.K, Key.L };

    private Vector2 _mouse;
    private Pointer _pointer = null!;
    /// <summary>What a left click would do: walk to the round mark, dig at the square one, throw salt on the large one.</summary>
    private GroundMarker _goalMark = null!, _digMark = null!, _aimMark = null!;
    /// <summary>A bag of salt is in hand and goes where the next click is.</summary>
    private bool _aiming;
    private bool _lowWalls = true;

    /// <summary>The promises a second press would break, and for how many seconds more it does.</summary>
    private readonly HashSet<Job> _warnedAbout = new();
    private double _warningTime;
    /// <summary>Seconds the evening page has been up. Keys meant for the morning must not skip it.</summary>
    private double _eveningTime;
    private const double EveningPause = 1;

    /// <summary>What was said last, for the log of a scripted click.</summary>
    private string _said = "";

    private bool Playing => _game.Phase == Phase.Morning;

    private void Say(string text)
    {
        _said = text;
        _hud.Say(text);
    }

    // ---- pointing ----

    private bool IsShovellable(Int3 cell)
    {
        var (mat, amt) = _world.GetFill(cell);
        return amt > 0 && _world.Materials[mat].Kind == MaterialKind.Granular;
    }

    /// <summary>Is the snow here too deep for Dad to walk into?</summary>
    private bool TooDeep(Int3 cell) => !Nav.IsStandable(_world, cell, wadeBonus: _game.Dad.WadeBonus);

    /// <summary>Where the snow that begins in a cell ends; snow on a roof above it does not count.</summary>
    private float TopOfSnow(Int3 cell)
    {
        float top = cell.Y;
        for (int y = cell.Y; _world.GetFill(cell with { Y = y }).Amt is > 0 and var amt; y++) top = y + amt / 255f;
        return top;
    }

    /// <summary>Could a bag of salt be thrown there? The same questions as <see cref="SnowDayGame.ThrowSalt"/> asks.</summary>
    private bool CanThrowTo(Int3 at)
    {
        var cell = at with { Y = 1 };
        return !_game.Level.IsIndoors(cell) && Math.Max(Math.Abs(cell.X - _game.Dad.Cell.X), Math.Abs(cell.Z - _game.Dad.Cell.Z)) <= SnowDayGame.SaltReach
            && _world.GetFill(cell).Amt > 0
            && Perception.HasLineOfSight(_world, Perception.EyePosition(_game.Dad), new Vec3d(cell.X + 0.5, TopOfSnow(cell) + 0.2, cell.Z + 0.5));
    }

    /// <summary>Shows what a left click would do, on the ground and in words.</summary>
    private void UpdatePointer()
    {
        _digMark.Visible = _goalMark.Visible = _aimMark.Visible = false;
        if (!Playing) _aiming = false;
        if (_point is { } place) _mouse = _camera.UnprojectPosition(place);
        // For pictures there is no mouse, unless a place for it is given.
        if (!Playing || Covered || _shotPath != null && _point == null || Pointer.OverControls(_layer, _mouse))
        {
            _pointer.Clear();
            _hud.Hint("", _mouse);
            return;
        }
        _pointer.Update(_camera, _mouse, people: false, things: false);
        _hud.Hint(_pointer.Hit is { } hit ? HintFor(hit) : "", _mouse);
    }

    /// <summary>Marks the place and says in words what a click there does.</summary>
    private string HintFor(RayHit hit)
    {
        var c = Ui.Colours;
        if (_aiming)
        {
            if (!CanThrowTo(hit.Cell)) return Ui.Tint(c.Bad, $"Point at snow within {SnowDayGame.SaltReach} steps of Dad");
            _aimMark.Visible = true;
            _aimMark.Position = new Vector3(hit.Cell.X + 0.5f, 1, hit.Cell.Z + 0.5f);
            _aimMark.Reach = SnowDepth(hit.Cell with { Y = 1 }, -1, 1, -1, 1) + 0.25f;
            return $"Throw salt here\n{Ui.Tint(c.Dim, $"The snow melts over {SnowDayGame.SaltMinutes} minutes")}";
        }

        bool snow = !hit.IsFace && IsShovellable(hit.Cell);
        string cost = $"{_game.ScoopCost:0} energy{(_game.UsingBlower ? " and 1 fuel" : "")} a scoop";
        if (snow && TooDeep(hit.Cell))
        {
            Mark(_digMark, hit.Cell, hit.Cell.Y);
            string client = _game.Board.Jobs.FirstOrDefault(j => SnowHud.IsOpen(j) && j.Place.Any(p => p.X == hit.Cell.X && p.Z == hit.Cell.Z))?.Client ?? "";
            string dig = (_game.UsingBlower ? "Blow the snow away" : "Shovel this snow") + (client == "" ? "" : $", for {client}");
            if (_game.Energy < _game.ScoopCost) return $"{dig}\n{Ui.Tint(c.Bad, "Too tired. Rest indoors first")}";
            int scoops = Math.Max(1, Mathf.CeilToInt((TopOfSnow(hit.Cell) - hit.Cell.Y) * 255 / _game.Dad.ShovelSize));
            return $"{dig}\n{Ui.Tint(c.Dim, $"About {scoops} {(scoops == 1 ? "scoop" : "scoops")}, {cost}")}";
        }
        if (_pointer.Standing(_game.Dad.WadeBonus) is not { } goal) return "";
        Mark(_goalMark, goal, Nav.FeetHeight(_world, goal));
        bool wade = _world.GetFill(goal) is { Amt: > 0 } fill && fill.Amt > _world.Materials[fill.Mat].WadeLimit;
        string note = wade ? $"Deep snow: every step costs {SnowDayGame.WadeEnergy:0} energy" : snow ? $"Right click: shovel it, {cost}"
            : _game.Level.IsIndoors(goal) && _game.Energy < _game.MaxEnergy ? "Energy comes back indoors" : "";
        string walk = _game.Level.IsBusStop(goal) && !_game.Weekend ? $"Walk to the stop and take the {SnowDayGame.FormatClock(_game.NextBus)} bus" : "Walk here";
        return note == "" ? walk : $"{walk}\n{Ui.Tint(c.Dim, note)}";

        // On top of the snow in the cell.
        void Mark(GroundMarker mark, Int3 cell, double ground)
        {
            mark.Visible = true;
            mark.Position = new Vector3(cell.X + 0.5f, (float)ground + _world.GetFill(cell).Amt / 255f, cell.Z + 0.5f);
        }
    }

    // ---- events ----

    public override void _Input(InputEvent e)
    {
        // While a script plays, a hand on the real mouse must not get in its way.
        if (_scripted && e.Device != ScriptDevice)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouse mouse) _mouse = mouse.Position;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } key) KeyPressed(key.Keycode);
        else if (e is InputEventMouseButton { Pressed: true, AltPressed: false } button && Playing && !Covered)
        {
            _pointer.Update(_camera, button.Position, people: false, things: false); // for exactly where the click was
            if (_pointer.Hit is not { } hit) return;
            if (button.ButtonIndex == MouseButton.Left && _aiming) ThrowSalt(hit);
            else if (button.ButtonIndex == MouseButton.Left) Click(hit, left: true);
            else if (button.ButtonIndex == MouseButton.Right && _aiming) _aiming = false;
            else if (button.ButtonIndex == MouseButton.Right) Click(hit, left: false);
        }
    }

    private void Click(RayHit hit, bool left)
    {
        // Right-click always shovels; left-click shovels snow that is too deep to walk into, and walks otherwise.
        bool snow = !hit.IsFace && IsShovellable(hit.Cell);
        if (snow && (!left || TooDeep(hit.Cell)))
        {
            if (_game.Energy < _game.ScoopCost) Say("Too tired to shovel. Rest indoors.");
            else if (!_game.Sim.OrderShovel(_game.Dad, hit.Cell)) Say("Dad cannot get next to that yet.");
            return;
        }

        if (_pointer.Standing(_game.Dad.WadeBonus) is { } goal && !_game.Sim.OrderMove(_game.Dad, goal)) Say("No way there yet: the snow is too deep.");
    }

    private void KeyPressed(Key key)
    {
        if (_pause.KeyPressed(key)) return;
        if (key is Key.Escape or Key.P && !Covered)
        {
            if (_aiming) _aiming = false;
            else _pause.Pause();
            return;
        }
        if (Covered)
        {
            if (key is Key.Enter or Key.KpEnter or Key.Space or Key.Escape or Key.H or Key.F1 or Key.P) _hud.CloseSheet();
            return;
        }
        switch (key)
        {
            case Key.H or Key.F1:
                _hud.ShowHelp();
                break;
            case Key.V:
                _lowWalls = !_lowWalls;
                break;
            case var _ when _game.Phase == Phase.DayEnd:
                if (key is >= Key.Key1 and <= Key.Key9) Buy((int)(key - Key.Key1));
                else if (key is Key.Enter or Key.KpEnter or Key.Space && _eveningTime > EveningPause) GoOn();
                break;
            case var _ when !Playing:
                break;
            case Key.Space:
                FindDad();
                break;
            case Key.B:
                ToggleBlower();
                break;
            case Key.T:
                Aim();
                break;
            case Key.Enter or Key.KpEnter when _game.Weekend:
                EndWeekendMorning();
                break;
            case var _ when Array.IndexOf(JobKeys, key) is >= 0 and var n:
                Promise(n);
                break;
        }
    }

    // ---- what keys and buttons do ----

    private GameAction[] Actions()
    {
        var actions = new List<GameAction>
        {
            new("End morning", "Enter", "house", "Stop work for today. Promises that are not kept are broken.", EndWeekendMorning) { Shown = () => _game.Weekend, Possible = () => Playing, Main = true },
        };
        for (int i = 0; i < JobKeys.Length; i++)
        {
            int n = i;
            Job? Asked() => Playing && n < _game.Board.Jobs.Count && _game.Board.Jobs[n] is { State: JobState.Offered } job ? job : null;
            actions.Add(new("Promise", JobKeys[n].ToString(), "hand", "Promise to help. Whoever is let down does not ask again for a while.", () => Promise(n)) { Shown = () => Asked() != null, Count = () => $"+{Asked()?.Pay}" });
        }
        actions.Add(new("Salt", "T", "sparkles", "Throw a bag of salt: it melts a patch of snow. The evening shop sells it.", Aim) { On = () => _aiming, Possible = () => Playing && _game.Salt > 0, Count = () => $"{_game.Salt}" });
        actions.Add(new("Blower", "B", "wind", $"Take the snow blower or the shovel. Its noise costs a fine of {SnowDayGame.NoiseFine} before {SnowDayGame.FormatClock(SnowDayGame.QuietUntil)}.", ToggleBlower)
        {
            Shown = () => _game.HasBlower, On = () => _game.UsingBlower, Possible = () => Playing && _game.Fuel > 0, Count = () => $"{_game.Fuel}",
        });
        actions.Add(new("Find Dad", "Space", "crosshair", "Move the view back to Dad.", FindDad) { Possible = () => Playing });
        actions.Add(new("Walls", "V", "layers", "Show the walls of the house in full, or low.", () => _lowWalls = !_lowWalls) { On = () => !_lowWalls });
        actions.Add(new("Menu", "Esc", "menu", "Pause, help and settings.", () => _pause.Pause()));
        return actions.ToArray();
    }

    private void FindDad() => _camera.CenterOn(_dad.Position);

    private void Promise(int n)
    {
        if (n < _game.Board.Jobs.Count && _game.Board.Jobs[n] is var job && _game.Board.Accept(job)) Say($"Promised: {job.Client} is counting on you.");
    }

    private void Buy(int offer)
    {
        if (offer < 0 || offer >= SnowHud.Offers.Count) return;
        var (upgrade, name) = SnowHud.Offers[offer];
        bool bought = _game.Buy(upgrade);
        _said = bought ? $"Bought: {name}" : "Cannot buy that";
        _hud.ShowEvening(bought ? $"Bought: {name.ToLowerInvariant()}." : "");
    }

    private void ToggleBlower()
    {
        if (!_game.HasBlower) Say("You have no snow blower.");
        else if (!_game.UseBlower(!_game.UsingBlower)) Say("The snow blower is out of fuel.");
        else if (_game.UsingBlower && _game.Clock < SnowDayGame.QuietUntil)
            Say($"Snow blower on. Before {SnowDayGame.FormatClock(SnowDayGame.QuietUntil)} the noise costs a fine of {SnowDayGame.NoiseFine}!");
        else Say(_game.UsingBlower ? "Snow blower on." : "Back to the shovel.");
    }

    private void Aim()
    {
        if (_game.Salt == 0) Say("No salt left. The evening shop sells it.");
        else _aiming = !_aiming;
    }

    private void ThrowSalt(RayHit hit)
    {
        if (!_game.ThrowSalt(hit.Cell.X, hit.Cell.Z))
        {
            Say($"Point at snow within {SnowDayGame.SaltReach} steps of Dad to throw salt.");
            return;
        }
        _aiming = false;
        Say("Salt thrown: the snow there is melting.");
    }

    /// <summary>Ends the morning, but asks for a second press if a promise would be broken.</summary>
    private void EndWeekendMorning()
    {
        if (_warningTime <= 0) _warnedAbout.Clear();
        if (_game.Board.Unfinished.FirstOrDefault(j => !_warnedAbout.Contains(j)) is { } promised)
        {
            Say($"You promised {promised.Client} to {promised.Task}! Press Enter again to let them down.");
            _warnedAbout.Add(promised);
            _warningTime = 3;
            return;
        }
        _game.CallItADay();
    }
}
