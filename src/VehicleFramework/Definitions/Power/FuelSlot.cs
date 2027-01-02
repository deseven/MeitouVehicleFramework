namespace VehicleFramework.Vehicles;

/// <summary>
/// A slot whose installed component is a store of what engines work on (<see cref="VehicleDefinition.FuelSlots"/>): the component's id, what it
/// holds, one kind only: litres of regular fuel (<see cref="Fuel"/>, which an engine may burn), of transport fuel (<see cref="Cargo"/>) or of
/// <see cref="Water"/>, kilograms of <see cref="Carbon"/>, or a <see cref="Battery"/>'s kilowatt hours; and the switches it starts
/// with (<see cref="ComponentDefinition.FuelUsed"/>, <see cref="ComponentDefinition.FuelGives"/>, <see cref="ComponentDefinition.FuelTakes"/>).
/// What it holds lies in the component's item (<see cref="FuelTanks"/>).
/// </summary>
public sealed record FuelSlot(string Slot, string Component, float Fuel, float Cargo, FuelTap Default)
{
    public float Water { get; init; }
    public float Carbon { get; init; }
    public float Battery { get; init; }
    /// <summary>
    /// The most electricity a battery charges with (units; <see cref="ComponentDefinition.ChargeRate"/>).
    /// </summary>
    public float ChargeRate { get; init; }
    /// <summary>
    /// What it holds when full, of whichever kind.
    /// </summary>
    public float Capacity => Fuel + Cargo + Water + Carbon + Battery;
}

/// <summary>
/// A tank's three switches, set by the player per vehicle (<see cref="Vehicle.Taps"/>): <see cref="Use"/>, the engine burns its fuel (not a
/// transport tank's); <see cref="Gives"/>, workers may take its fuel for other tanks; <see cref="Takes"/>, workers refuel it. With both of the last
/// two it is refuelled only with spare fuel and never from another tank with both (<see cref="FuelTanks"/>). Stores of water and carbon have the
/// same three; a battery has none to set: the drive uses it and no worker can.
/// </summary>
public readonly record struct FuelTap(bool Use, bool Gives, bool Takes);
