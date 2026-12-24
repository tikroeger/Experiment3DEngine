using Godot;

/// <summary>Scene pieces shared by the sandbox and the games.</summary>
public static class SceneKit
{
    public static WorldEnvironment Environment(Color background, Color ambient, float ambientEnergy)
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = background,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = ambient,
            AmbientLightEnergy = ambientEnergy,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            SsaoEnabled = true,
        };
        return new WorldEnvironment { Environment = env };
    }

    /// <param name="elevation">Degrees above the horizon.</param>
    /// <param name="heading">Degrees around the vertical axis.</param>
    public static DirectionalLight3D Sun(float elevation, float heading, Color color, float energy)
    {
        var sun = new DirectionalLight3D
        {
            LightEnergy = energy,
            LightColor = color,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 400f,
        };
        sun.RotationDegrees = new Vector3(-elevation, heading, 0);
        return sun;
    }

    /// <summary>A translucent unit box used to highlight cells; scale and colour it as needed.</summary>
    public static (MeshInstance3D Node, StandardMaterial3D Material) Cursor()
    {
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.9f, 0.3f, 0.35f),
        };
        var cursor = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One, Material = material },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        return (cursor, material);
    }

    public static Label HudLabel(int fontSize = 16)
    {
        var label = new Label { Position = new Vector2(14, 10) };
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        return label;
    }
}
