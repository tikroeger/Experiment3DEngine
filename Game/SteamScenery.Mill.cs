using System;
using System.Collections.Generic;
using Godot;

// The engine house of a weaving mill: storeys behind one another like steps, with the front taken off, so that one sees all of them at once.
public static partial class SteamScenery
{
    /// <summary>One storey of a <see cref="MillHouse"/>.</summary>
    /// <param name="Y">Height of its floor.</param>
    /// <param name="Edge">Where it ends towards the south, in Z; below that edge stands the wall of the storey before it.</param>
    /// <param name="Gaps">Where its railing is open, from X to X: at the head of a stair, at a hatch.</param>
    public readonly record struct Storey(float Y, float Edge, params (float From, float To)[] Gaps)
    {
        /// <summary>What the cards call it, painted on the wall behind it, with the middle at <see cref="NameAt"/>.</summary>
        public string Name { get; init; } = "";
        public float NameAt { get; init; }
    }

    /// <summary>The mill of the steam game: terraces of 4 m, with the names that shop and cards use for them.</summary>
    public static readonly Storey[] MillStoreys = { new(1, 16) { Name = "CELLAR", NameAt = 15.06f }, new(5, 10, (10, 11)) { Name = "ENGINE FLOOR", NameAt = 7.94f },
        new(9, 5, (20, 21)) { Name = "SHAFT FLOOR", NameAt = 18.75f } };

    /// <summary>A stair of the map along the foot of a wall, one cell wide: from its lowest to its highest step in X and Y, and the Z of its open side.</summary>
    public readonly record struct Stair(float FromX, float ToX, float FromY, float ToY, float Side)
    {
        /// <summary>How high it is at a place, or nothing where it is not.</summary>
        public float? At(float x) => x < Mathf.Min(FromX, ToX) || x > Mathf.Max(FromX, ToX) ? null : Mathf.Lerp(FromY, ToY, (x - FromX) / (ToX - FromX));
    }

