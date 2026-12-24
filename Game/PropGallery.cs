using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Shows the models of one set side by side with their names, and somebody beside them for scale.
/// Run it with <c>godot-mono --path Game gallery.tscn</c>. Keys 1 to 9 choose a set, the camera
/// moves as in the games, L changes the light and O opens what can be opened.
/// </summary>
public partial class PropGallery : Node3D
{
    /// <param name="Width">Room it needs along X; so for the depth along Z.</param>
    /// <param name="Raised">Things that hang on a wall are shown on a panel, this high above the ground.</param>
    private sealed record Exhibit(string Name, float Width, float Depth, Func<Node3D> Build, float? Raised = null);

    private static readonly (string Name, Exhibit[] Things)[] Sets =
    {
        ("Museum", new Exhibit[]
        {
            new("display case", 1, 1, () => On(MuseumProps.DisplayCase(), MuseumProps.Idol(), MuseumProps.CushionTop)),
            new("bust on plinth", 1, 1, () => On(MuseumProps.Plinth(), MuseumProps.Bust(), 1)),
            new("vase on plinth", 1, 1, () => On(MuseumProps.Plinth(0.7f), MuseumProps.Vase(), 0.7f)),
            new("statue", 1, 1, () => MuseumProps.Statue()),
            new("armour", 1, 1, () => MuseumProps.Armour()),
            new("sarcophagus", 1, 2, () => MuseumProps.Sarcophagus()),
            new("idol", 0.6f, 0.6f, () => MuseumProps.Idol()),
            new("crown", 0.6f, 0.6f, () => MuseumProps.Crown()),
            new("gem", 0.6f, 0.6f, () => MuseumProps.Gem()),
            new("goblet", 0.6f, 0.6f, () => MuseumProps.Goblet()),
            new("rope barrier", 2.4f, 0.5f, () => MuseumProps.RopeBarrier()),
            new("bench", 1.8f, 0.6f, () => MuseumProps.Bench()),
            new("guard desk", 1.8f, 0.8f, () => MuseumProps.GuardDesk()),
            new("crate", 1, 1, () => MuseumProps.Crate()),
            new("hills", 1.6f, 0.2f, () => MuseumProps.Painting(), 1.0f),
            new("sea", 1.6f, 0.2f, () => MuseumProps.Painting(1.6f, 1.0f, Motif.Sea), 1.0f),
            new("portrait", 1.0f, 0.2f, () => MuseumProps.Painting(0.9f, 1.2f, Motif.Portrait), 1.0f),
            new("shapes", 1.2f, 0.2f, () => MuseumProps.Painting(1.1f, 1.1f, Motif.Shapes), 1.0f),
            new("security camera", 0.8f, 0.6f, () => MuseumProps.SecurityCamera(), 2.0f),
            new("van", 1.9f, 4, () => MuseumProps.Van()),
            new("skeleton", 5.6f, 1.8f, () => MuseumProps.Skeleton()),
        }),
        ("Opera house", new Exhibit[]
        {
            new("curtain", 8.4f, 1.6f, () => OperaProps.Curtain()),
            new("organ", 4, 1.6f, () => OperaProps.Organ()),
            new("grand piano", 1.6f, 2, () => OperaProps.GrandPiano()),
            new("stool", 0.5f, 0.5f, () => OperaProps.Stool()),
            new("tree", 2, 0.8f, () => OperaProps.Scenery(SceneryKind.Tree)),
            new("moon", 2, 0.8f, () => OperaProps.Scenery(SceneryKind.Moon)),
            new("castle", 2, 0.8f, () => OperaProps.Scenery(SceneryKind.Castle)),
            new("waves", 2, 0.8f, () => OperaProps.Scenery(SceneryKind.Waves)),
            new("column", 0.9f, 0.9f, () => OperaProps.Column()),
            new("harp", 1, 0.5f, () => OperaProps.Harp()),
            new("cello", 0.6f, 0.6f, () => OperaProps.Cello()),
            new("violin", 0.6f, 0.7f, () => OperaProps.Violin()),
            new("kettledrum", 0.9f, 0.9f, () => OperaProps.Kettledrum()),
            new("music stand", 0.7f, 0.6f, () => OperaProps.MusicStand()),
            new("podium", 1, 1, () => OperaProps.Podium()),
            new("throne", 0.9f, 0.9f, () => OperaProps.Throne()),
            new("seats", 2.1f, 0.8f, () => OperaProps.SeatRow()),
            new("stage lamp", 0.9f, 0.9f, () => OperaProps.StageLamp()),
            new("ghost light", 0.6f, 0.6f, () => OperaProps.GhostLight()),
            new("candelabra", 0.6f, 0.6f, () => OperaProps.Candelabra()),
            new("masks", 1.4f, 0.2f, () => OperaProps.Masks(), 1.2f),
            new("chandelier", 2, 2, () => Hanging(OperaProps.Chandelier(), 3.2f)),
        }),
        ("Steam plant", new Exhibit[]
        {
            new("boiler", 2, 3, () => PlantProps.Boiler()),
            new("turbine", 5, 2, () => PlantProps.Turbine()),
            new("tank", 2, 2, () => PlantProps.Tank()),
            new("pump", 2, 1, () => PlantProps.Pump()),
            new("control desk", 2, 0.8f, () => PlantProps.ControlDesk()),
            new("breaker", 1, 0.7f, () => PlantProps.Breaker()),
            new("workbench", 2, 0.9f, () => PlantProps.Workbench()),
            new("pipe", 1, 0.6f, () => PlantProps.Pipe()),
            new("bend", 1, 1, () => PlantProps.PipeBend()),
            new("valve", 1, 0.6f, () => PlantProps.Valve()),
            new("gauge", 0.6f, 0.6f, () => PlantProps.Gauge()),
            new("coal", 1, 1, () => PlantProps.CoalHeap()),
            new("coal cart", 1, 1.4f, () => PlantProps.CoalCart()),
            new("ember imp", 0.8f, 0.8f, () => PlantProps.EmberImp()),
            new("cage lamp", 0.7f, 0.4f, () => PlantProps.CageLamp(), 1.9f),
            new("alarm", 0.7f, 0.4f, () => PlantProps.CageLamp(light: new Color(1f, 0.15f, 0.08f)), 1.9f),
        }),
    };

