namespace VehicleFramework.Vehicles;

/// <summary>
/// What a mod is told about the vehicles (<see cref="VehicleFrameworkMod.AddListener"/>): every method is called inside the simulation's
/// tick, on its serial phase, right after the thing happened. A listener is part of the simulation: it must be deterministic (no wall
/// clock, no unseeded randomness, nothing from the display) and whatever it keeps must be saved and hashed by its mod. It may read the
/// world and the vehicles (<see cref="VehicleSystem.View"/>) and give orders through the system it is handed; it must not remove the
/// vehicle it is told about from inside the call.
/// </summary>
public interface IVehicleListener
{
    /// <summary>
    /// A vehicle was put in the world (not one read from a save).
    /// </summary>
    void Spawned(World world, VehicleSystem vehicles, VehicleId vehicle) { }
    /// <summary>
    /// A vehicle is about to be taken out of the world.
    /// </summary>
    void Removed(World world, VehicleSystem vehicles, VehicleId vehicle) { }
    /// <summary>
    /// A character took a seat.
    /// </summary>
    void Boarded(World world, VehicleSystem vehicles, VehicleId vehicle, CharacterId character, int seat) { }
    /// <summary>
    /// A character left its seat: it got out, was thrown out or was taken out.
    /// </summary>
    void Left(World world, VehicleSystem vehicles, VehicleId vehicle, CharacterId character, int seat) { }
    /// <summary>
    /// A vehicle lost health: <paramref name="damage"/> of its definition's health points, whatever the cause (a crash, a blow, its own
    /// breakdown).
    /// </summary>
    void Damaged(World world, VehicleSystem vehicles, VehicleId vehicle, float damage) { }
    /// <summary>
    /// A vehicle broke down (its health fell under what it works with).
    /// </summary>
    void Broke(World world, VehicleSystem vehicles, VehicleId vehicle) { }
    /// <summary>
    /// A broken vehicle works again.
    /// </summary>
    void Repaired(World world, VehicleSystem vehicles, VehicleId vehicle) { }
    /// <summary>
    /// A vehicle was destroyed: a wreck from now on.
    /// </summary>
    void Destroyed(World world, VehicleSystem vehicles, VehicleId vehicle) { }
}

/// <summary>
/// A world's listeners (<see cref="IVehicleListener"/>), told in the order they were added. One that throws is logged once and told on: the
/// others and the tick go on.
/// </summary>
internal sealed class VehicleListeners(VehicleSystem system, IReadOnlyList<IVehicleListener> listeners)
{
    readonly HashSet<IVehicleListener> _failed = new(ReferenceEqualityComparer.Instance);

    public void Spawned(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Spawned(w, s, v));

    public void Removed(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Removed(w, s, v));

    public void Boarded(World world, VehicleId vehicle, CharacterId character, int seat) =>
        Tell(world, (vehicle, character, seat), static (l, w, s, a) => l.Boarded(w, s, a.vehicle, a.character, a.seat));

    public void Left(World world, VehicleId vehicle, CharacterId character, int seat) =>
        Tell(world, (vehicle, character, seat), static (l, w, s, a) => l.Left(w, s, a.vehicle, a.character, a.seat));

    public void Damaged(World world, VehicleId vehicle, float damage) =>
        Tell(world, (vehicle, damage), static (l, w, s, a) => l.Damaged(w, s, a.vehicle, a.damage));

    public void Broke(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Broke(w, s, v));

    public void Repaired(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Repaired(w, s, v));

    public void Destroyed(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Destroyed(w, s, v));

    void Tell<T>(World world, T args, Action<IVehicleListener, World, VehicleSystem, T> call)
    {
        // By index: a listener may add another (the list is the mod's own).
        for (int i = 0; i < listeners.Count; i++)
        {
            var listener = listeners[i];
            try
            {
                call(listener, world, system, args);
            }
            catch (Exception e)
            {
                if (_failed.Add(listener)) Console.Error.WriteLine($"vehicles  listener {listener.GetType().FullName} failed (logged once): {e}");
            }
        }
    }
}
