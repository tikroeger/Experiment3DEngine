namespace Sim;

/// <summary>
/// What is different about the body of an agent that is not like other people: what it passes
/// through, what stops it, who sees it when, and what it is bound to. Data, given with
/// <see cref="SpiritSim.SetBody"/>; an agent without one is as solid as ever. A ghost, a
/// shadow, a swarm of moths, a floating lantern: what it is, the game says.
/// </summary>
public sealed record AgentBody
{
    /// <summary>Goes through walls, thin and thick.</summary>
    public bool Walls { get; init; }
    /// <summary>Goes up and down through floors and ceilings one cell thick (which takes <see cref="Floats"/>).</summary>
    public bool Floors { get; init; }
    /// <summary>Goes through doors, furniture and people without opening or moving them, and is in nobody's way itself.</summary>
    public bool Things { get; init; }
    /// <summary>Needs no ground: over gaps, water and snow, and up and down in the open.</summary>
    public bool Floats { get; init; }
    /// <summary>
    /// Leaves no trace: no footsteps to hear, no weight on ice. What notices steps (plates, prints, traps) asks
    /// <see cref="Agent.LeavesTraces"/>, a rule asks <c>agent.traceless</c>.
    /// </summary>
    public bool Traceless { get; init; }

    /// <summary>
    /// What stops it all the same, by name: things whose value "ward" (<see cref="StateKeys.Ward"/>) is one of these, zones with
    /// such a tag, and materials (an iron wall, a floor of ash). A thing in a cell or on a threshold bars the way
    /// <see cref="SpiritSim.WardReach"/> cells up and down as well, so that it is neither floated over nor passed below.
    /// </summary>
    public IReadOnlyList<string> StoppedBy { get; init; } = [];
    /// <summary>Goes into no cell lighter than this (0 to 255), unless it is out of a lighter one. Null: does not mind.</summary>
    public int? MaxLight { get; init; }

    /// <summary>
    /// When it is seen: if any one of these holds. Null: as anybody is. An empty list: never.
    /// The same goes for NPCs, for what a view shows and for rules.
    /// </summary>
    public IReadOnlyList<SeenIf>? Seen { get; init; }

    /// <summary>What it cannot get away from. Null: goes where it likes.</summary>
    public Tie? Tie { get; init; }

    internal string? Problem()
    {
        if (StoppedBy == null) return "the list of what stops it is missing";
        foreach (string name in StoppedBy)
            if (Scenarios.Scenario.NameProblem(name, "ward") is { } bad) return bad;
        if (MaxLight is < 0 or > 255) return "light is from 0 to 255";
        if (Seen != null)
            foreach (var s in Seen)
            {
                if (s == null) return "an entry of when it is seen is missing";
                if (s.By != null && Scenarios.Scenario.NameProblem(s.By, "tag") is { } tag) return tag;
                if (s.Through != null && Scenarios.Scenario.NameProblem(s.Through, "device") is { } device) return device;
                if (s.MinLight is < 0 or > 255 || s.MaxLight is < 0 or > 255) return "light is from 0 to 255";
                if (!(s.Within > 0)) return "the distance it is seen within must be above 0";
                if (!Agent.IsFactor(s.Strength)) return "how well it is seen must be a finite number, not below 0";
            }
        if (Tie is { } tie)
        {
            if (tie.Reach < 0) return "the reach of a tie cannot be below 0";
            if (tie.Thing < 0) return "a tie is to a thing by its id, which is not below 0";
            foreach (string? zone in (string?[])[tie.Zone, tie.RestsIn, tie.Raises])
                if (zone != null && Scenarios.Scenario.NameProblem(zone, "name") is { } bad) return bad;
        }
        return null;
    }
}