    private const float RowWidth = 15f, Gap = 1.1f;

    private LookRig _look = null!;
    private Node3D _stage = new();
    private Label _title = null!;
    private IsoCamera _camera = null!;
    private int _set;
    private bool _open;

    // Automation: `-- --shot=/path.png [--set=N] [--open] [--night] [--yaw=D] [--zoom=S] [--look=x,z]`
    private string? _shotPath;
    private int _frames;

    public override void _Ready()
    {
        _look = LookRig.AddTo(this, Look.Neutral);
        AddChild(_stage);
        _title = SceneKit.HudLabel(20);
        var layer = new CanvasLayer();
        layer.AddChild(_title);
        AddChild(layer);
        _camera = new IsoCamera { Yaw = 25, Pitch = 32 };

        var args = OS.GetCmdlineUserArgs().Select(a => a.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");
        float Number(string text) => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        _shotPath = args.GetValueOrDefault("--shot");
        _open = args.ContainsKey("--open");
        if (args.ContainsKey("--night")) _look.Look = Look.Night;
        ShowSet(args.TryGetValue("--set", out var set) ? int.Parse(set) - 1 : 0);
        if (args.TryGetValue("--yaw", out var yaw)) _camera.Yaw = Number(yaw);
        if (args.TryGetValue("--zoom", out var zoom)) _camera.SizeGoal = Number(zoom);
        if (args.TryGetValue("--look", out var look)) _camera.Target = new(Number(look.Split(',')[0]), 0.8f, Number(look.Split(',')[1]));
        AddChild(_camera);
    }

    public override void _Process(double delta)
    {
        if (_shotPath == null || ++_frames != 20) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        GetTree().Quit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        int number = (int)key.Keycode - (int)Key.Key1;
        if (number >= 0 && number < Sets.Length) ShowSet(number);
        else if (key.Keycode == Key.L) _look.Look = Look.Presets[(Look.Presets.ToList().IndexOf(_look.Look) + 1) % Look.Presets.Count];
        else if (key.Keycode == Key.O)
        {
            _open = !_open;
            OpenAll();
        }
    }

    private void ShowSet(int index)
    {
        _set = Mathf.Clamp(index, 0, Sets.Length - 1);
        _stage.QueueFree();
        _stage = new Node3D { Name = Sets[_set].Name };
        AddChild(_stage);

        // Rows from the back to the front, each as deep as its deepest exhibit.
        float x = 0, z = 0, deepest = 0, widest = 0;
        var row = new List<(Exhibit Thing, float X)>();
        void FinishRow()
        {
            foreach (var (thing, left) in row) Place(thing, new(left + thing.Width / 2, 0, z + deepest / 2));
            widest = Mathf.Max(widest, x - Gap);
            z += deepest + 1.7f;
            (x, deepest) = (0, 0);
            row.Clear();
        }
        // What hides most goes to the back: things on walls in the first row, then the deepest.
        int Rank(Exhibit thing) => thing.Raised != null ? 0 : thing.Depth >= 1.5f ? 1 : 2;
        int rank = 0;
        foreach (var thing in Sets[_set].Things.OrderBy(Rank))
        {
            if (x > 0 && (x + thing.Width > RowWidth || rank == 0 && Rank(thing) > 0)) FinishRow();
            rank = Rank(thing);
            row.Add((thing, x));
            x += thing.Width + Gap;
            deepest = Mathf.Max(deepest, thing.Depth);
        }
        var person = CharacterModel.Create(Outfits.Plain(new Color(0.30f, 0.45f, 0.65f)));
        person.Position = new Vector3(x + 0.3f, 0, z + deepest / 2);
        _stage.AddChild(person);
        x += 0.6f + Gap;
        FinishRow();

        _stage.AddChild(new MeshInstance3D
        {
            Mesh = ModelKit.Box(new StandardMaterial3D { AlbedoColor = new Color(0.52f, 0.54f, 0.58f), Roughness = 0.9f }, new(widest + 3, 0.3f, z + 1.5f), 0.3f, 0.05f),
            Position = new Vector3(widest / 2, -0.15f, z / 2 - 0.2f),
        });
        _camera.Target = new(widest / 2, 1.2f, z / 2 - 0.4f);
        _camera.SizeGoal = Mathf.Max(widest * 0.72f, z * 0.85f) + 1;
        _title.Text = string.Join("   ", Sets.Select((s, i) => i == _set ? $"[{i + 1} {s.Name}]" : $"{i + 1} {s.Name}")) + "\nL: light   O: open   Q/E: turn   wheel: zoom";
        OpenAll();
    }

    private void Place(Exhibit thing, Vector3 at)
    {
        var model = thing.Build();
        model.Position = at;
        if (thing.Raised is { } height)
        {
            var panel = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.42f, 0.44f), Roughness = 0.9f };
            _stage.AddChild(new MeshInstance3D { Mesh = ModelKit.Box(panel, new(thing.Width + 0.3f, 2.5f, 0.12f), 0.02f), Position = at + new Vector3(0, 1.25f, -0.06f) });
            model.Position += Vector3.Up * height;
        }
        _stage.AddChild(model);
        _stage.AddChild(new Label3D
        {
            Text = thing.Name, FontSize = 48, PixelSize = 0.0045f, OutlineSize = 12,
            Position = new Vector3(at.X, 0.01f, at.Z + thing.Depth / 2 + 0.45f), RotationDegrees = new Vector3(-90, 0, 0),
        });
    }

    /// <summary>Puts the parts called "Lid" into the open or shut pose.</summary>
    private void OpenAll()
    {
        foreach (var lid in _stage.FindChildren("Lid", owned: false).OfType<Node3D>())
        {
            if (lid.GetParent().Name == "DisplayCase") MuseumProps.OpenDisplayCase(lid, _open ? 1 : 0);
            else if (lid.GetParent().Name == "Sarcophagus") MuseumProps.OpenSarcophagus(lid, _open ? 1 : 0);
            else if (lid.GetParent().Name == "GrandPiano") OperaProps.OpenPiano(lid, _open ? 1 : 0);
        }
        if (_stage.GetNodeOrNull<Node3D>("Boiler/Door") is { } door) PlantProps.OpenFireDoor(door, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("Valve/Wheel") is { } wheel) PlantProps.TurnValve(wheel, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("Breaker/Lever") is { } lever) PlantProps.ThrowBreaker(lever, _open ? 1 : 0);
        foreach (string half in new[] { "Left", "Right" })
            if (_stage.GetNodeOrNull<Node3D>($"Curtain/{half}") is { } cloth) OperaProps.DrawCurtain(cloth, _open ? 1 : 0);
    }

    /// <summary>Something whose origin is at the ceiling, hung from a gallows.</summary>
    private static Node3D Hanging(Node3D thing, float height)
    {
        var b = new ModelBuilder();
        var grey = b.Paint(new Color(0.36f, 0.42f, 0.44f), 0.9f);
        b.Rod(grey, new(-1.2f, 0, -0.9f), new(-1.2f, height, -0.9f), 0.05f);
        b.Rod(grey, new(-1.2f, height, -0.9f), new(0, height, 0), 0.05f);
        return On(b.Build("Hanging"), thing, height);
    }

    private static Node3D On(Node3D stand, Node3D thing, float height)
    {
        thing.Position = new Vector3(0, height, 0);
        stand.AddChild(thing);
        return stand;
    }
}
