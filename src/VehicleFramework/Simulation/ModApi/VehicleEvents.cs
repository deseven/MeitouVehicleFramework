using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Damage a vehicle is about to take (<see cref="IVehicleListener.Damaging"/>).
/// </summary>
public struct PendingDamage
{
    public DamageCause Cause { get; init; }
    /// <summary>
    /// Who does it: a besieger, one whose bolt or blow went through a rider, a shell's shooter (<see cref="CharacterId.None"/>: nobody).
    /// </summary>
    public CharacterId By { get; init; }
    /// <summary>
    /// The other vehicle in it: the one it crashed with, that blew up near it or whose foot stands on it (<see cref="VehicleId.None"/>: none).
    /// </summary>
    public VehicleId Other { get; init; }
    /// <summary>
    /// Where it is struck, in the vehicle's own space as its definition's points are (null: nowhere in particular, as by fire, water or a
    /// command). A crash's is where the body met what it hit fastest.
    /// </summary>
    public Vector3? At { get; init; }
    /// <summary>
    /// The health points it takes: finite and not negative.
    /// </summary>
    public float Amount { get; set; }
}

/// <summary>
/// What a mod is told about the vehicles (<see cref="VehicleFrameworkMod.AddListener"/>): every method is called inside the simulation's
/// tick, on its serial phase, right after the thing happened. A listener is part of the simulation: it must be deterministic (no wall
/// clock, no unseeded randomness, nothing from the display) and whatever it keeps must be saved and hashed by its mod. It may read the
/// world and the vehicles (<see cref="VehicleSystem.View"/>) and give orders through the system it is handed. A vehicle it spawns or
/// removes comes or goes once the vehicles' step or commands under way are done, in the same tick (<see cref="VehicleSystem.Spawn"/>,
/// <see cref="VehicleSystem.Remove"/>): until then the one is not found by its id and the other is still there.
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
    /// A vehicle is about to lose health: the listener may set <see cref="PendingDamage.Amount"/>, to less (armour) or more; at 0 nothing happens.
    /// Each sees what those before it left; what one that throws or leaves a bad amount did is undone. A fire, water and a foot on the vehicle ask
    /// every tick, for a little each time.
    /// </summary>
    void Damaging(World world, VehicleSystem vehicles, VehicleId vehicle, ref PendingDamage damage) { }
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
    /// <summary>
    /// Vehicle <paramref name="towed"/> was attached to the hitch of <paramref name="towing"/> (<see cref="CoupleVehicle"/>; not as a save is read). It is
    /// on its way over there, which takes it a second or so.
    /// </summary>
    void Coupled(World world, VehicleSystem vehicles, VehicleId towing, VehicleId towed) { }
    /// <summary>
    /// Vehicle <paramref name="towed"/> came off the hitch of <paramref name="towing"/>: it was detached, one of the two is being destroyed or removed, or they
    /// don't fit each other any more.
    /// </summary>
    void Uncoupled(World world, VehicleSystem vehicles, VehicleId towing, VehicleId towed) { }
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

    /// <summary>
    /// What the listeners leave of <paramref name="damage"/>.
    /// </summary>
    public float Damaging(World world, VehicleId vehicle, PendingDamage damage)
    {
        for (int i = 0; i < listeners.Count; i++)
        {
            var asked = damage;
            _telling++;
            try
            {
                listeners[i].Damaging(world, system, vehicle, ref asked);
                if (!(asked.Amount >= 0 && float.IsFinite(asked.Amount))) throw new InvalidOperationException($"a damage of {asked.Amount}");

                damage.Amount = asked.Amount;
            }
            catch (Exception e)
            {
                Failed(listeners[i], e);
            }
            finally
            {
                _telling--;
            }
        }

        return damage.Amount;
    }

    public void Damaged(World world, VehicleId vehicle, float damage) =>
        Tell(world, (vehicle, damage), static (l, w, s, a) => l.Damaged(w, s, a.vehicle, a.damage));

    public void Broke(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Broke(w, s, v));

    public void Repaired(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Repaired(w, s, v));

    public void Destroyed(World world, VehicleId vehicle) => Tell(world, vehicle, static (l, w, s, v) => l.Destroyed(w, s, v));

    public void Coupled(World world, VehicleId towing, VehicleId towed) => Tell(world, (towing, towed), static (l, w, s, a) => l.Coupled(w, s, a.towing, a.towed));

    public void Uncoupled(World world, VehicleId towing, VehicleId towed) => Tell(world, (towing, towed), static (l, w, s, a) => l.Uncoupled(w, s, a.towing, a.towed));

    /// <summary>
    /// Whether a listener is being told something now.
    /// </summary>
    public bool Telling => _telling > 0;
    int _telling;

    void Tell<T>(World world, T args, Action<IVehicleListener, World, VehicleSystem, T> call)
    {
        // By index: a listener may add another (the list is the mod's own).
        for (int i = 0; i < listeners.Count; i++)
        {
            var listener = listeners[i];
            _telling++;
            try
            {
                call(listener, world, system, args);
            }
            catch (Exception e)
            {
                Failed(listener, e);
            }
            finally
            {
                _telling--;
            }
        }
    }

    void Failed(IVehicleListener listener, Exception e)
    {
        if (_failed.Add(listener)) Console.Error.WriteLine($"vehicles  listener {listener.GetType().FullName} failed (logged once): {e}");
    }
}
