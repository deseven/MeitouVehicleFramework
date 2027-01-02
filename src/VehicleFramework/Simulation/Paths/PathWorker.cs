using System.Collections.Concurrent;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Searches of one kind off the tick: each runs on a worker, at once where the searches are <paramref name="synchronous"/>, and its answer
/// waits for the tick to take it in by its request id. A search sees only what it was handed: copies, and the maps, which are made for
/// several threads; of the vehicles nothing but whether its request still stands. One that fails answers what it was given for that, so
/// whoever asked doesn't wait for good; it is reported, unless the world is <see cref="Gone"/>, its heightmap closed under the search.
/// </summary>
internal sealed class PathWorker<T>(string what, bool synchronous)
{
    readonly ConcurrentQueue<(long Id, T Answer)> _answers = new();

    public volatile bool Gone;

    public void Run(long id, T failed, Func<T> search)
    {
        void Search()
        {
            var answer = failed;
            try
            {
                answer = search();
            }
            catch (Exception e)
            {
                if (!Gone) Console.Error.WriteLine($"vehicles  {what} failed: {e}");
            }

            _answers.Enqueue((id, answer));
        }

        if (synchronous) Search();
        else Task.Run(Search);
    }

    public bool TryTake(out (long Id, T Answer) answer) => _answers.TryDequeue(out answer);
}
