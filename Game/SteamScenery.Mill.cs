using System.Collections.Generic;
using Godot;

// The engine house of a weaving mill: storeys behind one another like steps, with the front taken off, so that one sees all of them at once.
public static partial class SteamScenery
{
    /// <summary>One storey of a <see cref="MillHouse"/>.</summary>
    /// <param name="Y">Height of its floor.</param>
    /// <param name="Edge">Where it ends towards the south, in Z; below that edge stands the wall of the storey before it.</param>
    /// <param name="Gaps">Where its railing is open, from X to X: at the head of a stair, at a hatch.</param>
    public readonly record struct Storey(float Y, float Edge, params (float From, float To)[] Gaps);

    /// <summary>
    /// What a house on steps wears: arches of brick under each floor, a stone edge with a railing, lamps, a back wall with tall windows, the mill behind it that
    /// takes the power, and the street in front. Only to be looked at. Nothing on the walls stands out further than <see cref="Relief"/>.
    /// </summary>
    /// <param name="north">The inner face of the back wall.</param>
    /// <param name="storeys">From the lowest to the highest. The lowest lies at the height of the street and has no edge.</param>
    /// <param name="outlets">Where shafts leave through the back wall, in X: no window stands over them.</param>
    public static Node3D MillHouse(float west, float east, float north, float south, IReadOnlyList<Storey> storeys, IReadOnlyList<float> outlets)
    {
        var root = new Node3D { Name = "MillHouse" };
        float ground = storeys[0].Y, wide = east - west, middle = (west + east) / 2;
        root.AddChild(Ground(new(middle, ground + 0.006f, (north + south) / 2), 24, 50, new(west, north - 0.4f, east, south)));
        Put(root, Kerb(wide + 0.26f), middle, south, 0, ground);
        foreach (float side in new[] { west, east }) Put(root, Kerb(south - storeys[1].Edge), side, (south + storeys[1].Edge) / 2, 90, ground);

        for (int i = 1; i < storeys.Count; i++)
        {
            var (y, edge, gaps) = storeys[i];
            float below = storeys[i - 1].Y;
            Put(root, Arches(wide, y - below), middle, edge, 0, below);
            float from = west + 0.12f;
            foreach (var (a, b) in gaps)
            {
                if (a - from > 0.3f) root.AddChild(SteamIron.Railing(new(from, y, edge - 0.10f), new(a, y, edge - 0.10f)));
                from = b;
            }
            if (east - 0.12f - from > 0.3f) root.AddChild(SteamIron.Railing(new(from, y, edge - 0.10f), new(east - 0.12f, y, edge - 0.10f)));
            // Lamps between the arches, over the heads of those who work below.
            int lamps = Mathf.Max(2, Mathf.RoundToInt(wide / 6.5f));
            for (int k = 0; k < lamps; k++) Put(root, SteamHall.Sconce(1.5f), west + Bay(wide) * Mathf.Round((k + 0.5f) * wide / lamps / Bay(wide)), edge + 0.16f, 0, below + 2.15f);
        }
        BackWall(root, west, east, north, storeys[^1].Y, outlets);
        Mill(root, middle, north - 1.2f, ground, storeys[^1].Y);

        // The street: what comes in as coal and goes out as cloth.
        Put(root, Wagon(), west + 4.2f, south + 3.4f, 5, ground);
        Put(root, Sacks(), west - 1.2f, south - 1.0f, 20, ground);
        Put(root, Bales(0.62f, (0, 0, 0, 4), (1.12f, 0, 0.06f, -5), (0.10f, 0, 0.92f, -3), (1.15f, 0, 0.98f, 8), (0.55f, 1, 0.42f, 12)), east + 1.6f, south - 2.2f, -8, ground);
        var cart = HandCart();
        cart.AddChild(Bales(0.36f, (0, 0, 0.30f, 8), (0.02f, 0, -0.32f, -6), (0, 1, 0, 14)));
        Put(root, cart, east - 5.0f, south + 3.0f, -16, ground);
        foreach (float x in new[] { west - 1.6f, east + 1.6f }) Put(root, SteamHall.LampPost(energy: 2.2f), x, south + 1.0f, 0, ground);
        return root;
    }

