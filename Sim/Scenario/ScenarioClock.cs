using System.Globalization;

namespace Sim.Scenarios;

/// <summary>
/// The one scenario time. It has two faces:
///
/// <see cref="Ticks"/> counts simulated time, 60 to the second. In real time it advances
/// by one on every simulation step. In turn-based mode it advances only on steps during
/// which somebody is acting (<see cref="StepInfo.TimeAdvances"/>: the same steps on which
/// snow, water and NPC senses move), plus, when a round ends, by the second the world
/// takes to settle (<see cref="Simulation.RoundSettleSteps"/>; or by <see cref="RoundTicks"/>
/// if a game says what a round is worth). Frames that pass while the player thinks add
/// nothing, so a deadline depends on what was done and never on how long it took to decide.
///
/// The calendar (<see cref="Day"/>, <see cref="TimeOfDay"/>) runs off those ticks at a
/// rate a game chooses (<see cref="SetRate"/>): 48 clock seconds per simulated second is
/// 0.8 game minutes a second. It is kept in whole sixtieths of a clock second with an
/// exact remainder, so no rate drifts.
/// </summary>
public sealed class ScenarioClock
{
    public const int TicksPerSecond = 60;

    private readonly Scenario _s;
    private long _nextDay;

    internal ScenarioClock(Scenario s)
    {
        _s = s;
        Recalculate();
    }

    /// <summary>Simulated time that has passed, in ticks of 1/60 s.</summary>
    public long Ticks { get; internal set; }
    /// <summary>Simulated seconds that have passed.</summary>
    public double Seconds => Ticks / (double)TicksPerSecond;

    /// <summary>Calendar time since the start of day 1, in 1/60 of a clock second.</summary>
    public long ClockTicks { get; internal set; }
    internal long Frac;
    internal int RateNum = 1, RateDen = 1;

    /// <summary>Clock seconds that pass per simulated second, as an exact fraction.</summary>
    public (int Num, int Den) Rate => (RateNum, RateDen);

    /// <summary>Length of a calendar day in clock seconds (default 24 hours).</summary>
    public long DaySeconds { get; internal set; } = 86400;
    internal long DayTicks => DaySeconds * TicksPerSecond;

    /// <summary>While set, steps and rounds add no time: for cutscenes, menus, a shop between days.</summary>
    public bool Paused { get; set; }

    /// <summary>
    /// What the end of a turn-based round adds, in ticks; -1 (the default) follows the
    /// simulation: the time the world settles between rounds.
    /// </summary>
    public int RoundTicks { get; set; } = -1;

    public long ClockSeconds => ClockTicks / TicksPerSecond;
    /// <summary>Day number, starting at 1.</summary>
    public int Day => (int)(ClockSeconds / DaySeconds) + 1;
    /// <summary>Clock seconds since the day began.</summary>
    public long TimeOfDay => ClockSeconds % DaySeconds;
    public int Hour => (int)(TimeOfDay / 3600);
    public int Minute => (int)(TimeOfDay / 60 % 60);
    /// <summary>The time of day as "HH:MM".</summary>
    public string TimeText => FormatTime(TimeOfDay - TimeOfDay % 60);

    /// <summary>Sets how fast the calendar runs: <paramref name="clockSeconds"/> per <paramref name="simulatedSeconds"/>. 0 stops the calendar.</summary>
    public void SetRate(int clockSeconds, int simulatedSeconds = 1)
    {
        if (clockSeconds < 0 || simulatedSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(clockSeconds));
        RateNum = _setRateNum = clockSeconds;
        RateDen = _setRateDen = simulatedSeconds;
        Frac = 0;
    }

    // What the game set, to go back to when a file without scenario state is loaded.
    private int _setRateNum = 1, _setRateDen = 1;
    private long _setDaySeconds = 86400;

    /// <summary>Back to the start: no time has passed, the calendar shows what <see cref="SetTime"/> set, at the rate and day length the game set.</summary>
    internal void Reset()
    {
        Ticks = 0;
        Frac = 0;
        RateNum = _setRateNum;
        RateDen = _setRateDen;
        DaySeconds = _setDaySeconds;
        ClockTicks = StartClockTicks;
        Paused = false;
        Recalculate();
    }

    public void SetDayLength(long clockSeconds)
    {
        if (clockSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(clockSeconds));
        DaySeconds = _setDaySeconds = clockSeconds;
        Recalculate();
    }

