using System.Diagnostics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// Searches off the tick (<see cref="PathWorker{T}"/>).
/// </summary>
public class PathWorkerTests
{
    /// <summary>
    /// A request without an answer would leave its vehicle waiting for good.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EverySearchAnswersAlsoOneThatFails(bool synchronous)
    {
        var worker = new PathWorker<string>("test search", synchronous) { Gone = true };
        worker.Run(-1, "failed", () => "found");
        worker.Run(-2, "failed", () => throw new InvalidOperationException());

        var answers = new Dictionary<long, string>();
        long began = Stopwatch.GetTimestamp();
        while (answers.Count < 2 && Stopwatch.GetElapsedTime(began).TotalSeconds < 60)
        {
            // Waited for off the pool's thread: the other tests may have all of them, and the search needs one.
            if (worker.TryTake(out var answer)) answers.Add(answer.Id, answer.Answer);
            else await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        Assert.Equal("found", answers[-1]);
        Assert.Equal("failed", answers[-2]);
    }
}
