using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// A simple figure dressed by an <see cref="Outfit"/> and animated in code. It stands at the origin and
/// faces +Z, so its right hand is on the -X side. All poses are described by where the hands and
/// feet are; knees and elbows follow from that, which keeps feet on the ground and hands on tools.
/// </summary>
public partial class CharacterModel : Node3D
{
    // Joints of a figure of size 1, in metres.
    private const float HipY = 0.785f, HipX = 0.085f, Thigh = 0.36f, Shin = 0.34f, Ankle = 0.09f;
    private const float ShoulderY = 0.385f, NeckY = 0.49f, UpperArm = 0.27f, Forearm = 0.25f;
    /// <summary>From the ankle forwards to the ball of the foot, about which the heel lifts.</summary>
    private const float Ball = 0.11f;

    private sealed record Limb(Node3D Upper, Node3D Lower, Node3D End);

    /// <summary>One moment of a movement. Positions are in the space of the model; angles in radians.</summary>
    private struct Pose
    {
        /// <summary>Shift of the hips from standing upright.</summary>
        public Vector3 Hips;
        public float HipTurn, Lean, Turn, Sway;
        public float Nod, Look;
        public Vector3 FootL, FootR;
        public float FootPitchL, FootPitchR;
        public Vector3 HandL, HandR;
        /// <summary>Direction of the tool: 0 is straight up, positive tips it forwards; then turned to the left by ToolTurn.</summary>
        public float ToolTip, ToolTurn, ToolRoll;
        /// <summary>1 when the left hand is on the tool too.</summary>
        public float BothHands;

        public static Pose Lerp(in Pose a, in Pose b, float t) => new()
        {
            Hips = a.Hips.Lerp(b.Hips, t),
            HipTurn = Mathf.Lerp(a.HipTurn, b.HipTurn, t),
            Lean = Mathf.Lerp(a.Lean, b.Lean, t),
            Turn = Mathf.Lerp(a.Turn, b.Turn, t),
            Sway = Mathf.Lerp(a.Sway, b.Sway, t),
            Nod = Mathf.Lerp(a.Nod, b.Nod, t),
            Look = Mathf.Lerp(a.Look, b.Look, t),
            FootL = a.FootL.Lerp(b.FootL, t),
            FootR = a.FootR.Lerp(b.FootR, t),
            FootPitchL = Mathf.Lerp(a.FootPitchL, b.FootPitchL, t),
            FootPitchR = Mathf.Lerp(a.FootPitchR, b.FootPitchR, t),
            HandL = a.HandL.Lerp(b.HandL, t),
            HandR = a.HandR.Lerp(b.HandR, t),
            ToolTip = Mathf.Lerp(a.ToolTip, b.ToolTip, t),
            ToolTurn = Mathf.Lerp(a.ToolTurn, b.ToolTurn, t),
            ToolRoll = Mathf.Lerp(a.ToolRoll, b.ToolRoll, t),
            BothHands = Mathf.Lerp(a.BothHands, b.BothHands, t),
        };
    }

    /// <summary>One key of the scoop; angles in degrees for readability.</summary>
    private readonly record struct ScoopKey(float At, Vector3 Hand, float Tip, float ToolTurn, float Roll, float Lean, float Turn, float Drop, float Forward);

    // Starts and ends with the throw, because that is when the snow leaves the shovel in the simulation.
    private static readonly ScoopKey[] Scoop =
    {
        new(0.00f, new(-0.05f, 1.00f, 0.22f), 74, 78, 0, -2, 38, 0.02f, 0.00f),
        new(0.12f, new(-0.04f, 1.02f, 0.22f), 70, 86, 70, 0, 42, 0.02f, 0.00f),
        new(0.32f, new(-0.16f, 1.02f, 0.10f), 118, 4, 0, 14, -8, 0.04f, -0.03f),
        new(0.46f, new(-0.14f, 0.82f, 0.36f), 122, 0, 0, 34, 0, 0.13f, 0.08f),
        new(0.58f, new(-0.15f, 0.70f, 0.28f), 104, 0, 0, 32, 0, 0.16f, 0.05f),
        new(0.76f, new(-0.17f, 0.90f, 0.16f), 84, 14, 0, 10, 4, 0.05f, 0.00f),
        new(0.90f, new(-0.08f, 0.99f, 0.20f), 76, 58, 0, 0, 28, 0.02f, 0.00f),
    };
    /// <summary>Where in the scoop the blade picks up its load.</summary>
    private const float LoadAt = 0.52f;
    /// <summary>The end of the throw, and the moment the shovel is back in front.</summary>
    private const float SwingOut = 0.12f, ReadyAt = 0.32f;
    /// <summary>A scoop is never shown faster than this; quicker work shows one swing for several scoops.</summary>
    private const float MinScoopSeconds = 0.8f;

    private readonly Dictionary<Color, StandardMaterial3D> _paints = new();
    private Outfit _outfit = null!;
    private Node3D _torso = null!, _head = null!, _skirt = null!;
    private Node3D? _scarfTail;
    private readonly List<MeshInstance3D> _skirtParts = new();
    private float _hem, _hemDepth;
    /// <summary>How far the hem moves with a blend shape of the skirt fully on; more than is ever used.</summary>
    private const float SkirtPush = 1f;
    private Limb _legL = null!, _legR = null!, _armL = null!, _armR = null!;

    private HeldTool? _tool;
    private Node3D? _toolNode, _spareShovel;
    private OmniLight3D? _light;
    private MeshInstance3D _load = null!, _clod = null!;
    private Vector3 _clodFrom, _clodVelocity;
    private float _clodAge = 1;

    private float _clock, _speed, _stride, _groundL, _groundR;
    private float _walk, _work, _scoop, _scoopRate;
    private bool _firstScoop;
    private Sim.Int3? _job;

    /// <summary>Is it standing at a job and using its tool?</summary>
    public bool Working { get; private set; }
    /// <summary>Seconds between two throws.</summary>
    public float ScoopSeconds { get; set; } = 1f;
    /// <summary>Colour of what is on the shovel.</summary>
    public Color LoadColor
    {
        set => ((StandardMaterial3D)_load.Mesh.SurfaceGetMaterial(0)).AlbedoColor = value;
    }

    /// <summary>The left hand, which no tool needs while walking: for other things that are carried. Its -Y runs on along the forearm.</summary>
    public Node3D FreeHand => _armL.End;
    /// <summary>
    /// Something to work on with the free hand, in the space of the figure, or null. The figure leans or bends down to
    /// it as far as needed.
    /// </summary>
    public Vector3? ReachTo { get; set; }
    /// <summary>Is it on a ladder, a hand's reach before it, instead of on its feet? Hands and feet then go from rung to rung as it rises.</summary>
    public bool Climbing { get; set; }
    /// <summary>Is it on hands and knees, in a place one cell high?</summary>
    public bool Crawling { get; set; }
    private float _climb, _rungs, _crawl, _creep;
    private Vector3 _reachAt;
    private float _reach;
    private bool _reaching;

