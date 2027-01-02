namespace VehicleFramework.Vehicles;

/// <summary>
/// The kinds of store a vehicle has. All of a kind are filled, drawn from and used as one; workers work at each kind one at a time unless it is
/// shared.
/// </summary>
public enum FuelPool : byte
{
    /// <summary>
    /// Regular tanks, whose fuel an engine may burn (<see cref="VehicleDefinition.FuelCapacity"/>, litres).
    /// </summary>
    Tanks,
    /// <summary>
    /// Transport tanks, whose fuel it only carries (<see cref="VehicleDefinition.FuelCargoCapacity"/>, litres).
    /// </summary>
    Cargo,
    /// <summary>
    /// A steam engine's water (<see cref="VehicleDefinition.WaterCapacity"/>, litres).
    /// </summary>
    Water,
    /// <summary>
    /// The carbon its boiler is fired with (<see cref="VehicleDefinition.CarbonCapacity"/>, kilograms).
    /// </summary>
    Carbon,
    /// <summary>
    /// An electric drive's batteries (<see cref="VehicleDefinition.BatteryCapacity"/>, kilowatt hours).
    /// </summary>
    Battery,
}

/// <summary>
/// What an engine uses of one kind of store (<see cref="VehicleDefinition.Feed"/>): how much an hour at its full rated power (litres, kilograms,
/// kilowatt hours) and the share of that it uses idling.
/// </summary>
internal readonly record struct EngineFeed(FuelPool Pool, float Full, float Idle);

/// <summary>
/// What a tank's switches for workers (<see cref="FuelTap.Gives"/>, <see cref="FuelTap.Takes"/>) make of it.
/// </summary>
internal enum FuelClass
{
    /// <summary>
    /// Refuelled from any fuel, never drawn from: the usual tank, and the chassis' own.
    /// </summary>
    TakesOnly,
    /// <summary>
    /// Drawn from for tanks that take only, and refuelled only with spare fuel (fuel items or a gives-only tank).
    /// </summary>
    Both,
    /// <summary>
    /// Neither: workers leave it alone (the engine still burns it when it is used).
    /// </summary>
    Neither,
    /// <summary>
    /// A pure source: drawn from, never refuelled.
    /// </summary>
    GivesOnly,
}

/// <summary>
/// One of a vehicle's tanks: a fuel slot's (its index in <see cref="VehicleDefinition.FuelSlots"/>), the chassis' own of a kind
/// (<see cref="OwnFuel"/>, <see cref="OwnCargo"/>) or one of its named built-in tanks (<see cref="BuiltInSlot"/>), the kind, the litres it
/// holds and its switches.
/// </summary>
internal readonly record struct FuelTank(int Slot, FuelPool Pool, float Capacity, FuelTap Tap)
{
    public const int OwnFuel = -1, OwnCargo = -2;
    /// <summary>
    /// The first built-in tank's slot; the others' go down from it.
    /// </summary>
    const int FirstBuiltIn = OwnCargo - 1;

    /// <summary>
    /// The chassis' built-in tank <paramref name="index"/> (<see cref="VehicleDefinition.BuiltInTanks"/>) as a tank's slot.
    /// </summary>
    public static int BuiltInSlot(int index) => FirstBuiltIn - index;

    public bool Own => Slot < 0;

    public bool BuiltIn => Slot <= FirstBuiltIn;

    /// <summary>
    /// Whether it is filled and drawn from together with those like it beside it, not before or after them.
    /// </summary>
    public bool Together => BuiltIn || Pool == FuelPool.Battery;

    /// <summary>
    /// Its index among the chassis' built-in tanks (for one that is).
    /// </summary>
    public int Index => FirstBuiltIn - Slot;

    public FuelClass Class => FuelTanks.ClassOf(Tap);
}