    /// <summary>
    /// What a house on steps wears: arches of brick under each floor, a stone edge with a railing, lamps, a back wall with tall windows, the mill behind it that
    /// takes the power, and the street in front. Only to be looked at. Nothing on the walls stands out further than <see cref="Relief"/>.
    /// </summary>
    /// <param name="north">The inner face of the back wall.</param>
    /// <param name="storeys">From the lowest to the highest. The lowest lies at the height of the street and has no edge.</param>
    /// <param name="outlets">Where shafts leave through the back wall, in X: no window stands over them.</param>
    /// <param name="outletHigh">The height at which the outlets begin. Above the floor they rest on a corbel of brick.</param>
    /// <param name="stairs">Get a handrail on their open side.</param>
    /// <param name="line">A shaft along the back wall over people's heads, from X to X, with the Y and Z of its middle: it gets brackets from the wall.</param>
    /// <param name="floors">How many floors of the mill take power, from below, each with the sign of its customer.</param>
    /// <param name="served">How much a floor gets of what it wants, 0 to 1, with 0 while it does not work: so many of its windows are lit. All, if nothing is said.</param>
    /// <param name="dial">Puts a great dial for the turns of the line shaft on the back wall, to the right of the last outlet, in place of windows.</param>
    /// <param name="broken">How often threads broke on a floor today: whenever it goes up, that floor is dark for a moment.</param>
    /// <param name="riser">The middle of a shaft that comes up from below in front of the highest floor and runs back over it at the height of <paramref name="line"/>: a post there holds it.</param>
    /// <param name="taps">Where water comes out of a wall behind: the middle of the foot of each tap.</param>
    public static Node3D MillHouse(float west, float east, float north, float south, IReadOnlyList<Storey> storeys, IReadOnlyList<float> outlets,
        float? outletHigh = null, IReadOnlyList<Stair>? stairs = null, (float From, float To, float Y, float Z)? line = null,
        int floors = 4, Func<int, float>? served = null, ShaftReading? dial = null,
        Func<int, int>? broken = null, (float X, float Z)? riser = null, IReadOnlyList<Vector3>? taps = null)
    {
        stairs ??= Array.Empty<Stair>();
        var root = new Node3D { Name = "MillHouse" };
        float ground = storeys[0].Y, wide = east - west, middle = (west + east) / 2;
        root.AddChild(Ground(new(middle, ground + 0.006f, (north + south) / 2), 24, 50, new(west, north, east, south)));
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
            for (int k = 0; k < lamps; k++)
            {
                float x = west + Bay(wide) * Mathf.Round((k + 0.5f) * wide / lamps / Bay(wide)), high = below + 2.15f;
                // Where a stair climbs past, the lamp hangs over its steps, or not at all if there is no room left.
                foreach (var stair in stairs)
                    if (Mathf.Abs(stair.Side - edge) < 1.5f && stair.At(x) is { } step) high = Mathf.Max(high, step + 1.9f);
                if (high < y - 0.9f) Put(root, SteamHall.Sconce(2.6f, 7), x, edge + 0.16f, 0, high);
            }
            // The ends of a floor, where the front has been taken off.
            float back = i + 1 < storeys.Count ? storeys[i + 1].Edge : north;
            foreach (float x in new[] { west + 0.12f, east - 0.12f }) root.AddChild(SteamIron.Railing(new(x, y, back + 0.12f), new(x, y, edge - 0.10f)));
        }
        // The sides, where the ground of the map would show how it is laid.
        for (int i = 1; i < storeys.Count; i++)
            foreach (int s in new[] { -1, 1 }) Put(root, Side(storeys[i].Edge - north, storeys[i].Y - storeys[i - 1].Y), s < 0 ? west : east, (north + storeys[i].Edge) / 2, s * 90, storeys[i - 1].Y);
        BackWall(root, west, east, north, storeys[^1].Y, outlets, dial);
        for (int i = 0; i < storeys.Count; i++)
            if (storeys[i].Name is { Length: > 0 } name)
                // Over the arches, where neither pipe nor head comes; on the topmost floor on the tiles under the dial.
                if (i + 1 < storeys.Count) Put(root, NameBoard(name), storeys[i].NameAt, storeys[i + 1].Edge + 0.17f, 0, storeys[i + 1].Y - 1.02f);
                else Put(root, NameBoard(name, bare: true), storeys[i].NameAt, north, 0, storeys[i].Y + 0.72f);
        foreach (var s in stairs)
        {
            root.AddChild(SteamIron.Handrail(new(s.FromX, s.FromY, s.Side - 0.07f), new(s.ToX, s.ToY, s.Side - 0.07f)));
            root.AddChild(Treads(s));
        }
        if (outletHigh is { } rests && rests > storeys[^1].Y + 0.5f)
            foreach (float x in outlets) Put(root, Corbel(), x, north, 0, rests);
        if (line is { } l)
        {
            // Between the outlets, where a bracket hides nothing.
            var at = new List<float> { l.From + 0.35f };
            for (int i = 0; i + 1 < outlets.Count; i++) at.Add((outlets[i] + outlets[i + 1]) / 2);
            for (float x = outlets[^1] + 1.5f; x < l.To - 0.3f; x += 3) at.Add(x);
            foreach (float x in at) Put(root, Bracket(l.Z - north), x, north, 0, l.Y);
        }
        Mill(root, middle, north - 1.2f, ground, Mathf.Min(floors, 4), served, broken, dial);
        if (riser is { } r && line is { } over) Put(root, Post(over.Y - storeys[^1].Y, r.Z - storeys[^1].Edge + 0.45f), r.X, storeys[^1].Edge - 0.45f, 0, storeys[^1].Y);
        foreach (var tap in taps ?? Array.Empty<Vector3>())
        {
            // To the wall behind it, which is the edge of a storey above.
            float wall = north;
            foreach (var s in storeys) if (s.Y > tap.Y && s.Edge <= tap.Z) wall = Mathf.Max(wall, s.Edge);
            Put(root, Supply(tap.Z - wall), tap.X, tap.Z, 0, tap.Y);
        }

