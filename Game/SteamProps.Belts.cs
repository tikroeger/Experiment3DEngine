using System;
using Godot;
using static SteamModel;

/// <summary>
/// Belts from one shaft to another. The far pulley turns with the shaft that drives ("drive"), the near ones with the one that is driven (<see cref="SteamSigns.Turn"/>),
/// so that one sees a belt slip: the leather runs on while the wheel lags. It lies on the fixed pulley as far as it is open, or on the loose one beside it.
/// </summary>
public static partial class SteamProps
{
    /// <summary>A belt from a shaft <paramref name="metres"/> to the left, on to one at +Z. Both shafts lie along Z.</summary>
    public static SteamModel LevelBelt(float metres, float radius, float wide)
    {
        // Built with the shafts along X, then turned: what is far at -Z comes to -X, and +X to -Z.
        var model = new SteamModel { Name = "LevelBelt" };
        var inner = BeltBetween(new(0, 0.5f, -metres), radius, wide, -1);
        inner.RotationDegrees = new(0, 90, 0);
        return model.Also(inner);
    }

    /// <summary>A belt from a shaft <paramref name="metres"/> overhead, on to one at +X. Both shafts lie along X.</summary>
    public static SteamModel HangingBelt(float metres, float radius, float wide) => BeltBetween(new(0, 0.5f + metres, 0), radius, wide, 1);

