namespace Sim;

public enum EntityChangeKind : byte
{
    /// <summary>It has come into being.</summary>
    Added,
    /// <summary>It was put somewhere else: placed, picked up, dropped, stored.</summary>
    Moved,
    /// <summary>One of its state values changed.</summary>
    State,
    /// <summary>It is gone for good.</summary>
    Removed,
}

/// <summary>One piece of news about an entity, as <see cref="EntityStore.Changed"/> tells it.</summary>
/// <param name="Key">For <see cref="EntityChangeKind.State"/> the name of the value; otherwise null.</param>
/// <param name="By">
/// The agent whose doing it was: whoever carried out the verb or the job, walked through the
/// door, dropped the thing. Null if it was nobody: a rule, a system, the game, a handler of
/// other news. It may have left the simulation (<see cref="Agent.Gone"/>) in the meantime.
/// </param>
public readonly record struct EntityChange(EntityChangeKind Kind, Entity Entity, string? Key, Agent? By);

// Who did it. While an agent does something (a verb's handler, a job's Complete and Done, a door
// opened in walking, Drop and Give) the world knows it as the one acting; everybody else who
// changes something is nobody. Two rules keep that true:
//
// - The agent is noted in the piece of news when the change is made and travels with it. Whoever
//   is acting when the news is told does not matter, so it may be told later.
// - While news is told nobody is acting: what a handler changes is the game's doing and not the
//   agent's, however directly it follows. A handler that sees it differently says so (DoAs).
public sealed partial class World
{
    private Agent? _acting;
    /// <summary>For the engine's own handlers that take note of a change when it is made (<see cref="EntityStore.Noted"/>): who is making it.</summary>
    internal Agent? Acting => _acting;

    /// <summary>
    /// Makes changes in the name of an agent, or of nobody (null): what entities undergo in
    /// <paramref name="changes"/> is told as its doing (<see cref="EntityChange.By"/>). For a game
    /// whose handler goes on with what an agent began, <c>world.DoAs(change.By, () => lamp.Set("on", true))</c>,
    /// or that has agents do things without a verb or a job. Verbs and jobs need none of this.
    /// </summary>
    public void DoAs(Agent? agent, Action changes)
    {
        using (As(agent)) changes();
    }

    /// <summary><see cref="DoAs"/> without a delegate: until what this returns is disposed of.</summary>
    internal ActingScope As(Agent? agent)
    {
        var scope = new ActingScope(this, _acting);
        _acting = agent;
        _scopes++;
        return scope;
    }

    internal readonly struct ActingScope(World world, Agent? before) : IDisposable
    {
        public void Dispose()
        {
            world._acting = before;
            world._scopes--;
        }
    }

    /// <summary>
    /// Around every place where the engine calls the game's code before its own work is done, above
    /// all where an event is raised: until what this returns is disposed of, something is under
    /// way, and <see cref="Simulation.AtSavePoint"/> waits. Changes nothing about who is acting.
    /// (<see cref="As"/>, for verbs, jobs and news of the world, does the same by itself.)
    /// </summary>
    internal ActingScope Telling() => As(_acting);

    private int _scopes;
    /// <summary>Is a change being made, or the game's code being called from the middle of something?</summary>
    internal bool UnderWay => _scopes > 0 || _holding > 0 || _raisingHeld;
}