        // The street: what comes in as coal and goes out as cloth.
        Put(root, Wagon(), west + 4.2f, south + 3.4f, 5, ground);
        Put(root, Sacks(), west - 1.2f, south - 1.0f, 20, ground);
        Put(root, Bales(0.62f, (0, 0, 0, 4), (1.12f, 0, 0.06f, -5), (0.10f, 0, 0.92f, -3), (1.15f, 0, 0.98f, 8), (0.55f, 1, 0.42f, 12)), east + 1.6f, south - 2.2f, -8, ground);
        var cart = HandCart();
        cart.AddChild(Bales(0.36f, (0, 0, 0.30f, 8), (0.02f, 0, -0.32f, -6), (0, 1, 0, 14)));
        Put(root, cart, east - 5.0f, south + 3.0f, -16, ground);
        foreach (float x in new[] { west - 1.6f, east + 1.6f }) Put(root, SteamHall.LampPost(energy: 2.2f), x, south + 1.0f, 0, ground);
        // For those who go home in the evening: one lamp by their door, one on the way there, and one beside the house at the right.
        Put(root, SteamHall.LampPost(energy: 2.2f), middle - 12.3f, north + 1.6f, 0, ground);
        Put(root, SteamHall.LampPost(energy: 2.0f), west - 8.5f, north + 10.5f, 0, ground);
        Put(root, SteamHall.LampPost(energy: 2.0f), east + 6.5f, north + 4.5f, 0, ground);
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
        var brick = Stuff.Of(Laid.Brick, new(0.33f, 0.170f, 0.120f), Joint, 0.6f);
        var deep = Stuff.Of(Laid.Brick, new(0.215f, 0.145f, 0.118f), Joint, 0.8f);
        var stone = Stuff.Of(Laid.Plaster, new(0.40f, 0.32f, 0.23f), Joint, 0.5f);
        var wedge = Stuff.Of(Laid.Plaster, new(0.38f, 0.200f, 0.140f), Joint, 0.4f);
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

    /// <summary>The name of a floor in a signwriter's letters on a board with a line of gold, or <paramref name="bare"/> on the wall. The origin is its middle, at the back.</summary>
    private static Node3D NameBoard(string name, bool bare = false)
    {
        var b = new ModelBuilder();
        float wide = name.Length * 0.38f + 0.5f;
        if (!bare)
        {
            b.Add(ModelKit.Box(Brass, new(wide + 0.08f, 0.70f, 0.03f), 0.008f), new(0, 0, 0.015f));
            b.Add(ModelKit.Box(Stuff.Enamel(new(0.045f, 0.125f, 0.095f), 0.45f), new(wide, 0.62f, 0.04f), 0.008f), new(0, 0, 0.022f));
        }
        b.Add(ModelKit.Text(b.Paint(new(0.93f, 0.84f, 0.62f), 0.6f), name, bare ? 0.36f : 0.44f), new(0, 0, bare ? 0.012f : 0.045f));
        return b.Build("NameBoard");
    }

    /// <summary>The side of a storey, facing +Z before it is turned: brick with the same stone band as the front. The origin is the middle of its foot.</summary>
    private static Node3D Side(float wide, float high)
    {
        var b = new ModelBuilder();
        var brick = Stuff.Of(Laid.Brick, new(0.30f, 0.160f, 0.115f), Joint, 0.7f);
        var stone = Stuff.Of(Laid.Plaster, new(0.40f, 0.32f, 0.23f), Joint, 0.5f);
        b.Add(Flat(brick, new(wide, high - 0.5f, 0.06f)), new(0, (high - 0.5f) / 2, 0.03f));
        b.Add(Flat(stone, new(wide, 0.50f, 0.10f)), new(0, high - 0.25f, 0.05f));
        b.Add(Flat(Iron, new(wide, 0.08f, 0.13f)), new(0, high - 0.52f, 0.065f));
        b.Add(Flat(stone, new(wide, 0.30f, 0.09f)), new(0, 0.15f, 0.045f));
        return b.Build("Side");
    }

