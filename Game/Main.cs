using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Sandbox for the foundation: a party you move by clicking (play mode) and a
/// debug editor for the world (edit mode, Tab).
/// </summary>
public partial class Main : Node3D
{
    private enum Mode { Play, Edit }
    private enum Tool { Block, Slab, Wall, Floor }

    private const string SavePath = "user://world.e3dw";
    private const int FillStep = 64;
    /// <summary>Columns hit per material step when it snows; about a cell of depth per minute and a half here.</summary>
    private const int SnowfallRate = 40;

    private static readonly Color[] PartyColors =
    {
        new(0.86f, 0.33f, 0.28f), new(0.27f, 0.55f, 0.86f), new(0.42f, 0.74f, 0.38f), new(0.80f, 0.62f, 0.25f),
    };

    private Simulation _sim = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private IsoCamera _camera = null!;
    private Label _hud = null!;
    private MeshInstance3D _cursor = null!;
    private StandardMaterial3D _cursorMaterial = null!;
    private readonly List<AgentView> _agentViews = new();

    private Mode _mode = Mode.Play;
    private Tool _tool = Tool.Block;
    private ushort _material;
    private int _manualCut = DemoWorld.TopY; // TopY means "show everything"
    private bool _lowWalls = true;
    private RayHit? _hover;
    private Vector3 _rayOrigin, _rayDir;
    private string _status = "";

    // Automation: `-- --shot=/path.png [--frames=N] [--goto=x,y,z] [--edit] [--cut=N] [--yaw=D] [--pitch=D] [--zoom=S] [--look=x,y,z]`
    private string? _shotPath;
    private int _shotFrame = 30;
    private int _frames;

    public override void _Ready()
    {
        _world = DemoWorld.Create();
        _sim = new Simulation(_world) { WeatherArea = (0, 0, DemoWorld.Size - 1, DemoWorld.Size - 1, DemoWorld.TopY + 4) };
        _sim.Materials.Bounds = (0, 0, DemoWorld.Size - 1, DemoWorld.Size - 1);
        _material = _world.Materials.Id("brick");

        AddChild(BuildEnvironment());
        AddChild(BuildSun());

        _view = new WorldView { Name = "WorldView" };
        AddChild(_view);
        _view.Init(_world);

        _camera = new IsoCamera { Name = "Camera" };
        AddChild(_camera);

        (_cursor, _cursorMaterial) = BuildCursor();
        AddChild(_cursor);

        string[] names = { "Ada", "Bram", "Cleo" };
        for (int i = 0; i < DemoWorld.PartyStart.Length; i++)
        {
            var agent = _sim.Spawn(names[i % names.Length], DemoWorld.PartyStart[i]);
            var view = AgentView.Create(agent, PartyColors[i % PartyColors.Length]);
            AddChild(view);
            view.Selected = true;
            _agentViews.Add(view);
        }

        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(14, 10) };
        _hud.AddThemeColorOverride("font_color", Colors.White);
        _hud.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
        _hud.AddThemeConstantOverride("shadow_offset_x", 1);
        _hud.AddThemeConstantOverride("shadow_offset_y", 1);
        layer.AddChild(_hud);

