using System.Collections.Generic;
using System.Linq;
using Godot;

// Looking at the walls of an opened building from all sides: arguments for pictures and for measuring what a turn costs.
public partial class Main
{
    /// <summary>Degrees per second that the camera turns by itself.</summary>
    private float _spin;
    private double _spinTime;
    /// <summary>Of every change of the walls while spinning: how many meshes in how many frames, the whole time and the longest frame.</summary>
    private readonly List<(int Meshes, int Frames, double Ms, double Worst)> _recuts = new();
    private int _quietFrames;
    private double _quietMs;

    /// <summary>
    /// `--lowwalls` lowers all walls of an opened building instead of only those in front, `--spin=degrees` turns the
    /// camera by so much per second and prints what each change of the walls costs.
    /// </summary>
    private bool ApplyWallArgument(string arg, string value)
    {
        if (arg == "--lowwalls") _view.WallsByView = false;
        else if (arg.StartsWith("--spin=")) _spin = float.Parse(value);
        else return false;
        return true;
    }

    private void UpdateWalls(double delta)
    {
        if (_spin == 0) return;
        _camera.Yaw += _spin * (float)delta;
        _spinTime += delta;
        if (_spinTime < 2) return; // the world is meshed and the party walks in

        // This runs before the view does its work, so the numbers are those of the frame before.
        if (_view.LastRebuilt == 0) { _quietFrames++; _quietMs += _view.LastFrameMs; }
        else if (_view.LastRecut)
        {
            var (meshes, frames, ms, worst) = _view.LastRecutBegan || _recuts.Count == 0 ? default : _recuts[^1];
            if (frames > 0) _recuts.RemoveAt(_recuts.Count - 1);
            _recuts.Add((meshes + _view.LastRebuilt, frames + 1, ms + _view.LastFrameMs, Mathf.Max(worst, _view.LastFrameMs)));
        }
        if (_frames != _shotFrame - 1) return;
        GD.Print($"world view: {_quietFrames} quiet frames of {_quietMs / Mathf.Max(_quietFrames, 1):0.0000} ms; {_recuts.Count} changes of the walls: "
            + string.Join(", ", _recuts.Select(r => $"{r.Meshes} meshes in {r.Frames} frames, {r.Ms:0.0} ms, worst {r.Worst:0.0}")));
    }
}
