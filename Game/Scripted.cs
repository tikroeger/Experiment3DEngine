using Godot;

/// <summary>
/// For runs in which a script plays with a mouse and a keyboard of its own: the real ones are left out. A window that comes up takes the keys of whoever is writing something just then,
/// and lies under a mouse that is on its way elsewhere.
/// </summary>
public static class Scripted
{
    /// <summary>The device of the events a script makes.</summary>
    public const int Device = 77;

    /// <summary>A script has the hands.</summary>
    public static bool Runs { get; private set; }

    public static void Begin()
    {
        Runs = true;
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
    }

    /// <summary>An event of the real mouse, keyboard or trackpad while a script runs.</summary>
    public static bool Foreign(InputEvent e) => Runs && e.Device != Device;
}
