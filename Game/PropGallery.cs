using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Shows the models of one set side by side with their names, and somebody beside them for scale.
/// Run it with <c>godot-mono --path Game gallery.tscn</c>. Keys 1 to 9 choose a set, the camera
/// moves as in the games, L changes the light and O opens what can be opened. The last set shows
/// the usable things as real entities in a world, drawn as in a game.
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
            new("pipes joined", 3, 2, PipeRun),
            new("coal", 1, 1, () => PlantProps.CoalHeap()),
            new("coal cart", 1, 1.4f, () => PlantProps.CoalCart()),
            new("ember imp", 0.8f, 0.8f, () => PlantProps.EmberImp()),
            new("cage lamp", 0.7f, 0.4f, () => PlantProps.CageLamp(), 1.9f),
            new("alarm", 0.7f, 0.4f, () => PlantProps.CageLamp(light: new Color(1f, 0.15f, 0.08f)), 1.9f),
        }),
        ("Mystery", new Exhibit[]
        {
            new("bookcase", 2, 0.4f, () => MysteryProps.Bookcase()),
            new("secret door", 1, 0.4f, () => MysteryProps.SecretBookcase()),
            new("study desk", 2, 0.9f, () => MysteryProps.StudyDesk()),
            new("armchair", 0.9f, 0.9f, () => MysteryProps.Armchair()),
            new("clock", 0.7f, 0.5f, () => MysteryProps.GrandfatherClock()),
            new("globe", 0.8f, 0.8f, () => MysteryProps.Globe()),
            new("lectern", 0.7f, 0.5f, () => MysteryProps.Lectern(new Color(0.30f, 0.95f, 0.65f))),
            new("ritual circle", 2.8f, 2.8f, () => MysteryProps.RitualCircle(new Color(0.30f, 0.95f, 0.65f))),
            new("chalk circle", 2.8f, 2.8f, () => MysteryProps.RitualCircle(candles: false)),
            new("altar", 2, 1, () => MysteryProps.Altar(new Color(0.30f, 0.95f, 0.65f))),
            new("standing stone", 1, 1, () => MysteryProps.StandingStone()),
            new("clue board", 1.8f, 0.3f, () => MysteryProps.ClueBoard(), 0.9f),
            new("skull", 0.5f, 0.5f, () => MysteryProps.Curio("skull")),
            new("book", 0.5f, 0.5f, () => MysteryProps.Curio("book")),
            new("scroll", 0.5f, 0.5f, () => MysteryProps.Curio("scroll")),
            new("lantern", 0.5f, 0.5f, () => MysteryProps.Curio("lantern")),
            new("vial", 0.5f, 0.5f, () => MysteryProps.Curio("vial")),
            new("orb", 0.5f, 0.5f, () => MysteryProps.Curio("orb")),
        }),
        ("Tomb", new Exhibit[]
        {
            new("guardian", 1, 2, () => MysteryProps.TombGuardian()),
            new("sarcophagus", 1, 2, () => MuseumProps.Sarcophagus()),
            new("pillar", 1, 1, () => MysteryProps.TombPillar()),
            new("broken pillar", 1, 1, () => MysteryProps.TombPillar(broken: true)),
            new("brazier", 0.9f, 0.9f, () => MysteryProps.Brazier()),
            new("spike trap", 1, 1, () => MysteryProps.SpikeTrap()),
            new("pressure plate", 1, 1, () => MysteryProps.PressurePlate()),
            new("falcon jar", 0.5f, 0.5f, () => MysteryProps.CanopicJar()),
            new("jackal jar", 0.5f, 0.5f, () => MysteryProps.CanopicJar(1)),
            new("cat jar", 0.5f, 0.5f, () => MysteryProps.CanopicJar(2)),
            new("idol", 0.6f, 0.6f, () => MuseumProps.Idol()),
        }),
        ("Expedition", new Exhibit[]
        {
            new("camel", 1.2f, 2, () => TombProps.Camel()),
            new("packed camel", 1.2f, 2, () => TombProps.Camel(6)),
            new("tent", 3, 3, () => TombProps.Tent()),
            new("palm", 2.4f, 2.4f, () => TombProps.Palm()),
            new("obelisk", 1, 1, () => TombProps.Obelisk()),
            new("scale", 1, 1, () => TombProps.ScaleStand()),
            new("wide scale", 2, 1, () => TombProps.ScaleStand(2)),
            new("weighing plate", 1, 1, () => TombProps.WeighingPlate(60)),
            new("loose slab", 1, 1, () => TombProps.LooseSlab()),
            new("stone gate", 2, 0.4f, () => TombProps.StoneGate(2, 2)),
            new("entrance slab", 2, 0.4f, () => TombProps.StoneGate(2, 2, sealing: true)),
            new("granite block", 0.8f, 0.8f, () => TombProps.GraniteBlock()),
            new("sandbag", 0.6f, 0.6f, () => TombProps.Sandbag()),
            new("heart scarab", 0.7f, 0.5f, () => TombProps.HeartScarab()),
            new("golden mask", 0.6f, 0.5f, () => TombProps.GoldenMask()),
            new("lapis cat", 0.5f, 0.5f, () => TombProps.SittingCat()),
            new("sistrum", 0.5f, 0.6f, () => TombProps.Sistrum()),
            new("alabaster jar", 0.5f, 0.5f, () => TombProps.StoneJar()),
            new("gold bar", 0.5f, 0.4f, () => TombProps.GoldBar()),
            new("amulet", 0.4f, 0.4f, () => TombProps.Amulet()),
        }),
        ("Climbing", Enum.GetValues<ClimbStuff>().SelectMany(stuff => new Exhibit[]
        {
            new($"{stuff} ladder", 1, 0.8f, () => Climbing(stuff, new("ladder") { FaceMounted = true, Climb = ClimbRules.Ladder }, new(0, 1, 0)), 0),
            new($"{stuff} stairs", 1, 2, () => Climbing(stuff, new("stairs") { Climb = ClimbRules.SteepStairs }, new(0, 1, -1), 2)),
            new($"{stuff} railing", 2, 0.4f, () => Climbing(stuff, new("railing") { FaceMounted = true, BlocksMovement = true, ReachOver = true }, new(1, 0, 0), 2)),
            new($"{stuff} hatch", 1, 1, () => Climbing(stuff, new("hatch") { FaceMounted = true, Openable = true, Carries = true }, default, 1)),
            new($"{stuff} free ladder", 1, 0.8f, () => Climbing(stuff, new("free ladder") { Climb = ClimbRules.Ladder }, new(0, 1, 0), 2)),
        }).ToArray()),
    };

    /// <summary>Some pieces of a thing one climbs, each one step on from the last, as cells lie in a world.</summary>
    private static Node3D Climbing(ClimbStuff stuff, EntityDef def, Vector3 step, int pieces = 2)
    {
        var root = new Node3D();
        for (int i = 0; i < pieces; i++)
        {
            var piece = ClimbModels.For(def, stuff).Build(new(def, Vector3.One, 1, Furnishing.Cosy, null, false, 0));
            piece.Position = step * i + (def.ReachOver ? new(-0.5f, 0, 0) : def.Climb is { Slopes: true } ? new(0, 0, 0.5f) : default);
            root.AddChild(piece);
        }
        return root;
    }

    /// <summary>The types with models that move, with their footprints; the last set.</summary>
    private static readonly EntityDef[] Usable =
    {
        new("curtain") { Size = new(8, 5, 1) }, new("boiler") { Size = new(2, 3, 3) }, new("piano") { Size = new(2, 2, 2) },
        new("sarcophagus") { Size = new(1, 2, 2) }, new("display_case") { Size = new(1, 2, 1) }, new("bookcase_door") { Size = new(1, 3, 1) },
        new("breaker") { Size = new(1, 3, 1) }, new("valve"), new("spike_trap"), new("pressure_plate"),
    };

    private const float RowWidth = 15f, Gap = 1.1f;

    private LookRig _look = null!;
    private Node3D _stage = new();
    private Label _title = null!;
    private IsoCamera _camera = null!;
    private int _set;
    private bool _open;
    private World? _world;

    // Automation: `-- --shot=/path.png [--set=N] [--open] [--toggle] [--night] [--yaw=D] [--zoom=S] [--look=x,z]`
    private string? _shotPath;
    private bool _toggle; // press O by itself, so that the picture shows what moved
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
        _toggle = args.ContainsKey("--toggle");
        if (args.ContainsKey("--night")) _look.Look = Look.Night;
        ShowSet(args.TryGetValue("--set", out var set) ? int.Parse(set) - 1 : 0);
        if (args.TryGetValue("--yaw", out var yaw)) _camera.Yaw = Number(yaw);
        if (args.TryGetValue("--zoom", out var zoom)) _camera.SizeGoal = Number(zoom);
        if (args.TryGetValue("--look", out var look)) _camera.Target = new(Number(look.Split(',')[0]), 0.8f, Number(look.Split(',')[1]));
        AddChild(_camera);
    }

    public override void _Process(double delta)
    {
        if (_shotPath == null) return;
        if (++_frames == 10 && _toggle)
        {
            _open = !_open;
            OpenAll();
        }
        if (_frames != (_toggle ? 250 : 20)) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        GetTree().Quit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        int number = (int)key.Keycode - (int)Key.Key1;
        if (number >= 0 && number <= Sets.Length) ShowSet(number);
        else if (key.Keycode == Key.L) _look.Look = Look.Presets[(Look.Presets.ToList().IndexOf(_look.Look) + 1) % Look.Presets.Count];
        else if (key.Keycode == Key.O)
        {
            _open = !_open;
            OpenAll();
        }
    }

    private void ShowSet(int index)
    {
        _set = Mathf.Clamp(index, 0, Sets.Length);
        _stage.QueueFree();
        _stage = new Node3D();
        AddChild(_stage);
        _world = null;
        var names = Sets.Select(s => s.Name).Append("In use");
        _title.Text = string.Join("   ", names.Select((name, i) => i == _set ? $"[{i + 1} {name}]" : $"{i + 1} {name}")) + "\nL: light   O: open   Q/E: turn   wheel: zoom";
        if (_set == Sets.Length)
        {
            ShowUsable();
            return;
        }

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

        ShowGround(widest, z);
        OpenAll();
    }

    /// <summary>The ground under everything, and the camera over it.</summary>
    private void ShowGround(float width, float depth)
    {
        _stage.AddChild(new MeshInstance3D
        {
            Mesh = ModelKit.Box(new StandardMaterial3D { AlbedoColor = new Color(0.52f, 0.54f, 0.58f), Roughness = 0.9f }, new(width + 3, 0.3f, depth + 1.5f), 0.3f, 0.05f),
            Position = new Vector3(width / 2, -0.15f, depth / 2 - 0.2f),
        });
        _camera.Target = new(width / 2, 1.2f, depth / 2 - 0.4f);
        _camera.SizeGoal = Mathf.Max(width * 0.72f, depth * 0.85f) + 1;
    }

    /// <summary>Every usable thing as an entity on its footprint: as it is, and beside it turned by a quarter.</summary>
    private void ShowUsable()
    {
        var defs = new EntityDefTable();
        foreach (var def in Usable) defs.Add(def);
        _world = new World(MaterialTable.CreateDefault(), defs);
        var models = EntityModels.CreateDefault();
        MuseumProps.Register(models);
        OperaProps.Register(models);
        PlantProps.Register(models);
        MysteryProps.Register(models);

        int x = 0, z = 0, deepest = 0, widest = 0;
        foreach (var def in Usable)
            for (int turn = 0; turn < 2; turn++)
            {
                var size = EntityStore.Turned(def, turn);
                if (x > 0 && x + size.X > 18) (x, z, deepest) = (0, z + deepest + 2, 0);
                if (_world.Entities.Spawn(def.Name, new(x, 0, z), turn) == null) GD.PushError($"No room for {def.Name}");
                _stage.AddChild(new MeshInstance3D
                {
                    Mesh = ModelKit.Box(new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.46f, 0.52f), Roughness = 0.9f }, new(size.X, 0.02f, size.Z), 0.02f, 0.005f),
                    Position = new Vector3(x + size.X / 2f, 0, z + size.Z / 2f),
                });
                if (turn == 0) AddLabel(def.Name, new(x + size.X / 2f, 0.01f, z + size.Z + 0.45f));
                x += size.X + 1;
                widest = Math.Max(widest, x);
                deepest = Math.Max(deepest, size.Z);
            }
        OpenAll();
        var view = new EntityView();
        _stage.AddChild(view);
        view.Init(_world, models: models);
        ShowGround(widest, z + deepest + 1);
    }

    private void AddLabel(string text, Vector3 at) => _stage.AddChild(new Label3D
    {
        Text = text, FontSize = 48, PixelSize = 0.0045f, OutlineSize = 12, Position = at, RotationDegrees = new Vector3(-90, 0, 0),
    });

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
        AddLabel(thing.Name, new(at.X, 0.01f, at.Z + thing.Depth / 2 + 0.45f));
    }

    /// <summary>Opens or shuts everything: entities by their state, models on their own by posing their parts.</summary>
    private void OpenAll()
    {
        if (_world != null)
        {
            foreach (var e in _world.Entities.All.ToList())
            {
                e.Set(StateKeys.Open, _open);
                e.Set(StateKeys.On, _open);
            }
            return;
        }
        foreach (var lid in _stage.FindChildren("Lid", owned: false).OfType<Node3D>())
        {
            if (lid.GetParent().Name.ToString().StartsWith("Hatch")) lid.Rotation = new(0, 0, _open ? 2 : 0);
            if (lid.GetParent().Name == "DisplayCase") MuseumProps.OpenDisplayCase(lid, _open ? 1 : 0);
            else if (lid.GetParent().Name == "Sarcophagus") MuseumProps.OpenSarcophagus(lid, _open ? 1 : 0);
            else if (lid.GetParent().Name == "GrandPiano") OperaProps.OpenPiano(lid, _open ? 1 : 0);
        }
        if (_stage.GetNodeOrNull<Node3D>("Boiler/Door") is { } door) PlantProps.OpenFireDoor(door, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("Valve/Wheel") is { } wheel) PlantProps.TurnValve(wheel, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("Breaker/Lever") is { } lever) PlantProps.ThrowBreaker(lever, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("SecretBookcase/Case") is { } bookcase) MysteryProps.SwingBookcase(bookcase, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("SpikeTrap/Spikes") is { } spikes) MysteryProps.RaiseSpikes(spikes, _open ? 1 : 0);
        if (_stage.GetNodeOrNull<Node3D>("PressurePlate/Plate") is { } plate) MysteryProps.PressPlate(plate, _open ? 1 : 0);
        foreach (string half in new[] { "Left", "Right" })
            if (_stage.GetNodeOrNull<Node3D>($"Curtain/{half}") is { } cloth) OperaProps.DrawCurtain(cloth, _open ? 1 : 0);
    }

    /// <summary>Pipe pieces in neighbouring cells, to see that they meet.</summary>
    private static Node3D PipeRun()
    {
        var root = new Node3D();
        void Piece(Node3D piece, float x, float z, float turn = 0)
        {
            piece.Position = new Vector3(x, 0, z);
            piece.RotationDegrees = new Vector3(0, turn, 0);
            root.AddChild(piece);
        }
        Piece(PlantProps.Pipe(), -1, -0.5f);
        Piece(PlantProps.Valve(), 0, -0.5f);
        Piece(PlantProps.PipeBend(), 1, -0.5f);
        Piece(PlantProps.Pipe(), 1, 0.5f, 90);
        return root;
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
