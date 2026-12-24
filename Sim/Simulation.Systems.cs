namespace Sim;

/// <summary>Where in a tick a system added with <see cref="Simulation.AddSystem"/> runs.</summary>
public enum StepPhase
{
    /// <summary>Every tick, after the tick number has advanced and before any agent moves.</summary>
    BeforeAgents = 0,
    /// <summary>Every tick, after agents and NPCs have moved, before the world's own step.</summary>
    AfterAgents = 1,
    /// <summary>Only on ticks where the world stepped (weather, networks, materials, air), right after it.</summary>
    AfterWorld = 2,
}

/// <summary>What a system is told about the tick it runs in.</summary>
/// <param name="Tick">The tick number, counting every call of <see cref="Simulation.Step"/>.</param>
/// <param name="TimeAdvances">
/// Whether simulated time passes in this tick: always in real time, and in turn-based mode only
/// while somebody acts. A system that counts time must count only these ticks, so that the time
/// a player spends thinking makes no difference to the outcome.
/// </param>
/// <param name="TurnBased">Whether the simulation is in turn-based mode.</param>
public readonly record struct StepInfo(long Tick, bool TimeAdvances, bool TurnBased);

// The order of one tick, which replays depend on:
//   1. Tick advances.
//   2. Systems in BeforeAgents.
//   3. Agents, in the order they were added: movement, then work.
//   4. NPCs.
//   5. Systems in AfterAgents.
//   6. On a world step only (every MaterialInterval ticks of advancing time):
//      weather, thaw, networks, materials, air; then systems in AfterWorld.
// Within a phase systems run by ascending order number, and by the order they were added
// where the numbers are equal. This is the one place for a subsystem or a game to hook into
// the step; nothing else should add its own call to Step.
public sealed partial class Simulation
{
    private sealed record SystemEntry(string Name, int Order, long Sequence, Action<StepInfo> Run);

    private readonly List<SystemEntry>[] _systems = { new(), new(), new() };
    private readonly List<SystemEntry> _running = new();
    private bool _runningSystems;
    private long _systemSequence;

    /// <summary>
    /// Adds a system that runs in every tick's <paramref name="phase"/>; see the order of a tick
    /// at the top of this file. Lower <paramref name="order"/> runs first, equal numbers in the
    /// order they were added. Systems are not saved: whoever adds one adds it again after
    /// creating the simulation, before the first step, in the same order. A system added or
    /// removed while a phase is running takes effect from the next phase. A system may not
    /// call <see cref="Step"/>.
    /// </summary>
    public void AddSystem(string name, StepPhase phase, int order, Action<StepInfo> run)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(run);
        if ((int)phase < 0 || (int)phase >= _systems.Length) throw new ArgumentOutOfRangeException(nameof(phase));
        foreach (var list in _systems)
            foreach (var s in list)
                if (s.Name == name) throw new ArgumentException($"A system named '{name}' is already added", nameof(name));
        var entry = new SystemEntry(name, order, _systemSequence++, run);
        var target = _systems[(int)phase];
        int at = target.Count;
        while (at > 0 && target[at - 1].Order > order) at--;
        target.Insert(at, entry);
    }

    /// <summary>Removes a system by name; false if there is none.</summary>
    public bool RemoveSystem(string name)
    {
        foreach (var list in _systems)
            for (int i = 0; i < list.Count; i++)
                if (list[i].Name == name) { list.RemoveAt(i); return true; }
        return false;
    }

    /// <summary>The names of the systems of a phase, in the order they run.</summary>
    public IEnumerable<string> SystemsIn(StepPhase phase)
    {
        foreach (var s in _systems[(int)phase]) yield return s.Name;
    }

    private void RunSystems(StepPhase phase, bool timeAdvances, bool turnBased)
    {
        var list = _systems[(int)phase];
        if (list.Count == 0) return;
        var info = new StepInfo(Tick, timeAdvances, turnBased);
        // A copy, so that a system may add or remove systems; it then holds from the next phase.
        _running.AddRange(list);
        _runningSystems = true;
        try
        {
            for (int i = 0; i < _running.Count; i++) _running[i].Run(info);
        }
        finally
        {
            _runningSystems = false;
            _running.Clear();
        }
    }
}
