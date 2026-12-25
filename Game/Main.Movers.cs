using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

// Lifts, a ferry and falling in the sandbox: the view, a few movers to try, a key and command-line arguments.
public partial class Main
{
    private MoverView? _moverView;
    private double _moverMs, _moverWorst;
    private int _moverMeasured;

    private void InitMovers()
    {
        _moverView = MoverView.Create(_sim, _view, _entityView);
        AddChild(_moverView);
        _moverView.Shows = _fogView.InView;
    }

    /// <summary>
    /// A platform through the upper floor of the house, a cabin up to its roof, and a ferry over the pond. The two lifts come when somebody
    /// is sent upstairs or onto the roof by a click; the ferry goes to and fro by itself with a chest on it.
    /// </summary>
    private void AddMovers()
    {
        var m = _world.Materials;
        ushort wood = m.Id("wood"), brick = m.Id("brick"), roof = m.Id("roof");

        // Through the floor of the room to the east.
        for (int z = 13; z <= 14; z++)
        for (int x = 17; x <= 18; x++) _world.SetFace(new(x, DemoWorld.UpperY, z), Axis.Y, MaterialTable.Air);
        Add(new("platform", MoverBody.Platform(2, 2, roof), new MoverPoint[] { new(new(17, 1, 13), "down"), new(new(17, DemoWorld.UpperY, 13), "up") }) { Speed = 1200, Acceleration = 1500 });

        // Outside the east wall. One goes in from the north; at the top one gets off to the west, onto the roof.
        var open = new List<FaceRef>();
        for (int y = 0; y < 2; y++)
        {
            open.Add(new(new(0, y, 0), Axis.Z));
            open.Add(new(new(0, y, 1), Axis.X));
        }
        Add(new("cabin", MoverBody.Cabin(new(2, 2, 2), wood, brick, open, roof: false),
            new MoverPoint[] { new(new(DemoWorld.HouseX1 + 1, 1, 13), "garden"), new(new(DemoWorld.HouseX1 + 1, DemoWorld.RoofY, 13), "roof") }) { Speed = 1500, Acceleration = 1500 });

        Add(new("ferry", MoverBody.Platform(2, 3, wood), new MoverPoint[] { new(new(20, 1, 23), "west", 180), new(new(29, 1, 23), "east", 180) })
            { Schedule = MoverSchedule.BackAndForth, Speed = 1500, Acceleration = 1000 });
        _world.Entities.Spawn("chest", new(21, 1, 24));

        void Add(MoverSpec spec)
        {
            if (_sim.Movers.Find(spec.Name) == null && _sim.Movers.Add(spec) == null) _status = $"No room for the {spec.Name}";
        }
    }

    private bool MoverKey(InputEventKey key)
    {
        if (key.Echo || key.Keycode != Key.J) return false;
        if (_sim.Movers.Count == 0) AddMovers();
        else foreach (var m in _sim.Movers.All.ToList()) _sim.Movers.Remove(m);
        return true;
    }

    /// <summary>
    /// `--movers` adds two lifts and a ferry. `--send=name,stop` sends one to a stop, `--drop=thing,x,y,z` lets something fall from there,
    /// `--trapdoor=x,y,z` takes away a thin floor. All of them also work with `--at=frame,argument`.
    /// </summary>
    private bool ApplyMoverArgument(string arg, string value)
    {
        var parts = value.Split(',');
        switch (arg.Split('=')[0])
        {
            case "--movers":
                AddMovers();
                return true;
            case "--send":
                GD.Print($"{arg}: {_sim.Movers.Command(parts[0], "goto", parts[1])}");
                return true;
            case "--drop":
                _sim.Falls.Enabled = true;
                GD.Print($"{arg}: {_world.Entities.Spawn(parts[0], ParseCell(string.Join(',', parts[1..]))!.Value)}");
                return true;
            case "--trapdoor":
                _sim.Falls.Enabled = true;
                _world.SetFace(ParseCell(value)!.Value, Axis.Y, MaterialTable.Air);
                return true;
            default:
                return false;
        }
    }

    private void UpdateMovers()
    {
        if (!_measure || _frames < 60) return;
        _moverMs += _moverView!.LastFrameMs;
        _moverWorst = Math.Max(_moverWorst, _moverView.LastFrameMs);
        _moverMeasured++;
        if (_frames == _shotFrame - 1) GD.Print($"mover view: cpu {_moverMs / _moverMeasured:0.000} ms mean, {_moverWorst:0.00} ms worst; {_moverView.BodyCount} on their way");
    }

    private string PlayMoverHud() => _sim.Movers.Count == 0 ? "J: add two lifts and a ferry" : "J: take the lifts away · Click upstairs or on the roof: they take the lift";
}
