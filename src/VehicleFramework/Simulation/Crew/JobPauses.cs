namespace VehicleFramework.Vehicles;

/// <summary>
/// The characters a job of the framework's is not taken up for a while: their walk to it failed, or they have just left what it would take them
/// back to. Not saved or hashed.
/// </summary>
internal sealed class JobPauses
{
    /// <summary>
    /// Every this many ticks those that are over are dropped (<see cref="Purge"/>).
    /// </summary>
    const int PurgeTicks = 600;

    /// <summary>
    /// The tick before which a character doesn't take the job up.
    /// </summary>
    readonly Dictionary<CharacterId, long> _until = [];

    public void Begin(World world, CharacterId character, float seconds) => _until[character] = world.Tick + (long)(seconds / world.TickSeconds);

    public bool Holds(World world, CharacterId character) => _until.TryGetValue(character, out long until) && world.Tick < until;

    public void End(CharacterId character) => _until.Remove(character);

    /// <summary>
    /// Each tick of the job: now and then drops those that are over, whoever they were of (the dead and gone too).
    /// </summary>
    public void Purge(World world)
    {
        if (world.Tick % PurgeTicks != 0) return;

        foreach (var id in _until.Where(p => p.Value <= world.Tick).Select(p => p.Key).ToArray()) _until.Remove(id);
    }
}