    /// <summary>
    /// Sets the calendar when setting a scenario up. Nothing fires and no timer is moved:
    /// call it before starting timers, and use <see cref="JumpTo"/> once the game runs.
    /// </summary>
    public void SetTime(int day, long timeOfDaySeconds)
    {
        if (day < 1 || timeOfDaySeconds < 0 || timeOfDaySeconds >= DaySeconds) throw new ArgumentOutOfRangeException(nameof(day));
        ClockTicks = ((day - 1) * DaySeconds + timeOfDaySeconds) * TicksPerSecond;
        StartClockTicks = ClockTicks;
        Frac = 0;
        Recalculate();
    }

    /// <summary>What <see cref="SetTime"/> last set: the scenario's starting time, for writing definitions back.</summary>
    internal long StartClockTicks;

    /// <summary>
    /// Moves the calendar forward without the time in between happening: the night after
    /// the day's play is over. Simulated time (<see cref="Ticks"/>) does not move. Clock timers
    /// that were passed over do not fire: repeating and daily ones go on at their next
    /// time, single ones stop (<see cref="TimerSet.Skipped"/> counts both). A new day
    /// raises the day event once.
    /// </summary>
    public void JumpTo(int day, long timeOfDaySeconds)
    {
        if (day < 1 || timeOfDaySeconds < 0 || timeOfDaySeconds >= DaySeconds) throw new ArgumentOutOfRangeException(nameof(day));
        long target = ((day - 1) * DaySeconds + timeOfDaySeconds) * TicksPerSecond;
        if (target < ClockTicks) throw new ArgumentException("The calendar cannot go back");
        int oldDay = Day;
        bool own = _s.Begin();
        try
        {
            ClockTicks = target;
            Frac = 0;
            Recalculate();
            _s.Timers.AfterJump();
            if (Day != oldDay) _s.Post(new ScenarioEvent(ScenarioEventKind.Day, "", Value: Day, Old: oldDay));
        }
        finally { _s.End(own); }
    }

    /// <summary>Jumps to the next time the clock shows a time of day (tomorrow if it is that time now or later).</summary>
    public void JumpToTime(long timeOfDaySeconds) => JumpTo(TimeOfDay < timeOfDaySeconds ? Day : Day + 1, timeOfDaySeconds);

    /// <summary>
    /// Lets simulated time pass without stepping the simulation (waiting, travelling).
    /// Timers and day changes on the way fire in order, each at its own moment.
    /// </summary>
    public void Advance(long ticks)
    {
        if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
        while (ticks > 0)
        {
            long k = Math.Min(ticks, TicksToNextMoment());
            ticks -= k;
            bool own = _s.Begin();
            try
            {
                Ticks += k;
                Frac += k * RateNum;
                ClockTicks += Frac / RateDen;
                Frac %= RateDen;
                if (ClockTicks >= _nextDay) DayRolled();
                _s.Timers.FireDue();
            }
            finally { _s.End(own); }
        }
    }

    internal void TickOnce()
    {
        Ticks++;
        Frac += RateNum;
        if (Frac >= RateDen)
        {
            ClockTicks += Frac / RateDen;
            Frac %= RateDen;
            if (ClockTicks >= _nextDay) DayRolled();
        }
        _s.Timers.FireDue();
    }

    internal void RoundPassed()
    {
        if (Paused) return;
        Advance(RoundTicks >= 0 ? RoundTicks : (long)_s.Sim.RoundSettleSteps * Simulation.MaterialInterval);
    }

    internal void Recalculate() => _nextDay = (ClockTicks / DayTicks + 1) * DayTicks;

    private void DayRolled()
    {
        int old = (int)((_nextDay - 1) / DayTicks) + 1;
        Recalculate();
        _s.Post(new ScenarioEvent(ScenarioEventKind.Day, "", Value: Day, Old: old));
    }

    /// <summary>How many ticks until a timer is due or a day begins; at least 1.</summary>
    private long TicksToNextMoment()
    {
        long k = long.MaxValue;
        if (_s.Timers.NextSim != long.MaxValue) k = _s.Timers.NextSim - Ticks;
        long clockTarget = Math.Min(_s.Timers.NextClock, _nextDay);
        if (RateNum > 0 && clockTarget != long.MaxValue)
        {
            // Smallest k with ClockTicks + (Frac + k * RateNum) / RateDen >= clockTarget.
            long need = (clockTarget - ClockTicks) * RateDen - Frac;
            k = Math.Min(k, need <= 0 ? 1 : (need + RateNum - 1) / RateNum);
        }
        return Math.Max(1, k);
    }

