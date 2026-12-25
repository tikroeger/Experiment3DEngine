using System.Collections.Generic;
using Godot;

/// <summary>How something is laid. The numbers are those in patterns.gdshaderinc.</summary>
public enum Laid { None = 0, Brick = 1, Tile = 2, Chequer = 3, Boards = 4, Plaster = 5, Plates = 6 }

/// <summary>
/// Materials for models that shall look made of something: polished brass, enamelled iron, brickwork, boards. The same call gives the same
/// material each time, so parts of a <see cref="ModelBuilder"/> merge. Metals need a look with a <see cref="ShineLook"/> to mirror something.
/// The patterns follow the place within a model, in metres, so large pieces need no seams of their own.
/// </summary>
public static class Stuff
{
    private static readonly Dictionary<(Laid, Color, Color, float, float, float, float), ShaderMaterial> Made = new();
    private static Shader? _code;

    /// <summary>Bare metal: brass, copper, steel.</summary>
    public static ShaderMaterial Metal(Color colour, float roughness = 0.28f, float worn = 0.25f) => Make(Laid.None, colour, default, roughness, 1, worn, 0);

    /// <summary>Painted iron with a gloss.</summary>
    public static ShaderMaterial Enamel(Color colour, float roughness = 0.32f, float worn = 0.5f) => Make(Laid.None, colour, default, roughness, 0.15f, worn, 0);

    /// <summary>Laid pieces; for something round the radius it stands around, so that the rows run around it.</summary>
    public static ShaderMaterial Of(Laid laid, Color colour, Color joints, float worn = 0.4f, float around = 0) => Make(laid, colour, joints, 0.8f, 0, worn, around);

    private static ShaderMaterial Make(Laid laid, Color colour, Color second, float roughness, float metal, float worn, float around)
    {
        var key = (laid, colour, second, roughness, metal, worn, around);
        if (Made.TryGetValue(key, out var made)) return made;
        made = new ShaderMaterial { Shader = _code ??= GD.Load<Shader>("res://stuff.gdshader") };
        made.SetShaderParameter("kind", (int)laid);
        made.SetShaderParameter("colour", colour);
        made.SetShaderParameter("second", second);
        made.SetShaderParameter("roughness", roughness);
        made.SetShaderParameter("metal", metal);
        made.SetShaderParameter("worn", worn);
        made.SetShaderParameter("around", around);
        return Made[key] = made;
    }
}
