using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>A grain on a material that would otherwise have one plain colour: soft patches, crumbs, a few pebbles.</summary>
/// <param name="Dark">Its damp patches, and <paramref name="Light"/> its dry ones.</param>
public sealed record SurfaceGrain(Color Dark, Color Light)
{
    /// <summary>Crumbs per metre.</summary>
    public float Crumbs { get; init; } = 5.5f;
    /// <summary>How clearly crumbs and pebbles show, 0 to 1.</summary>
    public float Strength { get; init; } = 0.8f;
    /// <summary>Share of places with a pebble, 0 to 1.</summary>
    public float Pebbles { get; init; } = 0.10f;
    /// <summary>How far the patches replace the colour from the material table, 0 to 1.</summary>
    public float Patches { get; init; } = 0.75f;
}

/// <summary>
/// The one material that <see cref="WorldView"/> draws its meshes with. Colours come from the vertices as before; materials named in
/// <see cref="Grains"/> get a grain on top. It runs on over cells and chunks, since it follows the place in the world.
///
/// The meshers write no material into a mesh, so the shader knows it by its colour, whatever its brightness. Two materials of
/// the same hue would share a grain.
/// </summary>
public static class SurfaceLook
{
    private const int Most = 4;
    private static Shader? _code;

    /// <summary>By name of the material, at most four. To be changed before a <see cref="WorldView"/> is made.</summary>
    public static Dictionary<string, SurfaceGrain> Grains { get; } = new()
    {
        ["soil"] = new(new Color(0.31f, 0.225f, 0.155f), new Color(0.47f, 0.365f, 0.255f)),
    };

    public static ShaderMaterial Create(MaterialTable table)
    {
        var material = new ShaderMaterial { Shader = _code ??= GD.Load<Shader>("res://surface.gdshader") };
        var colours = new Vector3[Most];
        var dark = new Color[Most];
        var light = new Color[Most];
        var shape = new Vector4[Most];
        int n = 0;
        foreach (var (name, grain) in Grains)
        {
            if (n == Most || !table.TryId(name, out ushort id)) continue;
            var def = table[id];
            colours[n] = new Vector3(def.R, def.G, def.B) / Math.Max(def.R, Math.Max(def.G, Math.Max(def.B, 0.001f)));
            (dark[n], light[n]) = (grain.Dark, grain.Light);
            shape[n++] = new Vector4(grain.Crumbs, grain.Strength, grain.Pebbles, grain.Patches);
        }
        material.SetShaderParameter("grains", n);
        material.SetShaderParameter("grain_colour", colours);
        material.SetShaderParameter("grain_dark", dark);
        material.SetShaderParameter("grain_light", light);
        material.SetShaderParameter("grain_shape", shape);
        return material;
    }
}