    // ---- reading and writing times ----

    /// <summary>"07:30" or "07:30:15" as clock seconds.</summary>
    public static bool TryParseTime(string text, out long seconds)
    {
        seconds = 0;
        var parts = text.Split(':');
        if (parts.Length is < 2 or > 3) return false;
        long total = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 4 || !long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out long v)) return false;
            if (i > 0 && v >= 60) return false;
            total = total * 60 + v;
        }
        seconds = parts.Length == 2 ? total * 60 : total;
        return true;
    }

    public static long ParseTime(string text) =>
        TryParseTime(text, out long s) ? s : throw new FormatException($"'{text}' is not a time such as 07:30");

    public static string FormatTime(long seconds)
    {
        long h = seconds / 3600, m = seconds / 60 % 60, s = seconds % 60;
        return s == 0 ? $"{h:00}:{m:00}" : $"{h:00}:{m:00}:{s:00}";
    }

    /// <summary>
    /// A length of time in sixtieths of a second: "90t" (ticks), "30s", "0.5s", "5m", "2h",
    /// "00:20" (hours and minutes), or a bare number of seconds.
    /// </summary>
    public static bool TryParseDuration(string text, out long ticks)
    {
        ticks = 0;
        text = text.Trim();
        if (text.Length == 0) return false;
        if (text.Contains(':'))
        {
            if (!TryParseTime(text, out long s)) return false;
            ticks = s * TicksPerSecond;
            return true;
        }
        long unit = TicksPerSecond;
        char last = text[^1];
        if (last is 't' or 's' or 'm' or 'h')
        {
            unit = last switch { 't' => 1, 's' => TicksPerSecond, 'm' => 60 * TicksPerSecond, _ => 3600 * TicksPerSecond };
            text = text[..^1];
        }
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number)) return false;
        decimal exact = number * unit;
        if (exact != decimal.Truncate(exact) || exact > long.MaxValue / 2) return false;
        ticks = (long)exact;
        return true;
    }

    /// <summary>The shortest way of writing a number of ticks that <see cref="TryParseDuration"/> reads back.</summary>
    public static string FormatDuration(long ticks)
    {
        if (ticks % (3600 * TicksPerSecond) == 0 && ticks != 0) return $"{ticks / (3600 * TicksPerSecond)}h";
        if (ticks % (60 * TicksPerSecond) == 0 && ticks != 0) return $"{ticks / (60 * TicksPerSecond)}m";
        if (ticks % TicksPerSecond == 0) return $"{ticks / TicksPerSecond}s";
        return $"{ticks}t";
    }
}

/// <summary>
/// A timer or a scheduled event. One that counts simulated time ("30 s after the alarm")
/// is measured in ticks; one on the clock ("at 07:30", "every 20 minutes until 09:00") in
/// sixtieths of a clock second, so it follows the calendar's rate.
/// </summary>
public sealed class ScenarioTimer
{
    public ScenarioTimer(string name) => Name = name;

    public string Name { get; }
    /// <summary>Counts calendar time instead of simulated time. Always true for a timer with <see cref="At"/>.</summary>
    public bool OnClock { get; set; }
    /// <summary>How long after starting it fires, in its unit. Not used with <see cref="At"/>.</summary>
    public long Delay { get; set; }
    /// <summary>The time of day it fires at, in 1/60 clock seconds since midnight; -1 for none.</summary>
    public long At { get; set; } = -1;
    /// <summary>After firing, fire again this much later; 0 for once only.</summary>
    public long Every { get; set; }
    /// <summary>With <see cref="At"/> and <see cref="Every"/>: the last time of day it may fire at; -1 for no end.</summary>
    public long Until { get; set; } = -1;
    /// <summary>With <see cref="At"/>: start over at that time every day.</summary>
    public bool Daily { get; set; }
    /// <summary>Start as soon as it is added.</summary>
    public bool AutoStart { get; set; }