    /// <summary>What is in the hands; may be changed at any time.</summary>
    public HeldTool? Tool
    {
        get => _tool;
        set
        {
            if (_tool == value && (_toolNode != null || value == null)) return;
            _toolNode?.QueueFree();
            _toolNode = null;
            _light = null;
            _tool = value;
            _load.Visible = false;
            _scoop = 0;
            if (value == null) return;
            _toolNode = value.Build();
            AddChild(_toolNode);
            if (value.Glow is not { } glow) return;
            _light = new OmniLight3D
            {
                Position = new Vector3(0, glow.Along, 0), LightColor = glow.Color, LightEnergy = glow.Energy, OmniRange = glow.Range,
            };
            _toolNode.AddChild(_light);
        }
    }

    /// <param name="variation">Any number; keeps several characters from moving in step.</param>
    public static CharacterModel Create(Outfit outfit, int variation = 0)
    {
        var model = new CharacterModel
        {
            Name = "Figure", _outfit = outfit, Scale = Vector3.One * outfit.Size,
            _clock = variation * 2.3f, _stride = variation * 0.37f % 1,
        };
        model.BuildBody();
        model.BuildHead();
        model.Tool = outfit.Tool;
        model.Advance(0, 0);
        return model;
    }

    // ---- animation ----

    /// <summary>Moves on by one frame.</summary>
    /// <param name="moved">Metres covered on the ground since the last frame; the steps keep pace with it.</param>
    /// <param name="ground">Height of the ground above the origin at a point of the model, where it is not level.</param>
    /// <param name="risen">Metres the origin itself went up since the last frame.</param>
    public void Advance(float dt, float moved, Func<Vector3, float?>? ground = null, float risen = 0)
    {
        _clock += dt;
        moved /= _outfit.Size;
        if (dt > 0) _speed = Mathf.Lerp(_speed, Mathf.Min(moved / dt, 5f), 1 - Mathf.Exp(-14 * dt));
        _walk = Approach(_walk, Mathf.SmoothStep(0.05f, 0.6f, _speed), 14, dt);
        _work = Mathf.MoveToward(_work, Working ? 1 : 0, dt / 0.3f);

        var idle = Idle();
        var pose = Pose.Lerp(idle, Walking(moved), _walk);
        CarryTool(ref pose);

        var job = _tool is { Work: not ToolWork.None } ? _tool : HeldTools.Shovel;
        if (job.Work == ToolWork.Scoop)
        {
            StepScoop(dt);
            if (_work > 0) pose = Pose.Lerp(pose, Scooping(), Mathf.SmoothStep(0, 1, _work));
        }
        else if (_work > 0)
        {
            // Lean into the machine and rock with it.
            pose.Lean += _work * (0.16f + 0.04f * Mathf.Sin(_clock * 7));
            pose.Hips.Z += _work * 0.02f * Mathf.Sin(_clock * 7);
        }
        _climb = Mathf.MoveToward(_climb, Climbing ? 1 : 0, dt / 0.2f);
        if (_climb > 0)
        {
            _rungs = Mathf.PosMod(_rungs + risen / _outfit.Size, 2 * ClimbModels.Rung);
            pose = Pose.Lerp(pose, OnRungs(), Mathf.SmoothStep(0, 1, _climb));
            (ground, risen) = (null, 0);
        }
        _crawl = Mathf.MoveToward(_crawl, Crawling ? 1 : 0, dt / 0.35f);
        if (_crawl > 0)
        {
            _creep = (_creep + moved / 0.44f) % 1;
            pose = Pose.Lerp(pose, OnHandsAndKnees(), Mathf.SmoothStep(0, 1, _crawl));
        }
        ShowTools(job);
        ReachOut(ref pose, dt);

        FollowGround(ref pose, ground, risen, dt);
        Apply(pose, job);
        StepClod(dt);

        if (_light != null && _tool?.Glow is { } glow)
            _light.LightEnergy = glow.Energy * (1 + 0.10f * Mathf.Sin(_clock * 11) + 0.07f * Mathf.Sin(_clock * 17.3f));
    }

    private static float Approach(float value, float goal, float rate, float dt) => Mathf.Lerp(value, goal, 1 - Mathf.Exp(-rate * dt));

    private Pose Idle()
    {
        float breath = Mathf.Sin(_clock * 1.9f), shift = Mathf.Sin(_clock * 0.55f);
        // Now and then a look around, otherwise straight ahead.
        float look = Mathf.Sin(_clock * 0.43f) * Mathf.SmoothStep(0.2f, 0.8f, Mathf.Sin(_clock * 0.31f));
        float armX = 0.27f * ArmSpread;
        return new Pose
        {
            Hips = new Vector3(0.012f * shift, -0.006f + 0.004f * breath, 0),
            Lean = 0.02f + 0.012f * breath,
            Sway = -0.02f * shift,
            Look = 0.55f * look,
            Nod = 0.03f * breath,
            FootL = new Vector3(0.11f, 0, 0.03f),
            FootR = new Vector3(-0.11f, 0, -0.02f),
            HandL = new Vector3(armX, 0.675f + 0.006f * breath, 0.06f),
            HandR = new Vector3(-armX, 0.675f + 0.006f * breath, 0.06f),
        };
    }

    /// <summary>
    /// Walk and jog in one: with speed the steps get longer and the feet spend less time on the ground.
    /// A foot on the ground moves back exactly as fast as the body moves forwards, so it does not slide.
    /// </summary>
    private Pose Walking(float moved)
    {
        float pace = Mathf.Clamp((_speed - 0.8f) / 2.4f, 0, 1); // 0 a stroll, 1 a jog
        float onGround = Mathf.Lerp(0.62f, 0.36f, pace);
        float reach = Mathf.Lerp(0.42f, 0.62f, pace) * Mathf.Clamp(_speed / 0.8f, 0.4f, 1f); // travel of a foot while on the ground
        _stride = (_stride + moved * onGround / reach) % 1f;

        var (footL, pitchL) = Foot(_stride, onGround, reach, pace);
        var (footR, pitchR) = Foot((_stride + 0.5f) % 1f, onGround, reach, pace);
        // How far the left leg is ahead, from -1 to 1.
        float ahead = Mathf.Cos(Mathf.Tau * _stride);
        // Twice per cycle; highest over the standing leg when strolling, lowest there when jogging.
        float bob = Mathf.Cos(2 * Mathf.Tau * (_stride - onGround / 2));
        float swing = Mathf.Lerp(0.14f, 0.21f, pace), armX = 0.27f * ArmSpread;
        float handY = Mathf.Lerp(0.70f, 0.87f, pace), handZ = Mathf.Lerp(0.07f, 0.17f, pace), rise = Mathf.Lerp(0.04f, 0.10f, pace);
        return new Pose
        {
            Hips = new Vector3(0, Mathf.Lerp(-0.030f, -0.055f, pace) + bob * Mathf.Lerp(0.014f, -0.026f, pace), 0),
            HipTurn = -0.14f * ahead,
            Lean = Mathf.Lerp(0.05f, 0.17f, pace),
            Turn = 0.16f * ahead,
            Sway = 0.03f * Mathf.Sin(Mathf.Tau * _stride),
            FootL = footL + new Vector3(0.075f, 0, 0),
            FootR = footR + new Vector3(-0.075f, 0, 0),
            FootPitchL = pitchL,
            FootPitchR = pitchR,
            HandL = new Vector3(armX, handY - rise * ahead, handZ - swing * ahead),
            HandR = new Vector3(-armX, handY + rise * ahead, handZ + swing * ahead),
        };
    }

