using System.Globalization;

namespace Sim.Scenarios;

/// <summary>
/// The one scenario time. It has two faces:
///
/// <see cref="Ticks"/> counts simulated time, 60 to the second. In real time it advances
/// by one on every simulation step. In turn-based mode it advances only on steps during
/// which somebody is acting (<see cref="StepInfo.TimeAdvances"/>: the same steps on which
/// snow, water and NPC senses move) and while the world settles between two rounds. It
/// counts <see cref="StepInfo.Elapsed"/> and nothing else, so unless it is paused or moved
/// by <see cref="Advance"/> it equals <see cref="Simulation.Time"/>. Frames that pass while the player thinks add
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
    /// <summary>Where both times stop: far beyond any game, and far enough from overflowing.</summary>
    internal const long Never = 1L << 59;
    /// <summary>The longest delay, repeat or cooldown, in ticks (about 18 000 years).</summary>
    public const long MaxDuration = 1L << 45;
    /// <summary>The longest day, in clock seconds, and the highest day number the calendar can be set to.</summary>
    public const long MaxDaySeconds = 1_000_000_000, MaxDay = 1_000_000;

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

    public long ClockSeconds => ClockTicks / TicksPerSecond;
    /// <summary>Day number, starting at 1.</summary>
    public int Day => (int)Math.Min(int.MaxValue, ClockSeconds / DaySeconds + 1);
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

    internal long DeclaredDaySeconds => _setDaySeconds;
    internal (int Num, int Den) Declared => (_setRateNum, _setRateDen);

    /// <summary>What a new game starts with, noted without touching the clock as it runs (it is a loaded save's).</summary>
    internal void Declare((int Num, int Den)? rate, long? daySeconds, long? day, long? time)
    {
        if (rate is { } r) (_setRateNum, _setRateDen) = (r.Num, r.Den);
        if (daySeconds is { } d) _setDaySeconds = d;
        if (day != null || time != null) StartClockTicks = (((day ?? 1) - 1) * _setDaySeconds + (time ?? 0)) * TicksPerSecond;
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
        if (clockSeconds <= 0 || clockSeconds > MaxDaySeconds) throw new ArgumentOutOfRangeException(nameof(clockSeconds));
        DaySeconds = _setDaySeconds = clockSeconds;
        Recalculate();
        _s.Timers.DayChanged();
    }

    /// <summary>
    /// Sets the calendar when setting a scenario up. Nothing fires and no timer is moved:
    /// call it before starting timers, and use <see cref="JumpTo"/> once the game runs.
    /// </summary>
    public void SetTime(int day, long timeOfDaySeconds)
    {
        if (day < 1 || day > MaxDay || timeOfDaySeconds < 0 || timeOfDaySeconds >= DaySeconds) throw new ArgumentOutOfRangeException(nameof(day));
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
    /// raises the day event once. A time before the present one is refused. What still waited to
    /// be told is told first; if that carries the calendar past the target, the jump does nothing.
    /// </summary>
    public void JumpTo(int day, long timeOfDaySeconds)
    {
        if (day < 1 || day > MaxDay || timeOfDaySeconds < 0 || timeOfDaySeconds >= DaySeconds) throw new ArgumentOutOfRangeException(nameof(day));
        long target = ((day - 1) * DaySeconds + timeOfDaySeconds) * TicksPerSecond;
        if (target < ClockTicks) throw new ArgumentException("The calendar cannot go back");
        // (If a listener throws about what waited since a load, or on the way, the jump is still made.)
        _s.Hold();
        try { JumpNow(target); }
        finally { _s.Release(); }
    }

    private void JumpNow(long target)
    {
        int epoch = _s.Epoch;
        _s.CatchUp();
        // What waited since a load may have loaded another file (the jump belonged to the game before), or moved the calendar on itself.
        if (epoch != _s.Epoch) return;
        // What waited (somebody newly spawned whose rule lets time pass, say) has taken the calendar
        // past the target: it is where the caller wanted it at least, and the jump does nothing.
        if (target < ClockTicks) return;
        // (A jump inside what jumps set off, beyond the limit: no time passes.)
        if (_s.NoTimeLeft(0, target - ClockTicks, _s.JumpIsFree)) return;
        int oldDay = Day;
        bool own = _s.Begin();
        _s.Outside(true);
        try
        {
            ClockTicks = target;
            Frac = 0;
            _s.TimePassed();
            Recalculate();
            _s.Timers.AfterJump();
            if (Day != oldDay) _s.Post(new ScenarioEvent(ScenarioEventKind.Day, "", Value: Day, Old: oldDay));
        }
        finally
        {
            _s.Outside(false);
            _s.End(own);
        }
    }

    /// <summary>Jumps to the next time the clock shows a time of day (tomorrow if it is that time now or later).</summary>
    public void JumpToTime(long timeOfDaySeconds) => JumpTo(TimeOfDay < timeOfDaySeconds ? Day : Day + 1, timeOfDaySeconds);

    /// <summary>
    /// Lets simulated time pass without stepping the simulation (waiting, travelling).
    /// Timers and day changes on the way fire in order, each at its own moment.
    /// </summary>
    public long Advance(long ticks)
    {
        if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
        ticks = Math.Min(ticks, Never);
        long passed = 0;
        // (If a listener throws on the way, the time still passes whole; the exception comes at the end.)
        _s.Hold();
        try
        {
            // Right after a load: first what waited, then time.
            int epoch = _s.Epoch;
            _s.CatchUp();
            // (If what waited loaded another file, the time asked for belonged to the game before.)
            if (epoch == _s.Epoch) passed = PassAll(ticks, epoch);
        }
        finally { _s.Release(); }
        return passed;
    }

    private long PassAll(long ticks, int epoch)
    {
        long asked = ticks;
        bool free = _s.BeginWait();
        while (ticks > 0)
        {
            // (A rule set off by passed time that lets time pass, and so on: when its cause has nothing
            // left, it ends here, between two moments: whatever has fired is also told.)
            if (_s.NoTimeLeft(asked - ticks, asked, free)) return asked - ticks;
            long k = Math.Min(ticks, TicksToNextMoment());
            ticks -= k;
            bool own = _s.Begin();
            // (Also when a rule lets time pass: what comes due is time's doing, not the rule's.)
            _s.Outside(true);
            try
            {
                Pass(k);
                _s.MomentPassed(free, _s.Timers.FireDue());
            }
            finally
            {
                _s.Outside(false);
                _s.End(own);
            }
            // A listener loaded a file: the time left to pass belonged to the game that is gone.
            if (epoch != _s.Epoch) return asked - ticks;
        }
        return asked;
    }

    /// <summary>Moves both times on by so many ticks of simulated time. They stop at <see cref="Never"/>.</summary>
    private void Pass(long k)
    {
        Ticks = Math.Min(Never, Ticks + k);
        if (k > 0) _s.TimePassed();
        if (RateNum == 0 || ClockTicks >= Never) return;
        Int128 parts = Frac + (Int128)k * RateNum;
        Int128 whole = parts / RateDen;
        Frac = (long)(parts % RateDen);
        if (whole == 0) return;
        ClockTicks = whole >= Never - ClockTicks ? Never : ClockTicks + (long)whole;
        if (ClockTicks >= _nextDay) DayRolled();
    }

    internal void TickOnce()
    {
        Pass(1);
        _s.Timers.FireDue();
    }

    internal void Recalculate() => _nextDay = (ClockTicks / DayTicks + 1) * DayTicks;

    private void DayRolled()
    {
        long old = (_nextDay - 1) / DayTicks + 1;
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
            Int128 need = (Int128)(clockTarget - ClockTicks) * RateDen - Frac;
            Int128 steps = need <= 0 ? 1 : (need + RateNum - 1) / RateNum;
            if (steps < k) k = (long)steps;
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
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number) || number > 1e18m) return false;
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
    public bool OnClock
    {
        get => _onClock;
        set
        {
            bool was = _onClock;
            _onClock = value || _at < 0 ? value : throw new ArgumentException("A timer with a time of day runs on the clock", nameof(OnClock));
            if (was != value) Owner?.Moved(this, was);
            Owner?.Recalculate();
        }
    }
    private bool _onClock;
    /// <summary>How long after starting it fires, in its unit. Not used with <see cref="At"/>.</summary>
    public long Delay { get => _delay; set => _delay = Length(value, nameof(Delay)); }
    private long _delay, _every, _at = -1, _until = -1;
    private static long Length(long ticks, string what) =>
        ticks >= 0 && ticks <= ScenarioClock.MaxDuration ? ticks : throw new ArgumentOutOfRangeException(what, ticks, "A length of time is between 0 and ScenarioClock.MaxDuration ticks");
    private static long TimeOfDay(long ticks, string what) =>
        ticks >= -1 && ticks < ScenarioClock.Never ? ticks : throw new ArgumentOutOfRangeException(what, ticks, "A time of day is -1 for none, or 0 and more");
    /// <summary>The time of day it fires at, in 1/60 clock seconds since midnight; -1 for none.</summary>
    public long At
    {
        get => _at;
        set
        {
            _at = TimeOfDay(value, nameof(At));
            if (value >= 0) _onClock = true;
            Owner?.Replaced(this);
            Owner?.Recalculate();
        }
    }
    /// <summary>After firing, fire again this much later; 0 for once only.</summary>
    public long Every { get => _every; set => _every = Length(value, nameof(Every)); }
    /// <summary>With <see cref="At"/> and <see cref="Every"/>: the last time of day it may fire at; -1 for no end.</summary>
    public long Until { get => _until; set => _until = TimeOfDay(value, nameof(Until)); }
    /// <summary>With <see cref="At"/>: start over at that time every day.</summary>
    public bool Daily { get => _daily; set { _daily = value; Owner?.Recalculate(); } }
    private bool _daily;
    // The set it was added to: what is due next is worked out again when its definition is changed in code.
    internal TimerSet? Owner;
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

    /// <summary>What is wrong with the timer as such, or null.</summary>
    internal string? Problem()
    {
        if (Scenario.NameProblem(Name, "timer") is { } name) return name;
        if (Delay < 0 || Every < 0) return "times cannot be negative";
        if (Delay > ScenarioClock.MaxDuration || Every > ScenarioClock.MaxDuration) return "a delay or repeat is longer than any game";
        if (At >= 0 && !OnClock) return "a timer with a time of day runs on the clock";
        if (Until >= 0 && (At < 0 || Every <= 0)) return "'until' needs both a time of day and a repeat";
        if (Until >= 0 && Until < At) return "'until' must be a time of day at or after the start";
        if (Daily && At < 0) return "'daily' needs a time of day";
        return null;
    }

    /// <summary>As <see cref="Problem()"/>, and its times of day must lie within a day of that length.</summary>
    internal string? Problem(long dayTicks)
    {
        if (Problem() is { } problem) return problem;
        if (At >= dayTicks) return "its time of day is beyond the length of a day";
        if (Until >= dayTicks) return "'until' must be a time of day at or after the start";
        return null;
    }

    internal bool SameDefinition(ScenarioTimer other) =>
        OnClock == other.OnClock && Delay == other.Delay && At == other.At && Every == other.Every && Until == other.Until && Daily == other.Daily;

    internal void TakeDefinition(ScenarioTimer from)
    {
        _at = from._at; _onClock = from._onClock || _at >= 0;
        Delay = from.Delay; Every = from.Every; Until = from.Until; Daily = from.Daily;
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
    /// not replaced: the saved one is returned and runs on as it was, with the definition
    /// given here. A time of day beyond the length of the day is allowed (the day may be
    /// shorter in a save than where the rules were written): such a timer does not come due.
    /// </summary>
    public ScenarioTimer Add(ScenarioTimer timer)
    {
        if (timer.At >= 0) timer.OnClock = true;
        if (timer.Problem() is { } problem) throw new ArgumentException($"Timer '{timer.Name}': {problem}");
        if (_byName.TryGetValue(timer.Name, out var known))
        {
            if (!known.FromSave) throw new ArgumentException($"There is already a timer '{timer.Name}'");
            // A loaded save brought this timer whole: it runs on as saved and is now defined.
            known.FromSave = false;
            known.AutoStart = timer.AutoStart;
            if (!known.SameDefinition(timer)) _s.NoteMismatch($"timer '{timer.Name}' is defined differently here than in the save; it runs on by the definition here");
            known.TakeDefinition(timer);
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
        timer.Owner = this;
    }

    private long Now(ScenarioTimer t) => t.OnClock ? _s.Clock.ClockTicks : _s.Clock.Ticks;

    internal bool Heard => Fired != null;

    /// <summary>A running timer was given another time of day in code: it is due at that time, not at the old one.</summary>
    internal void Replaced(ScenarioTimer t)
    {
        if (t.At >= 0 && t.Running && !t.Paused) Schedule(t, Now(t));
    }

    /// <summary>A running timer was moved between simulated time and the clock in code: what it had left, it still has.</summary>
    internal void Moved(ScenarioTimer t, bool wasOnClock)
    {
        if (!t.Running || t.Paused || t.Due >= ScenarioClock.Never) return;
        long shift = Now(t) - (wasOnClock ? _s.Clock.ClockTicks : _s.Clock.Ticks);
        t.Due = Math.Clamp(t.Due + shift, 0, ScenarioClock.Never);
        // (Where its beats are counted from moves with it; if that would lie before all time, a whole number of beats later.)
        long start = t.CycleStart + shift;
        if (start < 0) start = t.Every > 0 ? start + (-start + t.Every - 1) / t.Every * t.Every : 0;
        t.CycleStart = Math.Min(start, ScenarioClock.Never);
    }

    /// <summary>Starts a timer, or starts it over. <paramref name="delay"/> (in its unit) replaces what it was defined with for this run.</summary>
    public void Start(string name, long delay = -1) => Start(this[name], delay);

    public void Start(ScenarioTimer t, long delay = -1)
    {
        if (delay > ScenarioClock.MaxDuration) throw new ArgumentOutOfRangeException(nameof(delay));
        t.Running = true;
        t.Paused = false;
        long now = Now(t);
        if (t.At >= 0 && delay < 0) Schedule(t, now);
        else t.Due = t.CycleStart = now + (delay >= 0 ? delay : t.Delay);
        Recalculate();
    }

    /// <summary>Puts a timer with a time of day on its next time, at or after <paramref name="now"/>.</summary>
    private void Schedule(ScenarioTimer t, long now)
    {
        long day = _s.Clock.DayTicks;
        if (t.At >= day)
        {
            t.Due = t.CycleStart = ScenarioClock.Never; // a time this day does not have
            return;
        }
        if (!t.Daily && t.Every > 0)
        {
            // A run that is not daily counts its beats from where it began: today's time if that
            // run is still going, otherwise the next time the clock shows it.
            long today = now - now % day + t.At;
            bool going = today <= now && (t.Until < 0 || today + (now - today + t.Every - 1) / t.Every * t.Every <= today + (t.Until - t.At));
            t.CycleStart = going || today >= now ? today : today + day;
        }
        t.Due = NextAt(t, now - 1);
        if (t.Daily || t.Every == 0) t.CycleStart = t.Due;
    }

    /// <summary>
    /// The first time after <paramref name="after"/> that a timer with a time of day is due, or
    /// <see cref="ScenarioClock.Never"/>. Always from the calendar and the definition, so that a
    /// timer that was paused or started by hand for once is back on its times afterwards.
    /// </summary>
    private long NextAt(ScenarioTimer t, long after)
    {
        long day = _s.Clock.DayTicks;
        if (t.At >= day) return ScenarioClock.Never;
        if (t.Daily || t.Every == 0)
        {
            // Day by day: at its time, and with a repeat on until the end time or the end of the day.
            long dayStart = after < 0 ? 0 : after - after % day;
            long first = dayStart + t.At;
            if (after < first) return first;
            if (t.Every > 0)
            {
                long end = dayStart + (t.Until >= 0 ? Math.Min(t.Until, day - 1) : day - 1);
                long beat = first + ((after - first) / t.Every + 1) * t.Every;
                if (beat <= end) return beat;
            }
            return first + day;
        }
        long anchor = t.CycleStart;
        if (after < anchor) return anchor;
        long next = anchor + ((after - anchor) / t.Every + 1) * t.Every;
        return t.Until >= 0 && next > anchor + (t.Until - t.At) ? ScenarioClock.Never : next;
    }

    /// <summary>The length of the day changed: timers with a time of day go to where that time is now.</summary>
    internal void DayChanged()
    {
        long now = _s.Clock.ClockTicks;
        foreach (var t in _timers)
            if (t.At >= 0 && t.Running && !t.Paused) Schedule(t, now);
        Recalculate();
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
        // (One with a time of day fires late this once and is back on the calendar afterwards.)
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

    /// <summary>Fires what is due; returns how many timers that were.</summary>
    internal int FireDue()
    {
        if (_s.Clock.Ticks < NextSim && _s.Clock.ClockTicks < NextClock) return 0;
        int fired = 0;
        // Nobody is told from inside this loop (Fired is raised from the queue), so a timer that is
        // started again by whoever hears of it waits for the next look.
        for (int i = 0; i < _timers.Count; i++)
        {
            var t = _timers[i];
            if (!t.Running || t.Paused) continue;
            long now = Now(t);
            if (now < t.Due) continue;
            t.Fired++;
            fired++;
            Reschedule(t, now);
            _s.Post(new ScenarioEvent(ScenarioEventKind.Timer, t.Name, Value: t.Fired), t);
        }
        Recalculate();
        return fired;
    }

    internal void Tell(ScenarioTimer timer)
    {
        int epoch = _s.Epoch;
        foreach (var hear in Delegate.EnumerateInvocationList(Fired))
        {
            try { hear(timer); }
            catch (Exception x) { _s.Caught(x); }
            if (epoch != _s.Epoch) return;
        }
    }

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
        if (t.At >= 0)
        {
            if (!t.Daily && t.Every == 0)
            {
                t.Running = false;
                return;
            }
            // Beats a long step went past are not made up for.
            long span = t.Every > 0 ? t.Every : _s.Clock.DayTicks;
            Skipped += (now - t.Due) / span;
            long next = NextAt(t, now);
            if (next >= ScenarioClock.Never) t.Running = false;
            else
            {
                t.Due = next;
                if (t.Daily) t.CycleStart = next;
            }
        }
        else if (t.Every > 0)
        {
            long next = t.Due + t.Every;
            if (next <= now)
            {
                long missed = (now - next) / t.Every + 1;
                Skipped += missed;
                next += missed * t.Every;
            }
            t.Due = next;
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
                // Its next time on the calendar; a run with an end that is not daily is over.
                long next = NextAt(t, now - 1);
                if (next >= ScenarioClock.Never) t.Running = false;
                else
                {
                    t.Due = next;
                    if (t.Daily) t.CycleStart = next;
                }
            }
            else if (t.At < 0 && t.Every > 0) t.Due += (now - t.Due + t.Every - 1) / t.Every * t.Every;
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
                // Nobody has defined it (yet): it is as the save describes it.
                t = new ScenarioTimer(from.Name) { FromSave = true };
                t.TakeDefinition(from);
                Insert(t);
            }
            else if (!t.SameDefinition(from))
                mismatches.Add($"timer '{t.Name}' is defined differently here than in the save; it runs on by the definition here");
            // What a timer is stays as the game defined it; the save says how far it has run.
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