    public bool Running { get; internal set; }
    public bool Paused { get; internal set; }
    /// <summary>When it fires next, in its unit; meaningful while running and not paused.</summary>
    public long Due { get; internal set; }
    /// <summary>What was left when it was paused.</summary>
    public long LeftWhenPaused { get; internal set; }
    /// <summary>How often it has fired.</summary>
    public long Fired { get; internal set; }
    internal long CycleStart;
    /// <summary>Came with a loaded save and has not been defined by the game (yet).</summary>
    internal bool FromSave;

    /// <summary>A timer in simulated time: fires <paramref name="seconds"/> after it is started, then every <paramref name="everySeconds"/> if given.</summary>
    public static ScenarioTimer After(string name, double seconds, double everySeconds = 0, bool start = false) => new(name)
    {
        Delay = (long)Math.Round(seconds * ScenarioClock.TicksPerSecond),
        Every = (long)Math.Round(everySeconds * ScenarioClock.TicksPerSecond),
        AutoStart = start,
    };

    /// <summary>A scheduled event: at a time of day, optionally repeating every so much clock time until an end time, optionally every day.</summary>
    public static ScenarioTimer AtTime(string name, string at, string? every = null, string? until = null, bool daily = false, bool start = true) => new(name)
    {
        OnClock = true,
        At = ScenarioClock.ParseTime(at) * ScenarioClock.TicksPerSecond,
        Every = every == null ? 0 : ScenarioClock.ParseTime(every) * ScenarioClock.TicksPerSecond,
        Until = until == null ? -1 : ScenarioClock.ParseTime(until) * ScenarioClock.TicksPerSecond,
        Daily = daily,
        AutoStart = start,
    };

    internal string? Problem(long dayTicks)
    {
        if (string.IsNullOrEmpty(Name)) return "a timer needs a name";
        if (Delay < 0 || Every < 0) return "times cannot be negative";
        if (At >= 0 && !OnClock) return "a timer with a time of day runs on the clock";
        if (At >= dayTicks) return "its time of day is beyond the length of a day";
        if (Until >= 0 && (At < 0 || Every <= 0)) return "'until' needs both a time of day and a repeat";
        if (Until >= 0 && (Until < At || Until >= dayTicks)) return "'until' must be a time of day at or after the start";
        if (Daily && At < 0) return "'daily' needs a time of day";
        return null;
    }
}

/// <summary>All timers and scheduled events of a scenario.</summary>
public sealed class TimerSet
{
    private readonly Scenario _s;
    private readonly List<ScenarioTimer> _timers = new();
    private readonly Dictionary<string, ScenarioTimer> _byName = new(StringComparer.Ordinal);

    internal TimerSet(Scenario s) => _s = s;

    internal long NextSim = long.MaxValue, NextClock = long.MaxValue;

    /// <summary>All timers, by name.</summary>
    public IReadOnlyList<ScenarioTimer> All => _timers;
    public ScenarioTimer this[string name] => _byName.TryGetValue(name, out var t) ? t : throw new KeyNotFoundException($"No timer '{name}'");
    public ScenarioTimer? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>Occurrences of clock timers passed over by <see cref="ScenarioClock.JumpTo"/> or missed because a repeat was shorter than a step.</summary>
    public long Skipped { get; internal set; }

    /// <summary>Raised when a timer has fired, before the triggers that listen for it run. The timer is already set for its next time (or stopped) and may be started again.</summary>
    public event Action<ScenarioTimer>? Fired;

    /// <summary>
    /// Adds a timer and returns it. Right after a load, a timer the save already holds is
    /// not replaced: the saved one is returned and runs on as it was.
    /// </summary>
    public ScenarioTimer Add(ScenarioTimer timer)
    {
        if (timer.At >= 0) timer.OnClock = true;
        if (timer.Problem(_s.Clock.DayTicks) is { } problem) throw new ArgumentException($"Timer '{timer.Name}': {problem}");
        if (_byName.TryGetValue(timer.Name, out var known))
        {
            if (!known.FromSave) throw new ArgumentException($"There is already a timer '{timer.Name}'");
            // A loaded save brought this timer whole: it runs on as saved and is now defined.
            known.FromSave = false;
            known.AutoStart = timer.AutoStart;
            return known;
        }
        Insert(timer);
        if (timer.AutoStart) Start(timer);
        return timer;
    }

