using System;
using Godot;
using static SteamModel;

/// <summary>Around the feed water: where it comes in, and what warms it. "served" (0 to 1) says how much runs, or how warm it is.</summary>
public static partial class SteamProps
{
    /// <summary>
    /// Where the water of the town comes in, on one cell: a stout post with its valve and a meter whose hand goes round while water runs. The pipe goes through it at half a metre, whichever way.
    /// </summary>
    public static SteamModel TownMain()
    {
        var model = new SteamModel { Name = "TownMain" };
        var blue = Stuff.Enamel(new(0.075f, 0.155f, 0.215f), 0.28f);
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Iron, new(0.74f, 0.05f, 0.74f), 0.015f), new(0, 0.025f, 0));
            Studs(b, Brass, new(0, 0.05f, 0), Vector3.Up, 0.31f, 8, 0.018f);
            Turned(b, blue, new(0, 0.05f, 0), default, 32, (0.25f, 0), (0.25f, 0.05f), (0.17f, 0.10f), (0.16f, 0.28f), (0.23f, 0.34f), (0.23f, 0.56f), (0.15f, 0.62f), (0.13f, 0.74f), (0.17f, 0.77f), (0.17f, 0.81f), (0, 0.81f));
            foreach (float y in new[] { 0.35f, 0.60f }) b.Add(Hoop(Brass, 0.242f, 0.20f, 0.03f, 32), new(0, y, 0));
            for (int i = 0; i < 8; i++) b.Rod(blue, new Vector3(0, 0.15f, 0) + Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 8) * 0.165f, new Vector3(0, 0.33f, 0) + Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 8) * 0.165f, 0.018f, 6);
            b.Rod(Steel, new(0, 0.84f, 0), new(0, 1.0f, 0), 0.022f, 10);
            Handwheel(b, new(0, 0.99f, 0), default, 0.15f);
            b.Rod(Brass, new(0, 0.5f, 0.20f), new(0, 0.5f, 0.27f), 0.05f, 12);
            Dial(b, new(0, 0.5f, 0.27f), 0.11f, good: -1, red: false);
        }));
        float ran = 0, last = 0;
        model.With(Needle(new(0, 0.5f, 0.295f), 0.09f), (n, s, t) =>
        {
            ran += Mathf.Clamp(t - last, 0, 0.1f) * 3.5f * s["served"];
            last = t;
            n.Rotation = new(0, 0, -ran);
        });
        return model;
    }

    /// <summary>
    /// A heater for the feed water over the exhaust of an engine, on one cell: a lagged drum, warm below, open above. The pipe goes through it at half a metre,
    /// whichever way. Its thermometer rises and steam wafts from the top while the engine puffs into it.
    /// </summary>
    public static SteamModel ExhaustHeater()
    {
        var model = new SteamModel { Name = "ExhaustHeater" };
        model.With(Part("Body", b =>
        {
            b.Rod(Copper, new(0, -0.04f, 0), new(0, 0.12f, 0), 0.10f, 20);
            b.Rod(Brass, new(0, 0, 0), new(0, 0.035f, 0), 0.17f, 24);
            Turned(b, Copper, new(0, 0.10f, 0), default, 40, (0.10f, 0), (0.36f, 0.09f));
            Turned(b, Wood, new(0, 0.19f, 0), default, 40, (0.37f, 0), (0.37f, 0.56f));
            foreach (float y in new[] { 0.21f, 0.35f, 0.65f, 0.74f }) b.Add(Hoop(Brass, 0.382f, 0.34f, 0.03f, 40), new(0, y, 0));
            Turned(b, Copper, new(0, 0.75f, 0), default, 40, (0.36f, 0), (0.30f, 0.08f), (0.11f, 0.13f), (0.10f, 0.24f));
            b.Add(Hoop(Brass, 0.12f, 0.085f, 0.025f, 20), new(0, 0.98f, 0));
            // The thermometer.
            b.Add(ModelKit.Box(Brass, new(0.10f, 0.36f, 0.03f), 0.012f), new(0.17f, 0.50f, 0.36f), new(0, 26, 0));
            b.Add(ModelKit.Box(b.Paint(Cream, 0.5f), new(0.07f, 0.31f, 0.01f), 0.004f), new(0.178f, 0.50f, 0.376f), new(0, 26, 0));
        }));
        model.With(Part("Mercury", b => b.Add(ModelKit.Box(b.Paint(new(0.75f, 0.05f, 0.03f), 0.4f, 0.3f), new(0.018f, 0.26f, 0.008f), 0.003f), new(0, 0.13f, 0)), new(0.182f, 0.37f, 0.385f)), (n, s, _) =>
        {
            n.Rotation = new(0, Mathf.DegToRad(26), 0);
            n.Scale = new(1, 0.15f + 0.85f * s["served"], 1);
        });
        return model.Steams(new(0, 1.02f, 0), 0.14f);
    }
}
