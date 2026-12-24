using Sim;

namespace SnowDay;

// Nothing in this file knows about snow: a job is any task with measurable progress at
// some place in the world, so that other games can use it too.

public enum JobState
{
    Offered,
    /// <summary>Promised: it is now expected to be finished.</summary>
    Accepted,
    Done,
    /// <summary>Promised but not finished in time.</summary>
    Broken,
}

/// <summary>A paid task somebody offers.</summary>
public sealed class Job
{
    public required string Client { get; init; }
    public required string Task { get; init; }
    public required int Pay { get; init; }
    /// <summary>The cells the task is about.</summary>
    public required IReadOnlyList<Int3> Place { get; init; }
    /// <summary>Whether one cell of <see cref="Place"/> is as it should be.</summary>
    public required Func<Int3, bool> IsCellDone { get; init; }
    public JobState State { get; internal set; } = JobState.Offered;

    public int CellsDone => State == JobState.Done ? Place.Count : Place.Count(IsCellDone);
}

/// <summary>
/// Offers jobs, notices when they are finished, and remembers broken promises: a client
/// who was let down offers nothing for a while.
/// </summary>
public sealed class JobBoard
{
    /// <summary>Days without offers from a client after a broken promise.</summary>
    public const int GrudgeDays = 3;

    private readonly List<Job> _jobs = new();
    private readonly Dictionary<string, int> _grudgeUntil = new();

    /// <param name="before">A board whose clients' memory this one takes over, e.g. from the level before.</param>
    public JobBoard(JobBoard? before = null)
    {
        if (before != null) _grudgeUntil = new(before._grudgeUntil);
    }

    /// <summary>Today's jobs.</summary>
    public IReadOnlyList<Job> Jobs => _jobs;
    /// <summary>What the jobs finished today have paid.</summary>
    public int Earned => _jobs.Where(j => j.State == JobState.Done).Sum(j => j.Pay);

    /// <summary>Promised jobs that still need work.</summary>
    public IEnumerable<Job> Unfinished => _jobs.Where(j => j.State == JobState.Accepted && j.CellsDone < j.Place.Count);

    public event Action<Job>? Completed;

    /// <summary>Clears the board for a new day.</summary>
    public void Clear() => _jobs.Clear();

    /// <summary>Whether a client was let down lately and asks for nothing.</summary>
    public bool BearsGrudge(string client, int day) => _grudgeUntil.TryGetValue(client, out int until) && day <= until;

    /// <summary>Puts up a job. Returns false if the client bears a grudge or there is nothing to do.</summary>
    public bool Offer(Job job, int day)
    {
        if (BearsGrudge(job.Client, day)) return false;
        if (job.CellsDone == job.Place.Count) return false;
        _jobs.Add(job);
        return true;
    }

    public bool Accept(Job job)
    {
        if (job.State != JobState.Offered || !_jobs.Contains(job)) return false;
        job.State = JobState.Accepted;
        return true;
    }

    /// <summary>The client has stopped waiting for somebody to promise.</summary>
    public bool Withdraw(Job job) => job.State == JobState.Offered && _jobs.Remove(job);

    /// <summary>Completes the accepted jobs that are finished.</summary>
    public void Update()
    {
        foreach (var job in _jobs)
        {
            if (job.State != JobState.Accepted || job.CellsDone < job.Place.Count) continue;
            job.State = JobState.Done;
            Completed?.Invoke(job);
        }
    }

    /// <summary>The day is over: what was promised and is not finished counts as broken.</summary>
    public void Close(int day)
    {
        foreach (var job in _jobs)
        {
            if (job.State != JobState.Accepted) continue;
            job.State = JobState.Broken;
            _grudgeUntil[job.Client] = day + GrudgeDays;
        }
    }
}
