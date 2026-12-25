using Godot;

/// <summary>
/// Orthographic camera that orbits a point on the ground.
/// WASD or arrows pan, Q/E turn, Z/X tilt, wheel or pinch zooms,
/// middle-drag or Alt+left-drag orbits, two-finger scroll pans.
/// </summary>
public partial class IsoCamera : Camera3D
{
    /// <summary>
    /// How far the camera stands from the point it looks at. It has no influence on the picture;
    /// it only has to keep the tallest scene in front of the camera at every angle.
    /// </summary>
    public const float Distance = 400f;
    private const float MinPitch = 20f, MaxPitch = 80f;
    private const float MinSize = 6f, MaxSize = 90f;

    public Vector3 Target = new(16, 1, 14);
    public float Yaw = 215f;
    public float Pitch = 35.264f; // true isometric
    public float SizeGoal = 30f;

    private Vector3 _targetSmooth;

    /// <summary>The point in the middle of the screen right now; it follows <see cref="Target"/> smoothly.</summary>
    public Vector3 Focus => _targetSmooth;

    // Lowest and highest point of everything in the scene, see FitDepth. Generous until measured.
    private float _bottom = -8f, _top = 40f;
    private double _measureIn;
    private const double MeasureInterval = 0.25;
    /// <summary>Room for things that rise or appear between two measurements.</summary>
    private const float HeightMargin = 3f;

    public override void _Ready()
    {
        Projection = ProjectionType.Orthogonal;
        Size = SizeGoal;
        Current = true;
        // By default Godot fades out ambient occlusion 50 to 300 m from the camera; this one stands farther away.
        RenderingServer.EnvironmentSetSsaoQuality(
            RenderingServer.EnvironmentSsaoQuality.Medium, true, 0.5f, 2, Distance * 4, Distance * 5);
        _targetSmooth = Target;
        UpdateTransform();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        if (!Scripted.Runs) FollowKeys(dt);
        Size = Mathf.Lerp(Size, SizeGoal, 1f - Mathf.Exp(-14f * dt));
        _targetSmooth = _targetSmooth.Lerp(Target, 1f - Mathf.Exp(-18f * dt));
        if ((_measureIn -= delta) <= 0) MeasureScene();
        UpdateTransform();
    }

