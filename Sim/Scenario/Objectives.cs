namespace Sim.Scenarios;

public enum ObjectiveState : byte
{
    /// <summary>Not shown to the player yet.</summary>
    Hidden,
    /// <summary>On offer: the player may take it on or leave it.</summary>
    Offered,
    /// <summary>Taken on, or simply the current goal.</summary>
    Active,
    Done,
    Failed,
    /// <summary>Taken back by whoever offered it; neither done nor failed.</summary>
    Withdrawn,
}

/// <summary>
/// A named goal. What changes while playing (and is saved) is <see cref="State"/> and
/// <see cref="Progress"/>; an objective stays as it is across days unless it is <see cref="Daily"/>.
/// </summary>
public sealed class Objective
{
    public Objective(string name) => Name = name;

    public string Name { get; }
    /// <summary>What to show the player.</summary>
    public string Title { get; init; } = "";
    /// <summary>Counts for winning and losing, and for a stage being complete. Optional ones do not.</summary>
    public bool Required { get; init; } = true;
    /// <summary>The stage it belongs to, if any: it becomes active when that stage is entered.</summary>
    public string? Stage { get; init; }
    /// <summary>Progress at which an active objective is done by itself; 0 for none.</summary>
    public long Target { get => _target; set => _target = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(Target), value, "A target cannot be negative"); }
    private long _target;
    /// <summary>A counter whose value is this objective's progress.</summary>
    public string? Counter { get; init; }
    /// <summary>A probe whose passing cells are this objective's progress and whose cell count is its target.</summary>
    public string? Probe { get; init; }
    /// <summary>Ends with the day: when a new day starts, an offer is withdrawn and an active one has failed.</summary>
    public bool Daily { get; init; }
    /// <summary>The state it starts in. Left open, an objective of a stage starts hidden and any other active.</summary>
    public ObjectiveState? Initial { get; init; }
    internal ObjectiveState StartState => Initial ?? (Stage != null ? ObjectiveState.Hidden : ObjectiveState.Active);

    public ObjectiveState State { get; internal set; }
    public long Progress { get; internal set; }
}

/// <summary>A stage or act: a group of objectives that are worked on together.</summary>
public sealed class Stage
{
    public Stage(string name) => Name = name;

    public string Name { get; }
    public string Title { get; init; } = "";
    /// <summary>When to go on to the next stage. Without it: when every required objective of the stage is done.</summary>
    public Condition? AdvanceWhen { get; init; }
    /// <summary>When the stage has failed, besides any required objective of it failing.</summary>
    public Condition? FailWhen { get; init; }
}

/// <summary>
/// The objectives of a scenario and the stages they are grouped into.
///
/// Stages run in the order they were added. Entering one activates its hidden
/// objectives; it is left for the next when its <see cref="Stage.AdvanceWhen"/> holds
/// (by default: all its required objectives are done). Those tests are looked at
/// whenever something has happened, not every tick: a test that depends on time alone
/// needs a timer to make something happen.
/// </summary>
public sealed class ObjectiveSet
{
    private readonly Scenario _s;
    private readonly List<Objective> _all = new();
    private readonly Dictionary<string, Objective> _byName = new(StringComparer.Ordinal);
    private readonly List<Stage> _stages = new();
    private long _settled = -1;

    internal ObjectiveSet(Scenario s) => _s = s;

    /// <summary>All objectives, in the order they were added.</summary>
    public IReadOnlyList<Objective> All => _all;
    public Objective this[string name] => _byName.TryGetValue(name, out var o) ? o : throw new KeyNotFoundException($"No objective '{name}'");
    public Objective? Find(string name) => _byName.GetValueOrDefault(name);

    public IReadOnlyList<Stage> Stages => _stages;
    /// <summary>Index of the current stage: -1 before the first was entered, the number of stages once the last is complete.</summary>
    public int StageIndex { get; internal set; } = -1;
    public Stage? CurrentStage => StageIndex >= 0 && StageIndex < _stages.Count ? _stages[StageIndex] : null;
    public Stage? FindStage(string name) => _stages.Find(s => s.Name == name);

