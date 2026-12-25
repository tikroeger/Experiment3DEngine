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
/// <param name="Elapsed">
/// How much simulated time, in ticks, has passed since this phase last ran. Before and after the
/// agents it is 1 in real time and while somebody acts in turn-based mode, 0 while a player
/// thinks, and <see cref="Simulation.MaterialInterval"/> for each step the world settles between
/// two rounds. After the world it is always <see cref="Simulation.MaterialInterval"/>.
/// A system that counts time adds this up and nothing else; then all of them agree, and the time
/// a player spends thinking makes no difference to the outcome.
/// </param>
/// <param name="TurnBased">Whether the simulation is in turn-based mode.</param>
public readonly record struct StepInfo(long Tick, int Elapsed, bool TurnBased)
{
    /// <summary>Does simulated time pass at all in this run?</summary>
    public bool TimeAdvances => Elapsed > 0;
}

// The order of one tick, which replays depend on:
//   1. Tick advances.
//   2. Systems in BeforeAgents.
//   3. Agents, in the order they were added: movement, then work.
//   4. NPCs.
//   5. Systems in AfterAgents.
//   6. On a world step only (every MaterialInterval ticks of advancing time):
//      weather, thaw, networks, materials, air; then systems in AfterWorld.
// Between two rounds of turn-based mode the world settles for RoundSettleSteps world steps in
// one go. Each of them is 2, 5 and 6 above, without a new tick number, agents or NPCs.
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
    /// call <see cref="Step"/>, and a turn it ends with <see cref="EndTurn"/> ends when the
    /// phase is over, so systems are never run inside one another.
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

    // Which systems a step of the world still owes: null if none, otherwise those that come after
    // this one, or all of them for "". Saved, so that a save made in an event of the world's step
    // costs no system its share: the first step of the loaded game begins with it.
    private (string After, int Order)? _owed;

    private void RunOwedSystems()
    {
        int loads = World.LoadCount;
        TellRest();
        if (World.LoadCount != loads) return;
        if (_owed != null) RunSystems(StepPhase.AfterWorld, MaterialInterval);
    }

    /// <summary>The place in a phase from which the systems still have to run.</summary>
    private int FirstOwed(List<SystemEntry> list)
    {
        if (_owed is not { } owed || owed.After == "") return 0;
        // (No lambdas: this runs every step and must allocate nothing.)
        for (int i = 0; i < list.Count; i++)
            if (list[i].Name == owed.After) return i + 1;
        for (int i = 0; i < list.Count; i++) // it is not there any more
            if (list[i].Order > owed.Order) return i;
        return list.Count;
    }

    private void RunSystems(StepPhase phase, int elapsed)
    {
        var list = _systems[(int)phase];
        bool afterWorld = phase == StepPhase.AfterWorld;
        int first = afterWorld ? FirstOwed(list) : 0;
        if (first >= list.Count)
        {
            if (afterWorld) _owed = null;
            return;
        }
        var info = new StepInfo(Tick, elapsed, Mode == TimeMode.TurnBased);
        // A copy, so that a system may add or remove systems; it then holds from the next phase.
        _running.AddRange(list);
        _runningSystems = true;
        int loads = World.LoadCount;
        List<Exception>? errors = null;
        try
        {
            for (int i = first; i < _running.Count && World.LoadCount == loads; i++)
            {
                if (afterWorld) _owed = (_running[i].Name, _running[i].Order);
                // The world has moved, so all have their share of it: one that fails does not stop the others.
                string name = _running[i].Name; // (a load in the middle may empty the list)
                try { _running[i].Run(info); }
                catch (Exception e) when (afterWorld) { World.Note(e, ref errors); }
                Lap?.Invoke(name);
            }
            if (afterWorld && World.LoadCount == loads) _owed = null;
        }
        finally
        {
            _runningSystems = false;
            _running.Clear();
        }
        // Turns that systems ended, or whose agents they had leave. (Inside an event of
        // turn-based mode its own queue is worked off there.)
        if (World.LoadCount == loads) PassOn();
        World.Throw(errors);
    }
}
