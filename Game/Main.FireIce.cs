using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

// Fire and ice in the sandbox: views, tools, keys and command-line arguments.
public partial class Main
{
    /// <summary>How much ice a click with the frost tool makes or melts, in 1/255 m, and how far the weather goes.</summary>
    private const int FrostUnits = 10, WeatherStep = 5, MinWeather = -40, MaxWeather = 40;

    private enum FireIceTool { Fire, Frost }

    private FireView _fireView = null!;
    private IceView _iceView = null!;
    /// <summary>
    /// Whether wood burns and water freezes. Off at first: the sandbox stands at −5 °C, so its pond would freeze over and
    /// heat sources would set the house on fire. The first use of a tool, a key or an argument switches it on.
    /// </summary>
    private bool _fireIce;
    /// <summary>Whether the file just loaded was saved with it on.</summary>
    private bool _fireIceInFile;
    private bool _fireIceTool;
    private FireIceTool _fireIceKind;
    private MaterialTable _burning = null!, _harmless = null!;
    private double _fireMs, _iceMs, _fireWorst, _iceWorst;
    private int _fireIceMeasured;

    private static readonly string[] FireIceBrushes = { "oil", "coal", "cloth", "ice", "soil" };

    private void InitFireIce()
    {
        // The fuels and the ice are always known, so that a save with them can be loaded; until it is switched on they do nothing.
        _burning = MaterialTables.Freezing(MaterialTables.CreateFlammable());
        _harmless = MaterialTables.With(_burning, d => _world.Materials.TryId(d.Name, out ushort id) ? _world.Materials[id] : d with { Burn = null });
        for (ushort id = 1; id < _harmless.Count; id++)
            if (!_world.Materials.TryId(_harmless[id].Name, out _)) _world.Materials.Add(_harmless[id]);
        _world.EntityDefs.Add(new EntityDef("firewood")
        {
            BlocksMovement = true, Burn = Flammability.Wood, FuelUnits = 200,
        });
        _entityView.Models.Register("firewood", new EntityModel(FireWood));
        _world.EntityDefs.Add(_world.EntityDefs["door"] with { Name = "wooden door", Burn = Flammability.Wood, FuelUnits = 60 });
        _entityView.Models.Register("wooden door", _entityView.Models.For(_world.EntityDefs["door"]));

        _fireView = FireView.Create(_sim, _view);
        AddChild(_fireView);
        _fireView.Shows = _fogView.InView;
        _fireView.NodeOf = e => _entityView.NodeOf(e.Id);
        _fireView.AtRest = (e, look) => _entityView.AtRest(e.Id, look);
        _iceView = IceView.Create(_sim, _view);
        AddChild(_iceView);
        _iceView.Shows = _fogView.InView;

        _world.AttachOptionalState("sandbox.fireice", 1, w => { if (_fireIce) w.Write(true); }, (r, _) =>
        {
            bool on = r.ReadBoolean();
            return () => _fireIceInFile = on;
        });
        _world.Reloaded += () => _fireIceInFile = false;
        _world.Loaded += () =>
        {
            if (_fireIceInFile == _fireIce) return;
            bool again = _fireIceInFile;
            SetFireIce(again);
            // Fires and ice of a file are only taken over by a table that has them.
            if (again) Load();
        };
    }

    private void SetFireIce(bool on)
    {
        if (on == _fireIce) return;
        _fireIce = on;
        var table = on ? _burning : _harmless;
        for (ushort id = 1; id < table.Count; id++) _world.Materials.Override(table[id]);
        if (on) _status = "Wood burns and water freezes from now on";
    }

    private static Node3D FireWood(EntityShape shape)
    {
        var b = new ModelBuilder();
        Color bark = new(0.40f, 0.27f, 0.17f), cut = new(0.76f, 0.58f, 0.37f);
        for (int row = 0; row < 3; row++)
        for (int i = 0; i < 4 - row; i++)
        {
            float x = (i - (3 - row) / 2f) * 0.22f, y = 0.11f + row * 0.19f, half = 0.36f + 0.03f * ((i * 7 + row * 3) % 3);
            b.Rod(b.Paint(bark, 0.95f), new(x, y, -half), new(x, y, half), 0.108f, 8);
            b.Rod(b.Paint(cut, 0.9f), new(x, y, -half - 0.012f), new(x, y, half + 0.012f), 0.085f, 8);
        }
        return b.Build("FireWood");
    }

