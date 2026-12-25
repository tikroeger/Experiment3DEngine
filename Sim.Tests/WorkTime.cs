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

    /// <summary>
    /// Runs something that has to come to an end by itself, on a thread of its own, and fails with the message when that thread has
    /// computed for so many seconds and is still at it. So one endless loop does not hang all tests, and a busy computer fails none.
    /// If it only waits, for a lock say, it fails after thirty times as long by the clock.
    /// </summary>
    public static void Limit(double seconds, Action work, Func<string> message)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        Func<double>? worked = null;
        var thread = new Thread(() =>
        {
            Volatile.Write(ref worked, OfThisThread());
            try { work(); }
            catch (Exception e) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
        }) { IsBackground = true };
        var clock = Stopwatch.StartNew();
        thread.Start();
        while (!thread.Join(100))
            if (Volatile.Read(ref worked)?.Invoke() > seconds || clock.Elapsed.TotalSeconds > 30 * seconds)
                Xunit.Assert.Fail(message());
        failure?.Throw();
    }

    /// <summary>Something any thread may ask how long this one has computed; by the clock where the system does not tell.</summary>
    private static Func<double> OfThisThread()
    {
        if (OperatingSystem.IsMacOS())
        {
            uint thread = ThreadSelfMac();
            int size = 10;
            if (ThreadInfoMac(thread, 3, out var i, ref size) == 0)
            {
                double from = Sum(i), last = 0;
                return () =>
                {
                    int count = 10;
                    return ThreadInfoMac(thread, 3, out var now, ref count) == 0 ? last = Sum(now) - from : last; // it has ended meanwhile
                };
            }
        }
        if (OperatingSystem.IsLinux() && ThreadClockLinux(ThreadSelfLinux(), out int clock) == 0 && ClockLinux(clock, out var t) == 0)
        {
            double from = t.Seconds + t.Nanoseconds * 1e-9, last = 0;
            return () => ClockLinux(clock, out var now) == 0 ? last = now.Seconds + now.Nanoseconds * 1e-9 - from : last;
        }
        var watch = Stopwatch.StartNew();
        return () => watch.Elapsed.TotalSeconds;

        static double Sum(in BasicInfo i) => i.UserSeconds + i.SystemSeconds + (i.UserMicroseconds + i.SystemMicroseconds) * 1e-6;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public int UserSeconds, UserMicroseconds, SystemSeconds, SystemMicroseconds;
        public int Usage, Policy, State, Flags, Suspended, Slept;
    }

    [DllImport("libSystem.dylib", EntryPoint = "mach_thread_self")]
    private static extern uint ThreadSelfMac();

    [DllImport("libSystem.dylib", EntryPoint = "thread_info")]
    private static extern int ThreadInfoMac(uint thread, int kind, out BasicInfo info, ref int size);

    [DllImport("libc", EntryPoint = "pthread_self")]
    private static extern nint ThreadSelfLinux();

    [DllImport("libc", EntryPoint = "pthread_getcpuclockid")]
    private static extern int ThreadClockLinux(nint thread, out int clock);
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

    [Xunit.Fact]
    public void WhatNeverEndsFailsAndWhatOnlyWaitsDoesNot()
    {
        bool stop = false, ended = false;
        try
        {
            var error = Xunit.Record.Exception(() => WorkTime.Limit(0.3, () => { while (!Volatile.Read(ref stop)) { } }, () => "it never ends"));
            Xunit.Assert.Contains("it never ends", error!.Message);
        }
        finally { Volatile.Write(ref stop, true); }
        WorkTime.Limit(0.3, () => { Thread.Sleep(1000); ended = true; }, () => "it only waited");
        Xunit.Assert.True(ended);
        Xunit.Assert.Throws<InvalidDataException>(() => WorkTime.Limit(5, () => throw new InvalidDataException(), () => ""));
    }
}
