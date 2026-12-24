using Godot;

/// <summary>
/// Orthographic camera that orbits a point on the ground.
/// WASD or arrows pan, Q/E turn, Z/X tilt, wheel or pinch zooms,
/// middle-drag or Alt+left-drag orbits, two-finger scroll pans.
/// </summary>
public partial class IsoCamera : Camera3D
{
    private const float Distance = 200f;
    private const float MinPitch = 20f, MaxPitch = 80f;
    private const float MinSize = 6f, MaxSize = 90f;

    public Vector3 Target = new(16, 1, 14);
    public float Yaw = 215f;
    public float Pitch = 35.264f; // true isometric
    public float SizeGoal = 30f;

    private Vector3 _targetSmooth;

    public override void _Ready()
    {
        Projection = ProjectionType.Orthogonal;
        Size = SizeGoal;
        Near = 1f;
        Far = 600f;
        Current = true;
        _targetSmooth = Target;
        UpdateTransform();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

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

        Size = Mathf.Lerp(Size, SizeGoal, 1f - Mathf.Exp(-14f * dt));
        _targetSmooth = _targetSmooth.Lerp(Target, 1f - Mathf.Exp(-18f * dt));
        UpdateTransform();
    }

    public override void _UnhandledInput(InputEvent e)
    {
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
    }
}
