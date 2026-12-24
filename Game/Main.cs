using System;
using System.IO;
using Godot;
using Sim;

/// <summary>
/// Milestone 1 sandbox: shows the demo world and lets you edit it with the mouse.
/// </summary>
public partial class Main : Node3D
{
    private const string SavePath = "user://world.e3dw";
    private const int FillStep = 64;

    private World _world = null!;
    private WorldView _view = null!;
    private IsoCamera _camera = null!;
    private Label _hud = null!;
    private MeshInstance3D _cursor = null!;

    private ushort _material;
    private bool _slab;
    private int _cut = DemoWorld.TopY; // TopY means "show everything"
    private RayHit? _hover;
    private string _status = "";

    // Automation: `-- --shot=/path.png [--cut=N]` saves a screenshot and quits.
    private string? _shotPath;
    private int _frames;

    public override void _Ready()
    {
        _world = DemoWorld.Create();
        _material = _world.Materials.Id("brick");

        AddChild(BuildEnvironment());
        AddChild(BuildSun());

        _view = new WorldView { Name = "WorldView" };
        AddChild(_view);
        _view.Init(_world);

        _camera = new IsoCamera { Name = "Camera" };
        AddChild(_camera);

        _cursor = BuildCursor();
        AddChild(_cursor);

        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(14, 10) };
        _hud.AddThemeColorOverride("font_color", Colors.White);
        _hud.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
        _hud.AddThemeConstantOverride("shadow_offset_x", 1);
        _hud.AddThemeConstantOverride("shadow_offset_y", 1);
        layer.AddChild(_hud);

        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--shot=")) _shotPath = arg["--shot=".Length..];
            else if (arg.StartsWith("--cut=") && int.TryParse(arg["--cut=".Length..], out int cut)) SetCut(cut);
        }
    }

    public override void _Process(double delta)
    {
        UpdateHover();
        UpdateHud();

        if (_shotPath != null && ++_frames == 30)
        {
            GetViewport().GetTexture().GetImage().SavePng(_shotPath);
            GetTree().Quit();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } button)
        {
            if (button.ButtonIndex == MouseButton.Left) Place();
            else if (button.ButtonIndex == MouseButton.Right) Remove();
        }
        else if (e is InputEventKey { Pressed: true } key)
        {
            if (key.Keycode >= Key.Key1 && key.Keycode <= Key.Key9)
            {
                int id = (int)(key.Keycode - Key.Key1) + 1;
                if (id < _world.Materials.Count) _material = (ushort)id;
            }
            else if (key.Keycode == Key.R && !key.Echo) _slab = !_slab;
            else if (key.Keycode == Key.Bracketleft) SetCut(_cut - 1);
            else if (key.Keycode == Key.Bracketright) SetCut(_cut + 1);
            else if (key.Keycode == Key.F5 && !key.Echo) Save();
            else if (key.Keycode == Key.F9 && !key.Echo) Load();
        }
    }

    // ---- editing ----

    private void Place()
    {
        if (_hover is not { } hit) return;
        var def = _world.Materials[_material];
        var target = hit.Cell + hit.Normal;
        if (target.Y >= _cut) return; // would be invisible

        if (def.Kind == MaterialKind.Solid)
        {
            _world.SetSolid(target, _material, _slab ? CellShape.Slab : CellShape.Full);
            return;
        }

        // Fill: top up the cell under the cursor first, then spill into the next one.
        var (hitMat, hitAmt) = _world.GetFill(hit.Cell);
        if (hitMat == _material && hitAmt < 255)
        {
            _world.SetFill(hit.Cell, _material, (byte)Math.Min(255, hitAmt + FillStep));
            return;
        }
        var (mat, amt) = _world.GetFill(target);
        int start = mat == _material ? amt : 0;
        _world.SetFill(target, _material, (byte)Math.Min(255, start + FillStep));
    }

    private void Remove()
    {
        if (_hover is not { } hit) return;
        var (_, amt) = _world.GetFill(hit.Cell);
        if (amt > 0)
        {
            _world.SetFill(hit.Cell, MaterialTable.Air, 0);
            return;
        }
        var solid = _world.GetSolid(hit.Cell);
        if (solid != MaterialTable.Air && _world.Materials[solid].Destructible)
            _world.SetSolid(hit.Cell, MaterialTable.Air);
    }

    private void SetCut(int cut)
    {
        _cut = Math.Clamp(cut, 0, DemoWorld.TopY);
        _view.SetCut(_cut >= DemoWorld.TopY ? int.MaxValue : _cut);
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

    private void UpdateHover()
    {
        var mouse = GetViewport().GetMousePosition();
        var origin = _camera.ProjectRayOrigin(mouse);
        var dir = _camera.ProjectRayNormal(mouse);
        _hover = GridRaycast.Cast(_world, origin.X, origin.Y, origin.Z, dir.X, dir.Y, dir.Z, 600, _view.CutY);

        _cursor.Visible = _hover.HasValue && _shotPath == null;
        if (_hover is { } hit)
            _cursor.Position = new Vector3(hit.Cell.X + 0.5f, hit.Cell.Y + 0.5f, hit.Cell.Z + 0.5f);
    }

    private void UpdateHud()
    {
        var def = _world.Materials[_material];
        string brush = def.Kind == MaterialKind.Solid ? (_slab ? "slab" : "block") : "fill";
        string level = _cut >= DemoWorld.TopY ? "all" : $"below {_cut}";
        string cell = _hover is { } hit ? $"{hit.Cell.X}, {hit.Cell.Y}, {hit.Cell.Z}" : "–";

        string materials = "";
        for (ushort id = 1; id < _world.Materials.Count && id <= 9; id++)
            materials += id == _material ? $"[{id} {_world.Materials[id].Name}] " : $"{id} {_world.Materials[id].Name}  ";

        _hud.Text =
            $"{materials}\n" +
            $"Brush: {def.Name} ({brush})   Visible levels: {level}   Cell: {cell}   {_status}\n" +
            "Left click place · Right click remove · 1–9 material · R slab · [ ] cut level\n" +
            "WASD pan · Q/E rotate · wheel zoom · F5 save · F9 load";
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
        sun.RotationDegrees = new Vector3(-52, -30, 0);
        return sun;
    }

    private static MeshInstance3D BuildCursor()
    {
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.9f, 0.3f, 0.35f),
        };
        return new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One * 1.04f, Material = material },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
    }
}