/// <summary>One set of circumstances in which somebody is seen: all of them have to hold.</summary>
public sealed record SeenIf
{
    /// <summary>Only by those with this tag (of scenario logic, "party" or "team:1" as well).</summary>
    public string? By { get; init; }
    /// <summary>
    /// Only by somebody who holds a thing whose value "reveals" (<see cref="StateKeys.Reveals"/>) is this and which is not switched off:
    /// a lens, a camera, a certain lantern.
    /// </summary>
    public string? Through { get; init; }
    /// <summary>Only its reflection is seen, in a thing on a wall whose value "mirror" (<see cref="StateKeys.Mirror"/>) is true. <see cref="Within"/> counts the whole way over the mirror.</summary>
    public bool InMirror { get; init; }
    /// <summary>Only where it is as light as this, 0 to 255.</summary>
    public int MinLight { get; init; }
    /// <summary>Only where it is no lighter than this.</summary>
    public int MaxLight { get; init; } = 255;
    /// <summary>Only from this near, metres.</summary>
    public double Within { get; init; } = double.PositiveInfinity;
    /// <summary>How well it is seen then, as a factor like <see cref="Agent.Visibility"/>.</summary>
    public double Strength { get; init; } = 1;
}

/// <summary>What an agent is bound to: a thing, wherever that is taken, or a zone.</summary>
public sealed record Tie
{
    /// <summary>The thing, by its id.</summary>
    public int? Thing { get; init; }
    /// <summary>The zone it does not leave.</summary>
    public string? Zone { get; init; }
    /// <summary>How far from the thing it gets, in cells. If the thing is carried away it can only come nearer.</summary>
    public int Reach { get; init; } = 8;
    /// <summary>It is laid to rest when the thing is no more: burnt, broken, removed.</summary>
    public bool RestsWithoutIt { get; init; }
    /// <summary>It is laid to rest when the thing is in this zone.</summary>
    public string? RestsIn { get; init; }
    /// <summary>The scenario event raised when it is laid to rest.</summary>
    public string? Raises { get; init; }
}

/// <summary>An agent's body with what is worked out from it.</summary>
internal sealed class Spirit(SpiritSim all, Agent agent, AgentBody body)
{
    public readonly AgentBody Body = body;
    public bool Hidden;
    private readonly ushort[] _materials = all.MaterialsNamed(body.StoppedBy);

    public bool Solidless => Body.Walls || Body.Floors;

    /// <summary>Is this material one that stops it?</summary>
    private bool Stops(ushort material) => material != MaterialTable.Air && Array.IndexOf(_materials, material) >= 0;

    /// <summary>Is there anything that keeps it from being in a cell?</summary>
    public bool BarredFrom(World w, Int3 cell)
    {
        if (Body.StoppedBy.Count == 0) return false;
        if (_materials.Length > 0)
        {
            var up = cell + Int3.Up;
            var down = cell + Int3.Down;
            if (Stops(w.GetSolid(cell)) || Stops(w.GetSolid(up)) || Stops(w.GetFill(cell).Mat) || Stops(w.GetFill(up).Mat)
                || Stops(w.GetSolid(down)) || Stops(w.GetFill(down).Mat) || Stops(w.GetFace(cell, Axis.Y))) return true;
        }
        if (all.WardIn(cell, Body.StoppedBy)) return true;
        if (w.Zones.Count > 0)
            for (int i = 0; i < Body.StoppedBy.Count; i++)
                if (w.Zones.FirstAt(cell, Body.StoppedBy[i]) != null) return true;
        return false;
    }

    /// <summary>Does something on the faces between two cells side by side, or one above the other, stop it?</summary>
    public bool BarredBetween(World w, Int3 a, Int3 b)
    {
        if (Body.StoppedBy.Count == 0) return false;
        var face = FaceRef.Between(a, b);
        if (_materials.Length > 0)
            for (int y = 0; y < 2; y++)
                if (Stops(w.GetFace(new Int3(face.Cell.X, face.Cell.Y + y, face.Cell.Z), face.Axis))) return true;
        return all.WardOn(face, Body.StoppedBy);
    }

    /// <summary>Would it rather not take this step, for the light or because of what it is bound to?</summary>
    public bool Refuses(Int3 a, Int3 b)
    {
        if (Body.MaxLight is { } most && all.LightAt(b) is var light && light > most && light >= all.LightAt(a)) return true;
        if (Body.Tie is not { } tie) return false;
        long after = all.Beyond(tie, b);
        return after > 0 && after >= all.Beyond(tie, a);
    }

    public Agent Agent => agent;
}