    /// <summary>How far arches, bands and lamps' plates stand out from the walls of a <see cref="MillHouse"/>, in metres.</summary>
    public const float Relief = 0.25f;

    /// <summary>A box without rounded edges, for what is far away or lies flat against others.</summary>
    private static BoxMesh Flat(Material m, Vector3 size) => new() { Size = size, Material = m };

    private static float Bay(float wide) => wide / Mathf.Max(1, Mathf.RoundToInt(wide / 2.5f));

    /// <summary>A wall under a floor, facing +Z: blind arches of brick between piers, a band of stone with a line of brass on top. The origin is the middle of its foot.</summary>
    private static Node3D Arches(float wide, float high)
    {
        var b = new ModelBuilder();
        var brick = Stuff.Of(Laid.Brick, new(0.36f, 0.150f, 0.100f), Joint, 0.6f);
        var deep = Stuff.Of(Laid.Brick, new(0.27f, 0.130f, 0.092f), Joint, 0.8f);
        var stone = Stuff.Of(Laid.Plaster, new(0.40f, 0.32f, 0.23f), Joint, 0.5f);
        var wedge = Stuff.Of(Laid.Plaster, new(0.42f, 0.185f, 0.120f), Joint, 0.4f);
        float bay = Bay(wide), pier = 0.46f, open = bay - pier, band = 0.62f, spring = high - band - 0.26f - open * 0.36f;
        int bays = Mathf.RoundToInt(wide / bay);
        b.Add(Flat(deep, new(wide, high - band, 0.03f)), new(0, (high - band) / 2, 0.015f));
        for (int i = 0; i <= bays; i++)
        {
            float x = -wide / 2 + bay * i, own = i == 0 || i == bays ? pier / 2 : pier, shift = i == 0 ? pier / 4 : i == bays ? -pier / 4 : 0;
            b.Add(ModelKit.Box(brick, new(own, high - band, 0.13f), 0.012f), new(x + shift, (high - band) / 2, 0.065f));
            b.Add(ModelKit.Box(stone, new(own + 0.04f, 0.30f, 0.17f), 0.015f), new(x + shift, 0.15f, 0.085f));
            b.Add(ModelKit.Box(stone, new(own + 0.05f, 0.12f, 0.17f), 0.015f), new(x + shift, spring, 0.085f));
        }
        for (int i = 0; i < bays; i++)
        {
            // A flat arch: part of a circle that meets the piers at the springing. What lies over it is filled up with brick.
            float x = -wide / 2 + bay * (i + 0.5f), rise = open * 0.36f, radius = (open * open / 4 + rise * rise) / (2 * rise), half = Mathf.Asin(open / 2 / radius);
            const int stones = 11;
            for (int k = 0; k < stones; k++)
            {
                float angle = Mathf.Lerp(-half, half, (k + 0.5f) / stones), long_ = radius * 2 * half / stones;
                var at = new Vector3(x + Mathf.Sin(angle) * (radius + 0.12f), spring - radius + rise + Mathf.Cos(angle) * (radius + 0.12f), k == stones / 2 ? 0.095f : 0.080f);
                b.Add(ModelKit.Box(k == stones / 2 ? stone : wedge, new(long_ * 1.03f, k == stones / 2 ? 0.34f : 0.25f, 0.15f), 0.010f), at, new(0, 0, -Mathf.RadToDeg(angle)));
                float over = at.Y + 0.10f, top = high - band;
                if (top > over) b.Add(Flat(brick, new(open / stones * 1.04f, top - over, 0.12f)), new(x - open / 2 + open * (k + 0.5f) / stones, (top + over) / 2, 0.058f));
            }
        }
        b.Add(ModelKit.Box(stone, new(wide, band - 0.12f, 0.16f), 0.012f), new(0, high - band / 2 - 0.06f, 0.08f));
        b.Add(ModelKit.Box(Iron, new(wide, 0.10f, 0.20f), 0.010f), new(0, high - band + 0.03f, 0.10f));
        b.Add(ModelKit.Box(Brass, new(wide, 0.025f, 0.215f), 0.005f), new(0, high - band + 0.06f, 0.1075f));
        for (float x = -wide / 2 + 0.3f; x < wide / 2; x += 0.6f) b.Add(ModelKit.Disc(Brass, 0.045f, 0.02f, 0.006f, 10), new(x, high - band / 2 - 0.03f, 0.165f), new(90, 0, 0));
        b.Add(ModelKit.Box(stone, new(wide + 0.06f, 0.13f, 0.40f), 0.025f), new(0, high - 0.058f, 0.05f)); // the edge of the floor
        return b.Build("Arches");
    }

