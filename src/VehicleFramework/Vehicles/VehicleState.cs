namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles in the engine's terms (docs/modding.md "Carriers"): a vehicle's carrier id, and the framework's own state of a character read
/// off it (its seat and its siege in the character's mod state, its deck place as the engine's carrier place).
/// </summary>
public static class VehicleState
{
    /// <summary>
    /// The framework's owner value in a carrier id.
    /// </summary>
    static readonly uint Owner = CarrierId.OwnerOf(VehicleFrameworkMod.Id);

    /// <summary>
    /// The vehicle a carrier id names; null for another mod's carrier or none.
    /// </summary>
    public static VehicleId? Vehicle(CarrierId carrier) => carrier.Owner == Owner ? new VehicleId(carrier.Number) : null;

    extension(VehicleId id)
    {
        /// <summary>
        /// The vehicle's carrier id.
        /// </summary>
        public CarrierId Carrier => new(Owner, id.Value);
    }

    extension(CharacterCold cold)
    {
        /// <summary>
        /// The vehicle seat the character sits in (null: none; set by <see cref="VehicleRiders"/>).
        /// </summary>
        public VehicleSeat? Riding => cold.Mod<VehicleSeat>();

        /// <summary>
        /// Where on a vehicle's closed deck the character stands (null: on none).
        /// </summary>
        public DeckPlace? Deck => cold.Aboard as DeckPlace;

        /// <summary>
        /// The vehicle the character swings at to reach a target on its closed deck (null: none; set by <see cref="VehicleSieges"/>).
        /// </summary>
        public VehicleId? Besieging => cold.Mod<VehicleSiege>()?.Vehicle;
    }
}

/// <summary>
/// A besieger's vehicle (<see cref="VehicleSieges"/>), the framework's state of the character.
/// </summary>
/// <param name="Vehicle">The vehicle it swings at.</param>
public sealed record VehicleSiege(VehicleId Vehicle);
