using System;
using Godot;
using Sim;
using Tide;
using static PropKit;

/// <summary>How the people and things of Tern House look: which model goes with which type. Furniture only it needs is in TideFurniture.cs.</summary>
public static class TideProps
{
    public static readonly Color[] PartyColors = { new(0.95f, 0.42f, 0.46f), new(1.00f, 0.74f, 0.28f), new(0.50f, 0.72f, 1.00f) };
    public static readonly Color DrownedColor = new(0.36f, 0.86f, 0.74f);

    private static readonly Outfit[] Party =
    {
        new() // the doctor
        {
            Size = 0.98f, Girth = 0.92f, Skin = new(0.62f, 0.43f, 0.32f), Hair = HairStyle.Bun, HairColor = new(0.12f, 0.09f, 0.10f), Coat = CoatStyle.LongCoat,
            CoatColor = new(0.66f, 0.20f, 0.24f), CoatTrim = new(0.95f, 0.90f, 0.84f), Trousers = new(0.20f, 0.18f, 0.22f), Scarf = new(0.95f, 0.92f, 0.86f), ScarfStripe = new(0.80f, 0.30f, 0.30f),
        },
        new() // the ferrywoman
        {
            Size = 1.08f, Girth = 1.18f, Skin = new(0.92f, 0.72f, 0.60f), Hair = HairStyle.Bob, HairColor = new(0.70f, 0.42f, 0.20f), Hat = HatStyle.Bobble,
            HatColor = new(0.86f, 0.60f, 0.16f), HatTrim = new(0.30f, 0.22f, 0.14f), CoatColor = new(0.93f, 0.68f, 0.20f), CoatTrim = new(0.42f, 0.28f, 0.10f), Trousers = new(0.22f, 0.26f, 0.30f), Shoes = new(0.14f, 0.16f, 0.14f),
        },
        new() // the schoolteacher
        {
            Size = 0.95f, Girth = 0.84f, Skin = new(0.96f, 0.80f, 0.70f), Hair = HairStyle.Short, HairColor = new(0.26f, 0.18f, 0.14f), Hat = HatStyle.FlatCap,
            HatColor = new(0.26f, 0.34f, 0.50f), CoatColor = new(0.28f, 0.42f, 0.68f), CoatTrim = new(0.70f, 0.60f, 0.44f), Trousers = new(0.42f, 0.36f, 0.30f), Scarf = new(0.40f, 0.62f, 0.92f), ScarfStripe = new(0.90f, 0.88f, 0.80f),
        },
    };

    private static readonly Outfit Drowned = new()
    {
        Size = 1.06f, Girth = 0.88f, Skin = new(0.50f, 0.72f, 0.66f), Hair = HairStyle.Bob, HairColor = new(0.07f, 0.16f, 0.14f), Coat = CoatStyle.LongCoat,
        CoatColor = new(0.10f, 0.22f, 0.24f), CoatTrim = new(0.24f, 0.46f, 0.40f), Trousers = new(0.08f, 0.14f, 0.16f), Shoes = new(0.10f, 0.18f, 0.17f),
    };

    public static Outfit OutfitOf(TideGame game, Agent agent) => game.MemberOf(agent) is { } who ? Party[who.Index] : Drowned;
    public static Color ColorOf(TideGame game, Agent agent) => game.MemberOf(agent) is { } who ? PartyColors[who.Index] : DrownedColor;

