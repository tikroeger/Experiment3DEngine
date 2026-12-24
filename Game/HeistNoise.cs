using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>Rings that run outwards from every sound worth knowing of, as far as it could be heard in the open.</summary>
public partial class HeistNoise : Node3D
{
    private sealed class Wave
    {
        public required MeshInstance3D Node;
        public required ShaderMaterial Paint;
        public double Age, Life;
    }

    private static readonly QuadMesh Quad = new() { Size = Vector2.One * 2, Orientation = PlaneMesh.OrientationEnum.Y };
    private static readonly Shader RingShader = new()
    {
        Code = """
            shader_type spatial;
            render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;
            uniform vec3 colour : source_color;
            uniform float reach;
            uniform float front;
            uniform float strength;
            varying vec2 at;
            void vertex() { at = VERTEX.xz; }
            void fragment() {
                float r = length(at) * reach;
                float edge = front * reach;
                float width = 0.045;
                float line = smoothstep(width + 0.05, width, abs(r - edge));
                float wake = smoothstep(edge - 0.8, edge, r) * step(r, edge) * 0.10;
                float limit = smoothstep(0.07, 0.03, abs(r - reach + 0.1)) * 0.2;
                ALBEDO = colour;
                ALPHA = clamp(line + wake + limit, 0.0, 1.0) * strength;
            }
            """,
    };

    private readonly List<Wave> _waves = new();

    public void Show(Vec3d at, double loudness, Color color, double strength = 0.9)
    {
        if (loudness < 0.5) return;
        var paint = new ShaderMaterial { Shader = RingShader, RenderPriority = 30 };
        paint.SetShaderParameter("colour", color);
        paint.SetShaderParameter("reach", (float)loudness);
        var node = new MeshInstance3D
        {
            Mesh = Quad, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3((float)at.X, Mathf.Floor((float)at.Y) + 0.08f, (float)at.Z), Scale = new Vector3((float)loudness, 1, (float)loudness),
        };
        AddChild(node);
        var wave = new Wave { Node = node, Paint = paint, Life = 0.4 + Math.Min(loudness, 12) * 0.03 };
        paint.SetShaderParameter("strength", (float)strength);
        node.SetMeta("strength", strength);
        _waves.Add(wave);
        Draw(wave);
    }

    public override void _Process(double delta)
    {
        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            var wave = _waves[i];
            wave.Age += delta;
            if (wave.Age < wave.Life) Draw(wave);
            else
            {
                wave.Node.QueueFree();
                _waves.RemoveAt(i);
            }
        }
    }

    private static void Draw(Wave wave)
    {
        float t = (float)(wave.Age / wave.Life);
        wave.Paint.SetShaderParameter("front", Mathf.Sqrt(t));
        wave.Paint.SetShaderParameter("strength", (1 - t) * (1 - t) * (float)wave.Node.GetMeta("strength").AsDouble());
    }
}