    /// <summary>The wall between the engine house and the mill: brick with a dado of green tiles, pilasters, and between them tall windows.</summary>
    private static void BackWall(Node3D root, float west, float east, float north, float floor, IReadOnlyList<float> outlets)
    {
        const float high = 5.4f, sill = 2.35f, window = 2.3f, head = 2.2f, thick = 0.4f;
        float wide = east - west, middle = (west + east) / 2;
        var b = new ModelBuilder();
        var plaster = Stuff.Of(Laid.Plaster, new(0.47f, 0.33f, 0.215f), default, 0.35f);
        var tile = Stuff.Of(Laid.Tile, new(0.095f, 0.27f, 0.20f), new(0.030f, 0.045f, 0.035f), 0.15f);
        var stone = Stuff.Of(Laid.Plaster, Trim, Joint, 0.5f);
        // Windows stand between the outlets, never over one, where its pier and its dial would hide them.
        var at = new List<float>();
        var marks = new List<float> { west - 0.2f };
        marks.AddRange(outlets);
        marks.Sort();
        marks.Add(east + 0.2f);
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            float room = marks[i + 1] - marks[i] - 1.0f;
            int n = Mathf.FloorToInt(room / (window + 0.5f));
            for (int k = 0; k < n; k++) at.Add(marks[i] + 0.5f + room * (k + 0.5f) / n);
        }
        void Block(float x0, float x1, float y0, float y1, Material m)
        {
            if (x1 - x0 > 0.01f) b.Add(ModelKit.Box(m, new(x1 - x0, y1 - y0, thick), 0.004f), new((x0 + x1) / 2 - middle, (y0 + y1) / 2, -thick / 2));
        }
        Block(west, east, 0, 1.3f, tile);
        Block(west, east, 1.3f, sill, plaster);
        Block(west, east, sill + head, high, plaster);
        float from = west;
        foreach (float x in at)
        {
            Block(from, x - window / 2, sill, sill + head, plaster);
            from = x + window / 2;
            Put(root, SteamHall.Window(window, head, 0.22f, lamp: true), x, north, 0, floor + sill);
        }
        Block(from, east, sill, sill + head, plaster);
        b.Add(ModelKit.Box(stone, new(wide + 0.2f, 0.18f, thick + 0.24f), 0.03f), new(0, high + 0.06f, -thick / 2));
        var wall = b.Build("BackWall");
        Put(root, wall, middle, north, 0, floor);
        Put(root, SteamHall.Moulding(wide, 0.14f), middle, north, 0, floor + 1.36f);
        Put(root, SteamHall.Moulding(wide, 0.22f), middle, north, 0, floor + high - 0.20f);
        foreach (float x in outlets) Put(root, SteamHall.Pilaster(high - 0.1f), x, north, 0, floor);
        foreach (float x in new[] { west + 0.34f, east - 0.34f }) Put(root, SteamHall.Pilaster(high - 0.1f), x, north, 0, floor);
    }

    /// <summary>The mill itself, seen over the wall: brick, many equal windows with looms behind them, a stair tower with its water tank, the chimney.</summary>
    private static void Mill(Node3D root, float middle, float front, float ground, float floor)
    {
        const float wide = 46, storey = 3.7f, deep = 9, bay = 2.3f;
        const int storeys = 5;
        float high = storeys * storey + 0.8f;
        var b = new ModelBuilder();
        var wall = Stuff.Of(Laid.Brick, BrickBrown, Joint, 0.8f);
        var stone = Stuff.Of(Laid.Plaster, Trim, Joint, 0.6f);
        var glow = b.Paint(new(0.86f, 0.50f, 0.22f), 0.6f, 0.34f);
        var frame = b.Paint(new(0.10f, 0.09f, 0.08f), 0.7f);
        b.Add(Flat(wall, new(wide, high, deep)), new(0, high / 2, -deep / 2));
        for (int i = 0; i <= storeys; i++) b.Add(Flat(stone, new(wide + 0.1f, i == storeys ? 0.5f : 0.16f, i == storeys ? 0.5f : 0.16f)), new(0, i == storeys ? high - 0.2f : 0.5f + i * storey, 0.03f));
        int bays = Mathf.FloorToInt((wide - 1) / bay);
        for (int i = 0; i <= bays; i++) b.Add(Flat(wall, new(0.42f, high - 0.4f, 0.14f)), new((i - bays / 2f) * bay, high / 2 - 0.2f, 0.05f));
        for (int k = 0; k < storeys; k++)
            for (int i = 0; i < bays; i++)
            {
                float x = (i + 0.5f - bays / 2f) * bay, y = 0.5f + k * storey + 1.85f;
                b.Add(Flat(glow, new(1.45f, 2.1f, 0.04f)), new(x, y, 0.01f));
                for (int n = -1; n <= 1; n++) b.Add(Flat(frame, new(0.05f, 2.1f, 0.04f)), new(x + n * 0.36f, y, 0.035f));
                foreach (float n in new[] { -0.5f, 0.05f, 0.6f }) b.Add(Flat(frame, new(1.45f, 0.05f, 0.04f)), new(x, y + n, 0.035f));
                b.Add(Flat(stone, new(1.7f, 0.12f, 0.2f)), new(x, y - 1.12f, 0.06f));
            }
        // The stair tower with the tank for the sprinklers, as every mill had one after enough of them had burnt.
        const float tower = -15.5f;
        b.Add(Flat(wall, new(4.4f, high + 4.2f, 4.4f)), new(tower, (high + 4.2f) / 2, -1.6f));
        b.Add(Flat(stone, new(4.9f, 0.4f, 4.9f)), new(tower, high + 4.2f, -1.6f));
        b.Add(ModelKit.Box(Stuff.Enamel(SteamProps.Bottle, 0.5f), new(3.6f, 1.9f, 3.6f), 0.04f), new(tower, high + 5.3f, -1.6f));
        b.Add(ModelKit.Box(Stuff.Of(Laid.Tile, Slate, Slate.Darkened(0.5f), 0.4f), new(4.2f, 1.2f, 4.2f), 0.02f, taper: 0.1f), new(tower, high + 6.8f, -1.6f));
        var mill = b.Build("Mill");
        var lamp = Lamplight.Of(null, glow);
        (lamp.Lit, lamp.Out, lamp.Unlit) = (16.8f, 7.6f, new Color(0.10f, 0.125f, 0.14f));
        mill.AddChild(lamp);
        mill.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        Put(root, mill, middle, front, 0, ground);
        Put(root, SteamProps.Chimney(16, 3), middle + 14, front - 13, 0, ground);
    }
}