    public static void Register(EntityModels models)
    {
        static float On(Entity e) => e.IsOn ? 1 : 0;
        static object? Text(Entity e, string key) => e.Get(key).AsText;
        static object? Seed(Entity e, World _) => e.Cell.X * 7 + e.Cell.Z;

        var defs = EntityDefTable.CreateDefault();
        var door = models.For(defs["door"]);
        // Every blow from behind pushes it a little, one way and back.
        var shoved = new Motion("", e => e.IsOpen ? 0 : (int)e.Get(TideKeys.Blows).AsNumber % 2, 0.08f, (all, t, _) => all.Rotation = new Vector3(0.05f * t, all.Rotation.Y, 0));
        foreach (string name in new[] { TideDefs.Door, TideDefs.GlassDoor }) models.Register(name, door with { Motions = [.. door.Motions, shoved] });

        // Lamps: what burns is a part of its own, with a light for the eye. The rules go by the LightMap.
        var lit = new Motion[]
        {
            new("Lit", On, 0.2f, (part, t, _) => part.Visible = t > 0.5f),
            new("Light", On, 0.3f, (light, t, _) => { light.Visible = t > 0.01f; ((OmniLight3D)light).LightEnergy = 2.3f * t; }),
        };
        models.Register(TideDefs.Lantern, new(_ => TideFurniture.Lantern()) { Motions = lit, HeldSize = 0.42f });
        models.Register(TideDefs.WallLamp, new(_ => TideFurniture.WallLamp()) { Motions = lit });
        models.Register(TideDefs.OilCan, new(_ => TideFurniture.OilCan()));

        models.Register(TideDefs.Clue, new(shape => TideFurniture.Clue(shape.Variant as string ?? "")) { Variant = (e, _) => Text(e, TideKeys.Look) });
        models.Register(TideDefs.Relic, new(shape => TideFurniture.Relic(shape.Variant is int which ? which : 0)) { Variant = (e, _) => TideGame.WhichOf(e), HeldSize = 0.42f });
        models.Register(TideDefs.Place, new(shape => TideFurniture.Place(shape.Variant is int which ? which : 0)) { Variant = (e, _) => TideGame.WhichOf(e) });
        models.Register(TideDefs.FlareBox, new(_ => TideFurniture.FlareBox()));

        models.Register("armchair", new(_ => MysteryProps.Armchair()));
        models.Register("crate", new(_ => MuseumProps.Crate(0.86f, "TERN")));
        models.Register("barrel", new(_ => TideFurniture.Barrel()));
        models.Register("bed", new(_ => TideFurniture.Bed()));
        models.Register("easel", new(_ => TideFurniture.Easel()));
        models.Register("plant_pot", new(shape => TideFurniture.DeadPlant(shape.Variant is int s ? s : 1)) { Variant = Seed });
        models.Register("lectern", new(_ => MysteryProps.Lectern()));
        models.Register("globe", new(_ => MysteryProps.Globe()));
        models.Register("stove", new(_ => TideFurniture.Stove()));
        models.Register("small_table", new(_ => TideFurniture.Table(0.9f)));
        models.Register("long_table", new(_ => TideFurniture.Table(1.9f)));
        models.Register("rocking_horse", new(_ => TideFurniture.RockingHorse()));
        models.Register("study_desk", new(_ => MysteryProps.StudyDesk(lamp: false)));
        models.Register("rowing_boat", new(_ => TideFurniture.RowingBoat()));
        models.Register("pew", new(_ => MuseumProps.Bench(1.9f, new Color(0.36f, 0.22f, 0.16f))));
        models.Register("bookcase", new(shape => MysteryProps.Bookcase(0.96f, shape.Variant is int s ? s : 1)) { Variant = Seed });
        models.Register("clock", new(_ => MysteryProps.GrandfatherClock(7.7f)));
        models.Register("wine_rack", new(_ => TideFurniture.WineRack()));
        models.Register("wardrobe", new(_ => TideFurniture.Wardrobe()));
        models.Register("painting", new(shape => MuseumProps.Painting(1.1f, 0.9f, (Motif)(shape.Variant is int m ? m % Enum.GetValues<Motif>().Length : 0)))
        {
            Variant = (e, _) => (int)e.Get("motif").AsNumber,
        });
        // The edge of the world holds the sea in and is not to be seen.
        foreach (string edge in new[] { "sea_edge_x", "sea_edge_z" }) models.Register(edge, new(_ => Root("Edge")));
    }
}