    /// <summary>On a ladder: the left hand and the right foot stay on their rungs while the other two take the next but one, and then the other way round.</summary>
    private Pose OnRungs()
    {
        float phase = _rungs / (2 * ClimbModels.Rung);
        // What holds on stays at its height in the world, so it goes down as the body goes up.
        static float Along(float p) => ClimbModels.Rung * (p < 0.5f ? 0.5f - 2 * p : 2 * p - 1.5f);
        float one = Along(phase), two = Along((phase + 0.5f) % 1), z = ClimbModels.Reach / _outfit.Size;
        return new Pose
        {
            Hips = new Vector3(0, -0.02f, 0.02f),
            Lean = 0.05f,
            Nod = -0.15f,
            Turn = 0.10f * (one - two),
            FootL = new Vector3(0.10f, 0.20f + two, z - 0.14f),
            FootR = new Vector3(-0.10f, 0.20f + one, z - 0.14f),
            HandL = new Vector3(0.16f, 1.22f + one, z - 0.03f),
            HandR = new Vector3(-0.16f, 1.22f + two, z - 0.03f),
        };
    }

    /// <summary>The left hand goes ahead with the right knee, and then the other way round; what is on the ground stays where it is. Nothing of it is higher than a metre.</summary>
    private Pose OnHandsAndKnees()
    {
        // On the ground for half of the time, going back by as much as the body gets on.
        static (float Z, float Y) Limb(float p) => p < 0.5f ? (0.11f - 0.44f * p, 0) : (-0.11f + 0.44f * (p - 0.5f), 0.05f * Mathf.Sin(Mathf.Tau * (p - 0.5f)));
        var (one, two) = (Limb(_creep), Limb((_creep + 0.5f) % 1));
        return new Pose
        {
            Hips = new Vector3(0, -0.36f, -0.17f),
            Lean = 1.32f,
            Nod = -0.45f,
            Turn = 0.4f * (two.Z - one.Z),
            FootL = new Vector3(0.10f, two.Y, two.Z - 0.52f),
            FootR = new Vector3(-0.10f, one.Y, one.Z - 0.52f),
            FootPitchL = 1.1f,
            FootPitchR = 1.1f,
            HandL = new Vector3(0.17f, 0.05f + one.Y, 0.26f + one.Z),
            HandR = new Vector3(-0.17f, 0.05f + two.Y, 0.26f + two.Z),
            ToolTip = Mathf.Pi / 2,
        };
    }

    /// <summary>One foot in its cycle, which starts when the heel comes down in front.</summary>
    private static (Vector3 At, float Pitch) Foot(float phase, float onGround, float reach, float pace)
    {
        float strike = -0.28f, pushOff = Mathf.Lerp(0.55f, 0.75f, pace);
        if (phase < onGround)
        {
            float t = phase / onGround;
            float pitch = strike * (1 - Mathf.SmoothStep(0, 0.2f, t)) + pushOff * Mathf.SmoothStep(0.55f, 1, t);
            return (new Vector3(0, 0, reach * (0.5f - t)), pitch);
        }
        float s = (phase - onGround) / (1 - onGround);
        float lift = Mathf.Lerp(0.05f, 0.13f, pace) * Mathf.Sin(Mathf.Pi * s);
        float tip = Mathf.Lerp(pushOff, strike, Mathf.SmoothStep(0.1f, 0.95f, s));
        return (new Vector3(0, lift, reach * (Mathf.SmoothStep(0, 1, s) - 0.5f)), tip);
    }

    /// <summary>Puts the hands where the carried tool needs them.</summary>
    private void CarryTool(ref Pose pose)
    {
        float swing = pose.HandR.Z - 0.07f, bounce = pose.Hips.Y;
        switch (_tool?.Hold)
        {
            case ToolHold.Shoulder:
                pose.HandR = new Vector3(-0.21f * ArmSpread, 0.98f + bounce, 0.25f + 0.12f * swing);
                pose.ToolTip = Mathf.DegToRad(-40) + 0.10f * swing + pose.Lean * 0.5f;
                pose.ToolTurn = Mathf.DegToRad(12);
                break;
            case ToolHold.Hang:
                pose.HandR = new Vector3(-0.33f * ArmSpread, 0.92f + bounce, 0.24f + 0.25f * swing);
                pose.ToolTip = Mathf.Pi + 0.5f * swing + 0.05f * Mathf.Sin(_clock * 1.4f); // hangs down, with a little pendulum
                break;
            case ToolHold.Raise:
                pose.HandR = new Vector3(-0.37f * ArmSpread, 1.16f + bounce, 0.22f + 0.15f * swing);
                pose.ToolTip = 0.22f + 0.03f * Mathf.Sin(_clock * 1.4f);
                pose.ToolTurn = 0.3f;
                break;
            case ToolHold.Push:
                pose.HandR = new Vector3(-0.20f, 0.88f, 0.34f);
                pose.HandL = new Vector3(0.20f, 0.88f, 0.34f);
                pose.ToolTip = Mathf.DegToRad(130);
                pose.Turn *= 0.3f;
                pose.Lean += 0.06f;
                break;
        }
    }

    /// <summary>Stretches the free hand out to <see cref="ReachTo"/>. Even the shortest job shows the whole movement.</summary>
    private void ReachOut(ref Pose pose, float dt)
    {
        if (ReachTo is { } at) (_reachAt, _reaching) = (at, true);
        else if (_reach >= 1) _reaching = false;
        _reach = Mathf.MoveToward(_reach, _reaching ? 1 : 0, dt / (_reaching ? 0.18f : 0.32f));
        if (_reach <= 0) return;

        float t = Mathf.SmoothStep(0, 1, _reach), low = Mathf.Clamp((0.95f - _reachAt.Y) / 0.85f, 0, 1);
        pose.Lean += t * (0.10f + 0.85f * low);
        pose.Hips += t * new Vector3(0, -0.24f * low, -0.10f * low);
        pose.Turn += t * -0.20f; // the left shoulder comes forward
        pose.Look *= 1 - t;
        pose.Nod += t * 0.15f * low;
        // A small turn of the hand at the end, as if working a handle.
        var hand = _reachAt + new Vector3(0.02f * Mathf.Sin(_clock * 9), 0.02f * Mathf.Cos(_clock * 9), 0) * t;
        pose.HandL = pose.HandL.Lerp(hand, t);
        pose.BothHands *= 1 - t;
    }

