using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace Simulacity.Tests;

/// <summary>
/// Runs a fuzz test's seeds at once, on all the cores. Each seed builds its own world, so they share nothing but
/// what the test adds up, which it must do under a lock.
/// </summary>
internal static class Seeds
{
    /// <summary>Runs every seed, and rethrows the failure of the lowest one that failed, so a failure reads the same each run.</summary>
    public static void Run(IEnumerable<int> seeds, Action<int> run)
    {
        var failures = new ConcurrentDictionary<int, ExceptionDispatchInfo>();
        Parallel.ForEach(seeds, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, seed =>
        {
            try
            {
                run(seed);
            }
            catch (Exception exception)
            {
                failures[seed] = ExceptionDispatchInfo.Capture(exception);
            }
        });

        if (!failures.IsEmpty)
        {
            failures[failures.Keys.Min()].Throw();
        }
    }
}
