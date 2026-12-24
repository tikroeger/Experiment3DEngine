using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Sim;

// Gas and heat in the sandbox: views, edit tools and command-line arguments.
public partial class Main
{
    /// <summary>Gas per puff, and seconds between puffs while the button is held.</summary>
    private const int GasPuff = 200;
    private const double GasPuffInterval = 0.1;
    private const int HeatStep = 50, MinHeat = -100, MaxHeat = 900;

    private GasView _gasView = null!;
    private HeatView _heatView = null!;
    private readonly SortedDictionary<(int Y, int Z, int X), int> _heat = new();
    private bool _heatTool;
    private int _heatTarget = 400;
    private double _nextPuff;
    private bool _puffing;
    private bool _measure;
    private double _gpuSum, _cpuSum;
    private int _measured;
    private long _cellSum;

    private bool GasBrush => !_heatTool && _world.Materials[_material].Kind == MaterialKind.Gas;

    private void InitAir()
    {
        _gasView = new GasView { Name = "GasView" };
        AddChild(_gasView);
        _gasView.Init(_world, _view);
        _heatView = new HeatView { Name = "HeatView" };
        AddChild(_heatView);
        _heatView.Init(_world, _view);

        // The simulation saves its heat sources but does not list them, so the markers keep their own record.
        // Loading starts without markers; a save made here then brings its own.
        _world.Reloaded += ForgetHeat;
        _world.AttachState("sandbox.heat", w =>
        {
            w.Write(_heat.Count);
            foreach (var (c, target) in _heat)
            {
                w.Write(c.X);
                w.Write(c.Y);
                w.Write(c.Z);
                w.Write(target);
            }
        }, r =>
        {
            for (int n = r.ReadInt32(); n > 0; n--)
                MarkHeat(new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()), r.ReadInt32());
        });
    }

    /// <summary>
    /// `--gas=material,amount,x,y,z[,x2,y2,z2]` puts gas into a cell or every cell of a box,
    /// `--gasfeed=material,perStep,x,y,z` adds a steady source, `--heat=celsius,x,y,z` a heat
    /// source, `--heatmap` shows the heat overlay, `--perf` prints the cost per frame.
    /// </summary>
    private bool ApplyAirArgument(string arg, string value)
    {
        if (arg == "--heatmap") return _heatView.Overlay = true;
        if (arg == "--perf")
        {
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
            return _measure = true;
        }

        bool gas = arg.StartsWith("--gas="), feed = arg.StartsWith("--gasfeed="), heat = arg.StartsWith("--heat=");
        if (!gas && !feed && !heat) return false;
        var parts = value.Split(',');
        int skip = heat ? 1 : 2;
        var n = parts.Skip(skip).Select(int.Parse).ToArray();
        var from = new Int3(n[0], n[1], n[2]);
        if (heat) AddHeat(from, int.Parse(parts[0]));
        else if (feed) _sim.Air.Gas.SetEmitter(from, _world.Materials.Id(parts[0]), int.Parse(parts[1]));
        else
        {
            var to = n.Length >= 6 ? new Int3(n[3], n[4], n[5]) : from;
            for (int y = from.Y; y <= to.Y; y++)
            for (int z = from.Z; z <= to.Z; z++)
            for (int x = from.X; x <= to.X; x++)
                _world.AddGas(new Int3(x, y, z), _world.Materials.Id(parts[0]), int.Parse(parts[1]));
        }
        return true;
    }

    // ---- editing ----

    private void ChangeHeatTarget(int by) => _heatTarget = Math.Clamp(_heatTarget + by, MinHeat, MaxHeat);

    /// <summary>Left click with the heat tool or a gas selected. Returns false if another tool is in use.</summary>
    private bool PlaceAir()
    {
        if (!_heatTool && !GasBrush) return false;
        if (_pointer.Hit is not { } hit || _view.IsHidden(hit.OpenCell)) return true;
        if (_heatTool) AddHeat(hit.OpenCell, _heatTarget);
        else
        {
            _world.AddGas(hit.OpenCell, _material, GasPuff);
            _puffing = true;
            _nextPuff = GasPuffInterval;
        }
        return true;
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left }) _puffing = false;
    }

    /// <summary>Right click: takes away the nearest heat source, or the gas around the cursor.</summary>
    private bool RemoveAir()
    {
        if (!_heatTool && !GasBrush) return false;
        if (_pointer.Hit is not { } hit) return true;
        var at = hit.OpenCell;
        if (!_heatTool)
        {
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
            {
                var c = new Int3(at.X + x, at.Y + y, at.Z + z);
                if (!_view.IsHidden(c)) _world.SetGas(c, _material, 0);
            }
            return true;
        }

        // The source in the cell pointed at, or else, since the mouse ray does not see markers, one near the ray.
        if (_heat.ContainsKey((at.Y, at.Z, at.X)))
        {
            RemoveHeat(at);
            return true;
        }
        var near = _heat.Keys.Select(k => new Int3(k.X, k.Y, k.Z))
            .Where(c => !_view.IsHidden(c))
            .Select(c => (Cell: c, Off: DistanceToRay(new Vector3(c.X + 0.5f, c.Y + 0.4f, c.Z + 0.5f))))
            .Where(m => m.Off < 0.6f)
            .OrderBy(m => m.Off).ToList();
        if (near.Count > 0) RemoveHeat(near[0].Cell);
        return true;
    }

    private float DistanceToRay(Vector3 point)
    {
        var to = point - _pointer.From;
        return (to - _pointer.Along * to.Dot(_pointer.Along)).Length();
    }

    private void AddHeat(Int3 cell, int targetC)
    {
        _sim.Air.Thermal.SetSource(cell, targetC);
        MarkHeat(cell, targetC);
    }

    private void RemoveHeat(Int3 cell)
    {
        _sim.Air.Thermal.RemoveSource(cell);
        _heat.Remove((cell.Y, cell.Z, cell.X));
        _heatView.RemoveMarker(cell);
    }

    private void MarkHeat(Int3 cell, int targetC)
    {
        _heat[(cell.Y, cell.Z, cell.X)] = targetC;
        _heatView.SetMarker(cell, targetC);
    }

    private void ForgetHeat()
    {
        _heat.Clear();
        _heatView.ClearMarkers();
    }

    // ---- per frame ----

    private void UpdateAir(double delta)
    {
        // A save from before the sandbox kept its record has sources of its own, or none.
        if (_heat.Count > 0 && _sim.Air.Thermal.SourceCount == 0) ForgetHeat();

        // Holding the button keeps the gas coming.
        _puffing &= _mode == Mode.Edit && GasBrush;
        if (_puffing && (_nextPuff -= delta) <= 0 && _pointer.Hit is { } hit && !_view.IsHidden(hit.OpenCell))
        {
            _nextPuff += GasPuffInterval;
            _world.AddGas(hit.OpenCell, _material, GasPuff);
        }

        // Leave out the first second: shaders are compiled and the world is meshed then.
        if (!_measure || _frames < 60) return;
        var viewport = GetViewport().GetViewportRid();
        _gpuSum += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
        _cpuSum += _gasView.LastFrameMs;
        _cellSum += _world.GasCells().Count();
        _measured++;
        if (_frames != _shotFrame - 1) return;
        GD.Print($"perf over {_measured} frames: gpu {_gpuSum / _measured:0.00} ms (whole picture), gas view cpu {_cpuSum / _measured:0.000} ms mean, {_gasView.WorstFrameMs:0.00} ms worst; "
            + $"{_cellSum / _measured} gas cells on average, {_gasView.VolumeCount} volumes at the end");
    }

    private string AirHud(Int3? cell)
    {
        if (cell is not { } c) return "";
        string text = $"{_world.GetTemperature(c):0} °C";
        for (ushort id = 1; id < _world.Materials.Count; id++)
            if (_world.Materials[id].Kind == MaterialKind.Gas && _world.GetGas(c, id) is > 0 and var amount)
                text += $", {_world.Materials[id].Name} {amount}";
        return $"   Air there: {text}";
    }
}
