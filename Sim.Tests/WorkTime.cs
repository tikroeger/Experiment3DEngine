using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Sim.Tests;

/// <summary>
/// A stopwatch for how long this thread itself has computed. For tests that something ends within a bound: other
/// programs that keep the computer busy make them wait, but do not count. Where the system does not
/// tell (Windows), it is an ordinary stopwatch. Started, read and stopped on one thread.
/// </summary>
internal sealed class WorkTime
{
    private double _from, _done;
    private bool _running;

    public static WorkTime StartNew()
    {
        var t = new WorkTime();
        t.Start();
        return t;
    }

    public void Start()
    {
        if (_running) return;
        _from = Now();
        _running = true;
    }

    public void Stop()
    {
        _done = Seconds;
        _running = false;
    }

    public double Seconds => _done + (_running ? Now() - _from : 0);
    public long Milliseconds => (long)(Seconds * 1000);

    private static double Now()
    {
        if (OperatingSystem.IsMacOS() && ClockMac(16, out var t) == 0 || OperatingSystem.IsLinux() && ClockLinux(3, out t) == 0)
            return t.Seconds + t.Nanoseconds * 1e-9;
        return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public nint Seconds, Nanoseconds;
    }

    // The number of the thread's own clock differs between the systems.
    [DllImport("libSystem.dylib", EntryPoint = "clock_gettime")]
    private static extern int ClockMac(int clock, out TimeSpec time);

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int ClockLinux(int clock, out TimeSpec time);
}

public class WorkTimeTests
{
    [Xunit.Fact]
    public void WaitingDoesNotCountButWorkDoes()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) return;
        var time = WorkTime.StartNew();
        Thread.Sleep(300);
        Xunit.Assert.True(time.Seconds < 0.1, $"{time.Seconds} s");
        var wall = Stopwatch.StartNew();
        while (time.Seconds < 0.2 && wall.Elapsed.TotalSeconds < 60) { }
        Xunit.Assert.True(time.Seconds >= 0.2);
        time.Stop();
        double stopped = time.Seconds;
        for (int i = 0; i < 1000; i++) _ = Math.Sqrt(i);
        Xunit.Assert.Equal(stopped, time.Seconds);
    }
}