    /// <summary>Edges of pale stone on the steps of a stair and a band along its open side, so that one sees from afar that it is one.</summary>
    private static Node3D Treads(Stair s)
    {
        var b = new ModelBuilder();
        var stone = Stuff.Of(Laid.Plaster, new(0.52f, 0.43f, 0.31f), Joint, 0.4f);
        int steps = Mathf.RoundToInt(Mathf.Abs(s.ToX - s.FromX)) * Sim.ChunkMesher.Treads;
        float run = (s.ToX - s.FromX) / steps, rise = (s.ToY - s.FromY) / steps;
        for (int i = 0; i < steps; i++)
            b.Add(Flat(stone, new(0.09f, 0.045f, 0.98f)), new(s.FromX + run * i + 0.035f * Mathf.Sign(run), s.FromY + rise * (i + 1) - 0.012f, s.Side - 0.48f));
        var (along, up) = (s.ToX - s.FromX, s.ToY - s.FromY);
        b.Add(Flat(stone, new(Mathf.Sqrt(along * along + up * up), 0.14f, 0.05f)), new(s.FromX + along / 2, s.FromY + up / 2 - 0.10f, s.Side + 0.02f), new(0, 0, Mathf.RadToDeg(Mathf.Atan(up / along))));
        return b.Build("Treads");
    }

    /// <summary>The wall between the engine house and the mill: brick with a dado of green tiles, pilasters, and between them tall windows.</summary>
    private static void BackWall(Node3D root, float west, float east, float north, float floor, IReadOnlyList<float> outlets, ShaftReading? dial)
    {
        const float high = 5.4f, sill = 2.35f, window = 2.3f, head = 2.2f, thick = 0.4f;
        float wide = east - west, middle = (west + east) / 2;
        var b = new ModelBuilder();
        var plaster = Stuff.Of(Laid.Plaster, new(0.47f, 0.33f, 0.215f), default, 0.35f);
        var tile = Stuff.Of(Laid.Tile, new(0.095f, 0.27f, 0.20f), new(0.030f, 0.045f, 0.035f), 0.15f);
        var stone = Stuff.Of(Laid.Plaster, Trim, Joint, 0.5f);
        // Windows stand between the outlets, never over one, where its pier and its dial would hide them.
        var at = new List<(float X, float Wide)>();
        var marks = new List<float> { west - 0.2f };
        marks.AddRange(outlets);
        marks.Sort();
        marks.Add(east + 0.2f);
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            float room = marks[i + 1] - marks[i] - 1.0f;
            if (room < 1.7f) continue;
            int n = Mathf.Max(1, Mathf.FloorToInt(room / (window + 0.5f)));
            for (int k = 0; k < n; k++) at.Add((marks[i] + 0.5f + room * (k + 0.5f) / n, Mathf.Min(window, room / n - 0.40f)));
        }
        if (dial != null)
        {
            // Over the line shaft, in the middle between the last outlet and the corner.
            float x = (marks[^2] + marks[^1]) / 2;
            at.RemoveAll(w => w.X > marks[^2]);
            var face = ShaftDial.Create(dial);
            Put(root, face, x, north, 0, floor + 3.42f);
        }
        void Block(float x0, float x1, float y0, float y1, Material m)
        {
            if (x1 - x0 > 0.01f) b.Add(ModelKit.Box(m, new(x1 - x0, y1 - y0, thick), 0.004f), new((x0 + x1) / 2 - middle, (y0 + y1) / 2, -thick / 2));
        }
        Block(west, east, 0, 1.3f, tile);
        Block(west, east, 1.3f, sill, plaster);
        Block(west, east, sill + head, high, plaster);
        float from = west;
        foreach (var (x, across) in at)
        {
            Block(from, x - across / 2, sill, sill + head, plaster);
            from = x + across / 2;
            Put(root, SteamHall.Window(across, head, 0.22f, lamp: true), x, north, 0, floor + sill);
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

    /// <summary>Stepped brick under a box on a wall that faces +Z. The origin is at the wall, at the height of what rests on it.</summary>
    private static Node3D Corbel()
    {
        var b = new ModelBuilder();
        var brick = Stuff.Of(Laid.Brick, new(0.36f, 0.150f, 0.100f), Joint, 0.5f);
        var stone = Stuff.Of(Laid.Plaster, Trim, Joint, 0.4f);
        b.Add(ModelKit.Box(stone, new(1.04f, 0.10f, 1.02f), 0.02f), new(0, -0.05f, 0.51f));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(brick, new(0.92f - 0.10f * i, 0.13f, 0.84f - 0.22f * i), 0.012f), new(0, -0.165f - 0.13f * i, 0.42f - 0.11f * i));
        return b.Build("Corbel");
    }

