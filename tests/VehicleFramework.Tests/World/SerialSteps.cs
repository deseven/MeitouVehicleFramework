using Meitou.Simulation;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Runs a test's calls inside the next tick's serial inputs phase, where the game makes them: between ticks a character's state written
/// is overwritten by the tick's start.
/// </summary>
sealed class SerialSteps : ITickSystem
{
    readonly Queue<Action<World>> _queued = [];

    public void Enqueue(Action<World> step) => _queued.Enqueue(step);

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        while (_queued.TryDequeue(out var step)) step(world);
    }
}
