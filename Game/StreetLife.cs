using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// The people of the street around the works, a carter with a horse, a cat. Only to be looked at: they are not in the simulation, nobody of them enters the works, and they
/// stand still while the game does. They wear greys and browns, so that nobody takes them for the crew.
/// </summary>
public sealed partial class StreetLife : Node3D
{
    /// <summary>A way that people take.</summary>
    /// <param name="PerMinute">How many set out in a minute, by the hour of the day.</param>
    public sealed record Way(Func<float, float> PerMinute, params Vector3[] Points);

    /// <summary>The way of the carter.</summary>
    /// <param name="Every">Seconds from one time to the next.</param>
    /// <param name="Stop">Which of the points they wait at to load, or -1.</param>
    public sealed record Round(float Every, int Stop, params Vector3[] Points);

    private sealed class Walker
    {
        public required Node3D Root;
        public required CharacterModel Figure;
        public Curve3D? Path;
        public float At, Speed;
        /// <summary>How long they still stand and cheer once they are there, and which way they look.</summary>
        public float Cheers, Facing;
    }

    private const int People = 8;
    private const float Pace = 1.25f, Waits = 7;

    private readonly List<(Way Way, Curve3D Path, float Due)> _ways = new();
    private readonly List<Walker> _people = new();
    private readonly Random _luck = new(7);
    private Func<float> _hour = null!, _pace = null!;

    private Round? _round;
    private Curve3D? _drive;
    private Node3D? _horse, _dray, _load;
    private SteamScenery.HorseLegs _legs = null!;
    private Walker? _carter;
    private float _driven, _stop, _wait, _rest;
    private Node3D[] _wheels = Array.Empty<Node3D>();

    private (Node3D Whole, Node3D Sits, Node3D Goes, Node3D Tail, Node3D[] Legs)? _cat;
    private Vector3[] _places = Array.Empty<Vector3>();
    private int _place;
    private float _nap = 9, _time;

    /// <param name="hour">The hour of the day.</param>
    /// <param name="pace">How fast the game runs: 0 while it stands still.</param>
    /// <param name="cat">Where the cat likes to sit.</param>
    public static StreetLife Create(Func<float> hour, Func<float> pace, IEnumerable<Way> ways, Round? round = null, params Vector3[] cat)
    {
        var life = new StreetLife { Name = "StreetLife", _hour = hour, _pace = pace, _round = round, _places = cat };
        for (int i = 0; i < People; i++) life._people.Add(life.Person(Clothes(i), i));
        foreach (var way in ways) life._ways.Add((way, Smooth(way.Points), life._luck.NextSingle()));
        // Somebody is about already when one looks for the first time.
        for (int i = 0; i < life._ways.Count; i++)
        {
            var (way, path, _) = life._ways[i];
            if (way.PerMinute(hour()) > 0) life.SetOut(path, path.GetBakedLength() * (0.15f + 0.55f * life._luck.NextSingle()));
        }
        if (round != null) life.Harness(round);
        if (cat.Length > 0)
        {
            life._cat = SteamScenery.Cat();
            life._cat.Value.Whole.Position = cat[0];
            life._cat.Value.Whole.Scale = Vector3.One * 1.35f; // a little larger than life, or nobody finds it
            life.AddChild(life._cat.Value.Whole);
        }
        return life;
    }

    private static Outfit Clothes(int i)
    {
        Color[] coats = { new(0.27f, 0.22f, 0.18f), new(0.36f, 0.33f, 0.29f), new(0.20f, 0.19f, 0.20f), new(0.42f, 0.35f, 0.27f), new(0.30f, 0.28f, 0.27f) };
        var coat = coats[i % coats.Length];
        bool shawl = i % 2 == 1;
        return Outfits.Plain(coat) with
        {
            Size = 0.94f + 0.035f * (i * 3 % 4), Girth = 0.92f + 0.08f * (i * 2 % 4),
            Hat = shawl ? HatStyle.Kerchief : HatStyle.FlatCap, HatColor = shawl ? new(0.58f, 0.52f, 0.43f) : coat.Darkened(0.4f), HatTrim = new(0.50f, 0.45f, 0.38f),
            HairColor = i % 3 == 0 ? new(0.45f, 0.42f, 0.38f) : new(0.20f, 0.13f, 0.09f), Trousers = new(0.19f, 0.17f, 0.16f),
        };
    }

    private Walker Person(Outfit outfit, int variation)
    {
        var root = new Node3D { Visible = false };
        var figure = CharacterModel.Create(outfit, variation);
        root.AddChild(figure);
        AddChild(root);
        return new() { Root = root, Figure = figure };
    }

