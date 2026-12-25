using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>What a model of an entity is built from. Models with equal values here share their meshes.</summary>
/// <param name="Size">
/// Width, height and depth in metres. For something on a face: its extent along the face, upwards, and the thickness of a wall.
/// </param>
/// <param name="Height">
/// How much of the height is to be drawn. Less than the full height where a building is cut open; only
/// models with <see cref="EntityModel.CanBeCut"/> ever see that.
/// </param>
/// <param name="Style">Colours and forms, see <see cref="Furnishing"/>.</param>
/// <param name="Tint">Colour of this one, from its "tint" value.</param>
/// <param name="Flat">It lies on a floor or hangs under a ceiling instead of on a wall.</param>
/// <param name="Variant">Whatever <see cref="EntityModel.Variant"/> gave.</param>
public sealed record EntityShape(EntityDef Def, Vector3 Size, float Height, Furnishing Style, Color? Tint, bool Flat, object? Variant)
{
    public bool IsCut => Height < Size.Y - 0.001f;
}

/// <summary>Puts a part of a model into the pose for a value.</summary>
public delegate void PosePart(Node3D part, float value, EntityShape shape);

/// <summary>
/// One moving part. <paramref name="Goal"/> reads the state of the entity; the value glides there from wherever it is
/// and <paramref name="Pose"/> shows it. Right after an entity appears, or a save was loaded, it is at its goal at once.
/// </summary>
/// <param name="Part">Name (or path) of a node in the model; "" for the model itself. Missing parts are skipped.</param>
/// <param name="Seconds">About how long it takes to get there.</param>
public sealed record Motion(string Part, Func<Entity, float> Goal, float Seconds, PosePart Pose);

/// <summary>
/// How a type of entity looks. <paramref name="Build"/> returns a node that faces +Z, with its origin on the ground in
/// the middle of its footprint; for something on a wall, at the middle of its lower edge on the surface of the wall
/// (doors, windows and others in the opening itself: in the middle of the wall).
/// </summary>
public sealed record EntityModel(Func<EntityShape, Node3D> Build)
{
    public IReadOnlyList<Motion> Motions { get; init; } = Array.Empty<Motion>();
    /// <summary>Anything else the shape depends on, such as a number painted on it. Must be comparable (a number, text, tuple or record).</summary>
    public Func<Entity, World, object?>? Variant { get; init; }
    /// <summary>Build follows <see cref="EntityShape.Height"/>. Other models are squashed where the wall they stand in is lowered.</summary>
    public bool CanBeCut { get; init; }
    /// <summary>
    /// Where a lowered wall would leave something usable hanging in the air, a piece of the wall is left standing behind it. If this is off,
    /// the thing is hidden with the wall: for what is there in numbers and does not matter much, such as darts.
    /// </summary>
    public bool KeepsWall { get; init; } = true;
    /// <summary>Longest side in metres while carried in the hand, if it is not smaller anyway.</summary>
    public float HeldSize { get; init; } = 0.34f;
    /// <summary>How it is turned in the hand, in degrees; the hand grips it at the top.</summary>
    public Vector3 HeldTurn { get; init; }
    /// <summary>Copies of the built node are used for several entities. Turn off for nodes with a script of their own.</summary>
    public bool Shared { get; init; } = true;
}

/// <summary>
/// Which type of entity has which model, by name. A game starts from <see cref="CreateDefault"/> and adds or replaces
/// entries; types nobody registered show as a plain box of their size.
/// </summary>
public sealed class EntityModels
{
    private readonly Dictionary<string, EntityModel> _byName = new();
    private readonly Dictionary<string, EntityModel> _climbs = new(); // made when first asked for

    /// <summary>For entities without a "style" value of their own.</summary>
    public Furnishing Style { get; set; } = Furnishing.Cosy;
    /// <summary>What a "style" value can name.</summary>
    public Dictionary<string, Furnishing> Styles { get; } = new();
    /// <summary>For types without a model.</summary>
    public EntityModel Fallback { get; set; } = new(EntityProps.Fallback);

    public void Register(string typeName, EntityModel model) => _byName[typeName] = model;

    public EntityModel For(EntityDef def) => _byName.GetValueOrDefault(def.Name) ?? (def.Climb != null || def.ReachOver || def.Carries ? _climbs.TryGetValue(def.Name, out var own) ? own : _climbs[def.Name] = ClimbModels.For(def) : def.Shape != null ? ShapeModels.Blocks : Fallback);

    public Furnishing StyleOf(Entity e) =>
        e.Get("style") is { Kind: EntityValueKind.Text } name && Styles.TryGetValue(name.AsText, out var style) ? style : Style;

