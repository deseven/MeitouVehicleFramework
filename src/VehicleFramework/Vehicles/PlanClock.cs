using System.Diagnostics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a plan's worker spends its time (README.md "Planning"; the trace's candidate lines): seconds by kind of work on this thread
/// since <see cref="Reset"/>. A candidate is one thread, so its clock is its own.
/// </summary>
internal static class PlanClock
{
    /// <summary>
    /// The kinds of work: the search across the world, a far search (its own search and check against the fine map), driving ahead,
    /// working out fine map blocks (within the last two), of that asking the host for collision, and waiting for ground to be read.
    /// </summary>
    public enum Work { World, Far, Drive, Blocks, Collision, Waiting }

    [ThreadStatic] static long[]? s_ticks;
    [ThreadStatic] static int[]? s_counts;

    /// <summary>
    /// Blocks worked out, of them not kept (their collision was not read yet), on this thread.
    /// </summary>
    public const int Built = 0, NotKept = 1, Waits = 2;

    public static void Reset() => (s_ticks, s_counts) = (new long[6], new int[3]);

    public static long Start() => Stopwatch.GetTimestamp();

    public static void Stop(Work work, long started)
    {
        if (s_ticks is { } ticks) ticks[(int)work] += Stopwatch.GetTimestamp() - started;
    }

    public static void Count(int what)
    {
        if (s_counts is { } counts) counts[what]++;
    }

    /// <summary>
    /// This thread's clock as text.
    /// </summary>
    public static string Report()
    {
        if (s_ticks is not { } t || s_counts is not { } c) return "";

        static double S(long ticks) => ticks / (double)Stopwatch.Frequency;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"time: world={S(t[0]):0.0}s far={S(t[1]):0.0}s drive={S(t[2]):0.0}s waiting={S(t[5]):0.0}s (waits={c[Waits]}); within far and drive: blocks={S(t[3]):0.0}s of it collision={S(t[4]):0.0}s; blocks built={c[Built]} not kept={c[NotKept]}");
    }
}