    /// <summary>
    /// Tells the figure what it is digging at, or null if it is not digging. To be called every frame;
    /// each new spot starts a new scoop, as it does in the simulation.
    /// </summary>
    public void Work(Sim.Int3? spot)
    {
        if (spot == _job) return;
        _job = spot;
        bool was = Working;
        Working = spot != null;
        if (_scoop > 0.8f)
        {
            // The simulation was a moment quicker than the animation: throw now.
            if (was) Release();
            _scoop = 0;
        }
        _load.Visible = false;
        if (!Working) return;
        if (_work <= 0) { _scoop = 0; _firstScoop = true; }
        // From wherever the arms are now, arrive at the throw at the right time.
        _scoopRate = (1 - _scoop) / SwingSeconds;
    }

    /// <summary>One swing; if the work is quicker than a swing can be shown, several scoops fit into it.</summary>
    private float SwingSeconds
    {
        get
        {
            float seconds = Mathf.Max(ScoopSeconds, 0.05f);
            return seconds * Mathf.Ceil(MinScoopSeconds / seconds);
        }
    }

    private void StepScoop(float dt)
    {
        if (!Working)
        {
            // The last throw swings out, but does not reach for more.
            if (_scoop < SwingOut) _scoop = Mathf.Min(_scoop + dt / SwingSeconds, SwingOut);
            return;
        }
        _scoop += dt * _scoopRate;
        if (_scoop >= 1)
        {
            _scoop -= 1;
            _scoopRate = 1 / SwingSeconds;
            _firstScoop = false;
            Release();
        }
        _load.Visible = _scoop > LoadAt;
    }

    private Pose Scooping()
    {
        // The first scoop has no throw before it, so it starts by reaching out.
        float at = _firstScoop ? Mathf.Max(_scoop, ReadyAt) : _scoop;
        int next = 0;
        while (next < Scoop.Length && Scoop[next].At <= at) next++;
        var a = Scoop[next - 1];
        var b = Scoop[next % Scoop.Length];
        float end = next < Scoop.Length ? b.At : 1f;
        float t = Mathf.SmoothStep(0, 1, (at - a.At) / (end - a.At));
        float Mix(float p, float q) => Mathf.Lerp(p, q, t);
        float turn = Mathf.DegToRad(Mix(a.Turn, b.Turn)), lean = Mathf.DegToRad(Mix(a.Lean, b.Lean));
        return new Pose
        {
            Hips = new Vector3(0, -0.02f - Mix(a.Drop, b.Drop), 0.02f + Mix(a.Forward, b.Forward)),
            HipTurn = turn * 0.4f,
            Lean = lean,
            Turn = turn,
            Nod = lean * -0.2f,
            FootL = new Vector3(0.13f, 0, 0.19f),
            FootR = new Vector3(-0.14f, 0, -0.16f),
            FootPitchR = 0.15f + 0.2f * Mathf.Max(turn, 0),
            HandR = a.Hand.Lerp(b.Hand, t),
            HandL = new Vector3(0.25f, 0.9f, 0.3f),
            ToolTip = Mathf.DegToRad(Mix(a.Tip, b.Tip)),
            ToolTurn = Mathf.DegToRad(Mix(a.ToolTurn, b.ToolTurn)),
            ToolRoll = Mathf.DegToRad(Mix(a.Roll, b.Roll)),
            BothHands = 1,
        };
    }

    /// <summary>Whoever carries something else takes out a shovel for as long as the digging lasts.</summary>
    private void ShowTools(HeldTool job)
    {
        bool spare = job != _tool && _work > 0.4f;
        if (spare && _spareShovel == null) AddChild(_spareShovel = job.Build());
        if (_spareShovel != null) _spareShovel.Visible = spare;
        if (_toolNode != null) _toolNode.Visible = !spare;
    }

    /// <summary>On stairs each foot finds its own tread, and the hips settle between the two.</summary>
    private void FollowGround(ref Pose pose, Func<Vector3, float?>? ground, float risen, float dt)
    {
        float Follow(float height, Vector3 foot)
        {
            // The toes decide, so that they do not end up inside the next step.
            var at = (foot + new Vector3(0, 0, Ball)) * _outfit.Size;
            if (ground?.Invoke(at) is not { } goal) return Approach(height, 0, 22, dt);
            // A foot that stands stays at its height in the world while the body rises past it.
            return Approach(height - risen / _outfit.Size, goal / _outfit.Size, 30, dt);
        }
        _groundL = Follow(_groundL, pose.FootL);
        _groundR = Follow(_groundR, pose.FootR);
        pose.FootL.Y += _groundL;
        pose.FootR.Y += _groundR;
        float hips = Mathf.Lerp((_groundL + _groundR) / 2, Mathf.Min(_groundL, _groundR), 0.4f);
        pose.Hips.Y += hips;
        pose.HandL.Y += hips;
        pose.HandR.Y += hips;
    }

    private void Apply(in Pose pose, HeldTool job)
    {
        var hips = new Vector3(0, HipY, 0) + pose.Hips;
        var hipTurn = new Basis(Vector3.Up, pose.HipTurn);
        var body = new Basis(Vector3.Up, pose.Turn) * new Basis(Vector3.Right, pose.Lean) * new Basis(Vector3.Back, pose.Sway);
        _torso.Transform = new Transform3D(body, hips);
        float breath = 1 + 0.012f * Mathf.Sin(_clock * 1.9f);
        _torso.Scale = new Vector3(1, 1, breath);

        _skirt.Transform = new Transform3D(hipTurn * new Basis(Vector3.Right, pose.Lean * 0.25f), hips);

        // The head stays more level and more forward-looking than the body.
        _head.Transform = new Transform3D(
            new Basis(Vector3.Up, pose.Turn * 0.4f + pose.Look) * new Basis(Vector3.Right, pose.Lean * 0.45f + pose.Nod),
            hips + body * new Vector3(0, NeckY, 0));
        if (_scarfTail != null) _scarfTail.Rotation = new Vector3(-0.12f - pose.Lean * 0.8f - 0.10f * _walk * (1 + Mathf.Sin(_stride * Mathf.Tau * 2)), 0, 0.1f);

        float hipX = HipX * Mathf.Min(_outfit.Girth, 1);
        PlaceLeg(_legL, hips + hipTurn * new Vector3(hipX, 0, 0), pose.FootL, pose.FootPitchL, 0.12f);
        PlaceLeg(_legR, hips + hipTurn * new Vector3(-hipX, 0, 0), pose.FootR, pose.FootPitchR, -0.12f);
        SpreadSkirt();

        float shoulder = 0.170f * _outfit.Girth;
        var shoulderR = hips + body * new Vector3(-shoulder, ShoulderY, 0);
        var shoulderL = hips + body * new Vector3(shoulder, ShoulderY, 0);

        var handR = PlaceArm(_armR, shoulderR, pose.HandR, new Vector3(-0.35f, -0.8f, -0.6f));
        var grip = new Transform3D(
            new Basis(Vector3.Up, pose.ToolTurn) * new Basis(Vector3.Right, pose.ToolTip) * new Basis(Vector3.Up, pose.ToolRoll), handR);
        if (_toolNode != null) _toolNode.Transform = grip;
        if (_spareShovel != null) _spareShovel.Transform = grip;
        _load.Transform = grip * new Transform3D(Basis.Identity, new Vector3(0, job.Reach, -0.05f));

        var handL = pose.HandL;
        if (pose.BothHands > 0)
        {
            // As far down the shaft as the left arm can reach.
            float along = 0.56f;
            while (along > 0.2f && (grip * new Vector3(0, along, 0)).DistanceTo(shoulderL) > UpperArm + Forearm) along -= 0.02f;
            handL = handL.Lerp(grip * new Vector3(0, along, 0), pose.BothHands);
        }
        PlaceArm(_armL, shoulderL, handL, new Vector3(0.35f, -0.8f, -0.6f));
    }