    /// <summary>
    /// Decide the scenario by itself: lost when a required objective of the current stage
    /// fails (or its <see cref="Stage.FailWhen"/> holds), won when the last stage is
    /// complete; without stages, by <see cref="Evaluate"/>.
    /// </summary>
    public bool AutoResolve { get; set; }

    /// <summary>Objective, state before, state now. Like every event here it is raised from the scenario's queue: the objective may have moved on since, and may be changed again.</summary>
    public event Action<Objective, ObjectiveState, ObjectiveState>? Changed;
    public event Action<Objective>? ProgressChanged;
    /// <summary>Stage left (or null), stage entered (or null when the last one is complete).</summary>
    public event Action<Stage?, Stage?>? StageChanged;

    public static string StateName(ObjectiveState state) => state switch
    {
        ObjectiveState.Hidden => "hidden",
        ObjectiveState.Offered => "offered",
        ObjectiveState.Active => "active",
        ObjectiveState.Done => "done",
        ObjectiveState.Failed => "failed",
        _ => "withdrawn",
    };

    public Objective Add(Objective objective)
    {
        var problems = new List<string>();
        Problems(objective, _s, problems, $"objective '{objective.Name}'");
        if (_byName.ContainsKey(objective.Name)) problems.Add($"there is already an objective '{objective.Name}'");
        if (problems.Count > 0) throw new ArgumentException(string.Join("; ", problems));
        AddChecked(objective);
        return objective;
    }

    internal static void Problems(Objective o, INames names, List<string> into, string where)
    {
        if (Scenario.NameProblem(o.Name, "objective") is { } name) into.Add($"{where}: {name}");
        if (o.Target < 0) into.Add($"{where}: the target cannot be negative");
        if (o.Counter != null && o.Probe != null) into.Add($"{where}: progress can follow a counter or a probe, not both");
        if (o.Counter != null && !names.Has(NameKind.Counter, o.Counter)) into.Add($"{where}.counter: unknown counter '{o.Counter}'");
        if (o.Probe != null && !names.Has(NameKind.Probe, o.Probe)) into.Add($"{where}.probe: unknown probe '{o.Probe}'");
        if (o.Stage != null && !names.Has(NameKind.Stage, o.Stage)) into.Add($"{where}.stage: unknown stage '{o.Stage}'");
    }

    internal void AddChecked(Objective o)
    {
        o.State = o.StartState;
        o.Progress = o.Counter != null ? _s.State.Counter(o.Counter) : 0;
        _all.Add(o);
        _byName[o.Name] = o;
        _s.ClaimPending(o);
    }

    public Stage AddStage(Stage stage)
    {
        if (Scenario.NameProblem(stage.Name, "stage") is { } problem) throw new ArgumentException(problem);
        if (FindStage(stage.Name) != null) throw new ArgumentException($"There is already a stage '{stage.Name}'");
        _stages.Add(stage);
        _s.ClaimPendingStage();
        return stage;
    }

    // ---- state changes ----

    /// <summary>Puts an objective into a state, whatever it was in. Returns whether that changed anything.</summary>
    public bool Set(string name, ObjectiveState state) => Set(this[name], state);

    public bool Set(Objective o, ObjectiveState state)
    {
        if (o.State == state) return false;
        // One piece: nobody is told that it is active before it is also known whether it is done already.
        bool own = _s.Begin();
        try
        {
            var old = o.State;
            o.State = state;
            _s.Post(new ScenarioEvent(ScenarioEventKind.Objective, o.Name, _s.Current.Agent, (long)state, (long)old, StateName(state)), o);
            if (state == ObjectiveState.Active) CheckDone(o);
        }
        finally { _s.End(own); }
        return true;
    }

    /// <summary>Puts an objective on offer (again). Progress that is counted by hand starts over.</summary>
    public bool Offer(string name)
    {
        var o = this[name];
        if (o.State is ObjectiveState.Offered or ObjectiveState.Active) return false;
        if (o.Counter == null && o.Probe == null) o.Progress = 0;
        return Set(o, ObjectiveState.Offered);
    }

    /// <summary>Takes on an objective that is on offer. One that is already fulfilled is done at once.</summary>
    public bool Accept(string name) => this[name] is { State: ObjectiveState.Offered } o && Set(o, ObjectiveState.Active);

