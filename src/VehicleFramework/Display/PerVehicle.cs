namespace VehicleFramework.Display;

/// <summary>
/// What the display keeps of each vehicle from frame to frame, let go of once the vehicle is gone or another world is shown: a type that keeps something by
/// vehicle has a <c>Forget</c> that hands all of it here, and whoever owns the type calls it every frame.
/// </summary>
static class PerVehicle
{
    /// <summary>
    /// Drops from <paramref name="kept"/> what belongs to a vehicle not among those <paramref name="present"/> (<see cref="Vehicles.VehicleId.Value"/>);
    /// <paramref name="vehicle"/> is the one a key is of.
    /// </summary>
    internal static void KeepOnly<TKey, TValue>(this Dictionary<TKey, TValue> kept, IReadOnlySet<int> present, Func<TKey, int> vehicle) where TKey : notnull
    {
        // Removing an entry doesn't end an enumeration.
        foreach (var key in kept.Keys)
            if (!present.Contains(vehicle(key))) kept.Remove(key);
    }
}
