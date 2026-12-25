using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Axis = Sim.Axis;

/// <summary>
/// For measuring, not a game: a level of 128 x 128 full of rooms, with a storey every 4 m, and a cut that stands still, walks, is dragged and turns round. Prints what the view and the whole frame took,
/// and quits. <c>godot-mono --path Game cutbench.tscn -- [--height=32] [--free]</c>; free: as many frames a second as go, to see what drawing costs. Compare only runs side by side: other
/// programs that are busy make the worst frames several times as long.
/// </summary>
public partial class CutBench : Node3D
{
    private WorldView _view = null!;
    private readonly List<double> _ms = new(), _frame = new();
    private int _n, _settle;
    private string _phase = "warm";
    /// <summary>The most frames it took until all was drawn.</summary>
    private int _most;

    public override void _Ready()
    {
        string[] args = OS.GetCmdlineUserArgs();
        int h = args.FirstOrDefault(a => a.StartsWith("--height=")) is { } high ? int.Parse(high[9..]) : 32;
        if (args.Contains("--free")) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        else Engine.MaxFps = 60;
        var world = new World(MaterialTables.CreateFlammable());
        ushort stone = world.Materials.Id("stone"), brick = world.Materials.Id("brick"), wood = world.Materials.Id("wood");
        world.SetSolidBox(new(0, 0, 0), new(127, 0, 127), stone);
        for (int y = 4; y < h; y += 4)
            for (int z = 0; z < 128; z++)
                for (int x = 0; x < 128; x++)
                    if ((x / 3 + z / 5 + y) % 11 != 0) world.SetFace(new(x, y, z), Axis.Y, (x / 8 + z / 8) % 2 == 0 ? wood : stone);
        for (int y = 1; y < h; y++)
            for (int z = 0; z < 128; z++)
                for (int x = 0; x < 128; x++)
                {
                    bool door = y % 4 is 0 or 1 && (x % 8 == 4 || z % 8 == 4);
                    if (x % 8 == 0 && !door) world.SetFace(new(x, y, z), Axis.X, brick);
                    if (z % 8 == 0 && !door) world.SetFace(new(x, y, z), Axis.Z, brick);
                    if (x % 8 == 2 && z % 8 == 2 && y % 4 != 3) world.SetSolid(new(x, y, z), brick);
                }
        LookRig.AddTo(this, Look.Neutral);
        AddChild(new IsoCamera { Name = "Camera", Yaw = 215, Target = new Vector3(64, h / 2f, 64), SizeGoal = 60 });
        _view = new WorldView();
        AddChild(_view);
        _view.Init(world);
        GD.Print($"height {h}, chunks {world.Chunks.Count}");
    }

    private void Next(string phase)
    {
        if (_ms.Count > 0)
        {
            _ms.Sort(); _frame.Sort();
            GD.Print($"{_phase}: frames {_ms.Count}, view ms median {_ms[_ms.Count / 2]:0.0} p95 {_ms[_ms.Count * 95 / 100]:0.0} worst {_ms[^1]:0.0}; whole frame ms median {_frame[_frame.Count / 2]:0.0} p95 {_frame[_frame.Count * 95 / 100]:0.0} worst {_frame[^1]:0.0}; frames until all is drawn, most {_most}");
        }
        _ms.Clear(); _frame.Clear();
        (_phase, _n, _settle, _most) = (phase, 0, 0, 0);
    }

    public override void _Process(double delta)
    {
        // (This node comes before the view, so it sees the numbers of the last frame.)
        if (_phase != "warm") { _ms.Add(_view.LastFrameMs); _frame.Add(delta * 1000); }
        if (_view.LastRecut) _most = Math.Max(_most, ++_settle); else _settle = 0;
        _n++;
        Cutaway At(int k, Axis axis) => Cutaway.None with { Front = Section.Before(axis == Axis.Z ? new(64, 1, k) : new(k, 1, 64), axis, new ViewSide()) };
        switch (_phase)
        {
            case "warm": if (_n > 90) Next("still"); break;
            case "still": if (_n > 120) Next("walk, 1 m each 0.25 s"); break;
            case "walk, 1 m each 0.25 s": _view.SetCut(At(40 + _n / 15, Axis.Z)); if (_n >= 600) Next("dragged, 1 m a frame"); break;
            case "dragged, 1 m a frame": _view.SetCut(At(20 + _n % 88, Axis.Z)); if (_n >= 240) Next("turned to the other axis each second"); break;
            case "turned to the other axis each second": _view.SetCut(At(64, _n / 60 % 2 == 0 ? Axis.X : Axis.Z)); if (_n >= 480) { Next("end"); GetTree().Quit(); } break;
        }
    }
}