    /// <summary>Timers are kept by name, so that those due at the same moment fire in an order that does not depend on who added them when.</summary>
    private void Insert(ScenarioTimer timer)
    {
        int at = _timers.Count;
        while (at > 0 && StringComparer.Ordinal.Compare(_timers[at - 1].Name, timer.Name) > 0) at--;
        _timers.Insert(at, timer);
        _byName[timer.Name] = timer;
    }

    private long Now(ScenarioTimer t) => t.OnClock ? _s.Clock.ClockTicks : _s.Clock.Ticks;

    /// <summary>Starts a timer, or starts it over. <paramref name="delay"/> (in its unit) replaces what it was defined with for this run.</summary>
    public void Start(string name, long delay = -1) => Start(this[name], delay);

    public void Start(ScenarioTimer t, long delay = -1)
    {
        t.Running = true;
        t.Paused = false;
        long now = Now(t);
        if (t.At >= 0 && delay < 0) Schedule(t, now);
        else t.Due = t.CycleStart = now + (delay >= 0 ? delay : t.Delay);
        Recalculate();
    }

    /// <summary>The next time a timer with a time of day is due, at or after <paramref name="now"/>.</summary>
    private void Schedule(ScenarioTimer t, long now)
    {
        long day = _s.Clock.DayTicks;
        long start = now - now % day + t.At;
        if (t.Every > 0 && start < now)
        {
            // Inside today's run: the next beat, if there is one before the end.
            long last = t.Until >= 0 ? start + (t.Until - t.At) : (t.Daily ? start + day - 1 : long.MaxValue);
            long next = start + (now - start + t.Every - 1) / t.Every * t.Every;
            if (next <= last)
            {
                t.CycleStart = start;
                t.Due = next;
                return;
            }
        }
        if (start < now) start += day;
        t.Due = t.CycleStart = start;
    }

    public void Stop(string name)
    {
        var t = this[name];
        t.Running = t.Paused = false;
        Recalculate();
    }

    /// <summary>Holds a running timer where it is; <see cref="Resume"/> lets it run on with what was left.</summary>
    public void Pause(string name)
    {
        var t = this[name];
        if (!t.Running || t.Paused) return;
        t.Paused = true;
        t.LeftWhenPaused = Math.Max(0, t.Due - Now(t));
        Recalculate();
    }

    public void Resume(string name)
    {
        var t = this[name];
        if (!t.Running || !t.Paused) return;
        t.Paused = false;
        long due = Now(t) + t.LeftWhenPaused;
        t.CycleStart += due - t.Due;
        t.Due = due;
        Recalculate();
    }

    public bool IsRunning(string name) => Find(name) is { Running: true, Paused: false };

    /// <summary>What is left until a timer fires, in its unit; 0 if it is not running.</summary>
    public long Left(string name)
    {
        if (Find(name) is not { Running: true } t) return 0;
        return t.Paused ? t.LeftWhenPaused : Math.Max(0, t.Due - Now(t));
    }

    /// <summary>As <see cref="Left"/>, in seconds of the timer's own kind of time, rounded up.</summary>
    public long SecondsLeft(string name) => (Left(name) + ScenarioClock.TicksPerSecond - 1) / ScenarioClock.TicksPerSecond;

    internal void Recalculate()
    {
        NextSim = NextClock = long.MaxValue;
        foreach (var t in _timers)
        {
            if (!t.Running || t.Paused) continue;
            if (t.OnClock) NextClock = Math.Min(NextClock, t.Due);
            else NextSim = Math.Min(NextSim, t.Due);
        }
    }

    internal void FireDue()
    {
        if (_s.Clock.Ticks < NextSim && _s.Clock.ClockTicks < NextClock) return;
        // Nobody is told from inside this loop (Fired is raised from the queue), so a timer that is
        // started again by whoever hears of it waits for the next look.
        for (int i = 0; i < _timers.Count; i++)
        {
            var t = _timers[i];
            if (!t.Running || t.Paused) continue;
            long now = Now(t);
            if (now < t.Due) continue;
            t.Fired++;
            Reschedule(t, now);
            _s.Post(new ScenarioEvent(ScenarioEventKind.Timer, t.Name, Value: t.Fired), t);
        }
        Recalculate();
    }

    internal void Tell(ScenarioTimer timer) => Fired?.Invoke(timer);