    /// <summary>How much the coat gives way at a height: not at the waist, fully from halfway down, so that it hangs straight below a knee.</summary>
    private float SkirtGive(float y) => Mathf.Clamp((0.06f - y) / (0.06f - 0.55f * _hem), 0, 1);

    /// <summary>Pushes the front and back of the coat out as far as the legs need, so that they do not poke through.</summary>
    private void SpreadSkirt()
    {
        float front = 0, back = 0;
        var toSkirt = _skirt.Transform.AffineInverse();
        foreach (var leg in new[] { _legL, _legR })
        {
            Vector3 hip = toSkirt * leg.Upper.Position, knee = toSkirt * leg.Lower.Position, ankle = toSkirt * leg.End.Position;
            for (float along = 0.25f; along < 1; along += 0.25f)
                if (hip.Lerp(knee, along) is var thigh && thigh.Y > _hem) Check(thigh);
            if (knee.Y > _hem) { Check(knee); Check(knee.Lerp(ankle, Mathf.Clamp((_hem - knee.Y) / (ankle.Y - knee.Y), 0, 1))); }
            else Check(hip.Lerp(knee, Mathf.Clamp((_hem - hip.Y) / (knee.Y - hip.Y), 0, 1)));
        }
        foreach (var part in _skirtParts)
        {
            part.SetBlendShapeValue(0, Mathf.Min(front, 0.36f) / SkirtPush);
            part.SetBlendShapeValue(1, Mathf.Min(back, 0.36f) / SkirtPush);
        }

        void Check(Vector3 p)
        {
            // Off the middle, where the legs are, the coat is less deep than in the middle.
            float share = Mathf.Max(SkirtGive(p.Y), 0.3f), room = 0.75f * _hemDepth - 0.085f * _outfit.Girth;
            front = Mathf.Max(front, (p.Z - room) / share);
            back = Mathf.Max(back, (-p.Z - room) / share);
        }
    }

    private static void PlaceLeg(Limb leg, Vector3 hip, Vector3 foot, float pitch, float outwards)
    {
        // The foot tips about its ball while the heel is up, and about the heel when that comes down first.
        float pivot = pitch > 0 ? Ball : 0;
        var turned = new Basis(Vector3.Up, outwards) * new Basis(Vector3.Right, pitch);
        var ankle = foot + new Vector3(0, 0, pivot) + turned * new Vector3(0, Ankle, -pivot);
        Reach(leg, hip, ankle, Thigh, Shin, new Vector3(outwards, 0, 1), out var end);
        leg.End.Transform = new Transform3D(turned, end);
    }

    /// <summary>Returns where the hand ended up, which is closer than asked for if that was out of reach.</summary>
    private static Vector3 PlaceArm(Limb arm, Vector3 shoulder, Vector3 hand, Vector3 elbow)
    {
        Reach(arm, shoulder, hand, UpperArm, Forearm, elbow, out var end);
        arm.End.Transform = new Transform3D(arm.Lower.Basis, end);
        return end;
    }

    /// <summary>Bends a two-part limb so that its end reaches a point, with the joint pointing towards <paramref name="bend"/>.</summary>
    private static void Reach(Limb limb, Vector3 from, Vector3 to, float upper, float lower, Vector3 bend, out Vector3 end)
    {
        var line = to - from;
        float length = Mathf.Clamp(line.Length(), Mathf.Abs(upper - lower) + 0.02f, (upper + lower) * 0.998f);
        line = line.Normalized();
        end = from + line * length;
        float along = (upper * upper + length * length - lower * lower) / (2 * length);
        float aside = Mathf.Sqrt(Mathf.Max(upper * upper - along * along, 0));
        bend = (bend - line * bend.Dot(line)).Normalized();
        var joint = from + line * along + bend * aside;
        limb.Upper.Transform = Bone(from, joint, bend);
        limb.Lower.Transform = Bone(joint, end, bend);
    }

    private static Transform3D Bone(Vector3 from, Vector3 to, Vector3 front)
    {
        var y = (from - to).Normalized();
        var z = (front - y * front.Dot(y)).Normalized();
        return new Transform3D(new Basis(y.Cross(z), y, z), from);
    }

    /// <summary>What was on the shovel flies off to the side.</summary>
    private void Release()
    {
        _load.Visible = false;
        _clodFrom = _load.Position;
        _clodVelocity = new Vector3(2.6f, 1.6f, 0.5f);
        _clodAge = 0;
    }

    private void StepClod(float dt)
    {
        const float flight = 0.5f;
        _clod.Visible = _clodAge < flight;
        if (!_clod.Visible) return;
        _clodAge += dt;
        _clod.Position = _clodFrom + _clodVelocity * _clodAge + new Vector3(0, -4.9f * _clodAge * _clodAge, 0);
        _clod.Scale = Vector3.One * (1 - 0.5f * _clodAge / flight);
    }

    // ---- building ----

    /// <summary>Arms hang further out on a stout body.</summary>
    private float ArmSpread => 0.35f + 0.65f * _outfit.Girth;