    /// <summary>An iron arm from a wall that faces +Z out to a shaft along X, with a bearing at its end. The origin is at the wall, at the height of the shaft.</summary>
    private static Node3D Bracket(float reach)
    {
        var b = new ModelBuilder();
        var green = Stuff.Enamel(SteamProps.Bottle, 0.3f);
        b.Add(ModelKit.Box(green, new(0.26f, 0.95f, 0.07f), 0.015f), new(0, -0.28f, 0.035f));
        b.Add(ModelKit.Box(green, new(0.10f, 0.12f, reach + 0.12f), 0.015f), new(0, -0.17f, reach / 2 + 0.06f));
        b.Rod(green, new(0, -0.66f, 0.06f), new(0, -0.21f, reach * 0.78f), 0.035f, 8);
        b.Add(ModelKit.Ring(Iron, 0.13f, 0.035f), new(0, -0.38f, reach * 0.24f), new(0, 0, 90));
        b.Add(ModelKit.Disc(Brass, 0.105f, 0.15f, 0.012f, 20), new(0, 0, reach), new(0, 0, 90));
        b.Add(ModelKit.Box(green, new(0.12f, 0.12f, 0.20f), 0.015f), new(0, -0.09f, reach));
        foreach (float y in new[] { 0.10f, -0.66f }) b.Add(ModelKit.Disc(Brass, 0.03f, 0.03f, 0.006f, 8), new(0, y, 0.075f), new(90, 0, 0));
        return b.Build("Bracket");
    }