    /// <summary>The keys that are held down; they are asked and do not come as events, so nobody can keep them from it.</summary>
    private void FollowKeys(float dt)
    {
        var move = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move.Y -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move.Y += 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move.X += 1;
        if (move != Vector2.Zero) Pan(move.Normalized() * Size * 0.9f * dt);

        if (Input.IsKeyPressed(Key.Q)) Yaw -= 100f * dt;
        if (Input.IsKeyPressed(Key.E)) Yaw += 100f * dt;
        if (Input.IsKeyPressed(Key.Z)) Orbit(0, 50f * dt);
        if (Input.IsKeyPressed(Key.X)) Orbit(0, -50f * dt);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Scripted.Foreign(e)) return;
        switch (e)
        {
            case InputEventMouseButton { Pressed: true } button:
                if (button.ButtonIndex == MouseButton.WheelUp) Zoom(0.9f);
                else if (button.ButtonIndex == MouseButton.WheelDown) Zoom(1.1f);
                break;
            case InputEventMouseMotion motion:
                bool orbit = (motion.ButtonMask & MouseButtonMask.Middle) != 0
                    || ((motion.ButtonMask & MouseButtonMask.Left) != 0 && motion.AltPressed);
                if (orbit) Orbit(-motion.Relative.X * 0.4f, motion.Relative.Y * 0.3f);
                break;
            case InputEventPanGesture pan:
                Pan(pan.Delta * UnitsPerPixel() * 12f);
                break;
            case InputEventMagnifyGesture magnify:
                Zoom(1f / magnify.Factor);
                break;
        }
    }

    /// <summary>Jumps the view to a point, e.g. the party leader.</summary>
    public void CenterOn(Vector3 point) => Target = point;

    private float UnitsPerPixel() => Size / GetViewport().GetVisibleRect().Size.Y;

    private void Zoom(float factor) => SizeGoal = Mathf.Clamp(SizeGoal * factor, MinSize, MaxSize);

    private void Orbit(float yawDegrees, float pitchDegrees)
    {
        Yaw += yawDegrees;
        Pitch = Mathf.Clamp(Pitch + pitchDegrees, MinPitch, MaxPitch);
    }

    /// <summary>Moves the target along the ground; x is screen-right, y is screen-down, in world units.</summary>
    private void Pan(Vector2 screen)
    {
        float yaw = Mathf.DegToRad(Yaw);
        var right = new Vector3(Mathf.Cos(yaw), 0, -Mathf.Sin(yaw));
        var forward = new Vector3(-Mathf.Sin(yaw), 0, -Mathf.Cos(yaw));
        // Screen-vertical distance covers more ground because the view is tilted.
        float groundPerScreen = 1f / Mathf.Sin(Mathf.DegToRad(Pitch));
        Target += right * screen.X - forward * screen.Y * groundPerScreen;
    }

    private void UpdateTransform()
    {
        float yaw = Mathf.DegToRad(Yaw), pitch = Mathf.DegToRad(Pitch);
        var offset = new Vector3(
            Mathf.Sin(yaw) * Mathf.Cos(pitch),
            Mathf.Sin(pitch),
            Mathf.Cos(yaw) * Mathf.Cos(pitch)) * Distance;
        Position = _targetSmooth + offset;
        LookAt(_targetSmooth, Vector3.Up);
        FitDepth(pitch);
    }

    /// <summary>
    /// Puts the near and far plane just around what can be on screen. Godot spreads the shadow map
    /// of an orthographic view over everything between these planes (it ignores the light's own
    /// shadow distance), so a tight fit is what makes shadows sharp, at every zoom level.
    /// </summary>
    private void FitDepth(float pitch)
    {
        // The ground is tilted against the view: half a screen up it is this much farther away,
        // and something higher up is nearer by its height over the sine.
        float ground = Size / 2 / Mathf.Tan(pitch);
        float perHeight = 1 / Mathf.Sin(pitch);
        float near = ground + (_top + HeightMargin - _targetSmooth.Y) * perHeight;
        float far = ground + (_targetSmooth.Y - _bottom + HeightMargin) * perHeight;

        // Whole steps, so that small camera movements do not resize the shadow map and make edges crawl.
        float step = Mathf.Max(1f, Mathf.Pow(2f, Mathf.Floor(Mathf.Log(Size) / Mathf.Log(2f)) - 2f));
        Near = Mathf.Max(0.1f, Distance - Mathf.Ceil(near / step) * step);
        Far = Distance + Mathf.Max(step, Mathf.Ceil(far / step) * step);
    }

    /// <summary>
    /// Finds the height range of all meshes in the scene, hidden ones included. Effects and
    /// characters are left out: see <see cref="IgnoreHeight"/>.
    /// </summary>
    private void MeasureScene()
    {
        _measureIn = MeasureInterval;
        float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
        Measure(GetTree().Root);
        if (bottom <= top) (_bottom, _top) = (bottom, top);

        void Measure(Node node)
        {
            if (node is GpuParticles3D || node.IsInGroup(IgnoredGroup)) return;
            if (node is GeometryInstance3D visual)
            {
                var box = visual.GlobalTransform * visual.GetAabb();
                bottom = Mathf.Min(bottom, box.Position.Y);
                top = Mathf.Max(top, box.End.Y);
            }
            for (int i = 0, n = node.GetChildCount(); i < n; i++) Measure(node.GetChild(i));
        }
    }

    private static readonly StringName IgnoredGroup = "camera_ignores_height";

    /// <summary>
    /// Leaves a node and everything below it out of the measured height of the scene. For effects
    /// whose box is much larger than what they show, which would make shadows coarser, and for
    /// characters, which have many meshes and never stand more than the margin above the ground.
    /// </summary>
    public static void IgnoreHeight(Node node) => node.AddToGroup(IgnoredGroup);
}
