using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// What years of work leave on a floor: a trodden path along the ways people take, coal dust, ash. It follows the map, so a coal box that is moved has its dust
/// with it. Fixed once made, and always calm and dull: it is no sign, and must not be taken for one.
/// </summary>
public partial class FloorWear : Node3D
{
    private const int PerMetre = 20;

    private enum Of { Feet, Coal, Ash }

    private sealed class Sheet
    {
        public readonly List<(Of What, float X, float Z, float Radius, float Much)> Marks = new();
        public float Low = float.MaxValue, High = float.MinValue;
        public bool Stairs;
    }

    private readonly Dictionary<int, Sheet> _sheets = new();
    private World _world = null!;

    public static FloorWear Create(World world) => new() { Name = "FloorWear", _world = world };

    /// <summary>People go here and back, the more <paramref name="often"/> (0 to 1) the darker. Nothing happens if there is no way.</summary>
    public FloorWear Way(Int3 from, Int3 to, float often)
    {
        if (Nav.SnapToStandable(_world, from) is not { } a || Nav.SnapToStandable(_world, to) is not { } b || Nav.FindPath(_world, a, b) is not { } path) return this;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            Vector3 p = Feet(path[i]), q = Feet(path[i + 1]);
            // Nobody walks along the middles of cells: it winds a little.
            for (float s = 0; s < 1; s += 0.125f)
            {
                var at = p.Lerp(q, s);
                at.X += 0.10f * Mathf.Sin(at.Z * 1.9f + at.X * 0.7f);
                at.Z += 0.10f * Mathf.Sin(at.X * 1.7f);
                SheetAt(path[s < 0.5f ? i : i + 1], Rises(path, s < 0.5f ? i : i + 1)).Marks.Add((Of.Feet, at.X, at.Z, 0.52f, 0.16f * often));
            }
        }
        return this;
    }

    /// <summary>A step of a stair: half as high as a cell, or higher than what comes before and lower than what comes after.</summary>
    private bool Rises(List<Int3> path, int i)
    {
        float High(int k) => Nav.FeetHeight(_world, path[Math.Clamp(k, 0, path.Count - 1)]);
        return High(i) % 1 != 0 || (High(i) - High(i - 1)) * (High(i + 1) - High(i)) > 0;
    }

    /// <summary>Coal dust around a place.</summary>
    public FloorWear Coal(Int3 cell, float x, float z, float radius, float much = 0.8f) => Spot(cell, Of.Coal, x, z, radius, much);

    /// <summary>Pale ash around a place.</summary>
    public FloorWear Ash(Int3 cell, float x, float z, float radius, float much = 0.6f) => Spot(cell, Of.Ash, x, z, radius, much);

    private FloorWear Spot(Int3 cell, Of what, float x, float z, float radius, float much)
    {
        SheetAt(cell).Marks.Add((what, x, z, radius, much));
        return this;
    }

    private Vector3 Feet(Int3 c) => new(c.X + 0.5f, Nav.FeetHeight(_world, c), c.Z + 0.5f);

    /// <summary>Each floor has a sheet of its own, and all stairs together have one that reaches from their foot to their top.</summary>
    private Sheet SheetAt(Int3 cell, bool stairs = false)
    {
        float high = Nav.FeetHeight(_world, cell);
        int key = stairs ? -1 : cell.Y;
        if (!_sheets.TryGetValue(key, out var sheet)) _sheets[key] = sheet = new() { Stairs = stairs };
        (sheet.Low, sheet.High) = (Math.Min(sheet.Low, high), Math.Max(sheet.High, high));
        return sheet;
    }

    public override void _Ready()
    {
        var noise = new FastNoiseLite { Seed = 5, Frequency = 0.045f, FractalOctaves = 3 };
        foreach (var sheet in _sheets.Values)
        {
            // Cut to what lies on it.
            float west = float.MaxValue, north = float.MaxValue, east = float.MinValue, south = float.MinValue;
            foreach (var (_, x, z, r, _) in sheet.Marks)
                (west, north, east, south) = (Math.Min(west, x - r), Math.Min(north, z - r), Math.Max(east, x + r), Math.Max(south, z + r));
            (west, north) = (Mathf.Floor(west), Mathf.Floor(north));
            int wide = Mathf.CeilToInt(east - west) * PerMetre, deep = Mathf.CeilToInt(south - north) * PerMetre;
            var amounts = new float[3][];
            for (int k = 0; k < 3; k++) amounts[k] = new float[wide * deep];
            foreach (var (what, x, z, radius, much) in sheet.Marks)
            {
                float px = (x - west) * PerMetre, pz = (z - north) * PerMetre, r = radius * PerMetre;
                for (int j = Math.Max(0, (int)(pz - r)); j <= Math.Min(deep - 1, (int)(pz + r)); j++)
                    for (int i = Math.Max(0, (int)(px - r)); i <= Math.Min(wide - 1, (int)(px + r)); i++)
                    {
                        float far = new Vector2(i + 0.5f - px, j + 0.5f - pz).Length() / r;
                        if (far < 1) amounts[(int)what][j * wide + i] += much * (1 - far * far) * (1 - far * far);
                    }
            }
            var bytes = new byte[wide * deep * 4];
            for (int n = 0; n < wide * deep; n++)
            {
                float trodden = amounts[0][n], coal = amounts[1][n], ash = amounts[2][n];
                if (trodden + coal + ash <= 0.004f) continue;
                float rough = 0.5f + 0.5f * noise.GetNoise2D(n % wide, n / wide), eaten = 1.7f * Mathf.SmoothStep(0.30f, 0.72f, rough + 0.10f * noise.GetNoise2D(5 * (n % wide), 5 * (n / wide)));
                // On steps feet rub the edges bare, on a floor they press the dirt in.
                var (color, share) = sheet.Stairs ? (new Color(0.52f, 0.42f, 0.36f), 0.34f) : (new Color(0.040f, 0.031f, 0.027f), 0.62f);
                float alpha = share * (1 - Mathf.Exp(-1.6f * trodden)) * Mathf.Lerp(0.7f, 1.15f, rough);
                Over(new(0.022f, 0.021f, 0.022f), Mathf.Clamp(1.3f * coal * eaten, 0, 0.88f));
                // Ash lies in flecks and ends in crumbs. With soft edges it would look like steam or a damp patch.
                if (ash > 0.03f)
                {
                    uint h = (uint)(n % wide / 2) * 374761393u + (uint)(n / wide / 2) * 668265263u;
                    h = (h ^ h >> 13) * 1274126177u;
                    float speck = ((h ^ h >> 16) & 1023) / 1023f, flecks = Mathf.SmoothStep(0.22f, 0.32f, ash * (0.55f + 0.45f * eaten) + 0.42f * (speck - 0.5f));
                    Over(new Color(0.36f, 0.315f, 0.26f) * (0.75f + 0.5f * speck), 0.62f * flecks);
                }
                (bytes[4 * n], bytes[4 * n + 1], bytes[4 * n + 2], bytes[4 * n + 3]) = ((byte)color.R8, (byte)color.G8, (byte)color.B8, (byte)(255 * Mathf.Clamp(alpha, 0, 1)));

                void Over(Color with, float cover)
                {
                    float all = cover + alpha * (1 - cover);
                    if (all <= 0) return;
                    (color, alpha) = (color.Lerp(with, cover / all), all);
                }
            }
            var image = Image.CreateFromData(wide, deep, false, Image.Format.Rgba8, bytes);
            image.GenerateMipmaps();
            var mark = new Decal
            {
                CullMask = ~WorldView.LooseLayer & 0xFFFFF, // it is the floor that is worn: on a thin layer of ash the marks were cut off like torn paper
                Size = new(wide / (float)PerMetre, sheet.High - sheet.Low + (sheet.Stairs ? 1.2f : 0.16f), deep / (float)PerMetre), Position = new(west + wide / 2f / PerMetre, (sheet.High + sheet.Low) / 2, north + deep / 2f / PerMetre),
                TextureAlbedo = ImageTexture.CreateFromImage(image), UpperFade = 0.02f, LowerFade = 0.02f, NormalFade = 0.4f,
            };
            AddChild(mark);
            IsoCamera.IgnoreHeight(mark);
        }
        _sheets.Clear();
    }
}