    /// <summary>A way through all the points, rounded at each.</summary>
    private static Curve3D Smooth(Vector3[] points)
    {
        var curve = new Curve3D();
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 before = points[Math.Max(i - 1, 0)], after = points[Math.Min(i + 1, points.Length - 1)], along = (after - before).Normalized();
            curve.AddPoint(points[i], -along * points[i].DistanceTo(before) * 0.3f, along * points[i].DistanceTo(after) * 0.3f);
        }
        return curve;
    }

    private static (Vector3 At, float Facing) On(Curve3D path, float at)
    {
        float length = path.GetBakedLength();
        var way = path.SampleBaked(Mathf.Min(at + 0.3f, length)) - path.SampleBaked(Mathf.Max(at - 0.3f, 0));
        return (path.SampleBaked(at), Mathf.Atan2(way.X, way.Z));
    }

    private void SetOut(Curve3D path, float at = 0)
    {
        int first = _luck.Next(_people.Count);
        for (int i = 0; i < _people.Count; i++)
            if (_people[(first + i) % _people.Count] is { Path: null } free)
            {
                (free.Path, free.At, free.Speed) = (path, at, Pace * (0.85f + 0.3f * _luck.NextSingle()));
                (free.Root.Position, float facing) = On(path, at);
                (free.Root.Rotation, free.Root.Visible) = (new(0, facing, 0), true);
                return;
            }
    }

    public override void _Process(double delta)
    {
        // At the highest speed they would only rush about.
        float dt = (float)delta * Mathf.Min(_pace(), 2.5f);
        if (dt <= 0) return;
        if (_comes.TryDequeue(out var come)) come();
        _time += dt;
        for (int i = 0; i < _ways.Count; i++)
        {
            var (way, path, due) = _ways[i];
            due += dt / 60 * way.PerMinute(_hour());
            if (due >= 1)
            {
                SetOut(path);
                due = -0.5f * _luck.NextSingle(); // not like a clock
            }
            _ways[i] = (way, path, due);
        }
        foreach (var p in _people)
        {
            if (p.Path is not { } path) continue;
            p.At += p.Speed * dt;
            if (p.At >= path.GetBakedLength() && p.Cheers > 0)
            {
                Cheer(p, path, dt);
                continue;
            }
            if (p.At >= path.GetBakedLength())
            {
                (p.Path, p.Root.Visible) = (null, false);
                continue;
            }
            Walk(p, On(path, p.At), dt);
        }
        if (_round != null) Drive(dt);
        if (_cat != null) Prowl(dt);
    }

    /// <summary>Whoever has an ear for it comes running from both ends of the street, stands before the works and cheers for so long.</summary>
    /// <param name="places">Where they stand.</param>
    /// <param name="from">The ends of the street.</param>
    /// <param name="facing">Which way they look, about Y.</param>
    public void Gather(IReadOnlyList<Vector3> places, IReadOnlyList<Vector3> from, float facing, float seconds)
    {
        // One in each frame: to make them all at once would be seen as a jerk, at the very moment of the win.
        for (int i = 0; i < places.Count; i++)
        {
            int n = i;
            _comes.Enqueue(() => Come(n, places[n], from[n % from.Count], facing, seconds));
        }
    }

    private readonly Queue<Action> _comes = new();

    private void Come(int i, Vector3 place, Vector3 from, float facing, float seconds)
    {
        var p = Person(Clothes(i + 3), i + 20);
        var start = from + new Vector3(0, 0, 0.7f * (i % 3 - 1));
        // They leave the way they came.
        (p.Path, p.At, p.Speed, p.Cheers, p.Facing) = (Smooth(new[] { start, start.Lerp(place, 0.6f), place }), 0, Pace * (2.0f + 0.5f * _luck.NextSingle()), seconds + 4 * _luck.NextSingle(), facing);
        p.Root.Position = start;
        p.Root.Visible = true;
        _people.Add(p);
    }

    private void Cheer(Walker p, Curve3D path, float dt)
    {
        p.At = path.GetBakedLength() + 1;
        p.Cheers -= dt;
        var place = path.SampleBaked(path.GetBakedLength());
        // Each hops in a time of their own, with a hand in the air.
        float own = p.Facing + place.X * 1.7f, hop = Mathf.Max(0, Mathf.Sin(_time * (5.2f + 0.9f * Mathf.Sin(place.X * 3)) + own * 5));
        p.Root.Rotation = new(0, Mathf.LerpAngle(p.Root.Rotation.Y, p.Facing, Mathf.Min(1, 6 * dt)), 0);
        p.Root.Position = place + Vector3.Up * 0.16f * hop;
        p.Figure.ReachTo = new(0.30f + 0.12f * Mathf.Sin(_time * 7 + own), 2.1f, 0.18f);
        p.Figure.Advance(dt, 0);
        if (p.Cheers > 0) return;
        p.Figure.ReachTo = null;
        var home = path.SampleBaked(0);
        (p.Path, p.At, p.Speed) = (Smooth(new[] { place, place.Lerp(home, 0.5f), home }), 0, Pace);
    }

    private static void Walk(Walker p, (Vector3 At, float Facing) goal, float dt)
    {
        float moved = p.Root.Position.DistanceTo(goal.At);
        (p.Root.Position, p.Root.Rotation) = (goal.At, new(0, goal.Facing, 0));
        p.Figure.Advance(dt, moved);
    }

    // ---- the carter ----

    private const float Behind = 3.0f; // from the horse to the middle of the dray

    private void Harness(Round round)
    {
        _drive = Smooth(round.Points);
        _stop = round.Stop < 0 ? -1 : _drive.GetClosestOffset(round.Points[round.Stop]);
        (_horse, _legs) = SteamScenery.Horse();
        (_dray, _wheels, _load) = SteamScenery.Dray();
        _carter = Person(Outfits.Plain(new(0.24f, 0.20f, 0.17f)) with { Size = 1.03f, Girth = 1.12f, Hat = HatStyle.Fedora, HatColor = new(0.17f, 0.13f, 0.10f), HatTrim = new(0.10f, 0.08f, 0.07f), FaceHair = FaceHair.Moustache, Trousers = new(0.20f, 0.17f, 0.15f) }, 40);
        foreach (var n in new[] { _horse, _dray }) AddChild(n);
        _rest = round.Every * 0.2f;
        Show(false);
    }

    private void Show(bool there)
    {
        _horse!.Visible = _dray!.Visible = _carter!.Root.Visible = there;
        if (there) _load!.Visible = _round!.Stop < 0; // what is fetched is not on it yet
    }

    private void Drive(float dt)
    {
        if (_rest > 0)
        {
            // Nobody drives at night.
            if (_hour() is < 6 or > 20.5f || (_rest -= dt) > 0) return;
            (_driven, _wait) = (Behind + 1.5f, _stop < 0 ? 0 : Waits);
            Show(true);
        }
        bool stands = _wait > 0 && _driven >= _stop;
        float moved = stands ? 0 : 1.15f * dt;
        if (stands && (_wait -= dt) < Waits / 3) _load!.Visible = true;
        _driven += moved;
        if (_driven >= _drive!.GetBakedLength())
        {
            Show(false);
            _rest = _round!.Every;
            return;
        }
        var (at, facing) = On(_drive, _driven);
        (_horse!.Position, _horse.Rotation) = (at, new(0, facing, 0));
        _legs.Step(moved, _time);
        // The dray turns where its own middle is, so that it follows in the bend.
        var (middle, _) = On(_drive, _driven - Behind);
        var pull = at - middle;
        (_dray!.Position, _dray.Rotation) = (middle, new(0, Mathf.Atan2(pull.X, pull.Z), 0));
        foreach (var w in _wheels) w.RotateX(moved / SteamScenery.DrayWheel);
        // They walk at the horse's head, on its left.
        var side = new Vector3(Mathf.Cos(facing), 0, -Mathf.Sin(facing));
        Walk(_carter!, (at + side * 0.85f + pull.Normalized() * 0.35f, facing), dt);
    }

    // ---- the cat ----

    private void Prowl(float dt)
    {
        var (whole, sits, goes, tail, legs) = _cat!.Value;
        tail.Rotation = new(0.25f + 0.1f * Mathf.Sin(_time * 0.9f), 0.5f * Mathf.Sin(_time * 1.6f), 0);
        bool walks = _nap <= 0;
        (sits.Visible, goes.Visible) = (!walks, walks);
        if (!walks)
        {
            if ((_nap -= dt) <= 0) _place = (_place + 1) % _places.Length;
            return;
        }
        var way = _places[_place] - whole.Position;
        float step = 0.9f * dt;
        if (way.Length() <= step)
        {
            whole.Position = _places[_place];
            _nap = 12 + 22 * _luck.NextSingle();
            return;
        }
        whole.Position += way.Normalized() * step;
        whole.Rotation = new(0, Mathf.Atan2(way.X, way.Z), 0);
        for (int i = 0; i < legs.Length; i++) legs[i].Rotation = new(0.55f * Mathf.Sin(_time * 11 + (i is 0 or 3 ? 0 : Mathf.Pi)), 0, 0);
    }
}