    /// <summary>Takes an offered or active objective back, without it counting as failed.</summary>
    public bool Withdraw(string name) => this[name] is { State: ObjectiveState.Offered or ObjectiveState.Active } o && Set(o, ObjectiveState.Withdrawn);

    public bool Complete(string name) => this[name] is { State: not (ObjectiveState.Done or ObjectiveState.Failed or ObjectiveState.Withdrawn) } o && Set(o, ObjectiveState.Done);

    public bool Fail(string name) => this[name] is { State: not (ObjectiveState.Done or ObjectiveState.Failed or ObjectiveState.Withdrawn) } o && Set(o, ObjectiveState.Failed);

    public void AddProgress(string name, long by = 1) => SetProgress(this[name], this[name].Progress + by);

    public void SetProgress(Objective o, long progress)
    {
        if (o.Progress == progress) return;
        bool own = _s.Begin();
        try
        {
            TellProgress(o, progress);
            CheckDone(o);
        }
        finally { _s.End(own); }
    }

    private void TellProgress(Objective o, long progress)
    {
        long old = o.Progress;
        o.Progress = progress;
        _s.Post(new ScenarioEvent(ScenarioEventKind.Progress, o.Name, _s.Current.Agent, progress, old), o);
    }

    internal void Tell(in ScenarioEvent e, Objective? subject)
    {
        int epoch = _s.Epoch;
        if (e.Kind == ScenarioEventKind.Objective)
            foreach (var hear in Delegate.EnumerateInvocationList(Changed))
            {
                try { hear(subject!, (ObjectiveState)e.Old, (ObjectiveState)e.Value); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
        else if (e.Kind == ScenarioEventKind.Progress)
            foreach (var hear in Delegate.EnumerateInvocationList(ProgressChanged))
            {
                try { hear(subject!); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
        else
        {
            Stage? old = e.Old >= 0 && e.Old < _stages.Count ? _stages[(int)e.Old] : null, now = e.Value >= 0 && e.Value < _stages.Count ? _stages[(int)e.Value] : null;
            foreach (var hear in Delegate.EnumerateInvocationList(StageChanged))
            {
                try { hear(old, now); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
        }
    }

    /// <summary>Every objective as it was defined, and no stage entered yet.</summary>
    internal void Reset()
    {
        foreach (var o in _all)
        {
            o.State = o.StartState;
            o.Progress = o.Counter != null ? _s.State.Counter(o.Counter) : 0;
            if (o.Probe != null) o.Target = 0; // the probe's count, known again when it has counted
        }
        StageIndex = -1;
        _settled = -1;
    }

    private void CheckDone(Objective o)
    {
        if (o.State != ObjectiveState.Active) return;
        if (o.Probe != null)
        {
            if (_s.Probes.Find(o.Probe) is not { } probe) return;
            int total = probe.Total;
            if (!probe.Exists) return; // its zone is not there: nothing is known, nothing is done
            o.Target = total;
            if (o.Progress != probe.Done) TellProgress(o, probe.Done);
            if (probe.Met) Set(o, ObjectiveState.Done);
        }
        else if (o.Target > 0 && o.Progress >= o.Target) Set(o, ObjectiveState.Done);
    }

    internal void OnEvent(in ScenarioEvent e)
    {
        switch (e.Kind)
        {
            case ScenarioEventKind.Counter:
                for (int i = 0; i < _all.Count; i++)
                    if (_all[i].Counter == e.Name) SetProgress(_all[i], e.Value);
                break;
            case ScenarioEventKind.Probe:
                for (int i = 0; i < _all.Count; i++)
                {
                    var o = _all[i];
                    if (o.Probe != e.Name || _s.Probes.Find(e.Name) is not { } probe) continue;
                    int total = probe.Total; // (counts it if nothing has yet, as right after a load)
                    if (!probe.Exists) continue;
                    bool grew = o.Target != total;
                    o.Target = total;
                    if (grew && o.Progress == probe.Done) TellProgress(o, probe.Done); // the same number of cells, out of more
                    SetProgress(o, probe.Done);
                    CheckDone(o);
                }
                break;
            case ScenarioEventKind.Day:
                for (int i = 0; i < _all.Count; i++)
                {
                    var o = _all[i];
                    if (!o.Daily) continue;
                    if (o.State == ObjectiveState.Offered) Set(o, ObjectiveState.Withdrawn);
                    else if (o.State == ObjectiveState.Active) Set(o, ObjectiveState.Failed);
                }
                break;
        }
    }

    // ---- stages and the outcome ----

    /// <summary>Leaves the current stage for the next one, whatever its objectives say.</summary>
    public void NextStage()
    {
        // (Without stages there is nothing to leave, and nothing to complete.)
        if (_stages.Count > 0 && StageIndex < _stages.Count) EnterStage(StageIndex + 1);
    }

    public void GoToStage(string name)
    {
        int index = _stages.FindIndex(s => s.Name == name);
        if (index < 0) throw new KeyNotFoundException($"No stage '{name}'");
        if (index != StageIndex) EnterStage(index);
    }

    private void EnterStage(int index)
    {
        bool own = _s.Begin();
        try { EnterStageNow(index); }
        finally { _s.End(own); }
    }

    private void EnterStageNow(int index)
    {
        var old = CurrentStage;
        int oldIndex = StageIndex;
        StageIndex = index;
        _s.StageChosen();
        var now = CurrentStage;
        _s.Post(new ScenarioEvent(ScenarioEventKind.Stage, now?.Name ?? "", Value: index, Old: oldIndex, Text: old?.Name));
        if (now != null)
        {
            for (int i = 0; i < _all.Count; i++)
                if (_all[i].Stage == now.Name && _all[i].State == ObjectiveState.Hidden) Set(_all[i], ObjectiveState.Active);
        }
        else if (AutoResolve) _s.Resolve(ScenarioOutcome.Won, "all stages complete");
    }

    /// <summary>
    /// Win or lose by the required objectives: lost as soon as one has failed, won when
    /// all are done (and there is at least one), undecided otherwise.
    /// </summary>
    public ScenarioOutcome Evaluate()
    {
        bool any = false, allDone = true;
        foreach (var o in _all)
        {
            if (!o.Required) continue;
            any = true;
            if (o.State == ObjectiveState.Failed) return ScenarioOutcome.Lost;
            if (o.State != ObjectiveState.Done) allDone = false;
        }
        return any && allDone ? ScenarioOutcome.Won : ScenarioOutcome.None;
    }

    /// <summary>Looks at stages and the outcome if anything has happened since the last look. Returns whether that queued new events.</summary>
    internal bool Settle(int epoch)
    {
        if (_settled == _s.Version) return false;
        _settled = _s.Version;
        int before = _s.QueueCount;
        if (_stages.Count > 0)
        {
            if (StageIndex < 0) EnterStage(0);
            else if (CurrentStage is { } stage)
            {
                bool anyRequired = false, allDone = true, failed = stage.FailWhen != null && _s.Holds(stage.FailWhen);
                if (epoch != _s.Epoch) return false;
                for (int i = 0; i < _all.Count; i++)
                {
                    var o = _all[i];
                    if (!o.Required || o.Stage != stage.Name) continue;
                    anyRequired = true;
                    if (o.State == ObjectiveState.Failed) failed = true;
                    if (o.State != ObjectiveState.Done) allDone = false;
                }
                if (failed)
                {
                    if (AutoResolve) _s.Resolve(ScenarioOutcome.Lost, $"stage '{stage.Name}' failed");
                }
                else
                {
                    bool advance = stage.AdvanceWhen != null ? _s.Holds(stage.AdvanceWhen) : anyRequired && allDone;
                    if (epoch != _s.Epoch) return false;
                    if (advance) EnterStage(StageIndex + 1);
                }
            }
        }
        else if (AutoResolve && _s.Outcome == ScenarioOutcome.None)
        {
            var outcome = Evaluate();
            if (outcome != ScenarioOutcome.None) _s.Resolve(outcome, outcome == ScenarioOutcome.Won ? "all objectives done" : "an objective failed");
        }
        return _s.QueueCount > before;
    }

    internal bool IsSettled => _settled == _s.Version;
    internal void MarkSettled(bool settled) => _settled = settled ? _s.Version : -1;
}