    /// <summary>
    /// `--fireice` lets wood burn and water freeze, as do all of the following. `--weather=celsius`, `--ignite=x,y,z` holds a flame
    /// into a cell, `--douse=x,y,z` or `--douse=all` puts out, `--chill=celsius,x,y,z[,x2,y2,z2]` sets the temperature of the air,
    /// `--breakice=x,y,z`, `--steps=n` runs the world n steps (ten a second) ahead at once. `--fill=material,amount,x,y,z[,x2,y2,z2]`
    /// and `--wall=material,x|y|z,x,y,z[,x2,y2,z2]` build with any material, thin floors with y. `--tap=key` presses one of the keys for fire and ice. All of them also work with `--at=frame,argument`.
    /// </summary>
    private bool ApplyFireIceArgument(string arg, string value)
    {
        string name = arg.Split('=')[0];
        if (name is not ("--fireice" or "--weather" or "--ignite" or "--douse" or "--chill" or "--breakice" or "--steps" or "--fill" or "--wall" or "--tap")) return false;
        if (name != "--tap") SetFireIce(true);
        var parts = value.Split(',');
        switch (name)
        {
            case "--weather":
                _world.AmbientTemperature = int.Parse(value);
                break;
            case "--ignite":
                GD.Print($"{arg}: {_sim.Fire.Ignite(ParseCell(value)!.Value)} caught fire");
                break;
            case "--douse":
                GD.Print($"{arg}: {(value == "all" ? _sim.Fire.ExtinguishAll() : _sim.Fire.Extinguish(ParseCell(value)!.Value))} put out");
                break;
            case "--chill":
                foreach (var c in Box(1)) _world.SetTemperature(c, float.Parse(parts[0]));
                break;
            case "--breakice":
                GD.Print($"{arg}: {_sim.Ice.Break(ParseCell(value)!.Value)} units broken");
                break;
            case "--steps":
                for (int i = int.Parse(value) * Simulation.MaterialInterval; i > 0; i--) _sim.Step();
                GD.Print($"{arg}: {_sim.Fire.BurningCount} fires ({_sim.Fire.Fires.Count(f => f.Choked)} without air), {_sim.Ice.Cells.Count} cells of lid or sheet");
                break;
            case "--tap":
            {
                var key = Enum.Parse<Key>(value);
                bool used = FireIceKey(new InputEventKey { Keycode = key }, key is >= Key.Key1 and <= Key.Key9 ? (int)(key - Key.Key0) : 0);
                GD.Print($"{arg}: {used}, tool {(_fireIceTool ? _fireIceKind : "off")}, {_sim.Fire.BurningCount} burning, weather {_world.AmbientTemperature}, brush {_world.Materials[_material].Name} {_status}");
                break;
            }
            case "--fill":
                foreach (var c in Box(2)) _world.SetFill(c, _world.Materials.Id(parts[0]), byte.Parse(parts[1]));
                break;
            case "--wall":
                foreach (var c in Box(2)) _world.SetFace(c, Enum.Parse<Axis>(parts[1], ignoreCase: true), parts[0] == "none" ? MaterialTable.Air : _world.Materials.Id(parts[0]));
                break;
        }
        return true;

        IEnumerable<Int3> Box(int skip)
        {
            var n = parts.Skip(skip).Select(int.Parse).ToArray();
            var to = n.Length >= 6 ? new Int3(n[3], n[4], n[5]) : new Int3(n[0], n[1], n[2]);
            for (int y = n[1]; y <= to.Y; y++)
            for (int z = n[2]; z <= to.Z; z++)
            for (int x = n[0]; x <= to.X; x++) yield return new Int3(x, y, z);
        }
    }

    // ---- keys and clicks ----

    /// <summary>Keys for fire and ice, in both modes. Returns false for all others.</summary>
    private bool FireIceKey(InputEventKey key, int number)
    {
        if (key.Echo) return false;
        if (_mode == Mode.Play)
        {
            if (key.Keycode is not (Key.I or Key.K)) return false;
            if (_pointer.Hit is not { } hit) return true;
            SetFireIce(true);
            if (key.Keycode == Key.I) Light(hit);
            else Douse(hit);
            return true;
        }
        if (key.Keycode == Key.I)
        {
            _fireIceTool = !_fireIceTool;
            _entityTool = _heatTool = false;
            if (_fireIceTool) SetFireIce(true);
            return true;
        }
        if (key.Keycode is Key.P or Key.H) _fireIceTool = false;
        if (!_fireIceTool) return false;
        if (number is 1 or 2) _fireIceKind = (FireIceTool)(number - 1);
        else if (number > 2 && number - 3 < FireIceBrushes.Length)
        {
            _material = _world.Materials.Id(FireIceBrushes[number - 3]);
            _fireIceTool = false;
        }
        else if (key.Keycode == Key.Minus) ChangeWeather(-WeatherStep);
        else if (key.Keycode == Key.Equal) ChangeWeather(WeatherStep);
        else return number > 0;
        return true;
    }