    /// <summary>
    /// The mill itself, seen over the wall: brick, many equal windows with looms behind them, a stair tower with its water tank, the chimney. Each row is
    /// a floor that takes power, from below, and its windows show how it is served.
    /// </summary>
    private static void Mill(Node3D root, float middle, float front, float ground, int floors, Func<int, float>? served, Func<int, int>? broken, ShaftReading? shaft)
    {
        const float wide = 66, storey = 3.7f, deep = 9, bay = 2.3f; // it goes on beyond the picture on both sides
        const int storeys = 4, signed = 5; // the bay, counted from the middle, that has signs in place of windows
        float high = storeys * storey + 1.5f;
        var b = new ModelBuilder();
        var wall = Stuff.Of(Laid.Brick, BrickBrown, Joint, 0.8f);
        var walled = Stuff.Of(Laid.Brick, BrickBrown.Lerp(Trim, 0.22f), Joint, 0.8f);
        var stone = Stuff.Of(Laid.Plaster, Trim, Joint, 0.6f);
        var dark = b.Paint(new(0.055f, 0.068f, 0.078f), 0.35f);
        var frame = b.Paint(new(0.10f, 0.09f, 0.08f), 0.7f);
        var windows = new MillWindows { Name = "MillWindows", Served = served, Broken = broken, Shaft = shaft };
        b.Add(Flat(wall, new(wide, high, deep)), new(0, high / 2, -deep / 2));
        for (int i = 0; i <= storeys; i++) b.Add(Flat(stone, new(wide + 0.1f, i == storeys ? 0.5f : 0.16f, i == storeys ? 0.5f : 0.16f)), new(0, i == storeys ? high - 0.2f : 0.5f + i * storey, 0.03f));
        int half = Mathf.FloorToInt((wide - 1) / bay / 2 - 0.5f);
        for (int i = -half; i <= half + 1; i++) b.Add(Flat(wall, new(0.42f, high - 0.4f, 0.14f)), new((i - 0.5f) * bay, high / 2 - 0.2f, 0.05f));
        const float tower = -15.5f;
        for (int k = 0; k < storeys; k++)
        {
            float y = 0.5f + k * storey + 1.85f;
            bool works = k < floors;
            var glass = works ? windows.Row(k, bay, y) : dark;
            for (int i = -half; i <= half; i++)
            {
                float x = i * bay;
                if (works && i == signed) continue;
                b.Add(Flat(glass, new(1.45f, 2.1f, 0.04f)), new(x, y, 0.01f));
                for (int n = -1; n <= 1; n++) b.Add(Flat(frame, new(0.05f, 2.1f, 0.04f)), new(x + n * 0.36f, y, 0.035f));
                foreach (float n in new[] { -0.5f, 0.05f, 0.6f }) b.Add(Flat(frame, new(1.45f, 0.05f, 0.04f)), new(x, y + n, 0.035f));
                b.Add(Flat(stone, new(1.7f, 0.12f, 0.2f)), new(x, y - 1.12f, 0.06f));
            }
            // The tower has narrow windows, one over the other, and the sign of each floor. They light only a stair, and long ago somebody has bricked them up: as dark
            // panes they would be counted among those of a floor that goes without.
            foreach (float x in new[] { -1.55f, 1.55f })
            {
                b.Add(Flat(walled, new(0.55f, 1.9f, 0.04f)), new(tower + x, y, 0.60f));
                b.Add(Flat(stone, new(0.75f, 0.16f, 0.10f)), new(tower + x, y + 1.02f, 0.63f));
                b.Add(Flat(stone, new(0.8f, 0.12f, 0.16f)), new(tower + x, y - 1.02f, 0.66f));
            }
            b.Add(Flat(stone, new(4.5f, 0.16f, 0.12f)), new(tower, 0.5f + k * storey, 0.63f));
            if (!works) continue;
            Put(root, SteamProps.MarkSign(k + 1, 3.0f, lamp: true), middle + signed * bay, front + 0.2f, 0, ground + y);
            Put(root, SteamProps.MarkSign(k + 1, 3.0f, lamp: true), middle + tower, front + 0.75f, 0, ground + y + 0.62f); // over the door
        }
        // The door by which the hands come and go.
        b.Add(Flat(stone, new(1.9f, 2.42f, 0.14f)), new(tower, 1.21f, 0.62f));
        b.Add(Flat(Stuff.Enamel(SteamProps.Bottle, 0.4f), new(1.5f, 2.16f, 0.06f)), new(tower, 1.08f, 0.68f));
        b.Add(Flat(dark, new(1.34f, 0.44f, 0.03f)), new(tower, 1.86f, 0.70f));
        b.Add(Flat(frame, new(0.04f, 2.16f, 0.03f)), new(tower, 1.08f, 0.71f));
        foreach (int s in new[] { -1, 1 }) b.Add(Flat(Brass, new(0.05f, 0.28f, 0.05f)), new(tower + s * 0.12f, 1.0f, 0.73f));
        // The stair tower with the tank for the sprinklers, as every mill had one after enough of them had burnt.
        b.Add(Flat(wall, new(4.4f, high + 4.2f, 4.4f)), new(tower, (high + 4.2f) / 2, -1.6f));
        b.Add(Flat(stone, new(4.9f, 0.4f, 4.9f)), new(tower, high + 4.2f, -1.6f));
        b.Add(ModelKit.Box(Stuff.Enamel(SteamProps.Bottle, 0.5f), new(3.6f, 1.9f, 3.6f), 0.04f), new(tower, high + 5.3f, -1.6f));
        b.Add(ModelKit.Box(Stuff.Of(Laid.Tile, Slate, Slate.Darkened(0.5f), 0.4f), new(4.2f, 1.2f, 4.2f), 0.02f, taper: 0.1f), new(tower, high + 6.8f, -1.6f));
        var mill = b.Build("Mill");
        mill.AddChild(windows);
        mill.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        Put(root, mill, middle, front, 0, ground);
        Put(root, SteamProps.Chimney(16, 3), middle + 14, front - 13, 0, ground);
    }
}
