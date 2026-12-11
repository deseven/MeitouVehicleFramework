using Meitou.Data.World;
using Meitou.Simulation.Bodies;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A sheltered seat keeps the weather off its rider (<see cref="SeatDefinition.Sheltered"/>): while it sits there it has the engine's immunity
/// to every kind of weather and local effect (dust, acid, fire, gas, rain) as a character modifier of the framework's own key, taken away
/// when it leaves the seat. The engine does not save modifiers: they are given again on the first tick after a load. Serial phases.
/// </summary>
internal static class VehicleShelter
{
    const string Key = VehicleFrameworkMod.Id + ".shelter";
    /// <summary>
    /// Over a race's own answer and other mods' ordinary modifiers.
    /// </summary>
    const int Priority = 1000;

    static readonly WeatherAffecting[] Kinds =
        [WeatherAffecting.DustStorm, WeatherAffecting.Acid, WeatherAffecting.Burning, WeatherAffecting.Gas, WeatherAffecting.Rain];

    /// <summary>
    /// Gives the rider of <paramref name="seat"/> the shelter or takes it away, when that changes (nothing to change for a <paramref name="rider"/> that is gone:
    /// its modifiers went with it).
    /// </summary>
    public static void Set(World world, Vehicle v, int seat, CharacterId rider, bool on)
    {
        if (v.Sheltering[seat] == on) return;

        v.Sheltering[seat] = on;
        // Only a character with a body has modifiers.
        if (!world.Characters.TryResolveNext(rider, out int slot) || world.Characters.Cold(slot)?.Stats is null) return;

        var set = world.Modifiers.ForCharacter(rider);
        if (!on) set.RemoveAll(Key);
        else
            foreach (var kind in Kinds) set.SetTrait(Key, ModifierTarget.ImmuneTo(kind), true, Priority);
    }
}
