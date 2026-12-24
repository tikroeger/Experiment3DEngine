namespace Sim.Tests;

/// <summary>
/// For tests that something allocates nothing. The runtime's counter is now and then a few
/// kilobytes too high when garbage is collected while other tests allocate, also for code
/// that allocates nothing. What really allocates does so every time, so the least of
/// several measurements tells.
/// </summary>
internal static class Allocations
{
    /// <summary>The bytes this thread allocates in <paramref name="work"/>, which is run up to five times, until it is nothing.</summary>
    public static long Of(Action work)
    {
        long least = long.MaxValue;
        for (int i = 0; i < 5 && least > 0; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            work();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }
}
