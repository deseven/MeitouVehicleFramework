namespace VehicleFramework.Vehicles;

/// <summary>
/// The deck buildings of a save's vehicles that were dropped (<see cref="VehicleSystem.Restore"/>), cleared soon after the world is ready. Not at once: the game
/// has put the save's buildings into the navmesh before the first tick, and takes one out only when a snapshot had it. Saved while they wait.
/// </summary>
internal sealed class StrayCargo
{
    readonly List<string> _ids = [];
    long _due;
    const int WaitTicks = 30;

    internal IReadOnlyCollection<string> Ids => _ids;

    internal void Add(IEnumerable<string> ids) => _ids.AddRange(ids);

    /// <summary>
    /// The world's first tick is the next one: they are cleared <see cref="WaitTicks"/> later.
    /// </summary>
    internal void Ready(World world) => _due = world.Tick + WaitTicks;

    internal void Step(World world)
    {
        if (_ids.Count == 0 || world.Tick < _due) return;

        // One another vehicle's deck has taken meanwhile stays that one's.
        int cleared = VehicleCargo.Clear(world, [.. _ids.Where(id => world.Buildings.Find(id) is { Carried: null })]).Count;
        _ids.Clear();
        if (cleared > 0) Console.WriteLine($"vehicles  {cleared} buildings cleared that stood on the decks of vehicles no mod has any more");
    }

    internal void Hash(ref StateHasher hasher)
    {
        foreach (string id in _ids) hasher.Add(Rng.StableHash(id));
    }
}
