namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles in the engine's terms (docs/modding.md "Carriers"): a vehicle's carrier id, and the framework's own state of a character read
/// off it (its seat and its siege in the character's mod state, its deck place as the engine's carrier place).
/// </summary>
public static class VehicleState
{
    static readonly uint Owner = CarrierId.OwnerOf(VehicleFrameworkMod.Id);

    /// <summary>
    /// How many carrier numbers each vehicle's deck levels take (<see cref="LevelCarrier"/>): every level number from
    /// -<see cref="DeckDefinition.MaxLevel"/> to <see cref="DeckDefinition.MaxLevel"/>.
    /// </summary>
    const int LevelSpan = 2 * DeckDefinition.MaxLevel + 2;

    /// <summary>
    /// The vehicle a carrier id names (its own, or one of its deck levels'); null for another mod's carrier or none.
    /// </summary>
    public static VehicleId? Vehicle(CarrierId carrier) =>
        carrier.Owner != Owner ? null : carrier.Number >= 0 ? new VehicleId(carrier.Number) : new VehicleId(-carrier.Number / LevelSpan);

    /// <summary>
    /// The deck level a carrier id of the framework's names (0: a vehicle's own, its main deck).
    /// </summary>
    public static int Level(CarrierId carrier) => carrier.Number >= 0 ? 0 : -carrier.Number % LevelSpan - DeckDefinition.MaxLevel - 1;

    extension(VehicleId id)
    {
        /// <summary>
        /// The vehicle's carrier id.
        /// </summary>
        public CarrierId Carrier => new(Owner, id.Value);

        /// <summary>
        /// The carrier id of the vehicle's deck level <paramref name="level"/>: its own for the main deck (0), a negative number of its own for
        /// each other level, so that the engine keeps fighters on two levels apart as on two floors (<see cref="CarrierPlace"/>).
        /// </summary>
        public CarrierId LevelCarrier(int level) =>
            level == 0 ? new(Owner, id.Value) : new(Owner, -(id.Value * LevelSpan + level + DeckDefinition.MaxLevel + 1));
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