    /// <param name="far">Middle of the driving pulley; the driven shaft goes through the middle of the cell. Both lie along X.</param>
    /// <param name="on">On which side the driven shaft goes on: 1 for +X.</param>
    private static SteamModel BeltBetween(Vector3 far, float radius, float wide, int on)
    {
        var model = new SteamModel { Name = "Belt" };
        const float axis = 0.5f, post = 0.42f;
        Vector3 near = new(0, axis, 0), way = (far - near).Normalized(), beside = new(0, Mathf.Abs(way.Z), Mathf.Abs(way.Y));
        float apart = on * (wide / 2 + 0.012f); // the fixed pulley is on the side where the shaft goes on
        var fork = near + way * (radius + 0.13f) + beside * (radius + 0.10f);

        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Stone, new(0.98f, 0.06f, 0.62f), 0.015f), new(0, 0.03f, 0));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Green, new(0.09f, axis - 0.10f, 0.26f), 0.02f, taper: 0.6f), new(s * post, (axis + 0.02f) / 2, 0));
                b.Add(ModelKit.Disc(Brass, 0.085f, 0.11f, 0.01f, 20), new(s * post, axis, 0), AlongX);
                Oiler(b, new(s * post, axis + 0.08f, 0));
                // Posts for the bar on which the fork slides.
                b.Rod(Iron, new(s * 0.47f, 0.04f, fork.Z), new(s * 0.47f, fork.Y + 0.03f, fork.Z), 0.018f, 8);
            }
            b.Rod(Steel, new(-0.5f, fork.Y, fork.Z), new(0.5f, fork.Y, fork.Z), 0.016f, 10);
        }));

        void Pulley(ModelBuilder b, Material rim, float x, float width, float bore)
        {
            b.Add(Hoop(rim, radius, radius - 0.035f, width, 44), new(x, 0, 0), AlongX);
            for (int i = 0; i < 5; i++) b.Rod(rim, new(x, 0, 0), new Vector3(x, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 5) * (radius - 0.02f), 0.022f, 8);
            b.Rod(rim, new(x - width * 0.4f, 0, 0), new(x + width * 0.4f, 0, 0), bore, 16);
        }
        model.With(Part("Driven", b =>
        {
            b.Rod(Steel, new(-0.47f, 0, 0), new(0.47f, 0, 0), 0.05f, 16);
            b.Rod(Steel, new(on * 0.45f, 0, 0), new(on * 0.5f, 0, 0), 0.06f, 16);
            Pulley(b, Red, apart, wide, 0.075f);
        }, near), (n, s, _) => n.Rotation = new(on * s.Turn, 0, 0));
        // The loose one runs with the belt while that lies on it, and else stands still.
        float idle = 0, was = 0;
        model.With(Part("Loose", b => Pulley(b, Iron, -apart, wide, 0.09f), near), (n, s, _) =>
        {
            float step = Mathf.Wrap(s["drive"] - was, -Mathf.Pi, Mathf.Pi);
            was = s["drive"];
            idle = (idle + step * (1 - Mathf.Clamp(s["opening"], 0, 1))) % Mathf.Tau;
            n.Rotation = new(on * idle, 0, 0);
        });
        model.With(Part("Driving", b =>
        {
            Pulley(b, Green, 0, 2 * wide + 0.05f, 0.085f);
            foreach (int s in new[] { -1, 1 }) b.Rod(Brass, new(s * (wide + 0.03f), 0, 0), new(s * (wide + 0.075f), 0, 0), 0.09f, 18);
        }, far), (n, s, _) => n.Rotation = new(on * s["drive"], 0, 0));

        float Lies(SteamSigns s) => Mathf.Lerp(-apart, apart, Mathf.Clamp(s["opening"], 0, 1));
        var belt = Belt(far, radius, near, radius, wide * 0.90f, turn: s => on * s["drive"]);
        model.Also(belt).With(new Node3D { Name = "Guide" }, (_, s, _) => (belt.Visible, belt.Position) = (s["thrown"] < 0.5f, new(Lies(s), 0, 0)));
        model.With(Part("Fork", b =>
        {
            b.Add(ModelKit.Box(Brass, new(wide + 0.10f, 0.05f, 0.05f), 0.01f), default);
            foreach (int s in new[] { -1, 1 }) b.Rod(Brass, new(s * (wide / 2 + 0.025f), 0, 0), new Vector3(s * (wide / 2 + 0.025f), 0, 0) - beside * 0.20f, 0.014f, 8);
            b.Rod(Iron, default, beside * 0.16f + new Vector3(0, 0.10f, 0), 0.014f, 8);
            b.Add(SoftMesh.Ball(Red, 0.035f, 0.035f, 0.035f, 12), beside * 0.16f + new Vector3(0, 0.12f, 0));
        }), (n, s, _) => n.Position = new(Lies(s), fork.Y, fork.Z));

        // Thrown off: it lies about where it ran, in folds, and its end is torn.
        model.With(Part("Thrown", b =>
        {
            var leather = new StandardMaterial3D { AlbedoTexture = Leather(), AlbedoColor = new(0.55f, 0.50f, 0.47f), Roughness = 0.8f };
            bool level = Mathf.Abs(way.Y) < 0.5f;
            float reach = level ? near.DistanceTo(far) - 0.4f : 0.9f;
            const int pieces = 34;
            Vector3 At(int i)
            {
                float u = i / (float)pieces;
                return new(0.16f * Mathf.Sin(u * 9) + (level ? 0 : 0.55f), 0.075f + 0.05f * Mathf.Max(0, Mathf.Sin(u * 15)), level ? -0.45f - reach * u : 0.45f - reach * u + 0.25f * Mathf.Sin(u * 14));
            }
            for (int i = 0; i < pieces; i++)
            {
                Vector3 a = At(i), c = At(i + 1), along = (c - a).Normalized(), side = along.Cross(Vector3.Up).Normalized();
                b.Place(ModelKit.Box(leather, new(wide * 0.9f, 0.014f, a.DistanceTo(c) + 0.03f), 0.003f), new(new Basis(side, side.Cross(along) * -1, along).Orthonormalized(), (a + c) / 2));
            }
        }), (n, s, _) => n.Visible = s["thrown"] >= 0.5f);
        return model.Rubs(near + way * radius * 0.8f + beside * radius * 0.6f, wide * 0.7f).Bearing(new(-on * post, axis, 0), 0.085f, 0.11f);
    }
}
