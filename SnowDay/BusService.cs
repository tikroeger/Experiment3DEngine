namespace SnowDay;

/// <summary>
/// The timetable: a bus at eight and then one every twenty minutes. All times are
/// minutes since midnight.
/// </summary>
public static class BusService
{
    public const int First = 8 * 60, Interval = 20;
    /// <summary>How long a bus can be seen coming, stands at the stop, and takes to drive off.</summary>
    public const double Approach = 2.5, Dwell = 1, Leave = 2;

    /// <summary>The next bus that can still be caught; one standing at the stop counts.</summary>
    public static int Next(double clock) =>
        clock <= First + Dwell ? First : First + (int)Math.Ceiling((clock - Dwell - First) / Interval) * Interval;

    /// <summary>
    /// Where along the road a bus is: -1 when it comes into view, 0 at the stop, 1 when it
    /// is gone. Null while there is no bus around.
    /// </summary>
    public static double? Position(double clock)
    {
        double sinceLast = (clock - First) % Interval;
        if (clock >= First && sinceLast <= Dwell) return 0;
        if (clock >= First && sinceLast < Dwell + Leave)
        {
            double t = (sinceLast - Dwell) / Leave;
            return t * t; // pulls away gently
        }
        double until = Next(clock) - clock;
        if (until > Approach) return null;
        double left = until / Approach;
        return -left * left; // slows down towards the stop
    }
}
