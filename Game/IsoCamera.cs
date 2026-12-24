using Godot;

/// <summary>
/// Orthographic isometric camera. WASD or arrows pan, Q/E rotate by 90°,
/// wheel or pinch zooms, middle-drag or two-finger scroll pans.
/// </summary>
public partial class IsoCamera : Camera3D
{
    private const float Distance = 200f;
    private const float Elevation = 35.264f; // true isometric
    private const float MinSize = 6f, MaxSize = 90f;

    public Vector3 Target = new(16, 1, 16);

    private int _quarterTurns;
    private float _yaw = 45f;
    private float _sizeGoal = 34f;

    public override void _Ready()
    {
        Projection = ProjectionType.Orthogonal;
        Size = _sizeGoal;
        Near = 1f;
        Far = 600f;
        Current = true;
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

        float yawGoal = 45f + 90f * _quarterTurns;
        _yaw = Mathf.Lerp(_yaw, yawGoal, 1f - Mathf.Exp(-12f * dt));
        Size = Mathf.Lerp(Size, _sizeGoal, 1f - Mathf.Exp(-14f * dt));
        UpdateTransform();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventKey { Pressed: true, Echo: false } key:
                if (key.Keycode == Key.Q) _quarterTurns--;
                else if (key.Keycode == Key.E) _quarterTurns++;
                break;
            case InputEventMouseButton { Pressed: true } button:
                if (button.ButtonIndex == MouseButton.WheelUp) Zoom(0.9f);
                else if (button.ButtonIndex == MouseButton.WheelDown) Zoom(1.1f);
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Middle) != 0:
                Pan(-motion.Relative * UnitsPerPixel());
                break;
            case InputEventPanGesture pan:
                Pan(pan.Delta * UnitsPerPixel() * 12f);
                break;
            case InputEventMagnifyGesture magnify:
                Zoom(1f / magnify.Factor);
                break;
        }
    }

    private float UnitsPerPixel() => Size / GetViewport().GetVisibleRect().Size.Y;

    private void Zoom(float factor) => _sizeGoal = Mathf.Clamp(_sizeGoal * factor, MinSize, MaxSize);

    /// <summary>Moves the target along the ground; x is screen-right, y is screen-down, in world units.</summary>
    private void Pan(Vector2 screen)
    {
        var right = GlobalTransform.Basis.X;
        var forward = new Vector3(-GlobalTransform.Basis.Z.X, 0, -GlobalTransform.Basis.Z.Z).Normalized();
        // Screen-vertical distance covers more ground because the view is tilted.
        float groundPerScreen = 1f / Mathf.Sin(Mathf.DegToRad(Elevation));
        Target += right * screen.X - forward * screen.Y * groundPerScreen;
    }

    private void UpdateTransform()
    {
        float yaw = Mathf.DegToRad(_yaw), pitch = Mathf.DegToRad(Elevation);
        var offset = new Vector3(
            Mathf.Sin(yaw) * Mathf.Cos(pitch),
            Mathf.Sin(pitch),
            Mathf.Cos(yaw) * Mathf.Cos(pitch)) * Distance;
        Position = Target + offset;
        LookAt(Target, Vector3.Up);
    }
}
