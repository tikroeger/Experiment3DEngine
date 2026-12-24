namespace SnowDay;

public enum Weather
{
    Calm,
    /// <summary>It keeps snowing all morning, so a cleared path fills up again.</summary>
    Blizzard,
    /// <summary>Above freezing: the snow slowly sinks by itself, but it is wet and heavy to shovel.</summary>
    Thaw,
}

/// <summary>Weekdays and the scripted weather. Day 1 is a Monday; the weather repeats every two weeks.</summary>
public static class Calendar
{
    private const int Cycle = 14;

    public static DayOfWeek Weekday(int day) => (DayOfWeek)(day % 7);
    public static bool IsWeekend(int day) => Weekday(day) is DayOfWeek.Saturday or DayOfWeek.Sunday;

    public static Weather WeatherOn(int day) => ((day - 1) % Cycle + 1) switch
    {
        4 or 12 => Weather.Blizzard,
        9 => Weather.Thaw,
        _ => Weather.Calm,
    };
}
