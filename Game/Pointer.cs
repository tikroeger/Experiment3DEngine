using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// What the mouse points at: a character, a thing, the ground, or nothing. Only what is drawn counts, so neither walls and
/// roofs that are cut away nor characters and things behind the snow. It knows no game: which characters and things there
/// are is told to it, and what a click on them does is up to the caller.
///
/// Call <see cref="Update"/> once per frame, and again when a click comes in, which may be elsewhere than the mouse was
/// in the last frame; or <see cref="Clear"/> while the mouse has other work, such as a menu (<see cref="OverControls"/>).
/// </summary>
public sealed class Pointer
{
    /// <summary>How far one can point, in metres.</summary>
    public const float Reach = 600;
    /// <summary>
    /// How much farther than the ground a character's middle may be: the ray often meets the ground, or the snow somebody
    /// stands in, just in front of the feet.
    /// </summary>
    private const float Behind = 0.6f;

    private readonly World _world;
    private readonly WorldView _view;

    public Pointer(World world, WorldView view) => (_world, _view) = (world, view);

    /// <summary>The figures that can be pointed at; hidden ones are left out.</summary>
    public IEnumerable<AgentView> People { get; set; } = Array.Empty<AgentView>();

    /// <summary>The things that can be pointed at, or null for none.</summary>
    public EntityView? Things { get; set; }

    /// <summary>Which of the things matter. To point at another is to point at who or what is there otherwise. Null for all.</summary>
    public Func<Entity, bool>? Matters { get; set; }

    /// <summary>How near to a figure one may point and still mean it, in metres.</summary>
    public float PersonMargin { get; set; } = 0.15f;

    /// <summary>The mouse in the window, and the ray from there into the world; <see cref="Along"/> has length 1.</summary>
    public Vector2 At { get; private set; }
    public Vector3 From { get; private set; }
    public Vector3 Along { get; private set; } = Vector3.Forward;

    /// <summary>Which part of the world the ray meets first, whatever stands in front of it. Null for the sky.</summary>
    public RayHit? Hit { get; private set; }

    /// <summary>The place where it does.</summary>
    public Vector3? Point => Hit is { } hit ? From + Along * (float)hit.Distance : null;

    /// <summary>The character pointed at. At most one of this and <see cref="Thing"/> is set: the one in front.</summary>
    public AgentView? Person { get; private set; }

    /// <summary>The thing pointed at. It may have been removed since the last <see cref="Update"/>, see <see cref="Entity.Alive"/>.</summary>
    public Entity? Thing { get; private set; }

    /// <summary>Is it neither a character nor a thing that is pointed at?</summary>
    public bool OnGround => Hit != null && Person == null && Thing == null;

    /// <summary>
    /// The cell that is meant when somebody points at the ground: the one with the snow or water that was hit, which can be
    /// waded into, otherwise the open one in front of what was hit.
    /// </summary>
    public Int3? Cell => Hit is not { } hit ? null
        : !hit.IsFace && _world.GetSolid(hit.Cell) == MaterialTable.Air ? hit.Cell : hit.OpenCell;

    /// <summary>The cell nearest to <see cref="Cell"/> in which somebody can stand, or null if there is none close by.</summary>
    /// <param name="wadeBonus">How much deeper than others they can wade, see <see cref="Agent.WadeBonus"/>.</param>
    public Int3? Standing(int wadeBonus = 0) => Cell is { } cell ? Nav.SnapToStandable(_world, cell, wadeBonus: wadeBonus) : null;

    /// <summary>Looks at what is under a point of the window.</summary>
    public void Update(Camera3D camera, Vector2 at, bool people = true, bool things = true)
    {
        At = at;
        (From, Along) = (camera.ProjectRayOrigin(at), camera.ProjectRayNormal(at));
        Hit = GridRaycast.Cast(_world, From.X, From.Y, From.Z, Along.X, Along.Y, Along.Z, Reach, _view.Cut);
        (Person, Thing) = (null, null);

        float personAt = float.PositiveInfinity;
        if (people) Person = FindPerson(out personAt);
        if (!things || Things?.Pick(From, Along, out float thingAt, Reach) is not { } thing || Matters?.Invoke(thing) == false) return;
        // Somebody behind a chest or a shut door is not meant, and neither is the door behind somebody.
        if (Person != null && personAt - AgentView.Radius < thingAt) return;
        (Person, Thing) = (null, thing);
    }

    /// <summary>Points at nothing.</summary>
    public void Clear() => (Hit, Person, Thing) = (null, null, null);

    private AgentView? FindPerson(out float nearest)
    {
        nearest = float.PositiveInfinity;
        float limit = Sight(_world, _view.Cut, From, Along, Reach) + Behind;
        AgentView? best = null;
        foreach (var view in People)
        {
            if (!view.Visible) continue;
            for (float h = 0.25f; h < AgentView.Height; h += 0.3f)
            {
                var to = view.Position + new Vector3(0, h, 0) - From;
                float along = to.Dot(Along);
                if (along >= limit || along >= nearest || (to - Along * along).Length() >= AgentView.Radius + PersonMargin) continue;
                (best, nearest) = (view, along);
            }
        }
        return best;
    }

    /// <summary>
    /// The distance at which a ray meets the world as it is drawn. The grid takes a cell with a little snow for a full one,
    /// which would hide what stands behind it, so here the ray goes on above the snow.
    /// </summary>
    /// <param name="direction">Of length 1.</param>
    public static float Sight(World world, in Cutaway cut, Vector3 origin, Vector3 direction, float reach = Reach)
    {
        float gone = 0;
        for (int n = 0; n < 24 && gone < reach; n++)
        {
            var from = origin + direction * gone;
            if (GridRaycast.Cast(world, from.X, from.Y, from.Z, direction.X, direction.Y, direction.Z, reach - gone, cut) is not { } hit) return reach;
            float at = gone + (float)hit.Distance;
            if (hit.IsFace || world.GetSolid(hit.Cell) != MaterialTable.Air) return at;

            var p = origin + direction * at;
            float top = hit.Cell.Y + world.GetFill(hit.Cell).Amt / 255f;
            if (p.Y <= top) return at;
            float leaves = Mathf.Min(Leave(p.X, direction.X, hit.Cell.X), Mathf.Min(Leave(p.Y, direction.Y, hit.Cell.Y), Leave(p.Z, direction.Z, hit.Cell.Z)));
            if (direction.Y < 0 && (top - p.Y) / direction.Y is var falls && falls <= leaves) return at + falls;
            gone = at + leaves + 0.0005f;
        }
        return reach;

        static float Leave(float p, float d, int cell) => d > 0 ? (cell + 1 - p) / d : d < 0 ? (cell - p) / d : float.PositiveInfinity;
    }

    /// <summary>Is a point of the window over something of the interface that takes clicks, below this node?</summary>
    public static bool OverControls(Node root, Vector2 at) => root.GetChildren().Any(n => n switch
    {
        Control { Visible: false } or CanvasLayer { Visible: false } => false,
        Control { MouseFilter: Control.MouseFilterEnum.Stop } c when c.GetGlobalRect().HasPoint(at) => true,
        _ => OverControls(n, at),
    });
}