        ApplyCommandLine();
    }

    private void ApplyCommandLine()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            if (arg.StartsWith("--shot=")) _shotPath = value;
            else if (arg.StartsWith("--frames=")) _shotFrame = int.Parse(value);
            else if (arg == "--edit") _mode = Mode.Edit;
            else if (arg.StartsWith("--snow=")) _sim.Snowfall = int.Parse(value);
            else if (arg == "--fullwalls") _lowWalls = false;
            else if (arg.StartsWith("--cut=")) _manualCut = int.Parse(value);
            else if (arg.StartsWith("--yaw=")) _camera.Yaw = float.Parse(value);
            else if (arg.StartsWith("--pitch=")) _camera.Pitch = float.Parse(value);
            else if (arg.StartsWith("--zoom=")) { _camera.SizeGoal = float.Parse(value); _camera.Size = _camera.SizeGoal; }
            else if (arg.StartsWith("--look=") && ParseCell(value) is { } look) _camera.Target = new Vector3(look.X, look.Y, look.Z);
            else if (arg.StartsWith("--shovel=") && ParseCell(value) is { } snowCell)
            {
                bool ok = _sim.Agents.Any(a => _sim.OrderShovel(a, snowCell));
                GD.Print($"shovel {snowCell}: {(ok ? "ordered" : "refused")}");
            }
            else if (arg.StartsWith("--goto=") && ParseCell(value) is { } cell)
            {
                int moved = _sim.OrderGroupMove(_sim.Agents, cell);
                GD.Print($"goto {cell}: {moved} of {_sim.Agents.Count} agents found a route");
            }
        }
    }

    private static Int3? ParseCell(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 3 && int.TryParse(parts[0], out int x) && int.TryParse(parts[1], out int y) && int.TryParse(parts[2], out int z)
            ? new Int3(x, y, z)
            : null;
    }

    private IEnumerable<AgentView> SelectedViews => _agentViews.Where(v => v.Selected);
    private AgentView? Leader => SelectedViews.FirstOrDefault() ?? _agentViews.FirstOrDefault();

    public override void _PhysicsProcess(double delta) => _sim.Step();

    public override void _Process(double delta)
    {
        UpdateCut();
        UpdateHover();
        UpdateHud();

        foreach (var view in _agentViews) view.Visible = view.Agent.Cell.Y < _view.CutY;

        if (_shotPath != null && ++_frames == _shotFrame)
        {
            foreach (var a in _sim.Agents) GD.Print($"{a.Name} at {a.Cell} moving={a.Moving}");
            GetViewport().GetTexture().GetImage().SavePng(_shotPath);
            GetTree().Quit();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } button)
        {
            if (button.AltPressed) return; // Alt-drag orbits the camera
            if (button.ButtonIndex != MouseButton.Left && button.ButtonIndex != MouseButton.Right) return;
            bool left = button.ButtonIndex == MouseButton.Left;
            if (_mode == Mode.Play) PlayClick(left, button.ShiftPressed);
            else if (left) Place();
            else Remove();
        }
        else if (e is InputEventKey { Pressed: true } key)
        {
            int number = key.Keycode >= Key.Key1 && key.Keycode <= Key.Key9 ? (int)(key.Keycode - Key.Key1) + 1 : 0;
            if (key.Keycode == Key.Tab && !key.Echo) _mode = _mode == Mode.Play ? Mode.Edit : Mode.Play;
            else if (key.Keycode == Key.F5 && !key.Echo) Save();
            else if (key.Keycode == Key.F9 && !key.Echo) Load();
            else if (_mode == Mode.Play)
            {
                if (number > 0 && number <= _agentViews.Count) SelectOnly(_agentViews[number - 1]);
                else if (key.Keycode == Key.G) foreach (var v in _agentViews) v.Selected = true;
                else if (key.Keycode == Key.Space && Leader is { } leader) _camera.CenterOn(leader.Position);
                else if (key.Keycode == Key.N && !key.Echo) _sim.Snowfall = _sim.Snowfall == 0 ? SnowfallRate : 0;
                else if (key.Keycode == Key.V && !key.Echo) _lowWalls = !_lowWalls;
            }
            else
            {
                if (number > 0 && number < _world.Materials.Count) _material = (ushort)number;
                else if (key.Keycode == Key.T && !key.Echo) _tool = (Tool)(((int)_tool + 1) % 4);
                else if (key.Keycode == Key.Bracketleft) _manualCut = Math.Clamp(_manualCut - 1, 0, DemoWorld.TopY);
                else if (key.Keycode == Key.Bracketright) _manualCut = Math.Clamp(_manualCut + 1, 0, DemoWorld.TopY);
            }
        }
    }

    // ---- play mode ----

    private void PlayClick(bool left, bool shift)
    {
        if (left && PickAgent() is { } picked)
        {
            if (shift) picked.Selected = !picked.Selected;
            else SelectOnly(picked);
            return;
        }

        var group = SelectedViews.Select(v => v.Agent).ToList();
        if (group.Count == 0) return;

        // Right-click on snow or sand: the nearest selected character shovels it away.
        if (!left && _hover is { IsFace: false } hit && IsShovellable(hit.Cell))
        {
            var centre = new Vector3(hit.Cell.X + 0.5f, hit.Cell.Y, hit.Cell.Z + 0.5f);
            bool ordered = SelectedViews.OrderBy(v => v.Position.DistanceSquaredTo(centre))
                .Any(v => _sim.OrderShovel(v.Agent, hit.Cell));
            _status = ordered ? "" : "Cannot reach that to shovel it";
            return;
        }

        if (MoveTarget() is not { } goal) return;
        int moved = _sim.OrderGroupMove(group, goal);
        _status = moved == group.Count ? "" : moved == 0 ? "No way there" : $"Only {moved} of {group.Count} can get there";
    }

    private void SelectOnly(AgentView view)
    {
        foreach (var v in _agentViews) v.Selected = v == view;
    }

    private bool IsShovellable(Int3 cell)
    {
        var (mat, amt) = _world.GetFill(cell);
        return amt > 0 && _world.Materials[mat].Kind == MaterialKind.Granular;
    }

    /// <summary>The standable cell an order at the mouse position would go to.</summary>
    private Int3? MoveTarget()
    {
        if (_hover is not { } hit) return null;
        // Shallow snow or water is waded into; anything else is stood upon or in front of.
        var cell = !hit.IsFace && _world.GetSolid(hit.Cell) == MaterialTable.Air ? hit.Cell : hit.OpenCell;
        return Nav.SnapToStandable(_world, cell);
    }

    /// <summary>The agent under the mouse, if it is not hidden behind the world.</summary>
    private AgentView? PickAgent()
    {
        double limit = _hover?.Distance + 0.6 ?? double.MaxValue;
        AgentView? best = null;
        double bestAlong = double.MaxValue;
        foreach (var view in _agentViews)
        {
            if (!view.Visible) continue;
            for (float h = 0.25f; h < AgentView.Height; h += 0.3f)
            {
                var toPoint = view.Position + new Vector3(0, h, 0) - _rayOrigin;
                float along = toPoint.Dot(_rayDir);
                float off = (toPoint - _rayDir * along).Length();
                if (off < AgentView.Radius + 0.15f && along < limit && along < bestAlong)
                {
                    best = view;
                    bestAlong = along;
                }
            }
        }
        return best;
    }

    // ---- edit mode ----

    private void Place()
    {
        if (_hover is not { } hit) return;
        var def = _world.Materials[_material];
        var target = hit.OpenCell;
        if (target.Y >= _view.CutY) return; // would be invisible

        if (def.Kind != MaterialKind.Solid)
        {
            // Fill: top up the cell under the cursor first, then spill into the next one.
            var (hitMat, hitAmt) = hit.IsFace ? ((ushort)0, (byte)0) : _world.GetFill(hit.Cell);
            if (hitMat == _material && hitAmt < 255)
            {
                _world.SetFill(hit.Cell, _material, (byte)Math.Min(255, hitAmt + FillStep));
                return;
            }
            var (mat, amt) = _world.GetFill(target);
            int start = mat == _material ? amt : 0;
            _world.SetFill(target, _material, (byte)Math.Min(255, start + FillStep));
            return;
        }

        switch (_tool)
        {
            case Tool.Block: _world.SetSolid(target, _material); break;
            case Tool.Slab: _world.SetSolid(target, _material, CellShape.Slab); break;
            case Tool.Floor: _world.SetFace(target, Axis.Y, _material); break;
            case Tool.Wall:
                if (hit.IsFace && hit.FaceAxis != Axis.Y)
                {
                    // Clicking a wall raises it by one cell.
                    var above = hit.FaceCell + Int3.Up;
                    while (_world.GetFace(above, hit.FaceAxis) != MaterialTable.Air) above += Int3.Up;
                    if (above.Y < _view.CutY) _world.SetFace(above, hit.FaceAxis, _material);
                }
                else
                {
                    var (cell, axis) = NearestEdge(target, _rayOrigin + _rayDir * (float)hit.Distance);
                    _world.SetFace(cell, axis, _material);
                }
                break;
        }
    }

    /// <summary>The wall face of a cell closest to a point inside (or on the border of) that cell.</summary>
    private static (Int3 Cell, Axis Axis) NearestEdge(Int3 cell, Vector3 point)
    {
        float fx = point.X - cell.X, fz = point.Z - cell.Z;
        float best = Math.Min(Math.Min(fx, 1 - fx), Math.Min(fz, 1 - fz));
        if (best == fx) return (cell, Axis.X);
        if (best == 1 - fx) return (new Int3(cell.X + 1, cell.Y, cell.Z), Axis.X);
        if (best == fz) return (cell, Axis.Z);
        return (new Int3(cell.X, cell.Y, cell.Z + 1), Axis.Z);
    }

    private void Remove()
    {
        if (_hover is not { } hit) return;
        if (hit.IsFace)
        {
            _world.SetFace(hit.FaceCell, hit.FaceAxis, MaterialTable.Air);
            return;
        }
        if (_world.GetFill(hit.Cell).Amt > 0)
        {
            _world.SetFill(hit.Cell, MaterialTable.Air, 0);
            return;
        }
        var solid = _world.GetSolid(hit.Cell);
        if (solid != MaterialTable.Air && _world.Materials[solid].Destructible)
            _world.SetSolid(hit.Cell, MaterialTable.Air);
    }

    private void Save()
    {
        try
        {
            using var file = File.Create(ProjectSettings.GlobalizePath(SavePath));
            WorldSerializer.Save(_world, file);
            _status = "Saved";
        }
        catch (Exception ex)
        {
            _status = $"Save failed: {ex.Message}";
        }
    }

    private void Load()
    {
        try
        {
            using var file = File.OpenRead(ProjectSettings.GlobalizePath(SavePath));
            WorldSerializer.LoadInto(_world, file);
            _sim.Materials.WakeAll();
            _status = "Loaded";
        }
        catch (FileNotFoundException)
        {
            _status = "No save yet (F5 saves)";
        }
        catch (Exception ex)
        {
            _status = $"Load failed: {ex.Message}";
        }
    }

    // ---- per-frame ----

    /// <summary>
    /// In play mode the cut follows the leader: everything from the first ceiling
    /// above them upwards is hidden. In edit mode it is set by hand.
    /// </summary>
    private void UpdateCut()
    {
        int cut = _manualCut;
        int lowWall = int.MaxValue;
        if (_mode == Mode.Play && Leader is { } leader)
        {
            cut = DemoWorld.TopY;
            var c = leader.Agent.Cell;
            for (int y = c.Y + 1; y < DemoWorld.TopY; y++)
            {
                var above = new Int3(c.X, y, c.Z);
                if (_world.GetFace(above, Axis.Y) != MaterialTable.Air || _world.GetSolid(above) != MaterialTable.Air)
                {
                    cut = y;
                    // Indoors: lower the walls of the leader's storey so they do not hide the party.
                    if (_lowWalls) lowWall = c.Y;
                    break;
                }
            }
        }
        _view.SetCut(cut >= DemoWorld.TopY ? int.MaxValue : cut, lowWall);
    }

    private void UpdateHover()
    {
        var mouse = GetViewport().GetMousePosition();
        _rayOrigin = _camera.ProjectRayOrigin(mouse);
        _rayDir = _camera.ProjectRayNormal(mouse);
        _hover = GridRaycast.Cast(_world, _rayOrigin.X, _rayOrigin.Y, _rayOrigin.Z, _rayDir.X, _rayDir.Y, _rayDir.Z, 600, _view.CutY, _view.LowWallY);

        _cursor.Visible = false;
        if (_shotPath != null || _hover is not { } hit) return;

        if (_mode == Mode.Play)
        {
            if (MoveTarget() is not { } goal) return;
            _cursor.Visible = true;
            _cursor.Scale = new Vector3(0.9f, 0.06f, 0.9f);
            _cursor.Position = new Vector3(goal.X + 0.5f, Nav.FeetHeight(_world, goal) + 0.05f, goal.Z + 0.5f);
            _cursorMaterial.AlbedoColor = new Color(0.4f, 1f, 0.5f, 0.55f);
        }
        else
        {
            var cell = hit.IsFace ? hit.FaceCell : hit.Cell;
            _cursor.Visible = true;
            _cursor.Scale = Vector3.One * 1.04f;
            _cursor.Position = new Vector3(cell.X + 0.5f, cell.Y + 0.5f, cell.Z + 0.5f);
            if (hit.IsFace)
            {
                // Flatten the highlight onto the wall or floor that was hit.
                const float thin = 0.3f;
                if (hit.FaceAxis == Axis.X) { _cursor.Scale = new Vector3(thin, 1.04f, 1.04f); _cursor.Position -= new Vector3(0.5f, 0, 0); }
                else if (hit.FaceAxis == Axis.Z) { _cursor.Scale = new Vector3(1.04f, 1.04f, thin); _cursor.Position -= new Vector3(0, 0, 0.5f); }
                else { _cursor.Scale = new Vector3(1.04f, thin, 1.04f); _cursor.Position -= new Vector3(0, 0.5f, 0); }
            }
            _cursorMaterial.AlbedoColor = new Color(1f, 0.9f, 0.3f, 0.35f);
        }
    }

    private void UpdateHud()
    {
        const string camera = "Camera: WASD pan · Q/E turn · Z/X tilt · wheel zoom · middle-drag or Alt-drag orbit";
        if (_mode == Mode.Play)
        {
            string party = "";
            for (int i = 0; i < _agentViews.Count; i++)
            {
                var v = _agentViews[i];
                party += v.Selected ? $"[{i + 1} {v.Agent.Name}] " : $"{i + 1} {v.Agent.Name}  ";
            }
            _hud.Text =
                $"PLAY   {party}  {(_sim.Snowfall > 0 ? "Snowing  " : "")}{_status}\n" +
                "Click ground: move selected · Right-click snow or sand: shovel it · Click character: select · Shift-click: add/remove\n" +
                "1–3 select one · G select all · Space centre · N: snowfall on/off · V: indoor walls low/full\n" +
                $"{camera}\n" +
                "Tab: edit mode";
            return;
        }

        var def = _world.Materials[_material];
        string brush = def.Kind == MaterialKind.Solid ? _tool.ToString().ToLowerInvariant() : "fill";
        string level = _manualCut >= DemoWorld.TopY ? "all" : $"below {_manualCut}";
        string cell = _hover is { } hit ? $"{hit.Cell.X}, {hit.Cell.Y}, {hit.Cell.Z}" : "–";
        string materials = "";
        for (ushort id = 1; id < _world.Materials.Count && id <= 9; id++)
            materials += id == _material ? $"[{id} {_world.Materials[id].Name}] " : $"{id} {_world.Materials[id].Name}  ";

        _hud.Text =
            $"EDIT   {materials}\n" +
            $"Brush: {def.Name} ({brush})   Visible levels: {level}   Cell: {cell}   {_status}\n" +
            "Left click place · Right click remove · 1–9 material · T tool (block, slab, wall, floor) · [ ] cut level · F5 save · F9 load\n" +
            $"{camera}\n" +
            "Tab: play mode";
    }

    // ---- scene pieces ----

    private static WorldEnvironment BuildEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.10f, 0.12f, 0.16f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.62f, 0.68f, 0.80f),
            AmbientLightEnergy = 0.55f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            SsaoEnabled = true,
        };
        return new WorldEnvironment { Environment = env };
    }

    private static DirectionalLight3D BuildSun()
    {
        var sun = new DirectionalLight3D
        {
            LightEnergy = 1.25f,
            LightColor = new Color(1.0f, 0.96f, 0.88f),
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 400f,
        };
        sun.RotationDegrees = new Vector3(-52, 150, 0);
        return sun;
    }

    private static (MeshInstance3D, StandardMaterial3D) BuildCursor()
    {
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.9f, 0.3f, 0.35f),
        };
        var cursor = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One, Material = material },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        return (cursor, material);
    }
}