    private StandardMaterial3D Paint(Color color)
    {
        if (!_paints.TryGetValue(color, out var paint))
            _paints[color] = paint = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f };
        return paint;
    }

    private static Node3D Part(Node3D parent, Mesh mesh, Vector3 at = default, Vector3 degrees = default)
    {
        var part = new MeshInstance3D { Mesh = mesh, Position = at, RotationDegrees = degrees };
        parent.AddChild(part);
        return part;
    }

    private Node3D Joint(Node3D? parent = null)
    {
        var joint = new Node3D();
        (parent ?? this).AddChild(joint);
        return joint;
    }

    private void BuildBody()
    {
        var o = _outfit;
        float g = o.Girth;
        Material coat = Paint(o.CoatColor), trim = Paint(o.CoatTrim), trousers = Paint(o.Trousers), shoes = Paint(o.Shoes);
        Material hands = Paint(o.Gloves ?? o.Skin);
        // Stout people carry it in front.
        float belly = Mathf.Max(g - 1, 0) * 0.16f;

        _torso = Joint();
        Part(_torso, SoftMesh.Loft(coat, new Ring[]
        {
            new(-0.05f, 0.150f * g, 0.120f * g), new(0.02f, 0.178f * g, 0.138f * g, belly * 0.6f), new(0.14f, 0.172f * g, 0.136f * g, belly),
            new(0.28f, 0.182f * g, 0.130f * g, belly * 0.4f), new(0.39f, 0.176f * g, 0.112f * g), new(0.455f, 0.115f * g, 0.090f * g), new(0.50f, 0.062f, 0.062f),
        }, 16, 2.4f));
        Part(_torso, SoftMesh.Loft(trim, new Ring[]
        {
            new(0.425f, 0.105f * g, 0.092f * g), new(0.445f, 0.118f * g, 0.104f * g), new(0.475f, 0.098f * g, 0.090f * g), new(0.49f, 0.080f, 0.075f),
        }, 14));
        for (int i = 0; i < 3; i++)
            Part(_torso, SoftMesh.Ball(trim, 0.016f, 0.016f, 0.012f, 8), new Vector3(0, 0.08f + 0.11f * i, (0.139f - 0.004f * i) * g + belly * (1 - 0.35f * i)));
        Part(_torso, SoftMesh.Limb(Paint(o.Skin), 0.08f, 0.058f, 0.058f), new Vector3(0, 0.54f, 0));

        // Below the waist the coat hangs from the hips and does not lean with the chest.
        bool longCoat = o.Coat == CoatStyle.LongCoat;
        float flare = longCoat ? 1.18f : 1.08f, hemWidth = 0.178f * g * flare;
        _hem = longCoat ? -0.36f : -0.13f;
        _hemDepth = 0.142f * g * flare;
        _skirt = Joint();
        const int folds = 6;
        var rings = new Ring[folds + 3];
        for (int i = 0; i <= folds; i++)
        {
            float down = 1 - i / (float)folds, wide = Mathf.Sqrt(down);
            rings[i] = new Ring(_hem * down, Mathf.Lerp(0.178f * g, hemWidth, wide), Mathf.Lerp(0.138f * g, _hemDepth, wide), belly * 0.6f * (1 - down));
        }
        rings[folds + 1] = new Ring(0.04f, 0.176f * g, 0.136f * g, belly * 0.6f);
        rings[folds + 2] = new Ring(0.08f, 0.150f * g, 0.115f * g, belly * 0.6f);
        AddSkirt(o.Bib == BibStyle.Overalls ? Paint(o.BibColor) : coat, rings);
        Ring[] Band(float y, float rx, float rz, float cz) => new Ring[]
        {
            new(y - 0.025f, rx - 0.004f, rz - 0.004f, cz), new(y, rx + 0.010f, rz + 0.010f, cz), new(y + 0.025f, rx - 0.004f, rz - 0.004f, cz),
        };
        if (longCoat) AddSkirt(trim, Band(0.03f, 0.180f * g, 0.142f * g, belly * 0.6f));
        else AddSkirt(o.Bib == BibStyle.Overalls ? Paint(o.BibColor) : trim, Band(_hem, hemWidth, _hemDepth, 0));

        if (o.Bib != BibStyle.None) AddBib();

        // Shells a little narrower than the body and shifted to the front, so that only their front shows.
        void AddBib()
        {
            var cloth = Paint(o.BibColor);
            bool apron = o.Bib == BibStyle.Apron;
            float top = apron ? 0.36f : 0.31f, wide = apron ? 0.135f : 0.120f;
            Part(_torso, SoftMesh.Loft(cloth, new Ring[]
            {
                new(0.0f, 0.172f * g, 0.128f * g, 0.018f + belly * 0.5f), new(0.12f, 0.158f * g, 0.130f * g, 0.022f + belly), new(top - 0.03f, wide * g, 0.118f * g, 0.026f + belly * 0.4f), new(top, (wide - 0.012f) * g, 0.108f * g, 0.022f + belly * 0.3f),
            }, 16, 2.8f));
            if (apron)
            {
                const float low = -0.42f;
                var fall = new Ring[7];
                for (int i = 0; i < fall.Length; i++)
                {
                    float down = 1 - i / (float)(fall.Length - 1);
                    fall[i] = new Ring(Mathf.Lerp(0.05f, low, down), Mathf.Lerp(0.165f, 0.172f, down) * g, Mathf.Lerp(0.136f, 0.128f, down) * g, 0.022f + 0.012f * down + belly * 0.6f);
                }
                AddSkirt(cloth, fall);
                AddSkirt(cloth, Band(0.05f, 0.180f * g, 0.142f * g, belly * 0.6f)); // its string, all around
            }
            // Over the shoulders, and crossed on the back.
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 front = new(side * 0.085f * g, top - 0.02f, 0.122f * g + belly * 0.3f), shoulder = new(side * 0.098f * g, 0.462f, 0.012f), back = new(-side * 0.045f * g, 0.10f, -0.134f * g);
                Vector3 behind = new(side * 0.070f * g, 0.40f, -0.106f * g);
                Part(_torso, SoftMesh.Ball(Paint(new(0.86f, 0.62f, 0.28f)), 0.020f, 0.020f, 0.012f, 8), front + new Vector3(0, -0.005f, 0.020f)); // a brass button
                Strap(front, shoulder); Strap(shoulder, behind); Strap(behind, back);
            }
            void Strap(Vector3 a, Vector3 b)
            {
                var strap = Part(_torso, SoftMesh.Limb(cloth, a.DistanceTo(b), 0.021f, 0.021f));
                strap.Transform = Bone(a, b, Vector3.Right);
            }
        }

        // Two blend shapes: the front and the back pushed out.
        void AddSkirt(Material material, Ring[] rings)
        {
            Ring[] Pushed(float side) => Array.ConvertAll(rings, r =>
            {
                float push = SkirtPush / 2 * SkirtGive(r.Y);
                return r with { Rz = r.Rz + push, Cz = r.Cz + side * push };
            });
            var part = new MeshInstance3D { Mesh = SoftMesh.Loft(material, rings, 16, 2.4f, 1, Pushed(1), Pushed(-1)) };
            _skirt.AddChild(part);
            _skirtParts.Add(part);
        }

        Limb BuildLeg()
        {
            var leg = new Limb(Joint(), Joint(), Joint());
            Part(leg.Upper, SoftMesh.Limb(trousers, Thigh, 0.080f * g, 0.068f * g));
            Part(leg.Lower, SoftMesh.Limb(trousers, Shin - 0.03f, 0.069f * g, 0.050f * g));
            float shaft = 0.066f * Mathf.Max(g, 1);
            // Foot space has its origin at the ankle; the sole is Ankle below it.
            Part(leg.End, SoftMesh.Loft(shoes, new Ring[]
            {
                new(-Ankle, 0.055f, 0.128f, 0.055f), new(-0.075f, 0.066f, 0.142f, 0.055f), new(-0.035f, 0.063f, 0.130f, 0.048f),
                new(0.005f, 0.060f, 0.078f, 0.008f), new(0.06f, shaft, shaft + 0.002f), new(0.10f, shaft + 0.003f, shaft + 0.004f),
            }, 12, 2.3f));
            return leg;
        }
        _legL = BuildLeg();
        _legR = BuildLeg();

        Limb BuildArm(float side)
        {
            var arm = new Limb(Joint(), Joint(), Joint());
            float r = 0.35f + 0.65f * g;
            Part(arm.Upper, SoftMesh.Limb(coat, UpperArm, 0.070f * r, 0.056f * r));
            bool rolled = o.RolledSleeves;
            Part(arm.Lower, SoftMesh.Limb(rolled ? Paint(o.Skin) : coat, Forearm - 0.05f, (rolled ? 0.050f : 0.057f) * r, (rolled ? 0.042f : 0.050f) * r));
            if (rolled) Part(arm.Lower, SoftMesh.Loft(coat, new Ring[]
            {
                new(-0.085f, 0.052f * r, 0.052f * r), new(-0.070f, 0.069f * r, 0.069f * r), new(-0.030f, 0.070f * r, 0.070f * r), new(0.01f, 0.055f * r, 0.055f * r),
            }, 12));
            else Part(arm.Lower, SoftMesh.Loft(trim, new Ring[]
            {
                new(-Forearm + 0.015f, 0.046f * r, 0.046f * r), new(-Forearm + 0.035f, 0.060f * r, 0.060f * r), new(-Forearm + 0.06f, 0.052f * r, 0.052f * r),
            }, 10));
            Part(arm.End, SoftMesh.Ball(hands, 0.043f, 0.055f, 0.048f, 10), new Vector3(0, -0.015f, 0));
            Part(arm.End, SoftMesh.Ball(hands, 0.017f, 0.032f, 0.018f, 8), new Vector3(-side * 0.036f, -0.005f, 0.026f), new Vector3(-25, 0, -side * 20));
            return arm;
        }
        _armL = BuildArm(1);
        _armR = BuildArm(-1);

        if (o.Scarf is { } scarf)
        {
            Part(_torso, SoftMesh.Loft(Paint(scarf), new Ring[]
            {
                new(0.435f, 0.095f, 0.095f, 0.008f), new(0.46f, 0.128f, 0.128f, 0.012f), new(0.50f, 0.132f, 0.134f, 0.014f), new(0.54f, 0.100f, 0.100f, 0.008f),
            }, 14));
            _scarfTail = Joint(_torso);
            _scarfTail.Position = new Vector3(0.075f, 0.47f, 0.115f * Mathf.Max(g, 1) + 0.012f);
            var stripe = Paint(o.ScarfStripe);
            for (int i = 0; i < 5; i++)
            {
                float y = -0.066f * i;
                Part(_scarfTail, SoftMesh.Loft(i % 2 == 0 ? Paint(scarf) : stripe, new Ring[]
                {
                    new(y - 0.068f, 0.042f, 0.014f), new(y - 0.034f, 0.045f, 0.019f), new(y, 0.042f, 0.014f),
                }, 10, 3f));
            }
        }

        var snow = new StandardMaterial3D { AlbedoColor = new Color(0.93f, 0.95f, 0.98f), Roughness = 0.95f };
        _load = new MeshInstance3D { Mesh = SoftMesh.Ball(snow, 0.165f, 0.150f, 0.095f), Visible = false };
        _clod = new MeshInstance3D { Mesh = SoftMesh.Ball(snow, 0.14f, 0.11f, 0.12f, 8), Visible = false };
        AddChild(_load);
        AddChild(_clod);
    }

    /// <summary>The head's own space has its origin at the top of the neck; it is a little large, to be readable from afar.</summary>
    private void BuildHead()
    {
        var o = _outfit;
        Material skin = Paint(o.Skin), hair = Paint(o.HairColor), hat = Paint(o.HatColor), trim = Paint(o.HatTrim);
        var dark = Paint(new Color(0.11f, 0.09f, 0.09f));
        var blush = Paint(o.Skin.Lerp(new Color(0.90f, 0.32f, 0.26f), 0.35f));

        _head = Joint();
        var skull = Joint(_head);
        skull.Position = new Vector3(0, 0.205f, 0.01f);
        Part(skull, SoftMesh.Loft(skin, new Ring[]
        {
            new(-0.185f, 0.02f, 0.02f, 0.03f), new(-0.165f, 0.080f, 0.085f, 0.025f), new(-0.09f, 0.138f, 0.142f, 0.010f), new(0.02f, 0.162f, 0.166f),
            new(0.11f, 0.138f, 0.145f), new(0.165f, 0.075f, 0.080f), new(0.18f, 0.01f, 0.01f),
        }, 16, 2.1f));
        Part(skull, SoftMesh.Ball(blush, 0.026f, 0.024f, 0.032f, 10), new Vector3(0, -0.025f, 0.170f));
        foreach (float side in new[] { -1f, 1f })
        {
            Part(skull, SoftMesh.Ball(dark, 0.017f, 0.024f, 0.012f, 8), new Vector3(side * 0.062f, 0.022f, 0.150f));
            Part(skull, SoftMesh.Ball(hair, 0.030f, 0.009f, 0.012f, 8), new Vector3(side * 0.064f, 0.066f, 0.150f), new Vector3(0, side * 20, side * -8));
            Part(skull, SoftMesh.Ball(blush, 0.030f, 0.020f, 0.012f, 8), new Vector3(side * 0.095f, -0.040f, 0.122f), new Vector3(0, side * 38, 0));
            Part(skull, SoftMesh.Ball(skin, 0.020f, 0.036f, 0.026f, 8), new Vector3(side * 0.162f, 0.0f, -0.005f));
        }

        if (o.Hair != HairStyle.None)
            Part(skull, o.Hat == HatStyle.None
                ? SoftMesh.Ball(hair, 0.172f, 0.150f, 0.168f, 16)
                : SoftMesh.Ball(hair, 0.170f, 0.125f, 0.164f, 16), new Vector3(0, o.Hat == HatStyle.None ? 0.060f : 0.030f, -0.020f)); // flat enough to fit under any hat
        if (o.Hair == HairStyle.Bob)
        {
            // Falls to the jaw at the sides and back, leaving the face free.
            Part(skull, SoftMesh.Loft(hair, new Ring[]
            {
                new(-0.175f, 0.150f, 0.090f, -0.075f), new(-0.13f, 0.188f, 0.122f, -0.062f), new(-0.02f, 0.184f, 0.128f, -0.045f), new(0.08f, 0.165f, 0.130f, -0.035f),
            }, 16, 2.4f));
        }
        else if (o.Hair == HairStyle.Bun)
            Part(skull, SoftMesh.Ball(hair, 0.078f, 0.075f, 0.070f), new Vector3(0, -0.045f, -0.205f));

        if (o.FaceHair == FaceHair.Beard)
            Part(skull, SoftMesh.Loft(hair, new Ring[]
            {
                new(-0.225f, 0.03f, 0.03f, 0.075f), new(-0.20f, 0.080f, 0.072f, 0.068f), new(-0.13f, 0.136f, 0.122f, 0.040f), new(-0.075f, 0.152f, 0.128f, 0.024f), new(-0.05f, 0.150f, 0.110f, 0.015f),
            }, 14));
        if (o.FaceHair != FaceHair.None)
            foreach (float side in new[] { -1f, 1f })
                Part(skull, SoftMesh.Ball(hair, 0.044f, 0.018f, 0.020f, 8), new Vector3(side * 0.036f, -0.064f, 0.158f), new Vector3(0, side * 16, side * -16));

        BuildHat(skull, hat, trim);
    }

    private void BuildHat(Node3D skull, Material hat, Material trim)
    {
        // Pushed back a little, so that the face shows from above.
        var node = Joint(skull);
        node.Position = new Vector3(0, 0.075f, -0.012f);
        node.RotationDegrees = new Vector3(-9, 0, 0);
        switch (_outfit.Hat)
        {
            case HatStyle.Bobble:
                Part(node, SoftMesh.Loft(hat, new Ring[]
                {
                    new(0.0f, 0.182f, 0.186f), new(0.07f, 0.178f, 0.182f), new(0.135f, 0.130f, 0.134f, -0.006f), new(0.175f, 0.060f, 0.062f, -0.012f), new(0.185f, 0.01f, 0.01f, -0.012f),
                }, 16));
                Part(node, SoftMesh.Loft(trim, new Ring[]
                {
                    new(-0.03f, 0.176f, 0.180f), new(-0.015f, 0.196f, 0.200f), new(0.03f, 0.196f, 0.200f), new(0.045f, 0.180f, 0.184f),
                }, 16));
                Part(node, SoftMesh.Ball(trim, 0.068f, 0.066f, 0.068f), new Vector3(0, 0.215f, -0.014f));
                break;
            case HatStyle.FlatCap:
                Part(node, SoftMesh.Loft(hat, new Ring[]
                {
                    new(0.0f, 0.172f, 0.178f), new(0.045f, 0.198f, 0.212f, 0.012f), new(0.085f, 0.178f, 0.190f, 0.010f), new(0.115f, 0.09f, 0.10f), new(0.12f, 0.01f, 0.01f),
                }, 16));
                Part(node, SoftMesh.Loft(hat, new Ring[] { new(0.0f, 0.120f, 0.080f), new(0.012f, 0.128f, 0.088f), new(0.024f, 0.115f, 0.078f) }, 14), new Vector3(0, 0.0f, 0.175f), new Vector3(12, 0, 0));
                break;
            case HatStyle.Fedora:
                Part(node, SoftMesh.Loft(hat, new Ring[]
                {
                    new(0.008f, 0.255f, 0.275f), new(0.018f, 0.265f, 0.285f), new(0.030f, 0.250f, 0.270f), new(0.034f, 0.18f, 0.19f),
                }, 20, smoothing: 1));
                Part(node, SoftMesh.Loft(hat, new Ring[]
                {
                    new(0.02f, 0.176f, 0.184f), new(0.09f, 0.166f, 0.176f), new(0.155f, 0.130f, 0.150f), new(0.178f, 0.070f, 0.100f), new(0.168f, 0.02f, 0.05f),
                }, 16));
                Part(node, SoftMesh.Loft(trim, new Ring[] { new(0.030f, 0.180f, 0.189f), new(0.035f, 0.182f, 0.191f), new(0.075f, 0.177f, 0.186f), new(0.080f, 0.168f, 0.176f) }, 16, smoothing: 1));
                break;
            case HatStyle.Kerchief:
                // Close around the head, down to the neck, and tied over the brow; its two ends stand up, by which one knows it from afar.
                Part(node, SoftMesh.Loft(hat, new Ring[]
                {
                    new(-0.150f, 0.120f, 0.085f, -0.085f), new(-0.090f, 0.168f, 0.130f, -0.055f), new(-0.010f, 0.184f, 0.180f, -0.012f), new(0.030f, 0.183f, 0.188f), new(0.090f, 0.160f, 0.166f, -0.006f), new(0.130f, 0.095f, 0.100f, -0.010f), new(0.142f, 0.01f, 0.01f, -0.010f),
                }, 18, 2.1f));
                // A fold around the brow that rises to the knot.
                Part(node, SoftMesh.Loft(trim, new Ring[] { new(-0.012f, 0.182f, 0.184f), new(0.0f, 0.194f, 0.199f), new(0.036f, 0.193f, 0.200f), new(0.052f, 0.178f, 0.184f) }, 18), new Vector3(0, 0.012f, 0), new Vector3(-10, 0, 0));
                Part(node, SoftMesh.Ball(trim, 0.042f, 0.034f, 0.034f, 10), new Vector3(0, 0.095f, 0.175f));
                foreach (float side in new[] { -1f, 1f })
                    Part(node, SoftMesh.Ball(trim, 0.036f, 0.080f, 0.018f, 10), new Vector3(side * 0.062f, 0.150f, 0.165f), new Vector3(-8, 0, side * -40));
                break;
            case HatStyle.Cloche:
                Part(node, SoftMesh.Loft(hat, new Ring[]
                {
                    new(-0.035f, 0.216f, 0.216f), new(-0.018f, 0.200f, 0.202f), new(0.01f, 0.186f, 0.190f), new(0.08f, 0.172f, 0.178f), new(0.135f, 0.115f, 0.120f), new(0.155f, 0.01f, 0.01f),
                }, 16));
                Part(node, SoftMesh.Loft(trim, new Ring[] { new(-0.012f, 0.194f, 0.198f), new(0.0f, 0.197f, 0.201f), new(0.028f, 0.191f, 0.195f), new(0.036f, 0.180f, 0.184f) }, 16, smoothing: 1));
                Part(node, SoftMesh.Ball(trim, 0.018f, 0.042f, 0.042f, 10), new Vector3(-0.195f, 0.015f, 0.03f));
                break;
        }
    }
}
