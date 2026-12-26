using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Iron posts that carry long steam pipes overhead. They follow the pipes and not a plan: whenever a pipe is laid or taken away each long run gets its posts anew, beside it, where
/// the floor below is free up to the pipe. Only to look at: nobody bumps into them, and nothing rests on them.
/// </summary>
public sealed partial class PipePosts : Node3D
{
    /// <summary>A run of so many cells wants a post, and one more for every <see cref="Apart"/> further.</summary>
    private const int Long = 5, Apart = 4;
    /// <summary>How far beside the pipe a post stands, and how high above the floor a pipe must be to have one.</summary>
    private const float Beside = 0.62f, High = 2;

    private Simulation _sim = null!;
    private string[] _kinds = [];
    private int _known = -1;
    private readonly List<(Vector3 Foot, float Turn, float High)> _posts = new();
    private double _wait;

    public static PipePosts Create(Simulation sim, params string[] kinds) => new() { Name = "PipePosts", _sim = sim, _kinds = kinds };

    public override void _Process(double delta)
    {
        if ((_wait -= delta) > 0) return;
        _wait = 0.5;
        var kinds = _kinds.Where(k => _sim.Networks.Catalog.TryKindId(k, out _)).Select(k => _sim.Networks.Catalog.KindId(k)).ToHashSet();
        var cells = _sim.Networks.Segments.Where(s => kinds.Contains(s.Kind)).Select(s => s.Cell).ToHashSet();
        int now = cells.Aggregate(cells.Count, (sum, c) => unchecked(sum + HashCode.Combine(c.X, c.Y, c.Z, 7)));
        // A machine that comes to stand where a post is moves it as well. Only machines: loose things come and go all the time.
        foreach (var m in _sim.Machines.All) if (m.Entity is { } e) now = unchecked(now + HashCode.Combine(e.Cell.X, e.Cell.Y, e.Cell.Z));
        if (now == _known) return;
        _known = now;
        var posts = Runs(cells).SelectMany(PostsOf).ToList();
        if (posts.SequenceEqual(_posts)) return; // nothing is built that stands there already
        _posts.Clear();
        _posts.AddRange(posts);
        foreach (var old in GetChildren()) { RemoveChild(old); old.QueueFree(); }
        foreach (var (foot, turn, high) in posts)
        {
            var post = SteamProps.PipePost(high, Beside);
            (post.Position, post.RotationDegrees) = (foot, new(0, turn, 0));
            AddChild(post);
        }
    }

    /// <summary>All straight level runs that are long enough, each as its cells in order.</summary>
    private static IEnumerable<List<Int3>> Runs(HashSet<Int3> cells)
    {
        foreach (var way in new[] { new Int3(1, 0, 0), new Int3(0, 0, 1) })
            foreach (var first in cells.Where(c => !cells.Contains(new(c.X - way.X, c.Y, c.Z - way.Z))).OrderBy(c => (c.Y, c.Z, c.X)))
            {
                var run = new List<Int3>();
                for (var c = first; cells.Contains(c); c = new(c.X + way.X, c.Y, c.Z + way.Z)) run.Add(c);
                if (run.Count >= Long) yield return run;
            }
    }

    private IEnumerable<(Vector3 Foot, float Turn, float High)> PostsOf(List<Int3> run)
    {
        bool alongX = run[1].X != run[0].X;
        int posts = 1 + (run.Count - Long) / Apart;
        for (int i = 0; i < posts; i++)
        {
            float best = (run.Count - 1) * (i + 1f) / (posts + 1);
            // As near to the even place as the floor allows, not beside a machine if it can be helped, and behind the pipe rather than before it.
            foreach (int k in Enumerable.Range(1, run.Count - 2).OrderBy(k => IsOverMachine(run[k])).ThenBy(k => Mathf.Abs(k - best)))
                if (new[] { -1, 1 }.Select(side => (Side: side, Floor: FloorBeside(run[k], alongX, side))).FirstOrDefault(p => p.Floor != null) is { Floor: { } floor } place)
                {
                    float high = run[k].Y + 0.5f - floor;
                    if (high < High) break;
                    yield return (new(run[k].X + 0.5f, floor, run[k].Z + 0.5f), (alongX ? 0 : 90) + (place.Side < 0 ? 180 : 0), high);
                    break;
                }
        }
    }

    private bool IsOverMachine(Int3 pipe)
    {
        for (int y = pipe.Y - 1; y > pipe.Y - 12 && !_sim.World.IsFullSolid(new(pipe.X, y, pipe.Z)); y--)
            if (_sim.Entities.At(new(pipe.X, y, pipe.Z)).Any(e => _sim.Machines.Of(e) != null)) return true;
        return false;
    }

    /// <summary>The height of the floor in the cell beside this one, if everything from there up to the pipe is empty.</summary>
    private float? FloorBeside(Int3 pipe, bool alongX, int side)
    {
        var at = alongX ? new Int3(pipe.X, pipe.Y, pipe.Z + side) : new Int3(pipe.X + side, pipe.Y, pipe.Z);
        for (int down = 0; down < 12; down++, at = new(at.X, at.Y - 1, at.Z))
        {
            if (_sim.World.IsFullSolid(at)) return at.Y + 1;
            if (_sim.World.GetSolid(at) != MaterialTable.Air || _sim.Entities.At(at).Any(e => _sim.Machines.Of(e) != null) || _sim.Networks.Segments.Any(s => s.Cell == at)) return null;
        }
        return null;
    }
}
