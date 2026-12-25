using Godot;

/// <summary>What the player has set for all games: how large words are, the window, how sharp the picture is and how loud it is. Kept in a file.</summary>
public static class UiSettings
{
    private const string Path = "user://settings.cfg", Section = "screen", Sound = "sound";
    private static bool _read, _windowSet, _asked;
    private static Window? _window;

    /// <summary>Every screen has to fit at the largest of these: 1391 by 870 to lay it out in, instead of 1600 by 1000.</summary>
    public static readonly float[] TextSizes = { 0.85f, 1f, 1.15f };
    public static readonly string[] TextSizeNames = { "Small", "Normal", "Large" };
    public static int TextSize { get; private set; } = 1;
    public static bool FullScreen { get; private set; }
    /// <summary>Every pixel of a fine display worked out, instead of the world a little coarser and the words sharp.</summary>
    public static bool FullSharpness { get; private set; }
    /// <summary>How loud everything is, and of that the machines and the music: 0 is off, 5 is full.</summary>
    public const int Loudest = 5;
    public static int LoudAll { get; private set; } = 4;
    public static int LoudMachines { get; private set; } = 4;
    public static int LoudMusic { get; private set; } = 3;

    /// <summary>`--words=0..2` tries a size of words out, also in a scripted run; nothing is kept.</summary>
    private static void Read()
    {
        if (!_asked && System.Array.Find(OS.GetCmdlineUserArgs(), a => a.StartsWith("--words=")) is { } words)
        {
            _asked = _read = true;
            TextSize = Mathf.Clamp(words["--words=".Length..].ToInt(), 0, TextSizes.Length - 1);
        }
        if (_read || Ui.Scripted) return;
        _read = true;
        using var file = new ConfigFile();
        if (file.Load(Path) != Error.Ok) return;
        TextSize = Mathf.Clamp(file.GetValue(Section, "text_size", 1).AsInt32(), 0, TextSizes.Length - 1);
        FullScreen = file.GetValue(Section, "full_screen", false).AsBool();
        FullSharpness = file.GetValue(Section, "full_sharpness", false).AsBool();
        int Loud(string key, int otherwise) => Mathf.Clamp(file.GetValue(Sound, key, otherwise).AsInt32(), 0, Loudest);
        (LoudAll, LoudMachines, LoudMusic) = (Loud("all", LoudAll), Loud("machines", LoudMachines), Loud("music", LoudMusic));
    }

    public static void Set(Window window, int? textSize = null, bool? fullScreen = null, bool? fullSharpness = null)
    {
        Read();
        TextSize = textSize ?? TextSize;
        FullScreen = fullScreen ?? FullScreen;
        FullSharpness = fullSharpness ?? FullSharpness;
        Apply(window, windowToo: fullScreen != null);
        Keep();
    }

    /// <summary>How loud it is to be. Heard at once.</summary>
    public static void SetLoud(int? all = null, int? machines = null, int? music = null)
    {
        Read();
        (LoudAll, LoudMachines, LoudMusic) = (all ?? LoudAll, machines ?? LoudMachines, music ?? LoudMusic);
        SoundBuses.Apply();
        Keep();
    }

    private static void Keep()
    {
        if (Ui.Scripted || _asked) return;
        using var file = new ConfigFile();
        file.SetValue(Section, "text_size", TextSize);
        file.SetValue(Section, "full_screen", FullScreen);
        file.SetValue(Section, "full_sharpness", FullSharpness);
        file.SetValue(Sound, "all", LoudAll);
        file.SetValue(Sound, "machines", LoudMachines);
        file.SetValue(Sound, "music", LoudMusic);
        file.Save(Path);
    }

    /// <summary>At the start of every scene. The window itself is only set for the first, so that a player who moves it keeps it.</summary>
    public static void Apply(Window window, bool windowToo = false)
    {
        Read();
        if (!Ui.Scripted && (windowToo || !_windowSet))
        {
            _windowSet = true;
            if (FullScreen) window.Mode = Window.ModeEnum.Fullscreen;
            else
            {
                window.Mode = Window.ModeEnum.Windowed;
                // Sizes are in pixels of the display: 1600 of them are a small window on a fine one.
                var free = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
                window.Size = new Vector2I((int)(free.Size.X * 0.88f), (int)(free.Size.Y * 0.88f));
                window.Position = free.Position + (free.Size - window.Size) / 2;
            }
        }
        window.ContentScaleFactor = TextSizes[TextSize];
        if (Ui.Scripted) return;
        Sharpen(window);
        if (_window == window) return;
        _window = window;
        window.SizeChanged += () => Sharpen(window);
    }

    private static void Sharpen(Window window)
    {
        window.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        window.Scaling3DScale = FullSharpness ? 1 : Mathf.Clamp(1300f / Mathf.Max(1, window.Size.Y), 0.5f, 1f);
    }
}