    /// <summary>The types of <see cref="EntityDefTable.CreateDefault"/> and the styles of <see cref="Furnishing.All"/>.</summary>
    public static EntityModels CreateDefault(Furnishing? style = null)
    {
        var models = new EntityModels { Style = style ?? Furnishing.Cosy };
        foreach (var s in Furnishing.All) models.Styles[s.Name] = s;

        static float Open(Entity e) => e.IsOpen ? 1 : 0;
        static float On(Entity e) => e.IsOn ? 1 : 0;
        static float Locked(Entity e) => e.IsLocked ? 1 : 0;

        models.Register("door", new(EntityProps.Door)
        {
            CanBeCut = true, Variant = (e, world) => DoorHang.Of(e, world),
            Motions = new Motion[]
            {
                new("LeafLow", Open, 0.55f, EntityProps.SwingDoor), new("LeafHigh", Open, 0.55f, EntityProps.SwingDoor),
            },
        });
        models.Register("window", new(EntityProps.Window)
        {
            CanBeCut = true,
            Motions = new Motion[] { new("Sash", Open, 0.5f, (sash, t, shape) => sash.Position = new(0, t * EntityProps.SashTravel(shape), 0)) },
        });
        models.Register("chest", new(EntityProps.Chest)
        {
            Motions = new Motion[]
            {
                new("Lid", Open, 0.5f, (lid, t, _) => lid.Rotation = new(-1.9f * t, 0, 0)),
                new("Padlock", Locked, 0.2f, (padlock, t, _) => { padlock.Visible = t > 0.01f; padlock.Scale = Vector3.One * Mathf.Max(t, 0.01f); }),
            },
        });
        models.Register("key", new(EntityProps.Key) { HeldSize = 0.30f, HeldTurn = new(0, 0, -90) });
        models.Register("switch", new(EntityProps.Switch)
        {
            Motions = new Motion[]
            {
                new("Lever", On, 0.22f, (lever, t, _) => lever.Rotation = new(Mathf.Lerp(0.85f, -0.85f, t), 0, 0)),
                new("Lit", On, 0.22f, (lit, t, _) => lit.Visible = t > 0.5f),
            },
        });
        models.Register("lamp", new(EntityProps.Lamp)
        {
            Motions = new Motion[]
            {
                new("Lit", On, 0.15f, (lit, t, _) => lit.Visible = t > 0.5f),
                new("Light", On, 0.25f, (light, t, _) => { light.Visible = t > 0.01f; ((OmniLight3D)light).LightEnergy = EntityProps.LampEnergy * t; }),
            },
        });
        return models;
    }
}

/// <summary>
/// Where a door hangs. Read from the values "hinge" and "swing" of the entity, each "low" or "high": at which end of the
/// opening along its axis the hinges are, and towards which side it opens. What is not given follows from what is around it.
/// </summary>
/// <param name="AlongX">The opening runs along the X axis of the world.</param>
public readonly record struct DoorHang(bool HingeHigh, bool SwingHigh, bool AlongX)
{
    public static DoorHang Of(Entity e, World world)
    {
        bool alongX = e.Axis != Axis.X;
        string hinge = e.Get("hinge").AsText, swing = e.Get("swing").AsText;
        if (e.Placement != EntityPlacement.Face || e.Axis == Axis.Y) return new(hinge == "high", swing != "low", alongX);

        var best = new DoorHang(false, true, alongX);
        int least = int.MaxValue;
        foreach (bool swingHigh in new[] { true, false })
        foreach (bool hingeHigh in new[] { false, true })
        {
            if (hinge.Length > 0 && hingeHigh != (hinge == "high")) continue;
            if (swing.Length > 0 && swingHigh != (swing == "high")) continue;
            int bad = Trouble(e, world, hingeHigh, swingHigh);
            if (bad < least) (least, best) = (bad, new(hingeHigh, swingHigh, alongX));
        }
        return best;
    }

    /// <summary>How unsuitable a way of hanging is.</summary>
    private static int Trouble(Entity e, World world, bool hingeHigh, bool swingHigh)
    {
        bool x = e.Axis == Axis.X;
        int width = e.Def.Size.X, end = hingeHigh ? width - 1 : 0;
        Int3 Along(int i, int out_) => x ? new(e.Cell.X + out_, e.Cell.Y, e.Cell.Z + i) : new(e.Cell.X + i, e.Cell.Y, e.Cell.Z + out_);
        int side = swingHigh ? 0 : -1;
        int trouble = 0;

        // Not into a block or a step, and rather into the house than out of it.
        for (int i = 0; i < width; i++)
            if (world.GetSolid(Along(i, side)) != MaterialTable.Air) trouble += 20;
        bool roofed = WallCut.CeilingAbove(world, Along(0, side)) != null, otherRoofed = WallCut.CeilingAbove(world, Along(0, -1 - side)) != null;
        if (!roofed && otherRoofed) trouble += 4;

        // Open, it should lie against a wall if there is one.
        var axis = x ? Axis.Z : Axis.X;
        if (world.GetFace(Along(hingeHigh ? width : 0, side), axis) != MaterialTable.Air || world.IsFullSolid(Along(hingeHigh ? width : -1, side))) trouble -= 1;
        // Two doors side by side part in the middle.
        foreach (var other in world.Entities.OnFace(Along(hingeHigh ? end + 1 : -1, 0), e.Axis))
            if (other.Def == e.Def) trouble += 2;
        return trouble;
    }
}