    private void ChangeWeather(int by) => _world.AmbientTemperature = Math.Clamp(_world.AmbientTemperature + by, MinWeather, MaxWeather);

    /// <summary>Left click with the tool for fire and ice. Returns false if another tool is in use.</summary>
    private bool PlaceFireIce() => UseFireIce(at =>
    {
        if (_fireIceKind == FireIceTool.Fire) Light(at);
        else Frost(at, FrostUnits);
    });

    /// <summary>Right click with it.</summary>
    private bool RemoveFireIce() => UseFireIce(at =>
    {
        if (_fireIceKind == FireIceTool.Fire) Douse(at);
        else if (at.IsFace || _sim.Ice.Break(at.Cell) == 0) Frost(at, -FrostUnits);
    });

    private bool UseFireIce(Action<RayHit> use)
    {
        if (!_fireIceTool) return false;
        if (_pointer.Hit is { } hit && !_view.IsHidden(hit.OpenCell)) use(hit);
        return true;
    }

    // The thing pointed at comes first: the ray for cells goes past it to the ground behind.
    private void Light(RayHit at) =>
        _status = _pointer.Thing is { Alive: true } e && _sim.Fire.Ignite(e) || _sim.Fire.Ignite(at.OpenCell) > 0 ? "" : "Nothing there catches fire";

    private void Douse(RayHit at) =>
        _status = _pointer.Thing is { Alive: true } e && _sim.Fire.Extinguish(e) || _sim.Fire.Extinguish(at.OpenCell) > 0 ? "" : "Nothing burns there";

    /// <summary>A breath of frost, or of warm air, over a few cells: a finger's breadth of ice with every click.</summary>
    private void Frost(RayHit hit, int units)
    {
        var middle = hit.IsFace ? hit.OpenCell : hit.Cell;
        int done = 0;
        for (int y = 0; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
        {
            var c = new Int3(middle.X + x, middle.Y + y, middle.Z + z);
            done += units > 0 ? _sim.Ice.Freeze(c, units) : _sim.Ice.Thaw(c, -units);
        }
        _status = done > 0 ? "" : units > 0 ? "No water there that could freeze" : "No ice there";
    }

    // ---- per frame ----

    private void UpdateFireIce()
    {
        if (!_measure || _frames < 60) return;
        _fireMs += _fireView.LastFrameMs;
        _iceMs += _iceView.LastFrameMs;
        _fireWorst = Math.Max(_fireWorst, _fireView.LastFrameMs);
        _iceWorst = Math.Max(_iceWorst, _iceView.LastFrameMs);
        _fireIceMeasured++;
        if (_frames != _shotFrame - 1) return;
        GD.Print($"fire view: cpu {_fireMs / _fireIceMeasured:0.000} ms mean, {_fireWorst:0.00} ms worst; {_sim.Fire.BurningCount} fires, {_fireView.FlameCount} flames, {_fireView.LightCount} lights");
        GD.Print($"ice view: cpu {_iceMs / _fireIceMeasured:0.000} ms mean, {_iceWorst:0.00} ms worst; {_iceView.CellCount} cells");
    }

    private string PlayFireIceHud() => "I: light what is under the mouse · K: put it out"
        + (_fireIce ? $" ({_sim.Fire.BurningCount} burning, {_world.AmbientTemperature} °C outside)" : "");

    private string EditFireIceHud()
    {
        if (!_fireIceTool) return "I: fire and ice";
        string kinds = string.Join("  ", Enum.GetValues<FireIceTool>().Select(k => k == _fireIceKind ? $"[{(int)k + 1} {k.ToString().ToLowerInvariant()}]" : $"{(int)k + 1} {k.ToString().ToLowerInvariant()}"));
        string brushes = string.Join("  ", FireIceBrushes.Select((name, i) => $"{i + 3} {name}"));
        return $"FIRE AND ICE   {kinds}   brush: {brushes}   {_sim.Fire.BurningCount} burning   weather {_world.AmbientTemperature} °C\n"
            + "Left click light or freeze · Right click put out, or break and thaw ice · - = colder, warmer weather · I back to materials";
    }
}