    /// <summary>Every timer as it was defined: those that start by themselves started at the present time, the others stopped; none has fired.</summary>
    internal void Reset()
    {
        for (int i = _timers.Count - 1; i >= 0; i--)
        {
            if (!_timers[i].FromSave) continue;
            _byName.Remove(_timers[i].Name);
            _timers.RemoveAt(i);
        }
        foreach (var t in _timers)
        {
            t.Running = t.Paused = false;
            t.Fired = t.Due = t.CycleStart = t.LeftWhenPaused = 0;
            if (t.AutoStart) Start(t);
        }
        Skipped = 0;
        Recalculate();
    }

    /// <summary>Sets the next due time of a timer that has just fired, or stops it.</summary>
    private void Reschedule(ScenarioTimer t, long now)
    {
        long day = _s.Clock.DayTicks;
        if (t.Every > 0)
        {
            long next = t.Due + t.Every;
            if (next <= now)
            {
                // A step moved the clock past more than one beat: they are not made up for.
                long missed = (now - next) / t.Every + 1;
                Skipped += missed;
                next += missed * t.Every;
            }
            if (t.Until < 0 || next <= t.CycleStart + (t.Until - t.At))
            {
                t.Due = next;
                return;
            }
            if (!t.Daily)
            {
                t.Running = false;
                return;
            }
            do t.CycleStart += day; while (t.CycleStart <= now);
            t.Due = t.CycleStart;
        }
        else if (t.At >= 0 && t.Daily)
        {
            do t.Due += day; while (t.Due <= now);
            t.CycleStart = t.Due;
        }
        else t.Running = false;
    }

    /// <summary>The calendar was moved forward: clock timers that were passed over go on at their next time, or stop.</summary>
    internal void AfterJump()
    {
        long now = _s.Clock.ClockTicks;
        foreach (var t in _timers)
        {
            if (!t.OnClock || !t.Running || t.Paused || t.Due >= now) continue;
            Skipped++;
            if (t.At >= 0 && (t.Every > 0 || t.Daily))
            {
                // Where a new start would put it; a run that is not daily ends with its day.
                long oldCycle = t.CycleStart;
                Schedule(t, now);
                if (!t.Daily && t.CycleStart != oldCycle) t.Running = false;
            }
            else if (t.Every > 0) t.Due += (now - t.Due + t.Every - 1) / t.Every * t.Every;
            else t.Running = false;
        }
        Recalculate();
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(_timers.Count);
        foreach (var t in _timers)
        {
            w.Write(t.Name);
            w.Write((byte)((t.Running ? 1 : 0) | (t.Paused ? 2 : 0) | (t.OnClock ? 4 : 0) | (t.Daily ? 8 : 0)));
            w.Write(t.Delay); w.Write(t.At); w.Write(t.Every); w.Write(t.Until);
            w.Write(t.Due); w.Write(t.LeftWhenPaused); w.Write(t.Fired); w.Write(t.CycleStart);
        }
        w.Write(Skipped);
    }

    /// <summary>Puts saved timers in place. A saved timer nobody defined is created; a defined one the save lacks is stopped.</summary>
    internal void Restore(List<ScenarioTimer> saved, long skipped, List<string> mismatches)
    {
        // Timers an earlier load brought and nobody defined go with that load.
        for (int i = _timers.Count - 1; i >= 0; i--)
        {
            if (!_timers[i].FromSave) continue;
            _byName.Remove(_timers[i].Name);
            _timers.RemoveAt(i);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var from in saved)
        {
            seen.Add(from.Name);
            if (!_byName.TryGetValue(from.Name, out var t))
            {
                t = new ScenarioTimer(from.Name) { FromSave = true };
                Insert(t);
            }
            t.OnClock = from.OnClock; t.Daily = from.Daily;
            t.Delay = from.Delay; t.At = from.At; t.Every = from.Every; t.Until = from.Until;
            t.Running = from.Running; t.Paused = from.Paused;
            t.Due = from.Due; t.LeftWhenPaused = from.LeftWhenPaused; t.Fired = from.Fired; t.CycleStart = from.CycleStart;
        }
        foreach (var t in _timers)
        {
            if (seen.Contains(t.Name)) continue;
            t.Running = t.Paused = false;
            t.Fired = 0;
            mismatches.Add($"timer '{t.Name}' is not in the save; stopped");
        }
        Skipped = skipped;
        Recalculate();
    }
}
